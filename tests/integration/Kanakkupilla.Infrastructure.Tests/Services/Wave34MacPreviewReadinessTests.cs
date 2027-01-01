// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.Collections.Concurrent;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Lifecycle;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Lifecycle;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class Wave34MacPreviewReadinessTests : IDisposable
{
    private const string PreviewEncryptionKey = "wave34-preview-device-key-256bit";
    private const string RecoveryPassword = "wave34-preview-recovery-pass";

    private readonly string _rootDirectory = Path.Combine(
        Path.GetTempPath(),
        $"kanakkupilla-wave34-preview-{Guid.NewGuid():N}");

    public Wave34MacPreviewReadinessTests()
    {
        Directory.CreateDirectory(_rootDirectory);
        SqlCipherTestRuntime.Configure();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_rootDirectory))
            Directory.Delete(_rootDirectory, recursive: true);
    }

    [Fact]
    public void PreviewLifecycle_UnfinishedCredentialsPostponeUpdate_AndRollbackPreservesLaterRotations()
    {
        var service = new KanakkupillaReleaseLifecycleService();
        var digest = new string('b', 64);
        var proof = new AppPreTransitionSnapshotProof(
            SnapshotRelativeLabel: "backups/wave34-pre-update.kpbackup",
            IsEncrypted: true,
            IsWholeInstanceSnapshot: true,
            CoversDatabase: true,
            CoversKeyReferences: true,
            CapturedBeforeMutation: true,
            Sha256Hex: digest);

        var unresolvedDraft = service.EvaluatePreTransitionGate(new AppPreTransitionGateRequest(
            KanakkupillaReleaseIdentity.AppId,
            AppLifecycleTransitionKind.InPlaceUpdate,
            new AppSemanticVersion(0, 2, 0),
            new AppSemanticVersion(0, 2, 1),
            AppWorkDrainStatus.Drained,
            UnresolvedFormRecoveryCount: 1,
            HasUnknownHeldOutcomes: false,
            SnapshotProof: proof));
        Assert.False(unresolvedDraft.IsApproved);

        var unknownSaveOutcome = service.EvaluatePreTransitionGate(new AppPreTransitionGateRequest(
            KanakkupillaReleaseIdentity.AppId,
            AppLifecycleTransitionKind.InPlaceUpdate,
            new AppSemanticVersion(0, 2, 0),
            new AppSemanticVersion(0, 2, 1),
            AppWorkDrainStatus.Drained,
            UnresolvedFormRecoveryCount: 0,
            HasUnknownHeldOutcomes: true,
            SnapshotProof: proof));
        Assert.False(unknownSaveOutcome.IsApproved);

        var readyGate = service.EvaluatePreTransitionGate(new AppPreTransitionGateRequest(
            KanakkupillaReleaseIdentity.AppId,
            AppLifecycleTransitionKind.InPlaceUpdate,
            new AppSemanticVersion(0, 2, 0),
            new AppSemanticVersion(0, 2, 1),
            AppWorkDrainStatus.Drained,
            UnresolvedFormRecoveryCount: 0,
            HasUnknownHeldOutcomes: false,
            SnapshotProof: proof));
        Assert.True(readyGate.IsApproved, readyGate.RefusalReason);
        Assert.True(readyGate.MustPreserveCurrentCredentials);

        var missingTokenRollback = service.EvaluateRollback(new AppReleaseRollbackRequest(
            KanakkupillaReleaseIdentity.AppId,
            new AppSemanticVersion(0, 2, 1),
            new AppSemanticVersion(0, 2, 0),
            digest,
            digest,
            ExplicitOperatorRollbackToken: " ",
            SafetySnapshotProof: proof));
        Assert.False(missingTokenRollback.IsApproved);

        var approvedRollback = service.EvaluateRollback(new AppReleaseRollbackRequest(
            KanakkupillaReleaseIdentity.AppId,
            new AppSemanticVersion(0, 2, 1),
            new AppSemanticVersion(0, 2, 0),
            digest,
            digest,
            ExplicitOperatorRollbackToken: "human-confirmed-wave34-rollback",
            SafetySnapshotProof: proof));
        Assert.True(approvedRollback.IsApproved, approvedRollback.RefusalReason);
        Assert.True(approvedRollback.MustPreserveLaterCredentialRotations);
    }

    [Fact]
    public async Task IsolatedPreview_BackupRestorePreservesSeparateProtectedRefs_AndFutureSchemaRefusesCleanly()
    {
        var devHome = Path.Combine(_rootDirectory, "dev-preview");
        var localAppData = Path.Combine(_rootDirectory, "local-app-data");
        Directory.CreateDirectory(devHome);
        var names = DesktopStorageNames.DeclaredDevelopment(devHome, localAppData);
        var installed = DesktopStorageNames.Installed(localAppData);
        Assert.NotEqual(installed.DatabasePath, names.DatabasePath);
        Assert.NotEqual(installed.MacKeychainService, names.MacKeychainService);

        var dbPath = DatabasePathProvider.GetDatabasePath(names);
        var storage = new PreviewSecureStorage();
        const string fxKey = "exchange_rate_api_configuration_v1";
        const string cloudKey = "wave34_cloud_ai_credential_v1";

        var backupPath = Path.Combine(_rootDirectory, "wave34-preview.kpbackup");
        var today = new DateOnly(2026, 12, 23);

        await using (var firstRun = BuildPreviewProvider(dbPath, storage))
        {
            await firstRun.GetRequiredKeyedService<IDatabaseInitializationService>(LocalDataServiceKeys.Ui)
                .InitializeSchemaAsync();
            var setup = firstRun.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            await setup.SaveQuickStartCurrencyAsync(Currency.INR);
            await setup.SaveQuickStartMethodAsync(QuickStartMethod.Empty);
            await setup.SaveQuickStartLockAsync(enabled: false, pin: null, enableBiometric: false);
            await setup.CompleteQuickStartAsync();

            var fx = firstRun.GetRequiredService<ILiveExchangeRateService>();
            var fxInit = await fx.ReplaceApiKeyAsync("preview-fx-key-0123456789abcdef");
            Assert.Equal(LiveExchangeRateError.None, fxInit.Error);
            await fx.SetEnabledAsync(true);

            var gw = firstRun.GetRequiredService<IOptionalGatewayConnectionService>();
            var gwInit = await gw.SaveConfigurationAsync(
                "https://gw.invalid",
                "preview-gateway-token-0123456789abcdef",
                consentEnabled: true);
            Assert.Equal(GatewayConnectionError.None, gwInit.Error);
            await storage.SetAsync(cloudKey, "initial-ai-token");

            var accountId = await firstRun.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui)
                .AddAsync("Preview Checking", AccountType.Current, 1250m);
            await firstRun.GetRequiredKeyedService<ITransactionService>(LocalDataServiceKeys.Ui)
                .AddAsync(accountId, 150m, TransactionType.Expense, "food", today, "Preview baseline");
            await setup.SetPinLockAsync(enabled: true, pin: "1234", enableBiometric: false);

            await using (var exportStream = File.Create(backupPath))
            {
                await firstRun.GetRequiredKeyedService<IBackupService>(LocalDataServiceKeys.Ui)
                    .ExportAsync(exportStream, RecoveryPassword);
            }

            // Rotate PIN and provider credentials after backup to confirm backup restores DB PIN only.
            await setup.SetPinLockAsync(enabled: true, pin: "5678", enableBiometric: false);
            var fxRotated = await fx.ReplaceApiKeyAsync("rotated-fx-key-0123456789abcdef");
            Assert.Equal(LiveExchangeRateError.None, fxRotated.Error);
            await storage.SetAsync(cloudKey, "rotated-ai-token");

            await using (var restoreStream = File.OpenRead(backupPath))
            {
                await firstRun.GetRequiredKeyedService<IBackupService>(LocalDataServiceKeys.Ui)
                    .ImportAsync(restoreStream, RecoveryPassword);
            }
        }

        SqliteConnection.ClearAllPools();

        await using (var restarted = BuildPreviewProvider(dbPath, storage))
        {
            await restarted.GetRequiredKeyedService<IDatabaseInitializationService>(LocalDataServiceKeys.Ui)
                .InitializeSchemaAsync();
            var setup = restarted.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            Assert.True((await setup.VerifyPinAsync("1234")).Succeeded);

            // Separate device/provider secure storage credentials survive DB backup restore while network consent resets off.
            var restartedFx = await restarted.GetRequiredService<ILiveExchangeRateService>().GetStatusAsync();
            Assert.True(restartedFx.HasApiKey);
            Assert.False(restartedFx.Enabled);
            Assert.Contains("rotated-fx-key-0123456789abcdef", await storage.GetAsync(fxKey), StringComparison.Ordinal);

            var restartedGw = await restarted.GetRequiredService<IOptionalGatewayConnectionService>().LoadConfigurationAsync();
            Assert.True(restartedGw.HasConfiguration);
            Assert.True(restartedGw.HasAccessToken);
            Assert.False(restartedGw.ConsentEnabled);
            Assert.Equal("rotated-ai-token", await storage.GetAsync(cloudKey));

            var accounts = await restarted.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui).GetAllAsync();
            var retained = Assert.Single(accounts);
            Assert.Equal("Preview Checking", retained.Name);
            Assert.Equal(1100m, retained.CurrentBalance);

            // Newer unknown migration ID must refuse cleanly on upgrade/downgrade boundary.
            await using (var scope = restarted.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('99999999999999_FuturePreviewV99', '99.0.0');");
            }

            SqliteConnection.ClearAllPools();

            var incompatible = await Assert.ThrowsAnyAsync<InvalidOperationException>(
                () => restarted.GetRequiredKeyedService<IDatabaseInitializationService>(LocalDataServiceKeys.Ui)
                    .InitializeSchemaAsync());
            Assert.Contains("newer or incompatible app version", incompatible.Message, StringComparison.Ordinal);

            await using (var cleanupScope = restarted.CreateAsyncScope())
            {
                var db = cleanupScope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
                await db.Database.ExecuteSqlRawAsync(
                    "DELETE FROM __EFMigrationsHistory WHERE MigrationId = '99999999999999_FuturePreviewV99';");
            }
        }
    }

    private static ServiceProvider BuildPreviewProvider(string dbPath, ISecureStorageService storage)
    {
        var services = new ServiceCollection();
        services.AddSingleton(storage);
        services.AddInfrastructure(dbPath, PreviewEncryptionKey);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private sealed class PreviewSecureStorage : ISecureStorageService
    {
        private readonly ConcurrentDictionary<string, string> _entries = new(StringComparer.Ordinal);

        public Task<string?> GetAsync(string key)
            => Task.FromResult(_entries.TryGetValue(key, out var value) ? value : null);

        public Task SetAsync(string key, string value)
        {
            _entries[key] = value;
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key)
            => Task.FromResult(_entries.TryRemove(key, out _));
    }
}
