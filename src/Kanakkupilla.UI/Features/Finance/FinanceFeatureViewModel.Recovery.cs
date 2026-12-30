using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class FinanceFeatureViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<FinanceFormRawInput>? _draftRecovery;

    public FormRecoveryActions<FinanceFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();
    private FormRecoveryActions<FinanceFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<FinanceFormRawInput>(CaptureRawRecoveryInput,
            raw => originalSession = AcceptDraftRaw(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, DraftCodec.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work!);
        return adapter;
    }

    private bool CanUseDraft() => !_work.IsClosing && _isActive && !IsBusy && _formRecoveryLock?.IsUnlocked == true;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<FinanceFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Finance, _featureId), DraftCodec);

    private void RetireDraftCommands(FormRecoveryActions<FinanceFormRawInput>? adapter,
        FormRecoverySession<FinanceFormRawInput>? session, long originalOrdinal, PresentationCleanup cleanup)
    {
        if (session is not null)
        {
            cleanup.Attempt(session.CloseInput);
            if (UsesOwnedRecovery) cleanup.Attempt(() => TryRelinquishOwnedClosedInput(session));
        }
        if (adapter is not null) cleanup.Attempt(adapter.Detach);
        if (originalOrdinal != _navigationVersion) return;
        try { OnPropertyChanged(nameof(DraftRecovery)); }
        catch (Exception error)
        {
            _draftPublicationFailure ??= error;
            cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw());
            if (adapter is not null) cleanup.Attempt(() => adapter.RecordPresentationFailure(error));
        }
    }
    private Exception? _draftPublicationFailure;
    public Exception? FirstDraftPresentationFailure => _draftPublicationFailure;

    private FormRecoverySession<FinanceFormRawInput> AcceptDraftRaw(FinanceFormRawInput raw)
    {
        RequireDraftVisit();
        var navigation = _navigationVersion;
        var cancellation = _visitCancellation.Token;
        if (!TryAcceptRawRecoveryInput(navigation, cancellation, raw, out var session))
            throw new InvalidOperationException("The original financial editor input is no longer current.");
        RequireDraftVisit();
        return session;
    }

    private readonly IAppLockState? _formRecoveryLock;

    private FormRecoveryJsonCodec<FinanceFormRawInput>? _financeDraftCodec;
    private FormRecoveryJsonCodec<FinanceFormRawInput> DraftCodec => _financeDraftCodec ??= FormRecoveryCodecs.Finance(_featureId);

    private bool CanProjectDraft(FinanceFormRawInput raw)
    {
        var main = raw.Main;
        var destination = main.SelectedAccountId is { } destinationId ? AccountChoices.FirstOrDefault(choice => choice.Id == destinationId) : null;
        var sources = GetSourceAccountChoices(destination);
        if (main.FeatureId != _featureId || main.EditingItemId != _editingItemId || main.IsEditing != IsEditing ||
            main.EditingCurrency != _editingCurrency || main.EditingIncomeFrequency != _editingIncomeFrequency ||
            main.EditingOwnerId != _editingOwnerId || main.EditingAccountId != _editingAccountId ||
            main.EditingSourceAccountId != _editingSourceAccountId || main.EditingExpectedDayOfMonth != _editingExpectedDayOfMonth ||
            main.EditingStartDate != _editingStartDate || main.EditingEndDate != _editingEndDate ||
            !Enum.IsDefined(main.EditingCurrency) || !Enum.IsDefined(main.EditingIncomeFrequency) ||
            main.SelectedAccountId is { } account && !AccountChoices.Any(choice => choice.Id == account && choice.Currency == main.SelectedAccountCurrency) ||
            main.SelectedSourceAccountId is { } source && !sources.Any(choice => choice.Id == source) ||
            main.SelectedGoalId is { } goal && !GoalChoices.Any(choice => choice.Id == goal) ||
            main.SelectedAssetId is { } asset && !AssetChoices.Any(choice => choice.Id == asset) ||
            main.SelectedIncomeFrequency is { } income && !IncomeFrequencyChoices.Any(choice => choice.Value == income) ||
            main.SelectedScheduleFrequency is { } schedule && !ScheduleFrequencyChoices.Any(choice => choice.Value == schedule) ||
            main.SelectedInvestmentInstrument is { } investment && !InvestmentInstrumentChoices.Any(choice => choice.Value == investment) ||
            main.SelectedSavingInstrument is { } saving && !SavingInstrumentChoices.Any(choice => choice.Value == saving)) return false;
        var ids = raw.Rows.Where(row => row.Id.HasValue).Select(row => row.Id!.Value).ToArray();
        if (ids.Length != ids.Distinct().Count()) return false;
        foreach (var saved in raw.Rows)
        {
            if (saved.Id is null)
            {
                // Informational rows carry no editable action draft or domain authority.
                if (!string.IsNullOrEmpty(saved.LoanPrepaymentAmountText) || !string.IsNullOrEmpty(saved.LoanPrepaymentNoteText) ||
                    !string.IsNullOrEmpty(saved.LoanNewAnnualRateText) || !string.IsNullOrEmpty(saved.LoanRateReasonText) ||
                    !string.IsNullOrEmpty(saved.LoanClosureReasonText)) return false;
                continue;
            }
            var row = Rows.FirstOrDefault(row => row.Id == saved.Id);
            if (row is null || saved.SelectedLoanPrepaymentStrategy is { } strategy && !row.LoanPrepaymentStrategies.Any(choice => choice.Value == strategy) ||
                saved.SelectedLoanRateChangeStrategy is { } rate && !row.LoanRateChangeStrategies.Any(choice => choice.Value == rate)) return false;
        }
        return true;
    }

    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(FinanceFormRawInput raw)
    {
        var owner = CapturePublicationOwner(); var originalRows = Rows;
        RequireDraftVisit();
        var before = CaptureRawRecoveryInput();
        var targets = raw.Rows.Where(saved => saved.Id.HasValue)
            .Select(saved => (Saved: saved, Row: originalRows.First(row => row.Id == saved.Id))).ToArray();
        void RequireOriginal()
        {
            RequireDraftVisit();
            if (!IsCurrentPublicationOwner(owner) || !ReferenceEquals(Rows, originalRows))
                throw new OperationCanceledException("The original financial draft presentation ended.");
        }
        RequireOriginal();
        var main = raw.Main with { ExistingLoanRemainingMonths = before.Main.ExistingLoanRemainingMonths };
        if (!PublishFormCopy(owner, before, main, _formTitle, _actionButtonText, _status, preserveUnselected: true))
            throw new OperationCanceledException("The original financial draft presentation changed.");
        foreach (var target in targets)
        {
            RequireOriginal();
            if (!originalRows.Contains(target.Row)) throw new OperationCanceledException("The original draft row changed.");
            target.Row.ProjectRecoveryDraft(target.Saved, RequireOriginal);
        }
        RequireOriginal(); OnPropertyChanged(string.Empty); RequireOriginal();
    }
#pragma warning restore MVVMTK0034

    private AccountChoice[] GetSourceAccountChoices(AccountChoice? destination)
        => !IsRecurringSaving || destination is null ? [] : AccountChoices.Where(account =>
            account.Id != destination.Id && account.Currency == destination.Currency).ToArray();
}

public sealed partial class FeatureRowViewModel
{
    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    internal void ProjectRecoveryDraft(FinanceRowRawInput raw, Action requireVisit)
    {
        requireVisit();
        var before = CaptureRawRecoveryInput(); var intent = ++_panelIntent;
        var expected = raw with
        {
            Id = before.Id,
            IsActive = before.IsActive,
            IsSubscriptionCanceled = before.IsSubscriptionCanceled,
            ContributionOccurrenceDate = before.ContributionOccurrenceDate,
            ScheduleOccurrenceDate = before.ScheduleOccurrenceDate,
            SubscriptionRenewalOccurrenceDate = before.SubscriptionRenewalOccurrenceDate,
            SubscriptionCancellationDate = before.SubscriptionCancellationDate,
            LoanPaymentOccurrenceDate = before.LoanPaymentOccurrenceDate,
            IsDeleteConfirmationVisible = false,
            IsSubscriptionCancellationConfirmationVisible = false,
            IsSubscriptionRenewalConfirmationVisible = false,
            IsLoanPaymentConfirmationVisible = false,
            IsLoanPrepaymentEditorVisible = false,
            IsLoanRateEditorVisible = false,
            IsLoanClosureConfirmationVisible = false,
            IsLoanReopenConfirmationVisible = false
        };
        _loanPrepaymentAmountText = raw.LoanPrepaymentAmountText; _loanPrepaymentNoteText = raw.LoanPrepaymentNoteText;
        _loanNewAnnualRateText = raw.LoanNewAnnualRateText; _loanRateReasonText = raw.LoanRateReasonText;
        _loanClosureReasonText = raw.LoanClosureReasonText; _loanActionDate = raw.LoanActionDate;
        _selectedLoanPrepaymentStrategy = raw.SelectedLoanPrepaymentStrategy is { } strategy
            ? LoanPrepaymentStrategies.First(choice => choice.Value == strategy) : null;
        _selectedLoanRateChangeStrategy = raw.SelectedLoanRateChangeStrategy is { } rate
            ? LoanRateChangeStrategies.First(choice => choice.Value == rate) : null;
        _isDeleteConfirmationVisible = _isSubscriptionCancellationConfirmationVisible = _isSubscriptionRenewalConfirmationVisible = false;
        _isLoanPaymentConfirmationVisible = _isLoanPrepaymentEditorVisible = _isLoanRateEditorVisible = false;
        _isLoanClosureConfirmationVisible = _isLoanReopenConfirmationVisible = false;
        // Actual active/canceled state, occurrence dates, service receivers and commands stay current.
        OnPropertyChanged(string.Empty);
        requireVisit();
        var after = CaptureRawRecoveryInput();
        if (!CurrentPanel(intent) || after != expected || !after.LoanActionDate.EqualsExact(expected.LoanActionDate))
            throw new OperationCanceledException("The original row draft presentation changed.");
    }
#pragma warning restore MVVMTK0034
}
