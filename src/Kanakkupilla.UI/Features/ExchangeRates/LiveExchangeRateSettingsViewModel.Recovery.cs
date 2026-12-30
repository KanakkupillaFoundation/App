using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class LiveExchangeRateSettingsViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<FxFormRawInput>? _draftRecovery;

    public FormRecoveryActions<FxFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();
    private FormRecoveryActions<FxFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<FxFormRawInput>(CaptureRawRecoveryInput,
            raw => originalSession = AcceptDraftRaw(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, FormRecoveryCodecs.Fx.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work!);
        return adapter;
    }

    private bool CanUseDraft() => _recoveryActive && _work?.IsClosing != true && !IsBusy && _appLock?.IsUnlocked == true;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<FxFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Fx, string.Empty), FormRecoveryCodecs.Fx);

    private void RetireDraftCommands(FormRecoveryActions<FxFormRawInput>? adapter,
        FormRecoverySession<FxFormRawInput>? session, long originalOrdinal, PresentationCleanup cleanup)
    {
        if (session is not null)
        {
            cleanup.Attempt(session.CloseInput);
            if (UsesOwnedRecovery) cleanup.Attempt(() => TryRelinquishOwnedClosedInput(session));
        }
        if (adapter is not null) cleanup.Attempt(adapter.Detach);
        if (originalOrdinal != _transitionOrdinal) return;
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

    private FormRecoverySession<FxFormRawInput> AcceptDraftRaw(FxFormRawInput raw)
    {
        RequireDraftVisit();
        var visit = _visit.Capture();
        if (!TryAcceptRawRecoveryInput(visit, raw, out var session))
            throw new InvalidOperationException("The original live-rate editor input is no longer current.");
        RequireDraftVisit();
        return session;
    }

    private bool CanProjectDraft(FxFormRawInput raw) => raw.CredentialRequired;
    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(FxFormRawInput raw)
    {
        var owner = CapturePublicationOwner();
        RequireDraftVisit();
        if (!IsCurrentPublicationOwner(owner)) throw new OperationCanceledException("The original draft presentation ended.");
        _isLiveEnabled = raw.IsLiveEnabled;
        // The original live key and privacy-cleared state are deliberately untouched.
        OnPropertyChanged(nameof(IsLiveEnabled));
        if (!IsCurrentPublicationOwner(owner)) throw new OperationCanceledException("The original draft presentation ended.");
    }
#pragma warning restore MVVMTK0034
}
