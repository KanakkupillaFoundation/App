using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Entry = Kanakkupilla.Platform.Android.Services.AndroidProtectedEntryFormat.Entry;
using EntryKind = Kanakkupilla.Platform.Android.Services.AndroidProtectedEntryFormat.EntryKind;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Stores authenticated value/deletion envelopes in app-private preferences while the
/// non-exportable AES-256 wrapping key remains in Android Keystore.
/// </summary>
public sealed class AndroidSecureStorageService : ISecureStorageService, IExistingSecureStorageDiscovery
{
    private const string AndroidKeyStore = "AndroidKeyStore";
    private const string CipherTransformation = "AES/GCM/NoPadding";
    private const string KeyAlias = "kanakkupilla.secure-storage.wrap.v1";
    private const string LegacyMigrationMarker = "legacy_androidx_migration_complete_v1";
    private const string PreferencesFileName = "kanakkupilla_keystore_envelopes_v1";
    private const int GcmTagSizeBits = 128;

    private static readonly string[] RequiredStartupLegacyKeys = ["db_encryption_key"];
    private static readonly string[] OptionalConfigurationLegacyKeys =
    [
        "exchange_rate_api_configuration_v1",
        "optional_gateway_configuration_v1",
    ];

    private readonly Context _context;
    private readonly string _originalDataDirectory;
    private readonly LegacyEncryptedPreferencesMigrator _legacyMigrator;
    private readonly object _gate = new();
    private long _mutationVersion;

    internal AndroidSecureStorageService(Context context, string originalDataDirectory)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(originalDataDirectory) || !Path.IsPathFullyQualified(originalDataDirectory))
            throw new ArgumentException("The original Android data directory must be captured and absolute.", nameof(originalDataDirectory));
        _context = context; // The original host supplies its already verified application context.
        _originalDataDirectory = originalDataDirectory; // Same original context/storage-mode root; no per-key recapture.
        _legacyMigrator = new LegacyEncryptedPreferencesMigrator(_context, _originalDataDirectory);
    }

    public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        lock (_gate)
        {
            try { return Task.FromResult(ReadExisting(key, strictEncoding: true)); }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException
                or DecoderFallbackException or EncoderFallbackException or Java.Lang.Exception)
            {
                throw new ProtectedStorageUnavailableException(
                    "Existing Android protected storage is unavailable. Its values and keys were not replaced.", ex);
            }
        }
    }

    public Task<string?> GetAsync(string key)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        lock (_gate)
        {
            var result = ReadExisting(key, strictEncoding: false);
            if (result.State == SecureStorageDiscoveryResult.DiscoveryState.LegacyUpgradeRequired)
                throw new ProtectedStorageUnavailableException(
                    "Legacy protected storage requires a separately verified recovery decision. Its values were not copied or replaced.",
                    new InvalidOperationException("Legacy-only state has no authenticated current per-key authority."));
            return Task.FromResult<string?>(result.State == SecureStorageDiscoveryResult.DiscoveryState.Existing
                ? result.GetExistingValue() : null);
        }
    }

    private SecureStorageDiscoveryResult ReadExisting(string key, bool strictEncoding)
    {
        // Both readers use the original root and do not invoke Android's mutating preference loader.
        var version = _mutationVersion;
        var storageKey = AndroidProtectedEntryFormat.CreateStorageKey(key);
        var current = ReadCurrent();
        var envelope = current.GetString(storageKey);
        if (envelope is not null)
        {
            var entry = DecryptEnvelope(key, envelope, strictEncoding);
            RequireCurrent(version, storageKey, envelope);
            return AndroidProtectedEntryFormat.ResolveExisting(entry, false, current.GetBoolean(LegacyMigrationMarker));
        }
        AndroidProtectedEntryFormat.RequireUnambiguousLegacyRead(current.GetBoolean(LegacyMigrationMarker));
        void RequireReadableCurrent() => RequireCurrent(version, storageKey, null, requireUnambiguousRead: true);
        var legacy = _legacyMigrator.OpenExisting(key, RequireReadableCurrent);
        Exception? primary = null;
        try
        {
            RequireReadableCurrent();
            return AndroidProtectedEntryFormat.ResolveExisting(null, legacy.Exists);
        }
        catch (Exception failure) { primary = failure; throw; }
        finally
        {
            legacy.DisposePreservingFailure(primary);
            if (primary is null) RequireReadableCurrent();
        }
    }

    public Task SetAsync(string key, string value)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        AndroidProtectedEntryFormat.ValidateWriteValue(value);
        lock (_gate)
        {
            var version = ++_mutationVersion;
            var storageKey = AndroidProtectedEntryFormat.CreateStorageKey(key);
            var before = ReadCurrent();
            var original = before.GetString(storageKey);
            if (original is not null) _ = DecryptEnvelope(key, original, strictEncoding: true);
            void RequireOriginal() => RequireCurrent(version, storageKey, original);
            RequireOriginal();
            // Retain the same existing-only legacy owner through authenticated current readback and cleanup.
            var legacy = _legacyMigrator.OpenExisting(key, RequireOriginal);
            Action verifyAfterCleanup = RequireOriginal;
            Exception? primary = null;
            try
            {
                var entry = Entry.ForValue(value);
                var expected = WriteEnvelope(storageKey, key, entry, before, RequireOriginal,
                    envelope => RequireAuthenticatedCurrent(version, storageKey, key, envelope, entry));
                void RequireWritten() => RequireAuthenticatedCurrent(version, storageKey, key, expected, entry);
                verifyAfterCleanup = RequireWritten;
                legacy.Remove(RequireWritten);
                RequireWritten();
            }
            catch (Exception failure) { primary = failure; throw; }
            finally
            {
                legacy.DisposePreservingFailure(primary);
                if (primary is null) verifyAfterCleanup();
            }
        }
        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string key)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        lock (_gate)
        {
            var version = ++_mutationVersion;
            var storageKey = AndroidProtectedEntryFormat.CreateStorageKey(key);
            var before = ReadCurrent();
            var original = before.GetString(storageKey);
            var current = original is null ? null : DecryptEnvelope(key, original, strictEncoding: true);
            void RequireOriginal() => RequireCurrent(version, storageKey, original);
            RequireOriginal();
            var legacy = _legacyMigrator.OpenExisting(key, RequireOriginal);
            Action verifyAfterCleanup = RequireOriginal;
            Exception? primary = null;
            try
            {
                var removal = AndroidProtectedEntryFormat.ResolveRemoval(current, legacy.Exists,
                    before.GetBoolean(LegacyMigrationMarker));
                if (!removal.RequiresAuthenticatedDeletion)
                    return Task.FromResult(false); // Known absence or a prior authenticated deletion needs no new intent.
                var deleted = Entry.Deleted();
                var expected = current?.Kind == EntryKind.Deleted ? original!
                    : WriteEnvelope(storageKey, key, deleted, before, RequireOriginal,
                        envelope => RequireAuthenticatedCurrent(version, storageKey, key, envelope, deleted));
                void RequireWritten() => RequireAuthenticatedCurrent(version, storageKey, key, expected, deleted);
                verifyAfterCleanup = RequireWritten;
                RequireWritten();
                legacy.Remove(RequireWritten);
                RequireWritten();
                // A new authenticated intent resolves ambiguity without inventing prior presence.
                return Task.FromResult(removal.PriorPresenceKnown);
            }
            catch (Exception failure) { primary = failure; throw; }
            finally
            {
                legacy.DisposePreservingFailure(primary);
                if (primary is null) verifyAfterCleanup();
            }
        }
    }

    /// <summary>
    /// Migrates a single key from legacy preferences into an authenticated current envelope,
    /// preserving any existing authenticated value or deletion, preserving empty values, and
    /// refusing unresolved historical markers or AndroidX null sentinels without replacement.
    /// </summary>
    internal Task<bool> MigrateLegacyKeyAsync(string key)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        lock (_gate)
        {
            try
            {
                var version = ++_mutationVersion;
                var storageKey = AndroidProtectedEntryFormat.CreateStorageKey(key);
                var before = ReadCurrent();
                var original = before.GetString(storageKey);
                var current = original is null ? null : DecryptEnvelope(key, original, strictEncoding: true);
                var historicalMigrationCompleted = before.GetBoolean(LegacyMigrationMarker);
                void RequireOriginal() => RequireCurrent(version, storageKey, original);
                RequireOriginal();

                LegacyEncryptedPreferencesMigrator.ExistingOperation? legacy = null;
                var expectedEnvelope = original;
                Entry? expectedEntry = current;
                Action verifyAfterCleanup = RequireOriginal;

                Entry ReadAuthenticatedCurrent()
                {
                    var envelopeToCheck = expectedEnvelope
                        ?? throw new ProtectedStorageUnavailableException(
                            "The migrated protected entry is absent.",
                            new InvalidDataException("Expected an authenticated protected envelope."));
                    RequireCurrent(version, storageKey, envelopeToCheck);
                    var authenticated = DecryptEnvelope(key, envelopeToCheck, strictEncoding: true);
                    RequireCurrent(version, storageKey, envelopeToCheck);
                    return authenticated;
                }

                Exception? primary = null;
                try
                {
                    var migrated = AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                        key,
                        current,
                        historicalMigrationCompleted,
                        readLegacyValue: () =>
                        {
                            legacy = _legacyMigrator.OpenExisting(key, RequireOriginal);
                            if (!legacy.Exists) return null;
                            return legacy.IsAndroidXNullSentinel
                                ? AndroidProtectedEntryFormat.AndroidXNullSentinel
                                : legacy.AuthenticatedValue;
                        },
                        writeCurrent: target =>
                        {
                            expectedEntry = target;
                            var written = WriteEnvelope(storageKey, key, target, before, RequireOriginal,
                                envelope => RequireAuthenticatedCurrent(version, storageKey, key, envelope, target));
                            expectedEnvelope = written;
                            verifyAfterCleanup = () => RequireAuthenticatedCurrent(version, storageKey, key, written, target);
                        },
                        readAuthenticatedCurrent: ReadAuthenticatedCurrent,
                        deleteLegacy: () => legacy is not null && legacy.Remove(() =>
                        {
                            var target = expectedEntry ?? throw new ProtectedStorageUnavailableException(
                                "The migrated protected entry state is unavailable.",
                                new InvalidDataException("Expected an authenticated protected entry."));
                            var envelope = expectedEnvelope ?? throw new ProtectedStorageUnavailableException(
                                "The migrated protected entry is absent.",
                                new InvalidDataException("Expected an authenticated protected envelope."));
                            RequireAuthenticatedCurrent(version, storageKey, key, envelope, target);
                        }));

                    if (current is not null)
                    {
                        verifyAfterCleanup = () =>
                        {
                            if (original is not null)
                                RequireAuthenticatedCurrent(version, storageKey, key, original, current);
                            else
                                RequireOriginal();
                        };
                    }

                    return Task.FromResult(migrated);
                }
                catch (Exception failure) { primary = failure; throw; }
                finally
                {
                    legacy?.DisposePreservingFailure(primary);
                    if (primary is null) verifyAfterCleanup();
                }
            }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException
                or DecoderFallbackException or EncoderFallbackException or Java.Lang.Exception)
            {
                throw new ProtectedStorageUnavailableException(
                    "Existing Android protected storage could not be safely migrated. Its values and keys were not replaced.",
                    ex);
            }
        }
    }

    /// <summary>
    /// Performs admitted per-key startup legacy upgrade across known required and optional keys
    /// while preserving ambiguous historical marker refusals on absent optional keys.
    /// </summary>
    internal int CompleteLegacyUpgrade()
    {
        lock (_gate)
        {
            return AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
                RequiredStartupLegacyKeys,
                OptionalConfigurationLegacyKeys,
                isHistoricalMigrationMarkerPresent: () => ReadCurrent().GetBoolean(LegacyMigrationMarker),
                hasCurrentEntry: key => ReadCurrent().GetString(AndroidProtectedEntryFormat.CreateStorageKey(key)) is not null,
                migrateKey: key => MigrateLegacyKeyAsync(key).GetAwaiter().GetResult());
        }
    }

    private AndroidReadOnlyPreferenceSnapshot ReadCurrent()
    {
        var current = AndroidReadOnlyPreferenceSnapshot.Read(_originalDataDirectory, PreferencesFileName);
        _ = current.GetBoolean(LegacyMigrationMarker); // Historical type validation only; never key authority.
        return current;
    }

    private void RequireCurrent(long version, string storageKey, string? expected, bool requireUnambiguousRead = false)
    {
        var current = ReadCurrent();
        var actual = current.GetString(storageKey);
        if (_mutationVersion != version || !string.Equals(actual, expected, StringComparison.Ordinal))
            throw new ProtectedStorageUnavailableException("The original protected entry changed. Legacy data was not adopted.",
                new InvalidOperationException("The original mutation version or envelope identity no longer matches."));
        // Only a negative read needs this cut. Explicit Set/Remove retain their own exact-key intent.
        if (requireUnambiguousRead && expected is null)
            AndroidProtectedEntryFormat.RequireUnambiguousLegacyRead(current.GetBoolean(LegacyMigrationMarker));
    }

    private void RequireAuthenticatedCurrent(long version, string storageKey, string key, string expected, Entry entry)
    {
        RequireCurrent(version, storageKey, expected);
        var actual = DecryptEnvelope(key, expected, strictEncoding: true);
        if (actual.Kind != entry.Kind || (actual.Kind == EntryKind.Value
                && !string.Equals(actual.GetValue(), entry.GetValue(), StringComparison.Ordinal)))
            throw new CryptographicException("The persisted protected entry did not match the requested value or deletion.");
        // Authentication/native disposal are borrowed calls too; do not reacquire newer authority afterward.
        RequireCurrent(version, storageKey, expected);
    }

    private string WriteEnvelope(string storageKey, string key, Entry entry, AndroidReadOnlyPreferenceSnapshot before,
        Action requireOriginal, Action<string> requireWritten)
    {
        void RequireOriginalFile()
        {
            requireOriginal();
            if (!before.HasSameEntries(ReadCurrent()))
                throw new InvalidDataException("The original protected preference entries changed.");
            requireOriginal();
        }
        void RequireWrittenFile(string written)
        {
            requireWritten(written);
            if (!before.HasSameEntries(ReadCurrent(), replacedStringKey: storageKey, replacedStringValue: written, allowCreatedFile: true))
                throw new InvalidDataException("The persisted protected preference entries did not match the exact update.");
            requireWritten(written);
        }
        RequireOriginalFile();
        var envelope = EncryptEnvelope(key, entry, before.EntryCount > 0, RequireOriginalFile);
        RequireOriginalFile();
        var resources = new List<IDisposable>();
        void Own(IDisposable? resource)
        {
            if (resource is not null && !resources.Any(existing => ReferenceEquals(existing, resource)))
                resources.Insert(0, resource);
        }
        Exception? primary = null;
        try
        {
            var preferences = _context.GetSharedPreferences(PreferencesFileName, FileCreationMode.Private)
                ?? throw new InvalidOperationException("Secure preferences are unavailable.");
            Own(preferences);
            RequireCacheMatches(preferences, before, RequireOriginalFile, Own);
            var editor = preferences.Edit() ?? throw new InvalidOperationException("Secure preferences editor is unavailable.");
            Own(editor);
            RequireCacheMatches(preferences, before, RequireOriginalFile, Own);
            var returnedEditor = editor.PutString(storageKey, envelope);
            Own(returnedEditor);
            RequireCacheMatches(preferences, before, RequireOriginalFile, Own);
            if (!editor.Commit())
                throw new InvalidOperationException("Secure preference update was not persisted.");
            RequireWrittenFile(envelope); // Full persisted map plus real same-key authentication precede cleanup.
            RequireCacheMatches(preferences, before, () => RequireWrittenFile(envelope), Own,
                replacedStringKey: storageKey, replacedStringValue: envelope);
        }
        catch (Exception failure) { primary = failure; throw; }
        finally { DisposePreservingFailure(primary, resources.ToArray()); }
        RequireWrittenFile(envelope);
        return envelope;
    }

    // Android returns a copy of the whole cache. Compare all supported typed entries, including
    // unrelated values and the historical boolean marker, before an editor can flush that cache.
    internal static void RequireCacheMatches(ISharedPreferences preferences, AndroidReadOnlyPreferenceSnapshot expected,
        Action verifyCurrent, Action<IDisposable?> own, string? removedStringKey = null,
        string? replacedStringKey = null, string? replacedStringValue = null)
    {
        verifyCurrent();
        var all = preferences.All ?? throw new InvalidDataException("The original preference cache is unavailable.");
        own(all as IDisposable);
        verifyCurrent();
        if (all.Count > expected.EntryCount + 1)
            throw new InvalidDataException("The original preference cache and persisted entries disagree.");
        verifyCurrent();
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        var booleans = new Dictionary<string, bool>(StringComparer.Ordinal);
        var enumerator = all.GetEnumerator();
        own(enumerator);
        verifyCurrent();
        while (true)
        {
            var more = enumerator.MoveNext();
            verifyCurrent();
            if (!more) break;
            var entry = enumerator.Current;
            own(entry.Value as IDisposable);
            verifyCurrent();
            switch (entry.Value)
            {
                case string managedText: strings.Add(entry.Key, managedText); break;
                case Java.Lang.String javaText: strings.Add(entry.Key, javaText.ToString()); break;
                case bool managedBoolean: booleans.Add(entry.Key, managedBoolean); break;
                case Java.Lang.Boolean javaBoolean: booleans.Add(entry.Key, javaBoolean.BooleanValue()); break;
                default: throw new InvalidDataException("The original preference cache contains an unsupported value.");
            }
            verifyCurrent();
            if (strings.Count + booleans.Count > expected.EntryCount + 1)
                throw new InvalidDataException("The original preference cache and persisted entries disagree.");
        }
        if (!expected.HasSameValues(strings, booleans, removedStringKey, replacedStringKey, replacedStringValue))
            throw new InvalidDataException("The original preference cache and persisted entries disagree.");
        verifyCurrent();
    }

    private static string EncryptEnvelope(string logicalKey, Entry entry, bool currentEvidence, Action requireOriginal)
    {
        var plaintext = entry.Kind == EntryKind.Deleted ? Array.Empty<byte>() : AndroidProtectedEntryFormat.EncodeValue(entry.GetValue());
        var associatedData = AndroidProtectedEntryFormat.CreateAssociatedData(logicalKey, entry.Kind);
        byte[]? nonce = null;
        byte[]? ciphertext = null;
        Cipher? cipher = null;
        IKey? key = null;
        Exception? primary = null;
        try
        {
            cipher = Cipher.GetInstance(CipherTransformation)
                ?? throw new InvalidOperationException("Android AES-GCM cipher is unavailable.");
            requireOriginal();
            key = GetOrCreateWrappingKey(currentEvidence, requireOriginal);
            requireOriginal();
            cipher.Init(Javax.Crypto.CipherMode.EncryptMode, key);
            requireOriginal();
            nonce = cipher.GetIV() ?? throw new CryptographicException("Android Keystore encryption returned no nonce.");
            requireOriginal();
            if (nonce.Length != AndroidProtectedEntryFormat.NonceSizeBytes)
                throw new CryptographicException("Android Keystore returned an invalid GCM nonce length.");
            cipher.UpdateAAD(associatedData);
            requireOriginal();
            ciphertext = cipher.DoFinal(plaintext)
                ?? throw new CryptographicException("Android AES-GCM encryption returned no ciphertext.");
            requireOriginal();
            return AndroidProtectedEntryFormat.Encode(entry.Kind, nonce, ciphertext);
        }
        catch (Exception failure) { primary = failure; throw; }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(associatedData);
            if (nonce is not null) CryptographicOperations.ZeroMemory(nonce);
            if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
            DisposePreservingFailure(primary, key, cipher);
        }
    }

    private static Entry DecryptEnvelope(string logicalKey, string envelope, bool strictEncoding)
    {
        using var parsed = AndroidProtectedEntryFormat.Parse(envelope);
        var associatedData = AndroidProtectedEntryFormat.CreateAssociatedData(logicalKey, parsed.Kind);
        byte[]? plaintext = null;
        Cipher? cipher = null;
        GCMParameterSpec? parameters = null;
        IKey? key = null;
        Exception? primary = null;
        try
        {
            cipher = Cipher.GetInstance(CipherTransformation)
                ?? throw new InvalidOperationException("Android AES-GCM cipher is unavailable.");
            parameters = new GCMParameterSpec(GcmTagSizeBits, parsed.Nonce);
            key = GetExistingWrappingKey();
            cipher.Init(Javax.Crypto.CipherMode.DecryptMode, key, parameters);
            cipher.UpdateAAD(associatedData);
            plaintext = cipher.DoFinal(parsed.Ciphertext)
                ?? throw new CryptographicException("Android AES-GCM decryption returned no plaintext.");
            return AndroidProtectedEntryFormat.DecodeAuthenticated(parsed.Kind, plaintext, strictEncoding);
        }
        catch (Exception failure) { primary = failure; throw; }
        finally
        {
            CryptographicOperations.ZeroMemory(associatedData);
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
            DisposePreservingFailure(primary, key, parameters, cipher);
        }
    }

    private static IKey GetOrCreateWrappingKey(bool currentEvidence, Action requireOriginal)
    {
        var existing = TryGetWrappingKey();
        try { requireOriginal(); }
        catch (Exception failure) { DisposePreservingFailure(failure, existing); throw; }
        if (existing is not null) return existing;
        if (currentEvidence)
            throw new CryptographicException("The existing Android wrapping key is unavailable; no replacement was created.");
        // The original host's still-held postbaseline mutation admission remains required; empty metadata grants none.
        KeyGenerator? keyGenerator = null;
        KeyGenParameterSpec? parameters = null;
        IKey? generated = null;
        Exception? primary = null;
        try
        {
            try
            {
                keyGenerator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, AndroidKeyStore)
                    ?? throw new InvalidOperationException("Android Keystore AES generator is unavailable.");
                requireOriginal();
                parameters = new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                    .SetBlockModes(KeyProperties.BlockModeGcm)
                    .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
                    .SetKeySize(256)
                    .SetRandomizedEncryptionRequired(true)
                    .Build();
                requireOriginal();
                keyGenerator.Init(parameters);
                requireOriginal();
                generated = keyGenerator.GenerateKey()
                    ?? throw new InvalidOperationException("Android Keystore wrapping-key generation failed.");
                requireOriginal();
            }
            catch (Exception failure) { primary = failure; throw; }
            finally { DisposePreservingFailure(primary, parameters, keyGenerator); }
        }
        catch (Exception failure) { DisposePreservingFailure(failure, generated); throw; }
        return generated!;
    }

    private static IKey GetExistingWrappingKey()
        => TryGetWrappingKey() ?? throw new CryptographicException(
            "The Android Keystore wrapping key is unavailable; encrypted data was not replaced.");

    private static IKey? TryGetWrappingKey()
    {
        KeyStore? keyStore = null;
        IKey? key = null;
        Exception? primary = null;
        try
        {
            try
            {
                keyStore = KeyStore.GetInstance(AndroidKeyStore)
                    ?? throw new InvalidOperationException("Android Keystore is unavailable.");
                keyStore.Load(null, null);
                key = keyStore.GetKey(KeyAlias, null);
            }
            catch (Exception failure) { primary = failure; throw; }
            finally { DisposePreservingFailure(primary, keyStore); }
        }
        catch (Exception failure) { DisposePreservingFailure(failure, key); throw; }
        return key;
    }

    // Preserve the raw primary first, followed by each genuinely entered cleanup failure in order.
    internal static void DisposePreservingFailure(Exception? primary, params IDisposable?[] resources)
    {
        List<Exception>? failures = null;
        foreach (var resource in resources)
        {
            try { resource?.Dispose(); }
            catch (Exception failure) { (failures ??= []).Add(failure); }
        }
        if (failures is null) return;
        if (primary is not null) failures.Insert(0, primary);
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Protected storage operation and ordered cleanup failed.", failures);
    }

}
