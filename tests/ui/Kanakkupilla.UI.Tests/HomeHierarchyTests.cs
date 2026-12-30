using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class HomeHierarchyTests
{
    [Fact]
    public async Task HomeOverview_ComposesDeterministicLocalHighlightsAndDrillDowns()
    {
        var navigation = new RecordingNavigationService();
        var viewModel = new HomeViewModel(
            new StubDashboardService(CreateSummary()),
            new StubLiteracyContentService(),
            navigation,
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            new StubAccountService(CreateAccounts()),
            new StubBudgetService(CreateBudgets()),
            new StubGoalService(CreateGoals()));

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.HasAccounts);
        Assert.Equal("₹85,000.00", viewModel.AccountOverviewValue);
        Assert.Equal(["Cash", "Everyday", "Reserve"], viewModel.AccountItems.Select(item => item.Name));
        Assert.DoesNotContain(viewModel.AccountItems, item => item.Name == "Archived account");
        Assert.True(viewModel.IsAccountOverflowVisible);
        Assert.Equal("1 more account", viewModel.AccountOverflowText);

        Assert.True(viewModel.HasRequiredObligations);
        Assert.Equal("₹31,200.00/mo", viewModel.RequiredObligationsOverviewValue);
        Assert.True(viewModel.DoesRequiredObligationsOverviewContainAmount);

        Assert.Equal("Dining", viewModel.BudgetPaceDetail);
        Assert.Equal("110% used", viewModel.BudgetPaceHeadline);
        Assert.Equal(["Dining", "Groceries", "Transport"], viewModel.BudgetItems.Select(item => item.Category));
        Assert.DoesNotContain(viewModel.BudgetItems, item => item.Category == "Future holiday");

        Assert.Equal("Emergency reserve", viewModel.GoalProgressDetail);
        Assert.Equal(["Emergency reserve", "School fees", "Home deposit"], viewModel.GoalItems.Select(item => item.Name));
        Assert.DoesNotContain(viewModel.GoalItems, item => item.Name == "Completed trip");

        Assert.Equal("1 active alert", viewModel.AlertOverviewHeadline);
        Assert.Equal("Low recorded balance", viewModel.AlertOverviewDetail);

        viewModel.ViewAccountsCommand.Execute(null);
        Assert.Equal(typeof(AccountListViewModel), navigation.LastNavigation);
        viewModel.ViewPlanCommand.Execute(null);
        Assert.Equal(typeof(PlanViewModel), navigation.LastNavigation);
        viewModel.ViewBudgetsCommand.Execute(null);
        Assert.Equal(typeof(BudgetListViewModel), navigation.LastNavigation);
        viewModel.ViewGoalsCommand.Execute(null);
        Assert.Equal(typeof(GoalListViewModel), navigation.LastNavigation);
        viewModel.ViewAlertsCommand.Execute(null);
        Assert.Equal(typeof(AlertsCenterViewModel), navigation.LastNavigation);
    }

    [Fact]
    public async Task HomeOverview_IncompleteSourcesUseTruthfulNonAggregatedStates()
    {
        var summary = CreateSummary() with
        {
            BalanceSheet = CreateSummary().BalanceSheet! with
            {
                IsComplete = false,
                MissingExchangeRates = [Currency.EUR],
            },
            AreRequiredObligationsCurrencyComplete = false,
        };
        var budgets = CreateBudgets().Prepend(
            Budget("Foreign essentials", 0d, BudgetAlertState.CurrencyIncomplete, BudgetLifecycleState.Current, false));
        var viewModel = new HomeViewModel(
            new StubDashboardService(summary),
            new StubLiteracyContentService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            new StubAccountService(CreateAccounts()),
            new StubBudgetService(budgets.ToArray()),
            new StubGoalService(CreateGoals()));

        await viewModel.OnNavigatedToAsync();

        Assert.Equal("Incomplete", viewModel.AccountOverviewValue);
        Assert.False(viewModel.DoesAccountOverviewContainAmount);
        Assert.Equal("Incomplete", viewModel.RequiredObligationsOverviewValue);
        Assert.False(viewModel.DoesRequiredObligationsOverviewContainAmount);
        Assert.Equal("Manual rate needed", viewModel.BudgetPaceHeadline);
        Assert.False(viewModel.DoesBudgetPaceContainAmount);
    }

    [Fact]
    public async Task HomeAgendaPreview_UsesUnifiedProjectionAndLimitsRows()
    {
        var today = new DateOnly(2026, 8, 2);
        var agenda = new StubAgendaService(new UnifiedAgendaDto(
            today,
            AgendaPeriod.Month,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31),
            [
                AgendaItem("Late EMI", today.AddDays(-2), AgendaItemKind.LoanEmi, true),
                AgendaItem("Salary", today, AgendaItemKind.Income),
                AgendaItem("Rent", today.AddDays(1), AgendaItemKind.RecurringExpense),
                AgendaItem("Index fund", today.AddDays(2), AgendaItemKind.RecurringInvestment),
            ],
            1,
            false));
        var viewModel = new HomeViewModel(
            new StubDashboardService(CreateSummary()),
            new StubLiteracyContentService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            new StubAccountService(CreateAccounts()),
            new StubBudgetService(CreateBudgets()),
            new StubGoalService(CreateGoals()),
            agenda,
            new FixedTimeProvider(new DateTimeOffset(2026, 8, 2, 9, 0, 0, TimeSpan.Zero)));

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.HasAgendaItems);
        Assert.Equal(3, viewModel.AgendaItems.Count);
        Assert.Equal(["Late EMI", "Salary", "Rent"], viewModel.AgendaItems.Select(item => item.Title));
        Assert.Equal("4 items this month, 1 overdue", viewModel.AgendaSummaryText);
        Assert.Equal("+₹1,000.00", viewModel.AgendaItems[1].AmountText);
        Assert.Equal(1, agenda.RequestCount);
    }

    [Fact]
    public async Task HomeAgendaPreview_TruncatedResultPreservesRowsWithoutClaimingCompleteTotals()
    {
        var today = new DateOnly(2026, 8, 2);
        var agenda = new StubAgendaService(new UnifiedAgendaDto(
            today,
            AgendaPeriod.Month,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31),
            [
                AgendaItem("Past income", today.AddDays(-1), AgendaItemKind.Income),
                AgendaItem("Late EMI", today.AddDays(-2), AgendaItemKind.LoanEmi, true),
                AgendaItem("Salary", today, AgendaItemKind.Income),
                AgendaItem("Rent", today.AddDays(1), AgendaItemKind.RecurringExpense),
                AgendaItem("Index fund", today.AddDays(2), AgendaItemKind.RecurringInvestment),
            ],
            1,
            true));
        var viewModel = CreateAgendaPreview(agenda);

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.HasAgendaItems);
        Assert.Equal(["Late EMI", "Salary", "Rent"], viewModel.AgendaItems.Select(item => item.Title));
        Assert.Equal("+₹1,000.00", viewModel.AgendaItems[1].AmountText);
        Assert.Equal("Partial agenda preview. Open Plan and choose a shorter period to review more.", viewModel.AgendaSummaryText);
        Assert.Equal(1, agenda.RequestCount);
    }

    [Fact]
    public async Task HomeAgendaPreview_TruncatedPastRowsDoNotClaimAnEmptyMonth()
    {
        var today = new DateOnly(2026, 8, 2);
        var agenda = new StubAgendaService(new UnifiedAgendaDto(
            today,
            AgendaPeriod.Month,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31),
            Enumerable.Range(0, 512)
                .Select(index => AgendaItem($"Past income {index}", today.AddDays(-1), AgendaItemKind.Income))
                .ToArray(),
            0,
            true));
        var viewModel = CreateAgendaPreview(agenda);

        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.HasAgendaItems);
        Assert.Empty(viewModel.AgendaItems);
        Assert.Equal("Partial agenda preview. Open Plan and choose a shorter period to review more.", viewModel.AgendaSummaryText);
        Assert.Equal(1, agenda.RequestCount);
    }

    [Fact]
    public async Task HomeAgendaPreview_MissingServiceIsUnavailableRatherThanEmpty()
    {
        var viewModel = CreateAgendaPreview(null);

        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.HasAgendaItems);
        Assert.Empty(viewModel.AgendaItems);
        Assert.Equal("Agenda preview unavailable", viewModel.AgendaSummaryText);
    }

    [Fact]
    public async Task HomeAgendaPreview_CompleteEmptyResultRetainsEmptyMonthText()
    {
        var today = new DateOnly(2026, 8, 2);
        var agenda = new StubAgendaService(new UnifiedAgendaDto(
            today,
            AgendaPeriod.Month,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31),
            [],
            0,
            false));
        var viewModel = CreateAgendaPreview(agenda);

        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.HasAgendaItems);
        Assert.Empty(viewModel.AgendaItems);
        Assert.Equal("Nothing planned this month", viewModel.AgendaSummaryText);
        Assert.Equal(1, agenda.RequestCount);
    }

    [Fact]
    public async Task HomeOverview_LocalLoadFailurePurgesValuesAndOffersRetryState()
    {
        var viewModel = new HomeViewModel(
            new ThrowingDashboardService(),
            new StubLiteracyContentService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            new StubAccountService(CreateAccounts()),
            new StubBudgetService(CreateBudgets()),
            new StubGoalService(CreateGoals()));

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.HasLoadError);
        Assert.Contains("local storage", viewModel.LoadErrorText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("N/A", viewModel.NetWorthFormatted);
        Assert.Empty(viewModel.AccountItems);
        Assert.Empty(viewModel.BudgetItems);
        Assert.Empty(viewModel.GoalItems);
    }

    [Fact]
    public async Task LockedHome_DoesNotRequestAnyOverviewService()
    {
        var dashboard = new CountingDashboardService();
        var accounts = new CountingAccountService();
        var budgets = new CountingBudgetService();
        var goals = new CountingGoalService();
        var agenda = new CountingAgendaService();
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(isLockRequired: true);
        var viewModel = new HomeViewModel(
            dashboard,
            new StubLiteracyContentService(),
            navigation,
            lockState,
            new NullAppReadinessReporter(),
            accounts,
            budgets,
            goals,
            agenda);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(0, dashboard.RequestCount);
        Assert.Equal(0, accounts.RequestCount);
        Assert.Equal(0, budgets.RequestCount);
        Assert.Equal(0, goals.RequestCount);
        Assert.Equal(0, agenda.RequestCount);
        Assert.Equal(typeof(LockViewModel), navigation.LastNavigation);
    }

    private static HomeViewModel CreateAgendaPreview(IUnifiedAgendaService? agenda)
        => new(
            new StubDashboardService(CreateSummary()),
            new StubLiteracyContentService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            new StubAccountService(CreateAccounts()),
            new StubBudgetService(CreateBudgets()),
            new StubGoalService(CreateGoals()),
            agenda,
            new FixedTimeProvider(new DateTimeOffset(2026, 8, 2, 9, 0, 0, TimeSpan.Zero)));

    private static DashboardSummaryDto CreateSummary()
        => new(
            Currency.INR,
            85_000m,
            100_000m,
            40_000m,
            60_000m,
            50,
            4,
            1,
            25_000m,
            1,
            1_200m,
            [
                new FinancialAlertDto(
                    Guid.NewGuid(),
                    AlertType.LowBalance,
                    AlertSeverity.Warning,
                    "Low recorded balance",
                    "Everyday account is below its recorded floor.",
                    new DateOnly(2026, 8, 3),
                    false),
            ],
            new PhaseOneSetupStatusDto(true, true, 1, 4, 1, 1, 1, 4, SetupState.Completed),
            SelectedMonth: new DateOnly(2026, 8, 1),
            BalanceSheet: new BalanceSheetSnapshotDto(
                Currency.INR,
                85_000m,
                10_000m,
                0m,
                95_000m,
                10_000m,
                85_000m,
                true,
                [],
                [],
                [],
                []),
            MonthlyRequiredObligations: 31_200m,
            AreRequiredObligationsCurrencyComplete: true);

    private static IReadOnlyList<AccountSummaryDto> CreateAccounts()
        => [
            Account("Reserve", 2, 45_000m),
            Account("Archived account", 0, 999_999m, true),
            Account("Everyday", 1, 15_000m, accountType: AccountType.Current),
            Account("Fixed deposit", 3, 20_000m, accountType: AccountType.FixedDeposit),
            Account("Cash", 1, 5_000m, accountType: AccountType.Cash),
        ];

    private static AccountSummaryDto Account(
        string name,
        int sortOrder,
        decimal balance,
        bool isArchived = false,
        AccountType accountType = AccountType.Savings)
        => new(Guid.NewGuid(), name, accountType, Currency.INR, balance, null, isArchived, sortOrder);

    private static IReadOnlyList<BudgetStatusDto> CreateBudgets()
        => [
            Budget("Transport", 0.50, BudgetAlertState.None),
            Budget("Future holiday", 2.00, BudgetAlertState.OverBudget, BudgetLifecycleState.Upcoming),
            Budget("Dining", 1.10, BudgetAlertState.OverBudget),
            Budget("Education", 0.30, BudgetAlertState.None),
            Budget("Groceries", 0.90, BudgetAlertState.NearLimit),
        ];

    private static BudgetStatusDto Budget(
        string category,
        double usage,
        BudgetAlertState alert,
        BudgetLifecycleState lifecycle = BudgetLifecycleState.Current,
        bool isCurrencyComplete = true)
        => new(
            Guid.NewGuid(),
            category.ToLowerInvariant().Replace(' ', '-'),
            category,
            10_000m,
            (decimal)usage * 10_000m,
            10_000m - ((decimal)usage * 10_000m),
            Currency.INR,
            Frequency.Monthly,
            usage,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31),
            IsCurrencyComplete: isCurrencyComplete,
            LifecycleState: lifecycle,
            AlertState: alert);

    private static IReadOnlyList<GoalProgressDto> CreateGoals()
        => [
            Goal("New laptop", 0.5, GoalAlertState.None, new DateOnly(2027, 1, 1)),
            Goal("Completed trip", 1.0, GoalAlertState.Overdue, new DateOnly(2026, 6, 1), true),
            Goal("School fees", 0.4, GoalAlertState.DueToday, new DateOnly(2026, 8, 2)),
            Goal("Emergency reserve", 0.3, GoalAlertState.Overdue, new DateOnly(2026, 8, 1)),
            Goal("Home deposit", 0.2, GoalAlertState.BehindSchedule, new DateOnly(2028, 1, 1)),
        ];

    private static GoalProgressDto Goal(
        string name,
        double progress,
        GoalAlertState alert,
        DateOnly targetDate,
        bool isCompleted = false)
        => new(
            Guid.NewGuid(),
            name,
            100_000m,
            (decimal)progress * 100_000m,
            100_000m - ((decimal)progress * 100_000m),
            Currency.INR,
            progress,
            targetDate,
            null,
            alert == GoalAlertState.None,
            5_000m,
            isCompleted,
            LifecycleState: isCompleted ? GoalLifecycleState.Completed : GoalLifecycleState.Active,
            AlertState: alert);

    private static UnifiedAgendaItemDto AgendaItem(
        string title,
        DateOnly date,
        AgendaItemKind kind,
        bool isOverdue = false)
    {
        var id = Guid.NewGuid();
        return new UnifiedAgendaItemDto(
            $"{kind}:{id:N}:{date:yyyyMMdd}",
            kind,
            id,
            title,
            date,
            1_000m,
            Currency.INR,
            kind == AgendaItemKind.Income ? AgendaAmountDirection.Inflow : AgendaAmountDirection.Outflow,
            isOverdue,
            AgendaAction.None,
            false,
            "Local plan");
    }

    private sealed class StubDashboardService(DashboardSummaryDto summary) : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(summary);
    }

    private sealed class ThrowingDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromException<DashboardSummaryDto>(new InvalidOperationException("Local read failed."));
    }

    private sealed class CountingDashboardService : IPhaseOneDashboardService
    {
        public int RequestCount { get; private set; }

        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
        {
            RequestCount++;
            throw new Xunit.Sdk.XunitException("Locked Home requested the dashboard service.");
        }
    }

    private sealed class StubAccountService(IReadOnlyList<AccountSummaryDto> accounts) : IAccountService
    {
        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default) => Task.FromResult(accounts);
        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance, Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class StubBudgetService(IReadOnlyList<BudgetStatusDto> budgets) : IBudgetService
    {
        public Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default) => Task.FromResult(budgets);
        public Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(string category, decimal limitAmount, Frequency frequency = Frequency.Monthly, Currency currency = Currency.INR, DateOnly? startDate = null, DateOnly? endDate = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, decimal limitAmount, Frequency frequency, DateOnly? endDate = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class StubGoalService(IReadOnlyList<GoalProgressDto> goals) : IGoalService
    {
        public Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default) => Task.FromResult(goals);
        public Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<GoalRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<GoalContributionDto>> GetContributionHistoryAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(string name, decimal targetAmount, Currency currency = Currency.INR, DateOnly? targetDate = null, string? iconKey = null, decimal manualSavedAmount = 0m, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, decimal targetAmount, DateOnly? targetDate = null, string? iconKey = null, decimal manualSavedAmount = 0m, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class StubAgendaService(UnifiedAgendaDto result) : IUnifiedAgendaService
    {
        public int RequestCount { get; private set; }

        public Task<UnifiedAgendaDto> GetAsync(DateOnly anchorDate, AgendaPeriod period, CancellationToken ct = default)
        {
            RequestCount++;
            return Task.FromResult(result);
        }
    }

    private sealed class CountingAccountService : IAccountService
    {
        public int RequestCount { get; private set; }
        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default) { RequestCount++; throw new Xunit.Sdk.XunitException("Locked Home requested accounts."); }
        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance, Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class CountingBudgetService : IBudgetService
    {
        public int RequestCount { get; private set; }
        public Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default) { RequestCount++; throw new Xunit.Sdk.XunitException("Locked Home requested budgets."); }
        public Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(string category, decimal limitAmount, Frequency frequency = Frequency.Monthly, Currency currency = Currency.INR, DateOnly? startDate = null, DateOnly? endDate = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, decimal limitAmount, Frequency frequency, DateOnly? endDate = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class CountingGoalService : IGoalService
    {
        public int RequestCount { get; private set; }
        public Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default) { RequestCount++; throw new Xunit.Sdk.XunitException("Locked Home requested goals."); }
        public Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<GoalRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<GoalContributionDto>> GetContributionHistoryAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(string name, decimal targetAmount, Currency currency = Currency.INR, DateOnly? targetDate = null, string? iconKey = null, decimal manualSavedAmount = 0m, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, decimal targetAmount, DateOnly? targetDate = null, string? iconKey = null, decimal manualSavedAmount = 0m, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class CountingAgendaService : IUnifiedAgendaService
    {
        public int RequestCount { get; private set; }

        public Task<UnifiedAgendaDto> GetAsync(DateOnly anchorDate, AgendaPeriod period, CancellationToken ct = default)
        {
            RequestCount++;
            throw new Xunit.Sdk.XunitException("Locked Home requested the agenda service.");
        }
    }

    private sealed class StubLiteracyContentService : ILiteracyContentService
    {
        public string GetInlineGuidance(string key) => "Local guidance.";
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public Type? LastNavigation { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase => LastNavigation = typeof(TViewModel);
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase => LastNavigation = typeof(TViewModel);
        public void NavigateTo(ViewModelBase viewModel) => LastNavigation = viewModel.GetType();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase => LastNavigation = typeof(TViewModel);
    }
}
