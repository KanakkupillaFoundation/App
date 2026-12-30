using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class PlanViewModel : ViewModelBase
{
    private readonly LiveExchangeRateVisitBinding _rateVisit;
    private readonly IPhaseOnePlanService _planService;
    private readonly IPhaseOneSetupService _setupService;
    private readonly IPhaseOneDashboardService _dashboardService;
    private readonly ILiteracyContentService _literacy;
    private readonly ILocalNotificationCoordinator? _localNotificationCoordinator;
    private readonly INavigationService? _navigationService;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private CancellationTokenSource _navigationCancellation = new();
    private int _navigationVersion;
    private int _readVersion;
    private bool _isActive = true;

    public UnifiedAgendaViewModel? Agenda { get; }

    public override string Title => "Plan";

    [ObservableProperty]
    private string _emiSummary = "No EMIs tracked";

    [ObservableProperty]
    private string _subscriptionSummary = "No subscriptions tracked";

    [ObservableProperty]
    private string _recurringExpenseSummary = "No recurring expenses tracked";

    [ObservableProperty]
    private string _guidanceText = "";

    [ObservableProperty]
    private bool _isCurrencyWarningVisible;

    [ObservableProperty]
    private string _currencyWarningText = string.Empty;

    [ObservableProperty]
    private string _loanName = string.Empty;

    [ObservableProperty]
    private string _loanOutstandingText = "0";

    [ObservableProperty]
    private string _loanEmiAmountText = "0";

    [ObservableProperty]
    private string _loanRemainingMonthsText = "12";

    [ObservableProperty]
    private string _loanDueDayText = "7";

    [ObservableProperty]
    private string _loanInterestRateText = "0";

    [ObservableProperty]
    private string _loanStatus = string.Empty;

    [ObservableProperty]
    private string _loanActionButtonText = "Add EMI";

    private Guid? _editingLoanEmiId;

    [ObservableProperty]
    private string _subscriptionName = string.Empty;

    [ObservableProperty]
    private string _subscriptionCategory = "subscription";

    [ObservableProperty]
    private string _subscriptionAmountText = "0";

    [ObservableProperty]
    private string _subscriptionNextBillingDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    [ObservableProperty]
    private bool _subscriptionIsEssential;

    [ObservableProperty]
    private FrequencyChoice? _selectedSubscriptionFrequency;

    [ObservableProperty]
    private string _subscriptionStatus = string.Empty;

    [ObservableProperty]
    private string _subscriptionActionButtonText = "Add Subscription";

    private Guid? _editingSubscriptionId;

    [ObservableProperty]
    private string _recurringExpenseName = string.Empty;

    [ObservableProperty]
    private string _recurringExpenseCategory = "household";

    [ObservableProperty]
    private string _recurringExpenseAmountText = "0";

    [ObservableProperty]
    private string _recurringExpenseDueDayText = "1";

    [ObservableProperty]
    private FrequencyChoice? _selectedRecurringFrequency;

    [ObservableProperty]
    private string _recurringExpenseStatus = string.Empty;

    [ObservableProperty]
    private string _recurringExpenseActionButtonText = "Add Expense";

    private Guid? _editingRecurringExpenseId;

    [ObservableProperty]
    private string _goalName = string.Empty;

    [ObservableProperty]
    private string _goalTargetAmountText = "0";

    [ObservableProperty]
    private string _goalManualSavedAmountText = "0";

    [ObservableProperty]
    private bool _goalHasTargetDate;

    [ObservableProperty]
    private DateTimeOffset _goalTargetDate = DateTimeOffset.Now.AddYears(1);

    [ObservableProperty]
    private string _goalStatus = string.Empty;

    [ObservableProperty]
    private string _goalActionButtonText = "Add Goal";

    private Guid? _editingGoalId;
    private DateOnly? _editingGoalStartDate;

    public bool IsGoalEditing => _editingGoalId.HasValue;

    [ObservableProperty]
    private decimal _monthlyIncomeChange;

    [ObservableProperty]
    private string _monthlyIncomeChangeText = "0";

    [ObservableProperty]
    private decimal _monthlyExpenseChange;

    [ObservableProperty]
    private string _monthlyExpenseChangeText = "0";

    [ObservableProperty]
    private decimal _oneTimeExpense;

    [ObservableProperty]
    private string _oneTimeExpenseText = "0";

    [ObservableProperty]
    private decimal _extraEmiPayment;

    [ObservableProperty]
    private string _extraEmiPaymentText = "0";

    [ObservableProperty]
    private decimal _extraSavings;

    [ObservableProperty]
    private string _extraSavingsText = "0";

    [ObservableProperty]
    private int _projectionMonths = 12;

    [ObservableProperty]
    private string _projectionMonthsText = "12";

    [ObservableProperty]
    private string _scenarioStatus = "Base projection uses your saved local setup data.";

    [ObservableProperty]
    private string _exchangeRateProvenanceText = string.Empty;

    public ObservableCollection<PlanItemViewModel> EmiItems { get; } = new();
    public ObservableCollection<PlanItemViewModel> SubscriptionItems { get; } = new();
    public ObservableCollection<PlanItemViewModel> RecurringExpenseItems { get; } = new();
    public ObservableCollection<PlanItemViewModel> GoalItems { get; } = new();
    public ObservableCollection<string> ProjectionPoints { get; } = new();
    public ObservableCollection<TransactionCategoryChoice> ExpenseCategoryChoices { get; } = new();

    public IReadOnlyList<FrequencyChoice> FrequencyChoices { get; } =
    [
        new(Frequency.Monthly, "Monthly"),
        new(Frequency.Quarterly, "Quarterly"),
        new(Frequency.HalfYearly, "Half yearly"),
        new(Frequency.Yearly, "Yearly"),
        new(Frequency.Weekly, "Weekly"),
    ];

    public PlanViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOnePlanService planService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneSetupService setupService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneDashboardService dashboardService,
        ILiteracyContentService literacy,
        ILocalNotificationCoordinator? localNotificationCoordinator = null,
        INavigationService? navigationService = null,
        UnifiedAgendaViewModel? agenda = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null,
        ILiveExchangeRateSession? liveRates = null)
    {
        _planService = planService;
        _setupService = setupService;
        _dashboardService = dashboardService;
        _literacy = literacy;
        _localNotificationCoordinator = localNotificationCoordinator;
        _navigationService = navigationService;
        _categoryPresentation = categoryPresentation;
        _rateVisit = new LiveExchangeRateVisitBinding(liveRates, RefreshRateSummaryAsync);
        Agenda = agenda;
        if (Agenda is not null)
            Agenda.LocalRecordCompleted += LoadAsync;
        foreach (var choice in TransactionCategoryChoiceLoader.CreateDefaults(
                     TransactionType.Expense,
                     RecurringExpenseCategoryPolicy.SupportedKeys))
        {
            ExpenseCategoryChoices.Add(choice);
        }
        SelectedSubscriptionFrequency = FrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        SelectedRecurringFrequency = FrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
    }

    public override async Task OnNavigatedToAsync()
    {
        _navigationCancellation.Cancel();
        _navigationCancellation.Dispose();
        _navigationCancellation = new CancellationTokenSource();
        _navigationVersion++;
        _isActive = true;
        _rateVisit.Attach();
        await LoadAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _isActive = false;
        _rateVisit.Dispose();
        _navigationVersion++;
        _navigationCancellation.Cancel();
        EmiItems.Clear();
        SubscriptionItems.Clear();
        RecurringExpenseItems.Clear();
        GoalItems.Clear();
        ProjectionPoints.Clear();
        EmiSummary = "No EMIs tracked";
        SubscriptionSummary = "No subscriptions tracked";
        RecurringExpenseSummary = "No recurring expenses tracked";
        CurrencyWarningText = string.Empty;
        ExchangeRateProvenanceText = string.Empty;
        IsCurrencyWarningVisible = false;
        ResetLoanForm();
        ResetSubscriptionForm();
        ResetRecurringExpenseForm();
        ResetGoalForm();
        LoanStatus = SubscriptionStatus = RecurringExpenseStatus = GoalStatus = string.Empty;
        ScenarioStatus = "Base projection uses your saved local setup data.";
        Agenda?.ClearForDeparture();
        return Task.CompletedTask;
    }

    private bool IsCurrentVisit(int version) => _isActive && version == _navigationVersion;

    private async Task RefreshRateSummaryAsync()
    {
        if (!_isActive) return;
        var visit = _navigationVersion;
        var ct = _navigationCancellation.Token;
        await _readGate.WaitAsync(ct);
        try
        {
            if (!IsCurrentVisit(visit)) return;
            var dashboard = await _dashboardService.GetSummaryAsync(ct);
            var plan = await _planService.GetPlanSummaryAsync(ct);
            if (!IsCurrentVisit(visit)) return;
            MapCurrentRateSummary(plan, dashboard.Currency);
            if (ProjectionPoints.Count > 0)
                ScenarioStatus = "Currency rates changed. Run projection again to update the existing calculation. Your scenario inputs are retained.";
        }
        finally { _readGate.Release(); }
    }

    private void MapCurrentRateSummary(PlanSummaryDto plan, Currency currency)
    {
        ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(plan.ExchangeRateProvenance);
        EmiSummary = $"{plan.ActiveLoanEmiCount} active · {CurrencyFormatter.Format(plan.MonthlyEmiTotal, currency)}/mo";
        SubscriptionSummary = $"{plan.ActiveSubscriptionCount} active · {CurrencyFormatter.Format(plan.MonthlySubscriptionTotal, currency)}/mo";
        RecurringExpenseSummary = $"{plan.ActiveRecurringExpenseCount} active · {CurrencyFormatter.Format(plan.MonthlyRecurringExpenseTotal, currency)}/mo";
        var missingRates = plan.MissingExchangeRates ?? [];
        IsCurrencyWarningVisible = !plan.IsCurrencyComplete && missingRates.Count > 0;
        CurrencyWarningText = IsCurrencyWarningVisible
            ? $"Plan totals exclude values that need manual rates for {string.Join(", ", missingRates)}."
            : string.Empty;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void ManageExchangeRates() => _navigationService?.NavigateTo<BalanceSheetViewModel>();

    [RelayCommand]
    private async Task AddLoanEmiAsync()
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        LoanStatus = ValidateLoan(out var loan);
        if (!string.IsNullOrWhiteSpace(LoanStatus))
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                if (_editingLoanEmiId is Guid id)
                {
                    await _planService.UpdateLoanEmiAsync(id, loan);
                    return "EMI updated locally.";
                }

                await _setupService.AddLoanEmiAsync(loan);
                return "EMI added locally.";
            },
            status => LoanStatus = status,
            ResetLoanForm,
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task AddSubscriptionAsync()
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        SubscriptionStatus = ValidateSubscription(out var subscription);
        if (!string.IsNullOrWhiteSpace(SubscriptionStatus))
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                if (_editingSubscriptionId is Guid id)
                {
                    await _planService.UpdateSubscriptionAsync(id, subscription);
                    return "Subscription updated locally.";
                }

                await _setupService.AddSubscriptionAsync(subscription);
                return "Subscription added locally.";
            },
            status => SubscriptionStatus = status,
            ResetSubscriptionForm,
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task AddRecurringExpenseAsync()
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        RecurringExpenseStatus = ValidateRecurringExpense(out var expense);
        if (!string.IsNullOrWhiteSpace(RecurringExpenseStatus))
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                if (_editingRecurringExpenseId is Guid id)
                {
                    await _planService.UpdateRecurringExpenseAsync(id, expense);
                    return "Recurring expense updated locally.";
                }

                await _setupService.AddRecurringExpenseAsync(expense);
                return "Recurring expense added locally.";
            },
            status => RecurringExpenseStatus = status,
            ResetRecurringExpenseForm);
    }

    [RelayCommand]
    private async Task AddGoalAsync()
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        GoalStatus = ValidateGoal(out var goal);
        if (!string.IsNullOrWhiteSpace(GoalStatus))
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                if (_editingGoalId is Guid id)
                {
                    await _planService.UpdateGoalAsync(id, goal);
                    return "Goal updated locally.";
                }

                await _setupService.AddGoalAsync(goal);
                return "Goal added locally.";
            },
            status => GoalStatus = status,
            ResetGoalForm);
    }

    [RelayCommand]
    private async Task EditLoanEmiAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (item is null) return;
        var loan = (await _planService.GetLoanEmisAsync()).FirstOrDefault(e => e.Id == item.Id);
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (loan is null)
        {
            LoanStatus = "EMI not found. Refresh and try again.";
            return;
        }

        _editingLoanEmiId = loan.Id;
        LoanActionButtonText = "Save EMI";
        LoanName = loan.Name;
        LoanOutstandingText = loan.OutstandingAmount.ToString(CultureInfo.InvariantCulture);
        LoanEmiAmountText = loan.EmiAmount.ToString(CultureInfo.InvariantCulture);
        LoanRemainingMonthsText = loan.RemainingMonths.ToString(CultureInfo.InvariantCulture);
        LoanDueDayText = loan.DueDayOfMonth.ToString(CultureInfo.InvariantCulture);
        LoanInterestRateText = loan.AnnualInterestRate.ToString(CultureInfo.InvariantCulture);
        LoanStatus = $"Editing {loan.Name}.";
    }

    [RelayCommand]
    private void CancelLoanEdit()
    {
        ResetLoanForm();
        LoanStatus = "EMI edit cancelled.";
    }

    [RelayCommand]
    private async Task DeleteLoanEmiAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.DeleteLoanEmiAsync(item.Id);
                return $"{item.Title} deleted locally.";
            },
            status => LoanStatus = status,
            () =>
            {
                if (_editingLoanEmiId == item.Id)
                    ResetLoanForm();
            },
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task ArchiveLoanEmiAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.ArchiveLoanEmiAsync(item.Id);
                return $"{item.Title} archived locally.";
            },
            status => LoanStatus = status,
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task ToggleLoanEmiActiveAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        var wasActive = item.IsActive;
        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.SetLoanEmiActiveAsync(item.Id, !wasActive);
                return $"{item.Title} {(wasActive ? "paused" : "resumed")} locally.";
            },
            status => LoanStatus = status,
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task EditSubscriptionAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (item is null) return;
        var subscription = (await _planService.GetSubscriptionsAsync()).FirstOrDefault(s => s.Id == item.Id);
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (subscription is null)
        {
            SubscriptionStatus = "Subscription not found. Refresh and try again.";
            return;
        }

        _editingSubscriptionId = subscription.Id;
        SubscriptionActionButtonText = "Save Subscription";
        SubscriptionName = subscription.Name;
        SubscriptionCategory = subscription.Category;
        SubscriptionAmountText = subscription.Amount.ToString(CultureInfo.InvariantCulture);
        SubscriptionNextBillingDateText = subscription.NextBillingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        SubscriptionIsEssential = subscription.IsEssential;
        SelectedSubscriptionFrequency = FrequencyChoices.FirstOrDefault(choice => choice.Value == subscription.BillingFrequency)
            ?? FrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        SubscriptionStatus = $"Editing {subscription.Name}.";
    }

    [RelayCommand]
    private void CancelSubscriptionEdit()
    {
        ResetSubscriptionForm();
        SubscriptionStatus = "Subscription edit cancelled.";
    }

    [RelayCommand]
    private async Task DeleteSubscriptionAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.DeleteSubscriptionAsync(item.Id);
                return $"{item.Title} deleted locally.";
            },
            status => SubscriptionStatus = status,
            () =>
            {
                if (_editingSubscriptionId == item.Id)
                    ResetSubscriptionForm();
            },
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task ArchiveSubscriptionAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.ArchiveSubscriptionAsync(item.Id);
                return $"{item.Title} archived locally.";
            },
            status => SubscriptionStatus = status,
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task ToggleSubscriptionActiveAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        var wasActive = item.IsActive;
        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.SetSubscriptionActiveAsync(item.Id, !wasActive);
                return $"{item.Title} {(wasActive ? "paused" : "resumed")} locally.";
            },
            status => SubscriptionStatus = status,
            refreshNotifications: true);
    }

    [RelayCommand]
    private async Task EditRecurringExpenseAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (item is null) return;
        var expense = (await _planService.GetRecurringExpensesAsync()).FirstOrDefault(e => e.Id == item.Id);
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (expense is null)
        {
            RecurringExpenseStatus = "Recurring expense not found. Refresh and try again.";
            return;
        }

        _editingRecurringExpenseId = expense.Id;
        EnsureExpenseCategoryChoice(expense.Category);
        RecurringExpenseActionButtonText = "Save Expense";
        RecurringExpenseName = expense.Name;
        RecurringExpenseCategory = expense.Category;
        await RefreshExpenseCategoryChoicesAsync([expense.Category]);
        if (!IsCurrentVisit(navigationVersion))
            return;
        RecurringExpenseAmountText = expense.Amount.ToString(CultureInfo.InvariantCulture);
        RecurringExpenseDueDayText = expense.DueDayOfMonth?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        SelectedRecurringFrequency = FrequencyChoices.FirstOrDefault(choice => choice.Value == expense.Frequency)
            ?? FrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        RecurringExpenseStatus = $"Editing {expense.Name}.";
    }

    [RelayCommand]
    private void CancelRecurringExpenseEdit()
    {
        ResetRecurringExpenseForm();
        RecurringExpenseStatus = "Recurring expense edit cancelled.";
    }

    [RelayCommand]
    private async Task DeleteRecurringExpenseAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.DeleteRecurringExpenseAsync(item.Id);
                return $"{item.Title} deleted locally.";
            },
            status => RecurringExpenseStatus = status,
            () =>
            {
                if (_editingRecurringExpenseId == item.Id)
                    ResetRecurringExpenseForm();
            });
    }

    [RelayCommand]
    private async Task ArchiveRecurringExpenseAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.ArchiveRecurringExpenseAsync(item.Id);
                return $"{item.Title} archived locally.";
            },
            status => RecurringExpenseStatus = status);
    }

    [RelayCommand]
    private async Task ToggleRecurringExpenseActiveAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        var wasActive = item.IsActive;
        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.SetRecurringExpenseActiveAsync(item.Id, !wasActive);
                return $"{item.Title} {(wasActive ? "paused" : "resumed")} locally.";
            },
            status => RecurringExpenseStatus = status);
    }

    [RelayCommand]
    private async Task EditGoalAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (item is null) return;
        var goal = (await _planService.GetGoalsAsync()).FirstOrDefault(g => g.Id == item.Id);
        if (!IsCurrentVisit(navigationVersion))
            return;
        if (goal is null)
        {
            GoalStatus = "Goal not found. Refresh and try again.";
            return;
        }

        _editingGoalId = goal.Id;
        OnPropertyChanged(nameof(IsGoalEditing));
        _editingGoalStartDate = goal.StartDate;
        GoalActionButtonText = "Save Goal";
        GoalName = goal.Name;
        GoalTargetAmountText = goal.TargetAmount.ToString(CultureInfo.InvariantCulture);
        GoalManualSavedAmountText = goal.ManualSavedAmount.ToString(CultureInfo.InvariantCulture);
        GoalHasTargetDate = goal.TargetDate.HasValue;
        GoalTargetDate = ToDateTimeOffset(
            goal.TargetDate ?? DateOnly.FromDateTime(DateTime.Today).AddYears(1),
            DateTimeOffset.Now.Offset);
        GoalStatus = $"Editing {goal.Name}.";
    }

    [RelayCommand]
    private void CancelGoalEdit()
    {
        ResetGoalForm();
        GoalStatus = "Goal edit cancelled.";
    }

    [RelayCommand]
    private async Task ArchiveGoalAsync(PlanItemViewModel? item)
    {
        var navigationVersion = _navigationVersion;
        if (!IsCurrentVisit(navigationVersion) || item is null)
            return;

        await RunDomainMutationAsync(
            navigationVersion,
            async () =>
            {
                await _planService.ArchiveGoalAsync(item.Id);
                return $"{item.Title} archived locally.";
            },
            status => GoalStatus = status);
    }

    private void ResetLoanForm()
    {
        _editingLoanEmiId = null;
        LoanActionButtonText = "Add EMI";
        LoanName = string.Empty;
        LoanOutstandingText = "0";
        LoanEmiAmountText = "0";
        LoanRemainingMonthsText = "12";
        LoanDueDayText = "7";
        LoanInterestRateText = "0";
    }

    private void ResetSubscriptionForm()
    {
        _editingSubscriptionId = null;
        SubscriptionActionButtonText = "Add Subscription";
        SubscriptionName = string.Empty;
        SubscriptionCategory = "subscription";
        SubscriptionAmountText = "0";
        SubscriptionNextBillingDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        SubscriptionIsEssential = false;
        SelectedSubscriptionFrequency = FrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
    }

    private void ResetRecurringExpenseForm()
    {
        _editingRecurringExpenseId = null;
        RecurringExpenseActionButtonText = "Add Expense";
        RecurringExpenseName = string.Empty;
        RecurringExpenseCategory = "household";
        RecurringExpenseAmountText = "0";
        RecurringExpenseDueDayText = "1";
        SelectedRecurringFrequency = FrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
    }

    private void EnsureExpenseCategoryChoice(string category)
    {
        if (ExpenseCategoryChoices.Any(choice =>
                choice.Key.Equals(category, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        ExpenseCategoryChoices.Add(new TransactionCategoryChoice(
            category,
            $"{category} (existing)"));
    }

    private void ResetGoalForm()
    {
        _editingGoalId = null;
        OnPropertyChanged(nameof(IsGoalEditing));
        _editingGoalStartDate = null;
        GoalActionButtonText = "Add Goal";
        GoalName = string.Empty;
        GoalTargetAmountText = "0";
        GoalManualSavedAmountText = "0";
        GoalHasTargetDate = false;
        GoalTargetDate = DateTimeOffset.Now.AddYears(1);
    }

    [RelayCommand]
    private async Task RunScenarioAsync()
    {
        if (!_isActive)
            return;
        var navigationVersion = _navigationVersion;
        var readVersion = ++_readVersion;
        var ct = _navigationCancellation.Token;
        if (!TryParseInputs(out var validationError))
        {
            ScenarioStatus = validationError;
            return;
        }

        var months = Math.Clamp(ProjectionMonths, 1, 120);
        ProjectionMonths = months;
        ProjectionMonthsText = months.ToString(CultureInfo.InvariantCulture);

        var scenario = new WhatIfScenarioDto(
            Guid.NewGuid(),
            "Local what-if",
            MonthlyIncomeChange,
            MonthlyExpenseChange,
            OneTimeExpense,
            ExtraEmiPayment,
            ExtraSavings,
            months);

        try
        {
            await _readGate.WaitAsync(ct);
            try
            {
                if (!IsCurrentVisit(navigationVersion) || readVersion != _readVersion)
                    return;
                var (dashboard, projection) = await Task.Run(async () =>
                {
                    var summary = await _dashboardService.GetSummaryAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    var points = await _planService.RunProjectionAsync(scenario, ct);
                    return (summary, points);
                }, ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentVisit(navigationVersion) || readVersion != _readVersion)
                    return;
                ApplyScenario(dashboard, projection, months);
            }
            finally
            {
                _readGate.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            if (IsCurrentVisit(navigationVersion) && readVersion == _readVersion)
                ScenarioStatus = "The local scenario could not load. Try again.";
        }
    }

    private void ApplyScenario(DashboardSummaryDto dashboard, IReadOnlyList<ProjectionPointDto> projection, int months)
    {
        ProjectionPoints.Clear();
        if (!dashboard.IsCurrencyComplete)
        {
            ProjectionPoints.Add("Projection unavailable until manual exchange rates are complete.");
            ScenarioStatus = "Add the missing manual rates before running a scenario.";
            return;
        }

        foreach (var point in projection.Take(Math.Min(months, 12)))
            ProjectionPoints.Add($"Month {point.MonthNumber}: {CurrencyFormatter.Format(point.ProjectedNetWorth, dashboard.Currency)}");

        ScenarioStatus = "Scenario projection updated locally.";
    }

    [RelayCommand]
    private async Task ResetScenarioAsync()
    {
        if (!_isActive)
            return;
        MonthlyIncomeChange = 0m;
        MonthlyIncomeChangeText = "0";
        MonthlyExpenseChange = 0m;
        MonthlyExpenseChangeText = "0";
        OneTimeExpense = 0m;
        OneTimeExpenseText = "0";
        ExtraEmiPayment = 0m;
        ExtraEmiPaymentText = "0";
        ExtraSavings = 0m;
        ExtraSavingsText = "0";
        ProjectionMonths = 12;
        ProjectionMonthsText = "12";
        ScenarioStatus = "Base projection restored.";
        await LoadAsync();
    }

    private string ValidateLoan(out LoanEmiSetupDto loan)
    {
        loan = new LoanEmiSetupDto("", 0m, 0m, 0, 1, 0m);
        if (string.IsNullOrWhiteSpace(LoanName))
            return "Enter the loan or EMI name.";
        if (!TryParsePositiveDecimal(LoanOutstandingText, "outstanding amount", out var outstanding, out var error))
            return error;
        if (!TryParsePositiveDecimal(LoanEmiAmountText, "EMI amount", out var emi, out error))
            return error;
        if (!TryParsePositiveInt(LoanRemainingMonthsText, "remaining months", out var months, out error))
            return error;
        if (!TryParsePositiveInt(LoanDueDayText, "due day", out var dueDay, out error))
            return error;
        if (!TryParseDecimal(LoanInterestRateText, out var interestRate))
            return "Enter a valid interest rate.";

        loan = new LoanEmiSetupDto(
            LoanName.Trim(),
            outstanding,
            emi,
            months,
            Math.Clamp(dueDay, 1, 31),
            Math.Max(0m, interestRate));
        return string.Empty;
    }

    private string ValidateSubscription(out SubscriptionSetupDto subscription)
    {
        subscription = new SubscriptionSetupDto("", "", 0m, Frequency.Monthly, DateOnly.FromDateTime(DateTime.Today), false);
        if (string.IsNullOrWhiteSpace(SubscriptionName))
            return "Enter the subscription name.";
        if (!TryParsePositiveDecimal(SubscriptionAmountText, "subscription amount", out var amount, out var error))
            return error;
        if (!DateOnly.TryParse(SubscriptionNextBillingDateText, out var nextBillingDate))
            return "Enter the next billing date as yyyy-mm-dd.";

        subscription = new SubscriptionSetupDto(
            SubscriptionName.Trim(),
            string.IsNullOrWhiteSpace(SubscriptionCategory) ? "subscription" : SubscriptionCategory.Trim(),
            amount,
            SelectedSubscriptionFrequency?.Value ?? Frequency.Monthly,
            nextBillingDate,
            SubscriptionIsEssential);
        return string.Empty;
    }

    private string ValidateRecurringExpense(out RecurringExpenseSetupDto expense)
    {
        expense = new RecurringExpenseSetupDto("", "", 0m, Frequency.Monthly, null);
        if (string.IsNullOrWhiteSpace(RecurringExpenseName))
            return "Enter the recurring expense name.";
        if (!TryParsePositiveDecimal(RecurringExpenseAmountText, "recurring expense amount", out var amount, out var error))
            return error;

        int? dueDay = null;
        if (!string.IsNullOrWhiteSpace(RecurringExpenseDueDayText))
        {
            if (!TryParsePositiveInt(RecurringExpenseDueDayText, "due day", out var parsedDueDay, out error))
                return error;

            dueDay = Math.Clamp(parsedDueDay, 1, 31);
        }

        expense = new RecurringExpenseSetupDto(
            RecurringExpenseName.Trim(),
            string.IsNullOrWhiteSpace(RecurringExpenseCategory) ? "household" : RecurringExpenseCategory.Trim(),
            amount,
            SelectedRecurringFrequency?.Value ?? Frequency.Monthly,
            dueDay);
        return string.Empty;
    }

    private string ValidateGoal(out GoalSetupDto goal)
    {
        goal = new GoalSetupDto("", 0m, 0m, null);
        if (string.IsNullOrWhiteSpace(GoalName))
            return "Enter the goal name.";
        if (!TryParsePositiveDecimal(GoalTargetAmountText, "goal target", out var target, out var error))
            return error;
        if (!TryParseDecimal(GoalManualSavedAmountText, out var saved))
            return "Enter a valid manual amount.";
        if (saved < 0)
            return "Manual progress cannot be negative.";

        DateOnly? targetDate = GoalHasTargetDate
            ? DateOnly.FromDateTime(GoalTargetDate.DateTime)
            : null;
        var startDate = _editingGoalStartDate ?? DateOnly.FromDateTime(DateTime.Today);
        if (targetDate.HasValue && targetDate.Value < startDate)
            return "The target date cannot be before the goal start date.";

        goal = new GoalSetupDto(GoalName.Trim(), target, saved, targetDate);
        return string.Empty;
    }

    private static DateTimeOffset ToDateTimeOffset(DateOnly date, TimeSpan offset)
        => new(date.ToDateTime(TimeOnly.MinValue), offset);

    private bool TryParseInputs(out string validationError)
    {
        validationError = string.Empty;
        if (!TryParseDecimal(MonthlyIncomeChangeText, out var incomeChange))
        {
            validationError = "Enter a valid income change.";
            return false;
        }
        if (!TryParseDecimal(MonthlyExpenseChangeText, out var expenseChange))
        {
            validationError = "Enter a valid expense change.";
            return false;
        }
        if (!TryParseDecimal(OneTimeExpenseText, out var oneTimeExpense))
        {
            validationError = "Enter a valid one-time expense.";
            return false;
        }
        if (!TryParseDecimal(ExtraEmiPaymentText, out var extraEmi))
        {
            validationError = "Enter a valid extra EMI payment.";
            return false;
        }
        if (!TryParseDecimal(ExtraSavingsText, out var extraSavings))
        {
            validationError = "Enter a valid extra savings amount.";
            return false;
        }
        if (!int.TryParse(ProjectionMonthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months))
        {
            validationError = "Enter valid projection months.";
            return false;
        }

        MonthlyIncomeChange = incomeChange;
        MonthlyExpenseChange = expenseChange;
        OneTimeExpense = oneTimeExpense;
        ExtraEmiPayment = extraEmi;
        ExtraSavings = extraSavings;
        ProjectionMonths = months;
        return true;
    }

    private static bool TryParsePositiveDecimal(
        string value,
        string label,
        out decimal amount,
        out string error)
    {
        if (!TryParseDecimal(value, out amount))
        {
            error = $"Enter a valid {label}.";
            return false;
        }

        if (amount <= 0m)
        {
            error = $"Enter a {label} greater than zero.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryParsePositiveInt(
        string value,
        string label,
        out int number,
        out string error)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
        {
            error = $"Enter a valid {label}.";
            return false;
        }

        if (number <= 0)
        {
            error = $"Enter a {label} greater than zero.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryParseDecimal(string value, out decimal amount)
    {
        var normalized = value.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }

    private async Task LoadAsync()
    {
        if (!_isActive)
            return;
        var navigationVersion = _navigationVersion;
        var readVersion = ++_readVersion;
        var ct = _navigationCancellation.Token;
        try
        {
            await _readGate.WaitAsync(ct);
            try
            {
                if (!IsCurrentVisit(navigationVersion) || readVersion != _readVersion)
                    return;
                await LoadCurrentVisitAsync(navigationVersion, readVersion, ct);
            }
            finally
            {
                _readGate.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            if (IsCurrentVisit(navigationVersion) && readVersion == _readVersion)
                ScenarioStatus = "Plan could not load from local storage. Try again.";
        }
    }

    private async Task LoadCurrentVisitAsync(int navigationVersion, int readVersion, CancellationToken ct)
    {
        await RefreshExpenseCategoryChoicesAsync(
            string.IsNullOrWhiteSpace(RecurringExpenseCategory)
                ? []
                : [RecurringExpenseCategory], navigationVersion, ct);
        if (Agenda is not null)
            await Agenda.LoadAsync(ct);
        ct.ThrowIfCancellationRequested();

        var snapshot = await Task.Run(async () =>
        {
            var dashboard = await _dashboardService.GetSummaryAsync(ct);
            ct.ThrowIfCancellationRequested();
            var plan = await _planService.GetPlanSummaryAsync(ct);
            ct.ThrowIfCancellationRequested();
            var emis = await _planService.GetLoanEmisAsync(ct);
            ct.ThrowIfCancellationRequested();
            var subscriptions = await _planService.GetSubscriptionsAsync(ct);
            ct.ThrowIfCancellationRequested();
            var recurring = await _planService.GetRecurringExpensesAsync(ct);
            ct.ThrowIfCancellationRequested();
            var goals = await _planService.GetGoalsAsync(ct);
            ct.ThrowIfCancellationRequested();

            return new PlanSnapshot(dashboard, plan, emis, subscriptions, recurring, goals);
        }, ct);
        ct.ThrowIfCancellationRequested();
        if (!IsCurrentVisit(navigationVersion) || readVersion != _readVersion)
            return;

        var dashboard = snapshot.Dashboard;
        var plan = snapshot.Plan;
        var emis = snapshot.Emis;
        var subscriptions = snapshot.Subscriptions;
        var recurring = snapshot.RecurringExpenses;
        var goals = snapshot.Goals;
        await RefreshExpenseCategoryChoicesAsync(
            recurring.Select(item => item.Category)
                .Append(RecurringExpenseCategory)
                .Where(category => !string.IsNullOrWhiteSpace(category)), navigationVersion, ct);
        if (!IsCurrentVisit(navigationVersion) || readVersion != _readVersion)
            return;

        MapCurrentRateSummary(plan, dashboard.Currency);
        GuidanceText = _literacy.GetInlineGuidance("projection");

        EmiItems.Clear();
        foreach (var item in emis)
        {
            EmiItems.Add(new PlanItemViewModel(
                item.Id,
                item.Name,
                $"{ScheduleState(item.IsActive, item.NextDueDate)} · {item.RemainingMonths} months · due day {item.DueDayOfMonth}",
                $"{CurrencyFormatter.Format(item.EmiAmount, item.Currency)}/mo",
                EditLoanEmiCommand,
                ToggleLoanEmiActiveCommand,
                ArchiveLoanEmiCommand,
                DeleteLoanEmiCommand,
                item.IsActive));
        }

        SubscriptionItems.Clear();
        foreach (var item in subscriptions)
        {
            SubscriptionItems.Add(new PlanItemViewModel(
                item.Id,
                item.Name,
                $"{ScheduleState(item.IsActive, item.NextOccurrenceDate)} · {item.Category}",
                $"{CurrencyFormatter.Format(item.Amount, item.Currency)} {item.BillingFrequency}",
                EditSubscriptionCommand,
                ToggleSubscriptionActiveCommand,
                ArchiveSubscriptionCommand,
                DeleteSubscriptionCommand,
                item.IsActive));
        }

        RecurringExpenseItems.Clear();
        foreach (var item in recurring)
        {
            RecurringExpenseItems.Add(new PlanItemViewModel(
                item.Id,
                item.Name,
                item.DueDayOfMonth is null
                    ? $"{ScheduleState(item.IsActive, item.NextOccurrenceDate)} · {GetExpenseCategoryDisplayName(item.Category)} · {item.Frequency}"
                    : $"{ScheduleState(item.IsActive, item.NextOccurrenceDate)} · {GetExpenseCategoryDisplayName(item.Category)} · {item.Frequency} · due day {item.DueDayOfMonth}",
                CurrencyFormatter.Format(item.Amount, item.Currency),
                EditRecurringExpenseCommand,
                ToggleRecurringExpenseActiveCommand,
                ArchiveRecurringExpenseCommand,
                DeleteRecurringExpenseCommand,
                item.IsActive));
        }

        GoalItems.Clear();
        foreach (var item in goals)
        {
            GoalItems.Add(new PlanItemViewModel(
                item.Id,
                item.Name,
                $"{CurrencyFormatter.Format(item.SavedAmount, item.Currency)} saved · {item.CompletionPercentage:P0}",
                CurrencyFormatter.Format(item.TargetAmount, item.Currency),
                EditGoalCommand,
                ArchiveGoalCommand,
                null));
        }

        ProjectionPoints.Clear();
        if (!plan.IsCurrencyComplete)
        {
            ProjectionPoints.Add("Projection unavailable until manual exchange rates are complete.");
        }
        else
        {
            foreach (var point in plan.Projection.Take(6))
                ProjectionPoints.Add($"Month {point.MonthNumber}: {CurrencyFormatter.Format(point.ProjectedNetWorth, dashboard.Currency)}");
        }
    }

    private async Task RefreshExpenseCategoryChoicesAsync(
        IEnumerable<string> preserveCanonicalKeys,
        int? navigationVersion = null,
        CancellationToken ct = default)
    {
        var version = navigationVersion ?? _navigationVersion;
        var choices = await TransactionCategoryChoiceLoader.LoadAsync(
            _categoryPresentation,
            TransactionType.Expense,
            preserveCanonicalKeys,
            RecurringExpenseCategoryPolicy.SupportedKeys,
            ct: ct);
        if (!IsCurrentVisit(version))
            return;
        ExpenseCategoryChoices.Clear();
        foreach (var choice in choices)
            ExpenseCategoryChoices.Add(choice);
    }

    private string GetExpenseCategoryDisplayName(string canonicalKey)
        => ExpenseCategoryChoices.FirstOrDefault(choice => choice.Key.Equals(
            canonicalKey,
            StringComparison.Ordinal))?.Label ??
           CategoryThemeConfig.GetTheme(canonicalKey).DisplayName;

    /// <summary>
    /// Runs a Plan domain mutation and surfaces domain validation/state errors to the section status instead of escaping UI commands.
    /// </summary>
    private async Task RunDomainMutationAsync(
        int navigationVersion,
        Func<Task<string>> mutation,
        Action<string> setStatus,
        Action? resetForm = null,
        bool refreshNotifications = false)
    {
        string statusMessage;
        try
        {
            statusMessage = await mutation();
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            if (IsCurrentVisit(navigationVersion))
                setStatus(exception.Message);
            return;
        }

        if (!IsCurrentVisit(navigationVersion))
        {
            if (refreshNotifications)
                await RefreshLocalNotificationsAsync();
            return;
        }

        setStatus(statusMessage);
        if (refreshNotifications)
            await RefreshLocalNotificationsAsync(message =>
            {
                if (IsCurrentVisit(navigationVersion))
                    setStatus(message);
            });
        if (!IsCurrentVisit(navigationVersion))
            return;
        resetForm?.Invoke();
        await LoadAsync();
    }

    private async Task RefreshLocalNotificationsAsync(Action<string>? setStatusOnFailure = null)
    {
        if (_localNotificationCoordinator is null)
            return;

        try
        {
            await _localNotificationCoordinator.RefreshAsync();
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            if (setStatusOnFailure is not null && exception is not OperationCanceledException)
                setStatusOnFailure($"Saved locally, but reminder scheduling failed: {exception.Message}");
        }
    }

    private static string ScheduleState(bool isActive, DateOnly? nextOccurrence)
        => $"{(isActive ? "Active" : "Paused")} · {(nextOccurrence is null ? "no future run" : $"next {nextOccurrence:dd MMM yyyy}")}";
}

public sealed partial class PlanItemViewModel : ObservableObject
{
    public Guid Id { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string Amount { get; }
    public IAsyncRelayCommand<PlanItemViewModel?> EditCommand { get; }
    public IAsyncRelayCommand<PlanItemViewModel?>? ToggleActiveCommand { get; }
    public IAsyncRelayCommand<PlanItemViewModel?> ArchiveCommand { get; }
    private IAsyncRelayCommand<PlanItemViewModel?>? DeleteCommand { get; }
    public bool IsActive { get; }
    public bool CanPause => ToggleActiveCommand is not null && IsActive;
    public bool CanResume => ToggleActiveCommand is not null && !IsActive;
    public bool CanDelete => DeleteCommand is not null;

    private bool _isDeleteConfirmationVisible;
    private object _deleteConfirmationIntent = new();

    public bool IsDeleteConfirmationVisible
    {
        get => _isDeleteConfirmationVisible;
        set => SetProperty(ref _isDeleteConfirmationVisible, value);
    }

    public PlanItemViewModel(
        Guid id,
        string title,
        string subtitle,
        string amount,
        IAsyncRelayCommand<PlanItemViewModel?> editCommand,
        IAsyncRelayCommand<PlanItemViewModel?> archiveCommand,
        IAsyncRelayCommand<PlanItemViewModel?>? deleteCommand)
        : this(id, title, subtitle, amount, editCommand, null, archiveCommand, deleteCommand, true)
    {
    }

    public PlanItemViewModel(
        Guid id,
        string title,
        string subtitle,
        string amount,
        IAsyncRelayCommand<PlanItemViewModel?> editCommand,
        IAsyncRelayCommand<PlanItemViewModel?>? toggleActiveCommand,
        IAsyncRelayCommand<PlanItemViewModel?> archiveCommand,
        IAsyncRelayCommand<PlanItemViewModel?>? deleteCommand,
        bool isActive)
    {
        Id = id;
        Title = title;
        Subtitle = subtitle;
        Amount = amount;
        EditCommand = editCommand;
        ToggleActiveCommand = toggleActiveCommand;
        ArchiveCommand = archiveCommand;
        DeleteCommand = deleteCommand;
        IsActive = isActive;
    }

    [RelayCommand]
    private void RequestDelete()
    {
        if (CanDelete)
        {
            _deleteConfirmationIntent = new object();
            IsDeleteConfirmationVisible = true;
        }
    }

    [RelayCommand]
    private void CancelDelete()
    {
        _deleteConfirmationIntent = new object();
        IsDeleteConfirmationVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        var confirmationIntent = _deleteConfirmationIntent;
        try
        {
            if (DeleteCommand is not null)
                await DeleteCommand.ExecuteAsync(this);
        }
        finally
        {
            ClearDeleteConfirmation(confirmationIntent);
        }
    }

    private void ClearDeleteConfirmation(object confirmationIntent)
    {
        if (!ReferenceEquals(_deleteConfirmationIntent, confirmationIntent) || !_isDeleteConfirmationVisible)
            return;
        OnPropertyChanging(nameof(IsDeleteConfirmationVisible));
        // A same-value Request can create a newer intent inside PropertyChanging.
        if (!ReferenceEquals(_deleteConfirmationIntent, confirmationIntent) || !_isDeleteConfirmationVisible)
            return;
        _isDeleteConfirmationVisible = false;
        OnPropertyChanged(nameof(IsDeleteConfirmationVisible));
    }
}

file sealed record PlanSnapshot(
    DashboardSummaryDto Dashboard,
    PlanSummaryDto Plan,
    IReadOnlyList<LoanEmiDto> Emis,
    IReadOnlyList<SubscriptionDto> Subscriptions,
    IReadOnlyList<RecurringExpenseDto> RecurringExpenses,
    IReadOnlyList<GoalProgressDto> Goals);
