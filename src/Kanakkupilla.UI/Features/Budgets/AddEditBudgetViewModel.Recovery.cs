using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class AddEditBudgetViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<BudgetFormRawInput>? _draftRecovery;

    public FormRecoveryActions<BudgetFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();

    private FormRecoveryActions<BudgetFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<BudgetFormRawInput>(CaptureRawRecoveryInput,
            raw => originalSession = AcceptRawRecoveryInput(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, FormRecoveryCodecs.Budget.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work);
        return adapter;
    }

    private bool CanUseDraft() => !_work.IsClosing && _isActive && !IsSaving && _formRecoveryLock?.IsUnlocked == true;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<BudgetFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Budget, string.Empty), FormRecoveryCodecs.Budget);

    private void RetireDraftCommands(FormRecoveryActions<BudgetFormRawInput>? adapter,
        FormRecoverySession<BudgetFormRawInput>? session, long ordinal, PresentationCleanup cleanup)
    {
        if (session is not null)
        {
            cleanup.Attempt(session.CloseInput);
            if (UsesOwnedRecovery) cleanup.Attempt(() => TryRelinquishOwnedClosedInput(session));
        }
        if (adapter is not null) cleanup.Attempt(adapter.Detach);
        if (ordinal != _visitOrdinal) return;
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

    private readonly IAppLockState? _formRecoveryLock;

    private bool CanProjectDraft(BudgetFormRawInput raw)
        => raw.EditingId == EditingId && AvailableFrequencies.Contains(raw.Frequency) && AvailableCurrencies.Contains(raw.Currency) &&
           (!raw.HasSelectedCategory || AvailableCategories.Any(choice => choice.Key == raw.SelectedCategoryKey));

    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(BudgetFormRawInput raw)
    {
        RequireDraftVisit();
        _category = raw.Category!;
        _selectedCategory = raw.HasSelectedCategory
            ? AvailableCategories.First(choice => choice.Key == raw.SelectedCategoryKey) : null;
        _limitAmount = raw.CachedLimitAmount;
        _limitAmountText = raw.LimitAmountText!;
        _frequency = raw.Frequency; _currency = raw.Currency;
        _startDate = raw.StartDate; _hasEndDate = raw.HasEndDate; _endDate = raw.EndDate;
        OnPropertyChanged(string.Empty);
    }
#pragma warning restore MVVMTK0034
}
