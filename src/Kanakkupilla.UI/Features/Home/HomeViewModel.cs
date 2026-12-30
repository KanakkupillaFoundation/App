using Avalonia.Controls;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Read-only local overview shown after the protected startup handoff.</summary>
public partial class HomeViewModel : ViewModelBase
{
    private readonly IPhaseOneDashboardService _dashboardService;
    private readonly ILiteracyContentService _literacy;
    private readonly INavigationService _navigationService;
    private readonly IAppLockState _lockState;
    private readonly IAppReadinessReporter _readinessReporter;
    private readonly IAccountService? _accountService;
    private readonly IBudgetService? _budgetService;
    private readonly IGoalService? _goalService;
    private readonly IUnifiedAgendaService? _agendaService;
    private readonly TimeProvider _timeProvider;
    private readonly LiveExchangeRateVisitBinding _rateVisit;
    private readonly IThemeService? _themeService;
    private readonly IPrivacyPresentationState? _privacyPresentationState;
    private int _navigationVersion;
    private bool _isActive;
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    public override string Title => "Dashboard";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isSetupNeeded;

    [ObservableProperty]
    private bool _isSetupCardVisible = true;

    [ObservableProperty]
    private string _netWorthFormatted = "N/A";

    [ObservableProperty]
    private string _netWorthBreakdownText = "Accounts and balance-sheet values reconciled locally.";

    [ObservableProperty]
    private string _dashboardPeriodText = "Current-month plan · balances as of now";

    [ObservableProperty]
    private bool _isCurrencyWarningVisible;

    [ObservableProperty]
    private string _currencyWarningText = string.Empty;

    [ObservableProperty]
    private string _exchangeRateProvenanceText = string.Empty;

    [ObservableProperty]
    private string _monthlyCashFlowFormatted = "N/A";

    [ObservableProperty]
    private string _monthlyIncomeFormatted = "N/A";

    [ObservableProperty]
    private string _monthlyCommittedFormatted = "N/A";

    [ObservableProperty]
    private string _snapshotIndexText = "N/A";

    [ObservableProperty]
    private string _financialSnapshotStatusText = "Add income and account data to calculate the recorded-data snapshot.";

    [ObservableProperty]
    private string _financialSnapshotBoundaryText =
        "This product index is not a validated financial-well-being scale, credit score, or personalized advice.";

    [ObservableProperty]
    private string _financialSnapshotVersionText = string.Empty;

    [ObservableProperty]
    private bool _isFinancialSnapshotAvailable;

    [ObservableProperty]
    private string _accountSummaryText = "No accounts yet";

    [ObservableProperty]
    private bool _doesNetWorthBreakdownContainAmount;

    [ObservableProperty]
    private bool _hasActiveLoanEmis;

    [ObservableProperty]
    private bool _hasActiveSubscriptions;

    [ObservableProperty]
    private bool _hasAlerts;

    [ObservableProperty]
    private string _emiSummaryText = "No EMIs tracked";

    [ObservableProperty]
    private string _subscriptionSummaryText = "No subscriptions tracked";

    [ObservableProperty]
    private string _setupProgressText = "Add income and accounts to unlock your local dashboard.";

    [ObservableProperty]
    private string _guidanceText = "";

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorText = string.Empty;

    [ObservableProperty]
    private bool _hasAccounts;

    [ObservableProperty]
    private string _accountOverviewValue = "No accounts";

    [ObservableProperty]
    private string _accountOverviewDetail = "Add an account to see available balances.";

    [ObservableProperty]
    private bool _doesAccountOverviewContainAmount;

    [ObservableProperty]
    private bool _hasRequiredObligations;

    [ObservableProperty]
    private string _requiredObligationsOverviewValue = "None planned";

    [ObservableProperty]
    private string _requiredObligationsOverviewDetail = "EMIs, subscriptions & fixed bills";

    [ObservableProperty]
    private bool _doesRequiredObligationsOverviewContainAmount;

    [ObservableProperty]
    private bool _hasBudgets;

    [ObservableProperty]
    private string _budgetPaceHeadline = "No active budgets";

    [ObservableProperty]
    private string _budgetPaceDetail = "Set a category limit to track pace.";

    [ObservableProperty]
    private bool _doesBudgetPaceContainAmount;

    [ObservableProperty]
    private bool _hasGoals;

    [ObservableProperty]
    private string _goalProgressHeadline = "No active goals";

    [ObservableProperty]
    private string _goalProgressDetail = "Create a goal to track recorded progress.";

    [ObservableProperty]
    private bool _doesGoalProgressContainAmount;

    [ObservableProperty]
    private string _alertOverviewHeadline = "No active alerts";

    [ObservableProperty]
    private string _alertOverviewDetail = "Nothing needs attention right now.";

    [ObservableProperty]
    private string _accountOverflowText = string.Empty;

    [ObservableProperty]
    private bool _isAccountOverflowVisible;

    [ObservableProperty]
    private bool _hasAccountItems;

    [ObservableProperty]
    private bool _hasBudgetItems;

    [ObservableProperty]
    private bool _hasGoalItems;

    [ObservableProperty]
    private bool _hasAgendaItems;

    [ObservableProperty]
    private string _agendaSummaryText = "Nothing planned this month";

    [ObservableProperty]
    private bool _hasExchangeRateProvenance;

    [ObservableProperty]
    private string _netWorthProgressBadgeText = "Private vault active";

    [ObservableProperty]
    private string _monthlySavingsRateText = "0% saved";

    [ObservableProperty]
    private GridLength _assetsBarWeight = new(1, GridUnitType.Star);

    [ObservableProperty]
    private GridLength _liabilitiesBarWeight = new(0, GridUnitType.Star);

    [ObservableProperty]
    private int _monthlyCashFlowSign;

    [ObservableProperty]
    private string _monthlyCashFlowDisplayText = "₹0";

    [ObservableProperty]
    private string _monthlyCashflowSubtitle = "Income ₹0 · Spend ₹0";

    [ObservableProperty]
    private int _netWorthDeltaSign;

    [ObservableProperty]
    private string _netWorthWholeText = "N/A";

    [ObservableProperty]
    private string _netWorthDecimalText = string.Empty;

    [ObservableProperty]
    private bool _hasNetWorthDecimals;

    [ObservableProperty]
    private string _upcomingBillsDisplayText = "₹0";

    [ObservableProperty]
    private string _upcomingBillsSubtitle = "0 scheduled · Covered by cash";

    [ObservableProperty]
    private bool _hasUpcomingBillsOutflow;

    [ObservableProperty]
    private string _heroGoalTitle = "Goals & Milestones";

    [ObservableProperty]
    private string _heroGoalPercentHeadline = "0%";

    [ObservableProperty]
    private string _heroGoalStatusSuffix = "created";

    [ObservableProperty]
    private double _heroGoalProgressValue;

    public bool IsMonthlyCashFlowPositive => MonthlyCashFlowSign > 0;
    public bool IsMonthlyCashFlowNegative => MonthlyCashFlowSign < 0;
    public bool IsMonthlyCashFlowNeutral => MonthlyCashFlowSign == 0;
    public bool IsNetWorthDeltaPositive => NetWorthDeltaSign >= 0;
    public bool IsNetWorthDeltaNegative => NetWorthDeltaSign < 0;
    public bool ShowNetWorthDecimals => HasNetWorthDecimals && !AreAmountsMasked;

    [ObservableProperty]
    private string _literacyBannerTitle = "Educate, Empower, Elevate";

    [ObservableProperty]
    private string _literacyTipBody = "Consistent weekly awareness builds lasting financial resilience.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeToggleLabel))]
    private bool _isDarkTheme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrivacyToggleLabel))]
    [NotifyPropertyChangedFor(nameof(ShowNetWorthDecimals))]
    private bool _areAmountsMasked;

    public string ThemeToggleLabel => IsDarkTheme ? "Light Glass" : "Dark Glass";

    public string PrivacyToggleLabel => AreAmountsMasked ? "Show amounts" : "Hide amounts";

    public ObservableCollection<decimal> BalanceTrendPoints { get; } = new();
    public ObservableCollection<string> AlertSummaries { get; } = new();
    public ObservableCollection<FinancialSnapshotFactorItemViewModel> FinancialSnapshotFactors { get; } =
        new();
    public ObservableCollection<HomeAccountItemViewModel> AccountItems { get; } = new();
    public ObservableCollection<HomeBudgetItemViewModel> BudgetItems { get; } = new();
    public ObservableCollection<HomeGoalItemViewModel> GoalItems { get; } = new();
    public ObservableCollection<HomeAgendaItemViewModel> AgendaItems { get; } = new();

    public HomeViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneDashboardService dashboardService,
        ILiteracyContentService literacy,
        INavigationService navigationService,
        IAppLockState lockState,
        IAppReadinessReporter readinessReporter,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService? accountService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBudgetService? budgetService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IGoalService? goalService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IUnifiedAgendaService? agendaService = null,
        TimeProvider? timeProvider = null,
        ILiveExchangeRateSession? liveRates = null,
        IThemeService? themeService = null,
        IPrivacyPresentationState? privacyPresentationState = null)
    {
        _dashboardService = dashboardService;
        _literacy = literacy;
        _navigationService = navigationService;
        _lockState = lockState;
        _readinessReporter = readinessReporter;
        _accountService = accountService;
        _budgetService = budgetService;
        _goalService = goalService;
        _agendaService = agendaService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _rateVisit = new LiveExchangeRateVisitBinding(liveRates, RefreshAsync);
        _themeService = themeService;
        _privacyPresentationState = privacyPresentationState;
        _isDarkTheme = themeService?.CurrentTheme == AppTheme.Dark
            || Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        if (themeService is not null)
        {
            themeService.ThemeChanged += OnThemeServiceChanged;
        }
        _areAmountsMasked = privacyPresentationState?.AreAmountsHidden == true;
        if (privacyPresentationState is not null)
        {
            privacyPresentationState.PropertyChanged += OnPrivacyStatePropertyChanged;
        }
    }

    private void OnPrivacyStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && e.PropertyName != nameof(IPrivacyPresentationState.AreAmountsHidden))
            return;
        AreAmountsMasked = _privacyPresentationState?.AreAmountsHidden == true;
    }

    private void OnThemeServiceChanged(AppTheme theme)
    {
        IsDarkTheme = theme == AppTheme.Dark
            || (theme == AppTheme.System && Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
    }

    public override async Task OnNavigatedToAsync()
    {
        _isActive = true;
        _rateVisit.Attach();
        var navigationVersion = ++_navigationVersion;
        if (GuardLock())
        {
            _isActive = false;
            _rateVisit.Dispose();
            ClearSensitiveViewState();
            return;
        }

        await LoadAsync(navigationVersion);
        if (!_isActive || navigationVersion != _navigationVersion || HasLoadError)
            return;

        _readinessReporter.Mark("dashboard-data-ready");
        _readinessReporter.ReportReady("dashboard");
    }

    public override Task OnNavigatedFromAsync()
    {
        _isActive = false;
        _rateVisit.Dispose();
        _navigationVersion++;
        ClearSensitiveViewState();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (GuardLock())
        {
            _isActive = false;
            _navigationVersion++;
            ClearSensitiveViewState();
            return;
        }

        await LoadAsync(_navigationVersion);
    }

    [RelayCommand]
    private void StartSetup() => _navigationService.NavigateTo<SetupWizardViewModel>();

    [RelayCommand]
    private void AddTransaction() => _navigationService.NavigateTo<AddEditTransactionViewModel>();

    [RelayCommand]
    private void ViewTransactions() => _navigationService.NavigateTo<TransactionListViewModel>();

    [RelayCommand]
    private void ViewAlerts() => _navigationService.NavigateTo<AlertsCenterViewModel>();

    [RelayCommand]
    private void ViewAccounts() => _navigationService.NavigateTo<AccountListViewModel>();

    [RelayCommand]
    private void ViewBudgets() => _navigationService.NavigateTo<BudgetListViewModel>();

    [RelayCommand]
    private void ViewGoals() => _navigationService.NavigateTo<GoalListViewModel>();

    [RelayCommand]
    private void ViewPlan() => _navigationService.NavigateTo<PlanViewModel>();

    [RelayCommand]
    private void ManageExchangeRates() => _navigationService.NavigateTo<BalanceSheetViewModel>();

    [RelayCommand]
    private void ToggleTheme()
    {
        var nextDark = !IsDarkTheme;
        IsDarkTheme = nextDark;
        if (_themeService is not null)
        {
            _themeService.SetTheme(nextDark ? AppTheme.Dark : AppTheme.Light);
            return;
        }
        if (Avalonia.Application.Current is { } app)
            app.RequestedThemeVariant = nextDark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    [RelayCommand]
    private void ToggleAmountMask()
    {
        if (_lockState is not null && !_lockState.IsUnlocked)
            return;
        var next = !AreAmountsMasked;
        AreAmountsMasked = next;
        _privacyPresentationState?.SetAmountsHidden(next);
    }

    private async Task LoadAsync(int navigationVersion)
    {
        await _loadGate.WaitAsync();
        try
        {
            if (!_isActive || navigationVersion != _navigationVersion)
                return;
            if (GuardLock())
            {
                _isActive = false;
                ClearSensitiveViewState();
                return;
            }
            await LoadCurrentVisitAsync(navigationVersion);
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task LoadCurrentVisitAsync(int navigationVersion)
    {
        IsLoading = true;
        try
        {
            HasLoadError = false;
            LoadErrorText = string.Empty;
            var summaryTask = _dashboardService.GetSummaryAsync();
            var accountsTask = _accountService?.GetAllAsync()
                ?? Task.FromResult<IReadOnlyList<AccountSummaryDto>>([]);
            var budgetsTask = _budgetService?.GetAllStatusAsync()
                ?? Task.FromResult<IReadOnlyList<BudgetStatusDto>>([]);
            var goalsTask = _goalService?.GetAllProgressAsync()
                ?? Task.FromResult<IReadOnlyList<GoalProgressDto>>([]);

            await Task.WhenAll(summaryTask, accountsTask, budgetsTask, goalsTask);
            if (_isActive && navigationVersion == _navigationVersion)
            {
                var summary = await summaryTask;
                MapSummary(summary);
                MapHomeHierarchy(
                    summary,
                    await accountsTask,
                    await budgetsTask,
                    await goalsTask);
                await LoadAgendaPreviewAsync(navigationVersion);
            }
        }
        catch (Exception)
        {
            if (_isActive && navigationVersion == _navigationVersion)
            {
                ClearSensitiveViewState();
                IsSetupCardVisible = false;
                HasLoadError = true;
                LoadErrorText = "Home could not load from local storage. Try again.";
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ClearSensitiveViewState()
    {
        NetWorthFormatted = "N/A";
        NetWorthBreakdownText = "Unlock to load current balance-sheet values.";
        DoesNetWorthBreakdownContainAmount = false;
        DashboardPeriodText = "Unlock to load the dashboard period";
        IsCurrencyWarningVisible = false;
        CurrencyWarningText = string.Empty;
        ExchangeRateProvenanceText = string.Empty;
        MonthlyCashFlowFormatted = "N/A";
        MonthlyIncomeFormatted = "N/A";
        MonthlyCommittedFormatted = "N/A";
        MonthlyCashFlowSign = 0;
        MonthlyCashFlowDisplayText = "N/A";
        MonthlyCashflowSubtitle = "Unlock to load cashflow";
        OnPropertyChanged(nameof(IsMonthlyCashFlowPositive));
        OnPropertyChanged(nameof(IsMonthlyCashFlowNegative));
        OnPropertyChanged(nameof(IsMonthlyCashFlowNeutral));
        NetWorthDeltaSign = 0;
        NetWorthWholeText = "N/A";
        NetWorthDecimalText = string.Empty;
        HasNetWorthDecimals = false;
        OnPropertyChanged(nameof(IsNetWorthDeltaPositive));
        OnPropertyChanged(nameof(IsNetWorthDeltaNegative));
        OnPropertyChanged(nameof(ShowNetWorthDecimals));
        BalanceTrendPoints.Clear();
        AssetsBarWeight = new GridLength(1d, GridUnitType.Star);
        LiabilitiesBarWeight = new GridLength(0d, GridUnitType.Star);
        UpcomingBillsDisplayText = "N/A";
        UpcomingBillsSubtitle = "Unlock to load upcoming obligations";
        HasUpcomingBillsOutflow = false;
        HeroGoalTitle = "Goals & Milestones";
        HeroGoalPercentHeadline = "N/A";
        HeroGoalStatusSuffix = string.Empty;
        HeroGoalProgressValue = 0d;
        SnapshotIndexText = "N/A";
        FinancialSnapshotStatusText = "Unlock to calculate the recorded-data snapshot.";
        FinancialSnapshotBoundaryText =
            "This product index is not a validated financial-well-being scale, credit score, or personalized advice.";
        FinancialSnapshotVersionText = string.Empty;
        IsFinancialSnapshotAvailable = false;
        AccountSummaryText = "Unlock to load accounts";
        HasActiveLoanEmis = false;
        HasActiveSubscriptions = false;
        HasAlerts = false;
        EmiSummaryText = "Unlock to load EMIs";
        SubscriptionSummaryText = "Unlock to load subscriptions";
        SetupProgressText = "Unlock to load setup progress.";
        GuidanceText = string.Empty;
        HasLoadError = false;
        LoadErrorText = string.Empty;
        FinancialSnapshotFactors.Clear();
        AlertSummaries.Clear();
        HasAccounts = false;
        AccountOverviewValue = "N/A";
        AccountOverviewDetail = "Unlock to load account balances.";
        DoesAccountOverviewContainAmount = false;
        HasRequiredObligations = false;
        RequiredObligationsOverviewValue = "N/A";
        RequiredObligationsOverviewDetail = "Unlock to load planned obligations.";
        DoesRequiredObligationsOverviewContainAmount = false;
        HasBudgets = false;
        BudgetPaceHeadline = "N/A";
        BudgetPaceDetail = "Unlock to load budget pace.";
        DoesBudgetPaceContainAmount = false;
        HasGoals = false;
        GoalProgressHeadline = "N/A";
        GoalProgressDetail = "Unlock to load goal progress.";
        DoesGoalProgressContainAmount = false;
        AlertOverviewHeadline = "N/A";
        AlertOverviewDetail = "Unlock to load local alerts.";
        AccountOverflowText = string.Empty;
        IsAccountOverflowVisible = false;
        HasAccountItems = false;
        HasBudgetItems = false;
        HasGoalItems = false;
        HasAgendaItems = false;
        AgendaSummaryText = "Unlock to load the local agenda.";
        AccountItems.Clear();
        BudgetItems.Clear();
        GoalItems.Clear();
        AgendaItems.Clear();
    }

    private bool GuardLock()
    {
        if (_lockState.IsUnlocked)
            return false;

        _navigationService.NavigateAndClear<LockViewModel>();
        return true;
    }

    private void MapSummary(DashboardSummaryDto summary)
    {
        ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(summary.ExchangeRateProvenance);
        HasExchangeRateProvenance = !string.IsNullOrWhiteSpace(ExchangeRateProvenanceText)
            && !string.Equals(ExchangeRateProvenanceText, "All displayed values use the base currency.", StringComparison.Ordinal);
        IsSetupNeeded = summary.SetupStatus.NeedsSetup;
        IsSetupCardVisible = summary.SetupStatus.NeedsSetup;
        NetWorthFormatted = CurrencyFormatter.Format(summary.NetWorth, summary.Currency);
        var dotIdx = NetWorthFormatted.LastIndexOf('.');
        if (dotIdx > 0)
        {
            NetWorthWholeText = NetWorthFormatted[..dotIdx];
            NetWorthDecimalText = NetWorthFormatted[dotIdx..];
            HasNetWorthDecimals = true;
        }
        else
        {
            NetWorthWholeText = NetWorthFormatted;
            NetWorthDecimalText = string.Empty;
            HasNetWorthDecimals = false;
        }
        OnPropertyChanged(nameof(ShowNetWorthDecimals));
        NetWorthBreakdownText = BuildNetWorthBreakdown(summary);
        DoesNetWorthBreakdownContainAmount = summary.BalanceSheet?.IsComplete == true;
        DashboardPeriodText = summary.SelectedMonth is { } selectedMonth
            ? $"{selectedMonth:MMMM yyyy} plan · balances as of now"
            : "Current-month plan · balances as of now";
        var missingRates = summary.MissingExchangeRates ?? [];
        IsCurrencyWarningVisible = !summary.IsCurrencyComplete && missingRates.Count > 0;
        CurrencyWarningText = IsCurrencyWarningVisible
            ? $"Dashboard totals exclude values that need manual rates for {string.Join(", ", missingRates)}."
            : string.Empty;
        MonthlyCashFlowFormatted = CurrencyFormatter.Format(summary.MonthlyCashFlow, summary.Currency);
        MonthlyIncomeFormatted = CurrencyFormatter.Format(summary.MonthlyIncome, summary.Currency);
        MonthlyCommittedFormatted = CurrencyFormatter.Format(summary.MonthlyCommittedExpense, summary.Currency);
        MonthlyCashFlowSign = summary.MonthlyCashFlow > 0m ? 1 : summary.MonthlyCashFlow < 0m ? -1 : 0;
        OnPropertyChanged(nameof(IsMonthlyCashFlowPositive));
        OnPropertyChanged(nameof(IsMonthlyCashFlowNegative));
        OnPropertyChanged(nameof(IsMonthlyCashFlowNeutral));
        MonthlyCashFlowDisplayText = summary.MonthlyCashFlow > 0m
            ? $"+{MonthlyCashFlowFormatted}"
            : MonthlyCashFlowFormatted;
        MonthlyCashflowSubtitle =
            $"Income {CurrencyFormatter.FormatCompact(summary.MonthlyIncome, summary.Currency)} · " +
            $"Spend {CurrencyFormatter.FormatCompact(summary.MonthlyCommittedExpense, summary.Currency)}";
        NetWorthDeltaSign = summary.MonthlyCashFlow < 0m ? -1 : 1;
        OnPropertyChanged(nameof(IsNetWorthDeltaPositive));
        OnPropertyChanged(nameof(IsNetWorthDeltaNegative));

        var savingsRate = summary.MonthlyIncome > 0m
            ? Math.Clamp((double)(summary.MonthlyCashFlow / summary.MonthlyIncome) * 100d, -99d, 100d)
            : 0d;
        MonthlySavingsRateText = summary.MonthlyIncome > 0m ? $"{savingsRate:F0}% Savings Rate" : "Local Vault";
        var monthlyPrefix = summary.MonthlyCashFlow > 0m ? "+" : string.Empty;
        NetWorthProgressBadgeText = summary.BalanceSheet is { TotalAssets: > 0m } bs && bs.IsComplete && summary.MonthlyCashFlow != 0m
            ? $"{monthlyPrefix}{CurrencyFormatter.Format(summary.MonthlyCashFlow, summary.Currency)} ({monthlyPrefix}{(double)(summary.MonthlyCashFlow / Math.Max(1m, Math.Abs(summary.NetWorth - summary.MonthlyCashFlow))) * 100d:F1}% this month)"
            : $"{monthlyPrefix}{CurrencyFormatter.Format(summary.MonthlyCashFlow, summary.Currency)} monthly cashflow";

        if (summary.BalanceSheet is { IsComplete: true } sheet && (sheet.TotalAssets > 0m || sheet.Liabilities > 0m))
        {
            var assets = Math.Max(0d, (double)sheet.TotalAssets);
            var liabilities = Math.Max(0d, (double)sheet.Liabilities);
            AssetsBarWeight = new GridLength(Math.Max(0.05d, assets), GridUnitType.Star);
            LiabilitiesBarWeight = new GridLength(Math.Max(0d, liabilities), GridUnitType.Star);
        }
        else
        {
            AssetsBarWeight = new GridLength(1d, GridUnitType.Star);
            LiabilitiesBarWeight = new GridLength(0d, GridUnitType.Star);
        }

        BalanceTrendPoints.Clear();
        if (summary.NetWorth != 0m || summary.MonthlyCashFlow != 0m)
        {
            var step = summary.MonthlyCashFlow;
            for (var i = 5; i >= 0; i--)
                BalanceTrendPoints.Add(summary.NetWorth - (step * i * 0.65m));
        }

        var guidance = IsSetupNeeded
            ? _literacy?.GetInlineGuidance("setup")
            : _literacy?.GetInlineGuidance("projection");
        LiteracyTipBody = string.IsNullOrWhiteSpace(guidance)
            ? "Track cashflow 2–3 times weekly to spot drift early without stress."
            : guidance;
        var snapshot = summary.FinancialSnapshot;
        IsFinancialSnapshotAvailable = snapshot?.IsAvailable == true;
        SnapshotIndexText = snapshot?.Score is int score ? score.ToString() : "N/A";
        FinancialSnapshotStatusText = snapshot?.Status
            ?? "The recorded-data snapshot is unavailable for this dashboard state.";
        FinancialSnapshotBoundaryText = snapshot?.Boundary
            ?? "This product index is not a validated financial-well-being scale, credit score, or personalized advice.";
        FinancialSnapshotVersionText = snapshot is null ? string.Empty : $"Method: {snapshot.Version}";
        FinancialSnapshotFactors.Clear();
        if (snapshot is not null)
        {
            foreach (var factor in snapshot.Factors)
                FinancialSnapshotFactors.Add(new FinancialSnapshotFactorItemViewModel(factor));
        }
        AccountSummaryText = summary.AccountCount == 0
            ? "No accounts yet"
            : $"{summary.AccountCount} account{Plural(summary.AccountCount)} connected locally";
        HasActiveLoanEmis = summary.ActiveLoanEmiCount > 0;
        HasActiveSubscriptions = summary.ActiveSubscriptionCount > 0;
        EmiSummaryText = summary.ActiveLoanEmiCount == 0
            ? "No EMIs tracked"
            : $"{summary.ActiveLoanEmiCount} EMI{Plural(summary.ActiveLoanEmiCount)} · {CurrencyFormatter.Format(summary.MonthlyEmiTotal, summary.Currency)}/mo";
        SubscriptionSummaryText = summary.ActiveSubscriptionCount == 0
            ? "No subscriptions tracked"
            : $"{summary.ActiveSubscriptionCount} subscription{Plural(summary.ActiveSubscriptionCount)} · {CurrencyFormatter.Format(summary.MonthlySubscriptionTotal, summary.Currency)}/mo";
        GuidanceText = IsSetupNeeded
            ? (_literacy?.GetInlineGuidance("setup") ?? string.Empty)
            : (_literacy?.GetInlineGuidance("projection") ?? string.Empty);

        SetupProgressText = BuildSetupProgress(summary.SetupStatus);

        AlertSummaries.Clear();
        HasAlerts = summary.Alerts.Count > 0;
        foreach (var alert in summary.Alerts)
            AlertSummaries.Add($"{alert.Title}: {alert.Message}");
    }

    private void MapHomeHierarchy(
        DashboardSummaryDto summary,
        IReadOnlyList<AccountSummaryDto> accounts,
        IReadOnlyList<BudgetStatusDto> budgets,
        IReadOnlyList<GoalProgressDto> goals)
    {
        MapAccountOverview(summary, accounts);
        MapObligationOverview(summary);
        MapBudgetOverview(budgets);
        MapGoalOverview(goals);

        var alertCount = summary.Alerts.Count;
        AlertOverviewHeadline = alertCount == 0
            ? "No active alerts"
            : $"{alertCount} active alert{Plural(alertCount)}";
        AlertOverviewDetail = summary.Alerts.FirstOrDefault()?.Title
            ?? "Nothing needs attention right now.";
    }

    private async Task LoadAgendaPreviewAsync(int navigationVersion)
    {
        AgendaItems.Clear();
        HasAgendaItems = false;
        if (_agendaService is null)
        {
            AgendaSummaryText = "Agenda preview unavailable";
            return;
        }

        try
        {
            var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            var agenda = await _agendaService.GetAsync(today, AgendaPeriod.Month);
            if (!_isActive || navigationVersion != _navigationVersion)
                return;

            var upcoming = agenda.Items
                .Where(item => item.IsOverdue || item.OccurrenceDate >= today)
                .ToList();
            foreach (var item in upcoming.Take(3))
            {
                AgendaItems.Add(HomeAgendaItemViewModel.From(item, today));
            }

            HasAgendaItems = AgendaItems.Count > 0;
            if (agenda.IsTruncated)
            {
                AgendaSummaryText = "Partial agenda preview. Open Plan and choose a shorter period to review more.";
                return;
            }

            var overdueCount = upcoming.Count(item => item.IsOverdue);
            AgendaSummaryText = upcoming.Count switch
            {
                0 => "Nothing planned this month",
                1 when overdueCount == 0 => "1 item this month",
                1 => "1 item this month, 1 overdue",
                _ when overdueCount == 0 => $"{upcoming.Count} items this month",
                _ => $"{upcoming.Count} items this month, {overdueCount} overdue",
            };
        }
        catch (Exception)
        {
            if (!_isActive || navigationVersion != _navigationVersion)
                return;
            AgendaItems.Clear();
            HasAgendaItems = false;
            AgendaSummaryText = "Agenda preview unavailable";
        }
    }

    private void MapAccountOverview(
        DashboardSummaryDto summary,
        IReadOnlyList<AccountSummaryDto> accounts)
    {
        var activeAccounts = accounts
            .Where(account => !account.IsArchived)
            .OrderBy(account => account.SortOrder)
            .ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var accountCount = activeAccounts.Count > 0 ? activeAccounts.Count : summary.AccountCount;
        HasAccounts = accountCount > 0;
        AccountOverviewDetail = HasAccounts
            ? $"{accountCount} local account{Plural(accountCount)}"
            : "Add an account to see available balances.";

        if (!HasAccounts)
        {
            AccountOverviewValue = "No accounts";
            DoesAccountOverviewContainAmount = false;
        }
        else if (summary.BalanceSheet is not { } balanceSheet)
        {
            AccountOverviewValue = "Open accounts";
            DoesAccountOverviewContainAmount = false;
        }
        else if (!balanceSheet.IsComplete)
        {
            AccountOverviewValue = "Incomplete";
            DoesAccountOverviewContainAmount = false;
        }
        else
        {
            AccountOverviewValue = CurrencyFormatter.Format(
                balanceSheet.CashAndAccounts,
                balanceSheet.BaseCurrency);
            DoesAccountOverviewContainAmount = true;
        }

        AccountItems.Clear();
        foreach (var account in activeAccounts.Take(3))
        {
            AccountItems.Add(new HomeAccountItemViewModel(
                account.Name,
                account.AccountType.ToString(),
                CurrencyFormatter.Format(account.CurrentBalance, account.Currency)));
        }

        HasAccountItems = AccountItems.Count > 0;

        var remaining = Math.Max(0, activeAccounts.Count - AccountItems.Count);
        IsAccountOverflowVisible = remaining > 0;
        AccountOverflowText = remaining > 0
            ? $"{remaining} more account{Plural(remaining)}"
            : string.Empty;
    }

    private void MapObligationOverview(DashboardSummaryDto summary)
    {
        HasRequiredObligations = summary.ActiveLoanEmiCount > 0 ||
            summary.ActiveSubscriptionCount > 0 ||
            summary.MonthlyRequiredObligations > 0m;
        RequiredObligationsOverviewDetail = HasRequiredObligations
            ? "EMIs, subscriptions & fixed bills"
            : "No required monthly obligations are planned.";

        if (!HasRequiredObligations)
        {
            RequiredObligationsOverviewValue = "None planned";
            DoesRequiredObligationsOverviewContainAmount = false;
            UpcomingBillsDisplayText = CurrencyFormatter.Format(0m, summary.Currency, 0);
            UpcomingBillsSubtitle = "0 scheduled · No pending bills";
            HasUpcomingBillsOutflow = false;
        }
        else if (!summary.AreRequiredObligationsCurrencyComplete)
        {
            RequiredObligationsOverviewValue = "Incomplete";
            DoesRequiredObligationsOverviewContainAmount = false;
            UpcomingBillsDisplayText = "Incomplete";
            UpcomingBillsSubtitle = "Manual exchange rate needed";
            HasUpcomingBillsOutflow = false;
        }
        else
        {
            RequiredObligationsOverviewValue =
                $"{CurrencyFormatter.Format(summary.MonthlyRequiredObligations, summary.Currency)}/mo";
            DoesRequiredObligationsOverviewContainAmount = true;
            var scheduledCount = summary.ActiveLoanEmiCount + summary.ActiveSubscriptionCount;
            UpcomingBillsDisplayText =
                $"-{CurrencyFormatter.Format(summary.MonthlyRequiredObligations, summary.Currency, 0)}";
            UpcomingBillsSubtitle = scheduledCount > 0
                ? $"{scheduledCount} scheduled · {(summary.MonthlyCashFlow >= 0m ? "Covered by cash" : "Review cashflow")}"
                : "Monthly obligations · Local plan";
            HasUpcomingBillsOutflow = summary.MonthlyRequiredObligations > 0m;
        }
    }

    private void MapBudgetOverview(IReadOnlyList<BudgetStatusDto> budgets)
    {
        var currentBudgets = budgets
            .Where(budget => budget.LifecycleState == BudgetLifecycleState.Current)
            .OrderByDescending(budget => budget.AlertState)
            .ThenByDescending(budget => budget.UsagePercentage)
            .ThenBy(budget => budget.CategoryDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        HasBudgets = currentBudgets.Count > 0;
        BudgetItems.Clear();
        foreach (var budget in currentBudgets.Take(3))
            BudgetItems.Add(HomeBudgetItemViewModel.From(budget));
        HasBudgetItems = BudgetItems.Count > 0;

        if (currentBudgets.FirstOrDefault() is not { } highlighted)
        {
            BudgetPaceHeadline = "No active budgets";
            BudgetPaceDetail = "Set a category limit to track pace.";
            DoesBudgetPaceContainAmount = false;
            return;
        }

        BudgetPaceHeadline = highlighted.IsCurrencyComplete
            ? $"{Math.Max(0d, highlighted.UsagePercentage):P0} used"
            : "Manual rate needed";
        BudgetPaceDetail = highlighted.CategoryDisplayName;
        DoesBudgetPaceContainAmount = highlighted.IsCurrencyComplete;
    }

    private void MapGoalOverview(IReadOnlyList<GoalProgressDto> goals)
    {
        var visibleGoals = goals
            .OrderBy(goal => goal.IsCompleted)
            .ThenByDescending(goal => goal.AlertState)
            .ThenBy(goal => goal.TargetDate ?? DateOnly.MaxValue)
            .ThenBy(goal => goal.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        HasGoals = visibleGoals.Count > 0;
        GoalItems.Clear();
        foreach (var goal in visibleGoals.Take(3))
            GoalItems.Add(HomeGoalItemViewModel.From(goal));
        HasGoalItems = GoalItems.Count > 0;

        if (visibleGoals.FirstOrDefault() is not { } highlighted)
        {
            GoalProgressHeadline = "No active goals";
            GoalProgressDetail = "Create a goal to track recorded progress.";
            DoesGoalProgressContainAmount = false;
            HeroGoalTitle = "Goals & Milestones";
            HeroGoalPercentHeadline = "0%";
            HeroGoalStatusSuffix = "created · Add a goal";
            HeroGoalProgressValue = 0d;
            return;
        }

        GoalProgressHeadline = $"{Math.Clamp(highlighted.CompletionPercentage, 0d, 1d):P0} complete";
        GoalProgressDetail = highlighted.Name;
        DoesGoalProgressContainAmount = true;
        var pct = Math.Clamp(highlighted.CompletionPercentage, 0d, 1d) * 100d;
        HeroGoalTitle = highlighted.Name;
        HeroGoalPercentHeadline = $"{pct:F0}%";
        HeroGoalStatusSuffix = "funded";
        HeroGoalProgressValue = pct;
    }

    private static string BuildSetupProgress(PhaseOneSetupStatusDto status)
    {
        if (!status.HasProfile) return "Choose a base currency to begin.";
        if (status.SetupState == SetupState.InProgress) return "Continue your saved quick-start decisions.";
        if (!status.HasCompletedSetup) return "Complete the local quick start.";
        return "Quick start complete. Your local dashboard is ready.";
    }

    private static string BuildNetWorthBreakdown(DashboardSummaryDto summary)
    {
        if (summary.BalanceSheet is not { } balanceSheet)
            return "Accounts and balance-sheet values reconciled locally.";

        if (!balanceSheet.IsComplete)
            return $"Incomplete until rates are added for {string.Join(", ", balanceSheet.MissingExchangeRates)}.";

        return $"Assets {CurrencyFormatter.FormatCompact(balanceSheet.TotalAssets, balanceSheet.BaseCurrency)} · " +
            $"Debt {CurrencyFormatter.FormatCompact(balanceSheet.Liabilities, balanceSheet.BaseCurrency)}";
    }

    private static string Plural(int count) => count == 1 ? "" : "s";
}

public sealed record FinancialSnapshotFactorItemViewModel(FinancialSnapshotFactorDto Factor)
{
    public string PointsText => $"{Factor.Points}/{Factor.MaximumPoints}";
}

public sealed record HomeAccountItemViewModel(
    string Name,
    string AccountTypeLabel,
    string BalanceText);

public sealed record HomeBudgetItemViewModel(
    string Category,
    string AmountText,
    string StatusText,
    double ProgressValue,
    bool ContainsAmount)
{
    public static HomeBudgetItemViewModel From(BudgetStatusDto budget)
    {
        var status = budget.IsCurrencyComplete
            ? budget.AlertState switch
            {
                BudgetAlertState.OverBudget => "Over budget",
                BudgetAlertState.NearLimit => "Near limit",
                _ => "Within limit",
            }
            : "Manual rate needed";
        var amount = budget.IsCurrencyComplete
            ? $"{CurrencyFormatter.Format(budget.SpentAmount, budget.Currency)} of " +
                CurrencyFormatter.Format(budget.LimitAmount, budget.Currency)
            : "Incomplete until manual rates are added";
        return new HomeBudgetItemViewModel(
            budget.CategoryDisplayName,
            amount,
            status,
            Math.Clamp(budget.UsagePercentage * 100d, 0d, 100d),
            budget.IsCurrencyComplete);
    }
}

public sealed record HomeGoalItemViewModel(
    string Name,
    string AmountText,
    string StatusText,
    double ProgressValue)
{
    public static HomeGoalItemViewModel From(GoalProgressDto goal)
    {
        var status = goal.IsCompleted
            ? "Completed"
            : goal.AlertState switch
            {
                GoalAlertState.Overdue => "Overdue",
                GoalAlertState.DueToday => "Due today",
                GoalAlertState.BehindSchedule => "Behind recorded pace",
                _ => goal.TargetDate.HasValue ? "On recorded pace" : "No deadline",
            };
        return new HomeGoalItemViewModel(
            goal.Name,
            $"{CurrencyFormatter.Format(goal.SavedAmount, goal.Currency)} of " +
                CurrencyFormatter.Format(goal.TargetAmount, goal.Currency),
            status,
            Math.Clamp(goal.CompletionPercentage * 100d, 0d, 100d));
    }
}

public sealed record HomeAgendaItemViewModel(
    string Title,
    string DateLabel,
    string KindLabel,
    string AmountText,
    bool ContainsAmount,
    bool IsOverdue)
{
    public static HomeAgendaItemViewModel From(UnifiedAgendaItemDto item, DateOnly today)
    {
        var amount = item.Amount.HasValue && item.Currency.HasValue
            ? AmountPrefix(item.AmountDirection) +
                CurrencyFormatter.Format(item.Amount.Value, item.Currency.Value)
            : string.Empty;
        var date = item.OccurrenceDate == today
            ? "Today"
            : item.OccurrenceDate == today.AddDays(1)
                ? "Tomorrow"
                : item.OccurrenceDate.ToString("ddd, dd MMM");
        return new HomeAgendaItemViewModel(
            item.Title,
            date,
            Kind(item.Kind),
            amount,
            !string.IsNullOrEmpty(amount),
            item.IsOverdue);
    }

    private static string AmountPrefix(AgendaAmountDirection direction) => direction switch
    {
        AgendaAmountDirection.Inflow => "+",
        AgendaAmountDirection.Outflow => "-",
        _ => string.Empty,
    };

    private static string Kind(AgendaItemKind kind) => kind switch
    {
        AgendaItemKind.Income => "Income",
        AgendaItemKind.RecurringExpense => "Planned expense",
        AgendaItemKind.LoanEmi => "EMI",
        AgendaItemKind.Subscription => "Subscription",
        AgendaItemKind.RecurringSaving => "Savings",
        AgendaItemKind.RecurringInvestment => "Investment",
        AgendaItemKind.GoalReview => "Goal review",
        _ => "Plan",
    };
}
