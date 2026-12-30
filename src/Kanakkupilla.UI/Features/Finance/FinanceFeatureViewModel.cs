using Innvt.Framework.Avalonia.Presentation;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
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
using Kanakkupilla.Domain.Services;

using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class FinanceFeatureViewModel : ViewModelBase
{
    private LiveExchangeRateVisitBinding? _rateVisit;
    private readonly ILiveExchangeRateSession? _liveRates;
    private readonly string _featureId;
    private readonly IPhaseOneSetupService _setup;
    private readonly IPhaseOnePlanService _plan;
    private readonly IWorkbookSetupService _workbookSetup;
    private readonly IAppWorkLifetime _work;
    private readonly ILocalNotificationCoordinator? _localNotificationCoordinator;
    private readonly Action<string>? _openFeature;
    private readonly IAccountService? _accountService;
    private readonly IBalanceSheetService? _balanceSheetService;
    private readonly IRecurringContributionService? _contributionService;
    private readonly ISubscriptionRenewalService? _subscriptionRenewalService;
    private readonly ILoanEmiServicingService? _loanEmiServicingService;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private Dictionary<Guid, IncomeSourceDto> _incomeSources = new();
    private Dictionary<Guid, LoanEmiDto> _loanEmis = new();
    private Dictionary<Guid, SubscriptionDto> _subscriptions = new();
    private Dictionary<Guid, RecurringExpenseDto> _recurringExpenses = new();
    private Dictionary<Guid, RecurringInvestmentDto> _recurringInvestments = new();
    private Dictionary<Guid, RecurringSavingDto> _recurringSavings = new();
    private FormRecoverySession<FinanceFormRawInput>? _rawRecovery;
    private readonly List<MutationContext> _originalMutations = new();

    // Source memory only. No conditional store or close/update admission is configured here.
    public FormRecoverySnapshot<FinanceFormRawInput>? CurrentRawRecovery => LegacyRecoveryDiagnostic(_isActive ? _rawRecovery?.Current : null);
    public Task? LastOriginalMutationTask => LegacyRecoveryDiagnostic(_originalMutations.LastOrDefault()?.OriginalTask);
    public Task? LastOriginalUiBodyTask => LegacyRecoveryDiagnostic(_originalMutations.LastOrDefault()?.OriginalUiBodyTask);
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<FinanceFormRawInput>.OriginalWork? LastOriginalActionCustody { get; private set; }
    internal bool HasDraftRecoveryAdapter => _draftRecovery is not null;
    public object? LastOriginalParsedRequest => LegacyRecoveryDiagnostic(_originalMutations.LastOrDefault()?.ParsedRequest);
    public FormRecoverySession<FinanceFormRawInput>.OriginalAction? LastOriginalMutationAction
        => LegacyRecoveryDiagnostic(_originalMutations.LastOrDefault()?.RecoveryAction);

    public FinanceFormRawInput CaptureRawRecoveryInput()
        => new(new FinanceMainRawInput(
            _featureId,
            _editingItemId,
            _editingCurrency,
            _editingIncomeFrequency,
            _editingOwnerId,
            _editingAccountId,
            _editingSourceAccountId,
            _editingExpectedDayOfMonth,
            _editingStartDate,
            _editingEndDate,
            _editingItemId is Guid loanId && _loanEmis.TryGetValue(loanId, out var loan) ? loan.RemainingMonths : null,
            NameText,
            CategoryText,
            AmountText,
            GrossAmountText,
            TaxWithheldAmountText,
            EveryNMonthsText,
            InstrumentNameText,
            ExpectedReturnText,
            DueDayText,
            OutstandingAmountText,
            RemainingMonthsText,
            AnnualInterestRateText,
            PriceChangeReasonText,
            SelectedIncomeFrequency?.Value,
            SelectedScheduleFrequency?.Value,
            SelectedAccount?.Id,
            SelectedAccount?.Currency,
            SelectedSourceAccount?.Id,
            SelectedInvestmentInstrument?.Value,
            SelectedSavingInstrument?.Value,
            SelectedGoal?.Id,
            SelectedAsset?.Id,
            IsEditing,
            IsEssential,
            IsAutoRenewing,
            HasTrial,
            HasEndDate,
            StartDate,
            EndDate,
            NextBillingDate,
            TrialEndDate,
            PriceChangeEffectiveDate), Rows.Select(row => row.CaptureRawRecoveryInput()).ToArray());

    // Explicit inert capture; no durable checkpoint or automatic draft persistence.
    public FormRecoverySnapshot<FinanceFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        if (!_isActive) throw new InvalidOperationException("The financial editor visit is inactive.");
        var navigation = _navigationVersion;
        var cancellation = _visitCancellation.Token;
        var raw = CaptureRawRecoveryInput();
        if (!TryAcceptRawRecoveryInput(navigation, cancellation, raw, out var session))
            throw new InvalidOperationException("The original financial editor input is no longer current.");
        return session.Current;
    }

    private bool TryAcceptRawRecoveryInput(long navigation, CancellationToken cancellation,
        FinanceFormRawInput raw, [NotNullWhen(true)] out FormRecoverySession<FinanceFormRawInput>? session)
    {
        session = null;
        if (!_isActive || navigation != _navigationVersion || cancellation.IsCancellationRequested ||
            cancellation != _visitCancellation.Token) return false;
        var expected = _rawRecovery;
        if (expected is not null)
        {
            if (UsesOwnedRecovery) expected.AcceptOwnedInput(raw);
            else expected.AcceptInput(raw);
            session = expected;
            return true;
        }

        // The factory may navigate, publish another session or edit visible fields/rows.
        // Restored raw is separate from the actual visible baseline around that callback.
        var visibleBefore = CaptureRawRecoveryInput();
        var store = CreateDraftStore();
        if (!_isActive || navigation != _navigationVersion || cancellation.IsCancellationRequested ||
            cancellation != _visitCancellation.Token || !ReferenceEquals(_rawRecovery, expected) ||
            !SameVisibleFinanceInput(visibleBefore, CaptureRawRecoveryInput())) return false;

        session = _recoveryRetentionScope is null ? new(this, raw, store) :
            new(this, raw, store, long.MaxValue, new FormRecoveryRetentionPolicy(3, 1),
                _recoveryRetentionScope, _formRecoveryStores!, _recoveryHistoryUseIdentity!); // Legacy construction has no external callbacks.
        _rawRecovery = session;
        return true;
    }

    private static bool SameVisibleFinanceInput(FinanceFormRawInput left, FinanceFormRawInput right)
    {
        var first = left.Main;
        var second = right.Main;
        if (first != second || !left.Rows.SequenceEqual(right.Rows) ||
            !first.StartDate.EqualsExact(second.StartDate) || !first.EndDate.EqualsExact(second.EndDate) ||
            !first.NextBillingDate.EqualsExact(second.NextBillingDate) || !first.TrialEndDate.EqualsExact(second.TrialEndDate) ||
            !first.PriceChangeEffectiveDate.EqualsExact(second.PriceChangeEffectiveDate)) return false;
        for (var index = 0; index < left.Rows.Count; index++)
            if (!left.Rows[index].LoanActionDate.EqualsExact(right.Rows[index].LoanActionDate)) return false;
        return true;
    }

    private Guid? _editingItemId;
    private Currency _editingCurrency = Currency.INR;
    private Frequency _editingIncomeFrequency = Frequency.Monthly;
    private Guid? _editingOwnerId;
    private Guid? _editingAccountId;
    private Guid? _editingSourceAccountId;
    private int? _editingExpectedDayOfMonth;
    private DateOnly? _editingStartDate;
    private DateOnly? _editingEndDate;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private CancellationTokenSource _visitCancellation = new();
    private long _navigationVersion;
    private long _loadVersion;
    private long _categoryRequestVersion;
    private bool _isActive = true;

    private bool _isBusy;

    public override string Title => UiFeatureCatalog.Get(_featureId).Label;

    public string Description => UiFeatureCatalog.Get(_featureId).Description;

    public bool IsAddFormVisible => _featureId != FeatureIds.AccountFunding;

    public bool IsIncome => _featureId == FeatureIds.Income;

    public bool IsEmi => _featureId == FeatureIds.Emis;

    public bool IsSubscription => _featureId == FeatureIds.Subscriptions;

    public bool IsRecurringExpense => _featureId == FeatureIds.RecurringExpenses;

    public bool IsRecurringInvestment => _featureId == FeatureIds.RecurringInvestments;

    public bool IsRecurringSaving => _featureId == FeatureIds.RecurringSavings;

    public bool IsContributionPlan => IsRecurringInvestment || IsRecurringSaving;

    public string AccountLabel => IsRecurringSaving
        ? "Destination account"
        : IsRecurringInvestment
            ? "Funding account"
            : "Account";

    public string AmountLabel => IsIncome ? "Net amount credited" : "Amount";

    public bool IsRecurrenceIntervalVisible => IsContributionPlan ||
        (IsIncome && IsMonthlyIncomeCadence) ||
        ((IsSubscription || IsRecurringExpense) && IsMonthlyScheduleCadence);

    public bool IsScheduleFrequencyVisible => IsSubscription || IsRecurringExpense;

    public bool IsDueDayVisible => IsEmi || (IsRecurringExpense && IsMonthlyScheduleCadence);

    public bool IsNextBillingDateVisible => IsSubscription;

    public bool IsScheduleDateRangeVisible => IsIncome || IsEmi || IsSubscription ||
        IsRecurringExpense || IsContributionPlan;

    public bool IsLoanDetailsVisible => IsEmi;

    public bool IsEssentialVisible => IsSubscription;

    public bool IsSubscriptionLifecycleVisible => IsSubscription;

    public bool IsSubscriptionPriceChangeVisible => IsSubscription && IsEditing;

    private bool IsMonthlyIncomeCadence => SelectedIncomeFrequency?.Value is
        Frequency.Monthly or Frequency.Quarterly or Frequency.HalfYearly or Frequency.Yearly;

    private bool IsMonthlyScheduleCadence => SelectedScheduleFrequency?.Value is
        Frequency.Monthly or Frequency.Quarterly or Frequency.HalfYearly or Frequency.Yearly;

    private string _nameText = string.Empty;

    private string _categoryText = string.Empty;

    private string _amountText = "0";

    private string _grossAmountText = string.Empty;

    private string _taxWithheldAmountText = string.Empty;

    private FrequencyChoice? _selectedIncomeFrequency;

    private FrequencyChoice? _selectedScheduleFrequency;

    private string _everyNMonthsText = "1";

    private string _status = "Ready.";

    private string _formTitle = "Add local item";

    private string _actionButtonText = "Save locally";

    private bool _isEditing;

    private AccountChoice? _selectedAccount;

    private AccountChoice? _selectedSourceAccount;

    private string _instrumentNameText = string.Empty;

    private string _expectedReturnText = string.Empty;

    private string _dueDayText = "1";

    private string _outstandingAmountText = "0";

    private string _remainingMonthsText = "12";

    private string _annualInterestRateText = "0";

    private bool _isEssential;

    private bool _isAutoRenewing = true;

    private bool _hasTrial;

    private DateTimeOffset _trialEndDate;

    private DateTimeOffset _priceChangeEffectiveDate;

    private string _priceChangeReasonText = string.Empty;

    private DateTimeOffset _startDate;

    private bool _hasEndDate;

    private DateTimeOffset _endDate;

    private DateTimeOffset _nextBillingDate;

    private InvestmentInstrumentChoice? _selectedInvestmentInstrument;

    private SavingInstrumentChoice? _selectedSavingInstrument;

    private PlanLinkChoice? _selectedGoal;

    private PlanLinkChoice? _selectedAsset;

    private bool _isCurrencyWarningVisible;

    private string _currencyWarningText = string.Empty;

    private string _exchangeRateProvenanceText = string.Empty;

    public ObservableCollection<FeatureRowViewModel> Rows { get; private set; } = new();
    public ObservableCollection<AccountChoice> AccountChoices { get; private set; } = new();
    public ObservableCollection<AccountChoice> SourceAccountChoices { get; private set; } = new();
    public ObservableCollection<TransactionCategoryChoice> ExpenseCategoryChoices { get; private set; } = new();
    public ObservableCollection<PlanLinkChoice> GoalChoices { get; private set; } = new();
    public ObservableCollection<PlanLinkChoice> AssetChoices { get; private set; } = new();
    public IReadOnlyList<InvestmentInstrumentChoice> InvestmentInstrumentChoices { get; } =
        Enum.GetValues<InvestmentInstrumentType>()
            .Select(value => new InvestmentInstrumentChoice(value, FormatEnumLabel(value.ToString())))
            .ToList();
    public IReadOnlyList<SavingInstrumentChoice> SavingInstrumentChoices { get; } =
        Enum.GetValues<SavingInstrumentType>()
            .Select(value => new SavingInstrumentChoice(value, FormatEnumLabel(value.ToString())))
            .ToList();
    public IReadOnlyList<FrequencyChoice> IncomeFrequencyChoices { get; } =
    [
        new(Frequency.OneTime, "One-time"),
        new(Frequency.Daily, "Daily"),
        new(Frequency.Weekly, "Weekly"),
        new(Frequency.Biweekly, "Every two weeks"),
        new(Frequency.Monthly, "Monthly"),
        new(Frequency.Quarterly, "Quarterly"),
        new(Frequency.HalfYearly, "Half-yearly"),
        new(Frequency.Yearly, "Yearly"),
    ];
    public IReadOnlyList<FrequencyChoice> ScheduleFrequencyChoices { get; } =
    [
        new(Frequency.Daily, "Daily"),
        new(Frequency.Weekly, "Weekly"),
        new(Frequency.Biweekly, "Every two weeks"),
        new(Frequency.Monthly, "Monthly"),
        new(Frequency.Quarterly, "Quarterly"),
        new(Frequency.HalfYearly, "Half-yearly"),
        new(Frequency.Yearly, "Yearly"),
    ];

    public FinanceFeatureViewModel(
        string featureId,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneSetupService setup,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOnePlanService plan,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IWorkbookSetupService workbookSetup,
        IAppWorkLifetime work,
        ILocalNotificationCoordinator? localNotificationCoordinator = null,
        Action<string>? openFeature = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService? accountService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBalanceSheetService? balanceSheetService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IRecurringContributionService? contributionService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ISubscriptionRenewalService? subscriptionRenewalService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ILoanEmiServicingService? loanEmiServicingService = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null,
        ILiveExchangeRateSession? liveRates = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        IAppLockState? recoveryLockState = null,
        [FromKeyedServices(FormRecoveryKind.Finance)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
    {
        _formRecoveryStores = formRecoveryStores;
        _recoveryRetentionScope = recoveryRetentionScope;
        if (recoveryRetentionScope is not null)
        {
            if (recoveryRetentionScope.MaximumUnresolvedFrames != 3 || recoveryRetentionScope.MaximumAcknowledgedHistory != 1 ||
                formRecoveryStores is null || work is null)
                throw new ArgumentException("The original C3/H1 recovery family and work owner are required.", nameof(recoveryRetentionScope));
            _recoveryHistoryUseIdentity = recoveryRetentionScope.CreateHistoryUseIdentity(formRecoveryStores);
        }

        _formRecoveryLock = recoveryLockState;
        _featureId = featureId;
        _setup = setup;
        _plan = plan;
        _workbookSetup = workbookSetup;
        _work = work ?? throw new ArgumentNullException(nameof(work));
        _localNotificationCoordinator = localNotificationCoordinator;
        _openFeature = openFeature;
        _accountService = accountService;
        _balanceSheetService = balanceSheetService;
        _contributionService = contributionService;
        _subscriptionRenewalService = subscriptionRenewalService;
        _loanEmiServicingService = loanEmiServicingService;
        _categoryPresentation = categoryPresentation;
        _liveRates = liveRates;
        foreach (var choice in TransactionCategoryChoiceLoader.CreateDefaults(
                     TransactionType.Expense,
                     RecurringExpenseCategoryPolicy.SupportedKeys))
        {
            ExpenseCategoryChoices.Add(choice);
        }
        var today = DateTime.Today;
        StartDate = new DateTimeOffset(today);
        EndDate = StartDate.AddYears(1);
        NextBillingDate = StartDate.AddMonths(1);
        TrialEndDate = StartDate.AddDays(14);
        PriceChangeEffectiveDate = StartDate;
        CategoryText = DefaultCategory(featureId);
        SelectedIncomeFrequency = IncomeFrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        SelectedScheduleFrequency = ScheduleFrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        SelectedInvestmentInstrument = InvestmentInstrumentChoices.First(choice => choice.Value == InvestmentInstrumentType.Other);
        SelectedSavingInstrument = SavingInstrumentChoices.First(choice => choice.Value == SavingInstrumentType.SavingsAccount);
    }

    partial void OnSelectedIncomeFrequencyChanged(FrequencyChoice? value)
    {
        var owner = CapturePublicationOwner();
        var staged = ConsumeStagedFormHook(nameof(SelectedIncomeFrequency), value);
        var interval = !staged && value is not null
            ? PhaseOneFinanceCalculator.ToEveryNMonths(value.Value).ToString(CultureInfo.InvariantCulture) : _everyNMonthsText;
        bool Current() => SamePublicationOwner(owner) && ReferenceEquals(_selectedIncomeFrequency, value) && _everyNMonthsText == interval;
        if (!SamePublicationOwner(owner) || !ReferenceEquals(_selectedIncomeFrequency, value)) return;
        if (!staged && value is not null) EveryNMonthsText = interval;
        if (!Current()) return; OnPropertyChanged(nameof(IsRecurrenceIntervalVisible));
    }

    partial void OnSelectedScheduleFrequencyChanged(FrequencyChoice? value)
    {
        var owner = CapturePublicationOwner();
        var staged = ConsumeStagedFormHook(nameof(SelectedScheduleFrequency), value);
        var interval = !staged && value is not null
            ? PhaseOneFinanceCalculator.ToEveryNMonths(value.Value).ToString(CultureInfo.InvariantCulture) : _everyNMonthsText;
        bool Current() => SamePublicationOwner(owner) && ReferenceEquals(_selectedScheduleFrequency, value) && _everyNMonthsText == interval;
        if (!SamePublicationOwner(owner) || !ReferenceEquals(_selectedScheduleFrequency, value)) return;
        if (!staged && value is not null) EveryNMonthsText = interval;
        if (!Current()) return; OnPropertyChanged(nameof(IsRecurrenceIntervalVisible));
        if (!Current()) return; OnPropertyChanged(nameof(IsDueDayVisible));
    }

    partial void OnSelectedAccountChanged(AccountChoice? value)
    {
        if (ConsumeStagedFormHook(nameof(SelectedAccount), value) || !IsRecurringSaving || value is null) return;
        var owner = CapturePublicationOwner();
        RefreshSourceAccountChoices(SelectedSourceAccount?.Id ?? _editingSourceAccountId, owner);
    }

    partial void OnIsEditingChanged(bool value)
        => OnPropertyChanged(nameof(IsSubscriptionPriceChangeVisible));

    public override Task OnNavigatedToAsync()
    {
        var repeatedActiveEntry = _hasEnteredFinanceVisit && _isActive;
        Action? clearRetired = null;
        if (repeatedActiveEntry)
        {
            var rows = Rows; var accounts = AccountChoices; var sources = SourceAccountChoices;
            var categories = ExpenseCategoryChoices; var goals = GoalChoices; var assets = AssetChoices;
            Rows = new(); AccountChoices = new(); SourceAccountChoices = new(); ExpenseCategoryChoices = new(); GoalChoices = new(); AssetChoices = new();
            _incomeSources = new(); _loanEmis = new(); _subscriptions = new(); _recurringExpenses = new(); _recurringInvestments = new(); _recurringSavings = new();
            RetireFinanceFormBacking();
            clearRetired = () => { rows.Clear(); accounts.Clear(); sources.Clear(); categories.Clear(); goals.Clear(); assets.Clear(); };
        }
        var ordinal = ++_navigationVersion; _loadVersion++; _categoryRequestVersion++;
        _isActive = false; _publicationFrame = null; _formIntent = new FormIntent();
        var adapter = _draftRecovery; var session = _rawRecovery; var binding = _rateVisit; var cancellation = _visitCancellation;
        _draftRecovery = null; _rawRecovery = null; _rateVisit = null; _originalMutations.Clear();
        var nextCancellation = new CancellationTokenSource(); _visitCancellation = nextCancellation;
        var cleanup = new PresentationCleanup();
        RetireDraftCommands(adapter, session, ordinal, cleanup);
        if (binding is not null) cleanup.Attempt(binding.Dispose);
        cleanup.Attempt(cancellation.Cancel); cleanup.Attempt(cancellation.Dispose);
        if (clearRetired is not null) cleanup.Attempt(clearRetired);
        if (repeatedActiveEntry && ordinal == _navigationVersion) cleanup.Attempt(() => NotifyRetiredFinance(ordinal));
        if (cleanup.FailureCount != 0)
        {
            if (ordinal == _navigationVersion && ReferenceEquals(_visitCancellation, nextCancellation))
            { _visitCancellation = new CancellationTokenSource(); cleanup.Attempt(nextCancellation.Cancel); cleanup.Attempt(nextCancellation.Dispose); }
            cleanup.ThrowIfFailed();
        }
        if (ordinal != _navigationVersion) return Task.CompletedTask;
        _isActive = true; _hasEnteredFinanceVisit = true;
        var owner = CapturePublicationOwner();
        var originalBinding = new LiveExchangeRateVisitBinding(_liveRates,
            () => IsCurrentVisit(ordinal) ? LoadAsync(preserveDraft: true) : Task.CompletedTask,
            producer =>
            {
                var actual = _work.RunAsync(_ => IsCurrentVisit(ordinal) ? producer() : Task.CompletedTask);
                if (IsCurrentVisit(ordinal)) LastOriginalRateLoadTask = actual;
                return actual;
            });
        _rateVisit = originalBinding; originalBinding.Attach();
        if (!IsCurrentPublicationOwner(owner) || !ReferenceEquals(_rateVisit, originalBinding))
        { originalBinding.Dispose(); return Task.CompletedTask; }
        AddCommand.NotifyCanExecuteChanged();
        if (!IsCurrentPublicationOwner(owner)) return Task.CompletedTask;
        return LoadAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        var ordinal = ++_navigationVersion; _loadVersion++; _categoryRequestVersion++;
        _isActive = false; _publicationFrame = null; _formIntent = new FormIntent();
        var adapter = _draftRecovery; var session = _rawRecovery; var binding = _rateVisit; var cancellation = _visitCancellation;
        _draftRecovery = null; _rawRecovery = null; _rateVisit = null; _originalMutations.Clear();
        _visitCancellation = new CancellationTokenSource(); // Inactive current owner never exposes the disposed old source.
        var oldRows = Rows; var oldAccounts = AccountChoices; var oldSources = SourceAccountChoices;
        var oldCategories = ExpenseCategoryChoices; var oldGoals = GoalChoices; var oldAssets = AssetChoices;
        Rows = new(); AccountChoices = new(); SourceAccountChoices = new(); ExpenseCategoryChoices = new(); GoalChoices = new(); AssetChoices = new();
        _incomeSources = new(); _loanEmis = new(); _subscriptions = new(); _recurringExpenses = new(); _recurringInvestments = new(); _recurringSavings = new();
        RetireFinanceFormBacking(); // The complete privacy cut precedes every external callback.
        var cleanup = new PresentationCleanup();
        RetireDraftCommands(adapter, session, ordinal, cleanup);
        if (binding is not null) cleanup.Attempt(binding.Dispose);
        cleanup.Attempt(cancellation.Cancel); cleanup.Attempt(cancellation.Dispose);
        cleanup.Attempt(oldRows.Clear); cleanup.Attempt(oldAccounts.Clear); cleanup.Attempt(oldSources.Clear);
        cleanup.Attempt(oldCategories.Clear); cleanup.Attempt(oldGoals.Clear); cleanup.Attempt(oldAssets.Clear);
        if (ordinal == _navigationVersion) cleanup.Attempt(() => NotifyRetiredFinance(ordinal));
        cleanup.ThrowIfFailed(); return Task.CompletedTask;
    }

    private bool IsCurrentVisit(long visit) => !_work.IsClosing && _isActive && visit == _navigationVersion;
    private bool IsCurrentLoad(long visit, long request)
        => IsCurrentVisit(visit) && request == _loadVersion;

    private sealed class MutationContext(long visit, CancellationToken cancellation, FinanceFormRawInput rawInput)
    {
        public long Visit { get; } = visit;
        internal FinanceEntry Entry = null!;
        internal PublicationOwner Publication = null!;
        internal object DomainReceiver = null!;
        internal FormRecoveryActions<FinanceFormRawInput>.OriginalWork? Custody;
        internal FormRecoverySession<FinanceFormRawInput>.ReturnFacts? ReturnFacts;
        internal Task? NotificationTask, RequestedReloadTask;
        internal bool DomainInvocationEntered, DomainReturnObserved, ResetStaged, AutomaticIntentAttempted, GateReleaseAttempted;
        internal OriginalUiActionDecision? CoreDecision;

        public CancellationToken Cancellation { get; } = cancellation;
        public FinanceFormRawInput RawInput { get; } = rawInput;
        public bool ReloadRequested { get; set; }
        public object? ParsedRequest { get; set; }
        public Task? EnteredMutationTask { get; set; }
        public Task? EnteredDomainTask { get; set; }
        public object? DomainReturnedValue { get; set; }
        public Task? OriginalTask { get; set; }
        public Task? OriginalUiBodyTask { get; set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        public Exception? OriginalFailure { get; set; }
        public Exception? PublicationFailure { get; set; }
        public Exception? BookkeepingFailure { get; set; }
        public List<Exception> OrderedFailures { get; } = new();
        public bool HadCleanupFailure { get; set; }
        public FormRecoverySession<FinanceFormRawInput>? RecoverySession { get; set; }
        public FormRecoverySession<FinanceFormRawInput>.OriginalAction? RecoveryAction { get; set; }
    }

    // Replacement for RunMutationAsync; the work receiver is the original injected singleton.
    private Task RunMutationAsync(Func<MutationContext, Task<OriginalUiActionDecision>> mutation, bool isFormSubmission = false, object? originalReceiver = null, PublicationOwner? capturedOwner = null, FinanceFormRawInput? capturedRaw = null)
    {
        if (!_isActive || IsBusy || (isFormSubmission && HasEnteredSubmission)) return Task.CompletedTask;
        var original = new FinanceEntry(capturedOwner ?? CapturePublicationOwner(), capturedRaw ?? CaptureRawRecoveryInput(), _visitCancellation.Token, _formIntent, isFormSubmission,
            originalReceiver ?? (isFormSubmission && _editingItemId is null && _featureId is FeatureIds.Income or FeatureIds.Subscriptions or FeatureIds.Emis or FeatureIds.RecurringExpenses ? (object)_setup : _plan));
        if (isFormSubmission) original.Intent.Touched = true;
        if (!IsCurrentFinanceEntry(original))
        {
            if (UsesOwnedRecovery || !_work.IsClosing || !original.Owner.Active || !SamePublicationOwner(original.Owner) ||
                _visitCancellation.IsCancellationRequested || !ReferenceEquals(original.Intent, _formIntent) ||
                (original.IsFormSubmission && original.Intent.Entered) || original.Cancellation != _visitCancellation.Token ||
                original.Cancellation.IsCancellationRequested || !SameVisibleFinanceInput(original.Raw, CaptureRawRecoveryInput()))
                return Task.CompletedTask;
        }
        if (UsesOwnedRecovery) return RunOwnedMutationAsync(original, mutation);
        var entry = new TaskCompletionSource();
        var observation = new OriginalActionFullTaskObserver();
        LastOriginalFullTaskObservation = observation;
        observation.Start(_work);
        if (!observation.HasObserverAdmission) return observation.RejectAdmissionAsync(); // Ordering only, with the original UI context.
        Task? envelope = null;
        Task? uiBody = null;
        async Task EnterUiBodyAsync()
        {
            await entry.Task;
            await RunAdmittedMutationBodyAsync(original, mutation, envelope!, uiBody!, observation);
        }
        Task Produce(CancellationToken stopping)
        {
            // Stop closes new entry; it never replaces settlement of an entered original body.
            uiBody = EnterUiBodyAsync();
            return uiBody;
        }
        try
        {
            envelope = _work.RunAsync(Produce);
            observation.SelectTask(envelope);
        }
        catch (Exception failure)
        {
            observation.SelectNoTask(failure);
            entry.TrySetException(failure);
            if (uiBody is not null) return uiBody; // Join a body entered by a throwing receiver.
            throw;
        }
        entry.TrySetResult(); // The actual returned envelope and UI body have both been retained.
        return envelope;
    }

    private async Task RunAdmittedMutationBodyAsync(FinanceEntry original, Func<MutationContext, Task<OriginalUiActionDecision>> mutation,
        Task envelope, Task uiBody, OriginalActionFullTaskObserver observation)
    {
        if (!IsCurrentFinanceEntry(original) || IsBusy || !_operationGate.Wait(0)) return;
        MutationContext? context = null;
        FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
        TaskCompletionSource publication;
        object? originalSnapshot = null;
        object? submittedSnapshot = null;
        var intakeRefused = false;
        try
        {
            var raw = original.Raw;
            context = new MutationContext(original.Owner.Visit, original.Cancellation, raw)
            {
                OriginalTask = envelope,
                OriginalUiBodyTask = uiBody,
                FullTaskObservation = observation,
                Entry = original,
                Publication = original.Owner,
                DomainReceiver = original.Receiver,
            };
            observation.BindOwner(error =>
            {
                if (!context.OrderedFailures.Any(prior => ReferenceEquals(prior, error)))
                    RetainMutationFailure(context, error, propagateReportFailure: true);
            });
            publication = new();
            if (!TryAcceptRawRecoveryInput(context.Visit, context.Cancellation, raw, out var session) ||
                !IsCurrentFinanceEntry(original) || !ReferenceEquals(_rawRecovery, session) || IsBusy)
            {
                intakeRefused = true;
            }
            else
            {
                context.RecoverySession = session;
                originalSnapshot = session.Current;
                custody = FormRecoveryActions<FinanceFormRawInput>.RetainOriginalActionWork(
                    session, raw, observation, envelope, uiBody);
                LastOriginalActionCustody = custody;
                context.Custody = custody;
                custody.AttachActionReceiver(context);
                _originalMutations.Add(context);
                if (!IsCurrentFinanceEntry(original) || !ReferenceEquals(_rawRecovery, session) ||
                    !session.TryGetCurrent(out var currentSnapshot) || !ReferenceEquals(currentSnapshot, originalSnapshot))
                {
                    intakeRefused = true;
                }
                else
                {
                    context.RecoveryAction = session.CaptureSubmission(context);
                    custody.AttachActionFrame(context.RecoveryAction);
                    submittedSnapshot = session.Current;
                    if (!IsCurrentFinanceEntry(original) || !ReferenceEquals(_rawRecovery, session) ||
                        !session.TryGetCurrent(out var postSubmissionSnapshot) || !ReferenceEquals(postSubmissionSnapshot, submittedSnapshot))
                        intakeRefused = true;
                }
            }
        }
        catch (Exception error)
        {
            custody?.RetainCaughtActionFailure(error); // Only an actually received session is enrolled.
            if (context is not null) RetainMutationFailure(context, error);
            try { _operationGate.Release(); }
            catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            throw;
        }
        // Refusal owns this one release; it is outside the setup catch's release path.
        if (intakeRefused)
        {
            _operationGate.Release();
            return;
        }
        // The original inner body spans gate/presentation cleanup and the later requested reload.
        var originalContext = context!;
        var mutationBody = RunOriginalMutationAsync(originalContext, mutation, publication.Task);
        try
        {
            originalContext.RecoverySession!.RetainActionTask(originalContext.RecoveryAction!, envelope);
            var action = originalContext.RecoveryAction!;
            if (!ReferenceEquals(action.ActualFullTask, envelope) || action.FirstConflictingTask is not null ||
                action.FirstFailure is not null || action.BookkeepingFailure is not null || action.ArchiveFailure is not null)
                throw action.FirstFailure ?? action.BookkeepingFailure ?? action.ArchiveFailure ??
                    new InvalidOperationException("The original mutation publication is held.");
            if (!IsCurrentFinanceEntry(original) || !ReferenceEquals(_rawRecovery, originalContext.RecoverySession) ||
                !originalContext.RecoverySession.TryGetCurrent(out var publishedSnapshot))
                throw new OperationCanceledException("The original financial editor input ended.", originalContext.Cancellation);
            bool CurrentOriginal() => IsCurrentFinanceEntry(original) && ReferenceEquals(_rawRecovery, originalContext.RecoverySession) &&
                originalContext.RecoverySession!.TryGetCurrent(out var currentSnapshot) && ReferenceEquals(currentSnapshot, publishedSnapshot);
            PublishOriginal(originalContext.Publication, () => IsBusy = true);
            if (!CurrentOriginal() || !_isBusy)
                throw new OperationCanceledException("The original financial editor input ended.", originalContext.Cancellation);
            publication.SetResult();
        }
        catch (Exception error)
        {
            custody!.RetainCaughtActionFailure(error);
            originalContext.PublicationFailure = error;
            publication.TrySetException(error);
        }
        await mutationBody;
    }

    private async Task<OriginalUiActionDecision> RunOriginalMutationAsync(MutationContext context,
        Func<MutationContext, Task<OriginalUiActionDecision>> mutation, Task publication)
    {
        var decision = new OriginalUiActionDecision(OriginalUiActionDecisionKind.NormalBeforeDomain);
        try
        {
            await publication;
            if (IsCurrentMutation(context))
            {
                if (context.ReturnFacts is { } facts) context.RecoverySession!.BeginRequiredReturn(facts, 3);
                var actual = mutation(context); context.EnteredMutationTask = actual;
                if (context.ReturnFacts is { } declared)
                {
                    context.Custody!.ActionAdditionalReturns[0].Actual = actual;
                    context.RecoverySession!.RetainRequiredTask(declared, 3, actual);
                }
                decision = await actual; context.CoreDecision = decision;
                if (context.ReturnFacts is not null) context.Custody!.ActionAdditionalReturns[0].Value = decision;
                if (!context.DomainInvocationEntered && decision.Kind == OriginalUiActionDecisionKind.NormalBeforeDomain)
                    context.RecoverySession!.ObserveActionReturn(context.RecoveryAction!, decision);
            }
        }
        catch (Exception error)
        {
            decision = new(OriginalUiActionDecisionKind.HeldOrUnresolved);
            RetainMutationFailure(context, error);
            if (IsCurrentMutation(context))
            {
                try { var message = error.Message; if (IsCurrentMutation(context)) PublishMutationStatus(context, message); }
                catch (Exception later) { RetainMutationCleanupFailure(context, later); }
            }
        }
        finally
        {
            if (!context.GateReleaseAttempted)
            {
                context.GateReleaseAttempted = true;
                try { _operationGate.Release(); }
                catch (Exception cleanup) { RetainMutationCleanupFailure(context, cleanup); }
            }
            if (IsCurrentPublicationOwner(context.Publication))
            {
                try { PublishOriginal(context.Publication, () => IsBusy = false); }
                catch (Exception cleanup) { RetainMutationCleanupFailure(context, cleanup); }
            }
            if (IsCurrentPublicationOwner(context.Publication))
            {
                try { OnPropertyChanged(nameof(Status)); }
                catch (Exception cleanup) { RetainMutationCleanupFailure(context, cleanup); }
            }
            if (IsCurrentPublicationOwner(context.Publication))
            {
                try { AddCommand.NotifyCanExecuteChanged(); }
                catch (Exception cleanup) { RetainMutationCleanupFailure(context, cleanup); }
            }
        }
        if (context.PublicationFailure is not null || context.BookkeepingFailure is not null || context.HadCleanupFailure)
            ThrowFinanceTail(context);
        if (context.ReloadRequested && IsCurrentMutation(context))
        {
            try
            {
                if (context.ReturnFacts is { } facts) context.RecoverySession!.BeginRequiredReturn(facts, 5);
                var expectedLoad = context.Publication with { Load = checked(_loadVersion + 1) };
                var actual = LoadAsync(propagateFailure: true); context.RequestedReloadTask = actual;
                context.Publication = expectedLoad;
                if (context.ReturnFacts is { } declared)
                {
                    context.Custody!.ActionAdditionalReturns[2].Actual = actual;
                    context.RecoverySession!.RetainRequiredTask(declared, 5, actual);
                }
                var loadOwner = await actual;
                if (context.ReturnFacts is not null) context.Custody!.ActionAdditionalReturns[2].Value = loadOwner;
                if (loadOwner is not null && loadOwner.Visit == context.Visit && loadOwner.Load == expectedLoad.Load && ReferenceEquals(loadOwner.Intent, context.Entry.Intent))
                    context.Publication = loadOwner;
            }
            catch (Exception error) { RetainMutationFailure(context, error); ThrowFinanceTail(context); }
        }
        return decision;
    }

    private static void ThrowFinanceTail(MutationContext context)
    {
        if (context.OrderedFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(context.OrderedFailures[0]).Throw();
        if (context.OrderedFailures.Count > 1) throw new AggregateException(context.OrderedFailures);
    }

    private void RetainMutationFailure(MutationContext context, Exception error, bool propagateReportFailure = false)
    {
        context.OriginalFailure ??= error; // Original FIRST survives failed managed archival.
        if (!context.OrderedFailures.Any(prior => ReferenceEquals(prior, error))) context.OrderedFailures.Add(error);
        if (context.RecoveryAction is null) return;
        Exception? reportFailure = null;
        try { context.RecoverySession!.RecordActionFailure(context.RecoveryAction, context, error); }
        catch (Exception bookkeeping)
        {
            reportFailure = bookkeeping; // Exact exception from THIS attempt, not an older held flag.
            context.BookkeepingFailure ??= bookkeeping;
            context.OrderedFailures.Add(bookkeeping);
        }
        if (propagateReportFailure && reportFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(reportFailure).Throw();
    }

    private void RetainMutationCleanupFailure(MutationContext context, Exception error)
    {
        context.HadCleanupFailure = true;
        RetainMutationFailure(context, error);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void ManageExchangeRates() => _openFeature?.Invoke(FeatureIds.Assets);

    [RelayCommand]
    private void ManageAccounts() => _openFeature?.Invoke(FeatureIds.Accounts);

    [RelayCommand(CanExecute = nameof(CanSubmitFinance), AllowConcurrentExecutions = true)]
    private Task AddAsync()
        => RunMutationAsync(context => AddCoreAsync(context), isFormSubmission: true);

    private async Task<OriginalUiActionDecision> AddCoreAsync(MutationContext context)
    {
        var input = context.RawInput.Main;
        var setupStatus = await ReadOriginalSetupAsync(context);
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        if (!setupStatus.HasProfile)
        {
            var originalStatus1 = "Create your local profile in Setup before adding items.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus1);
            return FinanceDecision(context);
        }

        if (!TryValidateAdd(context, input, out var name, out var amount, out var everyNMonths))
            return FinanceDecision(context);

        decimal? grossAmount = null;
        decimal? taxWithheldAmount = null;
        if (IsIncome && !TryValidateIncomeEvidence(context, input, amount, out grossAmount, out taxWithheldAmount))
            return FinanceDecision(context);

        var accountId = input.SelectedAccountId ?? input.EditingAccountId;
        if (accountId is null)
        {
            var originalStatus2 = "Create or select an active account before saving this item.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
            return FinanceDecision(context);
        }
        if (IsRecurringSaving && !input.EditingItemId.HasValue &&
            input.SelectedSourceAccountId is null && !input.EditingSourceAccountId.HasValue)
        {
            var originalStatus3 = "Select a different active source account in the destination currency.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus3);
            return FinanceDecision(context);
        }

        decimal? expectedAnnualReturn = null;
        if (IsContributionPlan && !TryParseExpectedReturn(context, input, out expectedAnnualReturn))
            return FinanceDecision(context);

        var startDate = DateOnly.FromDateTime(input.StartDate.DateTime);
        DateOnly? endDate = input.HasEndDate ? DateOnly.FromDateTime(input.EndDate.DateTime) : null;
        if (endDate.HasValue && endDate.Value < startDate)
        {
            var originalStatus4 = "End date cannot be before start date.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus4);
            return FinanceDecision(context);
        }

        DateOnly? subscriptionTrialEndDate = null;
        DateOnly? subscriptionPriceChangeDate = null;
        if (IsSubscription)
        {
            var nextBillingDate = DateOnly.FromDateTime(input.NextBillingDate.DateTime);
            subscriptionTrialEndDate = input.HasTrial ? DateOnly.FromDateTime(input.TrialEndDate.DateTime) : null;
            if (subscriptionTrialEndDate is { } trialEndDate &&
                (trialEndDate < startDate || trialEndDate > nextBillingDate))
            {
                var originalStatus5 = "Trial end date must be between the start and next billing dates.";
                if (!IsCurrentMutation(context)) return FinanceDecision(context);
                PublishMutationStatus(context, originalStatus5);
                return FinanceDecision(context);
            }

            if (input.EditingItemId.HasValue)
            {
                subscriptionPriceChangeDate = DateOnly.FromDateTime(input.PriceChangeEffectiveDate.DateTime);
                if (subscriptionPriceChangeDate > DateOnly.FromDateTime(DateTime.Today))
                {
                    var originalStatus6 = "A current price change cannot be future-dated.";
                    if (!IsCurrentMutation(context)) return FinanceDecision(context);
                    PublishMutationStatus(context, originalStatus6);
                    return FinanceDecision(context);
                }
            }

            if (input.PriceChangeReasonText.Trim().Length > 300)
            {
                var originalStatus7 = "Price-change reason cannot exceed 300 characters.";
                if (!IsCurrentMutation(context)) return FinanceDecision(context);
                PublishMutationStatus(context, originalStatus7);
                return FinanceDecision(context);
            }
        }

        var itemCurrency = input.EditingItemId.HasValue && input.SelectedAccountId == input.EditingAccountId
            ? input.EditingCurrency
            : input.SelectedAccountCurrency ?? input.EditingCurrency;

        switch (input.FeatureId)
        {
            case FeatureIds.Income:
                var incomeFrequency = input.SelectedIncomeFrequency ?? input.EditingIncomeFrequency;
                var incomeEveryNMonths = (input.SelectedIncomeFrequency is Frequency.Monthly or Frequency.Quarterly or Frequency.HalfYearly or Frequency.Yearly)
                    ? everyNMonths
                    : PhaseOneFinanceCalculator.ToEveryNMonths(incomeFrequency);
                var income = new IncomeSourceSetupDto(
                    name,
                    amount,
                    incomeFrequency,
                    input.EditingExpectedDayOfMonth,
                    input.EditingOwnerId,
                    accountId,
                    itemCurrency,
                    EveryNMonths: incomeEveryNMonths,
                    StartDate: startDate,
                    EndDate: endDate,
                    GrossAmount: grossAmount,
                    TaxWithheldAmount: taxWithheldAmount);
                context.ParsedRequest = income;
                if (input.EditingItemId is Guid incomeId)
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.UpdateIncomeSourceAsync(incomeId, income));
                else
                    await InvokeOriginalDomainAsync(context, _setup, () => _setup.AddIncomeSourceAsync(income));
                break;
            case FeatureIds.Subscriptions:
                var subscriptionFrequency = input.SelectedScheduleFrequency ?? Frequency.Monthly;
                var subscription = new SubscriptionSetupDto(
                    name,
                    string.IsNullOrWhiteSpace(input.CategoryText) ? "subscription" : input.CategoryText.Trim(),
                    amount,
                    subscriptionFrequency,
                    DateOnly.FromDateTime(input.NextBillingDate.DateTime),
                    input.IsEssential,
                    DebitAccountId: accountId,
                    Currency: itemCurrency,
                    EveryNMonths: everyNMonths,
                    StartDate: startDate,
                    EndDate: endDate,
                    TrialEndDate: subscriptionTrialEndDate,
                    IsAutoRenewing: input.IsAutoRenewing,
                    PriceChangeEffectiveDate: subscriptionPriceChangeDate,
                    PriceChangeReason: string.IsNullOrWhiteSpace(input.PriceChangeReasonText)
                        ? null
                        : input.PriceChangeReasonText.Trim());
                context.ParsedRequest = subscription;
                if (input.EditingItemId is Guid subscriptionId)
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.UpdateSubscriptionAsync(subscriptionId, subscription));
                else
                    await InvokeOriginalDomainAsync(context, _setup, () => _setup.AddSubscriptionAsync(subscription));
                break;
            case FeatureIds.Emis:
                if (!TryValidateLoanDetails(context, input, amount, out var outstandingAmount, out var remainingMonths,
                        out var dueDay, out var annualInterestRate))
                {
                    return FinanceDecision(context);
                }

                var loan = new LoanEmiSetupDto(
                    name,
                    outstandingAmount,
                    amount,
                    remainingMonths,
                    dueDay,
                    annualInterestRate,
                    DebitAccountId: accountId,
                    Currency: itemCurrency,
                    StartDate: startDate,
                    EndDate: endDate);
                context.ParsedRequest = loan;
                if (input.EditingItemId is Guid loanId)
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.UpdateLoanEmiAsync(loanId, loan));
                else
                    await InvokeOriginalDomainAsync(context, _setup, () => _setup.AddLoanEmiAsync(loan));
                break;
            case FeatureIds.RecurringExpenses:
                var expenseFrequency = input.SelectedScheduleFrequency ?? Frequency.Monthly;
                int? expenseDueDay = null;
                if ((input.SelectedScheduleFrequency is Frequency.Monthly or Frequency.Quarterly or Frequency.HalfYearly or Frequency.Yearly) && !TryParseDay(context, input.DueDayText, out expenseDueDay))
                    return FinanceDecision(context);
                var expense = new RecurringExpenseSetupDto(
                    name,
                    string.IsNullOrWhiteSpace(input.CategoryText) ? "household" : input.CategoryText.Trim(),
                    amount,
                    expenseFrequency,
                    expenseDueDay,
                    DebitAccountId: accountId,
                    Currency: itemCurrency,
                    EveryNMonths: everyNMonths,
                    StartDate: startDate,
                    EndDate: endDate);
                context.ParsedRequest = expense;
                if (input.EditingItemId is Guid expenseId)
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.UpdateRecurringExpenseAsync(expenseId, expense));
                else
                    await InvokeOriginalDomainAsync(context, _setup, () => _setup.AddRecurringExpenseAsync(expense));
                break;
            case FeatureIds.RecurringInvestments:
                var investment = new RecurringInvestmentSetupDto(
                    name,
                    string.IsNullOrWhiteSpace(input.CategoryText) ? "investment" : input.CategoryText.Trim(),
                    amount,
                    itemCurrency,
                    everyNMonths,
                    accountId,
                    startDate,
                    endDate,
                    input.SelectedInvestmentInstrument ?? InvestmentInstrumentType.Other,
                    string.IsNullOrWhiteSpace(input.InstrumentNameText) ? name : input.InstrumentNameText.Trim(),
                    input.SelectedAssetId,
                    input.SelectedGoalId,
                    expectedAnnualReturn);
                context.ParsedRequest = investment;
                if (input.EditingItemId is Guid investmentId)
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.UpdateRecurringInvestmentAsync(investmentId, investment));
                else
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.AddRecurringInvestmentAsync(investment));
                break;
            case FeatureIds.RecurringSavings:
                var saving = new RecurringSavingSetupDto(
                    name,
                    amount,
                    itemCurrency,
                    everyNMonths,
                    accountId,
                    startDate,
                    endDate,
                    input.SelectedSourceAccountId ?? input.EditingSourceAccountId,
                    input.SelectedSavingInstrument ?? SavingInstrumentType.SavingsAccount,
                    input.SelectedGoalId,
                    expectedAnnualReturn);
                context.ParsedRequest = saving;
                if (input.EditingItemId is Guid savingId)
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.UpdateRecurringSavingAsync(savingId, saving));
                else
                    await InvokeOriginalDomainAsync(context, _plan, () => _plan.AddRecurringSavingAsync(saving));
                break;
            default:
                if (!IsCurrentMutation(context)) return FinanceDecision(context);
                var originalStatus8 = "This feature is read-only here.";
                if (!IsCurrentMutation(context)) return FinanceDecision(context);
                PublishMutationStatus(context, originalStatus8);
                return FinanceDecision(context);
        }

        if (input.FeatureId is FeatureIds.Subscriptions or FeatureIds.Emis &&
            _localNotificationCoordinator is not null)
        {
            await RefreshNotificationsIfNeededAsync(context);
        }

        if (!IsCurrentMutation(context)) return FinanceDecision(context);

        Status = input.EditingItemId.HasValue
            ? $"{Title} item updated locally."
            : $"{Title} item saved locally.";
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        if (!ResetForm(context.Publication)) return FinanceDecision(context);
        context.ResetStaged = true;
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        context.ReloadRequested = true;
        return FinanceDecision(context);
    }

    [RelayCommand]
    private void Edit(FeatureRowViewModel? row)
    {
        if (!_isActive || IsBusy || row?.Id is not Guid id || !row.HasCurrentPresentation) return;
        var owner = CapturePublicationOwner(); var before = CaptureRawRecoveryInput(); var target = before.Main;
        var found = false;
        FinanceMainRawInput Base(Guid itemId, string name, string category, decimal amount, int months, Currency currency,
            Guid? ownerId, Guid? accountId, int? expectedDay, DateOnly? start, DateOnly? end)
        {
            var account = AccountChoices.FirstOrDefault(choice => choice.Id == accountId) ?? AccountChoices.FirstOrDefault();
            var begin = start ?? DateOnly.FromDateTime(DateTime.Today);
            return target with
            {
                EditingItemId = itemId,
                EditingCurrency = currency,
                EditingOwnerId = ownerId,
                EditingAccountId = accountId,
                EditingExpectedDayOfMonth = expectedDay,
                EditingStartDate = start,
                EditingEndDate = end,
                EditingSourceAccountId = null,
                ExistingLoanRemainingMonths = null,
                NameText = name,
                CategoryText = category,
                AmountText = amount.ToString(CultureInfo.InvariantCulture),
                EveryNMonthsText = months.ToString(CultureInfo.InvariantCulture),
                SelectedAccountId = account?.Id,
                SelectedAccountCurrency = account?.Currency,
                StartDate = ToDateTimeOffset(begin),
                HasEndDate = end.HasValue,
                EndDate = ToDateTimeOffset(end ?? begin.AddYears(1)),
                IsEditing = true
            };
        }
        switch (_featureId)
        {
            case FeatureIds.Income when _incomeSources.TryGetValue(id, out var incomeItem):
                target = Base(id, incomeItem.Name, string.Empty, incomeItem.Amount, incomeItem.EveryNMonths, incomeItem.Currency, incomeItem.OwnerId,
                    incomeItem.CreditAccountId, incomeItem.ExpectedDayOfMonth, incomeItem.StartDate, incomeItem.EndDate) with
                {
                    EditingIncomeFrequency = incomeItem.Frequency,
                    SelectedIncomeFrequency = incomeItem.Frequency,
                    GrossAmountText = ToOptionalAmountText(incomeItem.GrossAmount),
                    TaxWithheldAmountText = ToOptionalAmountText(incomeItem.TaxWithheldAmount)
                };
                found = true; break;
            case FeatureIds.Subscriptions when _subscriptions.TryGetValue(id, out var subscriptionItem):
                target = Base(id, subscriptionItem.Name, subscriptionItem.Category, subscriptionItem.Amount, subscriptionItem.EveryNMonths, subscriptionItem.Currency, null,
                    subscriptionItem.DebitAccountId, null, subscriptionItem.StartDate, subscriptionItem.EndDate) with
                {
                    SelectedScheduleFrequency = subscriptionItem.BillingFrequency,
                    NextBillingDate = ToDateTimeOffset(subscriptionItem.NextBillingDate),
                    IsEssential = subscriptionItem.IsEssential,
                    IsAutoRenewing = subscriptionItem.IsAutoRenewing,
                    HasTrial = subscriptionItem.TrialEndDate.HasValue,
                    TrialEndDate = ToDateTimeOffset(subscriptionItem.TrialEndDate ?? subscriptionItem.StartDate ?? subscriptionItem.NextBillingDate),
                    PriceChangeEffectiveDate = ToDateTimeOffset(DateOnly.FromDateTime(DateTime.Today)),
                    PriceChangeReasonText = string.Empty
                };
                found = true; break;
            case FeatureIds.Emis when _loanEmis.TryGetValue(id, out var loanItem):
                target = Base(id, loanItem.Name, string.Empty, loanItem.EmiAmount, 1, loanItem.Currency, null,
                    loanItem.DebitAccountId, null, loanItem.StartDate, loanItem.EndDate) with
                {
                    ExistingLoanRemainingMonths = loanItem.RemainingMonths,
                    OutstandingAmountText = loanItem.OutstandingAmount.ToString(CultureInfo.InvariantCulture),
                    RemainingMonthsText = loanItem.RemainingMonths.ToString(CultureInfo.InvariantCulture),
                    DueDayText = loanItem.DueDayOfMonth.ToString(CultureInfo.InvariantCulture),
                    AnnualInterestRateText = loanItem.AnnualInterestRate.ToString(CultureInfo.InvariantCulture)
                };
                found = true; break;
            case FeatureIds.RecurringExpenses when _recurringExpenses.TryGetValue(id, out var expenseItem):
                target = Base(id, expenseItem.Name, expenseItem.Category, expenseItem.Amount, expenseItem.EveryNMonths, expenseItem.Currency, null,
                    expenseItem.DebitAccountId, null, expenseItem.StartDate, expenseItem.EndDate) with
                { SelectedScheduleFrequency = expenseItem.Frequency, DueDayText = (expenseItem.DueDayOfMonth ?? 1).ToString(CultureInfo.InvariantCulture) };
                found = true; break;
            case FeatureIds.RecurringInvestments when _recurringInvestments.TryGetValue(id, out var investmentItem):
                target = Base(id, investmentItem.Name, investmentItem.AssetClass, investmentItem.Amount, investmentItem.EveryNMonths, investmentItem.Currency, null,
                    investmentItem.DebitAccountId, null, investmentItem.StartDate, investmentItem.EndDate) with
                {
                    InstrumentNameText = investmentItem.InstrumentName ?? investmentItem.Name,
                    ExpectedReturnText = ToOptionalAmountText(investmentItem.ExpectedAnnualReturnPercent),
                    SelectedInvestmentInstrument = investmentItem.InstrumentType,
                    SelectedGoalId = investmentItem.GoalId,
                    SelectedAssetId = investmentItem.AssetId
                };
                found = true; break;
            case FeatureIds.RecurringSavings when _recurringSavings.TryGetValue(id, out var savingItem):
                target = Base(id, savingItem.Name, string.Empty, savingItem.Amount, savingItem.EveryNMonths, savingItem.Currency, null,
                    savingItem.BankAccountId, null, savingItem.StartDate, savingItem.EndDate) with
                {
                    EditingSourceAccountId = savingItem.SourceAccountId,
                    SelectedSourceAccountId = savingItem.SourceAccountId,
                    ExpectedReturnText = ToOptionalAmountText(savingItem.ExpectedAnnualReturnPercent),
                    SelectedSavingInstrument = savingItem.InstrumentType,
                    SelectedGoalId = savingItem.GoalId
                };
                found = true; break;
        }
        if (!found || !IsCurrentPublicationOwner(owner) || !SameVisibleFinanceInput(before, CaptureRawRecoveryInput())) return;
        _formIntent = new FormIntent(); owner = CapturePublicationOwner();
        if (!PublishFormCopy(owner, before, target, $"Edit {Title} item", "Update locally", "Review the preserved local values, then update.")) return;
        AddCommand.NotifyCanExecuteChanged();
        if (IsCurrentPublicationOwner(owner) && IsRecurringExpense)
        {
            var originalToken = _visitCancellation.Token;
            var actual = _work.RunAsync(_ => RefreshExpenseCategoryChoicesAsync([target.CategoryText], owner.Visit, owner.Load, originalToken, originalOwner: owner));
            if (IsCurrentVisit(owner.Visit) && ReferenceEquals(owner.Intent, _formIntent)) LastOriginalCategoryLoadTask = actual;
        }
    }

    [RelayCommand]
    private void CancelEdit()
    {
        if (!_isActive || IsBusy) return;
        _formIntent = new FormIntent();
        var owner = CapturePublicationOwner();
        if (!ResetForm(owner) || !IsCurrentPublicationOwner(owner)) return;
        PublishOriginal(owner, () => Status = "Edit canceled.");
        if (IsCurrentPublicationOwner(owner)) AddCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private Task ArchiveAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => ArchiveCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> ArchiveCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (row?.Id is not Guid id)
            return FinanceDecision(context);

        switch (_featureId)
        {
            case FeatureIds.Income:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.ArchiveIncomeSourceAsync(id));
                break;
            case FeatureIds.Emis:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.ArchiveLoanEmiAsync(id));
                break;
            case FeatureIds.Subscriptions:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.ArchiveSubscriptionAsync(id));
                break;
            case FeatureIds.RecurringExpenses:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.ArchiveRecurringExpenseAsync(id));
                break;
            case FeatureIds.RecurringInvestments:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.ArchiveRecurringInvestmentAsync(id));
                break;
            case FeatureIds.RecurringSavings:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.ArchiveRecurringSavingAsync(id));
                break;
            default:
                return FinanceDecision(context);
        }

        await RefreshNotificationsIfNeededAsync(context);
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        if (_editingItemId == id)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            if (!ResetForm(context.Publication)) return FinanceDecision(context);
            context.ResetStaged = true;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
        }
        var originalStatus1 = $"{row.Title} archived locally.";
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        PublishMutationStatus(context, originalStatus1);
        context.ReloadRequested = true;
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task ToggleActiveAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => ToggleActiveCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> ToggleActiveCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (row?.Id is not Guid id)
            return FinanceDecision(context);

        switch (_featureId)
        {
            case FeatureIds.Emis:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.SetLoanEmiActiveAsync(id, !row.IsActive));
                break;
            case FeatureIds.Subscriptions:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.SetSubscriptionActiveAsync(id, !row.IsActive));
                break;
            case FeatureIds.RecurringExpenses:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.SetRecurringExpenseActiveAsync(id, !row.IsActive));
                break;
            case FeatureIds.RecurringInvestments:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.SetRecurringInvestmentActiveAsync(id, !row.IsActive));
                break;
            case FeatureIds.RecurringSavings:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.SetRecurringSavingActiveAsync(id, !row.IsActive));
                break;
            default:
                return FinanceDecision(context);
        }

        await RefreshNotificationsIfNeededAsync(context);
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        var originalStatus1 = $"{row.Title} {(row.IsActive ? "paused" : "resumed")} locally.";
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        PublishMutationStatus(context, originalStatus1);
        context.ReloadRequested = true;
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task RecordContributionAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => RecordContributionCoreAsync(context, row), originalReceiver: _contributionService);

    private async Task<OriginalUiActionDecision> RecordContributionCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (_contributionService is null || row?.Id is not Guid id ||
            row.ContributionOccurrenceDate is not DateOnly occurrenceDate)
        {
            return FinanceDecision(context);
        }

        try
        {
            if (IsRecurringInvestment)
                await InvokeOriginalDomainAsync(context, _contributionService, () => _contributionService.RecordInvestmentAsync(id, occurrenceDate));
            else if (IsRecurringSaving)
                await InvokeOriginalDomainAsync(context, _contributionService, () => _contributionService.RecordSavingAsync(id, occurrenceDate));
            else
                return FinanceDecision(context);

            if (!IsCurrentMutation(context)) return FinanceDecision(context);

            var originalStatus1 = $"Recorded {row.Title} for {occurrenceDate:dd MMM yyyy} in the local ledger.";

            if (!IsCurrentMutation(context)) return FinanceDecision(context);

            PublishMutationStatus(context, originalStatus1);
            context.ReloadRequested = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus2 = exception.Message;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
        }
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task RecordSubscriptionRenewalAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => RecordSubscriptionRenewalCoreAsync(context, row), originalReceiver: _subscriptionRenewalService);

    private async Task<OriginalUiActionDecision> RecordSubscriptionRenewalCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (!IsSubscription || _subscriptionRenewalService is null ||
            row?.Id is not Guid id ||
            row.SubscriptionRenewalOccurrenceDate is not DateOnly occurrenceDate)
        {
            return FinanceDecision(context);
        }

        try
        {
            await InvokeOriginalDomainAsync(context, _subscriptionRenewalService, () => _subscriptionRenewalService.RecordAsync(id, occurrenceDate));
            await RefreshNotificationsIfNeededAsync(context);
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus1 = $"Recorded {row.Title} as paid locally for {occurrenceDate:dd MMM yyyy}.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus1);
            context.ReloadRequested = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus2 = exception.Message;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
        }
        return FinanceDecision(context);
    }

    [RelayCommand]
    private async Task RecordLoanEmiPaymentAsync(FeatureRowViewModel? row)
    {
        var originalOwner = CapturePublicationOwner(); var originalRaw = CaptureRawRecoveryInput();
        if (row is not null && !row.HasCurrentPresentation) return;
        if (!_isActive || IsBusy) return;
        if (!IsEmi || _loanEmiServicingService is null || row?.Id is not Guid id ||
            row.LoanPaymentOccurrenceDate is not DateOnly occurrenceDate)
        {
            return;
        }

        await RunLoanActionAsync(
            () => _loanEmiServicingService.RecordScheduledPaymentAsync(id, occurrenceDate),
            $"Recorded {row.Title} for {occurrenceDate:dd MMM yyyy} in the local ledger. No lender was contacted.", originalOwner: originalOwner, originalRaw: originalRaw);
    }

    [RelayCommand]
    private async Task RecordLoanPrepaymentAsync(FeatureRowViewModel? row)
    {
        var originalOwner = CapturePublicationOwner(); var originalRaw = CaptureRawRecoveryInput();
        if (row is not null && !row.HasCurrentPresentation) return;
        if (!_isActive || IsBusy) return;
        if (!IsEmi || _loanEmiServicingService is null || row?.Id is not Guid id)
            return;
        if (!TryParseLoanActionAmount(row.LoanPrepaymentAmountText, out var amount))
        {
            Status = "Enter a prepayment amount greater than zero.";
            return;
        }

        var effectiveDate = DateOnly.FromDateTime(row.LoanActionDate.DateTime);
        var request = new LoanPrepaymentDto(amount, effectiveDate,
            row.SelectedLoanPrepaymentStrategy?.Value ?? LoanPrepaymentStrategy.ReduceTenure,
            row.LoanPrepaymentNoteText);
        await RunLoanActionAsync(
            () => _loanEmiServicingService.RecordPrepaymentAsync(id, request),
            $"Recorded a local principal prepayment for {row.Title}. No lender was contacted.", request, originalOwner, originalRaw);
    }

    [RelayCommand]
    private async Task ChangeLoanRateAsync(FeatureRowViewModel? row)
    {
        var originalOwner = CapturePublicationOwner(); var originalRaw = CaptureRawRecoveryInput();
        if (row is not null && !row.HasCurrentPresentation) return;
        if (!_isActive || IsBusy) return;
        if (!IsEmi || _loanEmiServicingService is null || row?.Id is not Guid id)
            return;
        if (!decimal.TryParse(
                row.LoanNewAnnualRateText.Replace(",", string.Empty, StringComparison.Ordinal),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var annualRate) || annualRate is < 0m or > 100m)
        {
            Status = "Enter an annual interest rate between 0 and 100 percent.";
            return;
        }

        var effectiveDate = DateOnly.FromDateTime(row.LoanActionDate.DateTime);
        var request = new LoanRateChangeDto(annualRate, effectiveDate,
            row.SelectedLoanRateChangeStrategy?.Value ?? LoanRateChangeStrategy.KeepEmi,
            string.IsNullOrWhiteSpace(row.LoanRateReasonText)
                ? "Interest rate changed by user."
                : row.LoanRateReasonText.Trim());
        await RunLoanActionAsync(
            () => _loanEmiServicingService.ChangeRateAsync(id, request),
            $"Updated {row.Title} to {annualRate:N2}% from {effectiveDate:dd MMM yyyy} with immutable local evidence.", request, originalOwner, originalRaw);
    }

    [RelayCommand]
    private async Task CloseLoanExternallyAsync(FeatureRowViewModel? row)
    {
        var originalOwner = CapturePublicationOwner(); var originalRaw = CaptureRawRecoveryInput();
        if (row is not null && !row.HasCurrentPresentation) return;
        if (!_isActive || IsBusy) return;
        if (!IsEmi || _loanEmiServicingService is null || row?.Id is not Guid id)
            return;
        var effectiveDate = DateOnly.FromDateTime(row.LoanActionDate.DateTime);
        var reason = string.IsNullOrWhiteSpace(row.LoanClosureReasonText)
            ? "Loan marked settled outside the app by user."
            : row.LoanClosureReasonText.Trim();
        var request = new LoanExternalClosureDto(effectiveDate, reason);
        await RunLoanActionAsync(
            () => _loanEmiServicingService.CloseExternallyAsync(id, request),
            $"Marked {row.Title} settled outside the app. No payment or lender instruction was created.", request, originalOwner, originalRaw);
    }

    [RelayCommand]
    private async Task ReopenLoanAsync(FeatureRowViewModel? row)
    {
        var originalOwner = CapturePublicationOwner(); var originalRaw = CaptureRawRecoveryInput();
        if (row is not null && !row.HasCurrentPresentation) return;
        if (!_isActive || IsBusy) return;
        if (!IsEmi || _loanEmiServicingService is null || row?.Id is not Guid id)
            return;
        await RunLoanActionAsync(
            () => _loanEmiServicingService.ReopenExternalClosureAsync(id),
            $"Reopened {row.Title} from its exact pre-settlement snapshot.", originalOwner: originalOwner, originalRaw: originalRaw);
    }

    private Task RunLoanActionAsync(Func<Task<Guid>> action, string successMessage, object? parsedRequest = null, PublicationOwner? originalOwner = null, FinanceFormRawInput? originalRaw = null)
        => RunMutationAsync(async context =>
        {
            context.ParsedRequest = parsedRequest;
            await InvokeOriginalDomainAsync(context, _loanEmiServicingService!, action);
            await RefreshNotificationsIfNeededAsync(context);
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, successMessage);
            if (IsCurrentMutation(context)) context.ReloadRequested = true;
            return FinanceDecision(context);
        }, originalReceiver: _loanEmiServicingService, capturedOwner: originalOwner, capturedRaw: originalRaw);

    [RelayCommand]
    private Task SkipNextOccurrenceAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => SkipNextOccurrenceCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> SkipNextOccurrenceCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (row?.Id is not Guid id || row.ScheduleOccurrenceDate is not DateOnly occurrenceDate)
            return FinanceDecision(context);

        try
        {
            await InvokeOriginalDomainAsync(context, _plan, () => _plan.SkipNextOccurrenceAsync(GetRecurringPlanKind(), id));
            await RefreshNotificationsIfNeededAsync(context);
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus1 = $"Skipped {row.Title} on {occurrenceDate:dd MMM yyyy}.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus1);
            context.ReloadRequested = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus2 = exception.Message;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
        }
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task UndoLatestSkippedOccurrenceAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => UndoLatestSkippedOccurrenceCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> UndoLatestSkippedOccurrenceCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (row?.Id is not Guid id)
            return FinanceDecision(context);

        try
        {
            await InvokeOriginalDomainAsync(context, _plan, () => _plan.UndoLatestSkippedOccurrenceAsync(GetRecurringPlanKind(), id));
            await RefreshNotificationsIfNeededAsync(context);
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus1 = $"Restored the latest skipped occurrence for {row.Title}.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus1);
            context.ReloadRequested = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus2 = exception.Message;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
        }
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task CancelSubscriptionAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => CancelSubscriptionCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> CancelSubscriptionCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (!IsSubscription || row?.Id is not Guid id ||
            row.SubscriptionCancellationDate is not DateOnly effectiveDate)
        {
            return FinanceDecision(context);
        }

        try
        {
            await InvokeOriginalDomainAsync(context, _plan, () => _plan.CancelSubscriptionAsync(
                id,
                new SubscriptionCancellationDto(effectiveDate, "Canceled at renewal by user.")));
            await RefreshNotificationsIfNeededAsync(context);
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus1 = $"{row.Title} will not renew on {effectiveDate:dd MMM yyyy}.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus1);
            context.ReloadRequested = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus2 = exception.Message;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
        }
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task UndoSubscriptionCancellationAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => UndoSubscriptionCancellationCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> UndoSubscriptionCancellationCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (!IsSubscription || row?.Id is not Guid id)
            return FinanceDecision(context);

        try
        {
            await InvokeOriginalDomainAsync(context, _plan, () => _plan.UndoSubscriptionCancellationAsync(id));
            await RefreshNotificationsIfNeededAsync(context);
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus1 = $"Restored renewal for {row.Title}.";
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus1);
            context.ReloadRequested = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            var originalStatus2 = exception.Message;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            PublishMutationStatus(context, originalStatus2);
        }
        return FinanceDecision(context);
    }

    [RelayCommand]
    private Task DeleteAsync(FeatureRowViewModel? row)
        => row is not null && !row.HasCurrentPresentation ? Task.CompletedTask : RunMutationAsync(context => DeleteCoreAsync(context, row));

    private async Task<OriginalUiActionDecision> DeleteCoreAsync(MutationContext context, FeatureRowViewModel? row)
    {
        if (row?.Id is not Guid id)
            return FinanceDecision(context);

        switch (_featureId)
        {
            case FeatureIds.Income:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.DeleteIncomeSourceAsync(id));
                break;
            case FeatureIds.Emis:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.DeleteLoanEmiAsync(id));
                break;
            case FeatureIds.Subscriptions:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.DeleteSubscriptionAsync(id));
                break;
            case FeatureIds.RecurringExpenses:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.DeleteRecurringExpenseAsync(id));
                break;
            case FeatureIds.RecurringInvestments:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.DeleteRecurringInvestmentAsync(id));
                break;
            case FeatureIds.RecurringSavings:
                await InvokeOriginalDomainAsync(context, _plan, () => _plan.DeleteRecurringSavingAsync(id));
                break;
            default:
                return FinanceDecision(context);
        }

        await RefreshNotificationsIfNeededAsync(context);
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        if (_editingItemId == id)
        {
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
            if (!ResetForm(context.Publication)) return FinanceDecision(context);
            context.ResetStaged = true;
            if (!IsCurrentMutation(context)) return FinanceDecision(context);
        }
        var originalStatus1 = $"{row.Title} deleted locally.";
        if (!IsCurrentMutation(context)) return FinanceDecision(context);
        PublishMutationStatus(context, originalStatus1);
        context.ReloadRequested = true;
        return FinanceDecision(context);
    }

    private bool ResetForm(PublicationOwner? originalOwner = null)
    {
        var owner = originalOwner ?? CapturePublicationOwner();
        if (!IsCurrentPublicationOwner(owner)) return false;
        var before = CaptureRawRecoveryInput(); var today = DateOnly.FromDateTime(DateTime.Today);
        var target = before.Main with
        {
            EditingItemId = null,
            EditingCurrency = Currency.INR,
            EditingIncomeFrequency = Frequency.Monthly,
            EditingOwnerId = null,
            EditingAccountId = null,
            EditingSourceAccountId = null,
            EditingExpectedDayOfMonth = null,
            EditingStartDate = null,
            EditingEndDate = null,
            ExistingLoanRemainingMonths = null,
            NameText = string.Empty,
            CategoryText = DefaultCategory(_featureId),
            AmountText = "0",
            GrossAmountText = string.Empty,
            TaxWithheldAmountText = string.Empty,
            EveryNMonthsText = "1",
            InstrumentNameText = string.Empty,
            ExpectedReturnText = string.Empty,
            DueDayText = "1",
            OutstandingAmountText = "0",
            RemainingMonthsText = "12",
            AnnualInterestRateText = "0",
            PriceChangeReasonText = string.Empty,
            SelectedIncomeFrequency = Frequency.Monthly,
            SelectedScheduleFrequency = Frequency.Monthly,
            SelectedInvestmentInstrument = InvestmentInstrumentType.Other,
            SelectedSavingInstrument = SavingInstrumentType.SavingsAccount,
            SelectedGoalId = GoalChoices.FirstOrDefault()?.Id,
            SelectedAssetId = AssetChoices.FirstOrDefault()?.Id,
            IsEditing = false,
            IsEssential = false,
            IsAutoRenewing = true,
            HasTrial = false,
            HasEndDate = false,
            StartDate = ToDateTimeOffset(today),
            EndDate = ToDateTimeOffset(today.AddYears(1)),
            NextBillingDate = ToDateTimeOffset(today.AddMonths(1)),
            TrialEndDate = ToDateTimeOffset(today.AddDays(14)),
            PriceChangeEffectiveDate = ToDateTimeOffset(today),
            SelectedSourceAccountId = null
        };
        return PublishFormCopy(owner, before, target, "Add local item", "Save locally", _status);
    }

    private async Task<PublicationOwner?> LoadAsync(bool preserveDraft = false, bool propagateFailure = false)
    {
        if (!_isActive) return null;
        var visit = _navigationVersion; var request = ++_loadVersion;
        var owner = new PublicationOwner(visit, request, _categoryRequestVersion, _formIntent, _isActive);
        var ct = _visitCancellation.Token; var entered = false; PublicationOwner? published = null;
        bool OwnsLoad() => IsCurrentLoad(visit, request) && ReferenceEquals(owner.Intent, _formIntent) && ct == _visitCancellation.Token && !ct.IsCancellationRequested;
        var initialPublicationCompleted = false;
        Exception? bodyFailure = null;
        try
        {
            PublishOriginal(owner, () => IsBusy = true);
            initialPublicationCompleted = true;
            var gate = _operationGate.WaitAsync(ct); await gate; entered = true;
            if (!IsCurrentPublicationOwner(owner)) return null;
            PublishOriginal(owner, () => IsBusy = true);
            if (!IsCurrentPublicationOwner(owner)) return null;
            published = await LoadCoreAsync(owner, ct, preserveDraft, propagateFailure);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (propagateFailure || !initialPublicationCompleted) bodyFailure = exception;
            try
            {
                var message = exception.Message;
                if (IsCurrentPublicationOwner(owner)) PublishOriginal(owner, () => Status = message);
            }
            catch (Exception projectionFailure)
            {
                bodyFailure = new AggregateException(exception, projectionFailure);
            }
        }
        finally
        {
            var cleanup = new PresentationCleanup(bodyFailure);
            if (entered) cleanup.Attempt(() => _operationGate.Release());
            // Busy belongs to this original load request, independently of a declined
            // row projection. A newer view/load/intent may never be cleared here.
            if (OwnsLoad())
            {
                var cleanupOwner = new PublicationOwner(visit, request, _categoryRequestVersion, owner.Intent, true);
                cleanup.Attempt(() => PublishOriginal(cleanupOwner, () => IsBusy = false));
                if (OwnsLoad()) cleanup.Attempt(() => AddCommand.NotifyCanExecuteChanged());
                if (OwnsLoad() && cleanup.FailureCount == 0) published = cleanupOwner; // Actual original settled request, not a data/ACK receipt.
            }
            cleanup.ThrowIfFailed();
        }
        return published is not null && IsCurrentPublicationOwner(published) ? published : null;
    }

    private bool ClearFinancialRows(PublicationOwner owner)
    {
        var previous = Rows;
        if (!IsCurrentPublicationOwner(owner)) return false;
        foreach (var row in previous.ToArray()) row.IsDeleteConfirmationVisible = false;
        if (!IsCurrentPublicationOwner(owner) || !ReferenceEquals(previous, Rows)) return false;
        OnPropertyChanging(nameof(Rows));
        if (!IsCurrentPublicationOwner(owner) || !ReferenceEquals(previous, Rows)) return false;
        Rows = new(); _incomeSources = new(); _loanEmis = new(); _subscriptions = new();
        _recurringExpenses = new(); _recurringInvestments = new(); _recurringSavings = new();
        OnPropertyChanged(nameof(Rows));
        previous.Clear();
        return IsCurrentPublicationOwner(owner);
    }

    private async Task<PublicationOwner?> LoadCoreAsync(PublicationOwner owner, CancellationToken ct, bool preserveDraft, bool propagateFailure)
    {
        var visit = owner.Visit; var request = owner.Load;
        if (IsRecurringExpense && !preserveDraft)
        {
            var initialCategory = checked(_categoryRequestVersion + 1);
            await RefreshExpenseCategoryChoicesAsync(
                string.IsNullOrWhiteSpace(CategoryText) ? [] : [CategoryText], visit, request, ct, propagateFailure);
            if (_categoryRequestVersion != initialCategory || !ReferenceEquals(owner.Intent, _formIntent)) return null;
            owner = owner with { Category = initialCategory };
            if (!IsCurrentPublicationOwner(owner)) return null;
        }
        if (!preserveDraft)
        {
            await LoadAccountChoicesAsync(visit, request, ct);
            if (!IsCurrentPublicationOwner(owner)) return null;
            await LoadLinkChoicesAsync(visit, request, ct);
            if (!IsCurrentPublicationOwner(owner)) return null;
        }

        var planSummary = await _plan.GetPlanSummaryAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!IsCurrentPublicationOwner(owner)) return null;
        var valuationBefore = new FinanceValuationCopy(_exchangeRateProvenanceText, _isCurrencyWarningVisible, _currencyWarningText);
        var provenance = ExchangeRatePresentation.Describe(planSummary.ExchangeRateProvenance);
        var missingRates = planSummary.MissingExchangeRates ?? [];
        var warning = !planSummary.IsCurrencyComplete && missingRates.Count > 0;
        var warningText = warning ? $"Calculated values exclude entries that need manual rates for {string.Join(", ", missingRates)}." : string.Empty;
        if (!PublishValuation(owner, valuationBefore, new(provenance, warning, warningText))) return null;
        if (!preserveDraft && !ClearFinancialRows(owner)) return null;

        var originalRows = Rows;
        var expectedRows = originalRows.ToArray();
        bool RowsCurrent() => IsCurrentPublicationOwner(owner) && ReferenceEquals(Rows, originalRows) && originalRows.SequenceEqual(expectedRows);

        switch (_featureId)
        {
            case FeatureIds.Income:
                var incomeSources = await _plan.GetIncomeSourcesAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var item in incomeSources)
                {
                    if (!IsCurrentPublicationOwner(owner)) return null;
                    _incomeSources[item.Id] = item;
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        item.Id,
                        item.Name,
                        BuildIncomeSubtitle(item),
                        FormatIncomeAmount(item),
                        EditCommand,
                        ArchiveCommand,
                        DeleteCommand))) return null;
                }
                break;
            case FeatureIds.Subscriptions:
                var subscriptions = await _plan.GetSubscriptionsAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var item in subscriptions)
                {
                    if (!IsCurrentPublicationOwner(owner)) return null;
                    _subscriptions[item.Id] = item;
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        item.Id,
                        item.Name,
                        BuildSubscriptionSubtitle(item),
                        FormatMonthlyInr(item.MonthlyAmountInInr, item.HasExchangeRate),
                        EditCommand,
                        ToggleActiveCommand,
                        ArchiveCommand,
                        DeleteCommand,
                        item.IsActive,
                        skipOccurrenceCommand: SkipNextOccurrenceCommand,
                        undoSkipCommand: UndoLatestSkippedOccurrenceCommand,
                        scheduleOccurrenceDate: item.NextOccurrenceDate,
                        skippedOccurrenceCount: item.SkipStatus?.SkippedCount ?? 0,
                        recordSubscriptionRenewalCommand: _subscriptionRenewalService is null
                            ? null
                            : RecordSubscriptionRenewalCommand,
                        subscriptionRenewalOccurrenceDate: item.NextOccurrenceDate,
                        cancelSubscriptionCommand: CancelSubscriptionCommand,
                        undoSubscriptionCancellationCommand: UndoSubscriptionCancellationCommand,
                        subscriptionCancellationDate: item.NextOccurrenceDate,
                        isSubscriptionCanceled: item.CancellationEffectiveDate.HasValue))) return null;
                }
                break;
            case FeatureIds.Emis:
                var loanEmis = await _plan.GetLoanEmisAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var item in loanEmis)
                {
                    if (!IsCurrentPublicationOwner(owner)) return null;
                    _loanEmis[item.Id] = item;
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        item.Id,
                        item.Name,
                        BuildLoanSubtitle(item),
                        FormatMonthlyInr(item.MonthlyAmountInInr, item.HasExchangeRate),
                        EditCommand,
                        ToggleActiveCommand,
                        ArchiveCommand,
                        DeleteCommand,
                        item.IsActive,
                        skipOccurrenceCommand: SkipNextOccurrenceCommand,
                        undoSkipCommand: UndoLatestSkippedOccurrenceCommand,
                        scheduleOccurrenceDate: item.NextDueDate,
                        skippedOccurrenceCount: item.SkipStatus?.SkippedCount ?? 0,
                        loanServicing: _loanEmiServicingService is null
                            ? null
                            : new LoanServicingRowActions(
                                RecordLoanEmiPaymentCommand,
                                RecordLoanPrepaymentCommand,
                                ChangeLoanRateCommand,
                                CloseLoanExternallyCommand,
                                ReopenLoanCommand,
                                item.NextDueDate,
                                item.ClosureKind,
                                (item.ServicingHistory?.Count ?? 0) > 0,
                                item.OutstandingAmount,
                                item.EmiAmount,
                                item.Currency)))) return null;
                }
                break;
            case FeatureIds.RecurringExpenses:
                var recurringExpenses = await _plan.GetRecurringExpensesAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                if (!preserveDraft)
                {
                    var loadedCategory = checked(_categoryRequestVersion + 1);
                    await RefreshExpenseCategoryChoicesAsync(
                        recurringExpenses.Select(item => item.Category)
                            .Append(CategoryText)
                            .Where(category => !string.IsNullOrWhiteSpace(category)), visit, request, ct, propagateFailure);
                    if (_categoryRequestVersion != loadedCategory || !ReferenceEquals(owner.Intent, _formIntent)) return null;
                    owner = owner with { Category = loadedCategory };
                }
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var item in recurringExpenses)
                {
                    if (!IsCurrentPublicationOwner(owner)) return null;
                    _recurringExpenses[item.Id] = item;
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        item.Id,
                        item.Name,
                        $"{ScheduleState(item.IsActive, item.NextOccurrenceDate)} · {FormatSkipStatus(item.SkipStatus)} · {GetExpenseCategoryDisplayName(item.Category)} · {item.EveryNMonthsLabel()} · {item.DebitAccountName ?? "No debit account"}",
                        FormatMonthlyInr(item.MonthlyAmountInInr, item.HasExchangeRate),
                        EditCommand,
                        ToggleActiveCommand,
                        ArchiveCommand,
                        DeleteCommand,
                        item.IsActive,
                        skipOccurrenceCommand: SkipNextOccurrenceCommand,
                        undoSkipCommand: UndoLatestSkippedOccurrenceCommand,
                        scheduleOccurrenceDate: item.NextOccurrenceDate,
                        skippedOccurrenceCount: item.SkipStatus?.SkippedCount ?? 0))) return null;
                }
                break;
            case FeatureIds.RecurringInvestments:
                var investments = await _plan.GetRecurringInvestmentsAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var item in investments)
                {
                    if (!IsCurrentPublicationOwner(owner)) return null;
                    _recurringInvestments[item.Id] = item;
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        item.Id,
                        item.Name,
                        BuildInvestmentSubtitle(item),
                        FormatMonthlyInr(item.MonthlyAmountInInr, item.HasExchangeRate),
                        EditCommand,
                        ToggleActiveCommand,
                        ArchiveCommand,
                        DeleteCommand,
                        item.IsActive,
                        _contributionService is null ? null : RecordContributionCommand,
                        item.ContributionStatus?.NextOutstandingDate,
                        SkipNextOccurrenceCommand,
                        UndoLatestSkippedOccurrenceCommand,
                        item.NextOccurrenceDate,
                        item.SkipStatus?.SkippedCount ?? 0))) return null;
                }
                break;
            case FeatureIds.RecurringSavings:
                var savings = await _plan.GetRecurringSavingsAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var item in savings)
                {
                    if (!IsCurrentPublicationOwner(owner)) return null;
                    _recurringSavings[item.Id] = item;
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        item.Id,
                        item.Name,
                        BuildSavingSubtitle(item),
                        FormatMonthlyInr(item.MonthlyAmountInInr, item.HasExchangeRate),
                        EditCommand,
                        ToggleActiveCommand,
                        ArchiveCommand,
                        DeleteCommand,
                        item.IsActive,
                        _contributionService is null ? null : RecordContributionCommand,
                        item.ContributionStatus?.NextOutstandingDate,
                        SkipNextOccurrenceCommand,
                        UndoLatestSkippedOccurrenceCommand,
                        item.NextOccurrenceDate,
                        item.SkipStatus?.SkippedCount ?? 0))) return null;
                }
                break;
            case FeatureIds.AccountFunding:
                var funding = await _plan.GetAccountFundingAsync(ct: ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentPublicationOwner(owner)) return null;
                foreach (var row in funding)
                {
                    var rowMissingRates = row.MissingExchangeRates ?? [];
                    if (!row.IsCurrencyComplete)
                    {
                        var beforeFunding = new FinanceValuationCopy(_exchangeRateProvenanceText, _isCurrencyWarningVisible, _currencyWarningText);
                        if (!PublishValuation(owner, beforeFunding, beforeFunding with { Warning = true, Text = "Funding totals are unavailable until the missing manual exchange rates are added." })) return null;
                    }
                    if (!AddPresentationRow(new FeatureRowViewModel(
                        row.AccountName,
                        row.IsCurrencyComplete
                            ? $"Scheduled in {CurrencyFormatter.Format(row.InflowInInr, Currency.INR)} · out {CurrencyFormatter.Format(row.OutflowInInr, Currency.INR)}"
                            : $"Manual rate needed: {string.Join(", ", rowMissingRates.Select(currency => $"{currency} to INR"))}",
                        !row.IsCurrencyComplete
                            ? "Unavailable"
                            : row.RequiredTopUpInInr <= 0m
                                ? "Planned inflow covers outflow"
                                : $"Planned top-up {CurrencyFormatter.Format(row.RequiredTopUpInInr, Currency.INR)}",
                        row.AccountId))) return null;
                }
                break;
        }

        if (!RowsCurrent()) return null;
        if (originalRows.Count == 0 && !AddPresentationRow(new FeatureRowViewModel("No entries yet", "Add the first local item to start planning.", ""))) return null;

        return RowsCurrent() ? owner : null;

        bool AddPresentationRow(FeatureRowViewModel row)
        {
            if (!RowsCurrent()) return false;
            var existing = preserveDraft ? originalRows.FirstOrDefault(current => row.Id.HasValue
                ? current.Id == row.Id : !current.Id.HasValue && current.Title == row.Title) : null;
            if (existing is null)
            {
                row.BindOriginalPresentation(() => IsCurrentVisit(visit) && ReferenceEquals(Rows, originalRows) && originalRows.Contains(row));
                expectedRows = expectedRows.Append(row).ToArray();
                originalRows.Add(row);
            }
            else if (!existing.TryUpdateValuationDisplay(row.Amount,
                _featureId == FeatureIds.AccountFunding ? row.Subtitle : null, RowsCurrent)) return false;
            return RowsCurrent();
        }
    }

    private async Task LoadAccountChoicesAsync(long visit, long request, CancellationToken ct)
    {
        if (_accountService is null) return;
        var owner = new PublicationOwner(visit, request, _categoryRequestVersion, _formIntent, _isActive);
        var previous = AccountChoices; var previousSources = SourceAccountChoices;
        var selected = SelectedAccount; var source = SelectedSourceAccount;
        var selectedId = selected?.Id ?? _editingAccountId; var sourceId = source?.Id ?? _editingSourceAccountId;
        var actual = _accountService.GetAllAsync(ct); var accounts = await actual;
        ct.ThrowIfCancellationRequested();
        var prepared = new ObservableCollection<AccountChoice>(accounts.Where(account => !account.IsArchived).Select(account =>
            new AccountChoice(account.Id, $"{account.Name} · {account.AccountType} · {account.Currency}", account.CurrentBalance, account.Currency)));
        var destination = prepared.FirstOrDefault(account => account.Id == selectedId) ?? prepared.FirstOrDefault();
        var sources = new ObservableCollection<AccountChoice>(!IsRecurringSaving || destination is null ? [] : prepared.Where(account => account.Id != destination.Id && account.Currency == destination.Currency));
        var nextSource = sources.FirstOrDefault(account => account.Id == sourceId) ?? sources.FirstOrDefault();
        bool Before() => IsCurrentPublicationOwner(owner) && ReferenceEquals(AccountChoices, previous) && ReferenceEquals(SourceAccountChoices, previousSources) && ReferenceEquals(SelectedAccount, selected) && ReferenceEquals(SelectedSourceAccount, source);
        bool Published() => IsCurrentPublicationOwner(owner) && ReferenceEquals(AccountChoices, prepared) && ReferenceEquals(SourceAccountChoices, sources) && ReferenceEquals(SelectedAccount, destination) && ReferenceEquals(SelectedSourceAccount, nextSource);
        if (!Before()) return;
        OnPropertyChanging(nameof(AccountChoices)); if (!Before()) return;
        OnPropertyChanging(nameof(SourceAccountChoices)); if (!Before()) return;
        OnSelectedAccountChanging(destination); if (!Before()) return;
        OnSelectedAccountChanging(selected, destination); if (!Before()) return;
        OnPropertyChanging(nameof(SelectedAccount)); if (!Before()) return;
        OnSelectedSourceAccountChanging(nextSource); if (!Before()) return;
        OnSelectedSourceAccountChanging(source, nextSource); if (!Before()) return;
        OnPropertyChanging(nameof(SelectedSourceAccount)); if (!Before()) return;
        AccountChoices = prepared; SourceAccountChoices = sources; _selectedAccount = destination; _selectedSourceAccount = nextSource;
        {
            OnPropertyChanged(nameof(AccountChoices)); if (!Published()) return;
            OnPropertyChanged(nameof(SourceAccountChoices)); if (!Published()) return;
            InvokeStagedAccountHook(destination); if (!Published()) return;
            OnSelectedAccountChanged(selected, destination); if (!Published()) return;
            OnPropertyChanged(nameof(SelectedAccount)); if (!Published()) return;
            OnSelectedSourceAccountChanged(nextSource); if (!Published()) return;
            OnSelectedSourceAccountChanged(source, nextSource); if (!Published()) return;
            OnPropertyChanged(nameof(SelectedSourceAccount)); if (!Published()) return;
        }

        previous.Clear(); previousSources.Clear();
        if (Published() && prepared.Count == 0) PublishOriginal(owner, () => Status = "Create an active account before adding a cash-moving item.");
    }

    private void RefreshSourceAccountChoices(Guid? preferredId, PublicationOwner? originalOwner = null)
    {
        var owner = originalOwner ?? CapturePublicationOwner(); var previous = SourceAccountChoices;
        var destination = SelectedAccount; var beforeSelection = SelectedSourceAccount;
        var prepared = new ObservableCollection<AccountChoice>(GetSourceAccountChoices(destination));
        var selected = prepared.FirstOrDefault(account => account.Id == preferredId) ?? prepared.FirstOrDefault();
        bool Before() => IsCurrentPublicationOwner(owner) && ReferenceEquals(SourceAccountChoices, previous) && ReferenceEquals(SelectedAccount, destination) && ReferenceEquals(SelectedSourceAccount, beforeSelection);
        bool Published() => IsCurrentPublicationOwner(owner) && ReferenceEquals(SourceAccountChoices, prepared) && ReferenceEquals(SelectedAccount, destination) && ReferenceEquals(SelectedSourceAccount, selected);
        if (!Before()) return;
        OnPropertyChanging(nameof(SourceAccountChoices)); if (!Before()) return;
        OnSelectedSourceAccountChanging(selected); if (!Before()) return;
        OnSelectedSourceAccountChanging(beforeSelection, selected); if (!Before()) return;
        OnPropertyChanging(nameof(SelectedSourceAccount)); if (!Before()) return;
        SourceAccountChoices = prepared; _selectedSourceAccount = selected;
        OnPropertyChanged(nameof(SourceAccountChoices)); if (!Published()) return;
        OnSelectedSourceAccountChanged(selected); if (!Published()) return;
        OnSelectedSourceAccountChanged(beforeSelection, selected); if (!Published()) return;
        OnPropertyChanged(nameof(SelectedSourceAccount));
        previous.Clear();
    }

    private async Task LoadLinkChoicesAsync(long visit, long request, CancellationToken ct)
    {
        if (!IsContributionPlan) return;
        var owner = new PublicationOwner(visit, request, _categoryRequestVersion, _formIntent, _isActive);
        var oldGoals = GoalChoices; var oldAssets = AssetChoices; var selectedGoal = SelectedGoal; var selectedAsset = SelectedAsset;
        var goalTask = _plan.GetGoalsAsync(ct); var goals = await goalTask; ct.ThrowIfCancellationRequested();
        if (!IsCurrentPublicationOwner(owner)) return;
        var preparedGoals = new ObservableCollection<PlanLinkChoice> { new(null, "No linked goal") };
        foreach (var item in goals) preparedGoals.Add(new(item.Id, item.Name));
        var preparedAssets = new ObservableCollection<PlanLinkChoice> { new(null, "No linked asset") };
        if (IsRecurringInvestment && _balanceSheetService is not null)
        {
            var assetTask = _balanceSheetService.GetSnapshotAsync(ct); var snapshot = await assetTask; ct.ThrowIfCancellationRequested();
            if (!IsCurrentPublicationOwner(owner)) return;
            foreach (var item in snapshot.Assets.Where(item => !item.IsArchived && item.Category is AssetCategory.Investment or AssetCategory.Retirement))
                preparedAssets.Add(new(item.Id, item.Name));
        }
        var nextGoal = preparedGoals.FirstOrDefault(item => item.Id == selectedGoal?.Id) ?? preparedGoals[0];
        var nextAsset = preparedAssets.FirstOrDefault(item => item.Id == selectedAsset?.Id) ?? preparedAssets[0];
        bool Before() => IsCurrentPublicationOwner(owner) && ReferenceEquals(GoalChoices, oldGoals) && ReferenceEquals(AssetChoices, oldAssets) && ReferenceEquals(SelectedGoal, selectedGoal) && ReferenceEquals(SelectedAsset, selectedAsset);
        bool Published() => IsCurrentPublicationOwner(owner) && ReferenceEquals(GoalChoices, preparedGoals) && ReferenceEquals(AssetChoices, preparedAssets) && ReferenceEquals(SelectedGoal, nextGoal) && ReferenceEquals(SelectedAsset, nextAsset);
        if (!Before()) return;
        OnPropertyChanging(nameof(GoalChoices)); if (!Before()) return;
        OnPropertyChanging(nameof(AssetChoices)); if (!Before()) return;
        OnSelectedGoalChanging(nextGoal); if (!Before()) return;
        OnSelectedGoalChanging(selectedGoal, nextGoal); if (!Before()) return;
        OnPropertyChanging(nameof(SelectedGoal)); if (!Before()) return;
        OnSelectedAssetChanging(nextAsset); if (!Before()) return;
        OnSelectedAssetChanging(selectedAsset, nextAsset); if (!Before()) return;
        OnPropertyChanging(nameof(SelectedAsset)); if (!Before()) return;
        GoalChoices = preparedGoals; AssetChoices = preparedAssets; _selectedGoal = nextGoal; _selectedAsset = nextAsset;
        OnPropertyChanged(nameof(GoalChoices)); if (!Published()) return;
        OnPropertyChanged(nameof(AssetChoices)); if (!Published()) return;
        OnSelectedGoalChanged(nextGoal); if (!Published()) return;
        OnSelectedGoalChanged(selectedGoal, nextGoal); if (!Published()) return;
        OnPropertyChanged(nameof(SelectedGoal)); if (!Published()) return;
        OnSelectedAssetChanged(nextAsset); if (!Published()) return;
        OnSelectedAssetChanged(selectedAsset, nextAsset); if (!Published()) return;
        OnPropertyChanged(nameof(SelectedAsset)); oldGoals.Clear(); oldAssets.Clear();
    }

    private static string FormatMonthlyInr(decimal amount, bool hasExchangeRate)
        => hasExchangeRate
            ? CurrencyFormatter.Format(amount, Currency.INR) + "/mo"
            : "Manual rate needed";

    private static string ScheduleState(bool isActive, DateOnly? nextOccurrence)
        => $"{(isActive ? "Active" : "Paused")} · {(nextOccurrence is null ? "no future run" : $"next {nextOccurrence:dd MMM yyyy}")}";

    private static string BuildInvestmentSubtitle(RecurringInvestmentDto item)
    {
        var parts = new List<string>
        {
            ScheduleState(item.IsActive, item.NextOccurrenceDate),
            $"{FormatEnumLabel(item.InstrumentType.ToString())}: {item.InstrumentName ?? item.Name}",
            item.DebitAccountName ?? "No funding account",
            FormatSkipStatus(item.SkipStatus),
            FormatContributionStatus(item.ContributionStatus, item.Currency),
            FormatProjection(item.Projection, item.Currency, item.ExpectedAnnualReturnPercent),
        };
        if (!string.IsNullOrWhiteSpace(item.AssetName))
            parts.Add($"asset {item.AssetName}");
        if (!string.IsNullOrWhiteSpace(item.GoalName))
            parts.Add($"goal {item.GoalName}");
        return string.Join(" · ", parts);
    }

    private static string BuildSubscriptionSubtitle(SubscriptionDto item)
    {
        var parts = new List<string>
        {
            item.CancellationEffectiveDate is { } cancellationDate
                ? $"Canceled effective {cancellationDate:dd MMM yyyy}"
                : ScheduleState(item.IsActive, item.NextOccurrenceDate),
            item.TrialStatus switch
            {
                SubscriptionTrialStatus.Scheduled => $"Trial starts {item.StartDate:dd MMM yyyy}",
                SubscriptionTrialStatus.Active => $"Trial through {item.TrialEndDate:dd MMM yyyy}",
                SubscriptionTrialStatus.Ended => $"Trial ended {item.TrialEndDate:dd MMM yyyy}",
                _ => "No trial",
            },
            item.IsAutoRenewing ? "Auto-renewing" : "Manual renewal",
            FormatSkipStatus(item.SkipStatus),
            item.Category,
            item.EveryNMonthsLabel(),
            item.DebitAccountName ?? "No debit account",
            FormatPriceHistory(item.PriceHistory, item.Currency),
            FormatRenewalHistory(item.RenewalHistory),
        };
        return string.Join(" · ", parts);
    }

    private static string FormatPriceHistory(
        IReadOnlyList<SubscriptionPriceChangeDto>? history,
        Currency currency)
    {
        if (history is null || history.Count == 0)
            return "Price history unavailable";
        var changes = history.Count(item => !item.IsInitial);
        return changes == 0
            ? $"Initial price {CurrencyFormatter.Format(history[^1].NewAmount, currency)}"
            : $"{changes} price {(changes == 1 ? "change" : "changes")}; current {CurrencyFormatter.Format(history[^1].NewAmount, history[^1].NewCurrency)}";
    }

    private static string FormatRenewalHistory(IReadOnlyList<SubscriptionRenewalDto>? history)
    {
        if (history is null || history.Count == 0)
            return "No renewals recorded";
        var latest = history.Max(item => item.OccurrenceDate);
        return $"{history.Count} {(history.Count == 1 ? "renewal" : "renewals")} recorded; latest {latest:dd MMM yyyy}";
    }

    private static string BuildSavingSubtitle(RecurringSavingDto item)
    {
        var source = item.SourceAccountName ?? "Source account required";
        var destination = item.BankAccountName ?? "No destination account";
        var parts = new List<string>
        {
            ScheduleState(item.IsActive, item.NextOccurrenceDate),
            FormatEnumLabel(item.InstrumentType.ToString()),
            $"{source} to {destination}",
            FormatSkipStatus(item.SkipStatus),
            FormatContributionStatus(item.ContributionStatus, item.Currency),
            FormatProjection(item.Projection, item.Currency, item.ExpectedAnnualReturnPercent),
        };
        if (!string.IsNullOrWhiteSpace(item.GoalName))
            parts.Add($"goal {item.GoalName}");
        return string.Join(" · ", parts);
    }

    private static string FormatContributionStatus(RecurringContributionStatusDto? status, Currency currency)
        => status is null || status.RecordedCount == 0
            ? "No recorded contributions"
            : $"{status.RecordedCount} recorded, {CurrencyFormatter.Format(status.RecordedTotal, currency)}";

    private static string FormatSkipStatus(RecurringOccurrenceSkipStatusDto? status)
        => status is null || status.SkippedCount == 0
            ? "No skipped occurrences"
            : $"{status.SkippedCount} skipped, latest {status.LatestSkippedDate:dd MMM yyyy}";

    private static string FormatProjection(
        ContributionProjectionDto? projection,
        Currency currency,
        decimal? expectedAnnualReturn)
    {
        if (projection is null)
            return "Projection unavailable";
        var assumption = expectedAnnualReturn.HasValue
            ? $"{expectedAnnualReturn.Value:0.####}% nominal return"
            : "0% return assumed";
        return $"{projection.HorizonMonths}-month configured-cadence projection before individual skips " +
            $"{CurrencyFormatter.Format(projection.ProjectedValue, currency)} at {assumption} ({projection.MethodVersion})";
    }

    private static string FormatIncomeAmount(IncomeSourceDto item)
        => item.Frequency == Frequency.OneTime
            ? item.HasExchangeRate
                ? CurrencyFormatter.Format(item.AmountInInr, Currency.INR)
                : "Manual rate needed"
            : FormatMonthlyInr(item.MonthlyAmountInInr, item.HasExchangeRate);

    private static string BuildIncomeSubtitle(IncomeSourceDto item)
    {
        var parts = new List<string>
        {
            IncomeCadenceLabel(item),
            item.CreditAccountName ?? "No credit account",
        };

        if (item.GrossAmount is decimal grossAmount)
            parts.Add($"gross {CurrencyFormatter.Format(grossAmount, item.Currency)}");
        if (item.TaxWithheldAmount is decimal taxWithheldAmount)
            parts.Add($"tax withheld {CurrencyFormatter.Format(taxWithheldAmount, item.Currency)}");

        return string.Join(" · ", parts);
    }

    private static string IncomeCadenceLabel(IncomeSourceDto item) => item.Frequency switch
    {
        Frequency.OneTime when item.StartDate is { } date => $"One-time on {date:dd MMM yyyy}",
        Frequency.OneTime => "One-time",
        Frequency.Daily => "Daily",
        Frequency.Weekly => "Weekly",
        Frequency.Biweekly => "Every two weeks",
        _ => item.EveryNMonthsLabel(),
    };

    private static string BuildLoanSubtitle(LoanEmiDto item)
    {
        var parts = new List<string>();
        if (item.ClosureDate is { } closureDate)
        {
            parts.Add($"{FormatEnumLabel(item.ClosureKind?.ToString() ?? "Closed")} {closureDate:dd MMM yyyy}");
        }
        else
        {
            parts.Add(ScheduleState(item.IsActive, item.NextDueDate));
            parts.Add(FormatSkipStatus(item.SkipStatus));
            parts.Add($"due day {item.DueDayOfMonth}");
            parts.Add($"{item.RemainingMonths} months");
        }
        parts.Add(item.DebitAccountName ?? "No debit account");

        var history = item.ServicingHistory ?? [];
        if (history.Count > 0)
        {
            var latest = history[^1];
            parts.Add($"{history.Count} servicing event{(history.Count == 1 ? string.Empty : "s")}");
            parts.Add($"latest {FormatEnumLabel(latest.EventType.ToString()).ToLowerInvariant()} {latest.EffectiveDate:dd MMM yyyy}");
        }

        if (item.Amortization is { Warning: { Length: > 0 } warning })
            parts.Add(warning);
        else if (item.Amortization is { } amortization)
        {
            if (amortization.ProjectedPayoffDate is { } payoffDate)
                parts.Add($"projected payoff {payoffDate:MMM yyyy}");
            parts.Add($"projected interest {CurrencyFormatter.Format(amortization.ProjectedInterest, item.Currency)}");
        }

        return string.Join(" · ", parts);
    }

    private bool TryValidateAdd(MutationContext context, FinanceMainRawInput input, out string name, out decimal amount, out int everyNMonths)
    {
        name = input.NameText.Trim();
        amount = 0m;
        everyNMonths = 1;

        if (string.IsNullOrWhiteSpace(name))
        {
            PublishMutationStatus(context, "Enter a name.");
            return false;
        }

        if (!decimal.TryParse(input.AmountText.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out amount)
            || amount <= 0m)
        {
            PublishMutationStatus(context, "Enter an amount greater than zero.");
            return false;
        }

        if (!int.TryParse(input.EveryNMonthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out everyNMonths))
        {
            PublishMutationStatus(context, "Enter the recurrence as a number of months.");
            return false;
        }

        everyNMonths = Math.Clamp(everyNMonths, 1, 120);
        return true;
    }

    private bool TryValidateIncomeEvidence(MutationContext context,
        FinanceMainRawInput input, decimal netAmount,
        out decimal? grossAmount,
        out decimal? taxWithheldAmount)
    {
        if (!TryParseOptionalAmount(input.GrossAmountText, out grossAmount))
        {
            taxWithheldAmount = null;
            PublishMutationStatus(context, "Enter a valid gross amount or leave it blank.");
            return false;
        }

        if (!TryParseOptionalAmount(input.TaxWithheldAmountText, out taxWithheldAmount))
        {
            PublishMutationStatus(context, "Enter a valid tax-withheld amount or leave it blank.");
            return false;
        }

        try
        {
            IncomeAmountPolicy.Validate(netAmount, grossAmount, taxWithheldAmount);
            return true;
        }
        catch (InvalidOperationException exception)
        {
            PublishMutationStatus(context, exception.Message);
            return false;
        }
    }

    private bool TryParseExpectedReturn(MutationContext context, FinanceMainRawInput input, out decimal? expectedReturn)
    {
        if (!TryParseOptionalAmount(input.ExpectedReturnText, out expectedReturn))
        {
            PublishMutationStatus(context, "Enter a valid expected annual return or leave it blank.");
            return false;
        }

        if (expectedReturn is < 0m or > 100m)
        {
            PublishMutationStatus(context, "Expected annual return must be between 0 and 100 percent.");
            return false;
        }

        return true;
    }

    private bool TryValidateLoanDetails(MutationContext context,
        FinanceMainRawInput input, decimal emiAmount,
        out decimal outstandingAmount,
        out int remainingMonths,
        out int dueDay,
        out decimal annualInterestRate)
    {
        outstandingAmount = 0m;
        remainingMonths = 0;
        dueDay = 0;
        annualInterestRate = 0m;
        var minimumRemainingMonths = input.EditingItemId.HasValue && input.ExistingLoanRemainingMonths == 0 ? 0 : 1;
        if (!int.TryParse(input.RemainingMonthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out remainingMonths) ||
            remainingMonths < minimumRemainingMonths || remainingMonths > 1200)
        {
            PublishMutationStatus(context, minimumRemainingMonths == 0
                ? "Preserve the recorded zero remaining months, or enter remaining months between 1 and 1200."
                : "Enter remaining months between 1 and 1200.");
            return false;
        }
        if (!TryParseDay(context, input.DueDayText, out var parsedDay))
            return false;
        dueDay = parsedDay!.Value;
        if (!decimal.TryParse(
                input.OutstandingAmountText.Replace(",", string.Empty, StringComparison.Ordinal),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out outstandingAmount) || outstandingAmount < 0m)
        {
            PublishMutationStatus(context, "Enter an outstanding amount of zero or more.");
            return false;
        }
        try
        {
            // Bound the schedule arithmetic without inventing a principal balance from future payments.
            _ = checked(emiAmount * remainingMonths);
        }
        catch (OverflowException)
        {
            PublishMutationStatus(context, "The scheduled EMI total is too large. Enter a smaller EMI or fewer remaining months.");
            return false;
        }
        if (!input.EditingItemId.HasValue && outstandingAmount <= 0m)
        {
            PublishMutationStatus(context, "Enter the recorded outstanding principal greater than zero for a new loan.");
            return false;
        }
        if (!decimal.TryParse(
                input.AnnualInterestRateText.Replace(",", string.Empty, StringComparison.Ordinal),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out annualInterestRate) || annualInterestRate is < 0m or > 100m)
        {
            PublishMutationStatus(context, "Enter an annual interest rate between 0 and 100 percent.");
            return false;
        }

        return true;
    }

    private bool TryParseDay(MutationContext context, string value, out int? day)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDay) ||
            parsedDay is < 1 or > 31)
        {
            day = null;
            PublishMutationStatus(context, "Enter a day from 1 to 31.");
            return false;
        }

        day = parsedDay;
        return true;
    }

    private async Task RefreshNotificationsIfNeededAsync(MutationContext context)
    {
        if (_featureId is not (FeatureIds.Subscriptions or FeatureIds.Emis) || _localNotificationCoordinator is null) return;
        if (!IsCurrentMutation(context)) return;
        if (context.ReturnFacts is { } facts) context.RecoverySession!.BeginRequiredReturn(facts, 2);
        var actual = _localNotificationCoordinator.RefreshAsync();
        context.NotificationTask = actual;
        if (context.Custody is { } custody) custody.ActionDefaultTask = actual;
        if (context.ReturnFacts is { } declared) context.RecoverySession!.RetainRequiredTask(declared, 2, actual);
        await actual;
    }

    private static DateTimeOffset ToDateTimeOffset(DateOnly date)
        => new(date.ToDateTime(TimeOnly.MinValue));

    private RecurringPlanKind GetRecurringPlanKind() => _featureId switch
    {
        FeatureIds.Emis => RecurringPlanKind.LoanEmi,
        FeatureIds.Subscriptions => RecurringPlanKind.Subscription,
        FeatureIds.RecurringExpenses => RecurringPlanKind.RecurringExpense,
        FeatureIds.RecurringInvestments => RecurringPlanKind.RecurringInvestment,
        FeatureIds.RecurringSavings => RecurringPlanKind.RecurringSaving,
        _ => throw new InvalidOperationException("This feature does not have recurring occurrences."),
    };

    private static bool TryParseOptionalAmount(string value, out decimal? amount)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            amount = null;
            return true;
        }

        var parsed = decimal.TryParse(
            value.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var result);
        amount = parsed ? result : null;
        return parsed;
    }

    private static bool TryParseLoanActionAmount(string value, out decimal amount)
        => decimal.TryParse(
               value.Replace(",", string.Empty, StringComparison.Ordinal),
               NumberStyles.Number,
               CultureInfo.InvariantCulture,
               out amount) && amount > 0m;

    private static string ToOptionalAmountText(decimal? amount)
        => amount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatEnumLabel(string value)
    {
        var result = new System.Text.StringBuilder(value.Length + 8);
        for (var index = 0; index < value.Length; index++)
        {
            if (index > 0 && char.IsUpper(value[index]) && !char.IsUpper(value[index - 1]))
                result.Append(' ');
            result.Append(value[index]);
        }

        return result.ToString();
    }

    private static string DefaultCategory(string featureId) => featureId switch
    {
        FeatureIds.Subscriptions => "subscription",
        FeatureIds.RecurringExpenses => "household",
        FeatureIds.RecurringInvestments => "investment",
        _ => string.Empty,
    };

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

    private async Task RefreshExpenseCategoryChoicesAsync(IEnumerable<string> preserveCanonicalKeys,
        long? visit = null, long? request = null, CancellationToken ct = default, bool propagateFailure = false, PublicationOwner? originalOwner = null)
    {
        var entryOwner = originalOwner ?? new PublicationOwner(visit ?? _navigationVersion, request ?? _loadVersion, _categoryRequestVersion, _formIntent, _isActive);
        if (!IsCurrentPublicationOwner(entryOwner) || ct != default && ct != _visitCancellation.Token) return;
        var navigation = entryOwner.Visit; var load = entryOwner.Load;
        var version = checked(_categoryRequestVersion + 1); _categoryRequestVersion = version; var intent = entryOwner.Intent;
        var previous = ExpenseCategoryChoices; var category = CategoryText;
        if (ct == default) ct = _visitCancellation.Token;
        var owner = new PublicationOwner(navigation, load, version, intent, _isActive);
        try
        {
            var actual = TransactionCategoryChoiceLoader.LoadAsync(_categoryPresentation, TransactionType.Expense, preserveCanonicalKeys,
                RecurringExpenseCategoryPolicy.SupportedKeys, ct);
            var choices = await actual; ct.ThrowIfCancellationRequested();
            var prepared = new ObservableCollection<TransactionCategoryChoice>(choices);
            bool Before() => IsCurrentPublicationOwner(owner) && ReferenceEquals(ExpenseCategoryChoices, previous) && CategoryText == category;
            if (!Before()) return;
            OnPropertyChanging(nameof(ExpenseCategoryChoices)); if (!Before()) return;
            ExpenseCategoryChoices = prepared;
            OnPropertyChanged(nameof(ExpenseCategoryChoices)); previous.Clear();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception exception)
        {
            var message = exception.Message;
            if (IsCurrentPublicationOwner(owner)) PublishOriginal(owner, () => Status = message);
            if (propagateFailure) throw;
        }
    }

    private string GetExpenseCategoryDisplayName(string canonicalKey)
        => ExpenseCategoryChoices.FirstOrDefault(choice => choice.Key.Equals(
            canonicalKey,
            StringComparison.Ordinal))?.Label ??
           CategoryThemeConfig.GetTheme(canonicalKey).DisplayName;
}

public sealed record LoanServicingRowActions(
    IAsyncRelayCommand<FeatureRowViewModel?> RecordPaymentCommand,
    IAsyncRelayCommand<FeatureRowViewModel?> RecordPrepaymentCommand,
    IAsyncRelayCommand<FeatureRowViewModel?> ChangeRateCommand,
    IAsyncRelayCommand<FeatureRowViewModel?> CloseExternallyCommand,
    IAsyncRelayCommand<FeatureRowViewModel?> ReopenCommand,
    DateOnly? PaymentOccurrenceDate,
    LoanClosureKind? ClosureKind,
    bool HasServicingHistory,
    decimal OutstandingAmount,
    decimal EmiAmount,
    Currency Currency);

public sealed partial class FeatureRowViewModel : ObservableObject
{
    private readonly IAsyncRelayCommand<FeatureRowViewModel?>? _deleteCommand;
    private readonly IAsyncRelayCommand<FeatureRowViewModel?>? _cancelSubscriptionCommand;
    private readonly IAsyncRelayCommand<FeatureRowViewModel?>? _recordSubscriptionRenewalCommand;
    private readonly LoanServicingRowActions? _loanServicing;

    public Guid? Id { get; }
    public string Title { get; }
    private string _subtitle = string.Empty;
    private string _amount = string.Empty;

    public IRelayCommand<FeatureRowViewModel?>? EditCommand { get; }
    public IAsyncRelayCommand<FeatureRowViewModel?>? ToggleActiveCommand { get; }
    public IAsyncRelayCommand<FeatureRowViewModel?>? ArchiveCommand { get; }
    public IAsyncRelayCommand<FeatureRowViewModel?>? RecordContributionCommand { get; }
    public DateOnly? ContributionOccurrenceDate { get; }
    public IAsyncRelayCommand<FeatureRowViewModel?>? SkipOccurrenceCommand { get; }
    public IAsyncRelayCommand<FeatureRowViewModel?>? UndoSkipCommand { get; }
    public DateOnly? ScheduleOccurrenceDate { get; }
    public int SkippedOccurrenceCount { get; }
    public IAsyncRelayCommand<FeatureRowViewModel?>? UndoSubscriptionCancellationCommand { get; }
    public DateOnly? SubscriptionCancellationDate { get; }
    public bool IsSubscriptionCanceled { get; }
    public DateOnly? SubscriptionRenewalOccurrenceDate { get; }
    public DateOnly? LoanPaymentOccurrenceDate => _loanServicing?.PaymentOccurrenceDate;
    public string LoanPaymentPrompt => _loanServicing is null
        ? string.Empty
        : $"Record {CurrencyFormatter.Format(_loanServicing.EmiAmount, _loanServicing.Currency)} due on " +
          $"{_loanServicing.PaymentOccurrenceDate:dd MMM yyyy}? This creates a local expense only and does not contact or pay the lender.";
    public string LoanOutstandingLabel => _loanServicing is null
        ? string.Empty
        : $"Current outstanding: {CurrencyFormatter.Format(_loanServicing.OutstandingAmount, _loanServicing.Currency)}";
    public bool CanManage => Id.HasValue && EditCommand is not null && ArchiveCommand is not null;
    public bool IsActive { get; } = true;
    public bool CanEdit => EditCommand is not null && _loanServicing?.ClosureKind is null;
    public bool CanDelete => _deleteCommand is not null &&
        !(_loanServicing?.HasServicingHistory ?? false);
    public bool CanPause => ToggleActiveCommand is not null && IsActive &&
        _loanServicing?.ClosureKind is null;
    public bool CanResume => ToggleActiveCommand is not null && !IsActive &&
        _loanServicing?.ClosureKind is null;
    public bool CanRecordContribution => RecordContributionCommand is not null && IsActive &&
        ContributionOccurrenceDate.HasValue &&
        ContributionOccurrenceDate.Value <= DateOnly.FromDateTime(DateTime.Today);
    public bool CanSkipOccurrence => SkipOccurrenceCommand is not null && IsActive &&
        ScheduleOccurrenceDate.HasValue && _loanServicing?.ClosureKind is null;
    public bool CanUndoSkip => UndoSkipCommand is not null && SkippedOccurrenceCount > 0;
    public bool CanCancelSubscription => _cancelSubscriptionCommand is not null &&
        !IsSubscriptionCanceled && SubscriptionCancellationDate.HasValue;
    public bool CanUndoSubscriptionCancellation => UndoSubscriptionCancellationCommand is not null &&
        IsSubscriptionCanceled;
    public bool CanRecordSubscriptionRenewal => _recordSubscriptionRenewalCommand is not null &&
        IsActive && !IsSubscriptionCanceled &&
        SubscriptionRenewalOccurrenceDate is { } occurrenceDate &&
        occurrenceDate <= DateOnly.FromDateTime(DateTime.Today);
    public bool CanRecordLoanPayment => _loanServicing is not null && IsActive &&
        _loanServicing.ClosureKind is null &&
        LoanPaymentOccurrenceDate is { } occurrenceDate &&
        occurrenceDate <= DateOnly.FromDateTime(DateTime.Today);
    public bool CanPrepayLoan => _loanServicing is not null && IsActive &&
        _loanServicing.ClosureKind is null;
    public bool CanChangeLoanRate => CanPrepayLoan;
    public bool CanCloseLoanExternally => _loanServicing is not null &&
        _loanServicing.ClosureKind is null;
    public bool CanReopenLoan => _loanServicing?.ClosureKind == LoanClosureKind.SettledExternally;

    public IReadOnlyList<LoanPrepaymentStrategyChoice> LoanPrepaymentStrategies { get; } =
    [
        new(LoanPrepaymentStrategy.ReduceTenure, "Reduce tenure"),
        new(LoanPrepaymentStrategy.ReduceEmi, "Reduce EMI"),
    ];
    public IReadOnlyList<LoanRateChangeStrategyChoice> LoanRateChangeStrategies { get; } =
    [
        new(LoanRateChangeStrategy.KeepEmi, "Keep EMI"),
        new(LoanRateChangeStrategy.KeepTenure, "Keep tenure"),
    ];

    private bool _isDeleteConfirmationVisible;

    private bool _isSubscriptionCancellationConfirmationVisible;

    private bool _isSubscriptionRenewalConfirmationVisible;

    private bool _isLoanPaymentConfirmationVisible;

    private bool _isLoanPrepaymentEditorVisible;

    private bool _isLoanRateEditorVisible;

    private bool _isLoanClosureConfirmationVisible;

    private bool _isLoanReopenConfirmationVisible;

    private string _loanPrepaymentAmountText = string.Empty;

    private string _loanPrepaymentNoteText = string.Empty;

    private LoanPrepaymentStrategyChoice? _selectedLoanPrepaymentStrategy;

    private string _loanNewAnnualRateText = string.Empty;

    private string _loanRateReasonText = string.Empty;

    private LoanRateChangeStrategyChoice? _selectedLoanRateChangeStrategy;

    private string _loanClosureReasonText = string.Empty;

    private DateTimeOffset _loanActionDate = new(DateTime.Today);

    public FeatureRowViewModel(string title, string subtitle, string amount, Guid? id = null)
    {
        Title = title;
        Subtitle = subtitle;
        Amount = amount;
        Id = id;
    }

    public void UpdateValuationDisplay(string amount, string? convertedDetail = null, Func<bool>? originalOwner = null)
        => TryUpdateValuationDisplay(amount, convertedDetail, originalOwner);

    internal bool TryUpdateValuationDisplay(string amount, string? convertedDetail = null, Func<bool>? originalOwner = null)
    {
        var request = ++_valuationRequest; var intent = _panelIntent;
        var previous = _rowPublication; _rowPublication = originalOwner;
        bool Current() => request == _valuationRequest && CurrentPanel(intent) && (originalOwner?.Invoke() ?? true);
        try
        {
            if (!Current()) return false;
            Amount = amount;
            if (!Current() || Amount != amount) return false;
            if (convertedDetail is not null) Subtitle = convertedDetail;
            return Current() && (convertedDetail is null || Subtitle == convertedDetail);
        }
        finally { if (ReferenceEquals(_rowPublication, originalOwner)) _rowPublication = previous; }
    }

    public FeatureRowViewModel(
        Guid id,
        string title,
        string subtitle,
        string amount,
        IRelayCommand<FeatureRowViewModel?> editCommand,
        IAsyncRelayCommand<FeatureRowViewModel?> archiveCommand,
        IAsyncRelayCommand<FeatureRowViewModel?> deleteCommand)
        : this(id, title, subtitle, amount, editCommand, null, archiveCommand, deleteCommand, true)
    {
    }

    public FeatureRowViewModel(
        Guid id,
        string title,
        string subtitle,
        string amount,
        IRelayCommand<FeatureRowViewModel?> editCommand,
        IAsyncRelayCommand<FeatureRowViewModel?>? toggleActiveCommand,
        IAsyncRelayCommand<FeatureRowViewModel?> archiveCommand,
        IAsyncRelayCommand<FeatureRowViewModel?> deleteCommand,
        bool isActive,
        IAsyncRelayCommand<FeatureRowViewModel?>? recordContributionCommand = null,
        DateOnly? contributionOccurrenceDate = null,
        IAsyncRelayCommand<FeatureRowViewModel?>? skipOccurrenceCommand = null,
        IAsyncRelayCommand<FeatureRowViewModel?>? undoSkipCommand = null,
        DateOnly? scheduleOccurrenceDate = null,
        int skippedOccurrenceCount = 0,
        IAsyncRelayCommand<FeatureRowViewModel?>? recordSubscriptionRenewalCommand = null,
        DateOnly? subscriptionRenewalOccurrenceDate = null,
        IAsyncRelayCommand<FeatureRowViewModel?>? cancelSubscriptionCommand = null,
        IAsyncRelayCommand<FeatureRowViewModel?>? undoSubscriptionCancellationCommand = null,
        DateOnly? subscriptionCancellationDate = null,
        bool isSubscriptionCanceled = false,
        LoanServicingRowActions? loanServicing = null)
        : this(title, subtitle, amount)
    {
        Id = id;
        EditCommand = editCommand;
        ToggleActiveCommand = toggleActiveCommand;
        ArchiveCommand = archiveCommand;
        _deleteCommand = deleteCommand;
        IsActive = isActive;
        RecordContributionCommand = recordContributionCommand;
        ContributionOccurrenceDate = contributionOccurrenceDate;
        SkipOccurrenceCommand = skipOccurrenceCommand;
        UndoSkipCommand = undoSkipCommand;
        ScheduleOccurrenceDate = scheduleOccurrenceDate;
        SkippedOccurrenceCount = skippedOccurrenceCount;
        _recordSubscriptionRenewalCommand = recordSubscriptionRenewalCommand;
        SubscriptionRenewalOccurrenceDate = subscriptionRenewalOccurrenceDate;
        _cancelSubscriptionCommand = cancelSubscriptionCommand;
        UndoSubscriptionCancellationCommand = undoSubscriptionCancellationCommand;
        SubscriptionCancellationDate = subscriptionCancellationDate;
        IsSubscriptionCanceled = isSubscriptionCanceled;
        _loanServicing = loanServicing;
        SelectedLoanPrepaymentStrategy = LoanPrepaymentStrategies[0];
        SelectedLoanRateChangeStrategy = LoanRateChangeStrategies[0];
    }

    [RelayCommand]
    private void RequestDelete()
    {
        if (!CanDelete) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsDeleteConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelDelete()
    {
        ++_panelIntent; IsDeleteConfirmationVisible = false;
    }

    [RelayCommand]
    private void RequestSubscriptionCancellation()
    {
        if (!CanCancelSubscription) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsSubscriptionCancellationConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelSubscriptionCancellation()
    {
        ++_panelIntent; IsSubscriptionCancellationConfirmationVisible = false;
    }

    [RelayCommand]
    private void RequestSubscriptionRenewal()
    {
        if (!CanRecordSubscriptionRenewal) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsSubscriptionRenewalConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelSubscriptionRenewal()
    {
        ++_panelIntent; IsSubscriptionRenewalConfirmationVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmSubscriptionRenewalAsync()
    {
        var intent = _panelIntent;
        if (!CurrentPanel(intent)) return;
        try
        {
            if (_recordSubscriptionRenewalCommand is not null)
                await _recordSubscriptionRenewalCommand.ExecuteAsync(this);
        }
        finally
        {
            if (CurrentPanel(intent)) IsSubscriptionRenewalConfirmationVisible = false;
        }
    }

    [RelayCommand]
    private async Task ConfirmSubscriptionCancellationAsync()
    {
        var intent = _panelIntent;
        if (!CurrentPanel(intent)) return;
        try
        {
            if (_cancelSubscriptionCommand is not null)
                await _cancelSubscriptionCommand.ExecuteAsync(this);
        }
        finally
        {
            if (CurrentPanel(intent)) IsSubscriptionCancellationConfirmationVisible = false;
        }
    }

    [RelayCommand]
    private void RequestLoanPayment()
    {
        if (!CanRecordLoanPayment) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsLoanPaymentConfirmationVisible = true;
    }

    [RelayCommand]
    private void RequestLoanPrepayment()
    {
        if (!CanPrepayLoan) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsLoanPrepaymentEditorVisible = true;
    }

    [RelayCommand]
    private void RequestLoanRateChange()
    {
        if (!CanChangeLoanRate) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsLoanRateEditorVisible = true;
    }

    [RelayCommand]
    private void RequestLoanExternalClosure()
    {
        if (!CanCloseLoanExternally) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsLoanClosureConfirmationVisible = true;
    }

    [RelayCommand]
    private void RequestLoanReopen()
    {
        if (!CanReopenLoan) return;
        var intent = ++_panelIntent;
        CloseActionPanels(intent);
        if (CurrentPanel(intent)) IsLoanReopenConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelLoanAction()
    {
        var intent = ++_panelIntent; CloseActionPanels(intent);
    }

    [RelayCommand]
    private async Task ConfirmLoanPaymentAsync()
        => await ExecuteLoanActionAsync(_loanServicing?.RecordPaymentCommand);

    [RelayCommand]
    private async Task ConfirmLoanPrepaymentAsync()
        => await ExecuteLoanActionAsync(_loanServicing?.RecordPrepaymentCommand);

    [RelayCommand]
    private async Task ConfirmLoanRateChangeAsync()
        => await ExecuteLoanActionAsync(_loanServicing?.ChangeRateCommand);

    [RelayCommand]
    private async Task ConfirmLoanExternalClosureAsync()
        => await ExecuteLoanActionAsync(_loanServicing?.CloseExternallyCommand);

    [RelayCommand]
    private async Task ConfirmLoanReopenAsync()
        => await ExecuteLoanActionAsync(_loanServicing?.ReopenCommand);

    private async Task ExecuteLoanActionAsync(IAsyncRelayCommand<FeatureRowViewModel?>? command)
    {
        var intent = _panelIntent;
        if (!CurrentPanel(intent)) return;
        try
        {
            if (command is not null)
                await command.ExecuteAsync(this);
        }
        finally
        {
            if (CurrentPanel(intent)) CloseActionPanels(intent);
        }
    }

    private void CloseActionPanels(long? originalIntent = null)
    {
        var intent = originalIntent ?? _panelIntent;
        if (!CurrentPanel(intent)) return; IsDeleteConfirmationVisible = false;
        if (!CurrentPanel(intent)) return; IsSubscriptionCancellationConfirmationVisible = false;
        if (!CurrentPanel(intent)) return; IsSubscriptionRenewalConfirmationVisible = false;
        if (!CurrentPanel(intent)) return; IsLoanPaymentConfirmationVisible = false;
        if (!CurrentPanel(intent)) return; IsLoanPrepaymentEditorVisible = false;
        if (!CurrentPanel(intent)) return; IsLoanRateEditorVisible = false;
        if (!CurrentPanel(intent)) return; IsLoanClosureConfirmationVisible = false;
        if (!CurrentPanel(intent)) return; IsLoanReopenConfirmationVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        var intent = _panelIntent;
        if (!CurrentPanel(intent)) return;
        try
        {
            if (_deleteCommand is not null)
                await _deleteCommand.ExecuteAsync(this);
        }
        finally
        {
            if (CurrentPanel(intent)) IsDeleteConfirmationVisible = false;
        }
    }
}

public sealed record InvestmentInstrumentChoice(InvestmentInstrumentType Value, string Label) : LabeledChoice(Label);

public sealed record SavingInstrumentChoice(SavingInstrumentType Value, string Label) : LabeledChoice(Label);

public sealed record LoanPrepaymentStrategyChoice(LoanPrepaymentStrategy Value, string Label) : LabeledChoice(Label);

public sealed record LoanRateChangeStrategyChoice(LoanRateChangeStrategy Value, string Label) : LabeledChoice(Label);

public sealed record PlanLinkChoice(Guid? Id, string Label) : LabeledChoice(Label);

internal static class FeatureDtoLabels
{
    public static string EveryNMonthsLabel(this IncomeSourceDto dto) => EveryNMonthsLabel(dto.EveryNMonths);
    public static string EveryNMonthsLabel(this SubscriptionDto dto) => EveryNMonthsLabel(dto.EveryNMonths);
    public static string EveryNMonthsLabel(this RecurringExpenseDto dto) => EveryNMonthsLabel(dto.EveryNMonths);

    private static string EveryNMonthsLabel(int everyNMonths) => everyNMonths switch
    {
        <= 1 => "monthly",
        3 => "quarterly",
        6 => "half-yearly",
        12 => "yearly",
        _ => $"every {everyNMonths} months",
    };
}
