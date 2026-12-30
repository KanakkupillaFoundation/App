using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Desktop.Services.Startup;
using RequestText = Innvt.Framework.Abstractions.Security.SecureStorageRequestText;

namespace Kanakkupilla.Platform.Desktop.Services.MacOS;

/// <summary>Explicit key custody mode resolved from macOS code-signature state.</summary>
internal enum MacOsKeyCustodyMode
{
    LocalAdHocKeyCustody0600,
    AppleDataProtectionKeychain,
}

/// <summary>Verified runtime code-signature metadata for the active process.</summary>
internal sealed record MacOsCodeSignatureInfo(
    bool IsMacOs,
    bool IsAdHocSigned,
    string? TeamIdentifier,
    bool HasKeychainAccessGroupsEntitlement);

/// <summary>Testable client boundary for modern Apple Data Protection Keychain operations.</summary>
internal interface IAppleDataProtectionKeychainClient
{
    bool TryReadMasterKey(string service, string account, out byte[]? keyBytes, out int osStatus);
    int SaveMasterKey(string service, string account, byte[] keyBytes);
    int DeleteMasterKey(string service, string account);
}

internal sealed class MacOsKeychainSecureStorageService
    : ISecureStorageService, IExistingSecureStorageDiscovery, IOriginalDarwinProviderGateSource
{
    internal const string MasterKekAccountName = "master_kek_v1";
    internal const int ErrSecSuccess = 0;
    internal const int ErrSecUserCanceled = -128;
    internal const int ErrSecAuthFailed = -25293;
    internal const int ErrSecDuplicateItem = -25299;
    internal const int ErrSecItemNotFound = -25300;
    internal const int ErrSecInteractionNotAllowed = -25308;

    private const int MasterKeyByteLength = 32;
    private const int NonceByteLength = 12;
    private const int TagByteLength = 16;
    private const int MaxVaultFileBytes = 4 * 1024 * 1024;
    private const int MaxDiscoveryValueBytes = 1024 * 1024;
    private const string DefaultServiceName = "com.kanakkupilla.desktop";

    private static readonly byte[] VaultMagicHeader = "KP_MAC_VAULT_V1\0"u8.ToArray();
    private static readonly byte[] LocalKekMagicHeader = "KP_MAC_KEK_V1\0\0\0"u8.ToArray();

    private readonly string _serviceName;
    private readonly string _dataDirectory;
    private readonly string _vaultPath;
    private readonly string _localKeyPath;
    private readonly string? _legacyStoragePath;
    private readonly byte[] _associatedData;
    private readonly OriginalMacKeychainProviderGate _gate;
    private readonly IAppleDataProtectionKeychainClient _appleKeychainClient;
    private readonly Func<bool> _isMainThread;

    private byte[]? _cachedMasterKek;
    private bool _keychainAccessRefused;
    private int _refusedOsStatus;

    public MacOsKeychainSecureStorageService()
        : this(CreateDefaultNames())
    {
    }

    public MacOsKeychainSecureStorageService(DesktopStorageNames names)
        : this(names, codeSignatureProbe: null, appleKeychainClient: null, isMainThread: null)
    {
    }

    internal MacOsKeychainSecureStorageService(
        DesktopStorageNames names,
        Func<MacOsCodeSignatureInfo>? codeSignatureProbe,
        IAppleDataProtectionKeychainClient? appleKeychainClient = null,
        Func<bool>? isMainThread = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        _gate = new OriginalMacKeychainProviderGate(this);
        _serviceName = names.MacKeychainService;
        _dataDirectory = names.DataDirectory;
        _vaultPath = Path.Combine(_dataDirectory, "secure-storage.mac.v1.vault");
        _localKeyPath = Path.Combine(_dataDirectory, "secure-storage.mac.v1.key");
        _legacyStoragePath = names.LegacyStoragePath;
        _associatedData = Encoding.UTF8.GetBytes($"kp.mac.v1|{_serviceName}");
        _appleKeychainClient = appleKeychainClient ?? NativeAppleDataProtectionKeychainClient.Instance;
        _isMainThread = isMainThread ?? IsCurrentMacMainThread;

        var signatureInfo = (codeSignatureProbe ?? ProbeCurrentProcessCodeSignature)();
        CustodyMode = ResolveCustodyMode(signatureInfo);
    }

    public MacOsKeyCustodyMode CustodyMode { get; }

    public string CustodyStatusDescription => CustodyMode == MacOsKeyCustodyMode.AppleDataProtectionKeychain
        ? "AppleDataProtectionKeychain"
        : "LocalAdHocKeyCustody0600";

    internal string VaultPath => _vaultPath;
    internal string LocalKeyPath => _localKeyPath;

    OriginalMacKeychainProviderGate.Borrow IOriginalDarwinProviderGateSource.CaptureOriginalProviderGateOnce()
        => _gate.CaptureOriginalBorrowOnce(this);

    public async Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
    {
        ValidateRequestedKey(key);
        var hasLegacyValues = LegacySecureStorageMigration.HasExistingValues(_legacyStoragePath);
        var value = await QueryExistingAsync(key, strictEncoding: true).ConfigureAwait(false);
        return value is not null ? SecureStorageDiscoveryResult.Existing(value)
            : hasLegacyValues ? SecureStorageDiscoveryResult.LegacyUpgradeRequired()
            : SecureStorageDiscoveryResult.Absent();
    }

    public Task<string?> GetAsync(string key)
        => QueryExistingAsync(key, strictEncoding: false);

    public Task SetAsync(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _ = RequestText.GetUtf8ByteCount(key);
        _ = RequestText.GetUtf8ByteCount(value);

        return _gate.RunSynchronousCall(this, () =>
        {
            var values = LoadValues();
            values[key] = value;
            SaveValues(values);
            return Task.CompletedTask;
        });
    }

    public Task<bool> RemoveAsync(string key)
    {
        ValidateRequestedKey(key);

        return _gate.RunSynchronousCall(this, () =>
        {
            if (!File.Exists(_vaultPath))
            {
                if (CustodyMode == MacOsKeyCustodyMode.LocalAdHocKeyCustody0600 && File.Exists(_localKeyPath))
                    _ = ReadLocalAdHocMasterKey();
                return Task.FromResult(false);
            }

            var values = LoadValues();
            if (!values.Remove(key))
                return Task.FromResult(false);

            SaveValues(values);
            return Task.FromResult(true);
        });
    }

    internal static MacOsKeyCustodyMode ResolveCustodyMode(MacOsCodeSignatureInfo signatureInfo)
    {
        ArgumentNullException.ThrowIfNull(signatureInfo);
        // Apple Data Protection Keychain is admitted only when running on macOS with a non-ad-hoc
        // Apple Developer ID / App Store Team ID AND an explicit keychain-access-groups entitlement.
        if (signatureInfo.IsMacOs
            && !signatureInfo.IsAdHocSigned
            && !string.IsNullOrWhiteSpace(signatureInfo.TeamIdentifier)
            && signatureInfo.HasKeychainAccessGroupsEntitlement)
        {
            return MacOsKeyCustodyMode.AppleDataProtectionKeychain;
        }

        return MacOsKeyCustodyMode.LocalAdHocKeyCustody0600;
    }

    private Task<string?> QueryExistingAsync(string key, bool strictEncoding)
    {
        ValidateRequestedKey(key);

        return _gate.RunSynchronousCall(this, () =>
        {
            var values = LoadValues();
            if (!values.TryGetValue(key, out var value))
                return Task.FromResult<string?>(null);

            if (strictEncoding && RequestText.GetUtf8ByteCount(value) > MaxDiscoveryValueBytes)
            {
                throw new ProtectedStorageUnavailableException(
                    "Existing protected storage exceeds its discovery bound.",
                    new InvalidDataException("Protected value exceeds the discovery bound."));
            }

            return Task.FromResult<string?>(value);
        });
    }

    private Dictionary<string, string> LoadValues()
    {
        ThrowIfCustodyRefused();
        EnsureNotSymlink(_dataDirectory, "data directory");
        EnsureNotSymlink(_vaultPath, "storage vault");

        if (!File.Exists(_vaultPath))
        {
            if (CustodyMode == MacOsKeyCustodyMode.LocalAdHocKeyCustody0600 && File.Exists(_localKeyPath))
                _ = ReadLocalAdHocMasterKey();
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] rawVault;
        try
        {
            rawVault = ReadBoundedFile(_vaultPath, MaxVaultFileBytes, "storage vault");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var minSize = VaultMagicHeader.Length + NonceByteLength + TagByteLength + sizeof(int);
        if (rawVault.Length < minSize)
            throw Unavailable("Protected storage vault is corrupt.", new InvalidDataException("Vault header truncated."));

        if (!rawVault.AsSpan(0, VaultMagicHeader.Length).SequenceEqual(VaultMagicHeader))
            throw Unavailable("Protected storage vault has an invalid format.", new InvalidDataException("Vault magic mismatch."));

        var offset = VaultMagicHeader.Length;
        var nonce = rawVault.AsSpan(offset, NonceByteLength);
        offset += NonceByteLength;
        var tag = rawVault.AsSpan(offset, TagByteLength);
        offset += TagByteLength;
        var ciphertextLength = BitConverter.ToInt32(rawVault.AsSpan(offset, sizeof(int)));
        offset += sizeof(int);

        if (ciphertextLength < 0 || offset + ciphertextLength != rawVault.Length)
            throw Unavailable("Protected storage vault length is invalid.", new InvalidDataException("Vault payload length mismatch."));

        var ciphertext = rawVault.AsSpan(offset, ciphertextLength);
        var masterKey = EnsureMasterKeyForExistingVault();
        var plaintext = new byte[ciphertextLength];
        try
        {
            using var aesGcm = new AesGcm(masterKey, TagByteLength);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, _associatedData);

            var values = JsonSerializer.Deserialize(plaintext, DesktopJsonContext.Default.DictionaryStringString)
                ?? throw new InvalidDataException("Protected storage payload was null.");
            var validated = new Dictionary<string, string>(values.Count, StringComparer.Ordinal);
            foreach (var entry in values)
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null || !validated.TryAdd(entry.Key, entry.Value))
                    throw new InvalidDataException("Protected storage contains an invalid or duplicate entry.");
            }
            return validated;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidDataException)
        {
            throw Unavailable("Protected storage could not be decrypted. Existing files were retained.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private void SaveValues(Dictionary<string, string> values)
    {
        ThrowIfCustodyRefused();
        EnsureDataDirectoryExists();
        var masterKey = EnsureOrCreateMasterKeyForWrite(vaultExists: File.Exists(_vaultPath));

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(values, DesktopJsonContext.Default.DictionaryStringString);
        var nonce = RandomNumberGenerator.GetBytes(NonceByteLength);
        var tag = new byte[TagByteLength];
        var ciphertext = new byte[plaintext.Length];
        var envelope = new byte[VaultMagicHeader.Length + NonceByteLength + TagByteLength + sizeof(int) + ciphertext.Length];

        try
        {
            using (var aesGcm = new AesGcm(masterKey, TagByteLength))
                aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, _associatedData);

            var cursor = 0;
            VaultMagicHeader.CopyTo(envelope.AsSpan(cursor));
            cursor += VaultMagicHeader.Length;
            nonce.CopyTo(envelope.AsSpan(cursor));
            cursor += NonceByteLength;
            tag.CopyTo(envelope.AsSpan(cursor));
            cursor += TagByteLength;
            BitConverter.TryWriteBytes(envelope.AsSpan(cursor, sizeof(int)), ciphertext.Length);
            cursor += sizeof(int);
            ciphertext.CopyTo(envelope.AsSpan(cursor));

            WriteAtomic0600(_vaultPath, envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(tag);
            CryptographicOperations.ZeroMemory(envelope);
        }
    }

    private byte[] EnsureMasterKeyForExistingVault()
    {
        if (_cachedMasterKek is { Length: MasterKeyByteLength } cached)
            return cached;

        ThrowIfCustodyRefused();

        if (CustodyMode == MacOsKeyCustodyMode.LocalAdHocKeyCustody0600)
        {
            var localKey = ReadLocalAdHocMasterKey();
            _cachedMasterKek = localKey;
            return localKey;
        }

        EnsureOffUiThreadForKeychain();
        if (!_appleKeychainClient.TryReadMasterKey(_serviceName, MasterKekAccountName, out var keyBytes, out var status))
        {
            if (IsUserRefusalStatus(status))
                LatchCustodyRefusal(status);
            throw Unavailable(
                "Protected storage key is unavailable in Apple Data Protection Keychain.",
                new InvalidOperationException($"Apple Data Protection Keychain query failed with status {status}."));
        }

        if (keyBytes is null || keyBytes.Length != MasterKeyByteLength)
        {
            if (keyBytes is not null) CryptographicOperations.ZeroMemory(keyBytes);
            throw Unavailable(
                "Protected storage key is invalid.",
                new InvalidDataException("Master key length mismatch."));
        }

        _cachedMasterKek = keyBytes;
        return keyBytes;
    }

    private byte[] EnsureOrCreateMasterKeyForWrite(bool vaultExists)
    {
        if (_cachedMasterKek is { Length: MasterKeyByteLength } cached)
            return cached;

        ThrowIfCustodyRefused();

        if (CustodyMode == MacOsKeyCustodyMode.LocalAdHocKeyCustody0600)
        {
            if (File.Exists(_localKeyPath))
            {
                var existing = ReadLocalAdHocMasterKey();
                _cachedMasterKek = existing;
                return existing;
            }

            if (vaultExists)
                throw Unavailable(
                    "Protected storage custody key is missing while an encrypted vault exists.",
                    new FileNotFoundException("Ad-hoc custody key file is missing.", _localKeyPath));

            var created = RandomNumberGenerator.GetBytes(MasterKeyByteLength);
            var keyDocument = new byte[LocalKekMagicHeader.Length + MasterKeyByteLength];
            try
            {
                LocalKekMagicHeader.CopyTo(keyDocument.AsSpan(0));
                created.CopyTo(keyDocument.AsSpan(LocalKekMagicHeader.Length));
                WriteAtomic0600(_localKeyPath, keyDocument);
                _cachedMasterKek = created;
                return created;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(created);
                throw;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(keyDocument);
            }
        }

        EnsureOffUiThreadForKeychain();
        if (_appleKeychainClient.TryReadMasterKey(_serviceName, MasterKekAccountName, out var existingAppleKey, out var readStatus))
        {
            if (existingAppleKey is null || existingAppleKey.Length != MasterKeyByteLength)
            {
                if (existingAppleKey is not null) CryptographicOperations.ZeroMemory(existingAppleKey);
                throw Unavailable(
                    "Protected storage key is invalid.",
                    new InvalidDataException("Apple Data Protection Keychain master key length mismatch."));
            }

            _cachedMasterKek = existingAppleKey;
            return existingAppleKey;
        }

        if (IsUserRefusalStatus(readStatus))
            LatchCustodyRefusal(readStatus);

        if (readStatus != ErrSecItemNotFound)
        {
            throw Unavailable(
                "Protected storage is unavailable. Reopen the app after restoring access to protected storage.",
                new InvalidOperationException($"Apple Data Protection Keychain read failed with status {readStatus}."));
        }

        if (vaultExists)
        {
            throw Unavailable(
                "Protected storage key is missing while an encrypted vault exists.",
                new InvalidOperationException("Apple Data Protection Keychain master key was not found."));
        }

        var generated = RandomNumberGenerator.GetBytes(MasterKeyByteLength);
        var saveStatus = _appleKeychainClient.SaveMasterKey(_serviceName, MasterKekAccountName, generated);
        if (saveStatus != ErrSecSuccess)
        {
            CryptographicOperations.ZeroMemory(generated);
            if (IsUserRefusalStatus(saveStatus))
                LatchCustodyRefusal(saveStatus);
            if (saveStatus == ErrSecDuplicateItem)
            {
                throw Unavailable(
                    "Protected storage changed during this operation. Close other copies and reopen the app.",
                    new InvalidOperationException("The Data Protection Keychain master key was created concurrently."));
            }

            throw Unavailable(
                "Protected storage could not save its master key.",
                new InvalidOperationException($"Apple Data Protection Keychain add failed with status {saveStatus}."));
        }

        _cachedMasterKek = generated;
        return generated;
    }

    private byte[] ReadLocalAdHocMasterKey()
    {
        EnsureNotSymlink(_localKeyPath, "local custody key");
        byte[] raw;
        try
        {
            raw = ReadBoundedFile(_localKeyPath, LocalKekMagicHeader.Length + MasterKeyByteLength, "local custody key");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw Unavailable("Protected storage custody key is missing.", ex);
        }

        if (raw.Length != LocalKekMagicHeader.Length + MasterKeyByteLength
            || !raw.AsSpan(0, LocalKekMagicHeader.Length).SequenceEqual(LocalKekMagicHeader))
        {
            CryptographicOperations.ZeroMemory(raw);
            throw Unavailable(
                "Protected storage custody key is corrupt.",
                new InvalidDataException("Local custody key format is invalid."));
        }

        var key = new byte[MasterKeyByteLength];
        raw.AsSpan(LocalKekMagicHeader.Length, MasterKeyByteLength).CopyTo(key);
        CryptographicOperations.ZeroMemory(raw);
        return key;
    }

    private void EnsureDataDirectoryExists()
    {
        EnsureNotSymlink(_dataDirectory, "data directory");
        try
        {
            if (Directory.Exists(_dataDirectory))
                return;

            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(
                    _dataDirectory,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            else
            {
                Directory.CreateDirectory(_dataDirectory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unavailable("Protected storage directory could not be prepared.", ex);
        }
    }

    private static byte[] ReadBoundedFile(string path, int maxBytes, string description)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > maxBytes)
            {
                throw Unavailable(
                    $"Protected {description} exceeds its size bound.",
                    new InvalidDataException($"File {Path.GetFileName(path)} exceeds {maxBytes} bytes."));
            }

            var length = checked((int)stream.Length);
            var buffer = new byte[length];
            stream.ReadExactly(buffer);
            return buffer;
        }
        catch (ProtectedStorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unavailable($"Protected {description} could not be read. Existing files were retained.", ex);
        }
    }

    private static void WriteAtomic0600(string targetPath, byte[] bytes)
    {
        EnsureNotSymlink(targetPath, Path.GetFileName(targetPath));
        var temporaryPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        Exception? failure = null;
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

            using (var stream = new FileStream(temporaryPath, options))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var unavailable = Unavailable("Protected storage could not finish its update.", ex);
            failure = unavailable;
            throw unavailable;
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try { File.Delete(temporaryPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (failure is null)
                    throw Unavailable("Protected storage could not finish update cleanup.", ex);
                failure.Data["ProtectedStorageTemporaryCleanupFailure"] = ex;
            }
        }
    }

    private static void EnsureNotSymlink(string path, string description)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).LinkTarget is not null)
                throw Unavailable($"Protected {description} cannot be a symbolic link.", new IOException("Symbolic link refused."));
            if (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is not null)
                throw Unavailable($"Protected {description} cannot be a symbolic link.", new IOException("Symbolic link refused."));
        }
        catch (ProtectedStorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unavailable($"Protected {description} metadata could not be verified.", ex);
        }
    }

    private void ThrowIfCustodyRefused()
    {
        if (_keychainAccessRefused)
        {
            throw Unavailable(
                "Protected storage access was denied for this session. Reopen the app to try again.",
                new InvalidOperationException($"Apple Data Protection Keychain access remained latched off after status {_refusedOsStatus}."));
        }
    }

    private void LatchCustodyRefusal(int status)
    {
        _keychainAccessRefused = true;
        _refusedOsStatus = status;
        throw Unavailable(
            "Protected storage access was denied for this session. Reopen the app to try again.",
            new InvalidOperationException($"Apple Data Protection Keychain denied with status {status}."));
    }

    private void EnsureOffUiThreadForKeychain()
    {
        if (_isMainThread())
        {
            throw Unavailable(
                "Protected storage Keychain access is not permitted synchronously on the macOS UI thread.",
                new InvalidOperationException("Blocking macOS Keychain access was rejected on the main thread."));
        }
    }

    private static bool IsUserRefusalStatus(int status)
        => status is ErrSecUserCanceled or ErrSecAuthFailed or ErrSecInteractionNotAllowed;

    private static void ValidateRequestedKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = RequestText.GetUtf8ByteCount(key);
    }

    private static DesktopStorageNames CreateDefaultNames()
    {
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localApplicationData) && Path.IsPathFullyQualified(localApplicationData))
            return DesktopStorageNames.Installed(localApplicationData);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var baseDir = !string.IsNullOrWhiteSpace(home) && Path.IsPathFullyQualified(home)
            ? home
            : Path.GetTempPath();
        return DesktopStorageNames.Installed(Path.GetFullPath(baseDir));
    }

    private static ProtectedStorageUnavailableException Unavailable(string message, Exception inner)
        => new(message, inner);

    private static MacOsCodeSignatureInfo ProbeCurrentProcessCodeSignature()
    {
        if (!OperatingSystem.IsMacOS())
            return new MacOsCodeSignatureInfo(IsMacOs: false, IsAdHocSigned: true, TeamIdentifier: null, HasKeychainAccessGroupsEntitlement: false);

        IntPtr code = IntPtr.Zero;
        IntPtr info = IntPtr.Zero;
        try
        {
            if (SecCodeCopySelf(0, out code) != ErrSecSuccess || code == IntPtr.Zero)
                return new MacOsCodeSignatureInfo(IsMacOs: true, IsAdHocSigned: true, TeamIdentifier: null, HasKeychainAccessGroupsEntitlement: false);

            const uint kSecCSSigningInformation = 1u << 1;
            const long kSecCodeSignatureAdhoc = 0x0002;
            if (SecCodeCopySigningInformation(code, kSecCSSigningInformation, out info) != ErrSecSuccess || info == IntPtr.Zero)
                return new MacOsCodeSignatureInfo(IsMacOs: true, IsAdHocSigned: true, TeamIdentifier: null, HasKeychainAccessGroupsEntitlement: false);

            var symbols = AppleSecuritySymbols.Instance;
            var isAdHoc = true;
            if (CFDictionaryGetValueIfPresent(info, symbols.SecCodeInfoFlags, out var flagsRef)
                && flagsRef != IntPtr.Zero
                && CFGetTypeID(flagsRef) == CFNumberGetTypeID()
                && CFNumberGetValue(flagsRef, kCFNumberSInt64Type, out var flags))
            {
                isAdHoc = (flags & kSecCodeSignatureAdhoc) != 0;
            }

            string? teamIdentifier = null;
            if (CFDictionaryGetValueIfPresent(info, symbols.SecCodeInfoTeamIdentifier, out var teamRef)
                && teamRef != IntPtr.Zero
                && CFGetTypeID(teamRef) == CFStringGetTypeID())
            {
                teamIdentifier = ReadCfString(teamRef);
            }

            var hasKeychainAccessGroups = false;
            if (CFDictionaryGetValueIfPresent(info, symbols.SecCodeInfoEntitlementsDict, out var entRef)
                && entRef != IntPtr.Zero
                && CFGetTypeID(entRef) == CFDictionaryGetTypeID())
            {
                var groupsKey = CreateCfString("keychain-access-groups");
                try
                {
                    if (groupsKey != IntPtr.Zero
                        && CFDictionaryGetValueIfPresent(entRef, groupsKey, out var groupsVal)
                        && groupsVal != IntPtr.Zero
                        && CFGetTypeID(groupsVal) == CFArrayGetTypeID()
                        && CFArrayGetCount(groupsVal) > 0)
                    {
                        hasKeychainAccessGroups = true;
                    }
                }
                finally
                {
                    ReleaseCf(groupsKey);
                }
            }

            return new MacOsCodeSignatureInfo(
                IsMacOs: true,
                IsAdHocSigned: isAdHoc,
                TeamIdentifier: teamIdentifier,
                HasKeychainAccessGroupsEntitlement: hasKeychainAccessGroups);
        }
        catch
        {
            // Never elevate to legacy keychain if signature metadata inspection cannot succeed.
            return new MacOsCodeSignatureInfo(IsMacOs: true, IsAdHocSigned: true, TeamIdentifier: null, HasKeychainAccessGroupsEntitlement: false);
        }
        finally
        {
            ReleaseCf(info);
            ReleaseCf(code);
        }
    }

    private static bool IsCurrentMacMainThread()
        => OperatingSystem.IsMacOS() && pthread_main_np() != 0;

    private sealed class NativeAppleDataProtectionKeychainClient : IAppleDataProtectionKeychainClient
    {
        public static readonly NativeAppleDataProtectionKeychainClient Instance = new();

        public bool TryReadMasterKey(string service, string account, out byte[]? keyBytes, out int osStatus)
        {
            keyBytes = null;
            if (!OperatingSystem.IsMacOS())
            {
                osStatus = ErrSecItemNotFound;
                return false;
            }

            var symbols = AppleSecuritySymbols.Instance;
            IntPtr serviceRef = IntPtr.Zero;
            IntPtr accountRef = IntPtr.Zero;
            IntPtr query = IntPtr.Zero;
            IntPtr result = IntPtr.Zero;
            try
            {
                serviceRef = CreateCfString(service);
                accountRef = CreateCfString(account);
                query = CreateMutableDictionary(symbols);
                CFDictionarySetValue(query, symbols.SecClass, symbols.SecClassGenericPassword);
                CFDictionarySetValue(query, symbols.SecUseDataProtectionKeychain, symbols.CfBooleanTrue);
                CFDictionarySetValue(query, symbols.SecAttrService, serviceRef);
                CFDictionarySetValue(query, symbols.SecAttrAccount, accountRef);
                CFDictionarySetValue(query, symbols.SecReturnData, symbols.CfBooleanTrue);
                CFDictionarySetValue(query, symbols.SecMatchLimit, symbols.SecMatchLimitOne);

                osStatus = SecItemCopyMatching(query, out result);
                if (osStatus != ErrSecSuccess || result == IntPtr.Zero || CFGetTypeID(result) != CFDataGetTypeID())
                    return false;

                var length = checked((int)CFDataGetLength(result));
                var ptr = CFDataGetBytePtr(result);
                if (length <= 0 || ptr == IntPtr.Zero)
                    return false;

                keyBytes = new byte[length];
                Marshal.Copy(ptr, keyBytes, 0, length);
                return true;
            }
            finally
            {
                ReleaseCf(result);
                ReleaseCf(query);
                ReleaseCf(accountRef);
                ReleaseCf(serviceRef);
            }
        }

        public int SaveMasterKey(string service, string account, byte[] keyBytes)
        {
            if (!OperatingSystem.IsMacOS())
                return ErrSecItemNotFound;

            var symbols = AppleSecuritySymbols.Instance;
            IntPtr serviceRef = IntPtr.Zero;
            IntPtr accountRef = IntPtr.Zero;
            IntPtr dataRef = IntPtr.Zero;
            IntPtr attributes = IntPtr.Zero;
            IntPtr result = IntPtr.Zero;
            try
            {
                serviceRef = CreateCfString(service);
                accountRef = CreateCfString(account);
                dataRef = CFDataCreate(IntPtr.Zero, keyBytes, keyBytes.Length);
                attributes = CreateMutableDictionary(symbols);
                CFDictionarySetValue(attributes, symbols.SecClass, symbols.SecClassGenericPassword);
                CFDictionarySetValue(attributes, symbols.SecUseDataProtectionKeychain, symbols.CfBooleanTrue);
                CFDictionarySetValue(attributes, symbols.SecAttrService, serviceRef);
                CFDictionarySetValue(attributes, symbols.SecAttrAccount, accountRef);
                CFDictionarySetValue(attributes, symbols.SecAttrAccessible, symbols.SecAttrAccessibleWhenUnlockedThisDeviceOnly);
                CFDictionarySetValue(attributes, symbols.SecValueData, dataRef);

                return SecItemAdd(attributes, out result);
            }
            finally
            {
                ReleaseCf(result);
                ReleaseCf(attributes);
                ReleaseCf(dataRef);
                ReleaseCf(accountRef);
                ReleaseCf(serviceRef);
            }
        }

        public int DeleteMasterKey(string service, string account)
        {
            if (!OperatingSystem.IsMacOS())
                return ErrSecItemNotFound;

            var symbols = AppleSecuritySymbols.Instance;
            IntPtr serviceRef = IntPtr.Zero;
            IntPtr accountRef = IntPtr.Zero;
            IntPtr query = IntPtr.Zero;
            try
            {
                serviceRef = CreateCfString(service);
                accountRef = CreateCfString(account);
                query = CreateMutableDictionary(symbols);
                CFDictionarySetValue(query, symbols.SecClass, symbols.SecClassGenericPassword);
                CFDictionarySetValue(query, symbols.SecUseDataProtectionKeychain, symbols.CfBooleanTrue);
                CFDictionarySetValue(query, symbols.SecAttrService, serviceRef);
                CFDictionarySetValue(query, symbols.SecAttrAccount, accountRef);
                return SecItemDelete(query);
            }
            finally
            {
                ReleaseCf(query);
                ReleaseCf(accountRef);
                ReleaseCf(serviceRef);
            }
        }
    }

    private sealed class AppleSecuritySymbols
    {
        public static readonly AppleSecuritySymbols Instance = new();

        public IntPtr CfTypeDictionaryKeyCallBacks { get; }
        public IntPtr CfTypeDictionaryValueCallBacks { get; }
        public IntPtr CfBooleanTrue { get; }

        public IntPtr SecClass { get; }
        public IntPtr SecClassGenericPassword { get; }
        public IntPtr SecAttrService { get; }
        public IntPtr SecAttrAccount { get; }
        public IntPtr SecAttrAccessible { get; }
        public IntPtr SecAttrAccessibleWhenUnlockedThisDeviceOnly { get; }
        public IntPtr SecUseDataProtectionKeychain { get; }
        public IntPtr SecValueData { get; }
        public IntPtr SecReturnData { get; }
        public IntPtr SecMatchLimit { get; }
        public IntPtr SecMatchLimitOne { get; }

        public IntPtr SecCodeInfoFlags { get; }
        public IntPtr SecCodeInfoTeamIdentifier { get; }
        public IntPtr SecCodeInfoEntitlementsDict { get; }

        private AppleSecuritySymbols()
        {
            var cfHandle = NativeLibrary.Load(CoreFoundationFramework);
            var secHandle = NativeLibrary.Load(SecurityFramework);

            CfTypeDictionaryKeyCallBacks = NativeLibrary.GetExport(cfHandle, "kCFTypeDictionaryKeyCallBacks");
            CfTypeDictionaryValueCallBacks = NativeLibrary.GetExport(cfHandle, "kCFTypeDictionaryValueCallBacks");
            CfBooleanTrue = ReadExportedPtr(cfHandle, "kCFBooleanTrue");

            SecClass = ReadExportedPtr(secHandle, "kSecClass");
            SecClassGenericPassword = ReadExportedPtr(secHandle, "kSecClassGenericPassword");
            SecAttrService = ReadExportedPtr(secHandle, "kSecAttrService");
            SecAttrAccount = ReadExportedPtr(secHandle, "kSecAttrAccount");
            SecAttrAccessible = ReadExportedPtr(secHandle, "kSecAttrAccessible");
            SecAttrAccessibleWhenUnlockedThisDeviceOnly = ReadExportedPtr(secHandle, "kSecAttrAccessibleWhenUnlockedThisDeviceOnly");
            SecUseDataProtectionKeychain = ReadExportedPtr(secHandle, "kSecUseDataProtectionKeychain");
            SecValueData = ReadExportedPtr(secHandle, "kSecValueData");
            SecReturnData = ReadExportedPtr(secHandle, "kSecReturnData");
            SecMatchLimit = ReadExportedPtr(secHandle, "kSecMatchLimit");
            SecMatchLimitOne = ReadExportedPtr(secHandle, "kSecMatchLimitOne");

            SecCodeInfoFlags = ReadExportedPtr(secHandle, "kSecCodeInfoFlags");
            SecCodeInfoTeamIdentifier = ReadExportedPtr(secHandle, "kSecCodeInfoTeamIdentifier");
            SecCodeInfoEntitlementsDict = ReadExportedPtr(secHandle, "kSecCodeInfoEntitlementsDict");
        }

        private static IntPtr ReadExportedPtr(IntPtr library, string symbol)
            => Marshal.ReadIntPtr(NativeLibrary.GetExport(library, symbol));
    }

    private const uint KCFStringEncodingUtf8 = 0x08000100;
    private const nint kCFNumberSInt64Type = 4;
    private const string SecurityFramework =
        "/System/Library/Frameworks/Security.framework/Versions/Current/Security";
    private const string CoreFoundationFramework =
        "/System/Library/Frameworks/CoreFoundation.framework/Versions/Current/CoreFoundation";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    private static IntPtr CreateMutableDictionary(AppleSecuritySymbols symbols)
        => CFDictionaryCreateMutable(
            IntPtr.Zero,
            0,
            symbols.CfTypeDictionaryKeyCallBacks,
            symbols.CfTypeDictionaryValueCallBacks);

    private static IntPtr CreateCfString(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return CFStringCreateWithBytes(IntPtr.Zero, bytes, bytes.Length, KCFStringEncodingUtf8, isExternalRepresentation: false);
    }

    private static string? ReadCfString(IntPtr cfString)
    {
        var length = CFStringGetLength(cfString);
        var maxBytes = checked((int)CFStringGetMaximumSizeForEncoding(length, KCFStringEncodingUtf8) + 1);
        var buffer = new byte[Math.Max(maxBytes, 1)];
        if (!CFStringGetCString(cfString, buffer, buffer.Length, KCFStringEncodingUtf8))
            return null;
        var nullIndex = Array.IndexOf(buffer, (byte)0);
        var count = nullIndex >= 0 ? nullIndex : buffer.Length;
        return Encoding.UTF8.GetString(buffer, 0, count);
    }

    private static void ReleaseCf(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
            CFRelease(handle);
    }

    [DllImport(LibSystem)]
    private static extern int pthread_main_np();

    [DllImport(SecurityFramework)]
    private static extern int SecCodeCopySelf(uint flags, out IntPtr code);

    [DllImport(SecurityFramework)]
    private static extern int SecCodeCopySigningInformation(IntPtr code, uint flags, out IntPtr information);

    [DllImport(SecurityFramework)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(SecurityFramework)]
    private static extern int SecItemAdd(IntPtr attributes, out IntPtr result);

    [DllImport(SecurityFramework)]
    private static extern int SecItemDelete(IntPtr query);

    [DllImport(CoreFoundationFramework)]
    private static extern void CFRelease(IntPtr value);

    [DllImport(CoreFoundationFramework)]
    private static extern nuint CFGetTypeID(IntPtr cf);

    [DllImport(CoreFoundationFramework)]
    private static extern nuint CFNumberGetTypeID();

    [DllImport(CoreFoundationFramework)]
    private static extern nuint CFStringGetTypeID();

    [DllImport(CoreFoundationFramework)]
    private static extern nuint CFArrayGetTypeID();

    [DllImport(CoreFoundationFramework)]
    private static extern nuint CFDictionaryGetTypeID();

    [DllImport(CoreFoundationFramework)]
    private static extern nuint CFDataGetTypeID();

    [DllImport(CoreFoundationFramework)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFNumberGetValue(IntPtr number, nint theType, out long value);

    [DllImport(CoreFoundationFramework)]
    private static extern IntPtr CFDictionaryCreateMutable(
        IntPtr allocator,
        nint capacity,
        IntPtr keyCallBacks,
        IntPtr valueCallBacks);

    [DllImport(CoreFoundationFramework)]
    private static extern void CFDictionarySetValue(IntPtr dict, IntPtr key, IntPtr value);

    [DllImport(CoreFoundationFramework)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFDictionaryGetValueIfPresent(IntPtr dict, IntPtr key, out IntPtr value);

    [DllImport(CoreFoundationFramework)]
    private static extern IntPtr CFStringCreateWithBytes(
        IntPtr alloc,
        byte[] bytes,
        nint numBytes,
        uint encoding,
        [MarshalAs(UnmanagedType.U1)] bool isExternalRepresentation);

    [DllImport(CoreFoundationFramework)]
    private static extern nint CFStringGetLength(IntPtr theString);

    [DllImport(CoreFoundationFramework)]
    private static extern nint CFStringGetMaximumSizeForEncoding(nint length, uint encoding);

    [DllImport(CoreFoundationFramework)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFStringGetCString(IntPtr theString, byte[] buffer, nint bufferSize, uint encoding);

    [DllImport(CoreFoundationFramework)]
    private static extern nint CFArrayGetCount(IntPtr theArray);

    [DllImport(CoreFoundationFramework)]
    private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);

    [DllImport(CoreFoundationFramework)]
    private static extern nint CFDataGetLength(IntPtr theData);

    [DllImport(CoreFoundationFramework)]
    private static extern IntPtr CFDataGetBytePtr(IntPtr theData);
}
