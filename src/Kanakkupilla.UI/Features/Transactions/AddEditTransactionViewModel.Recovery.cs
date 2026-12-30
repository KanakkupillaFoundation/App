using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class AddEditTransactionViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<TransactionFormRawInput>? _draftRecovery;

    public FormRecoveryActions<TransactionFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();

    private FormRecoveryActions<TransactionFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<TransactionFormRawInput>(
            CaptureRawRecoveryInput, raw => originalSession = AcceptRawRecoveryInput(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, FormRecoveryCodecs.Transaction.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work);
        return adapter;
    }

    private bool CanUseDraft() => !_work.IsClosing && _isActive && !IsSaving && _formRecoveryLock?.IsUnlocked == true;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<TransactionFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Transaction, string.Empty), FormRecoveryCodecs.Transaction);

    // Source46: only captured old receivers are retired; all publication was ended before this call.
    private void RetireDraftCommands(FormRecoveryActions<TransactionFormRawInput>? originalAdapter,
        FormRecoverySession<TransactionFormRawInput>? originalSession, int navigation, PresentationCleanup cleanup)
    {
        if (originalSession is not null)
        {
            cleanup.Attempt(originalSession.CloseInput);
            if (UsesOwnedRecovery) cleanup.Attempt(() => TryRelinquishOwnedClosedInput(originalSession));
        }
        if (originalAdapter is not null) cleanup.Attempt(originalAdapter.Detach);
        if (navigation != _navigationVersion) return;
        try { OnPropertyChanged(nameof(DraftRecovery)); }
        catch (Exception error)
        {
            _draftPublicationFailure ??= error;
            cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw());
            if (originalAdapter is not null) cleanup.Attempt(() => originalAdapter.RecordPresentationFailure(error));
        }
    }
    private Exception? _draftPublicationFailure;
    public Exception? FirstDraftPresentationFailure => _draftPublicationFailure;

    private readonly IAppLockState? _formRecoveryLock;

    private bool CanProjectDraft(TransactionFormRawInput raw)
    {
        if (raw.EditingId != EditingId || raw.TransactionType != TransactionType ||
            !TransactionTypeChoices.Any(choice => choice.Value == raw.TransactionType) ||
            raw.SelectedTransactionType is { } type && !TransactionTypeChoices.Any(choice => choice.Value == type) ||
            raw.SelectedAccountId != raw.SelectedAccount?.Id ||
            raw.SelectedAccount is { } account && !AccountChoices.Any(choice => choice.Id == account.Id && choice.Currency == account.Currency) ||
            raw.SelectedTransferAccount is { } transfer && !AccountChoices.Any(choice => choice.Id == transfer.Id && choice.Currency == transfer.Currency) ||
            raw.SelectedCategory is { } category && !CategoryChoices.Any(choice => choice.Key == category.Key) ||
            raw.SelectedTags.IsDefault || raw.SplitAllocations.IsDefault) return false;
        return raw.SplitAllocations.Select((row, ordinal) => row.Ordinal == ordinal &&
            (row.SelectedCategory is null || CategoryChoices.Any(choice => choice.Key == row.SelectedCategory.Key))).All(valid => valid);
    }

    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(TransactionFormRawInput raw)
    {
        RequireDraftVisit();
        var splits = raw.SplitAllocations.Select(row => new TransactionSplitEditor(CategoryChoices,
            row.SelectedCategory is { } category ? CategoryChoices.First(choice => choice.Key == category.Key) : null,
            row.AmountText, RemoveSplit)
        { ParsedAmount = row.CachedParsedAmount }).ToArray();
        _amountText = raw.AmountText; _amount = raw.CachedAmount;
        _transactionDateText = raw.TransactionDateText; _transactionDate = raw.CachedTransactionDate;
        _category = raw.Category; _note = raw.Note; _correctionReason = raw.CorrectionReason;
        _tagInput = raw.TagInput; _templateName = raw.TemplateName; _calculatorContext = raw.CalculatorContext;
        _transactionType = raw.TransactionType;
        _selectedTransactionType = raw.SelectedTransactionType is { } type ? TransactionTypeChoices.First(choice => choice.Value == type) : null;
        _selectedAccountId = raw.SelectedAccountId;
        _selectedAccount = raw.SelectedAccount is { } account ? AccountChoices.First(choice => choice.Id == account.Id) : null;
        _selectedTransferAccount = raw.SelectedTransferAccount is { } transfer ? AccountChoices.First(choice => choice.Id == transfer.Id) : null;
        _selectedCategory = raw.SelectedCategory is { } category ? CategoryChoices.First(choice => choice.Key == category.Key) : null;
        _isSplit = raw.IsSplit; _isAdvancedExpanded = raw.IsAdvancedExpanded;
        // Historical operation flags never recreate current work, confirmations or a saved-record ACK.
        _isSaving = false; _isRecordSaved = false; _isConfirming = false;
        _confirmationAmountText = _confirmationSummary = _confirmationDisclosure = string.Empty;
        _calculatorAccumulator = raw.CalculatorAccumulator; _calculatorOperator = raw.CalculatorOperator;
        _calculatorStartsNewEntry = raw.CalculatorStartsNewEntry;
        foreach (var split in SplitAllocations) split.PropertyChanged -= OnSplitEditorPropertyChanged;
        SplitAllocations.Clear(); RequireDraftVisit();
        foreach (var split in splits)
        {
            split.PropertyChanged += OnSplitEditorPropertyChanged;
            SplitAllocations.Add(split); RequireDraftVisit();
        }
        SelectedTags.Clear(); RequireDraftVisit();
        foreach (var tag in raw.SelectedTags) { SelectedTags.Add(tag); RequireDraftVisit(); }
        OnPropertyChanged(string.Empty);
    }
#pragma warning restore MVVMTK0034
}
