using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Text.Json;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class AccountWorkspaceServiceTests : IDisposable
{
    private readonly KanakkupillaDbContext _context;
    private readonly AccountWorkspaceService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 8, 3, 6, 0, 0, TimeSpan.Zero));

    public AccountWorkspaceServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _context.Users.Add(new User
        {
            Id = _userId,
            DisplayName = "Workspace owner",
            PreferredCurrency = Currency.INR,
            CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        _context.SaveChanges();
        var currentUser = new CurrentUserProvider(new UserRepository(_context, _time));
        _service = new AccountWorkspaceService(_context, currentUser, _time);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Workspace_GroupsTypesExcludesArchivedTotalsAndFailsClosedOnMissingFx()
    {
        var savings = await AddAccountAsync("Main bank", AccountType.Savings, Currency.INR, 1_000m);
        var wallet = await AddAccountAsync("Travel wallet", AccountType.Wallet, Currency.USD, 10m);
        await AddAccountAsync("Card", AccountType.CreditCard, Currency.INR, -500m);
        var deposit = await AddAccountAsync("Archived FD", AccountType.FixedDeposit, Currency.INR, 2_000m);
        deposit.IsArchived = true;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var incomplete = await _service.GetWorkspaceAsync();

        Assert.Null(incomplete.ActiveTotalInPreferredCurrency);
        Assert.Equal([Currency.USD], incomplete.MissingExchangeRates);
        Assert.Equal(3, incomplete.ActiveAccountCount);
        Assert.Equal(1, incomplete.ArchivedAccountCount);
        Assert.DoesNotContain(
            incomplete.Groups.SelectMany(group => group.Accounts),
            account => account.Id == deposit.Id);
        Assert.Equal(
            AccountReportRole.LiquidAsset,
            incomplete.Groups.SelectMany(group => group.Accounts).Single(account => account.Id == savings.Id).ReportRole);
        Assert.Equal(
            AccountWorkspaceGroup.Credit,
            incomplete.Groups.SelectMany(group => group.Accounts).Single(account => account.Name == "Card").Group);

        _context.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Currency = Currency.USD,
            RateToInr = 80m,
            Notes = "Manual test rate",
            IsActive = true,
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = _time.GetUtcNow().UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var complete = await _service.GetWorkspaceAsync(includeArchived: true);

        Assert.Equal(1_300m, complete.ActiveTotalInPreferredCurrency);
        Assert.Empty(complete.MissingExchangeRates);
        Assert.Contains(
            complete.Groups.SelectMany(group => group.Accounts),
            account => account.Id == wallet.Id && account.PreferredCurrencyBalance == 800m);
        Assert.Contains(
            complete.Groups.SelectMany(group => group.Accounts),
            account => account.Id == deposit.Id && account.IsArchived);
    }

    [Fact]
    public async Task Detail_UsesCanonicalPostingsPreservesStatementEvidenceAndSeparatesFutureDates()
    {
        var account = await AddAccountAsync("Ledger", AccountType.Savings, Currency.INR, 0m);
        var opening = AddTransaction(account, 1_000m, TransactionType.Income, new DateOnly(2026, 7, 1), "opening-balance", isOpening: true);
        var expense = AddTransaction(account, 100m, TransactionType.Expense, new DateOnly(2026, 7, 15), "food", note: "Local shop");
        AddTransaction(account, 50m, TransactionType.Income, new DateOnly(2026, 8, 10), "salary");
        var importId = Guid.NewGuid();
        _context.StatementImports.Add(new StatementImport
        {
            Id = importId,
            UserId = _userId,
            AccountId = account.Id,
            SourceFileName = "statement.ofx",
            ContentSha256 = new string('a', 64),
            SchemaVersion = "ofx-2.x",
            Currency = Currency.INR,
            PeriodStart = new DateOnly(2026, 7, 15),
            PeriodEnd = new DateOnly(2026, 7, 15),
            OpeningBalance = 1_000m,
            ClosingBalance = 900m,
            StatementDebits = 100m,
            ImportedAtUtc = _time.GetUtcNow().UtcDateTime,
        });
        _context.StatementImportRows.Add(new StatementImportRow
        {
            Id = Guid.NewGuid(),
            StatementImportId = importId,
            AccountId = account.Id,
            TransactionId = expense.Id,
            RowNumber = 2,
            SourceReference = "BANK-REF-1",
            ReferenceKey = new string('b', 64),
            DeduplicationKey = new string('c', 64),
            TransactionDate = expense.TransactionDate,
            TransactionType = expense.TransactionType,
            Amount = expense.Amount,
            Currency = expense.Currency,
            Category = expense.Category,
            Note = expense.Note,
            Tags = string.Empty,
            Resolution = StatementImportRowResolution.Imported,
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var detail = await _service.GetDetailAsync(account.Id, AccountTrendRange.ThirtyDays);

        Assert.NotNull(detail);
        Assert.Equal(950m, detail.Account.CurrentBalance);
        Assert.Equal(1_000m, detail.OpeningBalance);
        Assert.Equal(900m, detail.ClosingBalance);
        Assert.Equal(-100m, detail.NetChange);
        Assert.Equal(1, detail.FutureDatedEntryCount);
        Assert.Equal(new DateOnly(2026, 7, 5), detail.StartDate);
        Assert.Equal(new DateOnly(2026, 8, 3), detail.EndDate);
        Assert.Equal(900m, detail.TrendPoints[^1].Balance);
        Assert.Contains(detail.RecentActivity, activity =>
            activity.TransactionId == expense.Id &&
            activity.SignedMovement == -100m &&
            activity.IsStatementImported &&
            activity.StatementReference == "BANK-REF-1");
        Assert.Contains(detail.RecentActivity, activity =>
            activity.TransactionId == opening.Id && activity.IsOpeningBalance);
    }

    [Fact]
    public async Task Thresholds_ReconcileLiteralAlertsWithoutRepeatingDismissedState()
    {
        var account = await AddAccountAsync("Minimum test", AccountType.Savings, Currency.INR, 100m);

        await _service.SaveThresholdsAsync(account.Id, 200m, 500m);

        var first = await _context.FinancialAlerts.SingleAsync();
        Assert.Equal(AlertType.LowBalance, first.AlertType);
        Assert.Equal(AlertSeverity.Warning, first.Severity);
        Assert.False(first.IsDismissed);
        Assert.Null(first.DueDate);
        var firstId = first.Id;
        first.IsDismissed = true;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await _service.ReconcileAsync();

        Assert.True((await _context.FinancialAlerts.SingleAsync()).IsDismissed);
        AddTransaction(account, 150m, TransactionType.Income, new DateOnly(2026, 8, 3), "income");
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await _service.ReconcileAsync();

        var resolved = await _context.FinancialAlerts.SingleAsync();
        Assert.Equal(AlertSeverity.Info, resolved.Severity);
        Assert.True(resolved.IsDismissed);
        AddTransaction(account, 200m, TransactionType.Expense, new DateOnly(2026, 8, 3), "expense");
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        _time.Advance(TimeSpan.FromMinutes(5));

        await _service.ReconcileAsync();

        var reopened = await _context.FinancialAlerts.SingleAsync();
        Assert.Equal(firstId, reopened.Id);
        Assert.Equal(AlertSeverity.Warning, reopened.Severity);
        Assert.False(reopened.IsDismissed);
        Assert.False(reopened.IsRead);
    }

    [Fact]
    public async Task MaximumThreshold_UsesSeparateDirectRouteAlert()
    {
        var account = await AddAccountAsync("Maximum test", AccountType.Wallet, Currency.INR, 600m);

        await _service.SaveThresholdsAsync(account.Id, null, 500m);

        var alert = await _context.FinancialAlerts.SingleAsync();
        Assert.Equal(AlertType.HighBalance, alert.AlertType);
        Assert.Equal(account.Id, alert.RelatedEntityId);
        var workspace = await _service.GetWorkspaceAsync();
        Assert.Equal(
            AccountBalanceThresholdState.AboveMaximum,
            workspace.Groups.SelectMany(group => group.Accounts).Single().ThresholdState);
    }

    [Fact]
    public async Task RestoreArchived_KeepsLedgerAndThresholdMetadata()
    {
        var account = await AddAccountAsync("Archived", AccountType.Savings, Currency.INR, 300m);
        account.MinimumBalanceThreshold = 100m;
        account.IsArchived = true;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var transactionCount = await _context.Transactions.CountAsync();

        await _service.RestoreArchivedAsync(account.Id);

        var restored = await _context.Accounts.SingleAsync();
        Assert.False(restored.IsArchived);
        Assert.Equal(100m, restored.MinimumBalanceThreshold);
        Assert.Equal(transactionCount, await _context.Transactions.CountAsync());
        Assert.Equal(300m, (await _service.GetDetailAsync(account.Id))!.Account.CurrentBalance);
    }

    [Fact]
    public async Task Mutations_RejectAnotherProfilesAccount()
    {
        var otherUserId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        _context.Users.Add(new User
        {
            Id = otherUserId,
            DisplayName = "Other",
            CreatedAtUtc = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        _context.Accounts.Add(new Account
        {
            Id = otherAccountId,
            UserId = otherUserId,
            Name = "Other account",
            AccountType = AccountType.Savings,
            Currency = Currency.INR,
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        Assert.Null(await _service.GetDetailAsync(otherAccountId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.SaveThresholdsAsync(otherAccountId, 10m, 20m));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.RestoreArchivedAsync(otherAccountId));
    }

    [Fact]
    public async Task PersonalDataExport_IncludesLocalThresholdMetadata()
    {
        var account = await AddAccountAsync("Exported account", AccountType.Savings, Currency.INR, 100m);
        await _service.SaveThresholdsAsync(account.Id, 25.50m, 900m);
        await using var destination = new MemoryStream();

        await new PersonalDataExportService(_context, _time).ExportJsonAsync(destination);
        destination.Position = 0;
        using var document = await JsonDocument.ParseAsync(destination);
        var exportedAccount = document.RootElement
            .GetProperty("data")
            .GetProperty("accounts")
            .EnumerateArray()
            .Single(row => row.GetProperty("id").GetGuid() == account.Id);

        Assert.Equal(25.50m, exportedAccount.GetProperty("minimumBalanceThreshold").GetDecimal());
        Assert.Equal(900m, exportedAccount.GetProperty("maximumBalanceThreshold").GetDecimal());
    }

    [Fact]
    public async Task Migration_PreservesExistingAccountAndAddsNullThresholds()
    {
        const string previousMigration = "20260802170118_AddMerchantReviewQueue";
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(previousMigration);
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User
        {
            Id = userId,
            DisplayName = "Existing profile",
            CreatedAtUtc = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Accounts
                (Id, UserId, OwnerId, Name, AccountType, Currency, InitialBalance, IconKey,
                 IsArchived, CreatedAtUtc, LastModifiedAtUtc, SortOrder)
            VALUES
                ({accountId}, {userId}, NULL, {"Existing account"}, {"Savings"}, {"INR"},
                 {0m}, NULL, {false}, {DateTime.UtcNow}, NULL, {0})
            """);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var preserved = await context.Accounts.SingleAsync();
        Assert.Equal("Existing account", preserved.Name);
        Assert.Null(preserved.MinimumBalanceThreshold);
        Assert.Null(preserved.MaximumBalanceThreshold);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());

        preserved.MinimumBalanceThreshold = 100m;
        preserved.MaximumBalanceThreshold = 100m;
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        context.ChangeTracker.Clear();
        await migrator.MigrateAsync(previousMigration);
        var restoredTriggers = await context.Database.SqlQueryRaw<string>("""
            SELECT "name" AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" IN (
                  'TRG_StatementImports_Validate_Insert',
                  'TRG_StatementReviewDecisions_Validate_Insert')
            ORDER BY "name"
            """).ToListAsync();
        Assert.Equal(
            [
                "TRG_StatementImports_Validate_Insert",
                "TRG_StatementReviewDecisions_Validate_Insert",
            ],
            restoredTriggers);

        await migrator.MigrateAsync();
        var roundTripped = await context.Accounts.AsNoTracking().SingleAsync();
        Assert.Equal("Existing account", roundTripped.Name);
        Assert.Null(roundTripped.MinimumBalanceThreshold);
        Assert.Null(roundTripped.MaximumBalanceThreshold);
    }

    private async Task<Account> AddAccountAsync(
        string name,
        AccountType accountType,
        Currency currency,
        decimal openingBalance)
    {
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = name,
            AccountType = accountType,
            Currency = currency,
            InitialBalance = openingBalance,
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime,
        };
        var repository = new AccountRepository(_context, _time);
        await repository.AddAsync(account);
        return account;
    }

    private Transaction AddTransaction(
        Account account,
        decimal amount,
        TransactionType type,
        DateOnly date,
        string category,
        string? note = null,
        bool isOpening = false)
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = amount,
            Currency = account.Currency,
            TransactionType = type,
            Category = category,
            Note = note,
            TransactionDate = date,
            IsOpeningBalance = isOpening,
            CreatedAtUtc = _time.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        _context.Transactions.Add(transaction);
        return transaction;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Advance(TimeSpan duration) => _utcNow += duration;
    }
}
