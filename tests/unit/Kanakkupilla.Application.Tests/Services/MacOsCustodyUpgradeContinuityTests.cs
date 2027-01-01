using Kanakkupilla.Application.Services;
#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Core.Protection;
using Innvt.Framework.Profile.Desktop.Security;
#endif

namespace Kanakkupilla.Application.Tests.Services;

public sealed class MacOsCustodyUpgradeContinuityTests
{
    [Fact]
    public void DeclaredDevelopment_identity_remains_deterministic_for_key_custody_binding()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-dev-identity-{Guid.NewGuid():N}");
        var first = DesktopStorageNames.DeclaredDevelopment(Path.Combine(root, "dev"), Path.Combine(root, "app"));
        var second = DesktopStorageNames.DeclaredDevelopment(Path.Combine(root, "dev"), Path.Combine(root, "app"));

        Assert.Equal(first.MacKeychainService, second.MacKeychainService);
        Assert.Contains(".development.", first.MacKeychainService, StringComparison.Ordinal);
    }

#if !INNVT_FRAMEWORK_OPENSOURCE
    [Fact]
    public async Task AdHoc0600_vault_silently_promotes_into_signed_custody_without_losing_db_key()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kp-custody-upgrade-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(
                Path.Combine(root, "instance"),
                Path.Combine(root, "appdata"));
            Directory.CreateDirectory(names.DataDirectory);

            var identity = new InnvtAppIdentity(
                brandId: "kanakkupilla",
                displayName: "Kanakkupilla",
                applicationId: "com.kanakkupilla.kanakkupilla",
                keychainService: names.MacKeychainService);
            var options = new InnvtSecureStorageOptions(identity, names.DataDirectory);

            var adHocProvider = new Local0600MasterKeyProvider(
                names.DataDirectory,
                InnvtSecureStorageCustodyMode.MacOsAdHocLocal0600);

            const string expectedDbKey = "kp-wave35-sqlcipher-master-key";
            const string expectedFxConfig = "{\"apiKey\":\"kp-wave35-fx-secret\"}";

            using (var adHocVault = new InnvtMasterKeyVaultSecureStorage(options, adHocProvider))
            {
                await adHocVault.SetAsync("db_encryption_key", expectedDbKey);
                await adHocVault.SetAsync("exchange_rate_api_configuration_v1", expectedFxConfig);
            }

            // Transient unavailability during signed transition fails safely without mutating the 0600 KEK or marker.
            var unavailableSignedProvider = new SimulatedTransferMasterKeyProvider
            {
                ForcedStoreFailureStatus = MasterKeyCustodyStatus.Unavailable,
            };
            using (var fallbackVault = new InnvtMasterKeyVaultSecureStorage(
                options,
                new CustodyUpgradeMasterKeyProvider(unavailableSignedProvider, adHocProvider, names.DataDirectory)))
            {
                Assert.Null(await fallbackVault.GetAsync("db_encryption_key"));
                Assert.Equal(MasterKeyCustodyStatus.Unavailable, fallbackVault.LastCustodyStatus);
            }

            Assert.False(File.Exists(Path.Combine(names.DataDirectory, CustodyUpgradeMasterKeyProvider.UpgradeMarkerFileName)));
            Assert.True(adHocProvider.TryReadMasterKey(identity, options.MasterKeyAccount).IsSucceeded);

            // Once signed custody succeeds, Master KEK promotes silently and marker prevents redundant re-promotion.
            var signedProvider = new SimulatedTransferMasterKeyProvider();
            using (var promotedVault = new InnvtMasterKeyVaultSecureStorage(
                options,
                new CustodyUpgradeMasterKeyProvider(signedProvider, adHocProvider, names.DataDirectory)))
            {
                Assert.Equal(expectedDbKey, await promotedVault.GetAsync("db_encryption_key"));
                Assert.Equal(expectedFxConfig, await promotedVault.GetAsync("exchange_rate_api_configuration_v1"));
            }

            Assert.True(File.Exists(Path.Combine(names.DataDirectory, CustodyUpgradeMasterKeyProvider.UpgradeMarkerFileName)));
            Assert.Equal(1, signedProvider.TransferCount);

            // Subsequent launch reads straight from promoted signed custody without needing ad-hoc fallback.
            var emptyLegacyDir = Path.Combine(root, "empty-legacy");
            Directory.CreateDirectory(emptyLegacyDir);
            var exhaustedAdHoc = new Local0600MasterKeyProvider(
                emptyLegacyDir,
                InnvtSecureStorageCustodyMode.MacOsAdHocLocal0600);
            using (var postUpgradeVault = new InnvtMasterKeyVaultSecureStorage(
                options,
                new CustodyUpgradeMasterKeyProvider(signedProvider, exhaustedAdHoc, names.DataDirectory)))
            {
                Assert.Equal(expectedDbKey, await postUpgradeVault.GetAsync("db_encryption_key"));
                Assert.Equal(expectedFxConfig, await postUpgradeVault.GetAsync("exchange_rate_api_configuration_v1"));
            }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private sealed class SimulatedTransferMasterKeyProvider : ICustodyTransferMasterKeyProvider
    {
        private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

        public MasterKeyCustodyStatus? ForcedStoreFailureStatus { get; set; }
        public int TransferCount { get; private set; }
        public InnvtSecureStorageCustodyMode CustodyMode => InnvtSecureStorageCustodyMode.MacOsDataProtectionKeychain;

        public MasterKeyOutcome TryReadMasterKey(InnvtAppIdentity identity, string accountName)
        {
            var id = $"{identity.KeychainService}:{accountName}";
            return _keys.TryGetValue(id, out var stored)
                ? MasterKeyOutcome.Success(stored, CustodyMode)
                : MasterKeyOutcome.NotFound(CustodyMode);
        }

        public MasterKeyOutcome GetOrCreateMasterKey(InnvtAppIdentity identity, string accountName)
        {
            var existing = TryReadMasterKey(identity, accountName);
            if (existing.IsSucceeded || existing.Status != MasterKeyCustodyStatus.NotFound)
                return existing;

            var generated = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            return TryStoreExistingMasterKey(identity, accountName, generated);
        }

        public MasterKeyOutcome TryStoreExistingMasterKey(
            InnvtAppIdentity identity,
            string accountName,
            ReadOnlySpan<byte> existingKeyBytes32)
        {
            if (ForcedStoreFailureStatus is { } failure)
                return MasterKeyOutcome.Unavailable(CustodyMode, "Simulated Keychain unavailable", -34018);

            TransferCount++;
            var id = $"{identity.KeychainService}:{accountName}";
            _keys[id] = existingKeyBytes32.ToArray();
            return MasterKeyOutcome.Success(_keys[id], CustodyMode);
        }

        public bool TryDeleteMasterKey(
            InnvtAppIdentity identity,
            string accountName,
            out MasterKeyCustodyStatus status,
            out int osStatus)
        {
            osStatus = 0;
            var id = $"{identity.KeychainService}:{accountName}";
            var removed = _keys.Remove(id);
            status = removed ? MasterKeyCustodyStatus.Success : MasterKeyCustodyStatus.NotFound;
            return removed;
        }
    }
#endif
}
