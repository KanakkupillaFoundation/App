using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class AddEditAccountViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<AccountFormRawInput>? _draftRecovery;

    public FormRecoveryActions<AccountFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();

    private FormRecoveryActions<AccountFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<AccountFormRawInput>(CaptureRawRecoveryInput,
            raw => originalSession = AcceptRawRecoveryInput(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, FormRecoveryCodecs.Account.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work);
        return adapter;
    }

    private bool CanUseDraft() => !_work.IsClosing && _isActive && !IsSaving && _formRecoveryLock?.IsUnlocked == true;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<AccountFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Account, string.Empty), FormRecoveryCodecs.Account);

    private void RetireDraftCommands(FormRecoveryActions<AccountFormRawInput>? adapter,
        FormRecoverySession<AccountFormRawInput>? session, long ordinal, PresentationCleanup cleanup)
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

    private bool CanProjectDraft(AccountFormRawInput raw)
        => raw.EditingId == EditingId && Enum.IsDefined(raw.AccountType) && Enum.IsDefined(raw.Currency) &&
           (raw.SelectedAccountType is null || AccountTypeChoices.Any(choice => choice.Value == raw.SelectedAccountType));

    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(AccountFormRawInput raw)
    {
        RequireDraftVisit();
        _name = raw.Name!;
        _accountType = raw.AccountType;
        _selectedAccountTypeChoice = raw.SelectedAccountType is { } selected
            ? AccountTypeChoices.First(choice => choice.Value == selected) : null;
        _initialBalance = raw.CachedInitialBalance;
        _initialBalanceText = raw.InitialBalanceText!;
        _currency = raw.Currency;
        OnPropertyChanged(string.Empty); // Notify only after exact raw/cached fields are assigned.
    }
#pragma warning restore MVVMTK0034
}
