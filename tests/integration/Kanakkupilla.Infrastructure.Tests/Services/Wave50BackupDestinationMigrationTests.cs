// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

#if !INNVT_FRAMEWORK_OPENSOURCE
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Core.Onboarding;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class Wave50BackupDestinationMigrationTests : IDisposable
{
    private const string PrimaryDbKey = "wave50-primary-sqlcipher-device-key-2027";
    private const string SecondaryDbKey = "wave50-foreign-sqlcipher-device-key-9999";
    private static readonly byte[] PlaintextSqliteMagic = "SQLite format 3\0"u8.ToArray();

    private readonly string _tempRoot;

    public Wave50BackupDestinationMigrationTests()
    {
        SqlCipherTestRuntime.Configure();
        _tempRoot = Path.Combine(
            Path.GetTempPath(),
            "kanakkupilla-wave50-mig-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task Local_Custom_Cloud_Transitions_ExportSqlCipherDeleteNormalized_And_RunBackupNowWorks()
    {
        var caseRoot = Path.Combine(_tempRoot, "transitions");
        var dbDir = Path.Combine(caseRoot, "AppData");
        var dbPath = Path.Combine(dbDir, "kanakkupilla.db");
        var customA = Path.Combine(caseRoot, "CustomDriveA");
        var customB = Path.Combine(caseRoot, "CustomDriveB");
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(customA);
        Directory.CreateDirectory(customB);

        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath, PrimaryDbKey);
        await using var provider = services.BuildServiceProvider();

        await SeedDatabaseAsync(provider, "Primary Checking", userDisplayName: "Wave 50 User");

        // 1. Live "Back up now" on initial LocalOnly destination
        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var backupNow = await svc.RunBackupNowAsync();
            Assert.True(backupNow.IsSuccess);
            Assert.Equal(AppBackupProvider.LocalOnly, backupNow.ActiveProvider);
            Assert.NotNull(backupNow.LastBackupUtc);
            Assert.True((backupNow.LastBackupSizeBytes ?? 0) > 1024);

            var localDir = backupNow.ActiveDirectoryPath!;
            var snapshotPath = Path.Combine(localDir, KanakkupillaBackupVaultConfiguration.SnapshotFileName);
            await AssertEncryptedDeleteNormalizedSqlCipherAsync(snapshotPath, PrimaryDbKey, "Primary Checking");
        }

        // 2. LocalOnly -> CustomDriveA (Move)
        string resolvedCustomA;
        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var onboarding = scope.ServiceProvider.GetRequiredService<IOnboardingExperienceService>();
            var localDir = onboarding.ResolveBackupDirectory(AppBackupProvider.LocalOnly);

            var switched = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                customA,
                AppBackupCadence.Weekly,
                AppBackupOldDestinationDisposition.RemoveAfterVerifiedCommit));

            Assert.True(switched.IsSuccess);
            Assert.Equal(AppBackupMigrationStatus.Succeeded, switched.Status);
            Assert.Equal(AppBackupProvider.CustomFolder, switched.ActiveProvider);
            Assert.Equal(AppBackupCadence.Weekly, switched.ActiveCadence);
            resolvedCustomA = switched.ActiveDirectoryPath!;

            await AssertEncryptedDeleteNormalizedSqlCipherAsync(
                Path.Combine(resolvedCustomA, KanakkupillaBackupVaultConfiguration.SnapshotFileName),
                PrimaryDbKey,
                "Primary Checking");
            Assert.False(File.Exists(Path.Combine(localDir, KanakkupillaBackupVaultConfiguration.SnapshotFileName)));
            Assert.True(File.Exists(dbPath));
        }

        // 3. Same-destination cadence update CustomDriveA Weekly -> Manual
        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var cadenceOnly = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                customA,
                AppBackupCadence.Manual));
            Assert.True(cadenceOnly.IsSuccess);
            Assert.Equal(AppBackupCadence.Manual, cadenceOnly.ActiveCadence);
        }

        // 4. CustomDriveA -> CustomDriveB (KeepOldCopy)
        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var moved = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                customB,
                AppBackupCadence.Daily,
                AppBackupOldDestinationDisposition.KeepOldCopy));

            Assert.True(moved.IsSuccess);
            Assert.True(File.Exists(Path.Combine(resolvedCustomA, KanakkupillaBackupVaultConfiguration.SnapshotFileName)));
            await AssertEncryptedDeleteNormalizedSqlCipherAsync(
                Path.Combine(moved.ActiveDirectoryPath!, KanakkupillaBackupVaultConfiguration.SnapshotFileName),
                PrimaryDbKey,
                "Primary Checking");
        }

        // 5. CustomDriveB -> LocalOnly (RemoveAfterVerifiedCommit)
        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var backToLocal = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.LocalOnly,
                null,
                AppBackupCadence.Daily,
                AppBackupOldDestinationDisposition.RemoveAfterVerifiedCommit));

            Assert.True(backToLocal.IsSuccess);
            Assert.Equal(AppBackupProvider.LocalOnly, backToLocal.ActiveProvider);
            await AssertEncryptedDeleteNormalizedSqlCipherAsync(
                Path.Combine(backToLocal.ActiveDirectoryPath!, KanakkupillaBackupVaultConfiguration.SnapshotFileName),
                PrimaryDbKey,
                "Primary Checking");
        }
    }

    [Fact]
    public async Task CloudToCloud_LocalToCloud_And_InsufficientSpace_WorkAgainstIsolatedCloudRoots()
    {
        var caseRoot = Path.Combine(_tempRoot, "cloud-roots");
        var dbPath = Path.Combine(caseRoot, "AppData", "kanakkupilla.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath, PrimaryDbKey);
        await using var provider = services.BuildServiceProvider();
        await SeedDatabaseAsync(provider, "Cloud Account", userDisplayName: "Cloud User");

        var cloudOnboarding = new TempCloudOnboardingService(caseRoot);
        var vaultConfig = provider.GetRequiredService<KanakkupillaBackupVaultConfiguration>();

        // LocalOnly -> GoogleDrive (Move) -> OneDrive (KeepOldCopy) -> AppleICloudDrive (Move) -> LocalOnly
        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = new BackupDestinationMigrationService(
                scope.ServiceProvider,
                vaultConfig,
                cloudOnboarding,
                TimeProvider.System);

            var toGDrive = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.GoogleDrive,
                null,
                AppBackupCadence.Daily,
                AppBackupOldDestinationDisposition.RemoveAfterVerifiedCommit));
            Assert.Equal(AppBackupMigrationStatus.Succeeded, toGDrive.Status);
            Assert.Contains("Google Drive syncs in the background", toGDrive.AsyncCloudSyncNote, StringComparison.Ordinal);

            var toOneDrive = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.OneDrive,
                null,
                AppBackupCadence.Weekly,
                AppBackupOldDestinationDisposition.KeepOldCopy));
            Assert.Equal(AppBackupMigrationStatus.Succeeded, toOneDrive.Status);
            Assert.Contains("Microsoft OneDrive syncs in the background", toOneDrive.AsyncCloudSyncNote, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(cloudOnboarding.GoogleDriveDir, KanakkupillaBackupVaultConfiguration.SnapshotFileName)));

            var toICloud = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.AppleICloudDrive,
                null,
                AppBackupCadence.Daily,
                AppBackupOldDestinationDisposition.RemoveAfterVerifiedCommit));
            Assert.Equal(AppBackupMigrationStatus.Succeeded, toICloud.Status);
            Assert.Contains("Apple iCloud Drive syncs in the background", toICloud.AsyncCloudSyncNote, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(cloudOnboarding.OneDriveDir, KanakkupillaBackupVaultConfiguration.SnapshotFileName)));

            // Insufficient free disk space probe must reject BEFORE modifying destination or active provider
            var tightProbe = new OverrideProbe(freeBytes: 256L);
            var tightSvc = new BackupDestinationMigrationService(
                scope.ServiceProvider,
                vaultConfig,
                cloudOnboarding,
                TimeProvider.System,
                probe: tightProbe);
            var noSpace = await tightSvc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.LocalOnly,
                null,
                AppBackupCadence.Daily));
            Assert.Equal(AppBackupMigrationStatus.InsufficientSpace, noSpace.Status);
            Assert.Equal(AppBackupProvider.AppleICloudDrive, cloudOnboarding.GetSnapshot().BackupProvider);
        }
    }

    [Fact]
    public async Task ConflictResolution_Overwrite_RestoreFromExistingTarget_And_Cancel_PreserveAtomicity()
    {
        var caseRoot = Path.Combine(_tempRoot, "conflicts");
        var sourceDbPath = Path.Combine(caseRoot, "OriginDb", "kanakkupilla.db");
        var liveDbPath = Path.Combine(caseRoot, "LiveDb", "kanakkupilla.db");
        var targetArchiveRoot = Path.Combine(caseRoot, "SharedArchiveFolder");
        var secondaryArchiveRoot = Path.Combine(caseRoot, "SecondaryArchiveFolder");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceDbPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(liveDbPath)!);

        // Create verified archive snapshot inside targetArchiveRoot/Kanakkupilla/Backups containing "ArchiveRestoredAccount"
        var seedServices = new ServiceCollection();
        seedServices.AddInfrastructure(sourceDbPath, PrimaryDbKey);
        await using (var seedProvider = seedServices.BuildServiceProvider())
        {
            await SeedDatabaseAsync(seedProvider, "ArchiveRestoredAccount", userDisplayName: "Archive Owner");
            await using var scope = seedProvider.CreateAsyncScope();
            var seedSvc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var exported = await seedSvc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                targetArchiveRoot,
                AppBackupCadence.Daily));
            Assert.True(exported.IsSuccess);
        }

        // Now boot live workspace encrypted with same PrimaryDbKey containing "LiveModifiedAccount"
        var liveServices = new ServiceCollection();
        liveServices.AddInfrastructure(liveDbPath, PrimaryDbKey);
        await using var liveProvider = liveServices.BuildServiceProvider();
        await SeedDatabaseAsync(liveProvider, "LiveModifiedAccount", userDisplayName: "Live Owner");

        // 1. Prompt -> TargetBackupConflict
        await using (var scope = liveProvider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var promptOutcome = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                targetArchiveRoot,
                AppBackupCadence.Daily,
                ConflictResolution: AppBackupTargetConflictResolution.Prompt));

            Assert.Equal(AppBackupMigrationStatus.TargetBackupConflict, promptOutcome.Status);
            Assert.NotNull(promptOutcome.Conflict);
            Assert.True(promptOutcome.Conflict!.HasManifest);
            Assert.True(promptOutcome.Conflict.IsVerifiedIntact);
            Assert.True(promptOutcome.Conflict.KeyFingerprintMatches);
            Assert.Equal(AppBackupProvider.LocalOnly, promptOutcome.ActiveProvider);

            // 2. Cancel keeps LocalOnly and preserves archive
            var cancelOutcome = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                targetArchiveRoot,
                AppBackupCadence.Daily,
                ConflictResolution: AppBackupTargetConflictResolution.Cancel));
            Assert.Equal(AppBackupMigrationStatus.Cancelled, cancelOutcome.Status);
            Assert.Equal(AppBackupProvider.LocalOnly, cancelOutcome.ActiveProvider);

            // 3. RestoreFromExistingTarget replaces live DB atomically with ArchiveRestoredAccount
            var restoreOutcome = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                targetArchiveRoot,
                AppBackupCadence.Daily,
                ConflictResolution: AppBackupTargetConflictResolution.RestoreFromExistingTarget));
            Assert.True(restoreOutcome.IsSuccess);
            Assert.True(restoreOutcome.WorkspaceRestored);
            Assert.Equal(AppBackupProvider.CustomFolder, restoreOutcome.ActiveProvider);
        }

        // Verify live workspace DB now holds ArchiveRestoredAccount
        await using (var verifyScope = liveProvider.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var accountNames = await db.Accounts.AsNoTracking().Select(a => a.Name).ToListAsync();
            Assert.Contains("ArchiveRestoredAccount", accountNames);
            Assert.DoesNotContain("LiveModifiedAccount", accountNames);
        }

        // 4. OverwriteTargetWithCurrent on SecondaryArchiveFolder replaces pre-seeded files cleanly
        await using (var scope = liveProvider.CreateAsyncScope())
        {
            var onboarding = scope.ServiceProvider.GetRequiredService<IOnboardingExperienceService>();
            var secondaryResolved = onboarding.ResolveBackupDirectory(AppBackupProvider.CustomFolder, secondaryArchiveRoot);
            Directory.CreateDirectory(secondaryResolved);
            await File.WriteAllTextAsync(Path.Combine(secondaryResolved, "stale-old.enc"), "stale-garbage");

            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var overwriteOutcome = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                secondaryArchiveRoot,
                AppBackupCadence.Weekly,
                ConflictResolution: AppBackupTargetConflictResolution.OverwriteTargetWithCurrent));

            Assert.True(overwriteOutcome.IsSuccess);
            Assert.False(File.Exists(Path.Combine(secondaryResolved, "stale-old.enc")));
            await AssertEncryptedDeleteNormalizedSqlCipherAsync(
                Path.Combine(secondaryResolved, KanakkupillaBackupVaultConfiguration.SnapshotFileName),
                PrimaryDbKey,
                "ArchiveRestoredAccount");
        }
    }

    [Fact]
    public async Task Rejects_KeyFingerprintMismatch_CorruptSnapshot_ICloudStubs_And_NestedLiveVaultPath()
    {
        var caseRoot = Path.Combine(_tempRoot, "guards");
        var dbDir = Path.Combine(caseRoot, "AppData");
        var dbPath = Path.Combine(dbDir, "kanakkupilla.db");
        var foreignDbPath = Path.Combine(caseRoot, "ForeignData", "kanakkupilla.db");
        var foreignFolder = Path.Combine(caseRoot, "ForeignBackup");
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(Path.GetDirectoryName(foreignDbPath)!);

        // Seed foreign backup under SecondaryDbKey
        var foreignServices = new ServiceCollection();
        foreignServices.AddInfrastructure(foreignDbPath, SecondaryDbKey);
        await using (var foreignProvider = foreignServices.BuildServiceProvider())
        {
            await SeedDatabaseAsync(foreignProvider, "Foreign Secret", userDisplayName: "Other");
            await using var scope = foreignProvider.CreateAsyncScope();
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var exported = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                foreignFolder,
                AppBackupCadence.Daily));
            Assert.True(exported.IsSuccess);
        }

        // Boot primary workspace under PrimaryDbKey
        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath, PrimaryDbKey);
        await using var provider = services.BuildServiceProvider();
        await SeedDatabaseAsync(provider, "Primary Alive", userDisplayName: "Owner");

        await using (var scope = provider.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
            var vaultConfig = scope.ServiceProvider.GetRequiredService<KanakkupillaBackupVaultConfiguration>();
            var onboarding = scope.ServiceProvider.GetRequiredService<IOnboardingExperienceService>();

            // 1. Key fingerprint mismatch prevents restore and marks KeyFingerprintMatches=false
            var conflictPrompt = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                foreignFolder,
                AppBackupCadence.Daily,
                ConflictResolution: AppBackupTargetConflictResolution.Prompt));
            Assert.Equal(AppBackupMigrationStatus.TargetBackupConflict, conflictPrompt.Status);
            Assert.False(conflictPrompt.Conflict!.KeyFingerprintMatches);

            var mismatchedRestore = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                foreignFolder,
                AppBackupCadence.Daily,
                ConflictResolution: AppBackupTargetConflictResolution.RestoreFromExistingTarget));
            Assert.Equal(AppBackupMigrationStatus.KeyFingerprintMismatch, mismatchedRestore.Status);

            // 2. Forged key fingerprint in manifest + corrupt/wrong-key SQLCipher bytes fails read-only verification
            var foreignResolved = onboarding.ResolveBackupDirectory(AppBackupProvider.CustomFolder, foreignFolder);
            var manifestPath = Path.Combine(foreignResolved, InnvtBackupArchiveManifest.FileName);
            var manifestJson = await File.ReadAllTextAsync(manifestPath);
            var secondaryFp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SecondaryDbKey))).ToLowerInvariant();
            await File.WriteAllTextAsync(
                manifestPath,
                manifestJson.Replace(secondaryFp, vaultConfig.KeyFingerprintSha256, StringComparison.OrdinalIgnoreCase));

            var forgedRestore = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                foreignFolder,
                AppBackupCadence.Daily,
                ConflictResolution: AppBackupTargetConflictResolution.RestoreFromExistingTarget));
            Assert.Equal(AppBackupMigrationStatus.VerificationFailed, forgedRestore.Status);

            // 3. Nested / LiveVault CustomFolder path rejection
            var nestedInVault = await svc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.CustomFolder,
                dbDir,
                AppBackupCadence.Daily));
            Assert.Equal(AppBackupMigrationStatus.InvalidNestedOrLiveVaultPath, nestedInVault.Status);

            // 4. Unhydrated .icloud stub inside active source backup folder blocks migration cleanly
            var cloudOnboarding = new TempCloudOnboardingService(caseRoot);
            Directory.CreateDirectory(cloudOnboarding.ICloudDir);
            await File.WriteAllTextAsync(Path.Combine(cloudOnboarding.ICloudDir, ".kanakkupilla-backup.enc.icloud"), "stub");
            cloudOnboarding.UpdateBackupPreference(AppBackupProvider.AppleICloudDrive, null, AppBackupCadence.Daily);

            var stubGuardedSvc = new BackupDestinationMigrationService(
                scope.ServiceProvider,
                vaultConfig,
                cloudOnboarding,
                TimeProvider.System);
            var stubBlocked = await stubGuardedSvc.SwitchBackupDestinationAsync(new AppBackupSwitchRequest(
                AppBackupProvider.GoogleDrive,
                null,
                AppBackupCadence.Daily));
            Assert.Equal(AppBackupMigrationStatus.SourceCloudFilesNotDownloaded, stubBlocked.Status);
            Assert.NotEmpty(stubBlocked.Message);
        }

        // Primary live database must remain intact across every rejection
        await using (var verifyScope = provider.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            Assert.Contains("Primary Alive", await db.Accounts.Select(a => a.Name).ToListAsync());
        }
    }

    [Fact]
    public async Task RecoverInterruptedMigrationAsync_RestoresAsideTarget_And_LeavesZeroStagingArtifacts()
    {
        var caseRoot = Path.Combine(_tempRoot, "recovery");
        var dbDir = Path.Combine(caseRoot, "AppData");
        var dbPath = Path.Combine(dbDir, "kanakkupilla.db");
        var customTarget = Path.Combine(caseRoot, "RecoverTarget", "Kanakkupilla", "Backups");
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(customTarget);

        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath, PrimaryDbKey);
        await using var provider = services.BuildServiceProvider();
        await SeedDatabaseAsync(provider, "Recovered Vault", userDisplayName: "Recovery User");

        await using var scope = provider.CreateAsyncScope();
        var onboarding = scope.ServiceProvider.GetRequiredService<IOnboardingExperienceService>();
        var localSource = onboarding.ResolveBackupDirectory(AppBackupProvider.LocalOnly);
        Directory.CreateDirectory(localSource);
        onboarding.CompleteOnboarding(new AppOnboardingCompletionRequest(
            AppBackupProvider.CustomFolder,
            Path.Combine(caseRoot, "RecoverTarget"),
            AppBackupCadence.Daily));

        // Simulate crash mid-migration: orphaned staging dir, aside dir holding original target backup, and journal file
        var stagingDir = Path.Combine(customTarget, ".innvt-migration-staging-deadbeef");
        var asideDir = Path.Combine(customTarget, ".innvt-migration-prev-deadbeef");
        Directory.CreateDirectory(stagingDir);
        Directory.CreateDirectory(asideDir);
        await File.WriteAllTextAsync(Path.Combine(stagingDir, "partial.tmp"), "partial");
        await File.WriteAllTextAsync(Path.Combine(asideDir, "preserved-backup.enc"), "aside-data");

        var journalStore = new FileBackupMigrationJournalStore(onboarding.StateDirectory);
        await journalStore.SaveAsync(new InnvtBackupMigrationJournalEntry
        {
            MigrationId = "deadbeef",
            Stage = InnvtBackupMigrationStage.VerifyingTarget,
            Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localSource, InnvtBackupCadence.Daily),
            Target = new InnvtBackupEndpoint(InnvtBackupProvider.CustomFolder, customTarget, InnvtBackupCadence.Daily, Path.Combine(caseRoot, "RecoverTarget")),
            StagingDirectoryPath = stagingDir,
            BackupAsideDirectoryPath = asideDir,
            Disposition = InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
            UpdatedUtc = DateTimeOffset.UtcNow,
        }, CancellationToken.None);

        var svc = scope.ServiceProvider.GetRequiredService<IBackupDestinationMigrationService>();
        var cleaned = await svc.RecoverInterruptedMigrationAsync();

        Assert.True(cleaned >= 1);
        Assert.False(Directory.Exists(stagingDir));
        Assert.False(Directory.Exists(asideDir));
        Assert.True(File.Exists(Path.Combine(customTarget, "preserved-backup.enc")));
        Assert.Null(await journalStore.LoadAsync(CancellationToken.None));
        Assert.Empty(Directory.EnumerateFileSystemEntries(customTarget, ".innvt-migration-*"));
    }

    private static async Task SeedDatabaseAsync(ServiceProvider provider, string accountName, string userDisplayName)
    {
        await using var scope = provider.CreateAsyncScope();
        var init = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
        await init.InitializeSchemaAsync();

        var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
        var user = new User { Id = Guid.NewGuid(), DisplayName = userDisplayName };
        var account = new Account { Id = Guid.NewGuid(), UserId = user.Id, Name = accountName };
        db.Users.Add(user);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
    }

    private static async Task AssertEncryptedDeleteNormalizedSqlCipherAsync(
        string snapshotPath,
        string encryptionKey,
        string expectedAccountName)
    {
        Assert.True(File.Exists(snapshotPath), $"Expected snapshot at {snapshotPath}");
        Assert.False(File.Exists(snapshotPath + "-wal"), "Snapshot must not have -wal sidecar.");
        Assert.False(File.Exists(snapshotPath + "-shm"), "Snapshot must not have -shm sidecar.");

        var header = new byte[PlaintextSqliteMagic.Length];
        await using (var fs = File.OpenRead(snapshotPath))
        {
            var read = await fs.ReadAsync(header);
            Assert.Equal(PlaintextSqliteMagic.Length, read);
        }
        Assert.False(header.AsSpan().SequenceEqual(PlaintextSqliteMagic), "Backup snapshot must be SQLCipher encrypted, not plaintext SQLite.");

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = snapshotPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            Password = encryptionKey,
        };
        await using var conn = new SqliteConnection(builder.ToString());
        await conn.OpenAsync();

        await using (var modeCmd = conn.CreateCommand())
        {
            modeCmd.CommandText = "PRAGMA journal_mode;";
            var mode = Convert.ToString(await modeCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.Equal("delete", mode, ignoreCase: true);
        }

        await using (var intCmd = conn.CreateCommand())
        {
            intCmd.CommandText = "PRAGMA integrity_check;";
            Assert.Equal("ok", Convert.ToString(await intCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture), ignoreCase: true);
        }

        await using (var acctCmd = conn.CreateCommand())
        {
            acctCmd.CommandText = "SELECT Name FROM Accounts LIMIT 10;";
            var names = new List<string>();
            await using var reader = await acctCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                names.Add(reader.GetString(0));
            Assert.Contains(expectedAccountName, names);
        }

        SqliteConnection.ClearPool(conn);
    }

    private sealed class OverrideProbe(long freeBytes) : IBackupDestinationProbe
    {
        public string NormalizeCanonicalPath(string path) => FileSystemBackupDestinationProbe.Instance.NormalizeCanonicalPath(path);

        public Task<InnvtBackupDestinationProbeResult> ProbeWriteAccessAsync(string targetDirectory, CancellationToken cancellationToken) =>
            Task.FromResult(new InnvtBackupDestinationProbeResult(true, true, NormalizeCanonicalPath(targetDirectory), freeBytes));

        public Task<IReadOnlyList<string>> DetectUnhydratedCloudStubsAsync(string directory, CancellationToken cancellationToken) =>
            FileSystemBackupDestinationProbe.Instance.DetectUnhydratedCloudStubsAsync(directory, cancellationToken);

        public long? TryGetAvailableFreeSpaceBytes(string targetDirectory) => freeBytes;
    }

    private sealed class TempCloudOnboardingService : IOnboardingExperienceService
    {
        public string LocalDir { get; }
        public string GoogleDriveDir { get; }
        public string OneDriveDir { get; }
        public string ICloudDir { get; }
        public string StateDirectory { get; }
        public string CurrentAppVersion => "0.2.2";
        public string CurrentTermsVersion => "2026-12-30";

        private AppOnboardingSnapshot _snapshot;

        public TempCloudOnboardingService(string root)
        {
            StateDirectory = Path.Combine(root, "AppData");
            LocalDir = Path.Combine(StateDirectory, "Backups");
            GoogleDriveDir = Path.Combine(root, "GoogleDriveMock", "Kanakkupilla", "Backups");
            OneDriveDir = Path.Combine(root, "OneDriveMock", "Kanakkupilla", "Backups");
            ICloudDir = Path.Combine(root, "iCloudMock", "Kanakkupilla", "Backups");
            Directory.CreateDirectory(StateDirectory);
            Directory.CreateDirectory(LocalDir);

            IReadOnlyList<AppBackupDestinationOption> locations =
            [
                new(AppBackupProvider.LocalOnly, "This Device Only", "Local", LocalDir, true),
                new(AppBackupProvider.AppleICloudDrive, "Apple iCloud Drive", "iCloud", ICloudDir, true),
                new(AppBackupProvider.GoogleDrive, "Google Drive", "Google Drive", GoogleDriveDir, true),
                new(AppBackupProvider.OneDrive, "Microsoft OneDrive", "OneDrive", OneDriveDir, true),
                new(AppBackupProvider.CustomFolder, "Custom Folder", "Custom", null, true),
            ];
            _snapshot = new AppOnboardingSnapshot(
                true, CurrentAppVersion, CurrentTermsVersion, DateTimeOffset.UtcNow,
                AppBackupProvider.LocalOnly, null, LocalDir, AppBackupCadence.Daily, locations);
        }

        public AppStartupRoute EvaluateStartupRoute(bool hasWhatsNewContent) => AppStartupRoute.WorkspaceReady;
        public AppOnboardingSnapshot GetSnapshot() => _snapshot;
        public IReadOnlyList<AppBackupDestinationOption> DetectBackupLocations() => _snapshot.DetectedLocations;

        public string ResolveBackupDirectory(AppBackupProvider provider, string? customFolderPath = null) => provider switch
        {
            AppBackupProvider.LocalOnly => LocalDir,
            AppBackupProvider.AppleICloudDrive => ICloudDir,
            AppBackupProvider.GoogleDrive => GoogleDriveDir,
            AppBackupProvider.OneDrive => OneDriveDir,
            AppBackupProvider.CustomFolder => Path.Combine(Path.GetFullPath(customFolderPath!), "Kanakkupilla", "Backups"),
            _ => throw new InvalidOperationException("Unsupported provider."),
        };

        public AppOnboardingSnapshot CompleteOnboarding(AppOnboardingCompletionRequest request) => _snapshot;
        public AppOnboardingSnapshot MarkWhatsNewSeen() => _snapshot;
        public AppOnboardingSnapshot ResetForFreshStart() => _snapshot;

        public AppOnboardingSnapshot UpdateBackupPreference(AppBackupProvider provider, string? customFolderPath, AppBackupCadence cadence)
        {
            _snapshot = _snapshot with
            {
                BackupProvider = provider,
                BackupCustomPath = customFolderPath,
                ResolvedBackupDirectory = ResolveBackupDirectory(provider, customFolderPath),
                BackupCadence = cadence,
            };
            return _snapshot;
        }

        public string? WriteEncryptedBackupSidecarManifest(string directoryPath, AppBackupProvider provider, AppBackupCadence cadence) => null;
    }
}
#endif
