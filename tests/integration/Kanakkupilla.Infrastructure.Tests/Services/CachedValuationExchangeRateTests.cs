using System.IO.Compression;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.ExchangeRates;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

/// <summary>Current estimates share one dated cache without altering financial evidence or requesting HTTP.</summary>
public sealed class CachedValuationExchangeRateTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly Data.KanakkupillaDbContext _db = TestDbContextFactory.Create();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly TimeProvider _time = new FixedTimeProvider();
    private readonly StubLiveRates _live = new(CreateStatus());
    private readonly PhaseOneRepository _phase;
    private readonly CurrentUserProvider _currentUser;
    private readonly AccountRepository _accounts;
    private readonly TransactionRepository _transactions;
    private readonly Account _usdAccount;

    public CachedValuationExchangeRateTests()
    {
        _phase = new PhaseOneRepository(_db, _time);
        _currentUser = new CurrentUserProvider(new UserRepository(_db, _time));
        _accounts = new AccountRepository(_db, _time);
        _transactions = new TransactionRepository(_db, _time);
        _db.Users.Add(new User { Id = _userId, DisplayName = "FX valuation", HasCompletedSetup = true });
        _usdAccount = CreateAccount(Currency.USD, 1_000m);
        _db.ExchangeRates.AddRange(
            new ExchangeRate { Id = Guid.NewGuid(), UserId = _userId, Currency = Currency.USD, RateToInr = 80m, Notes = "Recorded manual USD" },
            new ExchangeRate { Id = Guid.NewGuid(), UserId = _userId, Currency = Currency.EUR, RateToInr = 100m, Notes = "Recorded manual EUR" });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompleteCache_UsesProviderAgeWithoutHttpOrManualRateMutation(bool stale)
    {
        _live.Status = CreateStatus(stale: stale);
        using var source = CreateSource();

        var snapshot = await source.GetSnapshotAsync(_userId);

        Assert.Equal(90m, snapshot.RatesToInr[Currency.USD]);
        Assert.Equal(1m, snapshot.RatesToInr[Currency.INR]);
        Assert.Equal(6, snapshot.RatesToInr.Count);
        Assert.Equal(ValuationExchangeRateSourceKind.ExchangeRateApiCache, snapshot.Provenance.Source);
        Assert.Equal(stale, snapshot.Provenance.IsStale);
        Assert.Equal(_live.Status.AsOfUtc, snapshot.Provenance.AsOfUtc);
        Assert.Equal(_live.Status.LastFetchUtc, snapshot.Provenance.LastFetchUtc);
        Assert.Equal(_live.Status.NextUpdateUtc, snapshot.Provenance.NextUpdateUtc);
        Assert.Equal(80m, (await _db.ExchangeRates.SingleAsync(rate => rate.Currency == Currency.USD)).RateToInr);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("empty")]
    [InlineData("partial")]
    [InlineData("duplicate")]
    [InlineData("zero")]
    [InlineData("tiny")]
    [InlineData("oversized")]
    [InlineData("undated")]
    [InlineData("loading")]
    [InlineData("unavailable")]
    public async Task UnusableCache_FallsBackToOwnedManualMapWithoutInventingMissingRates(string state)
    {
        var status = CreateStatus();
        _live.Status = state switch
        {
            "disabled" => status with { Enabled = false },
            "empty" => status with { Quotes = [] },
            "partial" => status with { Quotes = status.Quotes.RemoveAt(4) },
            "duplicate" => status with { Quotes = status.Quotes.SetItem(4, status.Quotes[0]) },
            "zero" => status with { Quotes = status.Quotes.SetItem(0, new(Currency.USD, 0m)) },
            "tiny" => status with { Quotes = status.Quotes.SetItem(0, new(Currency.USD, LiveExchangeRateQuotePolicy.MinimumRateToInr / 10m)) },
            "oversized" => status with { Quotes = status.Quotes.SetItem(0, new(Currency.USD, LiveExchangeRateQuotePolicy.MaximumRateToInr + 1m)) },
            "undated" => status with { AsOfUtc = null },
            "loading" => status with { IsConfigurationLoaded = false, Error = LiveExchangeRateError.ConfigurationLoading },
            "unavailable" => status with { IsConfigurationLoaded = false, Error = LiveExchangeRateError.SecureStorageUnavailable },
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        };
        _db.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Currency = Currency.GBP,
            RateToInr = 1m,
        });
        await _db.SaveChangesAsync();
        using var source = CreateSource();

        var snapshot = await source.GetSnapshotAsync(_userId);

        Assert.Equal(ValuationExchangeRateProvenanceDto.Manual, snapshot.Provenance);
        Assert.Equal(80m, snapshot.RatesToInr[Currency.USD]);
        Assert.Equal(100m, snapshot.RatesToInr[Currency.EUR]);
        Assert.Equal(1m, snapshot.RatesToInr[Currency.INR]);
        Assert.False(snapshot.RatesToInr.ContainsKey(Currency.GBP));
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task ScopedSnapshot_RemainsImmutableAcrossRefreshAndConcurrentNestedReads()
    {
        using var source = CreateSource();
        var first = await source.GetSnapshotAsync(_userId);
        _live.Status = CreateStatus(usd: 95m);

        var snapshots = await Task.WhenAll(
            source.GetSnapshotAsync(_userId), source.GetSnapshotAsync(_userId));

        Assert.All(snapshots, snapshot => Assert.Same(first, snapshot));
        Assert.Equal(90m, first.RatesToInr[Currency.USD]);
        Assert.Equal(1, _live.StatusCalls);
        using var nextOperation = CreateSource();
        Assert.Equal(95m, (await nextOperation.GetSnapshotAsync(_userId)).RatesToInr[Currency.USD]);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task UnknownProtectedConfiguration_UsesManualScopeWithoutRetainingTheLocalDataGate()
    {
        _live.Status = CreateStatus() with { IsConfigurationLoaded = false, Error = LiveExchangeRateError.ConfigurationLoading };
        var coordinator = new LocalDataOperationCoordinator();
        await using var provider = new ServiceCollection()
            .AddScoped<IValuationExchangeRateSource>(_ => CreateSource()).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        var snapshot = await runner.RunAsync<IValuationExchangeRateSource, ValuationExchangeRateSnapshotDto>(
            (source, ct) => source.GetSnapshotAsync(_userId, ct), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        await using var nextOperation = await coordinator.EnterAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ValuationExchangeRateProvenanceDto.Manual, snapshot.Provenance);
        Assert.Equal(80m, snapshot.RatesToInr[Currency.USD]);
        Assert.False(_live.Status.CanUseForCurrentValuation);
        Assert.Equal(1, _live.StatusCalls);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task LateProtectedConfigurationAvailability_PreservesManualSnapshotUntilANewScope()
    {
        _live.Status = CreateStatus() with { IsConfigurationLoaded = false, Error = LiveExchangeRateError.ConfigurationLoading };
        using var originalScope = CreateSource();
        var manual = await originalScope.GetSnapshotAsync(_userId);

        _live.Status = CreateStatus(usd: 95m);
        var retained = await originalScope.GetSnapshotAsync(_userId);
        using var nextScope = CreateSource();
        var qualified = await nextScope.GetSnapshotAsync(_userId);

        Assert.Same(manual, retained);
        Assert.Equal(ValuationExchangeRateProvenanceDto.Manual, retained.Provenance);
        Assert.Equal(80m, retained.RatesToInr[Currency.USD]);
        Assert.Equal(95m, qualified.RatesToInr[Currency.USD]);
        Assert.Equal(ValuationExchangeRateSourceKind.ExchangeRateApiCache, qualified.Provenance.Source);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task MonthlyTrend_CapturesOneRateSetForEveryMonthAndPreservesRecordedMoney()
    {
        var january = AddExpense(_usdAccount, 10m, new DateOnly(2026, 1, 15));
        var february = AddExpense(_usdAccount, 20m, new DateOnly(2026, 2, 15));
        await _db.SaveChangesAsync();
        using var source = CreateSource();
        var reports = new ReportService(_transactions, _currentUser, _phase, valuationExchangeRates: source);

        var trend = await reports.GetMonthlyTrendAsync(2026, 1, 2026, 2);

        Assert.Equal(new[] { 900m, 1_800m }, trend.Select(report => report.TotalExpense));
        Assert.All(trend, report => Assert.Equal(ValuationExchangeRateSourceKind.ExchangeRateApiCache, report.ExchangeRateProvenance!.Source));
        Assert.Equal(1, _live.StatusCalls);
        Assert.Equal(10m, (await _db.Transactions.FindAsync(january.Id))!.Amount);
        Assert.Equal(20m, (await _db.Transactions.FindAsync(february.Id))!.Amount);
        Assert.Equal(Currency.USD, january.Currency);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task BudgetComparison_ConvertsCurrentAndPreviousPeriodsWithSameCachedRate()
    {
        var euroAccount = CreateAccount(Currency.EUR);
        AddExpense(euroAccount, 2m, new DateOnly(2026, 9, 15));
        AddExpense(euroAccount, 3m, new DateOnly(2026, 10, 1));
        var budget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Category = "food",
            LimitAmount = 1_000m,
            Currency = Currency.INR,
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2026, 9, 1),
        };
        _db.Budgets.Add(budget);
        await _db.SaveChangesAsync();
        using var source = CreateSource();
        var budgets = new BudgetService(
            new BudgetRepository(_db, _time), new BudgetRevisionRepository(_db), _transactions,
            _phase, _phase, _currentUser, new InlineUnitOfWork(), _time, valuationExchangeRates: source);

        var status = await budgets.GetStatusByIdAsync(budget.Id);

        Assert.NotNull(status);
        Assert.Equal(360m, status.SpentAmount);
        Assert.Equal(240m, status.Pacing!.PreviousPeriod!.SpentAmount);
        Assert.Equal(120m, status.Pacing.PreviousPeriod.DifferenceFromCurrentAmount);
        Assert.Equal(ValuationExchangeRateSourceKind.ExchangeRateApiCache, status.ExchangeRateProvenance!.Source);
        Assert.Equal(1, _live.StatusCalls);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task AccountWorkspace_ChangesPreferredEstimateWhileNativeBalanceTrendAndThresholdStayNative()
    {
        _usdAccount.MinimumBalanceThreshold = 900m;
        await _db.SaveChangesAsync();
        using var source = CreateSource();
        var accounts = new AccountWorkspaceService(_db, _currentUser, _time, valuationExchangeRates: source);

        var workspace = await accounts.GetWorkspaceAsync();
        var detail = await accounts.GetDetailAsync(_usdAccount.Id);

        Assert.Equal(90_000m, workspace.ActiveTotalInPreferredCurrency);
        var account = Assert.Single(Assert.Single(workspace.Groups).Accounts);
        Assert.Equal(1_000m, account.CurrentBalance);
        Assert.Equal(90_000m, account.PreferredCurrencyBalance);
        Assert.Equal(AccountBalanceThresholdState.WithinRange, account.ThresholdState);
        Assert.NotNull(detail);
        Assert.Equal(1_000m, detail.ClosingBalance);
        Assert.Equal(1_000m, Assert.Single(detail.RecentActivity).SignedMovement);
        Assert.Equal(Currency.USD, detail.RecentActivity[0].Currency);
        Assert.Equal(workspace.ExchangeRateProvenance, detail.ExchangeRateProvenance);
        Assert.Equal(1, _live.StatusCalls);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task BalanceSheet_AuditsProviderConversionWithoutRewritingAssetValuation()
    {
        using var source = CreateSource();
        var balanceSheet = CreateBalanceSheet(source);
        var assetId = await balanceSheet.CreateAssetAsync(new CreateAssetDto(
            "Foreign holding", AssetCategory.Investment, null, [],
            new AssetValuationInputDto(10m, Currency.EUR, new DateOnly(2026, 9, 1),
                AssetValuationMethod.ManualEstimate, "Recorded value", ValuationConfidence.Medium)));

        var snapshot = await balanceSheet.GetSnapshotAsync();

        Assert.Equal(90_000m, snapshot.CashAndAccounts);
        Assert.Equal(1_200m, snapshot.Investments);
        var holding = Assert.Single(snapshot.Lines, line => line.SourceId == assetId);
        Assert.Equal(10m, holding.SourceAmount);
        Assert.Equal(Currency.EUR, holding.SourceCurrency);
        Assert.Equal(120m, holding.SourceRateToInr);
        Assert.Equal(snapshot.ExchangeRateProvenance, holding.ExchangeRateProvenance);
        Assert.Equal(10m, Assert.Single((await balanceSheet.GetAssetAsync(assetId))!.Valuations).Amount);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task SummaryExports_ShareOneStaleDatedEstimateAcrossActualsPlanningAndNetWorth()
    {
        AddExpense(_usdAccount, 10m, new DateOnly(2026, 10, 1));
        _db.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Foreign plan",
            Amount = 20m,
            Currency = Currency.USD,
            CreditAccountId = _usdAccount.Id,
            StartDate = new DateOnly(2026, 9, 1),
        });
        await _db.SaveChangesAsync();
        _live.Status = CreateStatus(stale: true);
        using var source = CreateSource();
        var dashboard = CreateDashboard(source);
        var plan = CreatePlan(dashboard, source);
        var reports = new ReportService(_transactions, _currentUser, _phase, valuationExchangeRates: source);
        var exporter = new PhaseOneReportExportService(reports, dashboard, plan, _time);
        await using var csvStream = new MemoryStream();
        await using var pdfStream = new MemoryStream();
        await using var xlsxStream = new MemoryStream();

        await exporter.ExportSummaryCsvAsync(csvStream);
        _live.Status = CreateStatus(usd: 95m);
        await exporter.ExportSummaryPdfAsync(pdfStream);
        await exporter.ExportSummaryXlsxAsync(xlsxStream);

        var csv = Encoding.UTF8.GetString(csvStream.ToArray());
        Assert.Contains("Recorded expenses,INR 900.00", csv);
        Assert.Contains("Net worth,INR 89100.00", csv);
        Assert.Contains("Planned recurring income,INR 1800.00", csv);
        Assert.Equal(3, csv.Split("ExchangeRate-API; stale last-known estimate").Length - 1);
        Assert.Contains("as of 2026-09-29 12:00:00 UTC", csv);
        Assert.Contains("recorded amounts and contribution FX snapshots are unchanged", csv);
        var pdf = Encoding.ASCII.GetString(pdfStream.ToArray());
        Assert.Contains("stale last-known estimate", pdf);
        Assert.Contains("2026-09-29", pdf);
        Assert.Contains("12:00:00", pdf);
        Assert.Contains("UTC", pdf);
        xlsxStream.Position = 0;
        using var workbook = new ZipArchive(xlsxStream, ZipArchiveMode.Read);
        using var sheetReader = new StreamReader(workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        Assert.Contains("stale last-known estimate", await sheetReader.ReadToEndAsync());
        Assert.Equal(1, _live.StatusCalls);
        Assert.Equal(0, _live.RefreshCalls);
    }

    [Fact]
    public async Task ContributionPosting_KeepsReviewedManualFxAndSavedSnapshotAfterCurrentCacheChanges()
    {
        var goalId = Guid.NewGuid();
        var investmentId = Guid.NewGuid();
        _db.Goals.Add(new Goal
        {
            Id = goalId,
            UserId = _userId,
            Name = "Euro goal",
            TargetAmount = 1_000m,
            Currency = Currency.EUR,
            StartDate = new DateOnly(2026, 10, 1),
        });
        _db.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = investmentId,
            UserId = _userId,
            Name = "USD plan",
            Amount = 10m,
            Currency = Currency.USD,
            DebitAccountId = _usdAccount.Id,
            GoalId = goalId,
            EveryNMonths = 1,
            StartDate = new DateOnly(2026, 10, 1),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var contributionService = new RecurringContributionService(
            _currentUser, _phase, _phase, new RecurringContributionRepository(_db), _transactions,
            _accounts, new GoalRepository(_db, _time), _phase, new InlineUnitOfWork(), _time);

        var contributionId = await contributionService.RecordInvestmentAsync(investmentId, new DateOnly(2026, 10, 1));
        using (var source = CreateSource())
            Assert.Equal(89_100m, (await CreateBalanceSheet(source).GetSnapshotAsync()).CashAndAccounts);
        _live.Status = CreateStatus(usd: 95m);
        using (var source = CreateSource())
            Assert.Equal(94_050m, (await CreateBalanceSheet(source).GetSnapshotAsync()).CashAndAccounts);

        var contribution = await _db.RecurringContributions.AsNoTracking().SingleAsync(row => row.Id == contributionId);
        Assert.Equal(10m, contribution.Amount);
        Assert.Equal(Currency.USD, contribution.Currency);
        Assert.Equal(80m, contribution.SourceRateToInr);
        Assert.Equal(100m, contribution.GoalRateToInr);
        Assert.Equal(8m, contribution.GoalAmount);
        Assert.Equal(8m, (await _db.Goals.AsNoTracking().SingleAsync()).SavedAmount);
        Assert.Equal(10m, (await _db.Transactions.AsNoTracking().SingleAsync(row => row.Id == contribution.TransactionId)).Amount);
        Assert.Equal(0, _live.RefreshCalls);
    }

    private CachedValuationExchangeRateSource CreateSource() => new(_live, _phase);

    private BalanceSheetService CreateBalanceSheet(IValuationExchangeRateSource source)
        => new(_currentUser, new BalanceSheetRepository(_db), _accounts, _phase, _phase, _phase, _time, source);

    private PhaseOneDashboardService CreateDashboard(IValuationExchangeRateSource source)
        => new(_currentUser, _accounts, _phase, _phase, _phase, _phase, _phase, _phase, _phase, _phase,
            new GoalRepository(_db, _time), CreateBalanceSheet(source), _time, valuationExchangeRates: source);

    private PhaseOnePlanService CreatePlan(IPhaseOneDashboardService dashboard, IValuationExchangeRateSource source)
    {
        var goals = new GoalRepository(_db, _time);
        var goalService = new GoalService(goals, new GoalRevisionRepository(_db), new RecurringContributionRepository(_db),
            _phase, _currentUser, new InlineUnitOfWork(), _time);
        return new PhaseOnePlanService(dashboard, _currentUser, _phase, _phase, _phase, _phase, _phase, _phase,
            _phase, _phase, goalService, goals, _accounts, _time, new SubscriptionHistoryRepository(_db),
            new InlineUnitOfWork(), valuationExchangeRates: source);
    }

    private Account CreateAccount(Currency currency, decimal initialBalance = 0m)
    {
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = currency.ToString(),
            Currency = currency,
            AccountType = AccountType.Savings,
            InitialBalance = initialBalance,
            CreatedAtUtc = Now.AddMonths(-1).UtcDateTime,
        };
        _db.Accounts.Add(account);
        if (initialBalance != 0m)
            _db.Transactions.Add(OpeningBalanceTransactionFactory.Create(account, new DateOnly(2026, 9, 1), account.CreatedAtUtc));
        return account;
    }

    private Transaction AddExpense(Account account, decimal amount, DateOnly date)
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = amount,
            Currency = account.Currency,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = date,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        _db.Transactions.Add(transaction);
        return transaction;
    }

    private static LiveExchangeRateStatusDto CreateStatus(decimal usd = 90m, bool stale = false)
        => new(true, true, Now, stale ? Now.AddDays(-2) : Now, stale ? Now.AddDays(-1) : Now.AddDays(1), stale,
            [new(Currency.USD, usd), new(Currency.EUR, 120m), new(Currency.GBP, 140m), new(Currency.AED, 25m), new(Currency.SGD, 70m)],
            LiveExchangeRateError.None, false, LiveExchangeRateKeyValidationState.Validated, null);

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class StubLiveRates(LiveExchangeRateStatusDto status) : ILiveExchangeRateService
    {
        public event EventHandler? ConfigurationStateChanged { add { } remove { } }
        public LiveExchangeRateStatusDto Status { get; set; } = status;
        public int StatusCalls { get; private set; }
        public int RefreshCalls { get; private set; }
        public LiveExchangeRateStatusDto GetCachedStatus()
        {
            StatusCalls++;
            return Status;
        }
        public Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default)
            => throw new InvalidOperationException("A valuation read must never wait for protected configuration.");
        public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
        {
            RefreshCalls++;
            throw new InvalidOperationException("A valuation read must never request a provider refresh.");
        }
        public Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string apiKey, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
