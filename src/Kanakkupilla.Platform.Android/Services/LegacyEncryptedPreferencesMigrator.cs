using System.Security.Cryptography;
using System.Text;
using Android.Content;
using Android.Runtime;
using Kanakkupilla.Application.Services;
using Xamarin.Google.Crypto.Tink;
using Xamarin.Google.Crypto.Tink.Aead;
using Xamarin.Google.Crypto.Tink.DAead;
using Xamarin.Google.Crypto.Tink.Integration.Android;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Exact-key cleanup after authenticated current authority is persisted. Existing-only legacy
/// inspection never invokes a key generator, AndroidX builder, preference loader or keyset writer.
/// The original native owner/context/root and all-writer admission remain host prerequisites.
/// </summary>
internal sealed class LegacyEncryptedPreferencesMigrator
{
    internal const string PreferencesFileName = "kanakkupilla_secure_prefs";
    private const string MasterKeyAlias = "_androidx_security_master_key_";
    private const string KeyKeyset = "__androidx_security_crypto_encrypted_prefs_key_keyset__";
    private const string ValueKeyset = "__androidx_security_crypto_encrypted_prefs_value_keyset__";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly Context _context;
    private readonly string _originalDataDirectory;

    public LegacyEncryptedPreferencesMigrator(Context context, string originalDataDirectory)
    {
        _context = context;
        _originalDataDirectory = originalDataDirectory;
    }

    internal ExistingOperation OpenExisting(string key, Action verifyCurrent)
    {
        verifyCurrent();
        var snapshot = AndroidReadOnlyPreferenceSnapshot.Read(_originalDataDirectory, PreferencesFileName);
        verifyCurrent();
        var operation = new ExistingOperation(this, snapshot);
        try
        {
            operation.Initialize(key, verifyCurrent);
            return operation;
        }
        catch (Exception failure)
        {
            operation.DisposePreservingFailure(failure);
            throw;
        }
    }

    // One operation owns the same existing master AEAD, keysets and primitive wrappers until
    // the caller's authenticated current readback and exact legacy cleanup have both settled.
    internal sealed class ExistingOperation
    {
        private readonly LegacyEncryptedPreferencesMigrator _owner;
        private readonly AndroidReadOnlyPreferenceSnapshot _snapshot;
        private readonly List<IDisposable> _resources = [];
        private IDeterministicAead? _keyAead;
        private IAead? _valueAead;
        private string? _encryptedKey;
        private bool _closed;
        private bool _removed;
        internal bool Exists { get; private set; }
        internal string? AuthenticatedValue { get; private set; }
        internal bool IsAndroidXNullSentinel { get; private set; }

        internal ExistingOperation(LegacyEncryptedPreferencesMigrator owner, AndroidReadOnlyPreferenceSnapshot snapshot)
        {
            _owner = owner;
            _snapshot = snapshot;
        }

        internal void Initialize(string key, Action verifyCurrent)
        {
            RequireUnchanged(verifyCurrent);
            if (_snapshot.EntryCount == 0) return;
            if (key is KeyKeyset or ValueKeyset)
                throw new ArgumentException("The requested legacy key name is reserved.", nameof(key));
            var entries = _snapshot.RequireStringEntries();
            if (!entries.TryGetValue(KeyKeyset, out var keyHex) || !entries.TryGetValue(ValueKeyset, out var valueHex))
                throw new InvalidDataException("Existing encrypted legacy keysets are incomplete.");
            // Registrations select the published primitives; they do not create persisted keys or preference entries.
            DeterministicAeadConfig.Register();
            RequireUnchanged(verifyCurrent);
            AeadConfig.Register();
            RequireUnchanged(verifyCurrent);
            var master = AndroidKeystore.GetAead(MasterKeyAlias)
                ?? throw new CryptographicException("The existing legacy wrapping key is unavailable.");
            Own(master);
            RequireUnchanged(verifyCurrent);
            byte[]? keyBytes = null;
            byte[]? valueBytes = null;
            byte[]? logicalKey = null;
            byte[]? encryptedKey = null;
            try
            {
                keyBytes = Convert.FromHexString(keyHex);
                valueBytes = Convert.FromHexString(valueHex);
                var keyHandle = TinkProtoKeysetFormat.ParseEncryptedKeyset(keyBytes, master, Array.Empty<byte>())
                    ?? throw new CryptographicException("The existing legacy key keyset is unavailable.");
                Own(keyHandle);
                RequireUnchanged(verifyCurrent);
                var valueHandle = TinkProtoKeysetFormat.ParseEncryptedKeyset(valueBytes, master, Array.Empty<byte>())
                    ?? throw new CryptographicException("The existing legacy value keyset is unavailable.");
                Own(valueHandle);
                RequireUnchanged(verifyCurrent);
                var keyClass = Java.Lang.Class.FromType(typeof(IDeterministicAead));
                Own(keyClass);
                RequireUnchanged(verifyCurrent);
#pragma warning disable CS0618 // Selected legacy Tink GetPrimitive(Class) binding; no key generation or fallback.
                var keyPrimitive = keyHandle.GetPrimitive(keyClass);
#pragma warning restore CS0618
                Own(keyPrimitive);
                RequireUnchanged(verifyCurrent);
                _keyAead = keyPrimitive.JavaCast<IDeterministicAead>()
                    ?? throw new CryptographicException("The existing legacy key primitive is unavailable.");
                Own(_keyAead);
                RequireUnchanged(verifyCurrent);
                var valueClass = Java.Lang.Class.FromType(typeof(IAead));
                Own(valueClass);
                RequireUnchanged(verifyCurrent);
#pragma warning disable CS0618 // Same selected legacy-format primitive lookup.
                var valuePrimitive = valueHandle.GetPrimitive(valueClass);
#pragma warning restore CS0618
                Own(valuePrimitive);
                RequireUnchanged(verifyCurrent);
                _valueAead = valuePrimitive.JavaCast<IAead>()
                    ?? throw new CryptographicException("The existing legacy value primitive is unavailable.");
                Own(_valueAead);
                RequireUnchanged(verifyCurrent);
                logicalKey = StrictUtf8.GetBytes(key);
                encryptedKey = _keyAead!.EncryptDeterministically(logicalKey, Encoding.UTF8.GetBytes(PreferencesFileName))
                    ?? throw new CryptographicException("The existing legacy preference name is unavailable.");
                RequireUnchanged(verifyCurrent);
                _encryptedKey = Convert.ToBase64String(encryptedKey);
                Exists = entries.TryGetValue(_encryptedKey, out var encodedValue);
                if (Exists) AuthenticateString(encodedValue!, verifyCurrent);
                RequireUnchanged(verifyCurrent);
            }
            catch (FormatException failure)
            {
                throw new InvalidDataException("Existing legacy encrypted data has an invalid encoding.", failure);
            }
            finally
            {
                if (keyBytes is not null) CryptographicOperations.ZeroMemory(keyBytes);
                if (valueBytes is not null) CryptographicOperations.ZeroMemory(valueBytes);
                if (logicalKey is not null) CryptographicOperations.ZeroMemory(logicalKey);
                if (encryptedKey is not null) CryptographicOperations.ZeroMemory(encryptedKey);
            }
        }

        private void AuthenticateString(string encoded, Action verifyCurrent)
        {
            byte[]? ciphertext = null;
            byte[]? plaintext = null;
            AuthenticatedValue = null;
            IsAndroidXNullSentinel = false;
            try
            {
                ciphertext = Convert.FromBase64String(encoded);
                RequireUnchanged(verifyCurrent);
                plaintext = _valueAead!.Decrypt(ciphertext, Encoding.UTF8.GetBytes(_encryptedKey!))
                    ?? throw new CryptographicException("The existing legacy value is unavailable.");
                RequireUnchanged(verifyCurrent);
                AndroidProtectedEntryFormat.ValidateAuthenticatedLegacyStringPayload(plaintext);
                var decoded = AndroidProtectedEntryFormat.DecodeAuthenticatedLegacyStringPayloadCore(plaintext);
                if (string.Equals(decoded, AndroidProtectedEntryFormat.AndroidXNullSentinel, StringComparison.Ordinal))
                {
                    AuthenticatedValue = null;
                    IsAndroidXNullSentinel = true;
                }
                else
                {
                    AuthenticatedValue = decoded;
                    IsAndroidXNullSentinel = false;
                }
                // Empty and the AndroidX __NULL__ sentinel remain PRESENT legacy values. Neither
                // establishes absence, a current deletion, automatic adoption or recovery consent.
            }
            finally
            {
                if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
                if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
            }
        }

        internal bool Remove(Action verifyCurrent)
        {
            RequireUnchanged(verifyCurrent);
            if (!Exists) return false;
            var preferences = _owner._context.GetSharedPreferences(PreferencesFileName, FileCreationMode.Private)
                ?? throw new InvalidOperationException("Existing legacy preferences are unavailable.");
            Own(preferences);
            RequireCacheMatches(preferences, verifyCurrent);
            var editor = preferences.Edit()
                ?? throw new InvalidOperationException("Legacy secure preferences editor is unavailable.");
            Own(editor);
            RequireCacheMatches(preferences, verifyCurrent);
            // Native raw preferences contain the encrypted name, never the logical key.
            var returnedEditor = editor.Remove(_encryptedKey!);
            Own(returnedEditor);
            RequireCacheMatches(preferences, verifyCurrent);
            if (!editor.Commit())
                throw new InvalidOperationException("Legacy secure preference removal was not persisted.");
            _removed = true;
            RequireUnchanged(verifyCurrent);
            RequireCacheMatches(preferences, verifyCurrent);
            return true;
        }

        private void RequireCacheMatches(ISharedPreferences preferences, Action verifyCurrent)
            => AndroidSecureStorageService.RequireCacheMatches(preferences, _snapshot,
                () => RequireUnchanged(verifyCurrent), Own, removedStringKey: _removed ? _encryptedKey : null);

        private void RequireUnchanged(Action verifyCurrent)
        {
            if (_closed) throw new ObjectDisposedException(nameof(ExistingOperation));
            verifyCurrent();
            var current = AndroidReadOnlyPreferenceSnapshot.Read(_owner._originalDataDirectory, PreferencesFileName);
            if (!_snapshot.HasSameEntries(current, _removed ? _encryptedKey : null))
                throw new ProtectedStorageUnavailableException("The original legacy entries changed. Keep their original files.",
                    new InvalidDataException("Original legacy snapshot correspondence was lost."));
            verifyCurrent();
        }

        private void Own(IDisposable? resource)
        {
            if (resource is not null && !_resources.Any(existing => ReferenceEquals(existing, resource)))
                _resources.Insert(0, resource); // Close each returned wrapper once, in reverse acquisition order.
        }

        internal void DisposePreservingFailure(Exception? primary)
        {
            if (_closed) return;
            _closed = true;
            _keyAead = null;
            _valueAead = null;
            AuthenticatedValue = null;
            IsAndroidXNullSentinel = false;
            AndroidSecureStorageService.DisposePreservingFailure(primary, _resources.ToArray());
        }

        public override string ToString() => nameof(ExistingOperation);
    }
}
