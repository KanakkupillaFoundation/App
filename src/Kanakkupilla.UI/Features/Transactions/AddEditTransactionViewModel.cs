using Innvt.Framework.Avalonia.Presentation;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Immutable;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;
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

/// <summary>
/// Adaptive manual transaction capture over the canonical transaction service. The first action
/// only builds a local review; the service is called after a separate explicit confirmation.
/// </summary>
public partial class AddEditTransactionViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly ITransactionService _transactionService;
    private readonly ITransactionCaptureService _captureService;
    private readonly IAccountService _accountService;
    private readonly TimeProvider _timeProvider;
    private readonly IAppWorkLifetime _work;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly Dictionary<TransactionType, TransactionCaptureDefaultDto> _captureDefaults = [];
    private decimal? _calculatorAccumulator;
    private string? _calculatorOperator;
    private bool _calculatorStartsNewEntry;
    private int _categoryLoadVersion;
    private int _navigationVersion;
    private bool _isActive = true;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private long _saveRequestVersion;
    private sealed class TemplateApplyFrame(PresentationVisitSnapshot owner)
    {
        public PresentationVisitSnapshot Owner { get; } = owner;
    }
    private TemplateApplyFrame? _templateApplyFrame;
    private bool IsCurrentTemplateApply(TemplateApplyFrame? frame)
        => frame is null || (_isActive && _visit.IsCurrent(frame.Owner));

    private FormRecoverySession<TransactionFormRawInput>? _rawRecovery;
    private readonly List<TransactionMutationContext> _originalMutations = new();
    private readonly FormRecoveryRetentionScope? _recoveryRetentionScope;
    private object? _recoveryHistoryUseIdentity;
    private object _recoveryEpochIdentity = new();
    internal bool UsesOwnedRecovery => _recoveryRetentionScope is not null;
    internal FormRecoveryRetentionScope? OriginalRecoveryRetentionScope => _recoveryRetentionScope;
    internal FormRecoveryRetirementReceipt? LastResolvedRecoveryReceipt { get; private set; }

    private TransactionMutationContext? CurrentMutation => _isActive
        ? _originalMutations.LastOrDefault() : null;
    public FormRecoverySnapshot<TransactionFormRawInput>? CurrentRawRecovery
        => UsesOwnedRecovery ? throw new InvalidOperationException("An issued original snapshot borrow is required.") :
            _isActive ? _rawRecovery?.Current : null;
    public Task? LastOriginalMutationTask => LegacyRecoveryDiagnostic(CurrentMutation?.OriginalTask);
    public Task? LastOriginalUiBodyTask => LegacyRecoveryDiagnostic(CurrentMutation?.OriginalUiBodyTask);
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<TransactionFormRawInput>.OriginalWork? LastOriginalActionCustody { get; private set; }
    internal bool HasDraftRecoveryAdapter => _draftRecovery is not null;
    public Task? LastOriginalDomainTask => LegacyRecoveryDiagnostic(CurrentMutation?.DomainTask);
    public Task? LastOriginalDefaultTask => LegacyRecoveryDiagnostic(CurrentMutation?.DefaultTask);
    public object? LastOriginalDomainReturn => LegacyRecoveryDiagnostic(CurrentMutation?.DomainReturnedValue);
    public FormRecoverySession<TransactionFormRawInput>.OriginalAction? LastOriginalAction
        => LegacyRecoveryDiagnostic(CurrentMutation?.Action);

    /// <summary>Inert exact copy; invalid text remains distinct from cached parsed values.</summary>
    public TransactionFormRawInput CaptureRawRecoveryInput()
        => new(AmountText, TransactionDateText, Category, Note, CorrectionReason, TagInput,
            TemplateName, CalculatorContext, EditingId, Amount, TransactionDate, TransactionType,
            SelectedTransactionType?.Value, SelectedAccountId, CopyAccount(SelectedAccount),
            CopyAccount(SelectedTransferAccount), CopyCategory(SelectedCategory), IsSplit,
            IsAdvancedExpanded, IsConfirming, IsRecordSaved, IsSaving, _calculatorAccumulator,
            _calculatorOperator, _calculatorStartsNewEntry, SelectedTags.ToImmutableArray(),
            SplitAllocations.Select((row, ordinal) => new TransactionSplitRawInput(ordinal,
                CopyCategory(row.SelectedCategory), row.AmountText, row.ParsedAmount)).ToImmutableArray());

    public FormRecoverySnapshot<TransactionFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (!_isActive) throw new InvalidOperationException("The transaction editor visit is inactive.");
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        return AcceptRawRecoveryInput(CaptureRawRecoveryInput()).Current;
    }

    internal bool TryCaptureRawRecoveryBorrow(object originalBorrower,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FormRecoverySession<TransactionFormRawInput>? originalSession,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FormRecoverySession<TransactionFormRawInput>.SnapshotBorrow? borrow)
    {
        originalSession = null; borrow = null;
        if (!UsesOwnedRecovery || !_isActive) return false;
        var session = AcceptRawRecoveryInput(CaptureRawRecoveryInput());
        if (!session.TryBorrowCurrentSnapshot(this, originalBorrower, out borrow)) return false;
        originalSession = session;
        return true;
    }

    internal sealed record OriginalTransactionRead(
        FormRecoverySession<TransactionFormRawInput> OriginalSession,
        FormRecoverySession<TransactionFormRawInput>.SnapshotBorrow Borrow,
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork Custody);

    internal bool TryBorrowLastOriginalAction(object originalBorrower,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out OriginalTransactionRead? read)
    {
        read = null;
        var context = CurrentMutation;
        if (!UsesOwnedRecovery || context?.Action is not { } action || context.Custody is null ||
            !context.Session.TryBorrowCapturedSnapshot(action, this, originalBorrower, out var borrow)) return false;
        read = new(context.Session, borrow, context.Custody);
        return true;
    }

    internal bool ReturnOriginalActionRead(OriginalTransactionRead read, object originalBorrower)
    {
        if (!read.OriginalSession.TryReturnSnapshotBorrow(read.Borrow, this, originalBorrower)) return false;
        TryRetireResolvedTransaction(read.Custody);
        return true;
    }

    private FormRecoverySession<TransactionFormRawInput> AcceptRawRecoveryInput(TransactionFormRawInput raw)
    {
        if (!_isActive) throw new InvalidOperationException("The transaction editor visit is inactive.");
        var owner = _visit.Capture();
        var navigationVersion = _navigationVersion;
        if (!TryAcceptRawRecoveryInput(owner, navigationVersion, raw, out var session))
            throw new InvalidOperationException("The original transaction editor intake is no longer available.");
        return session;
    }

    private bool TryAcceptRawRecoveryInput(PresentationVisitSnapshot owner, int navigationVersion,
        TransactionFormRawInput raw,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FormRecoverySession<TransactionFormRawInput>? session)
    {
        session = null;
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion) return false;
        var expectedSession = _rawRecovery;
        if (expectedSession is not null)
        {
            if (UsesOwnedRecovery) expectedSession.AcceptOwnedInput(raw);
            else expectedSession.AcceptInput(raw);
            session = expectedSession;
            return true;
        }
        var store = CreateDraftStore();
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion ||
            !ReferenceEquals(_rawRecovery, expectedSession)) return false;
        var originalSession = _recoveryRetentionScope is null
            ? new FormRecoverySession<TransactionFormRawInput>(this, raw, store)
            : new FormRecoverySession<TransactionFormRawInput>(this, raw, store, long.MaxValue,
                new FormRecoveryRetentionPolicy(3, 1), _recoveryRetentionScope,
                _formRecoveryStores!, _recoveryHistoryUseIdentity!);
        _rawRecovery = originalSession;
        session = originalSession;
        return true;
    }

    private static TransactionAccountRawInput? CopyAccount(AccountChoice? account)
        => account is null ? null : new(account.Id, account.Label, account.Balance, account.Currency);
    private static TransactionCategoryRawInput? CopyCategory(TransactionCategoryChoice? category)
        => category is null ? null : new(category.Key, category.Label, category.IsVisible);

    private void DetachCurrentRecovery()
    {
        var navigation = _navigationVersion;
        var originalAdapter = _draftRecovery; var originalSession = _rawRecovery;
        _draftRecovery = null; _rawRecovery = null;
        _originalMutations.Clear(); // Captured graphs retain their original owners; never mutate a successor after callbacks.
        var cleanup = new PresentationCleanup();
        RetireDraftCommands(originalAdapter, originalSession, navigation, cleanup);
        cleanup.ThrowIfFailed();
    }

    public override string Title => IsEditing ? "Correct transaction" : "Fast capture";

    public Guid? EditingId { get; set; }
    public bool IsEditing => EditingId.HasValue;
    public bool CanSaveTemplate => !IsEditing;
    public bool IsExpense => TransactionType == TransactionType.Expense;
    public bool IsIncome => TransactionType == TransactionType.Income;
    public bool IsTransfer => TransactionType == TransactionType.Transfer;
    public bool IsCaptureVisible => !IsConfirming;

    // Read-only view ownership: use the SAME product visit, never a second lifecycle.
    internal bool TryCapturePresentationVisit(out PresentationVisitSnapshot owner)
    {
        owner = _visit.Capture();
        return _isActive && _visit.IsCurrent(owner);
    }

    internal bool IsCurrentPresentationVisit(PresentationVisitSnapshot owner)
        => _isActive && _visit.IsCurrent(owner);

    internal bool CanReturnToCapture => !IsRecordSaved && !HasEnteredFinancialMutation;
    public bool HasTemplates => Templates.Count > 0;
    public string PrimaryActionText => IsEditing ? "Review correction" : "Review local record";
    public string ConfirmationTitle => IsEditing ? "Review correction" : "Review local transaction";
    public string ConfirmationActionText => IsEditing ? "Confirm correction" : "Confirm local record";

    private decimal _amount;

    // Same original editor turn before every borrowed hook and before backing commit.
    public decimal Amount
    {
        get => _amount;
        set
        {
            if (EqualityComparer<decimal>.Default.Equals(_amount, value)) return;
            var oldValue = _amount;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<decimal>.Default.Equals(_amount, oldValue);
            bool Published() => Owns() && EqualityComparer<decimal>.Default.Equals(_amount, value);
            OnAmountChanging(value);
            if (!Unchanged()) return;
            OnAmountChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(Amount));
            if (!Unchanged()) return;
            _amount = value;
            OnAmountChanged(value);
            if (!Published()) return;
            OnAmountChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(Amount));
        }
    }
    partial void OnAmountChanging(decimal value);
    partial void OnAmountChanging(decimal oldValue, decimal newValue);
    partial void OnAmountChanged(decimal value);
    partial void OnAmountChanged(decimal oldValue, decimal newValue);

    [ObservableProperty]
    private string _amountText = "0";

    [ObservableProperty]
    private string _calculatorContext = string.Empty;

    [ObservableProperty]
    private TransactionType _transactionType = TransactionType.Expense;

    private string _category = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string Category
    {
        get => _category;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_category, value)) return;
            var oldValue = _category;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_category, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_category, value);
            OnCategoryChanging(value);
            if (!Unchanged()) return;
            OnCategoryChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(Category));
            if (!Unchanged()) return;
            _category = value;
            OnCategoryChanged(value);
            if (!Published()) return;
            OnCategoryChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(Category));
        }
    }
    partial void OnCategoryChanging(string value);
    partial void OnCategoryChanging(string oldValue, string newValue);
    partial void OnCategoryChanged(string value);
    partial void OnCategoryChanged(string oldValue, string newValue);

    private DateOnly _transactionDate;

    // Same original editor turn before every borrowed hook and before backing commit.
    public DateOnly TransactionDate
    {
        get => _transactionDate;
        set
        {
            if (EqualityComparer<DateOnly>.Default.Equals(_transactionDate, value)) return;
            var oldValue = _transactionDate;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<DateOnly>.Default.Equals(_transactionDate, oldValue);
            bool Published() => Owns() && EqualityComparer<DateOnly>.Default.Equals(_transactionDate, value);
            OnTransactionDateChanging(value);
            if (!Unchanged()) return;
            OnTransactionDateChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TransactionDate));
            if (!Unchanged()) return;
            _transactionDate = value;
            OnTransactionDateChanged(value);
            if (!Published()) return;
            OnTransactionDateChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TransactionDate));
        }
    }
    partial void OnTransactionDateChanging(DateOnly value);
    partial void OnTransactionDateChanging(DateOnly oldValue, DateOnly newValue);
    partial void OnTransactionDateChanged(DateOnly value);
    partial void OnTransactionDateChanged(DateOnly oldValue, DateOnly newValue);

    private string _transactionDateText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string TransactionDateText
    {
        get => _transactionDateText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_transactionDateText, value)) return;
            var oldValue = _transactionDateText;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_transactionDateText, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_transactionDateText, value);
            OnTransactionDateTextChanging(value);
            if (!Unchanged()) return;
            OnTransactionDateTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TransactionDateText));
            if (!Unchanged()) return;
            _transactionDateText = value;
            OnTransactionDateTextChanged(value);
            if (!Published()) return;
            OnTransactionDateTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TransactionDateText));
        }
    }
    partial void OnTransactionDateTextChanging(string value);
    partial void OnTransactionDateTextChanging(string oldValue, string newValue);
    partial void OnTransactionDateTextChanged(string value);
    partial void OnTransactionDateTextChanged(string oldValue, string newValue);

    [ObservableProperty]
    private string? _note;

    [ObservableProperty]
    private string _correctionReason = string.Empty;

    [ObservableProperty]
    private bool _isSplit;

    [ObservableProperty]
    private string _tagInput = string.Empty;

    private bool _isSaving;

    // Same original editor turn before every borrowed hook and before backing commit.
    public bool IsSaving
    {
        get => _isSaving;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isSaving, value)) return;
            var oldValue = _isSaving;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isSaving, oldValue);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isSaving, value);
            OnIsSavingChanging(value);
            if (!Unchanged()) return;
            OnIsSavingChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsSaving));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanSaveRecord));
            if (!Unchanged()) return;
            _isSaving = value;
            OnIsSavingChanged(value);
            if (!Published()) return;
            OnIsSavingChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsSaving));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanSaveRecord));
        }
    }
    partial void OnIsSavingChanging(bool value);
    partial void OnIsSavingChanging(bool oldValue, bool newValue);
    partial void OnIsSavingChanged(bool value);
    partial void OnIsSavingChanged(bool oldValue, bool newValue);

    private bool _isRecordSaved;

    // Preserve the public property and generated hook/notification contract. A normal
    // financial return is already a fact even if a later notifying setter cannot finish.
    public bool IsRecordSaved
    {
        get => _isRecordSaved || HasKnownFinancialReturn;
        set
        {
            if (_isRecordSaved == value) return;
            var oldValue = _isRecordSaved;
            var navigation = _navigationVersion; var request = _saveRequestVersion;
            OnIsRecordSavedChanging(value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != oldValue) return;
            OnIsRecordSavedChanging(oldValue, value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != oldValue) return;
            OnPropertyChanging(nameof(IsRecordSaved));
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != oldValue) return;
            _isRecordSaved = value;
            OnIsRecordSavedChanged(value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != value) return;
            OnIsRecordSavedChanged(oldValue, value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != value) return;
            OnPropertyChanged(nameof(IsRecordSaved));
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != value) return;
            OnPropertyChanged(nameof(CanSaveRecord));
            if (navigation != _navigationVersion || request != _saveRequestVersion || _isRecordSaved != value) return;
            OnPropertyChanged(nameof(CancelActionText));
        }
    }

    partial void OnIsRecordSavedChanging(bool value);
    partial void OnIsRecordSavedChanging(bool oldValue, bool newValue);
    partial void OnIsRecordSavedChanged(bool value);
    partial void OnIsRecordSavedChanged(bool oldValue, bool newValue);

    public bool CanSaveRecord => !IsSaving && !IsRecordSaved && !HasEnteredFinancialMutation;
    public string CancelActionText => IsRecordSaved ? "Done" : TransactionCategoryChoiceLoader.GetString("Action.Cancel", "Cancel");

    [ObservableProperty]
    private Guid? _selectedAccountId;

    [ObservableProperty]
    private AccountChoice? _selectedAccount;

    [ObservableProperty]
    private AccountChoice? _selectedTransferAccount;

    [ObservableProperty]
    private TransactionTypeChoice? _selectedTransactionType;

    private TransactionCategoryChoice? _selectedCategory;

    // Same original editor turn before every borrowed hook and before backing commit.
    public TransactionCategoryChoice? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (EqualityComparer<TransactionCategoryChoice?>.Default.Equals(_selectedCategory, value)) return;
            var oldValue = _selectedCategory;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<TransactionCategoryChoice?>.Default.Equals(_selectedCategory, oldValue);
            bool Published() => Owns() && EqualityComparer<TransactionCategoryChoice?>.Default.Equals(_selectedCategory, value);
            OnSelectedCategoryChanging(value);
            if (!Unchanged()) return;
            OnSelectedCategoryChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedCategory));
            if (!Unchanged()) return;
            _selectedCategory = value;
            OnSelectedCategoryChanged(value);
            if (!Published()) return;
            OnSelectedCategoryChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedCategory));
        }
    }
    partial void OnSelectedCategoryChanging(TransactionCategoryChoice? value);
    partial void OnSelectedCategoryChanging(TransactionCategoryChoice? oldValue, TransactionCategoryChoice? newValue);
    partial void OnSelectedCategoryChanged(TransactionCategoryChoice? value);
    partial void OnSelectedCategoryChanged(TransactionCategoryChoice? oldValue, TransactionCategoryChoice? newValue);

    private string _statusText = string.Empty;

    // Keep ordinary editor/template feedback alongside the original financial outcome.
    public string StatusText
    {
        get
        {
            var outcome = FinancialOutcomeText;
            return string.IsNullOrEmpty(outcome) ? _statusText
                : string.IsNullOrEmpty(_statusText) || string.Equals(outcome, _statusText, StringComparison.Ordinal)
                    ? outcome : outcome + Environment.NewLine + _statusText;
        }
        set
        {
            if (EqualityComparer<string>.Default.Equals(_statusText, value)) return;
            var oldValue = _statusText;
            var navigation = _navigationVersion; var request = _saveRequestVersion;
            OnStatusTextChanging(value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _statusText != oldValue) return;
            OnStatusTextChanging(oldValue, value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _statusText != oldValue) return;
            OnPropertyChanging(nameof(StatusText));
            if (navigation != _navigationVersion || request != _saveRequestVersion || _statusText != oldValue) return;
            _statusText = value;
            OnStatusTextChanged(value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _statusText != value) return;
            OnStatusTextChanged(oldValue, value);
            if (navigation != _navigationVersion || request != _saveRequestVersion || _statusText != value) return;
            OnPropertyChanged(nameof(StatusText));
        }
    }

    partial void OnStatusTextChanging(string value);
    partial void OnStatusTextChanging(string oldValue, string newValue);
    partial void OnStatusTextChanged(string value);
    partial void OnStatusTextChanged(string oldValue, string newValue);

    [ObservableProperty]
    private bool _isAdvancedExpanded;

    private bool _isConfirming;

    // Same original editor turn before every borrowed hook and before backing commit.
    public bool IsConfirming
    {
        get => _isConfirming;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isConfirming, value)) return;
            var review = _reviewPublication;
            var oldValue = _isConfirming;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input) && SameConfirmationCopy(review.Copy)) && EqualityComparer<bool>.Default.Equals(_isConfirming, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = value }) && SameConfirmationCopy(review.Copy)) && EqualityComparer<bool>.Default.Equals(_isConfirming, value);
            OnIsConfirmingChanging(value);
            if (!Unchanged()) return;
            OnIsConfirmingChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsConfirming));
            if (!Unchanged()) return;
            _isConfirming = value;
            OnIsConfirmingChanged(value);
            if (!Published()) return;
            OnIsConfirmingChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsConfirming));
        }
    }
    partial void OnIsConfirmingChanging(bool value);
    partial void OnIsConfirmingChanging(bool oldValue, bool newValue);
    partial void OnIsConfirmingChanged(bool value);
    partial void OnIsConfirmingChanged(bool oldValue, bool newValue);

    private string _confirmationAmountText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationAmountText
    {
        get => _confirmationAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationAmountText, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationAmountText;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationAmountText, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationAmountText, value);
            OnConfirmationAmountTextChanging(value);
            if (!Unchanged()) return;
            OnConfirmationAmountTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationAmountText));
            if (!Unchanged()) return;
            _confirmationAmountText = value;
            OnConfirmationAmountTextChanged(value);
            if (!Published()) return;
            OnConfirmationAmountTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationAmountText));
        }
    }
    partial void OnConfirmationAmountTextChanging(string value);
    partial void OnConfirmationAmountTextChanging(string oldValue, string newValue);
    partial void OnConfirmationAmountTextChanged(string value);
    partial void OnConfirmationAmountTextChanged(string oldValue, string newValue);

    private string _confirmationSummary = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationSummary
    {
        get => _confirmationSummary;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationSummary, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationSummary;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationSummary, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationSummary, value);
            OnConfirmationSummaryChanging(value);
            if (!Unchanged()) return;
            OnConfirmationSummaryChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationSummary));
            if (!Unchanged()) return;
            _confirmationSummary = value;
            OnConfirmationSummaryChanged(value);
            if (!Published()) return;
            OnConfirmationSummaryChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationSummary));
        }
    }
    partial void OnConfirmationSummaryChanging(string value);
    partial void OnConfirmationSummaryChanging(string oldValue, string newValue);
    partial void OnConfirmationSummaryChanged(string value);
    partial void OnConfirmationSummaryChanged(string oldValue, string newValue);

    private string _confirmationTypeText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationTypeText
    {
        get => _confirmationTypeText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationTypeText, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationTypeText;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationTypeText, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationTypeText, value);
            OnConfirmationTypeTextChanging(value);
            if (!Unchanged()) return;
            OnConfirmationTypeTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationTypeText));
            if (!Unchanged()) return;
            _confirmationTypeText = value;
            OnConfirmationTypeTextChanged(value);
            if (!Published()) return;
            OnConfirmationTypeTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationTypeText));
        }
    }
    partial void OnConfirmationTypeTextChanging(string value);
    partial void OnConfirmationTypeTextChanging(string oldValue, string newValue);
    partial void OnConfirmationTypeTextChanged(string value);
    partial void OnConfirmationTypeTextChanged(string oldValue, string newValue);

    private string _confirmationAccountText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationAccountText
    {
        get => _confirmationAccountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationAccountText, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationAccountText;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationAccountText, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationAccountText, value);
            OnConfirmationAccountTextChanging(value);
            if (!Unchanged()) return;
            OnConfirmationAccountTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationAccountText));
            if (!Unchanged()) return;
            _confirmationAccountText = value;
            OnConfirmationAccountTextChanged(value);
            if (!Published()) return;
            OnConfirmationAccountTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationAccountText));
        }
    }
    partial void OnConfirmationAccountTextChanging(string value);
    partial void OnConfirmationAccountTextChanging(string oldValue, string newValue);
    partial void OnConfirmationAccountTextChanged(string value);
    partial void OnConfirmationAccountTextChanged(string oldValue, string newValue);

    private string _confirmationCategoryText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationCategoryText
    {
        get => _confirmationCategoryText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationCategoryText, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationCategoryText;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationCategoryText, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationCategoryText, value);
            OnConfirmationCategoryTextChanging(value);
            if (!Unchanged()) return;
            OnConfirmationCategoryTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationCategoryText));
            if (!Unchanged()) return;
            _confirmationCategoryText = value;
            OnConfirmationCategoryTextChanged(value);
            if (!Published()) return;
            OnConfirmationCategoryTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationCategoryText));
        }
    }
    partial void OnConfirmationCategoryTextChanging(string value);
    partial void OnConfirmationCategoryTextChanging(string oldValue, string newValue);
    partial void OnConfirmationCategoryTextChanged(string value);
    partial void OnConfirmationCategoryTextChanged(string oldValue, string newValue);

    private string _confirmationDateText = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationDateText
    {
        get => _confirmationDateText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationDateText, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationDateText;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationDateText, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationDateText, value);
            OnConfirmationDateTextChanging(value);
            if (!Unchanged()) return;
            OnConfirmationDateTextChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationDateText));
            if (!Unchanged()) return;
            _confirmationDateText = value;
            OnConfirmationDateTextChanged(value);
            if (!Published()) return;
            OnConfirmationDateTextChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationDateText));
        }
    }
    partial void OnConfirmationDateTextChanging(string value);
    partial void OnConfirmationDateTextChanging(string oldValue, string newValue);
    partial void OnConfirmationDateTextChanged(string value);
    partial void OnConfirmationDateTextChanged(string oldValue, string newValue);

    private string _confirmationDisclosure = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string ConfirmationDisclosure
    {
        get => _confirmationDisclosure;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_confirmationDisclosure, value)) return;
            var review = _reviewPublication;
            var oldValue = _confirmationDisclosure;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit &&
                ReferenceEquals(_reviewPublication, review) && (review is null || IsCurrentReviewPublication(review));
            bool Unchanged() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationDisclosure, oldValue);
            bool Published() => Owns() && (review is null || SameReviewInput(review.Input with { IsConfirming = _isConfirming })) && EqualityComparer<string>.Default.Equals(_confirmationDisclosure, value);
            OnConfirmationDisclosureChanging(value);
            if (!Unchanged()) return;
            OnConfirmationDisclosureChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConfirmationDisclosure));
            if (!Unchanged()) return;
            _confirmationDisclosure = value;
            OnConfirmationDisclosureChanged(value);
            if (!Published()) return;
            OnConfirmationDisclosureChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConfirmationDisclosure));
        }
    }
    partial void OnConfirmationDisclosureChanging(string value);
    partial void OnConfirmationDisclosureChanging(string oldValue, string newValue);
    partial void OnConfirmationDisclosureChanged(string value);
    partial void OnConfirmationDisclosureChanged(string oldValue, string newValue);

    private string _templateName = string.Empty;

    // Same original editor turn before every borrowed hook and before backing commit.
    public string TemplateName
    {
        get => _templateName;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_templateName, value)) return;
            var oldValue = _templateName;
            var navigation = _navigationVersion; var request = _saveRequestVersion; var visit = _visit.Capture();
            bool Owns() => navigation == _navigationVersion && request == _saveRequestVersion && _visit.Capture() == visit;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_templateName, oldValue);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_templateName, value);
            OnTemplateNameChanging(value);
            if (!Unchanged()) return;
            OnTemplateNameChanging(oldValue, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TemplateName));
            if (!Unchanged()) return;
            _templateName = value;
            OnTemplateNameChanged(value);
            if (!Published()) return;
            OnTemplateNameChanged(oldValue, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TemplateName));
        }
    }
    partial void OnTemplateNameChanging(string value);
    partial void OnTemplateNameChanging(string oldValue, string newValue);
    partial void OnTemplateNameChanged(string value);
    partial void OnTemplateNameChanged(string oldValue, string newValue);

    public ObservableCollection<string> SelectedTags { get; private set; } = new();
    public ObservableCollection<TransactionSplitEditor> SplitAllocations { get; private set; } = new();
    public ObservableCollection<AccountSummaryDto> Accounts { get; private set; } = new();
    public ObservableCollection<AccountChoice> AccountChoices { get; private set; } = new();
    public ObservableCollection<TransactionCategoryChoice> CategoryChoices { get; private set; } = new();
    public ObservableCollection<TransactionCaptureTemplateItemViewModel> Templates { get; private set; } = new();

    public IReadOnlyList<TransactionTypeChoice> TransactionTypeChoices { get; } =
    [
        new(TransactionType.Expense, "Expense"),
        new(TransactionType.Income, "Income"),
        new(TransactionType.Transfer, "Transfer"),
    ];

    public bool CanSplit => TransactionType == TransactionType.Expense;

    public string SplitSummary
    {
        get
        {
            if (SplitAllocations.Any(split => split.ParsedAmount is < 0m or > TransactionCaptureService.MaximumAmount))
                return "Enter split amounts within the supported range.";
            // Each allocation is bounded and the editor permits at most twenty rows.
            // Guard the aggregate as well because editable text can exceed decimal capacity.
            var allocated = 0m;
            foreach (var split in SplitAllocations)
            {
                if (split.ParsedAmount > TransactionCaptureService.MaximumAmount - allocated)
                    return "Split allocations exceed the supported transaction amount.";
                allocated += split.ParsedAmount;
            }
            if (Amount is < 0m or > TransactionCaptureService.MaximumAmount)
                return "Enter a transaction amount within the supported range.";
            var difference = Amount - allocated;
            return difference == 0m && Amount > 0m
                ? $"Allocated {allocated:0.00} in full."
                : $"Allocated {allocated:0.00}; remaining {difference:0.00}.";
        }
    }

    public AddEditTransactionViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ITransactionService transactionService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ITransactionCaptureService captureService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService accountService,
        TimeProvider timeProvider,
        IAppWorkLifetime work,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        IAppLockState? recoveryLockState = null,
        [FromKeyedServices(FormRecoveryKind.Transaction)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
    {
        _formRecoveryStores = formRecoveryStores;
        _recoveryRetentionScope = recoveryRetentionScope;
        if (recoveryRetentionScope is not null)
        {
            if (recoveryRetentionScope.MaximumUnresolvedFrames != 3 ||
                recoveryRetentionScope.MaximumAcknowledgedHistory != 1 || formRecoveryStores is null)
                throw new ArgumentException("The original Transaction C3/H1 family is required.", nameof(recoveryRetentionScope));
            _recoveryHistoryUseIdentity = recoveryRetentionScope.CreateHistoryUseIdentity(formRecoveryStores);
        }
        _formRecoveryLock = recoveryLockState;
        _navigationService = navigationService;
        _transactionService = transactionService;
        _captureService = captureService;
        _accountService = accountService;
        _timeProvider = timeProvider;
        _work = work ?? throw new ArgumentNullException(nameof(work));
        _categoryPresentation = categoryPresentation;
        _transactionDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        _transactionDateText = _transactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _selectedTransactionType = TransactionTypeChoices.First(choice => choice.Value == TransactionType);
        RefreshDefaultCategoryChoices();
    }

    public override async Task OnNavigatedToAsync()
    {
        var navigationVersion = ++_navigationVersion; // New transition is visible before any retiring callback.
        _saveRequestVersion++;
        _isActive = false;
        _templateApplyFrame = null; // New-visit callbacks must not inherit an old synchronous Apply.
        _reviewPublication = _preparedConfirmation = null;
        DetachCurrentRecovery();
        if (navigationVersion != _navigationVersion) return;
        _visit.Enter();
        if (navigationVersion != _navigationVersion) return;
        _recoveryEpochIdentity = new();
        if (_recoveryRetentionScope is not null)
            _recoveryHistoryUseIdentity = _recoveryRetentionScope.CreateHistoryUseIdentity(_formRecoveryStores!);
        _isActive = true;
        var load = CaptureTransactionLoadOwner();
        var requestedAccountId = SelectedAccountId;
        PublishTransactionCollectionRoots(navigationVersion);
        if (!IsCurrentTransactionLoad(load)) return;
        var accounts = await _accountService.GetAllAsync();
        if (!TryPublishLoadedAccounts(load, accounts)) return;
        if (load.EditingId.HasValue)
        {
            await LoadTransactionForEditAsync(load.EditingId.Value, load);
            return;
        }

        if (!await ReloadCaptureStateAsync(load)) return;
        if (!await RefreshCategoryChoicesAsync(
            _captureDefaults.GetValueOrDefault(TransactionType)?.Category is { } defaultCategory
                ? [defaultCategory]
                : [], originalLoad: load))
            return;
        ApplyDefault(TransactionType, load, requestedAccountId);
    }

    private readonly record struct SubmittedCommandEntry(PresentationVisitSnapshot Owner,
        int Navigation, long Request, TransactionFormRawInput Raw, ReviewPublication? Preview);

    private SubmittedCommandEntry CaptureSubmittedCommandEntry(PresentationVisitSnapshot? originalOwner = null)
    {
        var owner = originalOwner ?? _visit.Capture();
        var navigation = _navigationVersion; var request = _saveRequestVersion; var preview = _preparedConfirmation;
        var raw = CaptureRawRecoveryInput();
        return new(owner, navigation, request, raw, preview);
    }

    private bool IsCurrentSubmittedEntry(SubmittedCommandEntry entry, bool financial)
        => IsCurrentPresentationVisit(entry.Owner) && entry.Navigation == _navigationVersion && entry.Request == _saveRequestVersion &&
            (!financial || ReferenceEquals(entry.Preview, _preparedConfirmation) && IsConfirming && PreparedReviewStillMatches());

    private sealed record ConfirmationCopy(string Amount, string Summary, string Disclosure,
        string Type, string Account, string Category, string Date);
    private sealed record ReviewPublication(TransactionLoadOwner Owner, TransactionFormRawInput Input, ConfirmationCopy Copy);
    private ReviewPublication? _reviewPublication;
    private ReviewPublication? _preparedConfirmation;

    // The existing visit, navigation and request own each original loading continuation.
    // This value adds no cancellation, admission or replacement lifetime.
    private readonly record struct TransactionLoadOwner(PresentationVisitSnapshot Visit,
        int Navigation, long Request, Guid? EditingId);

    private TransactionLoadOwner CaptureTransactionLoadOwner()
        => new(_visit.Capture(), _navigationVersion, _saveRequestVersion, EditingId);

    private bool IsCurrentTransactionLoad(TransactionLoadOwner load)
        => _isActive && load.Navigation == _navigationVersion && load.Request == _saveRequestVersion &&
            load.EditingId == EditingId && _visit.IsCurrent(load.Visit);

    // Only notifications are shared here. Each finite load prepares, checks and commits
    // its own product fields; no generated setter can commit after a borrowed callback.
    private bool NotifyLoadChanging(TransactionLoadOwner load, Func<bool> unchanged, params string[] names)
    {
        if (!IsCurrentTransactionLoad(load) || !unchanged()) return false;
        foreach (var name in names)
        {
            OnPropertyChanging(name);
            if (!IsCurrentTransactionLoad(load) || !unchanged()) return false;
        }
        return true;
    }

    private void NotifyLoadChanged(TransactionLoadOwner load, Func<bool> published, params string[] names)
    {
        foreach (var name in names)
        {
            if (!IsCurrentTransactionLoad(load) || !published()) return;
            OnPropertyChanged(name);
        }
    }

#pragma warning disable MVVMTK0034
    private bool TryPublishLoadedAccounts(TransactionLoadOwner load, IReadOnlyList<AccountSummaryDto> accounts)
    {
        if (!IsCurrentTransactionLoad(load)) return false;
        var oldAccounts = Accounts; var oldChoices = AccountChoices;
        var oldSelected = _selectedAccount; var oldId = _selectedAccountId;
        var oldTransfer = _selectedTransferAccount; var oldStatus = _statusText;
        var nextAccounts = new ObservableCollection<AccountSummaryDto>(accounts.Where(account => !account.IsArchived));
        var nextChoices = new ObservableCollection<AccountChoice>(nextAccounts.Select(account => new AccountChoice(
            account.Id, $"{account.Name} - {account.AccountType}", account.CurrentBalance, account.Currency)));
        var selected = nextChoices.FirstOrDefault(choice => choice.Id == oldId) ?? nextChoices.FirstOrDefault();
        var transfer = nextChoices.FirstOrDefault(choice => choice.Id != selected?.Id && choice.Currency == selected?.Currency);
        var status = nextChoices.Count == 0 ? "Create an account before adding a transaction." : string.Empty;
        bool Unchanged() => ReferenceEquals(Accounts, oldAccounts) && ReferenceEquals(AccountChoices, oldChoices) &&
            ReferenceEquals(_selectedAccount, oldSelected) && _selectedAccountId == oldId &&
            ReferenceEquals(_selectedTransferAccount, oldTransfer) && _statusText == oldStatus;
        string[] notices = [nameof(Accounts), nameof(AccountChoices), nameof(SelectedAccount),
            nameof(SelectedAccountId), nameof(SelectedTransferAccount), nameof(StatusText)];
        if (!NotifyLoadChanging(load, Unchanged, notices)) return false;
        var cleanup = new PresentationCleanup();
        Accounts = nextAccounts; AccountChoices = nextChoices;
        _selectedAccount = selected; _selectedAccountId = selected?.Id;
        _selectedTransferAccount = transfer; _statusText = status;
        bool Published() => ReferenceEquals(Accounts, nextAccounts) && ReferenceEquals(AccountChoices, nextChoices);
        cleanup.Attempt(() => NotifyLoadChanged(load, Published, notices));
        if (IsCurrentTransactionLoad(load) && Published()) cleanup.Attempt(oldAccounts.Clear);
        if (IsCurrentTransactionLoad(load) && Published()) cleanup.Attempt(oldChoices.Clear);
        cleanup.ThrowIfFailed();
        return IsCurrentTransactionLoad(load) && Published();
    }

#pragma warning restore MVVMTK0034

    private bool _transactionCollectionRootsChanged;

    private void PublishTransactionCollectionRoots(int navigation, PresentationCleanup? cleanup = null)
    {
        if (!_transactionCollectionRootsChanged) return;
        foreach (var name in new[] { nameof(SelectedTags), nameof(SplitAllocations), nameof(Accounts),
            nameof(AccountChoices), nameof(CategoryChoices), nameof(Templates) })
        {
            if (navigation != _navigationVersion) return;
            if (cleanup is null) OnPropertyChanged(name);
            else cleanup.Attempt(() => OnPropertyChanged(name));
        }
        if (navigation == _navigationVersion) _transactionCollectionRootsChanged = false;
    }

    public override Task OnNavigatedFromAsync()
    {
        // Allocate replacements before changing ownership; no notification occurs in this stage.
        var tags = new ObservableCollection<string>();
        var splits = new ObservableCollection<TransactionSplitEditor>();
        var accounts = new ObservableCollection<AccountSummaryDto>();
        var accountChoices = new ObservableCollection<AccountChoice>();
        var categories = new ObservableCollection<TransactionCategoryChoice>();
        var templates = new ObservableCollection<TransactionCaptureTemplateItemViewModel>();
        var oldTags = SelectedTags; var oldSplits = SplitAllocations; var oldSplitRows = oldSplits.ToArray();
        var oldAccounts = Accounts; var oldAccountChoices = AccountChoices;
        var oldCategories = CategoryChoices; var oldTemplates = Templates;
        var oldAdapter = _draftRecovery; var oldSession = _rawRecovery;
        var hadSelectedAccount = SelectedAccount is not null;
        var oldVisit = _visit.Capture();
        var navigation = ++_navigationVersion;
        _saveRequestVersion++; _categoryLoadVersion++;
        _isActive = false; _templateApplyFrame = null; _reviewPublication = _preparedConfirmation = null;
        _draftRecovery = null; _rawRecovery = null; _originalMutations.Clear();

        // Privacy backing is retired before cancellation, event removal, collection Reset
        // or property callbacks can activate a successor. Captured work/borrows stay rooted.
#pragma warning disable MVVMTK0034
        _isConfirming = false; _isSaving = false; _isRecordSaved = false;
        _selectedAccount = null; _selectedTransferAccount = null;
        if (hadSelectedAccount) _selectedAccountId = null; // Same effect as the original actual selection-change hook.
        _selectedCategory = null; _category = string.Empty;
        _tagInput = string.Empty; _isSplit = false;
        _note = null; _correctionReason = string.Empty; _templateName = string.Empty;
        _amount = 0m; _amountText = "0"; _statusText = string.Empty;
        _confirmationAmountText = _confirmationSummary = _confirmationDisclosure = string.Empty;
        _confirmationTypeText = _confirmationAccountText = _confirmationCategoryText = _confirmationDateText = string.Empty;
        _calculatorAccumulator = null; _calculatorOperator = null; _calculatorStartsNewEntry = false;
        _calculatorContext = string.Empty;
#pragma warning restore MVVMTK0034
        SelectedTags = tags; SplitAllocations = splits; Accounts = accounts;
        AccountChoices = accountChoices; CategoryChoices = categories; Templates = templates;
        _captureDefaults.Clear(); _transactionCollectionRootsChanged = true;

        var cleanup = new PresentationCleanup();
        RetireDraftCommands(oldAdapter, oldSession, navigation, cleanup);
        // Even a failed successor entry cannot leave the old token uncancelled. Only the
        // exact old visit may be left; a newer visit's CTS is never borrowed by this tail.
        if (_visit.Version == oldVisit.Version && _visit.Token == oldVisit.Token)
            cleanup.Attempt(_visit.Leave);
        foreach (var split in oldSplitRows)
            cleanup.Attempt(() => split.PropertyChanged -= OnSplitEditorPropertyChanged);
        foreach (var clear in new Action[] { oldAccounts.Clear, oldAccountChoices.Clear,
            oldCategories.Clear, oldTags.Clear, oldSplits.Clear, oldTemplates.Clear })
        {
            if (navigation != _navigationVersion) break;
            cleanup.Attempt(clear); // Only the retired alias, and no later Reset after a successor starts.
        }
        PublishTransactionCollectionRoots(navigation, cleanup);
        if (navigation == _navigationVersion)
            cleanup.Attempt(() => OnPropertyChanged(string.Empty));
        cleanup.ThrowIfFailed();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SelectTypeAsync(TransactionType type)
    {
        if (type is not (TransactionType.Expense or TransactionType.Income or TransactionType.Transfer))
            return;

        TransactionType = type;
        Category = string.Empty;
        if (!await RefreshCategoryChoicesAsync(
            _captureDefaults.GetValueOrDefault(type)?.Category is { } defaultCategory
                ? [defaultCategory]
                : []))
            return;
        ApplyDefault(type);
    }

    [RelayCommand]
    private void SelectCategory(string category)
        => Category = category;

    [RelayCommand]
    private void AddTag()
    {
        var tag = TagInput.Trim();
        if (!string.IsNullOrEmpty(tag) &&
            tag.Length <= 50 &&
            !SelectedTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            SelectedTags.Add(tag);
            TagInput = string.Empty;
        }
    }

    [RelayCommand]
    private void RemoveTag(string tag)
        => SelectedTags.Remove(tag);

    [RelayCommand]
    private Task SaveAsync()
    {
        var owner = CaptureTransactionLoadOwner();
        if (!IsCurrentTransactionLoad(owner) || !CanSaveRecord) return Task.CompletedTask;
        var originalSplits = SplitAllocations;
        var rows = originalSplits.ToArray();
        var raw = CaptureRawRecoveryInput();
        if (!IsCurrentTransactionLoad(owner) || !ReferenceEquals(SplitAllocations, originalSplits)) return Task.CompletedTask;
        var error = Validate(raw, owner, originalSplits, rows, out var prepared, out var publicationCurrent);
        if (!publicationCurrent || !IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared)) return Task.CompletedTask;
        StatusText = error;
        if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared) || !string.IsNullOrWhiteSpace(error)) return Task.CompletedTask;
        var copy = PrepareConfirmation(prepared);
        if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared)) return Task.CompletedTask;
        _saveRequestVersion++; // Only a fully validated new review supersedes an older synchronous review.
        owner = CaptureTransactionLoadOwner();
        var review = new ReviewPublication(owner, prepared, copy);
        _reviewPublication = _preparedConfirmation = review;
        try
        {
            if (!BuildConfirmation(review)) return Task.CompletedTask;
            if (!IsCurrentReviewPublication(review) || !SameReviewInput(prepared)) return Task.CompletedTask;
            IsConfirming = true;
        }
        finally
        {
            if (ReferenceEquals(_reviewPublication, review)) _reviewPublication = null;
            if (ReferenceEquals(_preparedConfirmation, review) && !IsConfirming) _preparedConfirmation = null;
        }
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ConfirmSaveAsync()
    {
        var entry = CaptureSubmittedCommandEntry();
        if (IsSaving || IsRecordSaved || HasEnteredFinancialMutation)
            return Task.CompletedTask;
        if (!IsCurrentSubmittedEntry(entry, financial: true))
        {
            if (IsCurrentSave(entry.Owner, entry.Request) && entry.Navigation == _navigationVersion &&
                IsConfirming && ReferenceEquals(entry.Preview, _preparedConfirmation) && !PreparedReviewStillMatches())
            {
                var error = TryParseSubmittedInput(entry.Raw, forTemplate: false, out _);
                if (IsCurrentSave(entry.Owner, entry.Request) && entry.Navigation == _navigationVersion && !string.IsNullOrWhiteSpace(error))
                {
                    StatusText = error;
                    ClearInvalidConfirmation(entry.Owner, entry.Navigation, entry.Request);
                }
            }
            return Task.CompletedTask;
        }
        if (UsesOwnedRecovery) return RunOwnedSubmittedCommand(entry, isTemplate: false);
        return RunTransactionWorkAsync((envelope, uiBody, observation) => ConfirmSubmittedSaveAsync(entry, envelope, uiBody, observation));
    }

    private Task ConfirmSubmittedSaveAsync(SubmittedCommandEntry entry, Task envelope, Task uiBody, OriginalActionFullTaskObserver observation)
    {
        if (_work.IsClosing || !IsCurrentSubmittedEntry(entry, financial: true) || IsSaving || IsRecordSaved || HasEnteredFinancialMutation)
            return Task.CompletedTask;
        if (!TryAcceptRawRecoveryInput(entry.Owner, entry.Navigation, entry.Raw, out _) || !IsCurrentSubmittedEntry(entry, financial: true))
            return Task.CompletedTask;
        var error = TryParseSubmittedInput(entry.Raw, forTemplate: false, out var input);
        if (!IsCurrentSubmittedEntry(entry, financial: true)) return Task.CompletedTask;
        StatusText = error;
        if (!IsCurrentSubmittedEntry(entry, financial: true)) return Task.CompletedTask;
        if (!string.IsNullOrWhiteSpace(error))
        {
            ClearInvalidConfirmation(entry.Owner, entry.Navigation, entry.Request);
            return Task.CompletedTask;
        }
        return RunSubmittedMutation(entry, input!, envelope, uiBody, observation, isTemplate: false);
    }

    private void ClearInvalidConfirmation(PresentationVisitSnapshot owner, long navigationVersion, long originalRequest)
    {
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion || originalRequest != _saveRequestVersion || !_isConfirming)
            return;
        var oldValue = _isConfirming;
        OnIsConfirmingChanging(false);
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion || originalRequest != _saveRequestVersion) return;
        OnIsConfirmingChanging(oldValue, false);
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion || originalRequest != _saveRequestVersion) return;
        OnPropertyChanging(nameof(IsConfirming));
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion || originalRequest != _saveRequestVersion || !_isConfirming)
            return;
#pragma warning disable MVVMTK0034 // Only this still-owned invalid Confirm may clear its confirmation.
        _isConfirming = false;
#pragma warning restore MVVMTK0034
        OnIsConfirmingChanged(false); // Existing hook publishes IsCaptureVisible before own Changed.
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion || originalRequest != _saveRequestVersion) return;
        OnIsConfirmingChanged(oldValue, false);
        if (!IsCurrentPresentationVisit(owner) || navigationVersion != _navigationVersion || originalRequest != _saveRequestVersion) return;
        OnPropertyChanged(nameof(IsConfirming));
    }

    private bool IsCurrentSave(PresentationVisitSnapshot owner, long request)
        => !_work.IsClosing && _isActive && _visit.IsCurrent(owner) && request == _saveRequestVersion;

    [RelayCommand]
    private void KeepEditing()
    {
        var owner = CaptureTransactionLoadOwner();
        if (!IsCurrentTransactionLoad(owner) || IsRecordSaved || HasEnteredFinancialMutation)
            return;
        // Retire the exact synchronous review before cancellation callbacks. Its input
        // describes the pre-activation flag, so it cannot own this false publication.
        _reviewPublication = _preparedConfirmation = null;
        IsConfirming = false;
        if (!IsCurrentTransactionLoad(owner)) return;
        StatusText = string.Empty;
    }

    [RelayCommand]
    private Task SaveTemplateAsync()
    {
        var entry = CaptureSubmittedCommandEntry();
        if (!IsCurrentSubmittedEntry(entry, financial: false) || IsEditing || IsSaving) return Task.CompletedTask;
        if (UsesOwnedRecovery) return RunOwnedSubmittedCommand(entry, isTemplate: true);
        return RunTransactionWorkAsync((envelope, uiBody, observation) => SaveSubmittedTemplateAsync(entry, envelope, uiBody, observation));
    }

    private Task SaveSubmittedTemplateAsync(SubmittedCommandEntry entry, Task envelope, Task uiBody, OriginalActionFullTaskObserver observation)
    {
        if (_work.IsClosing || !IsCurrentSubmittedEntry(entry, financial: false) || IsEditing || IsSaving) return Task.CompletedTask;
        if (!TryAcceptRawRecoveryInput(entry.Owner, entry.Navigation, entry.Raw, out _) || !IsCurrentSubmittedEntry(entry, financial: false))
            return Task.CompletedTask;
        var error = TryParseSubmittedInput(entry.Raw, forTemplate: true, out var input);
        if (!IsCurrentSubmittedEntry(entry, financial: false)) return Task.CompletedTask;
        StatusText = error;
        if (!IsCurrentSubmittedEntry(entry, financial: false) || !string.IsNullOrWhiteSpace(error)) return Task.CompletedTask;
        return RunSubmittedMutation(entry, input!, envelope, uiBody, observation, isTemplate: true);
    }

    private sealed record SubmittedTransactionInput(Guid? EditingId, Guid AccountId, decimal Amount,
        TransactionType Type, string Category, DateOnly Date, string? Note, string CorrectionReason,
        Guid? TransferToAccountId, IReadOnlyList<string> Tags, IReadOnlyList<TransactionSplitInput> Splits,
        string TemplateName)
    {
        public override string ToString() => "SubmittedTransactionInput";
    }

    // Row deletion parameters are immutable and separate from the unparsed editor copy.
    private sealed record SubmittedTemplateDeletionInput(Guid Id, string Name)
    {
        public override string ToString() => "Submitted template deletion";
    }

    private sealed class TransactionMutationContext(PresentationVisitSnapshot owner, long request,
        TransactionFormRawInput raw, SubmittedTransactionInput? input, bool isTemplate,
        FormRecoverySession<TransactionFormRawInput> session, SubmittedTemplateDeletionInput? deletion = null)
    {
        public PresentationVisitSnapshot Owner { get; } = owner;
        public long Request { get; } = request;
        public TransactionFormRawInput Raw { get; } = raw;
        public SubmittedTransactionInput? Input { get; } = input;
        public SubmittedTemplateDeletionInput? Deletion { get; } = deletion;
        public bool IsTemplate { get; } = isTemplate;
        public FormRecoverySession<TransactionFormRawInput> Session { get; } = session;
        public FormRecoverySession<TransactionFormRawInput>.OriginalAction? Action { get; set; }
        public Task? OriginalTask { get; set; }
        public Task? OriginalUiBodyTask { get; set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        internal FormRecoveryActions<TransactionFormRawInput>.OriginalWork? Custody { get; set; }
        internal FormRecoverySession<TransactionFormRawInput>.ReturnFacts? ReturnFacts;
        internal object? RecoveryEpochIdentity;
        internal ReviewPublication? OriginalPreview;
        internal bool UiProducerEntered, UiAdmissionClosed, GateReleaseAttempted;
        internal object? DomainReceiver;
        public Task? DomainTask { get; set; }
        public Task? DefaultTask { get; set; }
        public object? DomainReturnedValue { get; set; }
        public bool DomainReturnObserved { get; set; }
        public bool FinancialInvocationEntered { get; set; }
        internal bool DomainInvocationEntered;
        public bool DefaultReturnObserved { get; set; }
        public bool DefaultFailureObserved { get; set; }
        public Exception? OriginalFailure { get; set; }
        public Exception? PublicationFailure { get; set; }
        public Exception? BookkeepingFailure { get; set; }
        public bool HadCleanupFailure { get; set; }
        public List<Exception> OrderedFailures { get; } = new();
        public override string ToString() => "Original transaction form action";
    }

    // A later allowed template/delete request cannot mask an earlier financial action.
    // Publication request/current-work checks remain in IsCurrentSave; outcome uses visit custody.
    private bool IsCurrentFinancialMutation(TransactionMutationContext context)
        => _isActive && context.FinancialInvocationEntered && !context.IsTemplate &&
            context.Deletion is null && _visit.IsCurrent(context.Owner);

    private bool HasEnteredFinancialMutation
        => CurrentProjectedFinancialOutcome?.Entered == true || _originalMutations.Any(IsCurrentFinancialMutation);

    private bool HasKnownFinancialReturn
        => CurrentProjectedFinancialOutcome?.Returned == true ||
            _originalMutations.Any(context => IsCurrentFinancialMutation(context) && context.DomainReturnObserved);

    private sealed record FinancialOutcomeProjection(object Epoch, bool Entered, bool Returned,
        bool Added, bool Corrected, bool DefaultsFailed, bool Unknown, bool Pending);
    private FinancialOutcomeProjection? _projectedFinancialOutcome;
    private FinancialOutcomeProjection? CurrentProjectedFinancialOutcome
        => _isActive && ReferenceEquals(_projectedFinancialOutcome?.Epoch, _recoveryEpochIdentity)
            ? _projectedFinancialOutcome : null;

    private string FinancialOutcomeText
    {
        get
        {
            var projected = CurrentProjectedFinancialOutcome;
            bool added = projected?.Added == true, corrected = projected?.Corrected == true,
                defaultsFailed = projected?.DefaultsFailed == true, unresolved = projected?.Unknown == true,
                pending = projected?.Pending == true;
            foreach (var context in _originalMutations)
            {
                if (!IsCurrentFinancialMutation(context)) continue;
                if (context.DomainReturnObserved)
                {
                    if (context.Input!.EditingId.HasValue) corrected = true;
                    else added = true;
                    defaultsFailed |= context.DefaultFailureObserved;
                }
                else if (context.OriginalFailure is not null) unresolved = true;
                else pending = true;
            }
            var text = added ? defaultsFailed
                ? "Transaction saved locally. Capture defaults could not be updated. This record is already saved."
                : "Transaction saved locally. Do not save this record again." : string.Empty;
            if (corrected) text += (text.Length == 0 ? string.Empty : Environment.NewLine) +
                "Correction saved locally. Do not repeat this correction.";
            if (unresolved) text += (text.Length == 0 ? string.Empty : Environment.NewLine) +
                "The save result is not confirmed. Do not repeat this save. Review transaction history before taking further action.";
            if (pending) text += (text.Length == 0 ? string.Empty : Environment.NewLine) +
                "The original save is still in progress. Do not submit it again.";
            return text;
        }
    }

    private void NotifyFinancialOutcome(TransactionMutationContext context, string propertyName)
    {
        if (!IsCurrentFinancialMutation(context)) return;
        try { OnPropertyChanged(propertyName); }
        catch (Exception failure) { RetainTransactionCleanupFailure(context, failure); }
    }

    // The callback is the original UI body; the returned AppWork task is its full envelope.
    private Task RunTransactionWorkAsync(Func<Task, Task, OriginalActionFullTaskObserver, Task> operation)
    {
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
            await operation(envelope!, uiBody!, observation);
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

    private Task RunSubmittedMutation(SubmittedCommandEntry entry,
        SubmittedTransactionInput? input, Task envelope, Task uiBody, OriginalActionFullTaskObserver observation, bool isTemplate, SubmittedTemplateDeletionInput? deletion = null)
    {
        var owner = entry.Owner; var raw = entry.Raw;
        if (_work.IsClosing || !IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null) || IsSaving ||
            (!isTemplate && deletion is null && HasEnteredFinancialMutation) || !_saveGate.Wait(0))
            return Task.CompletedTask;
        TransactionMutationContext? context = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        TaskCompletionSource publication;
        var setupReleaseAttempted = false;
        try
        {
            var navigationVersion = entry.Navigation;
            if (!TryAcceptRawRecoveryInput(owner, navigationVersion, raw, out var session) ||
                !IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null))
            {
                setupReleaseAttempted = true;
                _saveGate.Release();
                return Task.CompletedTask;
            }
            custody = FormRecoveryActions<TransactionFormRawInput>.RetainOriginalActionWork(
                session, raw, observation, envelope, uiBody);
            LastOriginalActionCustody = custody;
            context = new(owner, ++_saveRequestVersion, raw, input, isTemplate, session, deletion)
            { OriginalTask = envelope, OriginalUiBodyTask = uiBody, FullTaskObservation = observation, OriginalPreview = entry.Preview };
            custody.AttachActionReceiver(context);
            observation.BindOwner(error =>
            {
                // The old retainer deduplicates its list but still reports; this observer must not re-report E.
                if (!context.OrderedFailures.Any(prior => ReferenceEquals(prior, error)))
                    RetainTransactionFailure(context, error, propagateReportFailure: true);
            });
            publication = new(); // Entry ordering only; never the original action task.
            _originalMutations.Add(context);
            context.Action = context.Session.CaptureSubmission(context);
            custody.AttachActionFrame(context.Action);
        }
        catch (Exception error)
        {
            custody?.RetainCaughtActionFailure(error);
            if (context is not null) RetainTransactionFailure(context, error);
            if (!setupReleaseAttempted)
            {
                setupReleaseAttempted = true;
                try { _saveGate.Release(); }
                catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            }
            throw;
        }
        var originalContext = context!;
        var originalBody = RunOriginalSubmittedMutationAsync(originalContext, publication.Task);
        try
        {
            originalContext.Session.RetainActionTask(originalContext.Action!, envelope);
            var action = originalContext.Action!;
            if (!ReferenceEquals(action.ActualFullTask, envelope) || action.FirstConflictingTask is not null ||
                action.FirstFailure is not null || action.BookkeepingFailure is not null || action.ArchiveFailure is not null)
                throw action.FirstFailure ?? action.BookkeepingFailure ?? action.ArchiveFailure ??
                    new InvalidOperationException("The original transaction action publication is held.");
            if (!IsCurrentSave(originalContext.Owner, originalContext.Request))
                throw new OperationCanceledException("The original transaction editor visit ended.", owner.Token);
            IsSaving = true; // The original body still owns acquired gate/presentation cleanup.
            if (!IsCurrentSave(originalContext.Owner, originalContext.Request))
                throw new OperationCanceledException("The original transaction editor visit ended.", owner.Token);
            publication.SetResult();
        }
        catch (Exception error)
        {
            custody!.RetainCaughtActionFailure(error);
            originalContext.PublicationFailure = error;
            publication.TrySetException(error); // Same producer settles its gate/finally without effects.
        }
        return originalBody;
    }

    private async Task<OriginalUiActionDecision> RunOriginalSubmittedMutationAsync(TransactionMutationContext context, Task publication)
    {
        var decision = new OriginalUiActionDecision(OriginalUiActionDecisionKind.NormalBeforeDomain);
        try
        {
            await publication;
            if (IsCurrentSave(context.Owner, context.Request))
                decision = await RunSubmittedMutationBodyAsync(context);
        }
        catch (Exception error)
        {
            decision = new(OriginalUiActionDecisionKind.HeldOrUnresolved);
            RetainTransactionFailure(context, error);
            if (IsCurrentSave(context.Owner, context.Request))
            {
                try
                {
                    var message = error.Message;
                    if (IsCurrentSave(context.Owner, context.Request)) StatusText = message;
                    if (context.Deletion is null && !context.IsTemplate && IsCurrentSave(context.Owner, context.Request)) IsConfirming = false;
                }
                catch (Exception cleanup) { RetainTransactionCleanupFailure(context, cleanup); }
            }
        }
        finally
        {
            try
            {
                if (context.ReturnFacts is null || !context.GateReleaseAttempted)
                {
                    context.GateReleaseAttempted = true;
                    _saveGate.Release();
                }
            }
            catch (Exception cleanup) { RetainTransactionCleanupFailure(context, cleanup); }
            if (IsCurrentSave(context.Owner, context.Request))
            {
                try { IsSaving = false; }
                catch (Exception cleanup) { RetainTransactionCleanupFailure(context, cleanup); }
            }
            // Each notification is independently attempted within the original producer.
            // Direct phase facts are final here even while its encompassing Task is pending.
            NotifyFinancialOutcome(context, nameof(IsRecordSaved));
            NotifyFinancialOutcome(context, nameof(CanSaveRecord));
            NotifyFinancialOutcome(context, nameof(CancelActionText));
            NotifyFinancialOutcome(context, nameof(StatusText));
        }
        if (context.PublicationFailure is not null || context.BookkeepingFailure is not null || context.HadCleanupFailure)
        {
            if (context.OrderedFailures.Count == 1)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(context.OrderedFailures[0]).Throw();
            throw new AggregateException(context.OrderedFailures);
        }
        return decision;
    }

    private bool IsCurrentSubmittedMutation(TransactionMutationContext context)
        => IsCurrentSave(context.Owner, context.Request) &&
            (context.IsTemplate || context.Deletion is not null ||
                context.FinancialInvocationEntered ||
                (ReferenceEquals(context.OriginalPreview, _preparedConfirmation) && PreparedReviewStillMatches() && IsConfirming));

    private async Task<OriginalUiActionDecision> RunSubmittedMutationBodyAsync(TransactionMutationContext context)
    {
        if (!IsCurrentSubmittedMutation(context))
            return IsCurrentSave(context.Owner, context.Request)
                ? NormalMutationDecision(context)
                : new OriginalUiActionDecision(OriginalUiActionDecisionKind.HeldOrUnresolved);
        if (context.Deletion is { } deletion)
        {
            BeginOwnedDomainReturn(context);
            var task = _captureService.DeleteTemplateAsync(deletion.Id);
            context.DomainTask = task;
            RetainOwnedDomainTask(context, task);
            await task;
            ObserveTransactionReturn(context, null); // Actual normal void return only.
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            var item = Templates.FirstOrDefault(existing => existing.Id == deletion.Id);
            if (item is not null)
            {
                Templates.Remove(item);
                if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            }
            OnPropertyChanged(nameof(HasTemplates));
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            StatusText = "Template deleted. No transaction was changed.";
            return NormalMutationDecision(context);
        }
        var input = context.Input!;
        Amount = input.Amount;
        if (!IsCurrentSubmittedMutation(context))
            return IsCurrentSave(context.Owner, context.Request)
                ? NormalMutationDecision(context)
                : new OriginalUiActionDecision(OriginalUiActionDecisionKind.HeldOrUnresolved);
        if (!context.IsTemplate)
        {
            TransactionDate = input.Date;
            if (!IsCurrentSubmittedMutation(context))
                return IsCurrentSave(context.Owner, context.Request)
                    ? NormalMutationDecision(context)
                    : new OriginalUiActionDecision(OriginalUiActionDecisionKind.HeldOrUnresolved);
            if (context.Raw.IsSplit) Category = "split";
        }
        if (!IsCurrentSubmittedMutation(context))
            return IsCurrentSave(context.Owner, context.Request)
                ? NormalMutationDecision(context)
                : new OriginalUiActionDecision(OriginalUiActionDecisionKind.HeldOrUnresolved);
        if (context.IsTemplate)
        {
            BeginOwnedDomainReturn(context);
            var task = _captureService.SaveTemplateAsync(input.TemplateName, input.Amount, input.Type,
                input.AccountId, input.Category, input.TransferToAccountId);
            context.DomainTask = task;
            RetainOwnedDomainTask(context, task);
            var template = await task;
            ObserveTransactionReturn(context, template);
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            TemplateName = string.Empty;
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            AddTemplate(template, context);
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            StatusText = "Template saved locally. Applying it will never save a transaction by itself.";
            return NormalMutationDecision(context);
        }
        if (input.EditingId.HasValue)
        {
            BeginOwnedDomainReturn(context);
            context.FinancialInvocationEntered = true; // Immediately before the original borrowed invocation.
            var task = _transactionService.CorrectAsync(input.EditingId.Value, input.AccountId,
                input.Amount, input.Type, input.Category, input.Date, input.CorrectionReason,
                input.Note, input.TransferToAccountId, input.Tags, input.Splits);
            context.DomainTask = task;
            RetainOwnedDomainTask(context, task);
            NotifyFinancialOutcome(context, nameof(StatusText));
            await task;
            ObserveTransactionReturn(context, null);
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            IsRecordSaved = true;
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            IsConfirming = false;
        }
        else
        {
            BeginOwnedDomainReturn(context);
            context.FinancialInvocationEntered = true; // A synchronous throw is not proof of no entry/effect.
            var task = _transactionService.AddAsync(input.AccountId, input.Amount, input.Type,
                input.Category, input.Date, input.Note, input.TransferToAccountId, input.Tags, input.Splits);
            context.DomainTask = task;
            RetainOwnedDomainTask(context, task);
            NotifyFinancialOutcome(context, nameof(StatusText));
            var id = await task;
            ObserveTransactionReturn(context, id);
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            IsRecordSaved = true;
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            IsConfirming = false;
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            OnPropertyChanged(nameof(StatusText));
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            var defaultsSaved = await RememberDefaultWithoutBlockingSavedTransactionAsync(
                context, input.Type, input.AccountId, input.Category, input.TransferToAccountId,
                context.Owner.Token);
            if (!IsCurrentSubmittedMutation(context)) return NormalMutationDecision(context);
            if (!defaultsSaved)
            {
                StatusText = "Transaction saved locally. Capture defaults could not be updated. This record is already saved.";
                return NormalMutationDecision(context);
            }
        }
        if (IsCurrentSubmittedMutation(context)) ReturnToPreviousScreen();
        return NormalMutationDecision(context);
    }

    private static OriginalUiActionDecision NormalMutationDecision(TransactionMutationContext context)
        => new(context.DomainInvocationEntered
            ? context.DomainReturnObserved ? OriginalUiActionDecisionKind.DomainReturned : OriginalUiActionDecisionKind.HeldOrUnresolved
            : OriginalUiActionDecisionKind.NormalBeforeDomain);

    private static void ObserveTransactionReturn(TransactionMutationContext context, object? value)
    {
        context.DomainReturnedValue = value;
        if (context.Custody is { } custody) custody.ActionDomainReturnedValue = value;
        context.DomainReturnObserved = true;
        context.Session.ObserveActionReturn(context.Action!, value);
        var action = context.Action!;
        if (action.FirstFailure is not null || action.BookkeepingFailure is not null || action.ArchiveFailure is not null || action.ConflictingReturnWasObserved)
        {
            context.BookkeepingFailure = action.FirstFailure ?? action.BookkeepingFailure ?? action.ArchiveFailure ??
                new InvalidOperationException("The original transaction return publication is held.");
            throw context.BookkeepingFailure;
        }
    }


    private static void RetainTransactionFailure(TransactionMutationContext context, Exception error, bool propagateReportFailure = false)
    {
        context.OriginalFailure ??= error;
        if (!context.OrderedFailures.Any(prior => ReferenceEquals(prior, error))) context.OrderedFailures.Add(error);
        if (context.Action is null) return;
        Exception? reportFailure = null;
        try { context.Session.RecordActionFailure(context.Action, context, error); }
        catch (Exception bookkeeping)
        {
            reportFailure = bookkeeping; // Exact exception from THIS attempt, not an older held flag.
            context.BookkeepingFailure ??= bookkeeping;
            if (!context.OrderedFailures.Any(prior => ReferenceEquals(prior, bookkeeping)))
                context.OrderedFailures.Add(bookkeeping);
        }
        if (propagateReportFailure && reportFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(reportFailure).Throw();
    }

    private static void RetainTransactionCleanupFailure(TransactionMutationContext context, Exception error)
    {
        context.HadCleanupFailure = true;
        RetainTransactionFailure(context, error);
    }

    private static string TryParseSubmittedInput(TransactionFormRawInput raw, bool forTemplate,
        out SubmittedTransactionInput? input)
    {
        input = null;
        if (raw.SelectedAccountId is null || raw.SelectedAccount is null) return "Choose an account.";
        if (!decimal.TryParse(raw.AmountText.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)) return "Enter a valid amount.";
        if (amount <= 0m) return "Enter an amount greater than zero.";
        if (amount > TransactionCaptureService.MaximumAmount) return "The amount is too large to store safely.";
        if (decimal.Round(amount, 2) != amount) return "Enter an amount with at most two decimal places.";
        if (!raw.IsSplit && (raw.SelectedCategory is null || string.IsNullOrWhiteSpace(raw.Category)))
            return "Choose a category.";
        if (raw.TransactionType == TransactionType.Transfer &&
            (raw.SelectedTransferAccount is null || raw.SelectedTransferAccount.Id == raw.SelectedAccountId))
            return "Choose another account for the transfer.";
        if (raw.TransactionType == TransactionType.Transfer &&
            raw.SelectedTransferAccount?.Currency != raw.SelectedAccount.Currency)
            return "Choose accounts with the same currency, or use a separate FX transaction.";
        if (forTemplate && raw.IsSplit) return "Templates keep primary fields only and cannot store split allocations.";
        var date = raw.CachedTransactionDate;
        var splits = new List<TransactionSplitInput>();
        if (!forTemplate)
        {
            if (!DateOnly.TryParseExact(raw.TransactionDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date)) return "Enter the date as yyyy-mm-dd.";
            if ((raw.Note?.Trim().Length ?? 0) > 500) return "Notes cannot exceed 500 characters.";
            if (raw.EditingId.HasValue && string.IsNullOrWhiteSpace(raw.CorrectionReason))
                return "Enter why this transaction is being corrected.";
            if (raw.CorrectionReason.Trim().Length > 300) return "Correction reason cannot exceed 300 characters.";
            if (raw.IsSplit)
            {
                if (raw.TransactionType != TransactionType.Expense) return "Only expense transactions can use category splits.";
                if (raw.SplitAllocations.Length is < 2 or > 20) return "Add between 2 and 20 split allocations.";
                var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var allocated = 0m;
                foreach (var row in raw.SplitAllocations)
                {
                    if (row.SelectedCategory is null) return "Choose a category for every split allocation.";
                    if (!categories.Add(row.SelectedCategory.Key)) return "Each split allocation must use a different category.";
                    if (!decimal.TryParse(row.AmountText.Replace(",", string.Empty, StringComparison.Ordinal),
                        NumberStyles.Number, CultureInfo.InvariantCulture, out var split) || split <= 0m ||
                        split > TransactionCaptureService.MaximumAmount || decimal.Round(split, 2) != split)
                        return "Enter a positive amount within the supported range and with at most two decimal places for every split allocation.";
                    if (split > amount - allocated) return "Split allocations must add up exactly to the transaction amount.";
                    allocated += split;
                    splits.Add(new(row.SelectedCategory.Key, split));
                }
                if (allocated != amount) return "Split allocations must add up exactly to the transaction amount.";
            }
        }
        input = new(raw.EditingId, raw.SelectedAccountId.Value, amount, raw.TransactionType,
            raw.IsSplit ? "split" : raw.Category, date, raw.Note, raw.CorrectionReason,
            raw.TransactionType == TransactionType.Transfer ? raw.SelectedTransferAccount?.Id : null,
            Array.AsReadOnly(raw.SelectedTags.ToArray()), Array.AsReadOnly(splits.ToArray()), raw.TemplateName);
        return string.Empty;
    }

    [RelayCommand]
    private void CalculatorInput(string token)
    {
        StatusText = string.Empty;
        switch (token)
        {
            case "C":
                ClearCalculator();
                return;
            case "back":
                BackspaceCalculator();
                return;
            case "+":
            case "-":
            case "*":
            case "/":
                SetCalculatorOperator(token);
                return;
            case "=":
                EvaluateCalculator();
                return;
            case ".":
                AppendCalculatorDecimal();
                return;
        }

        if (token.Length == 1 && char.IsAsciiDigit(token[0]))
            AppendCalculatorDigit(token[0]);
    }

    [RelayCommand]
    private void Cancel()
        => ReturnToPreviousScreen();

    private void ReturnToPreviousScreen()
    {
        if (_visit.IsCurrent(_visit.Capture()))
            _navigationService.GoBackOrNavigateAndClear<DashboardViewModel>();
    }

#pragma warning disable MVVMTK0034
    private async Task LoadTransactionForEditAsync(Guid transactionId, TransactionLoadOwner load)
    {
        if (!IsCurrentTransactionLoad(load)) return;
        var transaction = await _transactionService.GetByIdAsync(transactionId);
        if (!IsCurrentTransactionLoad(load)) return;
        if (transaction is null)
        {
            TryPublishLoadStatus(load, "This transaction was not found.");
            return;
        }
        var categoryVersion = ++_categoryLoadVersion;
        var preserve = transaction.Splits.Select(split => split.Category).Append(transaction.Category)
            .Where(key => !string.IsNullOrWhiteSpace(key)).ToHashSet(StringComparer.Ordinal);
        if (!IsCurrentTransactionLoad(load) || categoryVersion != _categoryLoadVersion) return;
        var categories = await TransactionCategoryChoiceLoader.LoadAsync(_categoryPresentation,
            transaction.TransactionType, preserve);
        if (!IsCurrentTransactionLoad(load) || categoryVersion != _categoryLoadVersion) return;
        var oldChoices = AccountChoices; var oldCategories = CategoryChoices;
        var oldSplits = SplitAllocations; var oldTags = SelectedTags; var oldRows = oldSplits.ToArray();
        var before = (_amount, _amountText, _transactionType, _selectedAccountId, _category,
            _transactionDate, _transactionDateText, _note, _isSplit, _isAdvancedExpanded, _statusText);
        var oldAccount = _selectedAccount; var oldTransfer = _selectedTransferAccount;
        var oldType = _selectedTransactionType; var oldCategory = _selectedCategory;
        var nextCategories = new ObservableCollection<TransactionCategoryChoice>(categories);
        var selected = oldChoices.FirstOrDefault(choice => choice.Id == transaction.AccountId);
        var transfer = transaction.TransferToAccountId.HasValue
            ? oldChoices.FirstOrDefault(choice => choice.Id == transaction.TransferToAccountId.Value)
            : oldChoices.FirstOrDefault(choice => choice.Id != transaction.AccountId);
        if (transfer?.Id == selected?.Id || transfer?.Currency != selected?.Currency)
            transfer = oldChoices.FirstOrDefault(choice => choice.Id != selected?.Id && choice.Currency == selected?.Currency);
        var selectedType = TransactionTypeChoices.FirstOrDefault(choice => choice.Value == transaction.TransactionType);
        var selectedCategory = nextCategories.FirstOrDefault(choice => choice.Key == transaction.Category);
        var nextSplits = new ObservableCollection<TransactionSplitEditor>(transaction.Splits.OrderBy(split => split.SortOrder)
            .Select(split => new TransactionSplitEditor(nextCategories,
                nextCategories.FirstOrDefault(choice => choice.Key == split.Category)
                    ?? new TransactionCategoryChoice(split.Category, split.CategoryDisplayName),
                FormatAmount(split.Amount), RemoveSplit)));
        var nextTags = new ObservableCollection<string>(transaction.Tags);
        bool Unchanged() => categoryVersion == _categoryLoadVersion && ReferenceEquals(AccountChoices, oldChoices) &&
            ReferenceEquals(CategoryChoices, oldCategories) && ReferenceEquals(SplitAllocations, oldSplits) &&
            ReferenceEquals(SelectedTags, oldTags) && ReferenceEquals(_selectedAccount, oldAccount) &&
            ReferenceEquals(_selectedTransferAccount, oldTransfer) && ReferenceEquals(_selectedTransactionType, oldType) &&
            ReferenceEquals(_selectedCategory, oldCategory) && before == (_amount, _amountText, _transactionType,
                _selectedAccountId, _category, _transactionDate, _transactionDateText, _note, _isSplit,
                _isAdvancedExpanded, _statusText);
        string[] notices = [nameof(SelectedAccount), nameof(SelectedAccountId), nameof(TransactionType),
            nameof(SelectedTransactionType), nameof(CategoryChoices), nameof(SelectedCategory), nameof(SelectedTransferAccount),
            nameof(Amount), nameof(AmountText), nameof(Category), nameof(TransactionDate), nameof(TransactionDateText),
            nameof(Note), nameof(IsSplit), nameof(SplitAllocations), nameof(SelectedTags), nameof(IsAdvancedExpanded),
            nameof(StatusText), nameof(IsExpense), nameof(IsIncome), nameof(IsTransfer), nameof(CanSplit), nameof(SplitSummary)];
        if (!NotifyLoadChanging(load, Unchanged, notices)) return;
        var cleanup = new PresentationCleanup();
        _selectedAccount = selected; _selectedAccountId = transaction.AccountId;
        _transactionType = transaction.TransactionType; _selectedTransactionType = selectedType;
        _selectedTransferAccount = transfer; _selectedCategory = selectedCategory;
        _amount = transaction.Amount; _amountText = FormatAmount(transaction.Amount); _category = transaction.Category;
        _transactionDate = transaction.TransactionDate;
        _transactionDateText = transaction.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _note = transaction.Note; _isSplit = nextSplits.Count != 0 && transaction.TransactionType == TransactionType.Expense;
        _isAdvancedExpanded = true;
        _statusText = "Saving creates an exact reversal and a replacement. The original remains in local history.";
        CategoryChoices = nextCategories; SplitAllocations = nextSplits; SelectedTags = nextTags;
        foreach (var row in nextSplits) row.PropertyChanged += OnSplitEditorPropertyChanged;
        foreach (var row in oldRows) cleanup.Attempt(() => row.PropertyChanged -= OnSplitEditorPropertyChanged);
        bool Published() => categoryVersion == _categoryLoadVersion && ReferenceEquals(CategoryChoices, nextCategories) &&
            ReferenceEquals(SplitAllocations, nextSplits) && ReferenceEquals(SelectedTags, nextTags);
        cleanup.Attempt(() => NotifyLoadChanged(load, Published, notices));
        foreach (var clear in new Action[] { oldCategories.Clear, oldSplits.Clear, oldTags.Clear })
        {
            if (!IsCurrentTransactionLoad(load) || !Published()) break;
            cleanup.Attempt(clear);
        }
        cleanup.ThrowIfFailed();
    }

    private void TryPublishLoadStatus(TransactionLoadOwner load, string status)
    {
        var oldStatus = _statusText;
        var oldExpanded = _isAdvancedExpanded;
        if (!NotifyLoadChanging(load, () => _statusText == oldStatus && _isAdvancedExpanded == oldExpanded,
            nameof(StatusText), nameof(IsAdvancedExpanded))) return;
        _statusText = status;
        _isAdvancedExpanded = true;
        NotifyLoadChanged(load, () => _statusText == status, nameof(StatusText), nameof(IsAdvancedExpanded));
    }

    private async Task<bool> ReloadCaptureStateAsync(TransactionLoadOwner load)
    {
        if (!IsCurrentTransactionLoad(load)) return false;
        var state = await _captureService.GetStateAsync();
        if (!IsCurrentTransactionLoad(load)) return false;
        var oldTemplates = Templates;
        var oldDefaults = _captureDefaults.ToArray();
        var defaults = state.Defaults.ToArray();
        var templates = new ObservableCollection<TransactionCaptureTemplateItemViewModel>(state.Templates
            .Select((template, ordinal) => (template, ordinal)).GroupBy(item => item.template.Id)
            .Select(group => group.Last()).OrderBy(item => item.template.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ordinal).Select(item => new TransactionCaptureTemplateItemViewModel(item.template,
                value => ApplyTemplate(value, load.Visit), value => DeleteTemplateAsync(value, load.Visit))));
        bool Unchanged() => ReferenceEquals(Templates, oldTemplates) && _captureDefaults.SequenceEqual(oldDefaults);
        if (!NotifyLoadChanging(load, Unchanged, nameof(Templates), nameof(HasTemplates))) return false;
        var cleanup = new PresentationCleanup();
        _captureDefaults.Clear();
        foreach (var item in defaults) _captureDefaults[item.TransactionType] = item;
        Templates = templates;
        bool Published() => ReferenceEquals(Templates, templates);
        cleanup.Attempt(() => NotifyLoadChanged(load, Published, nameof(Templates), nameof(HasTemplates)));
        if (IsCurrentTransactionLoad(load) && Published()) cleanup.Attempt(oldTemplates.Clear);
        cleanup.ThrowIfFailed();
        return IsCurrentTransactionLoad(load) && Published();
    }

#pragma warning restore MVVMTK0034

    private void AddTemplate(TransactionCaptureTemplateDto template, TransactionMutationContext context)
    {
        var owner = context.Owner;
        if (!IsCurrentSave(context.Owner, context.Request)) return;
        var existing = Templates.FirstOrDefault(item => item.Id == template.Id);
        if (existing is not null)
        {
            Templates.Remove(existing);
            if (!IsCurrentSave(context.Owner, context.Request)) return;
        }
        var item = new TransactionCaptureTemplateItemViewModel(
            template,
            value => ApplyTemplate(value, owner),
            value => DeleteTemplateAsync(value, owner));
        var insertAt = Templates.TakeWhile(existingItem =>
                string.Compare(existingItem.Name, item.Name, StringComparison.OrdinalIgnoreCase) <= 0)
            .Count();
        Templates.Insert(insertAt, item);
        if (!IsCurrentSave(context.Owner, context.Request)) return;
        OnPropertyChanged(nameof(HasTemplates));
    }

    private void ApplyTemplate(TransactionCaptureTemplateDto template, PresentationVisitSnapshot owner)
    {
        bool IsCurrentApply() => _isActive && _visit.IsCurrent(owner) && !IsSaving;
        if (!IsCurrentApply()) return;
        if (!template.IsAvailable)
        {
            StatusText = template.UnavailableReason ?? "This template is not available.";
            return;
        }

        var previousFrame = _templateApplyFrame;
        var frame = new TemplateApplyFrame(owner);
        _templateApplyFrame = frame;
        try { ApplyTemplateFields(template, owner); }
        finally
        {
            if (ReferenceEquals(_templateApplyFrame, frame)) _templateApplyFrame = previousFrame;
        }
    }

    private void ApplyTemplateFields(TransactionCaptureTemplateDto template, PresentationVisitSnapshot owner)
    {
        bool IsCurrentApply() => _isActive && _visit.IsCurrent(owner) && !IsSaving;
        if (!IsCurrentApply()) return;
        TransactionType = template.TransactionType;
        if (!IsCurrentApply()) return;
        SelectedAccount = AccountChoices.FirstOrDefault(choice => choice.Id == template.AccountId);
        if (!IsCurrentApply()) return;
        SelectedAccountId = SelectedAccount?.Id;
        if (!IsCurrentApply()) return;
        SelectedTransferAccount = template.TransferToAccountId.HasValue
            ? AccountChoices.FirstOrDefault(choice => choice.Id == template.TransferToAccountId.Value)
            : AccountChoices.FirstOrDefault(choice => choice.Id != SelectedAccount?.Id);
        if (!IsCurrentApply()) return;
        Category = template.Category;
        if (!IsCurrentApply()) return;
        // Preserve this existing canonical category immediately while its current presentation
        // loads. A hidden category remains available only for the saved template using it.
        var category = CategoryChoices.FirstOrDefault(choice => choice.Key == template.Category);
        if (category is null)
        {
            category = new TransactionCategoryChoice(template.Category, template.CategoryDisplayName, isVisible: false);
            CategoryChoices.Add(category);
            if (!IsCurrentApply()) return;
        }
        SelectedCategory = category;
        if (!IsCurrentApply()) return;
        _ = RefreshCategoryChoicesAsync([template.Category], owner);
        if (!IsCurrentApply()) return;
        Amount = template.Amount;
        if (!IsCurrentApply()) return;
        AmountText = FormatAmount(template.Amount);
        if (!IsCurrentApply()) return;
        ClearCalculatorOperation();
        if (!IsCurrentApply()) return;
        StatusText = $"Applied {template.Name}. Review is still required before anything is saved.";
    }

    private Task DeleteTemplateAsync(TransactionCaptureTemplateDto template, PresentationVisitSnapshot owner)
    {
        if (!_isActive || !_visit.IsCurrent(owner) || IsSaving) return Task.CompletedTask;
        var entry = CaptureSubmittedCommandEntry(owner);
        if (!IsCurrentSubmittedEntry(entry, financial: false)) return Task.CompletedTask;
        if (UsesOwnedRecovery)
            return RunOwnedSubmittedCommand(entry, isTemplate: false, new(template.Id, template.Name));
        return RunTransactionWorkAsync((envelope, uiBody, observation) => DeleteSubmittedTemplateAsync(template, entry, envelope, uiBody, observation));
    }

    private Task DeleteSubmittedTemplateAsync(TransactionCaptureTemplateDto template, SubmittedCommandEntry entry,
        Task envelope, Task uiBody, OriginalActionFullTaskObserver observation)
    {
        if (_work.IsClosing || !IsCurrentSubmittedEntry(entry, financial: false) || IsSaving) return Task.CompletedTask;
        var deletion = new SubmittedTemplateDeletionInput(template.Id, template.Name);
        return RunSubmittedMutation(entry, input: null, envelope, uiBody, observation, isTemplate: false, deletion: deletion);
    }

#pragma warning disable MVVMTK0034
    private void ApplyDefault(TransactionType type, TransactionLoadOwner? originalLoad = null, Guid? requestedAccountId = null)
    {
        var load = originalLoad ?? CaptureTransactionLoadOwner();
        if (!IsCurrentTransactionLoad(load) || TransactionType != type) return;
        var accounts = AccountChoices; var categories = CategoryChoices;
        var oldAccount = _selectedAccount; var oldId = _selectedAccountId;
        var oldTransfer = _selectedTransferAccount; var oldCategory = _selectedCategory; var oldKey = _category;
        _captureDefaults.TryGetValue(type, out var captureDefault);
        var selected = captureDefault is null ? oldAccount ?? accounts.FirstOrDefault()
            : accounts.FirstOrDefault(choice => choice.Id == captureDefault.AccountId) ?? accounts.FirstOrDefault();
        var category = captureDefault is null ? categories.FirstOrDefault()
            : categories.FirstOrDefault(choice => choice.Key == captureDefault.Category) ?? categories.FirstOrDefault();
        var transfer = captureDefault?.TransferToAccountId is { } transferId
            ? accounts.FirstOrDefault(choice => choice.Id == transferId)
            : accounts.FirstOrDefault(choice => choice.Id != selected?.Id);
        if (transfer?.Id == selected?.Id || transfer?.Currency != selected?.Currency)
            transfer = accounts.FirstOrDefault(choice => choice.Id != selected?.Id && choice.Currency == selected?.Currency);
        // The original requested-account handoff happens AFTER default transfer selection.
        // Its selection hook keeps that transfer when it remains compatible with the request.
        selected = accounts.FirstOrDefault(choice => choice.Id == requestedAccountId) ?? selected;
        if (transfer?.Id == selected?.Id || transfer?.Currency != selected?.Currency)
            transfer = accounts.FirstOrDefault(choice => choice.Id != selected?.Id && choice.Currency == selected?.Currency);
        bool Unchanged() => TransactionType == type && ReferenceEquals(AccountChoices, accounts) &&
            ReferenceEquals(CategoryChoices, categories) && ReferenceEquals(_selectedAccount, oldAccount) &&
            _selectedAccountId == oldId && ReferenceEquals(_selectedTransferAccount, oldTransfer) &&
            ReferenceEquals(_selectedCategory, oldCategory) && _category == oldKey &&
            ReferenceEquals(_captureDefaults.GetValueOrDefault(type), captureDefault);
        string[] notices = [nameof(SelectedAccount), nameof(SelectedAccountId), nameof(SelectedCategory),
            nameof(Category), nameof(SelectedTransferAccount)];
        if (!NotifyLoadChanging(load, Unchanged, notices)) return;
        _selectedAccount = selected; _selectedAccountId = selected?.Id; _selectedCategory = category;
        _category = category?.Key ?? string.Empty; _selectedTransferAccount = transfer;
        NotifyLoadChanged(load, () => ReferenceEquals(AccountChoices, accounts) && ReferenceEquals(CategoryChoices, categories), notices);
    }

#pragma warning restore MVVMTK0034

    private async Task<bool> RememberDefaultWithoutBlockingSavedTransactionAsync(
        TransactionMutationContext context,
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId,
        CancellationToken ct)
    {
        try
        {
            if (context.ReturnFacts is { } facts) context.Session.BeginRequiredReturn(facts, 2);
            var task = _captureService.RememberDefaultAsync(
                transactionType, accountId, category, transferToAccountId, ct);
            context.DefaultTask = task;
            if (context.Custody is { } custody) custody.ActionDefaultTask = task;
            if (context.ReturnFacts is { } required) context.Session.RetainRequiredTask(required, 2, task);
            await task;
            context.DefaultReturnObserved = true;
            return true;
        }
        catch (Exception error)
        {
            context.DefaultFailureObserved = true;
            RetainTransactionFailure(context, error);
            // The canonical transaction is already committed. A preference failure must never
            // invite a duplicate retry or misrepresent the financial write as failed.
            return false;
        }
    }

    partial void OnSelectedAccountChanged(AccountChoice? value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        SelectedAccountId = value?.Id;
        if (!IsCurrentTemplateApply(frame)) return;
        if (SelectedTransferAccount?.Id == value?.Id ||
            SelectedTransferAccount?.Currency != value?.Currency)
        {
            SelectedTransferAccount = AccountChoices.FirstOrDefault(choice =>
                choice.Id != value?.Id && choice.Currency == value?.Currency);
        }
    }

    partial void OnSelectedTransferAccountChanged(AccountChoice? value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        if (value?.Id == SelectedAccount?.Id || value?.Currency != SelectedAccount?.Currency)
        {
            SelectedTransferAccount = AccountChoices.FirstOrDefault(choice =>
                choice.Id != SelectedAccount?.Id && choice.Currency == SelectedAccount?.Currency);
        }
    }

    partial void OnSelectedTransactionTypeChanged(TransactionTypeChoice? value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        if (value is not null && TransactionType != value.Value)
            TransactionType = value.Value;
    }

    partial void OnTransactionTypeChanged(TransactionType value)
    {
        var frame = _templateApplyFrame; // SAME owner before the first notifying setter.
        if (!IsCurrentTemplateApply(frame)) return;
        var type = TransactionTypeChoices.FirstOrDefault(choice => choice.Value == value);
        if (type is not null && SelectedTransactionType != type)
            SelectedTransactionType = type;
        if (!IsCurrentTemplateApply(frame)) return;

        OnPropertyChanged(nameof(IsExpense));
        if (!IsCurrentTemplateApply(frame)) return;
        OnPropertyChanged(nameof(IsIncome));
        if (!IsCurrentTemplateApply(frame)) return;
        OnPropertyChanged(nameof(IsTransfer));
        if (!IsCurrentTemplateApply(frame)) return;
        OnPropertyChanged(nameof(CanSplit));
        if (!IsCurrentTemplateApply(frame)) return;
        if (!CanSplit) IsSplit = false;
        if (!IsCurrentTemplateApply(frame)) return;
        RefreshDefaultCategoryChoices();
    }

    partial void OnSelectedCategoryChanged(TransactionCategoryChoice? value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        if (value is not null && Category != value.Key)
            Category = value.Key;
    }

    partial void OnCategoryChanged(string value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        var category = CategoryChoices.FirstOrDefault(choice => choice.Key == value);
        if (category is not null && SelectedCategory != category)
            SelectedCategory = category;
    }

    partial void OnTransactionDateChanged(DateOnly value)
    {
        var text = value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (TransactionDateText != text)
            TransactionDateText = text;
    }

    partial void OnAmountChanged(decimal value)
    {
        var frame = _templateApplyFrame;
        if (IsCurrentTemplateApply(frame)) OnPropertyChanged(nameof(SplitSummary));
    }

    partial void OnAmountTextChanged(string value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        var normalized = value.Replace(",", string.Empty, StringComparison.Ordinal);
        if (decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) &&
            Amount != amount)
        {
            Amount = amount;
        }
        if (!IsCurrentTemplateApply(frame)) return;
        OnPropertyChanged(nameof(SplitSummary));
    }

    partial void OnIsConfirmingChanged(bool value)
        => OnPropertyChanged(nameof(IsCaptureVisible));

    partial void OnIsSplitChanged(bool value)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        if (!value)
        {
            ClearSplitAllocations();
            return;
        }

        if (!CanSplit)
        {
            IsSplit = false;
            return;
        }

        if (SplitAllocations.Count == 0)
            SeedSplitAllocations();
    }

    [RelayCommand]
    private void AddSplit()
    {
        if (!IsSplit || SplitAllocations.Count >= 20)
            return;

        var selected = CategoryChoices.FirstOrDefault(choice =>
            SplitAllocations.All(split => split.SelectedCategory?.Key != choice.Key))
            ?? CategoryChoices.FirstOrDefault();
        AddSplitEditor(selected, string.Empty);
    }

    [RelayCommand]
    private void RemoveSplit(TransactionSplitEditor split)
    {
        if (!SplitAllocations.Contains(split)) return; // Retired row commands cannot edit the replacement load group.
        if (SplitAllocations.Count <= 2)
        {
            StatusText = "A split transaction requires at least two allocations.";
            return;
        }

        split.PropertyChanged -= OnSplitEditorPropertyChanged;
        SplitAllocations.Remove(split);
        OnPropertyChanged(nameof(SplitSummary));
    }

    private void RefreshDefaultCategoryChoices()
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        _categoryLoadVersion++;
        var preserve = Category;
        CategoryChoices.Clear();
        if (!IsCurrentTemplateApply(frame)) return;
        foreach (var choice in TransactionCategoryChoiceLoader.CreateDefaults(TransactionType))
        {
            CategoryChoices.Add(choice);
            if (!IsCurrentTemplateApply(frame)) return;
        }

        SelectedCategory = CategoryChoices.FirstOrDefault(choice => choice.Key == preserve)
            ?? CategoryChoices.FirstOrDefault();
    }

#pragma warning disable MVVMTK0034
    private async Task<bool> RefreshCategoryChoicesAsync(IEnumerable<string> preserveCanonicalKeys,
        PresentationVisitSnapshot? originalRowOwner = null, TransactionLoadOwner? originalLoad = null)
    {
        var load = originalLoad ?? CaptureTransactionLoadOwner();
        bool IsCurrentRow() => originalRowOwner is null || (_isActive && _visit.IsCurrent(originalRowOwner.Value));
        if (!IsCurrentTransactionLoad(load) || !IsCurrentRow()) return false;
        var version = ++_categoryLoadVersion;
        var transactionType = TransactionType;
        var preserve = preserveCanonicalKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .ToHashSet(StringComparer.Ordinal);
        if (!IsCurrentTransactionLoad(load) || !IsCurrentRow() || version != _categoryLoadVersion) return false;
        var choices = await TransactionCategoryChoiceLoader.LoadAsync(
            _categoryPresentation,
            transactionType,
            preserve);
        if (!IsCurrentTransactionLoad(load) || version != _categoryLoadVersion || transactionType != TransactionType || !IsCurrentRow())
            return false;
        var oldChoices = CategoryChoices; var oldSelected = _selectedCategory; var oldKey = _category;
        var oldSplits = SplitAllocations;
        var oldRows = oldSplits.Select(row => (Row: row, Selected: row.SelectedCategory,
            Text: row.AmountText, Parsed: row.ParsedAmount)).ToArray();
        var nextChoices = new ObservableCollection<TransactionCategoryChoice>(choices);
        var selected = nextChoices.FirstOrDefault(choice => choice.Key == oldKey)
            ?? nextChoices.FirstOrDefault(choice => preserve.Contains(choice.Key)) ?? nextChoices.FirstOrDefault();
        var nextSplits = new ObservableCollection<TransactionSplitEditor>(oldRows.Select(old => new TransactionSplitEditor(
            nextChoices, nextChoices.FirstOrDefault(choice => choice.Key == old.Selected?.Key) ?? old.Selected,
            old.Text, RemoveSplit)
        { ParsedAmount = old.Parsed }));
        bool Unchanged() => version == _categoryLoadVersion && transactionType == TransactionType && IsCurrentRow() &&
            ReferenceEquals(CategoryChoices, oldChoices) && ReferenceEquals(_selectedCategory, oldSelected) && _category == oldKey &&
            ReferenceEquals(SplitAllocations, oldSplits) && oldSplits.SequenceEqual(oldRows.Select(old => old.Row)) &&
            oldRows.All(old => ReferenceEquals(old.Row.SelectedCategory, old.Selected) &&
                old.Row.AmountText == old.Text && old.Row.ParsedAmount == old.Parsed);
        string[] notices = [nameof(CategoryChoices), nameof(SelectedCategory), nameof(Category), nameof(SplitAllocations), nameof(SplitSummary)];
        if (!NotifyLoadChanging(load, Unchanged, notices)) return false;
        var cleanup = new PresentationCleanup();
        CategoryChoices = nextChoices; SplitAllocations = nextSplits;
        _selectedCategory = selected;
        if (selected is not null) _category = selected.Key; // The existing selection-change effect.
        foreach (var row in nextSplits) row.PropertyChanged += OnSplitEditorPropertyChanged;
        foreach (var old in oldRows) cleanup.Attempt(() => old.Row.PropertyChanged -= OnSplitEditorPropertyChanged);
        bool Published() => version == _categoryLoadVersion && transactionType == TransactionType && IsCurrentRow() &&
            ReferenceEquals(CategoryChoices, nextChoices) && ReferenceEquals(SplitAllocations, nextSplits);
        cleanup.Attempt(() => NotifyLoadChanged(load, Published, notices));
        if (IsCurrentTransactionLoad(load) && Published()) cleanup.Attempt(oldChoices.Clear);
        if (IsCurrentTransactionLoad(load) && Published()) cleanup.Attempt(oldSplits.Clear);
        cleanup.ThrowIfFailed();
        return IsCurrentTransactionLoad(load) && Published();
    }

#pragma warning restore MVVMTK0034

    private string ValidatePrimaryFields(TransactionFormRawInput raw, TransactionLoadOwner owner, out decimal parsedAmount, bool forTemplate = false)
    {
        parsedAmount = raw.CachedAmount;
        if (raw.SelectedAccountId is null || raw.SelectedAccount is null)
            return "Choose an account.";
        var normalizedAmount = raw.AmountText.Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(normalizedAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out parsedAmount))
            return "Enter a valid amount.";
        if (parsedAmount <= 0m)
            return "Enter an amount greater than zero.";
        if (parsedAmount > TransactionCaptureService.MaximumAmount)
            return "The amount is too large to store safely.";
        if (decimal.Round(parsedAmount, 2) != parsedAmount)
            return "Enter an amount with at most two decimal places.";
        if (!raw.IsSplit && (raw.SelectedCategory is null || string.IsNullOrWhiteSpace(raw.Category)))
            return "Choose a category.";
        if (raw.TransactionType == TransactionType.Transfer &&
            (raw.SelectedTransferAccount is null || raw.SelectedTransferAccount.Id == raw.SelectedAccountId))
            return "Choose another account for the transfer.";
        if (raw.TransactionType == TransactionType.Transfer &&
            raw.SelectedTransferAccount?.Currency != raw.SelectedAccount.Currency)
            return "Choose accounts with the same currency, or use a separate FX transaction.";
        if (forTemplate && raw.IsSplit)
            return "Templates keep primary fields only and cannot store split allocations.";

        if (!IsCurrentTransactionLoad(owner)) return string.Empty;
        Amount = parsedAmount;
        return string.Empty;
    }

    private string Validate(TransactionFormRawInput raw, TransactionLoadOwner owner,
        ObservableCollection<TransactionSplitEditor> originalSplits, IReadOnlyList<TransactionSplitEditor> originalRows,
        out TransactionFormRawInput prepared, out bool publicationCurrent)
    {
        prepared = raw; publicationCurrent = true;
        var primaryError = ValidatePrimaryFields(raw, owner, out var parsedAmount);
        if (string.IsNullOrEmpty(primaryError)) prepared = prepared with { CachedAmount = parsedAmount };
        if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared))
        { publicationCurrent = false; return string.Empty; }
        if (!string.IsNullOrEmpty(primaryError))
            return primaryError;
        if (!DateOnly.TryParseExact(
                raw.TransactionDateText,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedDate))
            return "Enter the date as yyyy-mm-dd.";
        if ((raw.Note?.Trim().Length ?? 0) > 500)
            return "Notes cannot exceed 500 characters.";
        if (raw.EditingId.HasValue && string.IsNullOrWhiteSpace(raw.CorrectionReason))
            return "Enter why this transaction is being corrected.";
        if (raw.CorrectionReason.Trim().Length > 300)
            return "Correction reason cannot exceed 300 characters.";

        if (raw.IsSplit)
        {
            if (raw.TransactionType != TransactionType.Expense)
                return "Only expense transactions can use category splits.";
            if (raw.SplitAllocations.Length is < 2 or > 20)
                return "Add between 2 and 20 split allocations.";

            var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allocated = 0m;
            foreach (var split in raw.SplitAllocations)
            {
                if (split.SelectedCategory is null)
                    return "Choose a category for every split allocation.";
                if (!categories.Add(split.SelectedCategory.Key))
                    return "Each split allocation must use a different category.";
                if (!decimal.TryParse(
                        split.AmountText.Replace(",", string.Empty, StringComparison.Ordinal),
                        NumberStyles.Number,
                        CultureInfo.InvariantCulture,
                        out var splitAmount) ||
                    splitAmount <= 0m ||
                    splitAmount > TransactionCaptureService.MaximumAmount ||
                    decimal.Round(splitAmount, 2) != splitAmount)
                {
                    return "Enter a positive amount within the supported range and with at most two decimal places for every split allocation.";
                }

                if (!IsCurrentTransactionLoad(owner) || !ReferenceEquals(SplitAllocations, originalSplits) ||
                    split.Ordinal >= originalRows.Count || !originalSplits.Contains(originalRows[split.Ordinal]))
                { publicationCurrent = false; return string.Empty; }
                originalRows[split.Ordinal].ParsedAmount = splitAmount;
                prepared = prepared with
                {
                    SplitAllocations = prepared.SplitAllocations.Select(row =>
                    row.Ordinal == split.Ordinal ? row with { CachedParsedAmount = splitAmount } : row).ToImmutableArray()
                };
                if (!SameReviewInput(prepared)) { publicationCurrent = false; return string.Empty; }
                if (splitAmount > Amount - allocated)
                    return "Split allocations must add up exactly to the transaction amount.";
                allocated += splitAmount;
            }

            if (allocated != Amount)
                return "Split allocations must add up exactly to the transaction amount.";
            if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared))
            { publicationCurrent = false; return string.Empty; }
            var selected = prepared.Category == "split" ? prepared.SelectedCategory :
                CopyCategory(CategoryChoices.FirstOrDefault(choice => choice.Key == "split")) ?? prepared.SelectedCategory;
            Category = "split";
            prepared = prepared with { Category = "split", SelectedCategory = selected };
            if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared))
            { publicationCurrent = false; return string.Empty; }
        }

        if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared))
        { publicationCurrent = false; return string.Empty; }
        TransactionDate = parsedDate;
        prepared = prepared with
        {
            CachedTransactionDate = parsedDate,
            TransactionDateText = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
        if (!IsCurrentTransactionLoad(owner) || !SameReviewInput(prepared)) publicationCurrent = false;
        return string.Empty;
    }

    private ConfirmationCopy PrepareConfirmation(TransactionFormRawInput raw)
    {
        var typeLabel = TransactionTypeChoices.First(choice => choice.Value == raw.TransactionType).Label;
        var categoryLabel = raw.IsSplit ? "Split expense" : raw.SelectedCategory?.Label ?? CategoryThemeConfig.GetTheme(raw.Category).DisplayName;
        var route = raw.TransactionType == TransactionType.Transfer
            ? $"{raw.SelectedAccount?.Label} to {raw.SelectedTransferAccount?.Label}" : raw.SelectedAccount?.Label ?? "Selected account";
        var amount = $"{raw.SelectedAccount?.Currency} {raw.CachedAmount:0.00}";
        var date = $"{raw.CachedTransactionDate:dd MMM yyyy}";
        var summary = $"{typeLabel} | {route} | {categoryLabel} | {date}";
        var disclosure = raw.EditingId.HasValue
            ? "Confirming appends an exact reversal and replacement. The original remains in local history."
            : "Confirming records one local transaction. It does not contact a bank or initiate a payment.";
        return new(amount, summary, disclosure, typeLabel, route, categoryLabel, date);
    }

    private bool SameConfirmationCopy(ConfirmationCopy copy)
        => ConfirmationAmountText == copy.Amount && ConfirmationSummary == copy.Summary &&
            ConfirmationDisclosure == copy.Disclosure && ConfirmationTypeText == copy.Type &&
            ConfirmationAccountText == copy.Account && ConfirmationCategoryText == copy.Category && ConfirmationDateText == copy.Date;

    private bool PreparedReviewStillMatches()
    {
        var prepared = _preparedConfirmation;
        // Direct legacy/test setup has no UI preview. Real SaveReview always supplies it.
        if (prepared is null) return true;
        return prepared.Owner.Navigation == _navigationVersion && prepared.Owner.EditingId == EditingId &&
            _visit.IsCurrent(prepared.Owner.Visit) && SameConfirmationCopy(prepared.Copy) &&
            SameReviewInput(prepared.Input with { IsConfirming = IsConfirming, IsSaving = IsSaving, IsRecordSaved = IsRecordSaved });
    }

    private bool IsCurrentReviewPublication(ReviewPublication review)
        => ReferenceEquals(_reviewPublication, review) && ReferenceEquals(_preparedConfirmation, review) &&
            IsCurrentTransactionLoad(review.Owner);

    private bool BuildConfirmation(ReviewPublication review)
    {
        var raw = review.Input; var copy = review.Copy;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw)) return false;
        ConfirmationAmountText = copy.Amount;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw) || ConfirmationAmountText != copy.Amount) return false;
        ConfirmationSummary = copy.Summary;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw) || ConfirmationSummary != copy.Summary) return false;
        ConfirmationDisclosure = copy.Disclosure;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw) || ConfirmationDisclosure != copy.Disclosure) return false;
        ConfirmationTypeText = copy.Type;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw) || ConfirmationTypeText != copy.Type) return false;
        ConfirmationAccountText = copy.Account;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw) || ConfirmationAccountText != copy.Account) return false;
        ConfirmationCategoryText = copy.Category;
        if (!IsCurrentReviewPublication(review) || !SameReviewInput(raw) || ConfirmationCategoryText != copy.Category) return false;
        ConfirmationDateText = copy.Date;
        return IsCurrentReviewPublication(review) && SameReviewInput(raw) && SameConfirmationCopy(copy);
    }

    // Equality is structural for the two immutable arrays; no serialized codec or new owner.
    private bool SameReviewInput(TransactionFormRawInput expected)
    {
        var actual = CaptureRawRecoveryInput();
        return actual.SelectedTags.SequenceEqual(expected.SelectedTags) &&
            actual.SplitAllocations.SequenceEqual(expected.SplitAllocations) &&
            (actual with { SelectedTags = expected.SelectedTags, SplitAllocations = expected.SplitAllocations }) == expected;
    }

    private IReadOnlyList<TransactionSplitInput> BuildSplitInputs()
        => !IsSplit
            ? []
            : SplitAllocations
                .Select(split => new TransactionSplitInput(
                    split.SelectedCategory?.Key ?? string.Empty,
                    split.ParsedAmount))
                .ToList();

    private void LoadSplitAllocations(IReadOnlyList<TransactionSplitDto> splits)
    {
        ClearSplitAllocations();
        if (splits.Count == 0)
        {
            IsSplit = false;
            return;
        }

        IsSplit = true;
        ClearSplitAllocations();
        foreach (var split in splits.OrderBy(split => split.SortOrder))
        {
            var selected = CategoryChoices.FirstOrDefault(choice => choice.Key == split.Category)
                ?? new TransactionCategoryChoice(split.Category, split.CategoryDisplayName);
            AddSplitEditor(selected, FormatAmount(split.Amount));
        }
        OnPropertyChanged(nameof(SplitSummary));
    }

    private void SeedSplitAllocations()
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        var firstCategory = SelectedCategory ?? CategoryChoices.FirstOrDefault();
        var secondCategory = CategoryChoices.FirstOrDefault(choice => choice.Key != firstCategory?.Key);
        var firstAmount = Amount > 0m ? decimal.Round(Amount / 2m, 2) : 0m;
        var secondAmount = Amount > 0m ? Amount - firstAmount : 0m;
        AddSplitEditor(firstCategory, firstAmount > 0m ? FormatAmount(firstAmount) : string.Empty);
        if (!IsCurrentTemplateApply(frame)) return;
        AddSplitEditor(secondCategory, secondAmount > 0m ? FormatAmount(secondAmount) : string.Empty);
    }

    private void AddSplitEditor(TransactionCategoryChoice? selectedCategory, string amountText)
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        var editor = new TransactionSplitEditor(
            CategoryChoices,
            selectedCategory,
            amountText,
            RemoveSplit);
        editor.PropertyChanged += OnSplitEditorPropertyChanged;
        SplitAllocations.Add(editor);
        if (!IsCurrentTemplateApply(frame)) return;
        OnPropertyChanged(nameof(SplitSummary));
    }

    private void ClearSplitAllocations()
    {
        var frame = _templateApplyFrame;
        if (!IsCurrentTemplateApply(frame)) return;
        foreach (var split in SplitAllocations)
            split.PropertyChanged -= OnSplitEditorPropertyChanged;
        SplitAllocations.Clear();
        if (!IsCurrentTemplateApply(frame)) return;
        OnPropertyChanged(nameof(SplitSummary));
    }

    private void OnSplitEditorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is TransactionSplitEditor split && e.PropertyName == nameof(TransactionSplitEditor.AmountText))
        {
            split.ParsedAmount = decimal.TryParse(
                split.AmountText.Replace(",", string.Empty, StringComparison.Ordinal),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var amount)
                ? amount
                : 0m;
        }
        OnPropertyChanged(nameof(SplitSummary));
    }

    private void AppendCalculatorDigit(char digit)
    {
        var current = _calculatorStartsNewEntry ? "0" : AmountText;
        var candidate = current == "0" ? digit.ToString() : current + digit;
        if (!IsCalculatorEntryValid(candidate))
            return;
        AmountText = candidate;
        _calculatorStartsNewEntry = false;
    }

    private void AppendCalculatorDecimal()
    {
        var current = _calculatorStartsNewEntry ? "0" : AmountText;
        if (!current.Contains('.', StringComparison.Ordinal))
            AmountText = current + ".";
        _calculatorStartsNewEntry = false;
    }

    private void BackspaceCalculator()
    {
        if (_calculatorStartsNewEntry)
            return;
        AmountText = AmountText.Length <= 1 ? "0" : AmountText[..^1];
    }

    private void SetCalculatorOperator(string operation)
    {
        if (!TryReadCalculatorAmount(out var current))
        {
            StatusText = "Enter a valid amount before choosing an operation.";
            return;
        }

        if (_calculatorOperator is not null && !_calculatorStartsNewEntry &&
            !TryApplyCalculatorOperation(current))
        {
            return;
        }
        else if (_calculatorOperator is null)
        {
            _calculatorAccumulator = current;
        }

        _calculatorOperator = operation;
        _calculatorStartsNewEntry = true;
        CalculatorContext = $"{FormatAmount(_calculatorAccumulator ?? current)} {operation}";
    }

    private void EvaluateCalculator()
    {
        if (_calculatorOperator is null || _calculatorAccumulator is null ||
            !TryReadCalculatorAmount(out var operand))
        {
            return;
        }

        if (TryApplyCalculatorOperation(operand))
            ClearCalculatorOperation(startsNewEntry: true);
    }

    private bool TryApplyCalculatorOperation(decimal operand)
    {
        try
        {
            if (_calculatorOperator == "/" && operand == 0m)
            {
                StatusText = "Cannot divide by zero.";
                return false;
            }

            var result = _calculatorOperator switch
            {
                "+" => checked(_calculatorAccumulator!.Value + operand),
                "-" => checked(_calculatorAccumulator!.Value - operand),
                "*" => checked(_calculatorAccumulator!.Value * operand),
                "/" => _calculatorAccumulator!.Value / operand,
                _ => operand,
            };
            result = decimal.Round(result, 2, MidpointRounding.AwayFromZero);
            if (decimal.Abs(result) > TransactionCaptureService.MaximumAmount)
            {
                StatusText = "The calculator result is too large to store safely.";
                return false;
            }

            _calculatorAccumulator = result;
            AmountText = FormatAmount(result);
            Amount = result;
            return true;
        }
        catch (OverflowException)
        {
            StatusText = "The calculator result is too large to store safely.";
            return false;
        }
    }

    private bool TryReadCalculatorAmount(out decimal amount)
        => decimal.TryParse(
            AmountText.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out amount);

    private static bool IsCalculatorEntryValid(string value)
    {
        var parts = value.Split('.');
        return parts.Length <= 2 &&
               parts[0].TrimStart('-').Length <= 16 &&
               (parts.Length == 1 || parts[1].Length <= 2) &&
               decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _);
    }

    private void ClearCalculator()
    {
        AmountText = "0";
        Amount = 0m;
        ClearCalculatorOperation();
    }

    private void ClearCalculatorOperation(bool startsNewEntry = false)
    {
        _calculatorAccumulator = null;
        _calculatorOperator = null;
        _calculatorStartsNewEntry = startsNewEntry;
        CalculatorContext = string.Empty;
    }

    private static string FormatAmount(decimal value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);

}

public sealed record AccountChoice(Guid Id, string Label, decimal Balance, Currency Currency) : LabeledChoice(Label);

public sealed record TransactionTypeChoice(TransactionType Value, string Label) : LabeledChoice(Label);

public sealed class TransactionCaptureTemplateItemViewModel
{
    public Guid Id => Template.Id;
    public string Name => Template.Name;
    public string AmountText => $"{Template.Currency} {Template.Amount:0.00}";
    public string DetailText { get; }
    public bool IsAvailable => Template.IsAvailable;
    public string AvailabilityText => Template.UnavailableReason ?? string.Empty;
    public IRelayCommand ApplyCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }

    private TransactionCaptureTemplateDto Template { get; }

    public TransactionCaptureTemplateItemViewModel(
        TransactionCaptureTemplateDto template,
        Action<TransactionCaptureTemplateDto> apply,
        Func<TransactionCaptureTemplateDto, Task> delete)
    {
        Template = template;
        var destination = template.TransferToAccountName is null
            ? string.Empty
            : $" to {template.TransferToAccountName}";
        DetailText = $"{template.TransactionType} | {template.AccountName}{destination} | {template.CategoryDisplayName}";
        ApplyCommand = new RelayCommand(() => apply(template), () => template.IsAvailable);
        DeleteCommand = new AsyncRelayCommand(() => delete(template));
    }
}

public partial class TransactionSplitEditor : ObservableObject
{
    public IReadOnlyList<TransactionCategoryChoice> CategoryChoices { get; }

    [ObservableProperty]
    private TransactionCategoryChoice? _selectedCategory;

    [ObservableProperty]
    private string _amountText;

    public decimal ParsedAmount { get; set; }
    public IRelayCommand RemoveCommand { get; }

    public TransactionSplitEditor(
        IReadOnlyList<TransactionCategoryChoice> categoryChoices,
        TransactionCategoryChoice? selectedCategory,
        string amountText,
        Action<TransactionSplitEditor> remove)
    {
        CategoryChoices = categoryChoices;
        _selectedCategory = selectedCategory;
        _amountText = amountText;
        RemoveCommand = new RelayCommand(() => remove(this));
        ParsedAmount = decimal.TryParse(
            amountText,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var amount)
            ? amount
            : 0m;
    }
}
