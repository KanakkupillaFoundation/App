using System.Text;
using System.Text.Json;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Desktop.Services;
using Kanakkupilla.Platform.Desktop.Services.MacOS;
using Kanakkupilla.Platform.Desktop.Services.Startup;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class MacOsLegacyMigrationAndArchiveTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        $"kp-wave411-recovery-{Guid.NewGuid():N}");

    public MacOsLegacyMigrationAndArchiveTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(-128)]
    [InlineData(-25300)]
    [InlineData(-25293)]
    public async Task Legacy_migration_aborts_cleanly_without_creating_vault_when_keychain_read_fails(int osStatus)
    {
        var names = CreateTestNames();
        var reader = new StubLegacyMacKeychainReader { ForcedFailureStatus = osStatus };
        var appleKeychain = new RecordingAppleKeychainClient();
        var destination = CreateAdHocVault(names, appleKeychain);

        var verifyCalled = false;
        var result = await MacOsLegacyLoginKeychainMigrator.MigrateOnceAsync(
            names,
            _ =>
            {
                verifyCalled = true;
                return true;
            },
            reader,
            destination);

        Assert.False(result.Succeeded);
        Assert.False(verifyCalled);
        Assert.False(File.Exists(destination.VaultPath));
        Assert.False(File.Exists(destination.LocalKeyPath));
        Assert.Equal(0, appleKeychain.TotalCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Legacy_migration_aborts_without_modifying_vault_when_database_verification_fails(bool throwsException)
    {
        var names = CreateTestNames();
        var reader = new StubLegacyMacKeychainReader();
        reader.Entries[(names.MacKeychainService, MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName)] =
            "wrong-legacy-passphrase";
        var appleKeychain = new RecordingAppleKeychainClient();
        var destination = CreateAdHocVault(names, appleKeychain);

        var result = await MacOsLegacyLoginKeychainMigrator.MigrateOnceAsync(
            names,
            _ => throwsException
                ? throw new InvalidOperationException("Corrupted or mismatched header.")
                : false,
            reader,
            destination);

        Assert.False(result.Succeeded);
        Assert.False(File.Exists(destination.VaultPath));
        Assert.False(File.Exists(destination.LocalKeyPath));
        Assert.Equal(0, appleKeychain.TotalCalls);
    }

    [Fact]
    public async Task Legacy_migration_copies_verified_db_and_optional_keys_into_0600_vault_with_zero_later_keychain_calls()
    {
        var names = CreateTestNames();
        var reader = new StubLegacyMacKeychainReader();
        reader.Entries[(names.MacKeychainService, MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName)] =
            "verified-sqlcipher-legacy-key";
        reader.Entries[(names.MacKeychainService, MacOsLegacyLoginKeychainMigrator.LiveExchangeRateKeyName)] =
            "{\"apiKey\":\"fx-legacy-key\"}";
        reader.Entries[(names.MacKeychainService, MacOsLegacyLoginKeychainMigrator.OptionalGatewayKeyName)] =
            "{\"endpoint\":\"http://localhost:8080\"}";

        var appleKeychain = new RecordingAppleKeychainClient();
        var destination = CreateAdHocVault(names, appleKeychain);

        var result = await MacOsLegacyLoginKeychainMigrator.MigrateOnceAsync(
            names,
            candidate => string.Equals(candidate, "verified-sqlcipher-legacy-key", StringComparison.Ordinal),
            reader,
            destination);

        Assert.True(result.Succeeded);
        Assert.True(File.Exists(destination.VaultPath));
        Assert.True(File.Exists(destination.LocalKeyPath));
        Assert.Equal(0, appleKeychain.TotalCalls);

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode expected0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(expected0600, File.GetUnixFileMode(destination.LocalKeyPath));
            Assert.Equal(expected0600, File.GetUnixFileMode(destination.VaultPath));
        }

        var rawVaultText = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(destination.VaultPath));
        Assert.DoesNotContain("verified-sqlcipher-legacy-key", rawVaultText, StringComparison.Ordinal);
        Assert.DoesNotContain("fx-legacy-key", rawVaultText, StringComparison.Ordinal);

        // Cold reopen with a fresh vault instance reads every migrated secret with zero Keychain calls.
        var freshVault = CreateAdHocVault(names, appleKeychain);
        var discovered = await ((IExistingSecureStorageDiscovery)freshVault)
            .DiscoverExistingAsync(MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName);
        Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Existing, discovered.State);
        Assert.Equal("verified-sqlcipher-legacy-key", discovered.GetExistingValue());
        Assert.Equal(
            "{\"apiKey\":\"fx-legacy-key\"}",
            await freshVault.GetAsync(MacOsLegacyLoginKeychainMigrator.LiveExchangeRateKeyName));
        Assert.Equal(
            "{\"endpoint\":\"http://localhost:8080\"}",
            await freshVault.GetAsync(MacOsLegacyLoginKeychainMigrator.OptionalGatewayKeyName));
        Assert.Equal(0, appleKeychain.TotalCalls);
    }

    [Fact]
    public void Archive_helper_moves_db_wal_shm_non_destructively_and_preserves_safety_backups()
    {
        var names = CreateTestNames();
        Directory.CreateDirectory(names.DataDirectory);

        var dbBytes = "encrypted-db-payload"u8.ToArray();
        var walBytes = "wal-tail-payload"u8.ToArray();
        var shmBytes = "shm-index-payload"u8.ToArray();
        File.WriteAllBytes(names.DatabasePath, dbBytes);
        File.WriteAllBytes(names.DatabasePath + "-wal", walBytes);
        File.WriteAllBytes(names.DatabasePath + "-shm", shmBytes);

        var safetyDir = Path.Combine(names.DataDirectory, "MigrationSafetyBackups");
        Directory.CreateDirectory(safetyDir);
        var safetyFile = Path.Combine(safetyDir, "Kanakkupilla-pre-migration.db");
        var safetyBytes = "must-stay-untouched"u8.ToArray();
        File.WriteAllBytes(safetyFile, safetyBytes);

        var utcNow = new DateTimeOffset(2026, 12, 29, 7, 30, 0, TimeSpan.Zero);
        var outcome = DesktopDatabaseArchiveHelper.ArchiveExistingDatabaseFiles(
            names.DatabasePath,
            utcNow,
            out var archiveFolder);

        Assert.True(outcome.Succeeded);
        Assert.NotNull(archiveFolder);
        Assert.True(Directory.Exists(archiveFolder));

        Assert.False(File.Exists(names.DatabasePath));
        Assert.False(File.Exists(names.DatabasePath + "-wal"));
        Assert.False(File.Exists(names.DatabasePath + "-shm"));

        Assert.Equal(dbBytes, File.ReadAllBytes(Path.Combine(archiveFolder!, "kanakkupilla.db")));
        Assert.Equal(walBytes, File.ReadAllBytes(Path.Combine(archiveFolder!, "kanakkupilla.db-wal")));
        Assert.Equal(shmBytes, File.ReadAllBytes(Path.Combine(archiveFolder!, "kanakkupilla.db-shm")));

        var receiptPath = Path.Combine(archiveFolder!, ProfileArchiveCoordinator.ArchiveReceiptFileName);
        Assert.True(File.Exists(receiptPath));
        var receiptJsonText = File.ReadAllText(receiptPath);
        Assert.Contains("kanakkupilla.db", receiptJsonText, StringComparison.Ordinal);
        Assert.Contains("kanakkupilla.db-wal", receiptJsonText, StringComparison.Ordinal);
        Assert.Contains("kanakkupilla.db-shm", receiptJsonText, StringComparison.Ordinal);
        Assert.Contains("sha256", receiptJsonText, StringComparison.Ordinal);
        using var receiptDoc = JsonDocument.Parse(receiptJsonText);
        Assert.Equal(1, receiptDoc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(3, receiptDoc.RootElement.GetProperty("fileCount").GetInt32());

        Assert.True(File.Exists(safetyFile));
        Assert.Equal(safetyBytes, File.ReadAllBytes(safetyFile));

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode expected0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(expected0600, File.GetUnixFileMode(receiptPath));
        }
    }

    [Fact]
    public void Archive_helper_rejects_symlink_database_without_mutating_target()
    {
        if (OperatingSystem.IsWindows())
            return;

        var names = CreateTestNames();
        Directory.CreateDirectory(names.DataDirectory);

        var target = Path.Combine(_root, "external-target.db");
        var original = "sensitive-external-db"u8.ToArray();
        File.WriteAllBytes(target, original);
        File.CreateSymbolicLink(names.DatabasePath, target);

        Assert.Throws<IOException>(() => DesktopDatabaseArchiveHelper.ArchiveExistingDatabaseFiles(
            names.DatabasePath,
            DateTimeOffset.UtcNow,
            out _));

        Assert.True(File.Exists(target));
        Assert.Equal(original, File.ReadAllBytes(target));
        Assert.False(Directory.Exists(Path.Combine(names.DataDirectory, DesktopDatabaseArchiveHelper.ArchiveDirectoryName)));
    }

    [Fact]
    public async Task Adapter_discovers_and_auto_upgrades_wave41_macos_vault_into_secrets_v1_enc_non_destructively()
    {
        if (OperatingSystem.IsWindows())
            return;

        var names = CreateTestNames();
        Directory.CreateDirectory(names.DataDirectory);

        var appleKeychain = new RecordingAppleKeychainClient();
        var priorVault = CreateAdHocVault(names, appleKeychain);
        await priorVault.SetAsync(MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName, "wave41-ad-hoc-db-key");
        await priorVault.SetAsync(MacOsLegacyLoginKeychainMigrator.LiveExchangeRateKeyName, "{\"apiKey\":\"wave41-fx\"}");
        Assert.True(File.Exists(priorVault.VaultPath));
        Assert.True(File.Exists(priorVault.LocalKeyPath));

        using var adapter = new InnvtDesktopSecureStorageAdapter(
            names,
            controllerOverride: null,
            priorVaultFactory: () => CreateAdHocVault(names, appleKeychain));

        var discovered = await adapter.DiscoverExistingAsync(MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName);
        Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Existing, discovered.State);
        Assert.Equal("wave41-ad-hoc-db-key", discovered.GetExistingValue());
        Assert.False(File.Exists(adapter.VaultFilePath));

        adapter.UpgradePriorVaultEntries();

        Assert.True(File.Exists(adapter.VaultFilePath));
        Assert.True(File.Exists(priorVault.VaultPath));
        Assert.True(File.Exists(priorVault.LocalKeyPath));
        const UnixFileMode expected0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Assert.Equal(expected0600, File.GetUnixFileMode(adapter.VaultFilePath));

        using var coldReopen = new InnvtDesktopSecureStorageAdapter(
            names,
            controllerOverride: null,
            priorVaultFactory: () => null);
        Assert.Equal(
            "wave41-ad-hoc-db-key",
            await coldReopen.GetAsync(MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName));
        Assert.Equal(
            "{\"apiKey\":\"wave41-fx\"}",
            await coldReopen.GetAsync(MacOsLegacyLoginKeychainMigrator.LiveExchangeRateKeyName));
    }

    [Fact]
    public async Task Legacy_migration_into_adapter_writes_verified_keys_into_secrets_v1_enc()
    {
        var names = CreateTestNames();
        var reader = new StubLegacyMacKeychainReader();
        reader.Entries[(names.MacKeychainService, MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName)] =
            "verified-wave42-legacy-key";
        reader.Entries[(names.MacKeychainService, MacOsLegacyLoginKeychainMigrator.LiveExchangeRateKeyName)] =
            "{\"apiKey\":\"wave42-fx\"}";

        using var destination = new InnvtDesktopSecureStorageAdapter(
            names,
            controllerOverride: null,
            priorVaultFactory: () => null);

        var first = await MacOsLegacyLoginKeychainMigrator.MigrateOnceAsync(
            names,
            candidate => string.Equals(candidate, "verified-wave42-legacy-key", StringComparison.Ordinal),
            reader,
            destination);
        Assert.True(first.Succeeded);
        Assert.True(File.Exists(destination.VaultFilePath));
        Assert.Equal(
            "verified-wave42-legacy-key",
            await destination.GetAsync(MacOsLegacyLoginKeychainMigrator.DbEncryptionKeyName));
        Assert.Equal(
            "{\"apiKey\":\"wave42-fx\"}",
            await destination.GetAsync(MacOsLegacyLoginKeychainMigrator.LiveExchangeRateKeyName));
    }

    private DesktopStorageNames CreateTestNames()
        => DesktopStorageNames.DeclaredDevelopment(
            Path.Combine(_root, "instance"),
            Path.Combine(_root, "appdata"));

    private static MacOsKeychainSecureStorageService CreateAdHocVault(
        DesktopStorageNames names,
        RecordingAppleKeychainClient keychain)
        => new(
            names,
            () => new MacOsCodeSignatureInfo(
                IsMacOs: true,
                IsAdHocSigned: true,
                TeamIdentifier: null,
                HasKeychainAccessGroupsEntitlement: false),
            keychain,
            isMainThread: () => false);

    private sealed class StubLegacyMacKeychainReader : ILegacyMacKeychainReader
    {
        public Dictionary<(string Service, string Account), string> Entries { get; } = new();
        public int? ForcedFailureStatus { get; set; }

        public bool TryReadGenericPassword(string service, string account, out string? secret, out int osStatus)
        {
            if (ForcedFailureStatus is { } forced)
            {
                secret = null;
                osStatus = forced;
                return false;
            }

            if (Entries.TryGetValue((service, account), out var value))
            {
                secret = value;
                osStatus = 0;
                return true;
            }

            secret = null;
            osStatus = -25300;
            return false;
        }
    }

    private sealed class RecordingAppleKeychainClient : IAppleDataProtectionKeychainClient
    {
        public int TotalCalls { get; private set; }

        public bool TryReadMasterKey(string service, string account, out byte[]? keyBytes, out int osStatus)
        {
            TotalCalls++;
            keyBytes = null;
            osStatus = MacOsKeychainSecureStorageService.ErrSecItemNotFound;
            return false;
        }

        public int SaveMasterKey(string service, string account, byte[] keyBytes)
        {
            TotalCalls++;
            return MacOsKeychainSecureStorageService.ErrSecSuccess;
        }

        public int DeleteMasterKey(string service, string account)
        {
            TotalCalls++;
            return MacOsKeychainSecureStorageService.ErrSecItemNotFound;
        }
    }
}
