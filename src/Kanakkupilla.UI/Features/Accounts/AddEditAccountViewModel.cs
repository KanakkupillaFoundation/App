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

/// <summary>
/// Add or edit a financial account.
/// Supports all Indian account types (Savings, Current, Wallet, FD, RD, etc.).
/// </summary>
public partial class AddEditAccountViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IAccountService _accountService;
    private readonly IAppWorkLifetime _work;
    private readonly PresentationVisit _visit = new();

    private bool _isActive = true; // Preserve the original constructor-default valid visit.
    private long _visitOrdinal;
    private object? _saveIntake;
    private FormRecoverySession<AccountFormRawInput>? _rawRecovery;
    private readonly List<OriginalAccountMutation> _originalMutations = new();

    private OriginalAccountMutation? CurrentMutation => _isActive ? _originalMutations.LastOrDefault() : null;
    public FormRecoverySnapshot<AccountFormRawInput>? CurrentRawRecovery => UsesOwnedRecovery
        ? throw new InvalidOperationException("An issued original snapshot borrow is required.") : _isActive ? _rawRecovery?.Current : null;
    public OriginalAccountMutation? LastOriginalMutation => LegacyRecoveryDiagnostic(CurrentMutation);
    public Task? LastOriginalMutationTask => LegacyRecoveryDiagnostic(CurrentMutation?.OriginalTask);
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<AccountFormRawInput>.OriginalWork? LastOriginalAccountCustody { get; private set; }
    public Task? LastOriginalDomainTask => LegacyRecoveryDiagnostic(CurrentMutation?.DomainTask);
    public object? LastOriginalDomainReturn => LegacyRecoveryDiagnostic(CurrentMutation?.ActualReturnedValue);
    public FormRecoverySession<AccountFormRawInput>.OriginalAction? LastOriginalAction => LegacyRecoveryDiagnostic(CurrentMutation?.Action);

    /// <summary>Inert copy, including invalid text and independent cached parsed metadata.</summary>
    public AccountFormRawInput CaptureRawRecoveryInput()
        => new(EditingId, Name, AccountType, SelectedAccountTypeChoice?.Value,
            SelectedAccountTypeChoice?.Label, InitialBalanceText, InitialBalance, Currency);

    public FormRecoverySnapshot<AccountFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        var visit = _visit.Capture();
        var ordinal = _visitOrdinal;
        var raw = CaptureRawRecoveryInput();
        if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session))
            throw new InvalidOperationException("The original account editor input is no longer current.");
        return session.Current;
    }

    private FormRecoverySession<AccountFormRawInput> AcceptRawRecoveryInput(AccountFormRawInput raw)
    {
        var visit = _visit.Capture();
        var ordinal = _visitOrdinal;
        if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session))
            throw new InvalidOperationException("The original account editor input is no longer current.");
        return session;
    }

    private bool TryAcceptRawRecoveryInput(PresentationVisitSnapshot visit, long ordinal,
        AccountFormRawInput raw, [NotNullWhen(true)] out FormRecoverySession<AccountFormRawInput>? session)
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
            || !ReferenceEquals(_rawRecovery, expected) || CaptureRawRecoveryInput() != visibleBefore)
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

    public sealed record SubmittedAccountRequest(Guid? EditingId, string Name, AccountType AccountType,
        decimal OpeningBalance, Currency Currency)
    {
        public override string ToString() => "SubmittedAccountRequest (original local action)";
    }

    /// <summary>Original memory/task correspondence only; no storage acknowledgement or replay.</summary>
    public sealed class OriginalAccountMutation
    {
        internal OriginalAccountMutation(FormRecoverySession<AccountFormRawInput> session,
            AccountFormRawInput raw, IAccountService service, PresentationVisitSnapshot visit, long ordinal, CultureInfo? entryCulture = null)
        {
            Session = session; Raw = raw; OriginalService = service; Visit = visit; VisitOrdinal = ordinal;
            EntryCulture = entryCulture ?? CultureInfo.ReadOnly((CultureInfo)CultureInfo.CurrentCulture.Clone());
        }
        internal FormRecoverySession<AccountFormRawInput> Session { get; }
        internal PresentationVisitSnapshot Visit { get; }
        internal long VisitOrdinal { get; }
        internal CultureInfo EntryCulture { get; }
        private readonly List<Exception> _failures = new();
        public AccountFormRawInput Raw { get; }
        public IAccountService OriginalService { get; }
        public SubmittedAccountRequest? ParsedInput { get; internal set; }
        public Task? OriginalTask { get; internal set; }
        public Task? OriginalUiBodyTask { get; internal set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        public Task? DomainTask { get; internal set; }
        internal FormRecoveryActions<AccountFormRawInput>.OriginalWork? Custody;
        internal FormRecoverySession<AccountFormRawInput>.ReturnFacts? ReturnFacts;
        internal bool DomainInvocationEntered;
        public object? ActualReturnedValue { get; private set; }
        public bool OriginalReturnObserved { get; private set; }
        public FormRecoverySession<AccountFormRawInput>.OriginalAction? Action { get; internal set; }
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
                throw new InvalidOperationException("Original account return bookkeeping remains held.");
        }
        internal void ThrowFailures()
        {
            if (!MustThrow) return;
            if (_failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_failures[0]).Throw();
            if (_failures.Count > 1) throw new AggregateException("Original account action remains held.", _failures);
        }
        public override string ToString() => "OriginalAccountMutation (local task facts only)";
    }

    public override string Title => IsEditing ? "Edit Account" : "Add Account";

    public Guid? EditingId { get; set; }
    public bool IsEditing => EditingId.HasValue;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private AccountType _accountType = AccountType.Savings;

    private decimal _initialBalance;

    // Same original editor turn before every borrowed hook and before backing commit.
    public decimal InitialBalance
    {
        get => _initialBalance;
        set
        {
            if (EqualityComparer<decimal>.Default.Equals(_initialBalance, value)) return;
            var oldValue = _initialBalance;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<decimal>.Default.Equals(_initialBalance, oldValue);
            bool Published() => Owns() && EqualityComparer<decimal>.Default.Equals(_initialBalance, value);
            OnInitialBalanceChanging(value);
            if (!Unchanged()) return;
            OnInitialBalanceChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(InitialBalance));
            if (!Unchanged()) return;
            _initialBalance = value;
            OnInitialBalanceChanged(value);
            if (!Published()) return;
            OnInitialBalanceChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(InitialBalance));
        }
    }
    partial void OnInitialBalanceChanging(decimal value);
    partial void OnInitialBalanceChanging(decimal oldValue, decimal newValue);
    partial void OnInitialBalanceChanged(decimal value);
    partial void OnInitialBalanceChanged(decimal oldValue, decimal newValue);

    private string _initialBalanceText = "0";

    // Same original editor turn before every borrowed hook and before backing commit.
    public string InitialBalanceText
    {
        get => _initialBalanceText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_initialBalanceText, value)) return;
            var oldValue = _initialBalanceText;
            var ordinal = _visitOrdinal; var visit = _visit.Capture();
            bool Owns() => ordinal == _visitOrdinal && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_initialBalanceText, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_initialBalanceText, value);
            OnInitialBalanceTextChanging(value);
            if (!Unchanged()) return;
            OnInitialBalanceTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(InitialBalanceText));
            if (!Unchanged()) return;
            _initialBalanceText = value;
            OnInitialBalanceTextChanged(value);
            if (!Published()) return;
            OnInitialBalanceTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(InitialBalanceText));
        }
    }
    partial void OnInitialBalanceTextChanging(string value);
    partial void OnInitialBalanceTextChanging(string oldValue, string newValue);
    partial void OnInitialBalanceTextChanged(string value);
    partial void OnInitialBalanceTextChanged(string oldValue, string newValue);

    [ObservableProperty]
    private Currency _currency = Currency.INR;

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

    /// <summary>All available account types for selection.</summary>
    public IReadOnlyList<AccountTypeChoice> AccountTypeChoices { get; } =
    [
        new(AccountType.Savings, "Savings"),
        new(AccountType.Current, "Current"),
        new(AccountType.Cash, "Cash"),
        new(AccountType.CreditCard, "Credit card"),
        new(AccountType.Wallet, "UPI wallet"),
        new(AccountType.FixedDeposit, "Fixed deposit"),
        new(AccountType.RecurringDeposit, "Recurring deposit"),
        new(AccountType.PostOffice, "Post office / PPF"),
        new(AccountType.ChitFund, "Chit fund"),
    ];

    [ObservableProperty]
    private AccountTypeChoice? _selectedAccountTypeChoice;

    public AddEditAccountViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService accountService,
        IAppWorkLifetime work,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        IAppLockState? recoveryLockState = null,
        [FromKeyedServices(FormRecoveryKind.Account)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
    {
        _formRecoveryStores = formRecoveryStores;
        _recoveryRetentionScope = recoveryRetentionScope;
        if (recoveryRetentionScope is not null)
        {
            if (recoveryRetentionScope.MaximumUnresolvedFrames != 3 ||
                recoveryRetentionScope.MaximumAcknowledgedHistory != 1 || formRecoveryStores is null)
                throw new ArgumentException("The original Account C3/H1 family is required.", nameof(recoveryRetentionScope));
            _recoveryHistoryUseIdentity = recoveryRetentionScope.CreateHistoryUseIdentity(formRecoveryStores);
        }
        _formRecoveryLock = recoveryLockState;
        _navigationService = navigationService;
        _accountService = accountService;
        _work = work ?? throw new ArgumentNullException(nameof(work));
        SelectedAccountTypeChoice = AccountTypeChoices.First(choice => choice.Value == AccountType);
    }

    partial void OnAccountTypeChanged(AccountType value)
    {
        var choice = AccountTypeChoices.FirstOrDefault(item => item.Value == value);
        if (choice is not null && SelectedAccountTypeChoice != choice)
            SelectedAccountTypeChoice = choice;
    }

    partial void OnSelectedAccountTypeChoiceChanged(AccountTypeChoice? value)
    {
        if (value is not null && AccountType != value.Value)
            AccountType = value.Value;
    }

    partial void OnInitialBalanceChanged(decimal value)
    {
        var ordinal = _visitOrdinal; var visit = _visit.Capture();
        var text = value.ToString("0.##", CultureInfo.CurrentCulture);
        if (ordinal != _visitOrdinal || _visit.Capture() != visit) return;
        if (InitialBalanceText != text)
            InitialBalanceText = text;
    }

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
        EditingId = null; _name = string.Empty;
        _initialBalance = 0m; _initialBalanceText = "0"; _currency = Currency.INR;
        _accountType = AccountType.Savings;
        _selectedAccountTypeChoice = AccountTypeChoices.First(choice => choice.Value == AccountType.Savings);
        _statusText = string.Empty; _isSaving = false;
#pragma warning restore MVVMTK0034
        var cleanup = new PresentationCleanup();
        RetireDraftCommands(oldAdapter, oldSession, ordinal, cleanup);
        if (_visit.Version == oldVisit.Version && _visit.Token == oldVisit.Token) cleanup.Attempt(_visit.Leave);

        foreach (var name in new[] { nameof(EditingId), nameof(Name), nameof(InitialBalance), nameof(InitialBalanceText), nameof(Currency), nameof(AccountType), nameof(SelectedAccountTypeChoice), nameof(StatusText), nameof(IsSaving) })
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
        PresentationVisitSnapshot visit, long ordinal, AccountFormRawInput raw)
    {
        if (_work.IsClosing || !_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit) || IsSaving || HasEnteredSubmission || _saveIntake is not null) return;
        var intake = new object();
        _saveIntake = intake;
        OriginalAccountMutation? context = null;
        FormRecoveryActions<AccountFormRawInput>.OriginalWork? custody = null;
        Task? saveBody = null;
        Exception? bodyFailure = null;
        try
        {
            if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out var session)
                || _work.IsClosing || IsSaving || !ReferenceEquals(_saveIntake, intake)) return;
            custody = FormRecoveryActions<AccountFormRawInput>.RetainAccountOriginalWork(
                session, raw, envelope, uiBody, observation);
            LastOriginalAccountCustody = custody;
            var originalSnapshot = session.Current;
            context = new OriginalAccountMutation(session, raw, _accountService, visit, ordinal)
            {
                OriginalTask = envelope,
                OriginalUiBodyTask = uiBody,
                FullTaskObservation = observation,
            };
            custody.AttachAccountReceiver(context);
            observation.BindOwner(error => context.Keep(error, propagateReportFailure: true));
            if (!_isActive || ordinal != _visitOrdinal || !_visit.IsCurrent(visit) ||
                !ReferenceEquals(_saveIntake, intake) || !ReferenceEquals(_rawRecovery, session) ||
                !session.TryGetCurrent(out var stillCurrent) || !ReferenceEquals(stillCurrent, originalSnapshot))
                throw new InvalidOperationException("The original account save session is no longer current.");
            _originalMutations.Add(context);
            context.Action = session.CaptureSubmission(context);
            custody.AttachAccountAction(context.Action);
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
                    throw new InvalidOperationException("Original account action publication remains held.");
            }
            catch (Exception failure) { publicationFailure = failure; context.Keep(failure); }
            finally { publication.TrySetResult(publicationFailure); }
            if (saveBody is not null) await saveBody;
            else if (publicationFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(publicationFailure).Throw();
        }
        catch (Exception failure)
        {
            bodyFailure = failure;
            custody?.RetainCaughtAccountFailure(failure); // Before supplemental reporting/reentry; context may not exist.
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

    private bool IsCurrent(OriginalAccountMutation context)
        => !_work.IsClosing && _isActive && context.VisitOrdinal == _visitOrdinal && _visit.IsCurrent(context.Visit);

    private async Task<OriginalUiActionDecision> RunOriginalSaveAsync(OriginalAccountMutation context, Task<Exception?> entry)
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

    private async Task<OriginalUiActionDecision> SaveSubmittedAsync(OriginalAccountMutation context)
    {
        if (!IsCurrent(context)) return NormalSaveDecision(context);
        var raw = context.Raw;
        var validation = string.Empty;
        if (string.IsNullOrWhiteSpace(raw.Name)) validation = "Enter an account name.";
        else if (!decimal.TryParse(raw.InitialBalanceText, NumberStyles.Number, context.EntryCulture, out var balance)
            && !decimal.TryParse(raw.InitialBalanceText, NumberStyles.Number, CultureInfo.InvariantCulture, out balance))
            validation = "Enter a valid opening balance.";
        else context.ParsedInput = new(raw.EditingId, raw.Name!, raw.AccountType, balance, raw.Currency);

        if (!IsCurrent(context)) return NormalSaveDecision(context);
        if (context.ParsedInput is not null)
        {
            InitialBalance = context.ParsedInput.OpeningBalance;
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
                var child = context.OriginalService.UpdateAsync(parsed.EditingId.Value, parsed.Name, parsed.AccountType);
                RetainOriginalDomain(context, child);
                await child;
                returned = null; // A genuinely observed Task completion, not an unset field.
            }
            else
            {
                var child = context.OriginalService.AddAsync(parsed.Name, parsed.AccountType, parsed.OpeningBalance, parsed.Currency);
                RetainOriginalDomain(context, child);
                returned = await child;
            }
        }
        catch (Exception failure) when (IsHandledAccountFailure(failure))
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
        context.Returned(returned); // Before original presentation/navigation/cleanup can fail.
        try
        {
            if (IsCurrent(context)) ReturnToPreviousScreen();
        }
        catch (Exception failure) when (IsHandledAccountFailure(failure))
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

    private static OriginalUiActionDecision NormalSaveDecision(OriginalAccountMutation context)
        => new(context.DomainInvocationEntered
            ? context.OriginalReturnObserved ? OriginalUiActionDecisionKind.DomainReturned : OriginalUiActionDecisionKind.HeldOrUnresolved
            : OriginalUiActionDecisionKind.NormalBeforeDomain);

    private static bool IsHandledAccountFailure(Exception failure)
        => failure is ArgumentException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException;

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


}

public sealed record AccountTypeChoice(AccountType Value, string Label) : LabeledChoice(Label);
