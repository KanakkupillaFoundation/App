using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class GatewayConnectionSettingsViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<GatewayFormRawInput>? _draftRecovery;

    public FormRecoveryActions<GatewayFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();
    private FormRecoveryActions<GatewayFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<GatewayFormRawInput>(CaptureRawRecoveryInput,
            raw => originalSession = AcceptDraftRaw(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, FormRecoveryCodecs.Gateway.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work!);
        return adapter;
    }

    private bool CanUseDraft() => _recoveryActive && _work?.IsClosing != true && !IsBusy && CanAct;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<GatewayFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Gateway, string.Empty), FormRecoveryCodecs.Gateway);

    private void RetireDraftCommands(FormRecoveryActions<GatewayFormRawInput>? adapter,
        FormRecoverySession<GatewayFormRawInput>? session, long originalOrdinal, PresentationCleanup cleanup)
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
            if (adapter is not null) cleanup.Attempt(() => adapter.RecordPresentationFailure(error));
        }
    }
    private Exception? _draftPublicationFailure;
    public Exception? FirstDraftPresentationFailure => _draftPublicationFailure;

    private FormRecoverySession<GatewayFormRawInput> AcceptDraftRaw(GatewayFormRawInput raw)
    {
        RequireDraftVisit();
        var visit = _visit.Capture();
        if (!TryAcceptRawRecoveryInput(visit, raw, out var session))
            throw new InvalidOperationException("The original gateway draft input is no longer current.");
        RequireDraftVisit();
        return session;
    }

    private bool CanProjectDraft(GatewayFormRawInput raw) => raw.CredentialRequired;
    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(GatewayFormRawInput raw)
    {
        var owner = CapturePublicationOwner();
        RequireDraftVisit();
        if (!IsCurrentPublicationOwner(owner)) throw new OperationCanceledException("The original draft presentation ended.");
        _consentDraft = raw.ConsentDraft;
        // No address/token population or clearing and no saved-consent/provider mutation.
        OnPropertyChanged(nameof(ConsentDraft));
        if (!IsCurrentPublicationOwner(owner)) throw new OperationCanceledException("The original draft presentation ended.");
    }
#pragma warning restore MVVMTK0034
}
