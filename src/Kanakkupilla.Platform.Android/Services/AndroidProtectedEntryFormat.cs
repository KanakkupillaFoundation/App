using System.Buffers.Binary;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Services;
using RequestText = Innvt.Framework.Abstractions.Security.SecureStorageRequestText;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>Representation rules only. Decoding must follow successful AEAD authentication.</summary>
internal static class AndroidProtectedEntryFormat
{
    internal const int NonceSizeBytes = 12;
    internal const int TagSizeBytes = 16;
    internal const string ValuePrefix = "kpse1";
    internal const string DeletedPrefix = "kpsd1";
    internal const string AndroidXNullSentinel = "__NULL__";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal enum EntryKind { Value, Deleted }

    // A value is deliberately a method-backed field, keeping secrets out of record/ToString output.
    internal sealed class Entry
    {
        private readonly string? _value;
        internal EntryKind Kind { get; }
        private Entry(EntryKind kind, string? value) { Kind = kind; _value = value; }
        internal static Entry ForValue(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return new(EntryKind.Value, value);
        }
        internal static Entry Deleted() => new(EntryKind.Deleted, null);
        internal string GetValue() => Kind == EntryKind.Value ? _value!
            : throw new InvalidOperationException("The protected entry is deleted.");
    }

    internal sealed class Envelope : IDisposable
    {
        internal EntryKind Kind { get; }
        internal byte[] Nonce { get; }
        internal byte[] Ciphertext { get; }
        internal Envelope(EntryKind kind, byte[] nonce, byte[] ciphertext)
        { Kind = kind; Nonce = nonce; Ciphertext = ciphertext; }
        public void Dispose()
        {
            CryptographicOperations.ZeroMemory(Nonce);
            CryptographicOperations.ZeroMemory(Ciphertext);
        }
    }

    internal static Envelope Parse(string envelope)
    {
        var parts = envelope.Split('.');
        if (parts.Length != 3)
            throw new CryptographicException("Secure storage envelope format is invalid.");
        var kind = parts[0] switch
        {
            ValuePrefix => EntryKind.Value,
            DeletedPrefix => EntryKind.Deleted,
            _ => throw new CryptographicException("Secure storage envelope format is invalid."),
        };
        byte[]? nonce = null;
        byte[]? ciphertext = null;
        try
        {
            nonce = Convert.FromBase64String(parts[1]);
            ciphertext = Convert.FromBase64String(parts[2]);
            ValidateLengths(kind, nonce, ciphertext);
            return new(kind, nonce, ciphertext);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            if (nonce is not null) CryptographicOperations.ZeroMemory(nonce);
            if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
            if (ex is CryptographicException) throw;
            throw new CryptographicException("Secure storage envelope encoding is invalid.", ex);
        }
    }

    internal static string Encode(EntryKind kind, byte[] nonce, byte[] ciphertext)
    {
        ValidateLengths(kind, nonce, ciphertext);
        return string.Join('.', Prefix(kind), Convert.ToBase64String(nonce), Convert.ToBase64String(ciphertext));
    }

    // Reject new request text before the service enters any storage/native work.
    // Valid Unicode keeps its original UTF8 octets; identifiers are never normalized.
    internal static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("A secure-storage key is required.", nameof(key));
        _ = RequestText.GetUtf8ByteCount(key);
    }

    internal static void ValidateWriteValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _ = RequestText.GetUtf8ByteCount(value);
    }

    internal static string CreateStorageKey(string logicalKey)
    {
        var keyBytes = StrictUtf8.GetBytes(logicalKey);
        try { return Convert.ToHexString(SHA256.HashData(keyBytes)).ToLowerInvariant(); }
        finally { CryptographicOperations.ZeroMemory(keyBytes); }
    }

    internal static byte[] EncodeValue(string value) => RequestText.EncodeUtf8(value);

    internal static byte[] CreateAssociatedData(string logicalKey, EntryKind kind)
        => StrictUtf8.GetBytes($"Kanakkupilla|secure-storage|{Prefix(kind)}|{logicalKey}");

    // This is not an authentication substitute: the native caller passes only Cipher.DoFinal output.
    internal static Entry DecodeAuthenticated(EntryKind kind, byte[] plaintext, bool strictEncoding)
    {
        if (kind == EntryKind.Deleted)
        {
            if (plaintext.Length != 0)
                throw new CryptographicException("A deleted protected entry has an invalid payload.");
            return Entry.Deleted();
        }
        _ = Prefix(kind); // Refuse unsupported kinds before interpreting bytes.
        return Entry.ForValue((strictEncoding ? new UTF8Encoding(false, true) : Encoding.UTF8).GetString(plaintext));
    }

    // Representation only: the original legacy owner calls this after real AEAD decryption.
    internal static void ValidateAuthenticatedLegacyStringPayload(ReadOnlySpan<byte> plaintext)
    {
        var payload = ValidateLegacyStringEnvelope(plaintext);
        _ = StrictUtf8.GetCharCount(payload);
    }

    internal static string DecodeAuthenticatedLegacyStringPayload(ReadOnlySpan<byte> plaintext)
    {
        var decoded = DecodeAuthenticatedLegacyStringPayloadCore(plaintext);
        if (string.Equals(decoded, AndroidXNullSentinel, StringComparison.Ordinal))
            throw new InvalidDataException(
                "An existing legacy AndroidX null-sentinel value requires explicit recovery resolution.");
        return decoded;
    }

    internal static string DecodeAuthenticatedLegacyStringPayloadCore(ReadOnlySpan<byte> plaintext)
    {
        var payload = ValidateLegacyStringEnvelope(plaintext);
        return StrictUtf8.GetString(payload);
    }

    private static ReadOnlySpan<byte> ValidateLegacyStringEnvelope(ReadOnlySpan<byte> plaintext)
    {
        if (plaintext.Length < 8 || BinaryPrimitives.ReadInt32BigEndian(plaintext) != 0
            || BinaryPrimitives.ReadInt32BigEndian(plaintext[4..]) != plaintext.Length - 8)
            throw new InvalidDataException("The existing legacy value is not a supported STRING payload.");
        return plaintext[8..];
    }

    // Historical metadata can refuse an unresolved read; it can never override authenticated per-key intent.
    internal static SecureStorageDiscoveryResult ResolveExisting(Entry? authenticatedCurrent, bool legacyMayContainKey,
        bool historicalMigrationCompleted = false)
    {
        if (authenticatedCurrent is not null)
            return authenticatedCurrent.Kind == EntryKind.Deleted ? SecureStorageDiscoveryResult.Absent()
                : SecureStorageDiscoveryResult.Existing(authenticatedCurrent.GetValue());
        RequireUnambiguousLegacyRead(historicalMigrationCompleted);
        return legacyMayContainKey ? SecureStorageDiscoveryResult.LegacyUpgradeRequired()
            : SecureStorageDiscoveryResult.Absent();
    }

    internal static void RequireUnambiguousLegacyRead(bool historicalMigrationCompleted)
    {
        if (historicalMigrationCompleted)
            throw new ProtectedStorageUnavailableException(
                "Historical protected-storage state for this key is unresolved. Its original values were not adopted or removed.",
                new InvalidDataException("A file-global migration marker cannot distinguish untouched legacy data from an earlier per-key deletion or rotation."));
    }

    internal readonly record struct RemovalIntent(bool RequiresAuthenticatedDeletion, bool PriorPresenceKnown);

    internal static RemovalIntent ResolveRemoval(Entry? authenticatedCurrent, bool legacyContainsKey,
        bool historicalMigrationCompleted)
    {
        var present = authenticatedCurrent?.Kind == EntryKind.Value || legacyContainsKey;
        return new(present || authenticatedCurrent is null && historicalMigrationCompleted, present);
    }

    private static string Prefix(EntryKind kind) => kind switch
    {
        EntryKind.Value => ValuePrefix,
        EntryKind.Deleted => DeletedPrefix,
        _ => throw new CryptographicException("Secure storage envelope kind is invalid."),
    };

    private static void ValidateLengths(EntryKind kind, byte[] nonce, byte[] ciphertext)
    {
        _ = Prefix(kind);
        if (nonce.Length != NonceSizeBytes || ciphertext.Length < TagSizeBytes
            || (kind == EntryKind.Deleted && ciphertext.Length != TagSizeBytes))
            throw new CryptographicException("Secure storage envelope length is invalid.");
    }
}

/// <summary>
/// Portable per-key legacy migration coordinator enforcing current authenticated authority,
/// unambiguous historical-marker gating, empty-value preservation, readback before delete,
/// and primary-first ordered cleanup failure preservation.
/// </summary>
internal static class AndroidPerKeyLegacyMigrationCoordinator
{
    internal static bool MigrateKey(
        string key,
        AndroidProtectedEntryFormat.Entry? currentEntry,
        bool historicalMigrationCompleted,
        Func<string?> readLegacyValue,
        Action<AndroidProtectedEntryFormat.Entry> writeCurrent,
        Func<AndroidProtectedEntryFormat.Entry> readAuthenticatedCurrent,
        Func<bool> deleteLegacy,
        params Action[] cleanups)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        ArgumentNullException.ThrowIfNull(readLegacyValue);
        ArgumentNullException.ThrowIfNull(writeCurrent);
        ArgumentNullException.ThrowIfNull(readAuthenticatedCurrent);
        ArgumentNullException.ThrowIfNull(deleteLegacy);
        ArgumentNullException.ThrowIfNull(cleanups);

        Exception? primary = null;
        try
        {
            if (currentEntry is not null)
            {
                var staleLegacy = readLegacyValue();
                VerifyAuthenticatedCurrentMatches(readAuthenticatedCurrent, currentEntry);
                if (staleLegacy is null)
                    return false;

                var removed = deleteLegacy();
                VerifyAuthenticatedCurrentMatches(readAuthenticatedCurrent, currentEntry);
                return removed;
            }

            AndroidProtectedEntryFormat.RequireUnambiguousLegacyRead(historicalMigrationCompleted);
            var legacyValue = readLegacyValue();
            if (legacyValue is null)
                return false;

            if (string.Equals(legacyValue, AndroidProtectedEntryFormat.AndroidXNullSentinel, StringComparison.Ordinal))
            {
                throw new ProtectedStorageUnavailableException(
                    "An existing legacy AndroidX null-sentinel value requires explicit recovery resolution.",
                    new InvalidDataException(
                        "An existing legacy AndroidX null-sentinel value requires explicit recovery resolution."));
            }

            var targetEntry = AndroidProtectedEntryFormat.Entry.ForValue(legacyValue);
            writeCurrent(targetEntry);
            VerifyAuthenticatedCurrentMatches(readAuthenticatedCurrent, targetEntry);
            _ = deleteLegacy();
            VerifyAuthenticatedCurrentMatches(readAuthenticatedCurrent, targetEntry);
            return true;
        }
        catch (Exception failure)
        {
            primary = failure;
            throw;
        }
        finally
        {
            RunOrderedCleanups(primary, cleanups);
        }
    }

    internal static bool ShouldAttemptKeyUpgrade(
        bool hasCurrentEntry,
        bool historicalMigrationCompleted,
        bool isRequiredStartupKey)
        => isRequiredStartupKey || hasCurrentEntry || !historicalMigrationCompleted;

    internal static int MigrateKnownKeys(
        IReadOnlyList<string> requiredKeys,
        IReadOnlyList<string> optionalKeys,
        Func<bool> isHistoricalMigrationMarkerPresent,
        Func<string, bool> hasCurrentEntry,
        Func<string, bool> migrateKey)
    {
        ArgumentNullException.ThrowIfNull(requiredKeys);
        ArgumentNullException.ThrowIfNull(optionalKeys);
        ArgumentNullException.ThrowIfNull(isHistoricalMigrationMarkerPresent);
        ArgumentNullException.ThrowIfNull(hasCurrentEntry);
        ArgumentNullException.ThrowIfNull(migrateKey);

        var migratedCount = 0;
        foreach (var requiredKey in requiredKeys)
        {
            if (migrateKey(requiredKey))
                migratedCount++;
        }

        foreach (var optionalKey in optionalKeys)
        {
            if (!ShouldAttemptKeyUpgrade(
                hasCurrentEntry(optionalKey),
                isHistoricalMigrationMarkerPresent(),
                isRequiredStartupKey: false))
            {
                continue;
            }

            if (migrateKey(optionalKey))
                migratedCount++;
        }

        return migratedCount;
    }

    private static void VerifyAuthenticatedCurrentMatches(
        Func<AndroidProtectedEntryFormat.Entry> readAuthenticatedCurrent,
        AndroidProtectedEntryFormat.Entry expected)
    {
        var actual = readAuthenticatedCurrent();
        if (actual is null
            || actual.Kind != expected.Kind
            || (expected.Kind == AndroidProtectedEntryFormat.EntryKind.Value
                && !string.Equals(actual.GetValue(), expected.GetValue(), StringComparison.Ordinal)))
        {
            throw new CryptographicException(
                "The persisted protected entry did not match the expected authenticated state.");
        }
    }

    private static void RunOrderedCleanups(Exception? primary, Action[] cleanups)
    {
        List<Exception>? failures = null;
        foreach (var cleanup in cleanups)
        {
            if (cleanup is null)
                continue;

            try
            {
                cleanup();
            }
            catch (Exception failure)
            {
                failures ??= [];
                failures.Add(failure);
            }
        }

        if (failures is null)
            return;

        if (primary is not null)
            failures.Insert(0, primary);

        if (failures.Count == 1)
            ExceptionDispatchInfo.Capture(failures[0]).Throw();

        throw new AggregateException("Legacy migration and ordered cleanup failed.", failures);
    }
}
