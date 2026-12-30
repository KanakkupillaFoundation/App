using Innvt.Framework.Avalonia.Presentation;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Recovery;
using Innvt.Framework.Core.Recovery;
using Innvt.Framework.Abstractions.Recovery;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Add or edit a budget. Links to an expense category with a spending limit.
/// </summary>
public partial class AddEditBudgetViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IBudgetService _budgetService;
    private readonly IAppWorkLifetime _work;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly PresentationVisit _visit = new();
    private readonly DateTimeOffset _defaultStartDate;

    private bool _isActive = true; // Preserve the original constructor-default valid visit.
    private long _visitOrdinal;
    private object? _saveIntake;
    private FormRecoverySession<BudgetFormRawInput>? _rawRecovery;
    private readonly List<OriginalBudgetMutation> _originalMutations = new();

    private OriginalBudgetMutation? CurrentMutation => _isActive ? _originalMutations.LastOrDefault() : null;
    public FormRecoverySnapshot<BudgetFormRawInput>? CurrentRawRecovery => UsesOwnedRecovery
        ? throw new InvalidOperationException("An issued original snapshot borrow is required.") : _isActive ? _rawRecovery?.Current : null;
    public OriginalBudgetMutation? LastOriginalMutation => LegacyRecoveryDiagnostic(CurrentMutation);
    public Task? LastOriginalMutationTask => LegacyRecoveryDiagnostic(CurrentMutation?.OriginalTask);
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<BudgetFormRawInput>.OriginalWork? LastOriginalActionCustody { get; private set; }
    internal bool HasDraftRecoveryAdapter => _draftRecovery is not null;
    public Task? LastOriginalDomainTask => LegacyRecoveryDiagnostic(CurrentMutation?.DomainTask);
    public object? LastOriginalDomainReturn => LegacyRecoveryDiagnostic(CurrentMutation?.ActualReturnedValue);
    public FormRecoverySession<BudgetFormRawInput>.OriginalAction? LastOriginalAction => LegacyRecoveryDiagnostic(CurrentMutation?.Action);

    /// <summary>Inert copy, including invalid text and independent cached parsed metadata.</summary>
    public BudgetFormRawInput CaptureRawRecoveryInput()
        => new(EditingId, Category, SelectedCategory is not null, SelectedCategory?.Key,
            SelectedCategory?.Label, LimitAmountText, LimitAmount, Frequency, Currency,
            StartDate, HasEndDate, EndDate);

    public FormRecoverySnapshot<BudgetFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        var visit = _visit.Capture();
        var ordinal = _visitOrdinal;
        var raw = CaptureRawRecoveryInput();
        if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session))
            throw new InvalidOperationException("The original budget editor input is no longer current.");
        return session.Current;
    }

    private FormRecoverySession<BudgetFormRawInput> AcceptRawRecoveryInput(BudgetFormRawInput raw)
    {
        var visit = _visit.Capture();
        var ordinal = _visitOrdinal;
        if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session))
            throw new InvalidOperationException("The original budget editor input is no longer current.");
        return session;
    }

    private bool TryAcceptRawRecoveryInput(PresentationVisitSnapshot visit, long ordinal,
        BudgetFormRawInput raw, [NotNullWhen(true)] out FormRecoverySession<BudgetFormRawInput>? session)
    {
        session = null;
        if (!_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit)) return false;
        var expected = _rawRecovery;
        if (expected is not null)
        {
            if (UsesOwnedRecovery) expected.AcceptOwnedInput(raw);
            else expected.AcceptInput(raw);
            session = expected;
            return true;
        }

        // The injected factory may navigate, capture a newer session or change visible input.
        // Compare the visible baseline across that callback; restored raw can have an older label.
        var visibleBefore = CaptureRawRecoveryInput();
        var store = CreateDraftStore();
        if (!_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit)
            || !ReferenceEquals(_rawRecovery, expected)) return false;
        var visibleAfter = CaptureRawRecoveryInput();
        if (visibleAfter != visibleBefore
            || !visibleAfter.StartDate.EqualsExact(visibleBefore.StartDate)
            || !visibleAfter.EndDate.EqualsExact(visibleBefore.EndDate))
            return false;

        session = _recoveryRetentionScope is null ? new(this, raw, store) :
            new(this, raw, store, long.MaxValue, new FormRecoveryRetentionPolicy(3, 1),
                _recoveryRetentionScope, _formRecoveryStores!, _recoveryHistoryUseIdentity!); // Construction has no external callbacks.
        _rawRecovery = session;
        return true;
    }

    private void DetachCurrentRecovery(PresentationCleanup cleanup)
    {
        var originalAdapter = _draftRecovery; var originalSession = _rawRecovery;
        var ordinal = _visitOrdinal;
        _draftRecovery = null; _rawRecovery = null; _saveIntake = null;
        _originalMutations.Clear();
        RetireDraftCommands(originalAdapter, originalSession, ordinal, cleanup);
    }

    public sealed record SubmittedBudgetRequest(Guid? EditingId, string Category, decimal LimitAmount,
        Frequency Frequency, Currency Currency, DateOnly StartDate, DateOnly? EndDate)
    {
        public override string ToString() => "SubmittedBudgetRequest (original local action)";
    }

    /// <summary>Original memory/task correspondence only; no storage acknowledgement or replay.</summary>
    public sealed class OriginalBudgetMutation
    {
        internal OriginalBudgetMutation(FormRecoverySession<BudgetFormRawInput> session,
            BudgetFormRawInput raw, IBudgetService service, PresentationVisitSnapshot visit, long ordinal)
        {
            Session = session; Raw = raw; OriginalService = service; Visit = visit; VisitOrdinal = ordinal;
        }
        internal FormRecoverySession<BudgetFormRawInput> Session { get; }
        internal PresentationVisitSnapshot Visit { get; }
        internal long VisitOrdinal { get; }
        private readonly List<Exception> _failures = new();
        public BudgetFormRawInput Raw { get; }
        public IBudgetService OriginalService { get; }
        public SubmittedBudgetRequest? ParsedInput { get; internal set; }
        public Task? OriginalTask { get; internal set; }
        public Task? OriginalUiBodyTask { get; internal set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        public Task? DomainTask { get; internal set; }
        internal FormRecoveryActions<BudgetFormRawInput>.OriginalWork? Custody;
        internal FormRecoverySession<BudgetFormRawInput>.ReturnFacts? ReturnFacts;
        internal bool DomainInvocationEntered;
        public object? ActualReturnedValue { get; private set; }
        public bool OriginalReturnObserved { get; private set; }
        public FormRecoverySession<BudgetFormRawInput>.OriginalAction? Action { get; internal set; }
        public Exception? FirstFailure => _failures.FirstOrDefault();
        public IReadOnlyList<Exception> Failures => _failures.AsReadOnly();
        internal bool MustThrow { get; set; }
        internal void Keep(Exception failure, bool propagateReportFailure = false)
        {
            if (_failures.Any(prior => ReferenceEquals(prior, failure))) return;
            _failures.Add(failure); // Retain primary before supplemental recovery bookkeeping.
            if (Action is null) return;
            Exception? reportFailure = null;
            try { Session.RecordActionFailure(Action, this, failure); }
            catch (Exception bookkeeping)
            {
                reportFailure = bookkeeping; // Exact exception from THIS attempt, not an older held flag.
                if (!_failures.Any(prior => ReferenceEquals(prior, bookkeeping))) _failures.Add(bookkeeping);
                MustThrow = true;
            }
            foreach (var bookkeeping in new[] { Action.BookkeepingFailure, Action.ArchiveFailure })
            {
                if (bookkeeping is null) continue;
                if (!_failures.Any(prior => ReferenceEquals(prior, bookkeeping))) _failures.Add(bookkeeping);
                MustThrow = true;
            }
            if (propagateReportFailure && reportFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(reportFailure).Throw();
        }
        internal void Returned(object? actual)
        {
            ActualReturnedValue = actual; OriginalReturnObserved = true;
            if (Custody is { } custody) custody.ActionDomainReturnedValue = actual;
            Session.ObserveActionReturn(Action!, actual);
            if (Action!.BookkeepingFailure is { } bookkeeping)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bookkeeping).Throw();
            if (Action.ArchiveFailure is { } archive)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(archive).Throw();
            if (!Action.OriginalReturnObserved || !ReferenceEquals(Action.ActualReturnedValue, actual))
                throw new InvalidOperationException("Original budget return bookkeeping remains held.");
        }
        internal void ThrowFailures()
        {
            if (!MustThrow) return;
            if (_failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_failures[0]).Throw();
            if (_failures.Count > 1) throw new AggregateException("Original budget action remains held.", _failures);
        }
        public override string ToString() => "OriginalBudgetMutation (local task facts only)";
    }

    public override string Title => IsEditing ? "Edit Budget" : "Add Budget";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    [NotifyPropertyChangedFor(nameof(Title))]
    private Guid? _editingId;

    public bool IsEditing => EditingId.HasValue;

    [ObservableProperty]
    private string _category = string.Empty;

    private decimal _limitAmount;

    // Same original editor turn before every borrowed hook and before backing commit.
    public decimal LimitAmount
    {
        get => _limitAmount;
        set
        {
            if (EqualityComparer<decimal>.Default.Equals(_limitAmount, value)) return;
            var oldValue = _limitAmount;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<decimal>.Default.Equals(_limitAmount, oldValue);
            bool Published() => Owns() && EqualityComparer<decimal>.Default.Equals(_limitAmount, value);
            OnLimitAmountChanging(value);
            if (!Unchanged()) return;
            OnLimitAmountChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LimitAmount));
            if (!Unchanged()) return;
            _limitAmount = value;
            OnLimitAmountChanged(value);
            if (!Published()) return;
            OnLimitAmountChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LimitAmount));
        }
    }
    partial void OnLimitAmountChanging(decimal value);
    partial void OnLimitAmountChanging(decimal oldValue, decimal newValue);
    partial void OnLimitAmountChanged(decimal value);
    partial void OnLimitAmountChanged(decimal oldValue, decimal newValue);

    private string _limitAmountText = "0";

    // Same original editor turn before every borrowed hook and before backing commit.
    public string LimitAmountText
    {
        get => _limitAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_limitAmountText, value)) return;
            var oldValue = _limitAmountText;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_limitAmountText, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_limitAmountText, value);
            OnLimitAmountTextChanging(value);
            if (!Unchanged()) return;
            OnLimitAmountTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LimitAmountText));
            if (!Unchanged()) return;
            _limitAmountText = value;
            OnLimitAmountTextChanged(value);
            if (!Published()) return;
            OnLimitAmountTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LimitAmountText));
        }
    }
    partial void OnLimitAmountTextChanging(string value);
    partial void OnLimitAmountTextChanging(string oldValue, string newValue);
    partial void OnLimitAmountTextChanged(string value);
    partial void OnLimitAmountTextChanged(string oldValue, string newValue);

    [ObservableProperty]
    private Frequency _frequency = Frequency.Monthly;

    public IReadOnlyList<Frequency> AvailableFrequencies { get; } = Enum.GetValues<Frequency>();

    [ObservableProperty]
    private Currency _currency = Currency.INR;

    public IReadOnlyList<Currency> AvailableCurrencies { get; } = Enum.GetValues<Currency>();

    [ObservableProperty]
    private DateTimeOffset _startDate;

    [ObservableProperty]
    private bool _hasEndDate;

    [ObservableProperty]
    private DateTimeOffset _endDate;

    private bool _isSaving;

    // Same original editor turn before every borrowed hook and before backing commit.
    public bool IsSaving
    {
        get => _isSaving;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isSaving, value)) return;
            var oldValue = _isSaving;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isSaving, oldValue);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isSaving, value);
            OnIsSavingChanging(value);
            if (!Unchanged()) return;
            OnIsSavingChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsSaving));
            if (!Unchanged()) return;
            _isSaving = value;
            OnIsSavingChanged(value);
            if (!Published()) return;
            OnIsSavingChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsSaving));
            if (!Published()) return;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }
    partial void OnIsSavingChanging(bool value);
    partial void OnIsSavingChanging(bool oldValue, bool newValue);
    partial void OnIsSavingChanged(bool value);
    partial void OnIsSavingChanged(bool oldValue, bool newValue);

    private string _statusText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string StatusText
    {
        get => OriginalSubmissionOutcomeText is { Length: > 0 } outcome
            ? string.IsNullOrEmpty(_statusText) || string.Equals(outcome, _statusText, StringComparison.Ordinal)
                ? outcome : outcome + Environment.NewLine + _statusText
            : _statusText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_statusText, value)) return;
            var oldValue = _statusText;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_statusText, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_statusText, value);
            OnStatusTextChanging(value);
            if (!Unchanged()) return;
            OnStatusTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(StatusText));
            if (!Unchanged()) return;
            _statusText = value;
            OnStatusTextChanged(value);
            if (!Published()) return;
            OnStatusTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(StatusText));
        }
    }
    partial void OnStatusTextChanging(string value);
    partial void OnStatusTextChanging(string oldValue, string newValue);
    partial void OnStatusTextChanged(string value);
    partial void OnStatusTextChanged(string oldValue, string newValue);

    /// <summary>Available categories for budget assignment.</summary>
    public ObservableCollection<TransactionCategoryChoice> AvailableCategories { get; private set; } = new();

    [ObservableProperty]
    private TransactionCategoryChoice? _selectedCategory;

    public AddEditBudgetViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBudgetService budgetService,
        TimeProvider timeProvider,
        IAppWorkLifetime work,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        IAppLockState? recoveryLockState = null,
        [FromKeyedServices(FormRecoveryKind.Budget)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
    {
        _formRecoveryStores = formRecoveryStores;
        _recoveryRetentionScope = recoveryRetentionScope;
        if (recoveryRetentionScope is not null)
        {
            if (recoveryRetentionScope.MaximumUnresolvedFrames != 3 ||
                recoveryRetentionScope.MaximumAcknowledgedHistory != 1 || formRecoveryStores is null)
                throw new ArgumentException("The original Budget C3/H1 family is required.", nameof(recoveryRetentionScope));
            _recoveryHistoryUseIdentity = recoveryRetentionScope.CreateHistoryUseIdentity(formRecoveryStores);
        }
        _formRecoveryLock = recoveryLockState;
        _navigationService = navigationService;
        _budgetService = budgetService;
        _work = work ?? throw new ArgumentNullException(nameof(work));
        _categoryPresentation = categoryPresentation;
        foreach (var choice in TransactionCategoryChoiceLoader.CreateDefaults(
                     TransactionType.Expense,
                     BudgetCategoryPolicy.SupportedKeys))
        {
            AvailableCategories.Add(choice);
        }

        var now = timeProvider.GetLocalNow();
        StartDate = new DateTimeOffset(now.Date, now.Offset);
        _defaultStartDate = StartDate;
        EndDate = StartDate.AddMonths(1);
        SelectedCategory = AvailableCategories.FirstOrDefault();
    }

    private bool IsCurrentVisit(long ordinal, PresentationVisitSnapshot visit)
        => ordinal == _visitOrdinal && _visit.IsCurrent(visit);

    public override async Task OnNavigatedToAsync()
    {
        var oldVisit = _visit.Capture();
        var ordinal = ++_visitOrdinal;
        _isActive = false;
        var cleanup = new PresentationCleanup();
        DetachCurrentRecovery(cleanup);
        if (cleanup.FailureCount != 0)
        {
            if (_visit.Version == oldVisit.Version && _visit.Token == oldVisit.Token) cleanup.Attempt(_visit.Leave);
            cleanup.ThrowIfFailed();
        }
        if (ordinal != _visitOrdinal) return;
        PresentationVisitSnapshot visit = default;
        try
        {
            _visit.Enter();
            if (ordinal != _visitOrdinal) return;
            visit = _visit.Capture();
            if (_recoveryRetentionScope is not null)
                _recoveryHistoryUseIdentity = _recoveryRetentionScope.CreateHistoryUseIdentity(_formRecoveryStores!);
            IsSaving = false;
            if (ordinal != _visitOrdinal || !_visit.IsCurrent(visit)) return;
            var preserve = string.IsNullOrWhiteSpace(Category) ? [] : new[] { Category };
            var choices = await TransactionCategoryChoiceLoader.LoadAsync(_categoryPresentation,
                TransactionType.Expense, preserve, BudgetCategoryPolicy.SupportedKeys, visit.Token);
            if (!IsCurrentVisit(ordinal, visit)) return;
            var next = new ObservableCollection<TransactionCategoryChoice>(choices);
            var prior = AvailableCategories;
            var oldSelected = SelectedCategory; var oldCategory = Category;
            var selected = next.FirstOrDefault(choice => choice.Key == oldCategory) ?? next.FirstOrDefault();
            OnPropertyChanging(nameof(AvailableCategories));
            if (!IsCurrentVisit(ordinal, visit) || !ReferenceEquals(AvailableCategories, prior) ||
                !ReferenceEquals(SelectedCategory, oldSelected) || Category != oldCategory) return;
            OnPropertyChanging(nameof(SelectedCategory));
            if (!IsCurrentVisit(ordinal, visit) || !ReferenceEquals(AvailableCategories, prior) ||
                !ReferenceEquals(SelectedCategory, oldSelected) || Category != oldCategory) return;
#pragma warning disable MVVMTK0034
            AvailableCategories = next; _selectedCategory = selected;
            _category = selected?.Key ?? oldCategory;
#pragma warning restore MVVMTK0034
            _isActive = true;
            foreach (var name in new[] { nameof(AvailableCategories), nameof(SelectedCategory), nameof(Category) })
            {
                if (!IsCurrentVisit(ordinal, visit) || !ReferenceEquals(AvailableCategories, next)) return;
                OnPropertyChanged(name);
            }
            if (IsCurrentVisit(ordinal, visit) && ReferenceEquals(AvailableCategories, next)) prior.Clear();
            if (IsCurrentVisit(ordinal, visit)) SaveCommand.NotifyCanExecuteChanged();
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception error)
        {
            var failed = new PresentationCleanup(error);
            if (ordinal == _visitOrdinal)
            {
                _isActive = false;
                DetachCurrentRecovery(failed);
                if (_visit.Version == visit.Version && _visit.Token == visit.Token) failed.Attempt(_visit.Leave);
            }
            failed.ThrowIfFailed();
        }

    }

    public override Task OnNavigatedFromAsync()
    {
        var newCategories = new ObservableCollection<TransactionCategoryChoice>();
        var oldCategories = AvailableCategories;
        var oldVisit = _visit.Capture(); var ordinal = ++_visitOrdinal;
        var oldAdapter = _draftRecovery; var oldSession = _rawRecovery;
        _isActive = false; _draftRecovery = null; _rawRecovery = null; _saveIntake = null;
        _originalMutations.Clear(); // Captured original producers/issued readers retain their owners.
#pragma warning disable MVVMTK0034 // Retire ordinary privacy before any borrowed callback.
        _editingId = null; _selectedCategory = null; _category = string.Empty;
        _limitAmount = 0m; _limitAmountText = "0"; _currency = Currency.INR; _frequency = Frequency.Monthly;
        _startDate = _defaultStartDate; _endDate = _defaultStartDate.AddMonths(1); _hasEndDate = false;
        _statusText = string.Empty; _isSaving = false;
        AvailableCategories = newCategories;
#pragma warning restore MVVMTK0034
        var cleanup = new PresentationCleanup();
        RetireDraftCommands(oldAdapter, oldSession, ordinal, cleanup);
        if (_visit.Version == oldVisit.Version && _visit.Token == oldVisit.Token) cleanup.Attempt(_visit.Leave);
        if (ordinal == _visitOrdinal) cleanup.Attempt(oldCategories.Clear);
        foreach (var name in new[] { nameof(EditingId), nameof(IsEditing), nameof(Title), nameof(SelectedCategory), nameof(Category), nameof(LimitAmount), nameof(LimitAmountText), nameof(Currency), nameof(Frequency), nameof(StartDate), nameof(EndDate), nameof(HasEndDate), nameof(StatusText), nameof(IsSaving), nameof(AvailableCategories) })
        {
            if (ordinal != _visitOrdinal) break;
            cleanup.Attempt(() => OnPropertyChanged(name));
        }
        if (ordinal == _visitOrdinal) cleanup.Attempt(SaveCommand.NotifyCanExecuteChanged);
        cleanup.ThrowIfFailed(); return Task.CompletedTask;
    }

    [RelayCommand]
    private void SelectCategory(string category)
    {
        Category = category;
    }

    partial void OnSelectedCategoryChanged(TransactionCategoryChoice? value)
    {
        if (value is not null && Category != value.Key)
            Category = value.Key;
    }

    partial void OnCategoryChanged(string value)
    {
        var choice = AvailableCategories.FirstOrDefault(item => item.Key == value);
        if (choice is not null && SelectedCategory != choice)
            SelectedCategory = choice;
    }

    partial void OnLimitAmountChanged(decimal value)
    {
        var text = value.ToString("0.##", CultureInfo.InvariantCulture);
        if (LimitAmountText != text)
            LimitAmountText = text;
    }

    public void ConfigureForEdit(
        Guid id,
        string category,
        decimal limitAmount,
        Currency currency,
        Frequency frequency,
        DateOnly startDate,
        DateOnly? endDate)
    {
        var choice = AvailableCategories.FirstOrDefault(item => item.Key == category);
        if (choice is null)
        {
            choice = new TransactionCategoryChoice(
                category,
                Kanakkupilla.Application.Config.CategoryThemeConfig.GetTheme(category).DisplayName);
            AvailableCategories.Add(choice);
        }

        EditingId = id;
        Category = category;
        SelectedCategory = choice;
        LimitAmount = limitAmount;
        LimitAmountText = limitAmount.ToString("0.##", CultureInfo.InvariantCulture);
        Currency = currency;
        Frequency = frequency;
        StartDate = ToDateTimeOffset(startDate, StartDate.Offset);
        HasEndDate = endDate.HasValue;
        EndDate = ToDateTimeOffset(endDate ?? startDate.AddMonths(1), StartDate.Offset);
    }

    private bool CanSaveSubmission => _isActive && !IsSaving &&
        _saveIntake is null && !HasEnteredSubmission;

    // Replacement for SaveAsync; the callback UI body includes intake finalization.
    [RelayCommand(CanExecute = nameof(CanSaveSubmission), AllowConcurrentExecutions = true)]
    private Task SaveAsync()
    {
        if (!_isActive || IsSaving || HasEnteredSubmission) return Task.CompletedTask;
        if (UsesOwnedRecovery) return RunOwnedSaveCommand();
        var visit = _visit.Capture(); var ordinal = _visitOrdinal;
        if (!_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit)) return Task.CompletedTask;
        var raw = CaptureRawRecoveryInput();
        if (!_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit)) return Task.CompletedTask;
        var entry = new TaskCompletionSource();
        var observation = new OriginalActionFullTaskObserver();
        LastOriginalFullTaskObservation = observation;
        observation.Start(_work);
        if (!observation.HasObserverAdmission) return observation.RejectAdmissionAsync();
        Task? envelope = null;
        Task? uiBody = null;
        async Task EnterUiBodyAsync()
        {
            await entry.Task;
            await RunAdmittedSaveBodyAsync(envelope!, uiBody!, observation, visit, ordinal, raw);
        }
        Task Produce(CancellationToken stopping)
        {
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
            if (uiBody is not null) return uiBody;
            throw;
        }
        entry.TrySetResult();
        return envelope;
    }

    private async Task RunAdmittedSaveBodyAsync(Task envelope, Task uiBody, OriginalActionFullTaskObserver observation,
        PresentationVisitSnapshot visit, long ordinal, BudgetFormRawInput raw)
    {
        if (_work.IsClosing || !_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit) || IsSaving || HasEnteredSubmission || _saveIntake is not null) return;
        var intake = new object();
        _saveIntake = intake;
        OriginalBudgetMutation? context = null;
        FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
        Task? saveBody = null;
        Exception? bodyFailure = null;
        try
        {
            if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session)
                || _work.IsClosing || IsSaving || !ReferenceEquals(_saveIntake, intake)) return;
            custody = FormRecoveryActions<BudgetFormRawInput>.RetainOriginalActionWork(session, raw, observation, envelope, uiBody);
            LastOriginalActionCustody = custody;
            var originalSnapshot = session.Current;
            context = new OriginalBudgetMutation(session, raw, _budgetService, visit, ordinal)
            {
                OriginalTask = envelope,
                OriginalUiBodyTask = uiBody,
                FullTaskObservation = observation,
            };
            custody.AttachActionReceiver(context);
            observation.BindOwner(error => context.Keep(error, propagateReportFailure: true));
            if (!_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit) ||
                !ReferenceEquals(_saveIntake, intake) || !ReferenceEquals(_rawRecovery, session) ||
                !session.TryGetCurrent(out var stillCurrent) || !ReferenceEquals(stillCurrent, originalSnapshot)) return;
            _originalMutations.Add(context);
            context.Action = session.CaptureSubmission(context);
            custody.AttachActionFrame(context.Action);
            var publication = new TaskCompletionSource<Exception?>();
            Exception? publicationFailure = null;
            try
            {
                saveBody = RunOriginalSaveAsync(context, publication.Task);
                session.RetainActionTask(context.Action, envelope);
                if (context.Action.FirstFailure is { } first)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                if (context.Action.BookkeepingFailure is { } bookkeeping)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bookkeeping).Throw();
                if (context.Action.ArchiveFailure is { } archive)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(archive).Throw();
                if (!ReferenceEquals(context.Action.ActualFullTask, envelope)
                    || context.Action.FirstConflictingTask is not null)
                    throw new InvalidOperationException("Original budget action publication remains held.");
            }
            catch (Exception failure)
            {
                publicationFailure = failure;
                custody.RetainCaughtActionFailure(failure);
                context.Keep(failure);
            }
            finally { publication.TrySetResult(publicationFailure); }
            if (saveBody is not null) await saveBody;
            else if (publicationFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(publicationFailure).Throw();
        }
        catch (Exception failure)
        {
            bodyFailure = failure;
            custody?.RetainCaughtActionFailure(failure); // Before supplemental reporting or reentry.
            if (saveBody is null) context?.Keep(failure);
            throw;
        }
        finally
        {
            if (ReferenceEquals(_saveIntake, intake))
            {
                _saveIntake = null;
                if (_isActive && ordinal == _visitOrdinal && _visit.IsCurrent(visit))
                {
                    try { SaveCommand.NotifyCanExecuteChanged(); }
                    catch (Exception cleanup)
                    {
                        if (context is not null)
                        {
                            context.Keep(cleanup); context.MustThrow = true; context.ThrowFailures();
                        }
                        if (bodyFailure is not null && !ReferenceEquals(bodyFailure, cleanup))
                            throw new AggregateException(bodyFailure, cleanup);
                        throw;
                    }
                }
            }
        }
    }

    private bool IsCurrent(OriginalBudgetMutation context)
        => !_work.IsClosing && _isActive && context.VisitOrdinal == _visitOrdinal && _visit.IsCurrent(context.Visit);

    private async Task<OriginalUiActionDecision> RunOriginalSaveAsync(OriginalBudgetMutation context, Task<Exception?> entry)
    {
        var decision = new OriginalUiActionDecision(OriginalUiActionDecisionKind.HeldOrUnresolved);
        try
        {
            var publicationFailure = await entry;
            if (publicationFailure is not null) throw publicationFailure;
            decision = await SaveSubmittedAsync(context);
        }
        catch (Exception failure) { MarkOriginalUnknown(context); context.Keep(failure); context.MustThrow = true; }
        finally
        {
            if (IsCurrent(context))
            {
                try { IsSaving = false; }
                catch (Exception cleanup) { context.Keep(cleanup); context.MustThrow = true; }
            }
            if (IsCurrent(context))
            {
                try { OnPropertyChanged(nameof(StatusText)); }
                catch (Exception cleanup) { context.Keep(cleanup); context.MustThrow = true; }
            }
        }
        context.ThrowFailures();
        return decision;
    }

    private async Task<OriginalUiActionDecision> SaveSubmittedAsync(OriginalBudgetMutation context)
    {
        if (!IsCurrent(context)) return NormalSaveDecision(context);
        var validation = Validate(context.Raw, out var parsed);
        context.ParsedInput = parsed; // Before any cached-value, status or saving publication.
        if (parsed is not null)
        {
            LimitAmount = parsed.LimitAmount;
            if (!IsCurrent(context)) return NormalSaveDecision(context);
        }
        StatusText = validation;
        if (!IsCurrent(context) || !string.IsNullOrWhiteSpace(validation)) return NormalSaveDecision(context);
        IsSaving = true;
        if (!IsCurrent(context)) return NormalSaveDecision(context);
        object? returned;
        try
        {
            BeginOriginalDomain(context);
            if (parsed!.EditingId.HasValue)
            {
                var child = context.OriginalService.UpdateAsync(
                    parsed.EditingId.Value, parsed.LimitAmount, parsed.Frequency, parsed.EndDate);
                RetainOriginalDomain(context, child);
                await child;
                returned = null;
            }
            else
            {
                var child = context.OriginalService.AddAsync(parsed.Category, parsed.LimitAmount,
                    parsed.Frequency, parsed.Currency, parsed.StartDate, parsed.EndDate);
                RetainOriginalDomain(context, child);
                returned = await child;
            }
        }
        catch (Exception failure) when (IsHandledBudgetFailure(failure))
        {
            MarkOriginalUnknown(context);
            context.Keep(failure);
            if (IsCurrent(context))
            {
                var message = failure.Message;
                if (IsCurrent(context)) StatusText = message;
            }
            return NormalSaveDecision(context);
        }
        if (context.VisitOrdinal == _visitOrdinal) _knownReturnOrdinal = context.VisitOrdinal;
        context.Returned(returned); // Genuine child return, before fallible presentation/cleanup.
        try { if (IsCurrent(context)) ReturnToPreviousScreen(); }
        catch (Exception failure) when (IsHandledBudgetFailure(failure))
        {
            MarkOriginalUnknown(context);
            context.Keep(failure);
            if (IsCurrent(context))
            {
                var message = failure.Message;
                if (IsCurrent(context)) StatusText = message;
            }
        }
        return NormalSaveDecision(context);
    }

    private static OriginalUiActionDecision NormalSaveDecision(OriginalBudgetMutation context)
        => new(context.DomainInvocationEntered
            ? context.OriginalReturnObserved ? OriginalUiActionDecisionKind.DomainReturned : OriginalUiActionDecisionKind.HeldOrUnresolved
            : OriginalUiActionDecisionKind.NormalBeforeDomain);

    private static bool IsHandledBudgetFailure(Exception failure)
        => failure is ArgumentException or InvalidOperationException or KeyNotFoundException;

    [RelayCommand]
    private void Cancel()
    {
        ReturnToPreviousScreen();
    }

    private void ReturnToPreviousScreen()
    {
        if (_visit.IsCurrent(_visit.Capture()))
            _navigationService.GoBackOrNavigateAndClear<DashboardViewModel>();
    }

    private static string Validate(BudgetFormRawInput raw, out SubmittedBudgetRequest? parsed)
    {
        parsed = null;
        if (!raw.HasSelectedCategory || string.IsNullOrWhiteSpace(raw.Category))
            return "Choose a budget category.";

        var normalizedLimit = raw.LimitAmountText!.Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(normalizedLimit, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedLimit))
            return "Enter a valid budget amount.";
        if (parsedLimit <= 0)
            return "Enter a budget amount greater than zero.";

        var startDate = DateOnly.FromDateTime(raw.StartDate.DateTime);
        var endDate = DateOnly.FromDateTime(raw.EndDate.DateTime);
        if (raw.HasEndDate && endDate < startDate)
            return "The end date cannot be before the start date.";

        parsed = new(raw.EditingId, raw.Category!, parsedLimit, raw.Frequency, raw.Currency,
            startDate, raw.HasEndDate ? endDate : null);
        return string.Empty;
    }

    private static DateTimeOffset ToDateTimeOffset(DateOnly date, TimeSpan offset)
        => new(date.ToDateTime(TimeOnly.MinValue), offset);
}
