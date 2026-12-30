using Innvt.Framework.Avalonia.Presentation;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Recovery;
using Innvt.Framework.Core.Recovery;
using Innvt.Framework.Abstractions.Recovery;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Adds or edits one local savings goal definition.</summary>
public partial class AddEditGoalViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IGoalService _goalService;
    private readonly IAppWorkLifetime _work;
    private readonly ILocalizationService? _localizationService;
    private readonly PresentationVisit _visit = new();
    private readonly DateTimeOffset _defaultStartDate;

    private bool _isActive = true; // Original direct construction owns the initial visit.
    private long _visitOrdinal;
    private object? _saveIntake;
    private FormRecoverySession<GoalFormRawInput>? _rawRecovery;
    private readonly List<OriginalGoalMutation> _originalMutations = new();

    private OriginalGoalMutation? CurrentMutation => _isActive ? _originalMutations.LastOrDefault() : null;
    public FormRecoverySnapshot<GoalFormRawInput>? CurrentRawRecovery => UsesOwnedRecovery
        ? throw new InvalidOperationException("An issued original snapshot borrow is required.") : _isActive ? _rawRecovery?.Current : null;
    public OriginalGoalMutation? LastOriginalMutation => LegacyRecoveryDiagnostic(CurrentMutation);
    public Task? LastOriginalMutationTask => LegacyRecoveryDiagnostic(CurrentMutation?.OriginalTask);
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<GoalFormRawInput>.OriginalWork? LastOriginalActionCustody { get; private set; }
    internal bool HasDraftRecoveryAdapter => _draftRecovery is not null;
    public Task? LastOriginalDomainTask => LegacyRecoveryDiagnostic(CurrentMutation?.DomainTask);
    public object? LastOriginalDomainReturn => LegacyRecoveryDiagnostic(CurrentMutation?.ActualReturnedValue);
    public FormRecoverySession<GoalFormRawInput>.OriginalAction? LastOriginalAction => LegacyRecoveryDiagnostic(CurrentMutation?.Action);

    public GoalFormRawInput CaptureRawRecoveryInput()
    {
        var template = SelectedTemplate;
        return new(EditingId, Name, template?.Key, template?.DisplayName, template?.IconKey,
            TargetAmountText, TargetAmount, ManualSavedAmountText, ManualSavedAmount,
            Currency, StartDate, HasTargetDate, TargetDate, IconKey);
    }

    public FormRecoverySnapshot<GoalFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        var visit = _visit.Capture();
        var ordinal = _visitOrdinal;
        if (_work.IsClosing || !_isActive || !_visit.IsCurrent(visit))
            throw new InvalidOperationException("The goal editor visit is inactive.");
        var raw = CaptureRawRecoveryInput();
        if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session))
            throw new InvalidOperationException("The original goal editor input is no longer current.");
        return session.Current;
    }

    private FormRecoverySession<GoalFormRawInput> AcceptRawRecoveryInput(GoalFormRawInput raw)
    {
        var visit = _visit.Capture();
        var ordinal = _visitOrdinal;
        if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session))
            throw new InvalidOperationException("The original goal editor input is no longer current.");
        return session;
    }

    private bool TryAcceptRawRecoveryInput(PresentationVisitSnapshot visit, long ordinal,
        GoalFormRawInput raw, [NotNullWhen(true)] out FormRecoverySession<GoalFormRawInput>? session)
    {
        session = null;
        if (_work.IsClosing || !_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit)) return false;
        var expected = _rawRecovery;
        if (expected is not null)
        {
            if (UsesOwnedRecovery) expected.AcceptOwnedInput(raw);
            else expected.AcceptInput(raw);
            session = expected;
            return true;
        }

        // The injected factory may navigate, publish a newer session, close work or change input.
        // Compare visible input across the callback; restored labels/icons can be historical.
        var visibleBefore = CaptureRawRecoveryInput();
        var store = CreateDraftStore();
        if (_work.IsClosing || !_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit)
            || !ReferenceEquals(_rawRecovery, expected)) return false;
        var visibleAfter = CaptureRawRecoveryInput();
        if (visibleAfter != visibleBefore
            || !visibleAfter.StartDate.EqualsExact(visibleBefore.StartDate)
            || !visibleAfter.TargetDate.EqualsExact(visibleBefore.TargetDate))
            return false;

        session = _recoveryRetentionScope is null ? new(this, raw, store) :
            new(this, raw, store, long.MaxValue, new FormRecoveryRetentionPolicy(3, 1),
                _recoveryRetentionScope, _formRecoveryStores!, _recoveryHistoryUseIdentity!); // Legacy construction has no external callbacks.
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

    public sealed record SubmittedGoalRequest(Guid? EditingId, string Name,
        decimal TargetAmount, decimal ManualSavedAmount, Currency Currency,
        DateOnly EditorStartDate, DateOnly? TargetDate, string? IconKey)
    {
        public override string ToString() => "SubmittedGoalRequest (original local action)";
    }

    public sealed class OriginalGoalMutation
    {
        internal OriginalGoalMutation(FormRecoverySession<GoalFormRawInput> session,
            GoalFormRawInput raw, IGoalService service, PresentationVisitSnapshot visit, long ordinal)
        {
            Session = session; Raw = raw; OriginalService = service; Visit = visit; VisitOrdinal = ordinal;
        }
        internal FormRecoverySession<GoalFormRawInput> Session { get; }
        internal PresentationVisitSnapshot Visit { get; }
        internal long VisitOrdinal { get; }
        private readonly List<Exception> _failures = new();
        public GoalFormRawInput Raw { get; }
        public IGoalService OriginalService { get; }
        public SubmittedGoalRequest? ParsedInput { get; internal set; }
        public Task? OriginalTask { get; internal set; }
        public Task? OriginalUiBodyTask { get; internal set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        public Task? DomainTask { get; internal set; }
        internal FormRecoveryActions<GoalFormRawInput>.OriginalWork? Custody;
        internal FormRecoverySession<GoalFormRawInput>.ReturnFacts? ReturnFacts;
        internal bool DomainInvocationEntered;
        public object? ActualReturnedValue { get; private set; }
        public bool OriginalReturnObserved { get; private set; }
        public FormRecoverySession<GoalFormRawInput>.OriginalAction? Action { get; internal set; }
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
                throw new InvalidOperationException("Original goal return bookkeeping remains held.");
        }
        internal void ThrowFailures()
        {
            if (!MustThrow) return;
            if (_failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_failures[0]).Throw();
            if (_failures.Count > 1) throw new AggregateException("Original goal action remains held.", _failures);
        }
        public override string ToString() => "OriginalGoalMutation (local task facts only)";
    }

    public override string Title => IsEditing
        ? Localize("Goal.Edit", "Edit Goal")
        : Localize("Goal.Add", "Add Goal");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    [NotifyPropertyChangedFor(nameof(AreTemplatesVisible))]
    [NotifyPropertyChangedFor(nameof(Title))]
    private Guid? _editingId;

    public bool IsEditing => EditingId.HasValue;
    public bool AreTemplatesVisible => !IsEditing;

    public IReadOnlyList<GoalTemplateOption> Templates { get; }

    [ObservableProperty]
    private GoalTemplateOption? _selectedTemplate;

    [ObservableProperty]
    private string _name = string.Empty;

    private decimal _targetAmount;

    // Same original editor turn before every borrowed hook and before backing commit.
    public decimal TargetAmount
    {
        get => _targetAmount;
        set
        {
            if (EqualityComparer<decimal>.Default.Equals(_targetAmount, value)) return;
            var oldValue = _targetAmount;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<decimal>.Default.Equals(_targetAmount, oldValue);
            bool Published() => Owns() && EqualityComparer<decimal>.Default.Equals(_targetAmount, value);
            OnTargetAmountChanging(value);
            if (!Unchanged()) return;
            OnTargetAmountChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TargetAmount));
            if (!Unchanged()) return;
            _targetAmount = value;
            OnTargetAmountChanged(value);
            if (!Published()) return;
            OnTargetAmountChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TargetAmount));
        }
    }
    partial void OnTargetAmountChanging(decimal value);
    partial void OnTargetAmountChanging(decimal oldValue, decimal newValue);
    partial void OnTargetAmountChanged(decimal value);
    partial void OnTargetAmountChanged(decimal oldValue, decimal newValue);

    private string _targetAmountText = "0";

    // Same original editor turn before every borrowed hook and before backing commit.
    public string TargetAmountText
    {
        get => _targetAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_targetAmountText, value)) return;
            var oldValue = _targetAmountText;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_targetAmountText, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_targetAmountText, value);
            OnTargetAmountTextChanging(value);
            if (!Unchanged()) return;
            OnTargetAmountTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TargetAmountText));
            if (!Unchanged()) return;
            _targetAmountText = value;
            OnTargetAmountTextChanged(value);
            if (!Published()) return;
            OnTargetAmountTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TargetAmountText));
        }
    }
    partial void OnTargetAmountTextChanging(string value);
    partial void OnTargetAmountTextChanging(string oldValue, string newValue);
    partial void OnTargetAmountTextChanged(string value);
    partial void OnTargetAmountTextChanged(string oldValue, string newValue);

    private decimal _manualSavedAmount;

    // Same original editor turn before every borrowed hook and before backing commit.
    public decimal ManualSavedAmount
    {
        get => _manualSavedAmount;
        set
        {
            if (EqualityComparer<decimal>.Default.Equals(_manualSavedAmount, value)) return;
            var oldValue = _manualSavedAmount;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<decimal>.Default.Equals(_manualSavedAmount, oldValue);
            bool Published() => Owns() && EqualityComparer<decimal>.Default.Equals(_manualSavedAmount, value);
            OnManualSavedAmountChanging(value);
            if (!Unchanged()) return;
            OnManualSavedAmountChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ManualSavedAmount));
            if (!Unchanged()) return;
            _manualSavedAmount = value;
            OnManualSavedAmountChanged(value);
            if (!Published()) return;
            OnManualSavedAmountChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ManualSavedAmount));
        }
    }
    partial void OnManualSavedAmountChanging(decimal value);
    partial void OnManualSavedAmountChanging(decimal oldValue, decimal newValue);
    partial void OnManualSavedAmountChanged(decimal value);
    partial void OnManualSavedAmountChanged(decimal oldValue, decimal newValue);

    private string _manualSavedAmountText = "0";

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ManualSavedAmountText
    {
        get => _manualSavedAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_manualSavedAmountText, value)) return;
            var oldValue = _manualSavedAmountText;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_manualSavedAmountText, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_manualSavedAmountText, value);
            OnManualSavedAmountTextChanging(value);
            if (!Unchanged()) return;
            OnManualSavedAmountTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ManualSavedAmountText));
            if (!Unchanged()) return;
            _manualSavedAmountText = value;
            OnManualSavedAmountTextChanged(value);
            if (!Published()) return;
            OnManualSavedAmountTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ManualSavedAmountText));
        }
    }
    partial void OnManualSavedAmountTextChanging(string value);
    partial void OnManualSavedAmountTextChanging(string oldValue, string newValue);
    partial void OnManualSavedAmountTextChanged(string value);
    partial void OnManualSavedAmountTextChanged(string oldValue, string newValue);

    [ObservableProperty]
    private Currency _currency = Currency.INR;

    public IReadOnlyList<Currency> AvailableCurrencies { get; } = Enum.GetValues<Currency>();

    [ObservableProperty]
    private DateTimeOffset _startDate;

    [ObservableProperty]
    private bool _hasTargetDate;

    [ObservableProperty]
    private DateTimeOffset _targetDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayIconKey))]
    private string? _iconKey;

    public string DisplayIconKey => IconKey ?? "IconSaving";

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

    public AddEditGoalViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IGoalService goalService,
        TimeProvider timeProvider,
        IAppWorkLifetime work,
        ILocalizationService? localizationService = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        IAppLockState? recoveryLockState = null,
        [FromKeyedServices(FormRecoveryKind.Goal)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
    {
        _formRecoveryStores = formRecoveryStores;
        _recoveryRetentionScope = recoveryRetentionScope;
        if (recoveryRetentionScope is not null)
        {
            if (recoveryRetentionScope.MaximumUnresolvedFrames != 3 ||
                recoveryRetentionScope.MaximumAcknowledgedHistory != 1 || formRecoveryStores is null)
                throw new ArgumentException("The original Goal C3/H1 family is required.", nameof(recoveryRetentionScope));
            _recoveryHistoryUseIdentity = recoveryRetentionScope.CreateHistoryUseIdentity(formRecoveryStores);
        }
        _formRecoveryLock = recoveryLockState;
        _navigationService = navigationService;
        _goalService = goalService;
        _work = work ?? throw new ArgumentNullException(nameof(work));
        _localizationService = localizationService;
        Templates = GoalTemplateCatalog.Create(localizationService);
        var now = timeProvider.GetLocalNow();
        StartDate = new DateTimeOffset(now.Date, now.Offset);
        _defaultStartDate = StartDate;
        TargetDate = StartDate.AddYears(1);
    }

    partial void OnTargetAmountChanged(decimal value)
    {
        var text = value.ToString("0.##", CultureInfo.InvariantCulture);
        if (TargetAmountText != text)
            TargetAmountText = text;
    }

    partial void OnManualSavedAmountChanged(decimal value)
    {
        var text = value.ToString("0.##", CultureInfo.InvariantCulture);
        if (ManualSavedAmountText != text)
            ManualSavedAmountText = text;
    }

    partial void OnSelectedTemplateChanged(GoalTemplateOption? value)
    {
        if (value is null || IsEditing)
            return;

        var ordinal = _visitOrdinal;
        var visit = _visit.Capture();
        Name = value.DisplayName;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        IconKey = value.IconKey;
    }

    public void ConfigureForEdit(
        Guid id,
        string name,
        decimal targetAmount,
        decimal manualSavedAmount,
        Currency currency,
        DateOnly startDate,
        DateOnly? targetDate,
        string? iconKey)
    {
        // Navigation configures before entering; an unchanged inactive entry is legitimate too.
        var ordinal = _visitOrdinal;
        var visit = _visit.Capture();
        EditingId = id;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        SelectedTemplate = null;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        Name = name;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        TargetAmount = targetAmount;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        TargetAmountText = targetAmount.ToString("0.##", CultureInfo.InvariantCulture);
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        ManualSavedAmount = manualSavedAmount;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        ManualSavedAmountText = manualSavedAmount.ToString("0.##", CultureInfo.InvariantCulture);
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        Currency = currency;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        StartDate = ToDateTimeOffset(startDate, StartDate.Offset);
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        HasTargetDate = targetDate.HasValue;
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        TargetDate = ToDateTimeOffset(targetDate ?? startDate.AddYears(1), StartDate.Offset);
        if (!StillOwnsSetterVisit(ordinal, visit)) return;
        IconKey = iconKey;
    }

    // Equality records only the original setter-chain entry identity, never admission authority.
    private bool StillOwnsSetterVisit(long ordinal, PresentationVisitSnapshot visit)
        => ordinal == _visitOrdinal && _visit.Capture() == visit;

    public override Task OnNavigatedToAsync()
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
        if (ordinal != _visitOrdinal) return Task.CompletedTask;
        PresentationVisitSnapshot visit = default;
        try
        {
            _visit.Enter();
            if (ordinal != _visitOrdinal) return Task.CompletedTask;
            visit = _visit.Capture();
            if (_recoveryRetentionScope is not null)
                _recoveryHistoryUseIdentity = _recoveryRetentionScope.CreateHistoryUseIdentity(_formRecoveryStores!);
            IsSaving = false;
            if (ordinal != _visitOrdinal || !_visit.IsCurrent(visit)) return Task.CompletedTask;
            StatusText = string.Empty;
            if (ordinal == _visitOrdinal && _visit.IsCurrent(visit))
            {
                _isActive = true;
                SaveCommand.NotifyCanExecuteChanged();
            }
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
        return Task.CompletedTask;
    }

    public override Task OnNavigatedFromAsync()
    {

        var oldVisit = _visit.Capture(); var ordinal = ++_visitOrdinal;
        var oldAdapter = _draftRecovery; var oldSession = _rawRecovery;
        _isActive = false; _draftRecovery = null; _rawRecovery = null; _saveIntake = null;
        _originalMutations.Clear(); // Captured original producers/issued readers retain their owners.
#pragma warning disable MVVMTK0034 // Retire ordinary privacy before any borrowed callback.
        _editingId = null; _selectedTemplate = null; _name = string.Empty;
        _targetAmount = 0m; _manualSavedAmount = 0m; _targetAmountText = _manualSavedAmountText = "0";
        _iconKey = null; _currency = Currency.INR; _startDate = _defaultStartDate;
        _targetDate = _defaultStartDate.AddYears(1); _hasTargetDate = false; _statusText = string.Empty; _isSaving = false;
#pragma warning restore MVVMTK0034
        var cleanup = new PresentationCleanup();
        RetireDraftCommands(oldAdapter, oldSession, ordinal, cleanup);
        if (_visit.Version == oldVisit.Version && _visit.Token == oldVisit.Token) cleanup.Attempt(_visit.Leave);

        foreach (var name in new[] { nameof(EditingId), nameof(IsEditing), nameof(AreTemplatesVisible), nameof(Title), nameof(SelectedTemplate), nameof(Name), nameof(TargetAmount), nameof(ManualSavedAmount), nameof(TargetAmountText), nameof(ManualSavedAmountText), nameof(IconKey), nameof(DisplayIconKey), nameof(Currency), nameof(StartDate), nameof(TargetDate), nameof(HasTargetDate), nameof(StatusText), nameof(IsSaving) })
        {
            if (ordinal != _visitOrdinal) break;
            cleanup.Attempt(() => OnPropertyChanged(name));
        }
        if (ordinal == _visitOrdinal) cleanup.Attempt(SaveCommand.NotifyCanExecuteChanged);
        cleanup.ThrowIfFailed(); return Task.CompletedTask;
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
        PresentationVisitSnapshot visit, long ordinal, GoalFormRawInput raw)
    {
        if (_work.IsClosing || !_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit) || IsSaving || HasEnteredSubmission || _saveIntake is not null) return;
        var intake = new object();
        _saveIntake = intake;
        OriginalGoalMutation? context = null;
        FormRecoveryActions<GoalFormRawInput>.OriginalWork? custody = null;
        Task? saveBody = null;
        Exception? bodyFailure = null;
        try
        {
            if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session)
                || _work.IsClosing || IsSaving || !ReferenceEquals(_saveIntake, intake)) return;
            custody = FormRecoveryActions<GoalFormRawInput>.RetainOriginalActionWork(session, raw, observation, envelope, uiBody);
            LastOriginalActionCustody = custody;
            var originalSnapshot = session.Current;
            context = new OriginalGoalMutation(session, raw, _goalService, visit, ordinal)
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
                    throw new InvalidOperationException("Original goal action publication remains held.");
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

    private bool IsCurrent(OriginalGoalMutation context)
        => !_work.IsClosing && _isActive && context.VisitOrdinal == _visitOrdinal && _visit.IsCurrent(context.Visit);

    private async Task<OriginalUiActionDecision> RunOriginalSaveAsync(OriginalGoalMutation context, Task<Exception?> entry)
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

    private async Task<OriginalUiActionDecision> SaveSubmittedAsync(OriginalGoalMutation context)
    {
        if (!IsCurrent(context)) return NormalSaveDecision(context);
        var validation = ValidateSubmitted(context);
        if (!IsCurrent(context)) return NormalSaveDecision(context);
        if (context.ParsedInput is { } validated)
        {
            TargetAmount = validated.TargetAmount;
            if (!IsCurrent(context)) return NormalSaveDecision(context);
            ManualSavedAmount = validated.ManualSavedAmount;
            if (!IsCurrent(context)) return NormalSaveDecision(context);
        }
        StatusText = validation;
        if (!IsCurrent(context) || !string.IsNullOrWhiteSpace(validation)) return NormalSaveDecision(context);
        IsSaving = true;
        if (!IsCurrent(context)) return NormalSaveDecision(context);
        var parsed = context.ParsedInput!;
        object? returned;
        try
        {
            BeginOriginalDomain(context);
            if (parsed.EditingId.HasValue)
            {
                var child = context.OriginalService.UpdateAsync(parsed.EditingId.Value,
                    parsed.Name, parsed.TargetAmount, parsed.TargetDate,
                    parsed.IconKey, parsed.ManualSavedAmount);
                RetainOriginalDomain(context, child);
                await child;
                returned = null; // Only the actually returned original void Task establishes this fact.
            }
            else
            {
                var child = context.OriginalService.AddAsync(parsed.Name, parsed.TargetAmount,
                    parsed.Currency, parsed.TargetDate, parsed.IconKey, parsed.ManualSavedAmount);
                RetainOriginalDomain(context, child);
                returned = await child;
            }
        }
        catch (Exception failure) when (IsHandledGoalFailure(failure))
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
        context.Returned(returned); // Before original UI/navigation/finalization can fail.
        try
        {
            if (IsCurrent(context)) ReturnToPreviousScreen();
        }
        catch (Exception failure) when (IsHandledGoalFailure(failure))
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

    private static OriginalUiActionDecision NormalSaveDecision(OriginalGoalMutation context)
        => new(context.DomainInvocationEntered
            ? context.OriginalReturnObserved ? OriginalUiActionDecisionKind.DomainReturned : OriginalUiActionDecisionKind.HeldOrUnresolved
            : OriginalUiActionDecisionKind.NormalBeforeDomain);

    private static bool IsHandledGoalFailure(Exception failure)
        => failure is ArgumentException or InvalidOperationException or KeyNotFoundException;

    [RelayCommand]
    private void Cancel()
        => ReturnToPreviousScreen();

    private void ReturnToPreviousScreen()
    {
        if (_visit.IsCurrent(_visit.Capture()))
            _navigationService.GoBackOrNavigateAndClear<DashboardViewModel>();
    }

    private string ValidateSubmitted(OriginalGoalMutation context)
    {
        var validation = ValidateSubmittedInput(context.Raw, out var parsed);
        context.ParsedInput = parsed;
        return validation;
    }

    private string ValidateSubmittedInput(GoalFormRawInput raw, out SubmittedGoalRequest? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw.Name))
            return Localize("Goal.Validation.Name", "Enter a goal name.");
        if (!TryParseAmount(raw.TargetAmountText!, out var targetAmount))
            return Localize("Goal.Validation.Target", "Enter a valid target amount.");
        if (targetAmount <= 0m)
            return Localize("Goal.Validation.TargetPositive", "Enter a target amount greater than zero.");
        if (!TryParseAmount(raw.ManualSavedAmountText!, out var manualSavedAmount))
            return Localize("Goal.Validation.Manual", "Enter a valid manual amount.");
        if (manualSavedAmount < 0m)
            return Localize("Goal.Validation.ManualNonNegative", "Manual progress cannot be negative.");
        var startDate = DateOnly.FromDateTime(raw.StartDate.DateTime);
        var targetDate = DateOnly.FromDateTime(raw.TargetDate.DateTime);
        if (raw.HasTargetDate && targetDate < startDate)
            return Localize("Goal.Validation.Date", "The target date cannot be before the goal start date.");
        parsed = new(raw.EditingId, raw.Name!, targetAmount, manualSavedAmount,
            raw.Currency, startDate, raw.HasTargetDate ? targetDate : null, raw.IconKey);
        return string.Empty;
    }

    private static bool TryParseAmount(string value, out decimal amount)
        => decimal.TryParse(
            value.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out amount);

    private static DateTimeOffset ToDateTimeOffset(DateOnly date, TimeSpan offset)
        => new(date.ToDateTime(TimeOnly.MinValue), offset);

    private string Localize(string key, string englishFallback)
        => _localizationService?.GetString(key, englishFallback) ?? englishFallback;
}
