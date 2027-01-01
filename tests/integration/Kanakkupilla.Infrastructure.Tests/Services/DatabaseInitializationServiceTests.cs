using System.Collections.Concurrent;
using System.Text;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Domain.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class DatabaseInitializationServiceTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"kanakkupilla-initialization-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");
    private ServiceProvider _serviceProvider = null!;
    private AsyncServiceScope _scope;
    private KanakkupillaDbContext _context = null!;
    private IDatabaseInitializationService _service = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        SqlCipherTestRuntime.Configure();
        var services = new ServiceCollection();
        services.AddInfrastructure(DatabasePath, "initialization-test-device-key");
        _serviceProvider = services.BuildServiceProvider();
        _scope = _serviceProvider.CreateAsyncScope();
        _context = _scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
        _service = _scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _serviceProvider.DisposeAsync();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task InitializeSchemaAsync_AppliesAllMigrationsWithoutSeedingReferenceData()
    {
        await _service.InitializeSchemaAsync();
        await _service.InitializeSchemaAsync();

        var pendingMigrations = await _context.Database.GetPendingMigrationsAsync();

        Assert.Empty(pendingMigrations);
        Assert.Empty(await _context.FinancialTips.ToListAsync());
    }

    [Fact]
    public void MigrationSnapshot_MatchesTheCurrentModel()
    {
        Assert.False(_context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task InitializeSchemaAsync_RejectsUnknownMigrationHistory()
    {
        await _service.InitializeSchemaAsync();
        await _context.Database.ExecuteSqlRawAsync(
            "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) "
            + "VALUES ('99999999999999_FutureSchema', '99.0.0');");

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => _service.InitializeSchemaAsync());

        Assert.Contains("newer or incompatible app version", exception.Message);
        Assert.Contains("99999999999999_FutureSchema", exception.Message);
    }

    [Fact]
    public async Task InitializeSchemaAsync_ExistingSchemaCreatesEncryptedSafetyBackup()
    {
        const string firstMigration = "20260521143648_InitialPhaseOneLocalCore";
        await _context.Database.MigrateAsync(firstMigration);

        await _service.InitializeSchemaAsync();

        Assert.Empty(await _context.Database.GetPendingMigrationsAsync());
        var safetyDirectory = Path.Combine(_directory, "MigrationSafetyBackups");
        var safetyPath = Assert.Single(Directory.EnumerateFiles(safetyDirectory, "*.db"));
        var header = new byte[16];
        await using var stream = File.OpenRead(safetyPath);
        await stream.ReadExactlyAsync(header);
        Assert.NotEqual("SQLite format 3\0", Encoding.ASCII.GetString(header));
    }

    [Fact]
    public async Task InitializeSchemaAsync_MigrationFailureRestoresOriginalDatabase()
    {
        const string firstMigration = "20260521143648_InitialPhaseOneLocalCore";
        await _context.Database.MigrateAsync(firstMigration);
        await _context.Database.ExecuteSqlRawAsync(
            "CREATE TABLE ExchangeRates (Id TEXT PRIMARY KEY NOT NULL);");

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => _service.InitializeSchemaAsync());

        Assert.Contains("original encrypted database was restored", exception.Message);
        Assert.Equal(
            [firstMigration],
            (await _context.Database.GetAppliedMigrationsAsync()).ToArray());
        await _context.Database.OpenConnectionAsync();
        await using var command = _context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA table_info(ExchangeRates);";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("Id", reader.GetString(1));
        Assert.False(await reader.ReadAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeSchemaAsync_ExistingTablesWithoutHistoryAreRetained(bool emptyHistory)
    {
        await _service.InitializeSchemaAsync();
        _context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Retain existing profile" });
        await _context.SaveChangesAsync();
        await _context.Database.ExecuteSqlRawAsync(emptyHistory
            ? "DELETE FROM __EFMigrationsHistory;"
            : "DROP TABLE __EFMigrationsHistory;");

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.InitializeSchemaAsync());

        Assert.Contains("no migration history", failure.Message);
        Assert.Equal("Retain existing profile", (await _context.Users.SingleAsync()).DisplayName);
        Assert.False(Directory.Exists(Path.Combine(_directory, "MigrationSafetyBackups")));
    }

    [Fact]
    public async Task InitializeSchemaAsync_NonContiguousKnownHistoryIsRefusedBeforeMigration()
    {
        await _service.InitializeSchemaAsync();
        var first = _context.Database.GetMigrations().Order(StringComparer.Ordinal).First();
        await _context.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId={first};");
        var retainedHistory = (await _context.Database.GetAppliedMigrationsAsync()).ToArray();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.InitializeSchemaAsync());

        Assert.Contains("incomplete or out of order", failure.Message);
        Assert.Equal(retainedHistory, (await _context.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.False(Directory.Exists(Path.Combine(_directory, "MigrationSafetyBackups")));
    }

    [Fact]
    public async Task InitializeSchemaAsync_DuplicateKnownMigrationHistoryIsRefusedWithoutChangingData()
    {
        await _service.InitializeSchemaAsync();
        _context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Keep duplicate-history profile" });
        await _context.SaveChangesAsync();
        var originalHistory = (await _context.Database.GetAppliedMigrationsAsync()).ToArray();
        var duplicateId = originalHistory[0];
        await _context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE __DuplicateHistory AS
                SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory;
            DROP TABLE __EFMigrationsHistory;
            ALTER TABLE __DuplicateHistory RENAME TO __EFMigrationsHistory;
            """);
        await _context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO __EFMigrationsHistory(MigrationId, ProductVersion)
                SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory WHERE MigrationId={duplicateId};
            """);
        var retainedHistory = await _context.Database.SqlQueryRaw<string>(
            "SELECT MigrationId AS Value FROM __EFMigrationsHistory ORDER BY MigrationId").ToArrayAsync();
        Assert.True(originalHistory.ToHashSet(StringComparer.Ordinal).SetEquals(retainedHistory));
        Assert.Equal(originalHistory.Length + 1, retainedHistory.Length);
        Assert.Equal(2, retainedHistory.Count(id => id == duplicateId));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.InitializeSchemaAsync());

        Assert.Equal("The original migration history contains duplicate entries.", failure.Message);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep duplicate-history profile", (await _context.Users.SingleAsync()).DisplayName);
        Assert.Equal(retainedHistory, await _context.Database.SqlQueryRaw<string>(
            "SELECT MigrationId AS Value FROM __EFMigrationsHistory ORDER BY MigrationId").ToArrayAsync());
        Assert.False(Directory.Exists(Path.Combine(_directory, "MigrationSafetyBackups")));
        Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Fact]
    public async Task InitializeSchemaAsync_ReconcilesInterruptedBoundaryBeforeReadingMigrationHistory()
    {
        await _service.InitializeSchemaAsync();
        _context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Original profile" });
        await _context.SaveChangesAsync();
        await SqliteWalCheckpoint.RequireCompleteAsync(_context.Database.GetDbConnection(), CancellationToken.None);
        await _context.Database.CloseConnectionAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var original = Path.Combine(_directory, "MigrationSafetyBackups", "Kanakkupilla-pre-migration-interrupted.db");
        _ = DatabaseFileRecovery.Begin(DatabasePath, original);
        File.WriteAllBytes(DatabasePath, "interrupted invalid database"u8.ToArray());

        await _service.InitializeSchemaAsync();

        _context.ChangeTracker.Clear();
        Assert.Equal("Original profile", (await _context.Users.SingleAsync()).DisplayName);
        Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
        Assert.True(File.Exists(original));
    }

    [Fact]
    public async Task InitializeSchemaAsync_RecoveryFailurePreservesMigrationAndRecoveryErrors()
    {
        await _context.Database.MigrateAsync("20260521143648_InitialPhaseOneLocalCore");
        await _context.Database.ExecuteSqlRawAsync("CREATE TABLE ExchangeRates (Id TEXT PRIMARY KEY NOT NULL);");
        var service = new DatabaseInitializationService(_context,
            _scope.ServiceProvider.GetRequiredService<IDailyTipService>(), TimeProvider.System,
            (path, safetyPath) =>
            {
                var recovery = DatabaseFileRecovery.Begin(path, safetyPath);
                // A missing original models unavailable recovery media, separately from the migration fault.
                File.Delete(safetyPath);
                return recovery;
            });

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.InitializeSchemaAsync());

        Assert.Contains("automatic recovery could not finish", failure.Message);
        var errors = Assert.IsType<AggregateException>(failure.InnerException);
        Assert.Equal(2, errors.InnerExceptions.Count);
        Assert.IsType<Microsoft.Data.Sqlite.SqliteException>(errors.InnerExceptions[0]);
        Assert.IsType<FileNotFoundException>(errors.InnerExceptions[1]);
        Assert.True(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Fact]
    public void ProductionRegistration_EnablesCallerThreadCompiledModelInitialization()
    {
        var isEnabled = AppContext.TryGetSwitch(
            "Microsoft.EntityFrameworkCore.Issue31751",
            out var enabled) && enabled;

        Assert.True(isEnabled);
    }

    [Fact]
    public async Task SynchronizeReferenceDataAsync_IsExplicitAndIdempotent()
    {
        await _service.InitializeSchemaAsync();

        const string manifestJson =
            """
            {
              "schemaVersion": 1,
              "contentVersion": "2026.7.1",
              "locale": "en-IN",
              "status": "approved",
              "reviewedOn": "2026-07-19",
              "reviewOwner": "Test reviewers",
              "adviceBoundary": "General education only.",
              "sources": [
                {
                  "id": "official-source",
                  "publisher": "Official publisher",
                  "title": "Education material",
                  "url": "https://example.test/education",
                  "accessedOn": "2026-07-19"
                }
              ],
              "items": [
                {
                  "id": 1,
                  "category": "saving",
                  "title": "First",
                  "content": "First tip",
                  "sourceIds": ["official-source"],
                  "contextKeys": ["test"]
                },
                {
                  "id": 2,
                  "category": "budgeting",
                  "title": "Second",
                  "content": "Second tip",
                  "sourceIds": ["official-source"],
                  "contextKeys": ["test"]
                }
              ]
            }
            """;

        await using (var firstManifest = CreateManifestStream(manifestJson))
            await _service.SynchronizeReferenceDataAsync(firstManifest);
        await using (var secondManifest = CreateManifestStream(manifestJson))
            await _service.SynchronizeReferenceDataAsync(secondManifest);

        Assert.Equal(2, await _context.FinancialTips.CountAsync());
    }

    [Fact]
    public async Task InitializeSchemaAsync_MigrationFailureRollback_PreservesExternallyRotatedCredentials()
    {
        const string firstMigration = "20260521143648_InitialPhaseOneLocalCore";
        const string rotatedDbKey = "rotated-device-db-key-v2";
        const string rotatedFxKey = "rotated-fx-api-key-v2";
        const string rotatedGatewayAddress = "https://gateway.example.invalid/rotated/";
        const string rotatedGatewayToken = "rotated-gateway-token-0123456789abcdef";

        var isolatedDbPath = Path.Combine(_directory, "g063-14-rollback.db");
        var storage = new RecordingCredentialStorage();
        await storage.SetAsync("db_encryption_key", rotatedDbKey);

        var services = new ServiceCollection();
        services.AddInfrastructure(isolatedDbPath, rotatedDbKey);
        services.AddSingleton<ISecureStorageService>(storage);

        await using (var provider = services.BuildServiceProvider())
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var init = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
            var fx = provider.GetRequiredService<ILiveExchangeRateService>();
            var gateway = provider.GetRequiredService<IOptionalGatewayConnectionService>();

            await db.Database.MigrateAsync(firstMigration);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Users(Id,DisplayName,PreferredCurrency,PreferredLanguage,ThemePreference,HasCompletedSetup,IsPinEnabled,IsBiometricEnabled,FontScale,CreatedAtUtc)
                VALUES({Guid.NewGuid().ToString("D").ToUpperInvariant()},'Retain rotated credential profile','INR','en','System',1,0,0,1,'2026-05-21 00:00:00');
                """);
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE ExchangeRates (Id TEXT PRIMARY KEY NOT NULL);");

            var fxSaved = await fx.ReplaceApiKeyAsync(rotatedFxKey);
            Assert.True(fxSaved.HasApiKey);
            var fxEnabled = await fx.SetEnabledAsync(true);
            Assert.True(fxEnabled.Enabled);

            var gwSaved = await gateway.SaveConfigurationAsync(rotatedGatewayAddress, rotatedGatewayToken, consentEnabled: true);
            Assert.True(gwSaved.HasConfiguration && gwSaved.HasAccessToken && gwSaved.ConsentEnabled);

            var beforeSnapshot = storage.Snapshot();
            var writesBefore = storage.Writes;
            var removalsBefore = storage.Removals;

            var failure = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => init.InitializeSchemaAsync());

            Assert.Contains("original encrypted database was restored", failure.Message);
            Assert.Equal([firstMigration], (await db.Database.GetAppliedMigrationsAsync()).ToArray());
            Assert.Equal(writesBefore, storage.Writes);
            Assert.Equal(removalsBefore, storage.Removals);
            Assert.Equal(beforeSnapshot, storage.Snapshot());
            Assert.Equal(rotatedDbKey, EncryptionKeyProvider.DiscoverExisting(storage).GetExistingValue());
        }

        var verifyServices = new ServiceCollection();
        verifyServices.AddInfrastructure(isolatedDbPath, rotatedDbKey);
        verifyServices.AddSingleton<ISecureStorageService>(storage);
        await using (var verifyProvider = verifyServices.BuildServiceProvider())
        {
            var fxAfter = await verifyProvider.GetRequiredService<ILiveExchangeRateService>().GetStatusAsync();
            var gwAfter = await verifyProvider.GetRequiredService<IOptionalGatewayConnectionService>().LoadConfigurationAsync();

            Assert.True(fxAfter.HasApiKey);
            Assert.True(fxAfter.Enabled);
            Assert.True(gwAfter.HasConfiguration);
            Assert.True(gwAfter.HasAccessToken);
            Assert.True(gwAfter.ConsentEnabled);
            Assert.Contains(rotatedFxKey, storage.Snapshot()["exchange_rate_api_configuration_v1"], StringComparison.Ordinal);
            Assert.Contains(rotatedGatewayToken, storage.Snapshot()["optional_gateway_configuration_v1"], StringComparison.Ordinal);
        }

        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task InitializeSchemaAsync_RefusedNewerSchemaVersion_PreservesExternallyRotatedCredentials()
    {
        const string rotatedDbKey = "rotated-device-db-key-v3";
        const string rotatedFxKey = "rotated-fx-api-key-future-v3";
        const string rotatedGatewayAddress = "https://gateway.example.invalid/v3/";
        const string rotatedGatewayToken = "rotated-gateway-token-future-0123456789";

        var isolatedDbPath = Path.Combine(_directory, "g063-14-future-schema.db");
        var storage = new RecordingCredentialStorage();
        await storage.SetAsync("db_encryption_key", rotatedDbKey);

        var services = new ServiceCollection();
        services.AddInfrastructure(isolatedDbPath, rotatedDbKey);
        services.AddSingleton<ISecureStorageService>(storage);

        await using (var provider = services.BuildServiceProvider())
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var init = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
            var fx = provider.GetRequiredService<ILiveExchangeRateService>();
            var gateway = provider.GetRequiredService<IOptionalGatewayConnectionService>();

            await init.InitializeSchemaAsync();
            db.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Keep newer schema profile" });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) "
                + "VALUES ('99999999999999_FutureSchema', '99.0.0');");

            Assert.True((await fx.ReplaceApiKeyAsync(rotatedFxKey)).HasApiKey);
            Assert.True((await fx.SetEnabledAsync(true)).Enabled);
            Assert.True((await gateway.SaveConfigurationAsync(rotatedGatewayAddress, rotatedGatewayToken, consentEnabled: true)).ConsentEnabled);

            var beforeSnapshot = storage.Snapshot();
            var writesBefore = storage.Writes;
            var removalsBefore = storage.Removals;

            var failure = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => init.InitializeSchemaAsync());

            Assert.Contains("newer or incompatible app version", failure.Message);
            Assert.Contains("99999999999999_FutureSchema", failure.Message);
            Assert.Equal(writesBefore, storage.Writes);
            Assert.Equal(removalsBefore, storage.Removals);
            Assert.Equal(beforeSnapshot, storage.Snapshot());
            Assert.Equal(rotatedDbKey, EncryptionKeyProvider.DiscoverExisting(storage).GetExistingValue());
        }

        var verifyServices = new ServiceCollection();
        verifyServices.AddInfrastructure(isolatedDbPath, rotatedDbKey);
        verifyServices.AddSingleton<ISecureStorageService>(storage);
        await using (var verifyProvider = verifyServices.BuildServiceProvider())
        {
            var fxAfter = await verifyProvider.GetRequiredService<ILiveExchangeRateService>().GetStatusAsync();
            var gwAfter = await verifyProvider.GetRequiredService<IOptionalGatewayConnectionService>().LoadConfigurationAsync();

            Assert.True(fxAfter.HasApiKey);
            Assert.True(fxAfter.Enabled);
            Assert.True(gwAfter.HasConfiguration);
            Assert.True(gwAfter.HasAccessToken);
            Assert.True(gwAfter.ConsentEnabled);
            Assert.Contains(rotatedFxKey, storage.Snapshot()["exchange_rate_api_configuration_v1"], StringComparison.Ordinal);
            Assert.Contains(rotatedGatewayToken, storage.Snapshot()["optional_gateway_configuration_v1"], StringComparison.Ordinal);
        }

        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task ImportHistoricalBackup_PreservesDeviceConnectionCredentials_AndRestoresBackupPinSecuritySettings()
    {
        const string historicalMigration = "20260717115155_HardenPinCredentials";
        const string recoveryPassword = "portable-recovery-password-1234";
        const string backupPin = "2468";
        const string deviceDbKey = "device-owned-db-key-v1";
        const string deviceFxKey = "device-fx-api-key-retained-01";
        const string deviceGatewayAddress = "https://gateway.example.invalid/device/";
        const string deviceGatewayToken = "device-gateway-token-retained-0123456789";

        var historicalPath = Path.Combine(_directory, "g063-14-historical.db");
        var targetDbPath = Path.Combine(_directory, "g063-14-target.db");
        var hasher = new Argon2PinCredentialHasher();
        var backupPinHash = await hasher.HashAsync(backupPin);

        await using var backupStream = new MemoryStream();
        var historicalOptions = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite($"Data Source={historicalPath};Password=historical-source-key")
            .Options;
        await using (var historicalDb = new KanakkupillaDbContext(historicalOptions))
        {
            await historicalDb.Database.MigrateAsync(historicalMigration);
            await historicalDb.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Users(Id,DisplayName,PreferredCurrency,PreferredLanguage,ThemePreference,HasCompletedSetup,IsPinEnabled,PinHash,IsBiometricEnabled,FontScale,CreatedAtUtc,FailedPinAttempts)
                VALUES({Guid.NewGuid().ToString("D").ToUpperInvariant()},'Backup protected profile','INR','en','System',1,1,{backupPinHash},1,1,'2026-07-17 00:00:00',2);
                """);
            var historicalBackup = new BackupService(historicalDb, TimeProvider.System);
            var exported = await historicalBackup.ExportAsync(backupStream, recoveryPassword);
            Assert.Equal(historicalMigration, exported.DatabaseSchemaVersion);
        }

        var storage = new RecordingCredentialStorage();
        await storage.SetAsync("db_encryption_key", deviceDbKey);

        var services = new ServiceCollection();
        services.AddInfrastructure(targetDbPath, deviceDbKey);
        services.AddSingleton<ISecureStorageService>(storage);

        await using (var provider = services.BuildServiceProvider())
        {
            await using (var initScope = provider.CreateAsyncScope())
            {
                var init = initScope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
                var db = initScope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
                await init.InitializeSchemaAsync();
                db.Users.Add(new User
                {
                    Id = Guid.NewGuid(),
                    DisplayName = "Current local profile",
                    IsPinEnabled = false,
                    IsBiometricEnabled = false,
                    PinHash = null,
                });
                await db.SaveChangesAsync();
            }

            var fx = provider.GetRequiredService<ILiveExchangeRateService>();
            var gateway = provider.GetRequiredService<IOptionalGatewayConnectionService>();
            Assert.True((await fx.ReplaceApiKeyAsync(deviceFxKey)).HasApiKey);
            Assert.True((await fx.SetEnabledAsync(true)).Enabled);
            Assert.True((await gateway.SaveConfigurationAsync(deviceGatewayAddress, deviceGatewayToken, consentEnabled: true)).ConsentEnabled);

            backupStream.Position = 0;
            var backupFacade = provider.GetRequiredKeyedService<IBackupService>(LocalDataServiceKeys.Ui);
            var restoredMetadata = await backupFacade.ImportAsync(backupStream, recoveryPassword);
            Assert.Equal(historicalMigration, restoredMetadata.DatabaseSchemaVersion);

            var fxAfter = await fx.GetStatusAsync();
            var gwAfter = await gateway.LoadConfigurationAsync();
            var snapshot = storage.Snapshot();

            Assert.Equal(deviceDbKey, snapshot["db_encryption_key"]);
            Assert.True(fxAfter.HasApiKey);
            Assert.False(fxAfter.Enabled);
            Assert.Contains(deviceFxKey, snapshot["exchange_rate_api_configuration_v1"], StringComparison.Ordinal);

            Assert.True(gwAfter.HasConfiguration);
            Assert.True(gwAfter.HasAccessToken);
            Assert.False(gwAfter.ConsentEnabled);
            Assert.Contains(deviceGatewayAddress, snapshot["optional_gateway_configuration_v1"], StringComparison.Ordinal);
            Assert.Contains(deviceGatewayToken, snapshot["optional_gateway_configuration_v1"], StringComparison.Ordinal);

            var setupFacade = provider.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            var security = await setupFacade.GetSecuritySettingsAsync();
            Assert.True(security.IsPinEnabled);
            Assert.True(security.IsBiometricEnabled);
            Assert.True(security.HasPin);

            var validBackupPin = await setupFacade.VerifyPinAsync(backupPin);
            Assert.True(validBackupPin.Succeeded);

            var wrongRecoveryAsPin = await setupFacade.VerifyPinAsync(recoveryPassword);
            Assert.False(wrongRecoveryAsPin.Succeeded);

            await using var verifyScope = provider.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var restoredUser = await verifyDb.Users.SingleAsync();
            Assert.Equal("Backup protected profile", restoredUser.DisplayName);
            Assert.Equal(backupPinHash, restoredUser.PinHash);
            Assert.Empty(await verifyDb.Database.GetPendingMigrationsAsync());
        }

        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task InitializeSchemaAsync_CapturesVerifiedPreMigrationSnapshotAndEnforcesRollingRetention()
    {
        const string initialMigration = "20260521143648_InitialPhaseOneLocalCore";
        var dbPath = Path.Combine(_directory, "wave35-snapshot-retention.db");
        var snapshotDir = Path.Combine(_directory, "migration-snapshots");

        for (var iteration = 0; iteration < 4; iteration++)
        {
            var services = new ServiceCollection();
            services.AddInfrastructure(dbPath, "wave35-snapshot-key");

            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var init = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();

            if (iteration == 0)
                await db.Database.MigrateAsync(initialMigration);

            await init.InitializeSchemaAsync();
        }

        SqliteConnection.ClearAllPools();

        Assert.True(Directory.Exists(snapshotDir));
        var manifests = Directory.GetFiles(snapshotDir, "*.sha384.json", SearchOption.TopDirectoryOnly);
        var backups = Directory.GetFiles(snapshotDir, "*.bak", SearchOption.TopDirectoryOnly);
        Assert.NotEmpty(manifests);
        Assert.InRange(manifests.Length, 1, 3);
        Assert.Equal(manifests.Length, backups.Length);

        foreach (var manifestPath in manifests)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(await File.ReadAllBytesAsync(manifestPath));
            var root = doc.RootElement;
            var snapName = root.GetProperty("snapshotFileName").GetString();
            var expectedSha = root.GetProperty("plaintextSha384").GetString();
            Assert.False(string.IsNullOrWhiteSpace(snapName));
            Assert.False(string.IsNullOrWhiteSpace(expectedSha));

            var snapPath = Path.Combine(snapshotDir, snapName!);
            Assert.True(File.Exists(snapPath));
            var actualSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA384.HashData(await File.ReadAllBytesAsync(snapPath)));
            Assert.Equal(expectedSha, actualSha, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task InitializeSchemaAsync_RefusedNewerSchemaVersion_ThrowsDowngradeRequiredRecoveryException()
    {
        var dbPath = Path.Combine(_directory, "wave35-downgrade.db");
        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath, "wave35-downgrade-key");

        await using (var provider = services.BuildServiceProvider())
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var init = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();

            await init.InitializeSchemaAsync();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('20991231235959_FutureSchema', '10.0.99');");

            var ex = await Assert.ThrowsAsync<Kanakkupilla.Application.Services.DatabaseMigrationRecoveryRequiredException>(
                () => init.InitializeSchemaAsync());
            Assert.Equal(Kanakkupilla.Application.Services.DatabaseMigrationRecoveryKind.DowngradeRequired, ex.Kind);
            Assert.Contains("newer or incompatible app version", ex.Message, StringComparison.Ordinal);
        }

        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task InitializeSchemaAsync_MigrationFailureAfterSnapshot_RestoresSnapshotAndThrowsMigrationFailedRestored()
    {
        const string initialMigration = "20260521143648_InitialPhaseOneLocalCore";
        const string dbKey = "wave35-rollback-snapshot-key";
        var dbPath = Path.Combine(_directory, "wave35-failure-restore.db");
        var snapshotDir = Path.Combine(_directory, "migration-snapshots");

        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath, dbKey);

        await using (var provider = services.BuildServiceProvider())
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            var init = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();

            await db.Database.MigrateAsync(initialMigration);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Users(Id,DisplayName,PreferredCurrency,PreferredLanguage,ThemePreference,HasCompletedSetup,IsPinEnabled,IsBiometricEnabled,FontScale,CreatedAtUtc)
                VALUES({Guid.NewGuid().ToString("D").ToUpperInvariant()},'Pre-migration snapshot intact','INR','en','System',1,0,0,1,'2026-05-21 00:00:00');
                """);
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE ExchangeRates (Id TEXT PRIMARY KEY NOT NULL);");

            var ex = await Assert.ThrowsAsync<Kanakkupilla.Application.Services.DatabaseMigrationRecoveryRequiredException>(
                () => init.InitializeSchemaAsync());
            Assert.Equal(Kanakkupilla.Application.Services.DatabaseMigrationRecoveryKind.MigrationFailedRestored, ex.Kind);
            Assert.Contains("original encrypted database was restored", ex.Message, StringComparison.Ordinal);
            Assert.Equal([initialMigration], (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        }

        Assert.NotEmpty(Directory.GetFiles(snapshotDir, "*.sha384.json", SearchOption.TopDirectoryOnly));
        Assert.NotEmpty(Directory.GetFiles(snapshotDir, "*.bak", SearchOption.TopDirectoryOnly));

        SqliteConnection.ClearAllPools();

        var verifyOptions = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite($"Data Source={dbPath};Password={dbKey}")
            .Options;
        await using (var verifyDb = new KanakkupillaDbContext(verifyOptions))
        {
            var connection = verifyDb.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT DisplayName FROM Users;";
            var displayName = Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal("Pre-migration snapshot intact", displayName);
        }

        SqliteConnection.ClearAllPools();
    }

    private static MemoryStream CreateManifestStream(string json)
        => new(Encoding.UTF8.GetBytes(json));

    private sealed class RecordingCredentialStorage : ISecureStorageService, IExistingSecureStorageDiscovery
    {
        private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);
        private int _writes;
        private int _removals;

        public int Writes => Volatile.Read(ref _writes);
        public int Removals => Volatile.Read(ref _removals);

        public IReadOnlyDictionary<string, string> Snapshot()
            => _values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        public Task<string?> GetAsync(string key)
            => Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

        public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
            => Task.FromResult(_values.TryGetValue(key, out var value)
                ? SecureStorageDiscoveryResult.Existing(value)
                : SecureStorageDiscoveryResult.Absent());

        public Task SetAsync(string key, string value)
        {
            Interlocked.Increment(ref _writes);
            _values[key] = value;
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key)
        {
            Interlocked.Increment(ref _removals);
            return Task.FromResult(_values.TryRemove(key, out _));
        }
    }
}
