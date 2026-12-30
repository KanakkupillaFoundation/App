using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.ViewModels;

public partial class AddEditGoalViewModel
{
    private readonly IFormRecoveryStoreFactory? _formRecoveryStores;
    private FormRecoveryActions<GoalFormRawInput>? _draftRecovery;

    public FormRecoveryActions<GoalFormRawInput> DraftRecovery => _draftRecovery ??= CreateDraftRecovery();

    private FormRecoveryActions<GoalFormRawInput> CreateDraftRecovery()
    {
        var originalSession = _rawRecovery;
        var adapter = new FormRecoveryActions<GoalFormRawInput>(CaptureRawRecoveryInput,
            raw => originalSession = AcceptRawRecoveryInput(raw), () => originalSession,
            CanUseDraft, CanProjectDraft, ProjectDraft, FormRecoveryCodecs.Goal.EncodeRaw,
            () => _formRecoveryStores?.CreateRecordIdentity() ?? throw new InvalidOperationException("Protected draft storage is unavailable."));
        if (UsesOwnedRecovery) adapter.EnrollOwnedHistory(this, _work);
        return adapter;
    }

    private bool CanUseDraft() => !_work.IsClosing && _isActive && !IsSaving && _formRecoveryLock?.IsUnlocked == true;
    private void RequireDraftVisit()
    {
        if (!CanUseDraft()) throw new InvalidOperationException("The original editor visit is no longer available.");
    }
    private IConditionalDocumentStore<FormRecoveryPayload<GoalFormRawInput>>? CreateDraftStore()
        => _formRecoveryStores?.Create(new FormRecoverySlot(FormRecoveryKind.Goal, string.Empty), FormRecoveryCodecs.Goal);

    private void RetireDraftCommands(FormRecoveryActions<GoalFormRawInput>? adapter,
        FormRecoverySession<GoalFormRawInput>? session, long ordinal, PresentationCleanup cleanup)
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

    private bool CanProjectDraft(GoalFormRawInput raw)
        => raw.EditingId == EditingId && AvailableCurrencies.Contains(raw.Currency) &&
           (raw.TemplateKey is null || Templates.Any(template => template.Key == raw.TemplateKey));

    // Restore exact raw/cached fields before notifying; generated setters can parse or run edit hooks.
#pragma warning disable MVVMTK0034
    private void ProjectDraft(GoalFormRawInput raw)
    {
        RequireDraftVisit();
        _selectedTemplate = raw.TemplateKey is { } key ? Templates.First(template => template.Key == key) : null;
        _name = raw.Name!;
        _targetAmount = raw.CachedTargetAmount; _targetAmountText = raw.TargetAmountText!;
        _manualSavedAmount = raw.CachedManualSavedAmount; _manualSavedAmountText = raw.ManualSavedAmountText!;
        _currency = raw.Currency; _startDate = raw.StartDate;
        _hasTargetDate = raw.HasTargetDate; _targetDate = raw.TargetDate; _iconKey = raw.IconKey;
        OnPropertyChanged(string.Empty);
    }
#pragma warning restore MVVMTK0034
}
