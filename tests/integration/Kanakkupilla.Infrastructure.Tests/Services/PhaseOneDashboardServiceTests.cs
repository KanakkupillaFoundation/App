using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class PhaseOneDashboardServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly Guid _userId = Guid.NewGuid();

    public PhaseOneDashboardServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _context.Users.Add(new User
        {
            Id = _userId,
            DisplayName = "Dashboard",
            HasCompletedSetup = true,
        });
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Savings",
            AccountType = AccountType.Savings,
            InitialBalance = 50000m,
        };
        _context.Accounts.Add(account);
        _context.Transactions.Add(OpeningBalanceTransactionFactory.Create(
            account,
            DateOnly.FromDateTime(account.CreatedAtUtc),
            account.CreatedAtUtc));
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Salary",
            Amount = 100000m,
            GrossAmount = 130000m,
            TaxWithheldAmount = 20000m,
        });
        _context.LoanEmis.Add(new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Home Loan",
            OutstandingAmount = 1000000m,
            EmiAmount = 25000m,
            RemainingMonths = 40,
        });
        _context.Subscriptions.Add(new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Music",
            Amount = 1200m,
            BillingFrequency = Frequency.Yearly,
            NextBillingDate = new DateOnly(2026, 6, 1),
        });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GetSummaryAsync_ReturnsLocalPhaseOneMetrics()
    {
        var phaseRepo = new PhaseOneRepository(_context, TimeProvider.System);
        var userRepo = new UserRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(userRepo);
        var accountRepo = new AccountRepository(_context, TimeProvider.System);
        var goalRepo = new GoalRepository(_context, TimeProvider.System);
        var balanceSheet = new BalanceSheetService(
            currentUser,
            new BalanceSheetRepository(_context),
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            TimeProvider.System);
        var dashboard = new PhaseOneDashboardService(
            currentUser,
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            goalRepo,
            balanceSheet,
            TimeProvider.System);

        var result = await dashboard.GetSummaryAsync();

        Assert.Equal(-950000m, result.NetWorth);
        Assert.Equal(100000m, result.MonthlyIncome);
        Assert.Equal(25100m, result.MonthlyCommittedExpense);
        Assert.Equal(25100m, result.MonthlyRequiredObligations);
        Assert.True(result.AreRequiredObligationsCurrencyComplete);
        Assert.Equal(74900m, result.MonthlyCashFlow);
        Assert.False(result.SetupStatus.NeedsSetup);
        Assert.Equal(53, result.FinancialSnapshotScore);
        var snapshot = result.FinancialSnapshot
            ?? throw new Xunit.Sdk.XunitException("Expected an available financial snapshot.");
        Assert.Equal("recorded-data-v1", snapshot.Version);
        Assert.Equal(4, snapshot.Factors.Count);
        Assert.Contains(
            snapshot.Factors,
            factor => factor.Key == "liquid-runway" && factor.Formula.Contains("/ 6 x 25"));
    }

    [Fact]
    public async Task GetSummaryAsync_DisclosesForeignValuesExcludedWithoutManualRate()
    {
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Foreign income",
            Amount = 10m,
            Currency = Currency.EUR,
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.False(result.IsCurrencyComplete);
        Assert.Contains(Currency.EUR, result.MissingExchangeRates ?? []);
        Assert.Equal(100000m, result.MonthlyIncome);
        Assert.Null(result.FinancialSnapshotScore);
        Assert.False(result.FinancialSnapshot?.IsAvailable ?? true);
        Assert.Contains("exchange rate", result.FinancialSnapshot?.Status ?? string.Empty);
        Assert.Empty(result.YearlyProjection ?? []);
    }

    [Fact]
    public async Task GetSummaryAsync_NormalizesWeeklyIncomeByCalendarCadence()
    {
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Weekly freelance income",
            Amount = 1_200m,
            Frequency = Frequency.Weekly,
            EveryNMonths = 1,
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.Equal(105_200m, result.MonthlyIncome);
    }

    [Fact]
    public async Task GetSummaryAsync_ConvertsGoalTargetUsingManualRate()
    {
        _context.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Currency = Currency.EUR,
            RateToInr = 90m,
            Notes = "User-entered bank quote",
        });
        _context.Goals.Add(new Goal
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Travel",
            TargetAmount = 1200m,
            Currency = Currency.EUR,
            StartDate = new DateOnly(2026, 7, 1),
            TargetDate = new DateOnly(2027, 7, 1),
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.True(result.IsCurrencyComplete);
        Assert.Equal(9000m, result.MonthlyGoalTarget);
    }

    [Fact]
    public async Task GetSummaryAsync_MissingGoalRateDoesNotSuppressIndependentSnapshot()
    {
        _context.Goals.Add(new Goal
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Travel",
            TargetAmount = 1200m,
            Currency = Currency.EUR,
            StartDate = new DateOnly(2026, 7, 1),
            TargetDate = new DateOnly(2027, 7, 1),
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.False(result.IsCurrencyComplete);
        Assert.Contains(Currency.EUR, result.MissingExchangeRates ?? []);
        Assert.Equal(53, result.FinancialSnapshotScore);
        Assert.True(result.FinancialSnapshot?.IsAvailable == true);
    }

    [Fact]
    public async Task GetSummaryAsync_RequiredObligationsExcludeInvestmentsAndSavings()
    {
        _context.RecurringExpenses.Add(new RecurringExpense
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Household",
            Amount = 4_000m,
            Frequency = Frequency.Monthly,
        });
        _context.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Index fund",
            Amount = 7_000m,
        });
        _context.RecurringSavings.Add(new RecurringSaving
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Reserve",
            Amount = 3_000m,
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.Equal(29_100m, result.MonthlyRequiredObligations);
        Assert.Equal(39_100m, result.MonthlyCommittedExpense);
        Assert.True(result.AreRequiredObligationsCurrencyComplete);
    }

    [Fact]
    public async Task GetSummaryAsync_RequiredCompletenessIgnoresOptionalAllocationRates()
    {
        _context.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Foreign index fund",
            Amount = 100m,
            Currency = Currency.EUR,
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.False(result.IsCurrencyComplete);
        Assert.True(result.AreRequiredObligationsCurrencyComplete);
        Assert.Equal(25_100m, result.MonthlyRequiredObligations);
    }

    [Fact]
    public async Task GetSummaryAsync_RequiredCompletenessFlagsMissingExpenseRate()
    {
        _context.RecurringExpenses.Add(new RecurringExpense
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Foreign household expense",
            Amount = 100m,
            Currency = Currency.EUR,
            Frequency = Frequency.Monthly,
        });
        _context.SaveChanges();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.False(result.AreRequiredObligationsCurrencyComplete);
        Assert.Contains(Currency.EUR, result.MissingExchangeRates ?? []);
        Assert.Equal(25_100m, result.MonthlyRequiredObligations);
    }

    [Fact]
    public async Task GetSummaryAsync_WithoutProfileReturnsEmptySetupState()
    {
        using var context = TestDbContextFactory.Create();
        var phaseRepo = new PhaseOneRepository(context, TimeProvider.System);
        var userRepo = new UserRepository(context, TimeProvider.System);
        var accountRepo = new AccountRepository(context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(userRepo);
        var balanceSheet = new BalanceSheetService(
            currentUser,
            new BalanceSheetRepository(context),
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            TimeProvider.System);
        var dashboard = new PhaseOneDashboardService(
            currentUser,
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            new GoalRepository(context, TimeProvider.System),
            balanceSheet,
            TimeProvider.System);

        var result = await dashboard.GetSummaryAsync();

        Assert.True(result.SetupStatus.NeedsSetup);
        Assert.False(result.SetupStatus.HasProfile);
        Assert.Equal(Currency.INR, result.Currency);
        Assert.Equal(0m, result.NetWorth);
    }

    [Fact]
    public async Task GetSummaryAsync_WithIncompleteQuickStartReturnsInProgressState()
    {
        var user = await _context.Users.FindAsync(_userId)
            ?? throw new Xunit.Sdk.XunitException("Expected dashboard user.");
        user.HasCompletedSetup = false;
        await _context.SaveChangesAsync();

        var result = await CreateDashboard().GetSummaryAsync();

        Assert.True(result.SetupStatus.NeedsSetup);
        Assert.Equal(SetupState.InProgress, result.SetupStatus.SetupState);
    }

    private PhaseOneDashboardService CreateDashboard()
    {
        var phaseRepo = new PhaseOneRepository(_context, TimeProvider.System);
        var userRepo = new UserRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(userRepo);
        var accountRepo = new AccountRepository(_context, TimeProvider.System);
        var goalRepo = new GoalRepository(_context, TimeProvider.System);
        var balanceSheet = new BalanceSheetService(
            currentUser,
            new BalanceSheetRepository(_context),
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            TimeProvider.System);

        return new PhaseOneDashboardService(
            currentUser,
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            goalRepo,
            balanceSheet,
            TimeProvider.System);
    }
}
