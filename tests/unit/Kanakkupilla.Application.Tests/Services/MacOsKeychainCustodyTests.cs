using System.Text;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Desktop.Services.MacOS;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class MacOsKeychainCustodyTests
{
    [Theory]
    [InlineData(true, true, "TEAM123456", true, "LocalAdHocKeyCustody0600")]
    [InlineData(true, false, null, true, "LocalAdHocKeyCustody0600")]
    [InlineData(true, false, "   ", true, "LocalAdHocKeyCustody0600")]
    [InlineData(true, false, "TEAM123456", false, "LocalAdHocKeyCustody0600")]
    [InlineData(false, false, "TEAM123456", true, "LocalAdHocKeyCustody0600")]
    [InlineData(true, false, "TEAM123456", true, "AppleDataProtectionKeychain")]
    public void Code_signature_mode_resolves_conservatively_to_avoid_legacy_login_keychain(
        bool isMacOs,
        bool isAdHoc,
        string? teamId,
        bool hasEntitlement,
        string expectedModeName)
    {
        var mode = MacOsKeychainSecureStorageService.ResolveCustodyMode(
            new MacOsCodeSignatureInfo(isMacOs, isAdHoc, teamId, hasEntitlement));

        Assert.Equal(expectedModeName, mode.ToString());
    }

    [Fact]
    public async Task Ad_hoc_build_never_calls_keychain_and_persists_0600_custody_non_mutating_on_discovery()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-adhoc-custody-{Guid.NewGuid():N}");
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(
                Path.Combine(root, "instance"), Path.Combine(root, "appdata"));
            var keychain = new FakeAppleKeychainClient();
            var adHocProbe = () => new MacOsCodeSignatureInfo(
                IsMacOs: true,
                IsAdHocSigned: true,
                TeamIdentifier: null,
                HasKeychainAccessGroupsEntitlement: false);

            var storage = new MacOsKeychainSecureStorageService(
                names, adHocProbe, keychain, isMainThread: () => false);

            Assert.Equal(MacOsKeyCustodyMode.LocalAdHocKeyCustody0600, storage.CustodyMode);
            Assert.Equal("LocalAdHocKeyCustody0600", storage.CustodyStatusDescription);

            // Discovery, Get, and Remove on an uninitialized directory perform zero writes and zero Keychain calls.
            var initialDiscovery = await storage.DiscoverExistingAsync("db_encryption_key");
            Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Absent, initialDiscovery.State);
            Assert.Null(await storage.GetAsync("db_encryption_key"));
            Assert.False(await storage.RemoveAsync("db_encryption_key"));
            Assert.False(Directory.Exists(root));
            Assert.Equal(0, keychain.TotalCalls);

            // Set creates 0700 dir and 0600 custody files without touching Keychain.
            await storage.SetAsync("db_encryption_key", "super-secret-sqlcipher-key");
            await storage.SetAsync("exchange_rate_api_configuration_v1", "{\"apiKey\":\"fx-secret\"}");

            Assert.Equal(0, keychain.TotalCalls);
            Assert.True(File.Exists(storage.LocalKeyPath));
            Assert.True(File.Exists(storage.VaultPath));

            var rawVaultText = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(storage.VaultPath));
            Assert.DoesNotContain("super-secret-sqlcipher-key", rawVaultText, StringComparison.Ordinal);
            Assert.DoesNotContain("fx-secret", rawVaultText, StringComparison.Ordinal);

            if (!OperatingSystem.IsWindows())
            {
                const UnixFileMode expected0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                Assert.Equal(expected0600, File.GetUnixFileMode(storage.LocalKeyPath));
                Assert.Equal(expected0600, File.GetUnixFileMode(storage.VaultPath));
            }

            // Re-open in a fresh instance and verify decrypt roundtrip still makes zero Keychain calls.
            var reopened = new MacOsKeychainSecureStorageService(
                names, adHocProbe, keychain, isMainThread: () => false);
            var found = await reopened.DiscoverExistingAsync("db_encryption_key");
            Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Existing, found.State);
            Assert.Equal("super-secret-sqlcipher-key", found.GetExistingValue());
            Assert.Equal("{\"apiKey\":\"fx-secret\"}", await reopened.GetAsync("exchange_rate_api_configuration_v1"));
            Assert.True(await reopened.RemoveAsync("exchange_rate_api_configuration_v1"));
            Assert.Null(await reopened.GetAsync("exchange_rate_api_configuration_v1"));
            Assert.Equal(0, keychain.TotalCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Signed_data_protection_build_caches_single_master_kek_across_session_operations()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-signed-custody-{Guid.NewGuid():N}");
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(
                Path.Combine(root, "instance"), Path.Combine(root, "appdata"));
            var keychain = new FakeAppleKeychainClient();
            var signedProbe = () => new MacOsCodeSignatureInfo(
                IsMacOs: true,
                IsAdHocSigned: false,
                TeamIdentifier: "TEAM123456",
                HasKeychainAccessGroupsEntitlement: true);

            var storage = new MacOsKeychainSecureStorageService(
                names, signedProbe, keychain, isMainThread: () => false);

            Assert.Equal(MacOsKeyCustodyMode.AppleDataProtectionKeychain, storage.CustodyMode);
            Assert.Equal("AppleDataProtectionKeychain", storage.CustodyStatusDescription);

            // Empty discovery triggers 0 Keychain reads.
            var absent = await storage.DiscoverExistingAsync("db_encryption_key");
            Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Absent, absent.State);
            Assert.Equal(0, keychain.TotalCalls);

            // First write creates AT MOST 1 Master KEK entry, reused in memory across subsequent writes/reads.
            await storage.SetAsync("db_encryption_key", "db-secret-1");
            await storage.SetAsync("exchange_rate_api_configuration_v1", "fx-secret-2");
            await storage.SetAsync("optional_gateway_configuration_v1", "gw-secret-3");

            Assert.Equal(1, keychain.SaveCalls);
            Assert.Equal(1, keychain.ReadCalls);
            Assert.Equal(MacOsKeychainSecureStorageService.MasterKekAccountName, keychain.LastSavedAccount);
            Assert.Equal(1, keychain.StoredEntryCount);

            // Fresh instance reads Master KEK ONCE and caches it across multiple lookups.
            var readerCallsBeforeReopen = keychain.TotalCalls;
            var reopened = new MacOsKeychainSecureStorageService(
                names, signedProbe, keychain, isMainThread: () => false);
            var discovered = await reopened.DiscoverExistingAsync("db_encryption_key");
            Assert.Equal("db-secret-1", discovered.GetExistingValue());
            Assert.Equal("fx-secret-2", await reopened.GetAsync("exchange_rate_api_configuration_v1"));
            Assert.Equal("gw-secret-3", await reopened.GetAsync("optional_gateway_configuration_v1"));

            Assert.Equal(readerCallsBeforeReopen + 1, keychain.TotalCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(MacOsKeychainSecureStorageService.ErrSecUserCanceled)]
    [InlineData(MacOsKeychainSecureStorageService.ErrSecAuthFailed)]
    public async Task Keychain_deny_latches_for_session_and_never_reprompts(int refusalStatus)
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-deny-latch-{Guid.NewGuid():N}");
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(
                Path.Combine(root, "instance"), Path.Combine(root, "appdata"));
            var keychain = new FakeAppleKeychainClient();
            var signedProbe = () => new MacOsCodeSignatureInfo(
                IsMacOs: true,
                IsAdHocSigned: false,
                TeamIdentifier: "TEAM123456",
                HasKeychainAccessGroupsEntitlement: true);

            var seed = new MacOsKeychainSecureStorageService(
                names, signedProbe, keychain, isMainThread: () => false);
            await seed.SetAsync("db_encryption_key", "seeded-key");

            var failingKeychain = new FakeAppleKeychainClient { ForcedReadFailureStatus = refusalStatus };
            var storage = new MacOsKeychainSecureStorageService(
                names, signedProbe, failingKeychain, isMainThread: () => false);

            await Assert.ThrowsAsync<ProtectedStorageUnavailableException>(
                () => storage.DiscoverExistingAsync("db_encryption_key"));
            Assert.Equal(1, failingKeychain.ReadCalls);

            // Follow-up calls fail closed via latch without invoking Keychain again.
            await Assert.ThrowsAsync<ProtectedStorageUnavailableException>(
                () => storage.GetAsync("db_encryption_key"));
            await Assert.ThrowsAsync<ProtectedStorageUnavailableException>(
                () => storage.SetAsync("db_encryption_key", "replacement"));
            await Assert.ThrowsAsync<ProtectedStorageUnavailableException>(
                () => storage.RemoveAsync("db_encryption_key"));
            Assert.Equal(1, failingKeychain.ReadCalls);
            Assert.Equal(0, failingKeychain.SaveCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Signed_keychain_calls_refuse_blocking_on_main_ui_thread()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-ui-thread-guard-{Guid.NewGuid():N}");
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(
                Path.Combine(root, "instance"), Path.Combine(root, "appdata"));
            var keychain = new FakeAppleKeychainClient();
            var signedProbe = () => new MacOsCodeSignatureInfo(
                IsMacOs: true,
                IsAdHocSigned: false,
                TeamIdentifier: "TEAM123456",
                HasKeychainAccessGroupsEntitlement: true);

            var storage = new MacOsKeychainSecureStorageService(
                names, signedProbe, keychain, isMainThread: () => true);

            await Assert.ThrowsAsync<ProtectedStorageUnavailableException>(
                () => storage.SetAsync("db_encryption_key", "secret"));
            Assert.Equal(0, keychain.TotalCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Real_current_process_on_unentitled_host_probes_code_signature_and_roundtrips_without_keychain_prompts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-real-probe-{Guid.NewGuid():N}");
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(
                Path.Combine(root, "instance"), Path.Combine(root, "appdata"));
            var storage = new MacOsKeychainSecureStorageService(names);

            Assert.Equal(MacOsKeyCustodyMode.LocalAdHocKeyCustody0600, storage.CustodyMode);
            await storage.SetAsync("db_encryption_key", "real-probe-value");
            var found = await storage.DiscoverExistingAsync("db_encryption_key");
            Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Existing, found.State);
            Assert.Equal("real-probe-value", found.GetExistingValue());
            Assert.Equal("real-probe-value", await storage.GetAsync("db_encryption_key"));
            Assert.True(await storage.RemoveAsync("db_encryption_key"));
            Assert.Null(await storage.GetAsync("db_encryption_key"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FakeAppleKeychainClient : IAppleDataProtectionKeychainClient
    {
        private readonly Dictionary<string, byte[]> _entries = new(StringComparer.Ordinal);

        public int ReadCalls { get; private set; }
        public int SaveCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public int TotalCalls => ReadCalls + SaveCalls + DeleteCalls;
        public string? LastSavedAccount { get; private set; }
        public int StoredEntryCount => _entries.Count;
        public int? ForcedReadFailureStatus { get; set; }

        public bool TryReadMasterKey(string service, string account, out byte[]? keyBytes, out int osStatus)
        {
            ReadCalls++;
            if (ForcedReadFailureStatus is { } forced)
            {
                keyBytes = null;
                osStatus = forced;
                return false;
            }

            if (_entries.TryGetValue($"{service}|{account}", out var stored))
            {
                keyBytes = stored.ToArray();
                osStatus = MacOsKeychainSecureStorageService.ErrSecSuccess;
                return true;
            }

            keyBytes = null;
            osStatus = MacOsKeychainSecureStorageService.ErrSecItemNotFound;
            return false;
        }

        public int SaveMasterKey(string service, string account, byte[] keyBytes)
        {
            SaveCalls++;
            LastSavedAccount = account;
            var key = $"{service}|{account}";
            if (_entries.ContainsKey(key))
                return MacOsKeychainSecureStorageService.ErrSecDuplicateItem;

            _entries[key] = keyBytes.ToArray();
            return MacOsKeychainSecureStorageService.ErrSecSuccess;
        }

        public int DeleteMasterKey(string service, string account)
        {
            DeleteCalls++;
            return _entries.Remove($"{service}|{account}")
                ? MacOsKeychainSecureStorageService.ErrSecSuccess
                : MacOsKeychainSecureStorageService.ErrSecItemNotFound;
        }
    }
}
