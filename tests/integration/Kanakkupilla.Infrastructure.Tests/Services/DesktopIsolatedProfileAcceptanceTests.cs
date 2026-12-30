using System.Collections.Concurrent;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class DesktopIsolatedProfileAcceptanceTests : IAsyncLifetime
{
    private const string DeviceKeyOne = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string DeviceKeyTwo = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
    private const string RecoveryPassword = "Wave7-Isolated-Recovery-2026!";
    private const string WrongRecoveryPassword = "Wrong-Recovery-Password-2026!";

    private readonly string _rootDirectory = Path.Combine(
        Path.GetTempPath(),
        $"kp-wave7-profile-{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_rootDirectory);
        SqlCipherTestRuntime.Configure();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_rootDirectory))
            Directory.Delete(_rootDirectory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task IsolatedProfile_EncryptedSqlCipher_SavedPinWrongRight_AndColdRestart_RetainsLedgerAndRequiresPin()
    {
        var names = CreateIsolatedDesktopNames("profile-one");
        var dbPath = DatabasePathProvider.GetDatabasePath(names);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var storage = new InMemoryIsolatedSecureStorage();

        await using (var initial = BuildIsolatedProvider(dbPath, DeviceKeyOne, storage, clock))
        {
            await InitializeIsolatedProfileAsync(initial);
            await SeedRepresentativeDesktopProfileAsync(initial, today, enablePin: true, pin: "1234");

            var setup = initial.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            var wrong = await setup.VerifyPinAsync("1111");
            Assert.False(wrong.Succeeded);
            Assert.Equal(1, wrong.FailedAttempts);
            Assert.True(wrong.IsLockedOut);

            // Immediate retry during 1-second cooldown remains locked out; advancing deterministically clears it.
            Assert.True((await setup.VerifyPinAsync("1234")).IsLockedOut);
            clock.Advance(TimeSpan.FromSeconds(2));

            var right = await setup.VerifyPinAsync("1234");
            Assert.True(right.Succeeded);
            Assert.Equal(0, right.FailedAttempts);
        }

        await AssertRawUnkeyedConnectionRefusedAsync(dbPath);
        SqliteConnection.ClearAllPools();

        await using (var coldRestart = BuildIsolatedProvider(dbPath, DeviceKeyOne, storage, clock))
        {
            await InitializeIsolatedProfileAsync(coldRestart);

            var setup = coldRestart.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            var security = await setup.GetSecuritySettingsAsync();
            Assert.True(security.IsPinEnabled);
            Assert.True(security.HasPin);

            var wrongAfterCold = await setup.VerifyPinAsync("1111");
            Assert.False(wrongAfterCold.Succeeded);
            Assert.Equal(1, wrongAfterCold.FailedAttempts);

            clock.Advance(TimeSpan.FromSeconds(2));

            var rightAfterCold = await setup.VerifyPinAsync("1234");
            Assert.True(rightAfterCold.Succeeded);
            Assert.Equal(0, rightAfterCold.FailedAttempts);

            var accounts = await coldRestart.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui).GetAllAsync();
            var savings = Assert.Single(accounts);
            Assert.Equal("Desktop Recovery Savings", savings.Name);
            Assert.Equal(630m, savings.CurrentBalance);

            var budgets = await coldRestart.GetRequiredKeyedService<IBudgetService>(LocalDataServiceKeys.Ui).GetAllStatusAsync();
            var foodBudget = Assert.Single(budgets);
            Assert.Equal(500m, foodBudget.LimitAmount);
            Assert.Equal(120m, foodBudget.SpentAmount);

            var plan = await coldRestart.GetRequiredKeyedService<IPhaseOnePlanService>(LocalDataServiceKeys.Ui).GetPlanSummaryAsync();
            Assert.Equal(1, plan.ActiveSubscriptionCount);
            Assert.Equal(40m, plan.MonthlySubscriptionTotal);

            var rates = await coldRestart.GetRequiredKeyedService<IWorkbookSetupService>(LocalDataServiceKeys.Ui).GetExchangeRatesAsync();
            var usdRate = Assert.Single(rates, rate => rate.Currency == Currency.USD);
            Assert.Equal(Currency.USD, usdRate.Currency);
            Assert.Equal(84.5m, usdRate.RateToInr);
        }
    }

    [Fact]
    public async Task IsolatedProfile_AuthenticatedEncryptedBackup_RefusesWrongPassword_AndRestorePreservesPinAndLedgerAcrossColdRestart()
    {
        var primaryNames = CreateIsolatedDesktopNames("backup-source");
        var primaryDbPath = DatabasePathProvider.GetDatabasePath(primaryNames);
        var backupFilePath = Path.Combine(_rootDirectory, "isolated-desktop-test.kpbackup");
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var storageOne = new InMemoryIsolatedSecureStorage();

        await using (var provider = BuildIsolatedProvider(primaryDbPath, DeviceKeyOne, storageOne, clock))
        {
            await InitializeIsolatedProfileAsync(provider);
            await SeedRepresentativeDesktopProfileAsync(provider, today, enablePin: true, pin: "1234");

            var backup = provider.GetRequiredKeyedService<IBackupService>(LocalDataServiceKeys.Ui);
            await using (var exportStream = File.Create(backupFilePath))
            {
                var exported = await backup.ExportAsync(exportStream, RecoveryPassword);
                Assert.True(exported.DatabaseSize > 0);
                Assert.False(string.IsNullOrWhiteSpace(exported.DatabaseSchemaVersion));
            }

            await using (var inspectStream = File.OpenRead(backupFilePath))
            {
                var inspected = await backup.ReadMetadataAsync(inspectStream);
                Assert.Equal(2, inspected.FormatVersion);
            }

            await using (var wrongStream = File.OpenRead(backupFilePath))
            {
                var authFailure = await Assert.ThrowsAsync<BackupException>(
                    () => backup.ImportAsync(wrongStream, WrongRecoveryPassword));
                Assert.Equal(BackupFailureReason.AuthenticationFailed, authFailure.Reason);
            }

            // Mutate active profile after backup: turn PIN off and create noise account.
            var setup = provider.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            await setup.SetPinLockAsync(enabled: false, pin: null, enableBiometric: false);
            var accounts = provider.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui);
            await accounts.AddAsync("Post-Backup Noise", AccountType.Wallet, 50m);
            Assert.Equal(2, (await accounts.GetAllAsync()).Count);

            await using (var restoreStream = File.OpenRead(backupFilePath))
            {
                var restored = await backup.ImportAsync(restoreStream, RecoveryPassword);
                Assert.True(restored.DatabaseSize > 0);
            }
        }

        var safetyDirectory = Path.Combine(primaryNames.DataDirectory, RecoveryStorageNames.SafetyBackupDirectory);
        Assert.True(Directory.Exists(safetyDirectory));
        Assert.NotEmpty(Directory.EnumerateFiles(safetyDirectory, $"{RecoveryStorageNames.PreRestoreFilePrefix}*.db"));

        SqliteConnection.ClearAllPools();

        // Cold restart of restored primary profile: saved PIN 1234 must be restored cleanly.
        await using (var restoredCold = BuildIsolatedProvider(primaryDbPath, DeviceKeyOne, storageOne, clock))
        {
            await InitializeIsolatedProfileAsync(restoredCold);

            var setup = restoredCold.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            Assert.True((await setup.GetSecuritySettingsAsync()).IsPinEnabled);
            Assert.False((await setup.VerifyPinAsync("1111")).Succeeded);
            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.True((await setup.VerifyPinAsync("1234")).Succeeded);

            var accounts = await restoredCold.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui).GetAllAsync();
            var retained = Assert.Single(accounts);
            Assert.Equal("Desktop Recovery Savings", retained.Name);
            Assert.Equal(630m, retained.CurrentBalance);
        }

        // Restore the same encrypted backup into a second isolated profile with a different SQLCipher device key.
        var secondaryNames = CreateIsolatedDesktopNames("backup-destination");
        var secondaryDbPath = DatabasePathProvider.GetDatabasePath(secondaryNames);
        var storageTwo = new InMemoryIsolatedSecureStorage();

        await using (var destinationInitial = BuildIsolatedProvider(secondaryDbPath, DeviceKeyTwo, storageTwo, clock))
        {
            await InitializeIsolatedProfileAsync(destinationInitial);
            var backup = destinationInitial.GetRequiredKeyedService<IBackupService>(LocalDataServiceKeys.Ui);
            await using var restoreStream = File.OpenRead(backupFilePath);
            await backup.ImportAsync(restoreStream, RecoveryPassword);
        }

        await AssertRawUnkeyedConnectionRefusedAsync(secondaryDbPath);
        SqliteConnection.ClearAllPools();

        await using (var destinationCold = BuildIsolatedProvider(secondaryDbPath, DeviceKeyTwo, storageTwo, clock))
        {
            await InitializeIsolatedProfileAsync(destinationCold);
            var setup = destinationCold.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
            Assert.True((await setup.VerifyPinAsync("1234")).Succeeded);

            var report = await destinationCold.GetRequiredKeyedService<IReportService>(LocalDataServiceKeys.Ui)
                .GetMonthlyReportAsync(today.Year, today.Month);
            Assert.Equal(120m, report.TotalExpense);
            Assert.Equal(1, report.TransactionCount);
        }
    }

    [Fact]
    public async Task IsolatedProfile_OfflineReports_RecurringDistinction_AndStatementImportNoDuplicate()
    {
        var names = CreateIsolatedDesktopNames("reports-import");
        var dbPath = DatabasePathProvider.GetDatabasePath(names);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var storage = new InMemoryIsolatedSecureStorage();

        await using var provider = BuildIsolatedProvider(dbPath, DeviceKeyOne, storage, clock);
        await InitializeIsolatedProfileAsync(provider);

        var setup = provider.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
        await CompleteQuickStartAsync(setup);

        // Opening balance is recorded on 2026-11-30 so December's statement opening balance is 1000m.
        var accountId = await provider.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui)
            .AddAsync("Offline Statement Checking", AccountType.Savings, 1000m);

        clock.Advance(TimeSpan.FromDays(10)); // 2026-12-10
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        await provider.GetRequiredKeyedService<ITransactionService>(LocalDataServiceKeys.Ui)
            .AddAsync(accountId, 250m, TransactionType.Expense, "food", monthStart, "Actual grocery");

        await setup.AddSubscriptionAsync(new SubscriptionSetupDto(
            "Planned Utility Stream",
            "subscriptions",
            40m,
            Frequency.Monthly,
            today.AddDays(5),
            IsEssential: true,
            DebitAccountId: accountId,
            Currency: Currency.INR));

        var report = await provider.GetRequiredKeyedService<IReportService>(LocalDataServiceKeys.Ui)
            .GetMonthlyReportAsync(today.Year, today.Month);
        Assert.True(report.IsComplete);
        Assert.Equal(0m, report.TotalIncome);
        Assert.Equal(250m, report.TotalExpense);
        Assert.Equal(1, report.TransactionCount);

        var plan = await provider.GetRequiredKeyedService<IPhaseOnePlanService>(LocalDataServiceKeys.Ui)
            .GetPlanSummaryAsync();
        Assert.Equal(1, plan.ActiveSubscriptionCount);
        Assert.Equal(40m, plan.MonthlySubscriptionTotal);

        var importDate = monthStart.AddDays(1);
        var csv =
            "date,reference,type,amount,currency,category,note,tags,running_balance\n" +
            $"{monthStart:yyyy-MM-dd},WAVE7-MATCH-01,expense,250.00,INR,food,Actual grocery,,750.00\n" +
            $"{importDate:yyyy-MM-dd},WAVE7-REF-01,expense,100.00,INR,food,Imported meal,,650.00\n";

        var imports = provider.GetRequiredKeyedService<IStatementImportService>(LocalDataServiceKeys.Ui);
        var request = new StatementImportRequest(accountId, monthStart, monthEnd, 1000m, 650m);

        StatementImportPreviewDto firstPreview;
        await using (var firstStream = new MemoryStream(Encoding.UTF8.GetBytes(csv)))
            firstPreview = await imports.PreviewAsync(firstStream, "wave7-statement.csv", request);

        Assert.True(firstPreview.CanCommit);
        Assert.Equal(1, firstPreview.MatchCount);
        Assert.Equal(1, firstPreview.ImportCount);
        Assert.Equal(0, firstPreview.DuplicateCount);

        var commitResult = await imports.CommitAsync(firstPreview.PreviewId);
        Assert.Equal(1, commitResult.ImportedCount);
        Assert.Equal(1, commitResult.MatchedCount);
        Assert.Equal(650m, commitResult.ClosingBalance);

        // Re-importing exact same CSV must detect duplicates and disallow commit.
        StatementImportPreviewDto duplicatePreview;
        await using (var secondStream = new MemoryStream(Encoding.UTF8.GetBytes(csv)))
            duplicatePreview = await imports.PreviewAsync(secondStream, "wave7-statement.csv", request);

        Assert.True(duplicatePreview.IsPreviouslyImported);
        Assert.False(duplicatePreview.CanCommit);
        Assert.Equal(2, duplicatePreview.DuplicateCount);

        var updatedReport = await provider.GetRequiredKeyedService<IReportService>(LocalDataServiceKeys.Ui)
            .GetMonthlyReportAsync(today.Year, today.Month);
        Assert.Equal(350m, updatedReport.TotalExpense);
        Assert.Equal(2, updatedReport.TransactionCount);
    }

    private DesktopStorageNames CreateIsolatedDesktopNames(string profileLeaf)
    {
        var devHome = Path.Combine(_rootDirectory, profileLeaf);
        var localAppData = Path.Combine(_rootDirectory, "local-app-data");
        var names = DesktopStorageNames.DeclaredDevelopment(devHome, localAppData);
        Directory.CreateDirectory(names.DataDirectory);
        return names;
    }

    private static ServiceProvider BuildIsolatedProvider(
        string dbPath,
        string encryptionKey,
        ISecureStorageService storage,
        TimeProvider clock)
    {
        var services = new ServiceCollection();
        services.AddSingleton(storage);
        services.AddInfrastructure(dbPath, encryptionKey);
        services.AddSingleton<TimeProvider>(clock);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task InitializeIsolatedProfileAsync(ServiceProvider provider)
    {
        var initializer = provider.GetRequiredKeyedService<IDatabaseInitializationService>(LocalDataServiceKeys.Ui);
        await initializer.InitializeSchemaAsync();
    }

    private static async Task CompleteQuickStartAsync(IPhaseOneSetupService setup)
    {
        await setup.SaveQuickStartCurrencyAsync(Currency.INR);
        await setup.SaveQuickStartMethodAsync(QuickStartMethod.Empty);
        await setup.SaveQuickStartLockAsync(enabled: false, pin: null, enableBiometric: false);
        await setup.CompleteQuickStartAsync();
    }

    private static async Task SeedRepresentativeDesktopProfileAsync(
        ServiceProvider provider,
        DateOnly today,
        bool enablePin,
        string pin)
    {
        var setup = provider.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui);
        await CompleteQuickStartAsync(setup);

        var accounts = provider.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui);
        var accountId = await accounts.AddAsync("Desktop Recovery Savings", AccountType.Savings, 750m);

        var transactions = provider.GetRequiredKeyedService<ITransactionService>(LocalDataServiceKeys.Ui);
        await transactions.AddAsync(accountId, 120m, TransactionType.Expense, "food", today, "Isolated test grocery");

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var budgets = provider.GetRequiredKeyedService<IBudgetService>(LocalDataServiceKeys.Ui);
        await budgets.AddAsync("food", 500m, Frequency.Monthly, Currency.INR, monthStart, monthStart.AddMonths(3));

        await setup.AddSubscriptionAsync(new SubscriptionSetupDto(
            "Desktop Audit Stream",
            "subscriptions",
            40m,
            Frequency.Monthly,
            today.AddDays(5),
            IsEssential: false,
            DebitAccountId: accountId,
            Currency: Currency.INR));

        var workbook = provider.GetRequiredKeyedService<IWorkbookSetupService>(LocalDataServiceKeys.Ui);
        await workbook.UpsertExchangeRateAsync(new ExchangeRateSetupDto(Currency.USD, 84.5m, "Wave 7 isolated manual FX"));

        if (enablePin)
            await setup.SetPinLockAsync(enabled: true, pin: pin, enableBiometric: false);
    }

    private static async Task AssertRawUnkeyedConnectionRefusedAsync(string dbPath)
    {
        var unkeyed = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Password = string.Empty,
            Pooling = false,
        }.ToString();
        await using var raw = SqlCipherTestRuntime.CreateConnection(unkeyed);
        await raw.OpenAsync();
        await using var cmd = raw.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM sqlite_schema;";
        await Assert.ThrowsAsync<SqliteException>(() => cmd.ExecuteScalarAsync());
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private sealed class InMemoryIsolatedSecureStorage : ISecureStorageService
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
