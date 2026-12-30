using Innvt.Framework.Avalonia.Presentation;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;

using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Edits a device-owned provider connection without reading its stored secret.</summary>
public partial class LiveExchangeRateSettingsViewModel : ViewModelBase
{
    private readonly ILiveExchangeRateService _rates;
    private readonly ILiveExchangeRateSession _session;
    private readonly ILocalDataOperationCoordinator? _localData;
    private readonly ILocalizationService? _localization;
    private readonly IAppLockState? _appLock;
    private readonly PresentationVisit _visit = new();
    private readonly IAppWorkLifetime? _work;
    private readonly TimeProvider _timeProvider;
    private bool _recoveryActive = true;
    private OriginalProviderAction? _currentOriginalAction;
    public OriginalProviderAction? CurrentOriginalAction { get => LegacyRecoveryDiagnostic(_currentOriginalAction); private set => _currentOriginalAction = value; }
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<FxFormRawInput>.OriginalWork? LastOriginalActionCustody { get; private set; }
    internal bool HasDraftRecoveryAdapter => _draftRecovery is not null;

    private FormRecoverySession<FxFormRawInput>? _rawRecovery;
    private bool _privacyCleared;

    public FxFormRawInput CaptureRawRecoveryInput() => new(IsLiveEnabled, true, _privacyCleared);
    public FormRecoverySnapshot<FxFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        var visit = _visit.Capture();
        if (!_recoveryActive || !_visit.IsCurrent(visit))
            throw new InvalidOperationException("The current editor recovery publication is detached.");
        var raw = CaptureRawRecoveryInput();
        if (!TryAcceptRawRecoveryInput(visit, raw, out var session))
            throw new InvalidOperationException("The original live-rate editor input is no longer current.");
        return session.Current;
    }

    private bool TryAcceptRawRecoveryInput(PresentationVisitSnapshot visit, FxFormRawInput raw,
        [NotNullWhen(true)] out FormRecoverySession<FxFormRawInput>? session)
    {
        session = null;
        if (!_recoveryActive || !_visit.IsCurrent(visit)) return false;
        var expected = _rawRecovery;
        if (expected is not null)
        {
            if (UsesOwnedRecovery) expected.AcceptOwnedInput(raw);
            else expected.AcceptInput(raw);
            session = expected;
            return true;
        }

        var visibleBefore = CaptureRawRecoveryInput(); // Three flags only, never the credential draft.
        var store = CreateDraftStore();
        if (!_recoveryActive || !_visit.IsCurrent(visit) || !ReferenceEquals(_rawRecovery, expected) ||
            CaptureRawRecoveryInput() != visibleBefore) return false;
        session = _recoveryRetentionScope is null ? new(this, raw, store) :
            new(this, raw, store, long.MaxValue, new FormRecoveryRetentionPolicy(3, 1),
                _recoveryRetentionScope, _formRecoveryStores!, _recoveryHistoryUseIdentity!); // Legacy construction has no external callbacks.
        _rawRecovery = session;
        return true;
    }
    private CancellationTokenSource? _operationCancellation;
    private long _request;
    private Action? _statusHandler, _sensitiveHandler;
    private bool _statusChangePending;

    public override string Title => "Live exchange rates";
    public ObservableCollection<LiveExchangeRateQuoteRow> Quotes { get; private set; } = new();

    private string _apiKeyDraft = string.Empty;
    private bool _isLiveEnabled;
    private bool _hasApiKey;
    private bool _isBusy;
    private bool _isConfigurationLoaded;
    private string _keyStatus = string.Empty;
    private string _rateStatus = string.Empty;
    private string _asOfText = string.Empty;
    private string _fetchedAtText = string.Empty;
    private string _nextUpdateText = string.Empty;
    private string _actionStatus = string.Empty;

    public bool CanManageConnection => IsConfigurationLoaded && !IsBusy;

    public LiveExchangeRateSettingsViewModel(
        ILiveExchangeRateService rates,
        ILiveExchangeRateSession session,
        ILocalDataOperationCoordinator? localData = null,
        ILocalizationService? localization = null,
        IAppLockState? appLock = null,
        IAppWorkLifetime? work = null,
        TimeProvider? timeProvider = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        [FromKeyedServices(FormRecoveryKind.Fx)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
    {
        _formRecoveryStores = formRecoveryStores;
        _recoveryRetentionScope = recoveryRetentionScope;
        if (recoveryRetentionScope is not null)
        {
            if (recoveryRetentionScope.MaximumUnresolvedFrames != 3 || recoveryRetentionScope.MaximumAcknowledgedHistory != 1 ||
                formRecoveryStores is null || work is null)
                throw new ArgumentException("The original C3/H1 recovery family and work owner are required.", nameof(recoveryRetentionScope));
            _recoveryHistoryUseIdentity = recoveryRetentionScope.CreateHistoryUseIdentity(formRecoveryStores);
        }

        _rates = rates;
        _session = session;
        _localData = localData;
        _localization = localization;
        _appLock = appLock;
        _work = work;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public override async Task OnNavigatedToAsync()
    {
        var repeatedActiveEntry = _hasEnteredProviderVisit && _recoveryActive;
        var oldCancellation = _operationCancellation; _operationCancellation = null;
        _statusChangePending = false;
        var retiredQuotes = repeatedActiveEntry ? Quotes : null;
        if (repeatedActiveEntry)
        {
            Quotes = new(); if (!string.IsNullOrEmpty(_apiKeyDraft)) MarkCredentialDraftChanged();
            _apiKeyDraft = string.Empty; _privacyCleared = true;
            _isBusy = _isConfigurationLoaded = _isLiveEnabled = _hasApiKey = false;
            _keyStatus = _rateStatus = _asOfText = _fetchedAtText = _nextUpdateText = _actionStatus = string.Empty;
        }
        var oldVisit = _visit.Capture();
        var ordinal = ++_transitionOrdinal;
        _recoveryActive = false; _publicationFrame = null; _request++;
        var cleanup = new PresentationCleanup();
        var retireOriginal = CaptureOriginalRetirement(ordinal, includeSubscriptions: true);
        retireOriginal(cleanup);
        if (oldCancellation is not null) cleanup.Attempt(oldCancellation.Cancel);
        if (retiredQuotes is not null) cleanup.Attempt(retiredQuotes.Clear);
        if (repeatedActiveEntry && ordinal == _transitionOrdinal) cleanup.Attempt(() => NotifyRetiredPresentation(ordinal));
        if (cleanup.FailureCount != 0)
        {
            if (_visit.Capture() == oldVisit) cleanup.Attempt(_visit.Leave);
            cleanup.ThrowIfFailed();
        }
        if (ordinal != _transitionOrdinal) return;
        _visit.Enter();
        if (ordinal != _transitionOrdinal) return;
        _recoveryActive = true; _hasEnteredProviderVisit = true;

        var visit = _visit.Capture();
        AttachOriginalSubscriptions(visit, ordinal);
        if (ordinal != _transitionOrdinal || !_visit.IsCurrent(visit)) return;
        await LoadStatusAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        var oldVisit = _visit.Capture();
        var ordinal = ++_transitionOrdinal;
        _recoveryActive = false; _publicationFrame = null; _request++;
        var cancellation = _operationCancellation; _operationCancellation = null;
        _statusChangePending = false;
        var previousQuotes = Quotes; Quotes = new();
        if (!string.IsNullOrEmpty(_apiKeyDraft)) MarkCredentialDraftChanged();
        _apiKeyDraft = string.Empty; _privacyCleared = true;
        _isBusy = _isConfigurationLoaded = _isLiveEnabled = _hasApiKey = false;
        _keyStatus = _rateStatus = _asOfText = _fetchedAtText = _nextUpdateText = _actionStatus = string.Empty;
        var cleanup = new PresentationCleanup();
        var retireOriginal = CaptureOriginalRetirement(ordinal, includeSubscriptions: true);
        retireOriginal(cleanup);
        if (_visit.Capture() == oldVisit) cleanup.Attempt(_visit.Leave);
        if (cancellation is not null) cleanup.Attempt(cancellation.Cancel);
        cleanup.Attempt(previousQuotes.Clear);
        if (ordinal == _transitionOrdinal) cleanup.Attempt(() => NotifyRetiredPresentation(ordinal));
        cleanup.ThrowIfFailed();
        return Task.CompletedTask;
    }

    private void ClearSensitiveDraft()
    {
        var ordinal = ++_transitionOrdinal;
        _publicationFrame = null; _request++;
        var cancellation = _operationCancellation; _operationCancellation = null;
        _statusChangePending = false;
        var keyChanged = !string.IsNullOrEmpty(_apiKeyDraft);
        _apiKeyDraft = string.Empty; _privacyCleared = true;
        if (keyChanged) MarkCredentialDraftChanged();
        // Capture the retired roots before the external generation getter can reenter.
        var retireOriginal = CaptureOriginalRetirement(ordinal, includeSubscriptions: false);
        var cleanup = new PresentationCleanup();
        PublicationOwner? owner = null;
        cleanup.Attempt(() => owner = CapturePublicationOwner());
        retireOriginal(cleanup);
        if (cancellation is not null) cleanup.Attempt(cancellation.Cancel);
        if (owner is not null && ordinal == _transitionOrdinal && SamePublicationOwner(owner))
            cleanup.Attempt(() => NotifyPrivateDraftClear(owner, keyChanged));
        if (owner is not null && ordinal == _transitionOrdinal && SamePublicationOwner(owner))
            cleanup.Attempt(() => PublishOriginal(owner, () => IsBusy = false));
        cleanup.ThrowIfFailed();
    }

    public async Task RefreshAfterLocalDataActionAsync()
    {
        var visit = _visit.Capture(); var request = _request; var ordinal = _transitionOrdinal;
        var clearedEditVersion = unchecked(_credentialEditVersion + (string.IsNullOrEmpty(_apiKeyDraft) ? 0 : 1));
        ClearSensitiveDraft();
        if (_visit.Capture() != visit || _request != request + 1 || _transitionOrdinal != ordinal + 1 ||
            _credentialEditVersion != clearedEditVersion || !_recoveryActive || !_visit.IsCurrent(visit)) return;
        await LoadStatusAsync();
    }

    private void OnRatesChanged()
    {
        // Keep a late protected-state notification without superseding the active command.
        if (IsBusy) _statusChangePending = true;
        else _ = LoadStatusAsync();
    }

    private Task LoadStatusAsync()
        => ExecuteAsync(ct => OriginalRates.BeginGetStatusAsync(ct), string.Empty,
            kind: "status", budget: TimeSpan.FromSeconds(2), requireManage: false);

    private ILiveExchangeRateOriginalOperations OriginalRates => _rates as ILiveExchangeRateOriginalOperations
        ?? throw new InvalidOperationException("The original provider operation is unavailable.");
    private ILiveExchangeRateSessionOriginalOperations OriginalSession => _session as ILiveExchangeRateSessionOriginalOperations
        ?? throw new InvalidOperationException("The original session operation is unavailable.");

    [RelayCommand]
    private async Task CheckProtectedConnectionAsync()
    {
        if (IsBusy) return;
        await LoadStatusAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveApiKeyAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        if (!SamePublicationOwner(owner)) return;
        var rawKey = _apiKeyDraft; var changed = !string.IsNullOrEmpty(rawKey);
        _apiKeyDraft = string.Empty; _privacyCleared = true;
        if (changed) MarkCredentialDraftChanged();
        editVersion = _credentialEditVersion;
        var expected = raw with { CredentialDraftWasPrivacyCleared = true };
        NotifyPrivateDraftClear(owner, changed);
        if (!IsCurrentPublicationOwner(owner) || !CanManageConnection || CaptureRawRecoveryInput() != expected || _credentialEditVersion != editVersion) return;
        if (!ExchangeRateApiKeyPolicy.TryNormalize(rawKey, out var key))
        {
            PublishActionStatus(owner, CaptureProviderCopy(), TextForOwner(owner, "LiveRates.InvalidKeyFormat", "Enter the existing API key from your ExchangeRate-API account."));
            return;
        }
        var success = TextForOwner(owner, "LiveRates.KeySaved", "Key saved in protected device storage. Enable updates or select Refresh rates to validate it.");
        await ExecuteAsync(ct => OriginalRates.BeginReplaceApiKeyAsync(key, ct), success,
            configurationChanged: true, kind: "replace", capturedOwner: owner, capturedRaw: expected, capturedCredentialEditVersion: editVersion);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RemoveApiKeyAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        var success = TextForOwner(owner, "LiveRates.KeyRemoved", "Key removed and updates disabled. The dated public-rate cache is retained; manual rates are used.");
        await ExecuteAsync(ct => OriginalRates.BeginRemoveApiKeyAsync(ct), success,
            configurationChanged: true, kind: "remove", budget: TimeSpan.FromSeconds(2), capturedOwner: owner, capturedRaw: raw, capturedCredentialEditVersion: editVersion);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleEnabledAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        if (!CanManageConnection || !IsCurrentPublicationOwner(owner)) return;
        var enable = !IsLiveEnabled;
        if (enable && !HasApiKey)
        {
            PublishActionStatus(owner, CaptureProviderCopy(), TextForOwner(owner, "LiveRates.SaveKeyFirst", "Save your provider API key before enabling live rates.")); return;
        }
        var success = enable ? TextForOwner(owner, "LiveRates.Enabled", "Live rates enabled. One shared dated table supplies current indicative valuations.")
            : TextForOwner(owner, "LiveRates.Disabled", "Live rates disabled. Saved manual rates are used for current valuations.");
        await ExecuteAsync(ct => OriginalRates.BeginSetEnabledAsync(enable, ct), success, configurationChanged: true,
            refreshAfterEnable: enable, kind: "enable", capturedOwner: owner, capturedRaw: raw, capturedCredentialEditVersion: editVersion);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshRatesAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        var success = TextForOwner(owner, "LiveRates.RefreshComplete", "Rate status checked. A fresh cached table is reused until the provider's next update.");
        await ExecuteAsync(ct => OriginalSession.BeginRefreshAsync(ct), success, kind: "refresh", budget: TimeSpan.FromSeconds(17), capturedOwner: owner, capturedRaw: raw, capturedCredentialEditVersion: editVersion);
    }

    private async Task ExecuteAsync(
        Func<CancellationToken, Task<LiveExchangeRateStatusDto>> action, string successText,
        bool configurationChanged = false, bool refreshAfterEnable = false,
        string kind = "mutation", TimeSpan? budget = null, bool requireManage = true, PublicationOwner? capturedOwner = null, FxFormRawInput? capturedRaw = null, long? capturedCredentialEditVersion = null)
    {
        var originalOwner = capturedOwner ?? CapturePublicationOwner();
        var owner = originalOwner;
        var originalRaw = capturedRaw ?? CaptureRawRecoveryInput();
        var originalEditVersion = capturedCredentialEditVersion ?? _credentialEditVersion;
        if (!IsCurrentPublicationOwner(originalOwner) || CaptureRawRecoveryInput() != originalRaw || _credentialEditVersion != originalEditVersion) return;
        if (UsesOwnedRecovery)
        {
            await RunOwnedProviderAsync(new(originalOwner, originalRaw, originalEditVersion), action, successText, kind,
                budget ?? TimeSpan.FromSeconds(4), configurationChanged, refreshAfterEnable, requireManage);
            return;
        }

        var visit = _visit.Capture();
        if (!(_visit.IsCurrent(visit) && (!requireManage || CanManageConnection) && _appLock?.IsUnlocked != false) || _work?.IsClosing == true) return;
        var observation = new OriginalActionFullTaskObserver();
        LastOriginalFullTaskObservation = observation;
        var refusalGeneration = Generation;
        observation.Start(_work);
        if (!observation.HasObserverAdmission)
        {
            try { await observation.RejectAdmissionAsync(); }
            catch (Exception) when (observation.ObserverAdmissionFailure is not null)
            {
                // The SAME retained binding owns the actual refusal; no action/context was constructed.
                if (_visit.IsCurrent(visit) && Generation == refusalGeneration && _appLock?.IsUnlocked != false)
                    PublishActionStatus(owner, CaptureProviderCopy(), Text("LiveRates.ActionError", "The provider connection could not be updated. Your recorded amounts are unchanged."));
                return; // Preserve the optional provider caller's existing refusal behavior.
            }
            return;
        }
        Exception? callerFailure = null;
        FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
        try
        {
            if (!IsCurrentPublicationOwner(originalOwner) || CaptureRawRecoveryInput() != originalRaw || _credentialEditVersion != originalEditVersion) return;
            var request = ++_request;
            owner = originalOwner with { Request = request };
            var generation = Generation;
            var raw = originalRaw;
            if (!TryAcceptRawRecoveryInput(visit, raw, out var session) ||
                !IsCurrent(visit, request, generation) || (requireManage && !CanManageConnection) ||
                _appLock?.IsUnlocked == false || !IsCurrentPublicationOwner(owner) ||
                _credentialEditVersion != originalEditVersion || CaptureRawRecoveryInput() != raw)
                throw new InvalidOperationException("The original live-rate editor input is no longer current.");
            var snapshot = session.Current;
            var originalCustody = FormRecoveryActions<FxFormRawInput>.RetainOriginalActionWork(
                session, snapshot.ImmutablePayload.ImmutableRawInput, observation);
            custody = originalCustody;
            LastOriginalActionCustody = originalCustody;
            var context = new OriginalProviderAction(kind, session) { Owner = originalOwner with { Request = request }, Custody = originalCustody, ExpectedInput = raw, ReadCurrentInput = CaptureRawRecoveryInput, ExpectedCredentialEditVersion = originalEditVersion, ReadCredentialEditVersion = () => _credentialEditVersion };
            context.FullTaskObservation = observation;
            originalCustody.AttachActionReceiver(context);
            observation.BindOwner(error => context.Keep(error, propagateReportFailure: true));
            context.Action = session.CaptureSubmission(context);
            originalCustody.AttachActionFrame(context.Action);
            var entry = new TaskCompletionSource<Exception?>();
            bool entered = false;
            Task<LiveExchangeRateStatusDto?>? producedBody = null;
            Task<LiveExchangeRateStatusDto?> Produce(CancellationToken stopping)
            {
                entered = true;
                producedBody = RunOriginalActionAsync(context, entry.Task, action, successText, budget ?? TimeSpan.FromSeconds(4),
                    visit, request, generation, stopping, configurationChanged, refreshAfterEnable);
                originalCustody.AttachActionBodyTask(producedBody);
                return producedBody;
            }
            Exception? publicationFailure = null;
            try
            {
                // The actual producer is suspended before callbacks can run, even on another thread.
                context.ActualFullTask = _work is null ? Produce(CancellationToken.None) : _work.RunAsync(Produce);
                originalCustody.AttachActionFullTask(context.ActualFullTask);
                observation.SelectTask(context.ActualFullTask);
                if (IsCurrentPublicationOwner(owner) && CaptureRawRecoveryInput() == raw && _credentialEditVersion == originalEditVersion && ReferenceEquals(_rawRecovery, session))
                    _currentOriginalAction = context;
                session.RetainActionTask(context.Action, context.ActualFullTask);
                if (!ReferenceEquals(context.Action.ActualFullTask, context.ActualFullTask)
                    || (context.Action.FirstFailure is not null && (entered || !ReferenceEquals(context.Action.FirstFailureReceiver, context)))
                    || context.Action.BookkeepingFailure is not null
                    || context.Action.ArchiveFailure is not null)
                    throw new InvalidOperationException("Original action publication remains held.");
            }
            catch (Exception failure)
            {
                publicationFailure = failure;
                originalCustody.RetainCaughtActionFailure(failure);
                context.Keep(failure);
            }
            finally { entry.TrySetResult(publicationFailure); }
            if (publicationFailure is not null)
            {
                // A throwing original supplier may have returned a real body to Produce without a full envelope.
                var originalToJoin = context.ActualFullTask ?? producedBody;
                if (originalToJoin is not null)
                    try { await originalToJoin; }
                    catch (Exception failure)
                    {
                        originalCustody.RetainCaughtActionFailure(failure);
                        context.Keep(failure);
                    }
                context.ThrowFailures();
            }
            if (!entered)
            {
                // Original app-work capacity/closing refusal never invokes this producer.
                try { await context.ActualFullTask!; }
                catch (Exception failure)
                {
                    originalCustody.RetainCaughtActionFailure(failure);
                    context.Keep(failure);
                }
                if (IsCurrent(visit, request, generation)) PublishActionStatus(owner, CaptureProviderCopy(), Text("LiveRates.ActionError", "The provider connection could not be updated. Your recorded amounts are unchanged."));
                context.Observer.TrySetResult();
            }
            await context.Observer.Task;
        }
        catch (Exception failure)
        {
            custody?.RetainCaughtActionFailure(failure);
            observation.SelectNoTask(failure);
            callerFailure = failure;
        }
        if (_work is null) await observation.JoinOutsideAppWorkAsync(callerFailure);
        else if (callerFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(callerFailure).Throw();
    }

    private async Task<LiveExchangeRateStatusDto?> RunOriginalActionAsync(
        OriginalProviderAction context, Task<Exception?> entry,
        Func<CancellationToken, Task<LiveExchangeRateStatusDto>> action, string successText, TimeSpan budget,
        PresentationVisitSnapshot visit, long request, long generation, CancellationToken stopping, bool configurationChanged, bool refreshAfterEnable)
    {
        var owner = context.Owner ?? new PublicationOwner(visit, request, generation, _transitionOrdinal, _recoveryActive);
        CancellationTokenSource? cancellation = null;
        try
        {
            var publicationFailure = await entry;
            if (publicationFailure is not null) throw publicationFailure;
            if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
            {
                cancellation = CancellationTokenSource.CreateLinkedTokenSource(visit.Token, stopping);
                _operationCancellation = cancellation;

                if (!PublishBusy(owner, true)) return null;
                PublishActionStatus(owner, CaptureProviderCopy(), string.Empty);
                if (context.Kind == "status")
                {
                    if (!ApplyCached(owner)) return null;
                    context.ExpectedInput = CaptureRawRecoveryInput(); context.ExpectedCredentialEditVersion = _credentialEditVersion;
                }
                if (IsCurrent(visit, request, generation) && !cancellation.IsCancellationRequested &&
                    context.HasCurrentInput)
                {
                    // Retain the literal original returned Task before any observation/projection.
                    var decisionStarted = _timeProvider.GetTimestamp();
                    if (!IsCurrent(visit, request, generation) || !context.HasCurrentInput) return null;
                    context.BeforeCall(1);
                    var child = context.Own(action(cancellation.Token));
                    LiveExchangeRateStatusDto? result = null;
                    try
                    {
                        var remaining = budget - _timeProvider.GetElapsedTime(decisionStarted);
                        if (remaining <= TimeSpan.Zero) throw new TimeoutException();
                        result = await child.WaitAsync(remaining, _timeProvider, cancellation.Token);
                        context.Returned(result); // Successful exact await fact, including a genuine null.
                    }
                    catch (TimeoutException)
                    {
                        if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                        {
                            if (!ApplyCached(owner)) return context.ActualReturnedStatus;
                            context.ExpectedInput = CaptureRawRecoveryInput(); context.ExpectedCredentialEditVersion = _credentialEditVersion;
                            PublishActionStatus(owner, CaptureProviderCopy(), Text("LiveRates.OutcomeUnconfirmed", "The action timed out. Its outcome is not confirmed; an entered provider operation may still finish."));
                        }
                    }
                    catch (OperationCanceledException) { /* Observer cancellation is not original settlement. */ }
                    if (result is not null)
                    {
                        context.Returned(result);
                        if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                        {
                            if (!context.HasCurrentInput) return result;
                            if (!Apply(result, owner)) return result;
                            context.ExpectedInput = CaptureRawRecoveryInput(); context.ExpectedCredentialEditVersion = _credentialEditVersion;
                            if (configurationChanged && IsCurrent(visit, request, generation)) _session.ConfigurationChanged();
                            if (refreshAfterEnable && result.Enabled && result.Error == LiveExchangeRateError.None
                                && IsCurrent(visit, request, generation) && !cancellation.IsCancellationRequested)
                            {
                                var remaining = budget - _timeProvider.GetElapsedTime(decisionStarted);
                                if (remaining <= TimeSpan.Zero)
                                {
                                    result = result with { Error = LiveExchangeRateError.TimedOut };
                                }
                                else
                                {
                                    if (!IsCurrent(visit, request, generation) || !context.HasCurrentInput) return result;
                                    context.BeforeCall(2);
                                    var refresh = context.Own(OriginalSession.BeginRefreshAsync(cancellation.Token), 2);
                                    try
                                    {
                                        result = await refresh.WaitAsync(remaining, _timeProvider, cancellation.Token);
                                        context.Returned(result, 2); // Exact observed null remains the slot2 return.
                                        if (result is null)
                                        {
                                            context.InvalidRefreshResponse = true;
                                            throw new InvalidOperationException("The optional rate refresh returned no status.");
                                        }
                                        if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                                        {
                                            if (!Apply(result, owner)) return result;
                                            context.ExpectedInput = CaptureRawRecoveryInput(); context.ExpectedCredentialEditVersion = _credentialEditVersion;
                                        }
                                    }
                                    catch (TimeoutException)
                                    {
                                        if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                                            PublishActionStatus(owner, CaptureProviderCopy(), Text("LiveRates.OutcomeUnconfirmed", "The action timed out. Its outcome is not confirmed; an entered provider operation may still finish."));
                                        result = result with { Error = LiveExchangeRateError.TimedOut };
                                    }
                                    catch (OperationCanceledException) { result = result with { Error = LiveExchangeRateError.TimedOut }; }
                                }
                            }
                            if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                                PublishActionStatus(owner, CaptureProviderCopy(), result.Error == LiveExchangeRateError.None ? successText : ErrorText(result.Error));
                        }
                    }
                }
            }
        }
        catch (Exception failure)
        {
            context.Keep(failure);
            if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                try { PublishActionStatus(owner, CaptureProviderCopy(), context.InvalidRefreshResponse ? ErrorTextForOwner(owner, LiveExchangeRateError.InvalidResponse) : TextForOwner(owner, "LiveRates.ActionError", "The provider connection could not be updated. Your recorded amounts are unchanged.")); } catch (Exception cleanup) { context.Keep(cleanup); }
        }
        finally
        {
            // The UI decision is bounded; the actual producer remains in original app custody.
            try
            {
                if (ReferenceEquals(_operationCancellation, cancellation)) _operationCancellation = null;
                if (IsCurrent(visit, request, generation))
                {
                    PublishBusy(owner, false);
                    if (_statusChangePending && IsCurrent(visit, request, generation) && context.HasCurrentInput)
                    {
                        _statusChangePending = false;
                        try { ApplyCached(owner); }
                        catch (Exception failure) { context.Keep(failure); }
                    }
                }
            }
            catch (Exception cleanup) { context.Keep(cleanup); }
            finally { context.Observer.TrySetResult(); }
            // Join exact entered tasks WITHOUT observer deadline or cancellation.
            if (context.PrimaryTask is { } primary)
                try { context.Returned(await primary, 1); }
                catch (Exception failure) { context.Keep(failure); }
            if (context.RefreshTask is { } refresh)
                try { context.Returned(await refresh, 2); }
                catch (Exception failure) { context.Keep(failure); }

            if (context.ActualChildReturnObserved)
            {
                try { context.Session.ObserveActionReturn(context.Action!, context.ActualReturnedStatus); }
                catch (Exception cleanup) { context.Keep(cleanup); }
            }
            try { cancellation?.Dispose(); }
            catch (Exception cleanup) { context.Keep(cleanup); }
            context.ThrowFailures();
        }
        return context.ActualReturnedStatus;
    }

    /// <summary>Local original-owner facts only; never a portable request or replay permission.</summary>
    public sealed class OriginalProviderAction
    {
        internal OriginalProviderAction(string kind, FormRecoverySession<FxFormRawInput> session)
        { Kind = kind; Session = session; }
        internal FormRecoverySession<FxFormRawInput> Session { get; }
        internal FormRecoverySession<FxFormRawInput>.OriginalAction? Action { get; set; }
        internal readonly List<Task<LiveExchangeRateStatusDto>> Children = new();
        internal FormRecoveryActions<FxFormRawInput>.OriginalWork? Custody;
        internal FormRecoverySession<FxFormRawInput>.ReturnFacts? Facts;
        internal PublicationOwner? Owner;
        internal bool PrimaryInvocationEntered, InvalidRefreshResponse;
        internal FxFormRawInput? ExpectedInput;
        internal Func<FxFormRawInput>? ReadCurrentInput;
        internal long ExpectedCredentialEditVersion;
        internal Func<long>? ReadCredentialEditVersion;
        internal bool HasCurrentInput => (ReadCurrentInput is null || ReadCurrentInput() == ExpectedInput) &&
            (ReadCredentialEditVersion is null || ReadCredentialEditVersion() == ExpectedCredentialEditVersion);
        private Task<LiveExchangeRateStatusDto>? _primary, _refresh;
        internal void BeforeCall(int index)
        {
            if (Facts is { } facts) Session.BeginRequiredReturn(facts, index);
            if (index == 1) PrimaryInvocationEntered = true; // No callback before the genuine borrowed primary invocation.
        }
        internal Task<LiveExchangeRateStatusDto>? PrimaryTask => _primary;
        internal Task<LiveExchangeRateStatusDto>? RefreshTask => _refresh;

        internal readonly TaskCompletionSource Observer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _failureGate = new();
        private Exception? _firstFailure;
        private readonly List<Exception> _failures = new();
        public string Kind { get; }
        public Task<LiveExchangeRateStatusDto?>? ActualFullTask { get; internal set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        public IReadOnlyList<Task<LiveExchangeRateStatusDto>> ActualProviderTasks => Children.AsReadOnly();
        public LiveExchangeRateStatusDto? ActualReturnedStatus { get; private set; }
        public bool ActualChildReturnObserved { get; private set; }
        public Exception? FirstFailure { get { lock (_failureGate) return _firstFailure; } }
        public IReadOnlyList<Exception> Failures { get { lock (_failureGate) return _failures.ToArray(); } }
        public FormRecoverySession<FxFormRawInput>.OriginalAction? RecoveryAction => Action;
        internal Task<LiveExchangeRateStatusDto> Own(Task<LiveExchangeRateStatusDto> actual, int index = 1)
        {
            // These fixed prefunded fields are the original roots before any list or common bookkeeping.
            if (index == 1) _primary = actual; else _refresh = actual;
            if (Custody is { } custody) { if (index == 1) custody.ActionDomainTask = actual; else custody.ActionDefaultTask = actual; }
            if (Facts is { } facts) Session.RetainRequiredTask(facts, index, actual);
            Children.Add(actual); // Diagnostic order only; never the required root/return roster.
            return actual;
        }
        internal void Returned(LiveExchangeRateStatusDto? actual, int index = 1)
        {
            if (Custody is { } custody)
            { if (index == 1) custody.ActionDomainReturnedValue = actual; else custody.ActionDefaultReturnedValue = actual; }
            ActualChildReturnObserved = true; // Value null is a returned fact, not an unset sentinel.
            ActualReturnedStatus = actual;
        }
        internal void Keep(Exception failure, bool propagateReportFailure = false)
        {
            bool added;
            lock (_failureGate)
            {
                _firstFailure ??= failure; // Prefunded FIRST survives even failed ordered storage/reporting.
                added = !_failures.Any(prior => ReferenceEquals(prior, failure));
                if (added) _failures.Add(failure);
            }
            if (!added || Action is null) return;
            Exception? reportFailure = null;
            try { Session.RecordActionFailure(Action, this, failure); }
            catch (Exception bookkeeping)
            {
                reportFailure = bookkeeping; // Exact exception from THIS attempt, not an older held flag.
                lock (_failureGate)
                {
                    if (!_failures.Any(prior => ReferenceEquals(prior, bookkeeping))) _failures.Add(bookkeeping);
                }
            }
            if (propagateReportFailure && reportFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(reportFailure).Throw();
        }
        internal void ThrowFailures()
        {
            Exception? first;
            List<Exception> ordered;
            lock (_failureGate)
            {
                if (_firstFailure is null) return;
                first = _firstFailure;
                ordered = new List<Exception> { first };
                foreach (var failure in _failures)
                    if (!ordered.Any(prior => ReferenceEquals(prior, failure))) ordered.Add(failure);
            }
            if (ordered.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
            throw new AggregateException("Original provider action remains held.", ordered);
        }
        public override string ToString() => "Original provider action (local task facts only)";
    }

    private long Generation => _localData?.Generation ?? 0;
    private bool IsCurrent(PresentationVisitSnapshot visit, long request, long generation)
    {
        var currentGeneration = Generation;
        var closing = _work?.IsClosing == true;
        return _recoveryActive && !closing && _visit.IsCurrent(visit) && request == _request && generation == currentGeneration;
    }

    private bool Apply(LiveExchangeRateStatusDto status, PublicationOwner? originalOwner = null, ProviderCopy? originalCopy = null)
    {
        var owner = originalOwner ?? CapturePublicationOwner();
        var expected = originalCopy ?? CaptureProviderCopy();
        bool Current() => IsCurrentPublicationOwner(owner) && SameProviderCopy(expected);
        if (!Current()) return false;
        if (!status.IsConfigurationLoaded)
        {
            var changed = !string.IsNullOrEmpty(_apiKeyDraft);
            _apiKeyDraft = string.Empty; _privacyCleared = true;
            if (changed) MarkCredentialDraftChanged();
            expected = expected with { PrivacyCleared = true, CredentialEditVersion = _credentialEditVersion };
            NotifyPrivateDraftClear(owner, changed);
            if (!Current()) return false;
        }
        var IsLiveEnabled = expected.IsLiveEnabled;
        var HasApiKey = expected.HasApiKey;
        var IsBusy = expected.IsBusy;
        var IsConfigurationLoaded = expected.IsConfigurationLoaded;
        var KeyStatus = expected.KeyStatus;
        var RateStatus = expected.RateStatus;
        var AsOfText = expected.AsOfText;
        var FetchedAtText = expected.FetchedAtText;
        var NextUpdateText = expected.NextUpdateText;
        var ActionStatus = expected.ActionStatus;
        var quotes = new List<LiveExchangeRateQuoteRow>();

        IsConfigurationLoaded = status.IsConfigurationLoaded;
        if (!Current()) return false;
        if (!IsConfigurationLoaded)
        {


            KeyStatus = status.Error == LiveExchangeRateError.ConfigurationLoading
                ? TextForOwner(owner, "LiveRates.ConnectionLoading", "Checking the protected provider connection. Its saved key and enabled state are not available yet.")
                : TextForOwner(owner, "LiveRates.ConnectionUnavailable", "The saved provider connection could not be read. Its key and enabled state are unknown.");
            if (!Current()) return false;
            RateStatus = TextForOwner(owner, "LiveRates.ProtectedManualFallback", "Current valuations use your saved manual rates while the protected connection is unavailable. Your saved provider connection has not been changed.");
            if (!Current()) return false;
            AsOfText = FetchedAtText = NextUpdateText = string.Empty;
            if (!Current()) return false;
            quotes.Clear();
            if (!Current()) return false;
            goto Publish;
        }

        IsLiveEnabled = status.Enabled;
        if (!Current()) return false;
        HasApiKey = status.HasApiKey;
        if (!Current()) return false;
        KeyStatus = status.KeyValidationState switch
        {
            LiveExchangeRateKeyValidationState.Validated => TextForOwner(owner, "LiveRates.KeyVerified", "A provider key is saved and validated."),
            LiveExchangeRateKeyValidationState.Pending => TextForOwner(owner, "LiveRates.KeyPending", "The saved key awaits validation. Enable updates or select Refresh rates to validate it. If validation fails, retry with Refresh after the displayed waiting period. An older cached table does not validate this key."),
            LiveExchangeRateKeyValidationState.Rejected => TextForOwner(owner, "LiveRates.KeyRejected", "The provider rejected the saved key. Replace it with an active key from your account."),
            _ => TextForOwner(owner, "LiveRates.NoKey", "No provider key is saved on this device."),
        };
        if (!Current()) return false;
        RateStatus = !status.Enabled
            ? TextForOwner(owner, "LiveRates.ManualFallback", "Live rates are off. Current valuations use your saved manual rates.")
            : !status.HasCachedRates
                ? TextForOwner(owner, "LiveRates.NoCache", "No provider table is available yet. Saved manual rates remain available offline.")
                : status.IsStale
                    ? TextForOwner(owner, "LiveRates.StaleCache", "Current valuations use a stale cached estimate. Check the provider date before relying on it.")
                    : TextForOwner(owner, "LiveRates.FreshCache", "Current valuations use the dated provider cache. Recorded amounts and saved contribution rates stay unchanged.");
        if (!Current()) return false;
        if (status.IsRefreshing) RateStatus += " " + TextForOwner(owner, "LiveRates.Refreshing", "Checking the provider…");
        if (!Current()) return false;
        if (status.Error != LiveExchangeRateError.None) RateStatus += " " + ErrorTextForOwner(owner, status.Error);
        if (!Current()) return false;
        AsOfText = DateTextForOwner(owner, "LiveRates.AsOf", "Provider rates as of", status.AsOfUtc);
        if (!Current()) return false;
        FetchedAtText = DateTextForOwner(owner, "LiveRates.FetchedAt", "Fetched on this device", status.LastFetchUtc);
        if (!Current()) return false;
        NextUpdateText = DateTextForOwner(owner, "LiveRates.NextUpdate", "Provider's next update", status.NextUpdateUtc);
        if (!Current()) return false;
        if (status.RetryAfterUtc.HasValue)
            NextUpdateText += " · " + DateTextForOwner(owner, "LiveRates.RetryAfter", "Next allowed retry", status.RetryAfterUtc);
        if (!Current()) return false;
        quotes.Clear();
        if (!Current()) return false;
        foreach (var quote in status.Quotes)
        {
            if (!Current()) return false;
            if (!Current()) return false;
            quotes.Add(new LiveExchangeRateQuoteRow(quote.Currency.ToString(), $"1 {quote.Currency} = INR {quote.RateToInr:0.######}"));
            if (!Current()) return false;
            if (!Current()) return false;
            if (!Current()) return false;
        }
    Publish:
        {
            if (!Current()) return false;
            var after = expected with { IsLiveEnabled = IsLiveEnabled };
            PublishOriginal(owner, () => this.IsLiveEnabled = IsLiveEnabled, expected, after, nameof(IsLiveEnabled));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { HasApiKey = HasApiKey };
            PublishOriginal(owner, () => this.HasApiKey = HasApiKey, expected, after, nameof(HasApiKey));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { IsConfigurationLoaded = IsConfigurationLoaded };
            PublishOriginal(owner, () => this.IsConfigurationLoaded = IsConfigurationLoaded, expected, after, nameof(IsConfigurationLoaded));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { KeyStatus = KeyStatus };
            PublishOriginal(owner, () => this.KeyStatus = KeyStatus, expected, after, nameof(KeyStatus));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { RateStatus = RateStatus };
            PublishOriginal(owner, () => this.RateStatus = RateStatus, expected, after, nameof(RateStatus));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { AsOfText = AsOfText };
            PublishOriginal(owner, () => this.AsOfText = AsOfText, expected, after, nameof(AsOfText));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { FetchedAtText = FetchedAtText };
            PublishOriginal(owner, () => this.FetchedAtText = FetchedAtText, expected, after, nameof(FetchedAtText));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { NextUpdateText = NextUpdateText };
            PublishOriginal(owner, () => this.NextUpdateText = NextUpdateText, expected, after, nameof(NextUpdateText));
            expected = after; if (!Current()) return false;
        }
        var previousQuotes = Quotes; var preparedQuotes = new ObservableCollection<LiveExchangeRateQuoteRow>(quotes);
        var final = expected with { QuoteRoot = preparedQuotes, QuoteRows = quotes.ToArray() };
        OnPropertyChanging(nameof(Quotes)); if (!Current() || !ReferenceEquals(previousQuotes, Quotes)) return false;
        Quotes = preparedQuotes; expected = final;
        OnPropertyChanged(nameof(Quotes));
        previousQuotes.Clear();
        return Current();
    }

    private string DateTextForOwner(PublicationOwner owner, string key, string fallback, DateTimeOffset? value)
        => value.HasValue ? $"{TextForOwner(owner, key, fallback)}: {value.Value.UtcDateTime:dd MMM yyyy, HH:mm} UTC" : string.Empty;

    private string ErrorTextForOwner(PublicationOwner owner, LiveExchangeRateError error) => error switch
    {
        LiveExchangeRateError.Disabled => TextForOwner(owner, "LiveRates.DisabledError", "Enable live rates before refreshing."),
        LiveExchangeRateError.NotConfigured => TextForOwner(owner, "LiveRates.SaveKeyFirst", "Save your provider API key before enabling live rates."),
        LiveExchangeRateError.InvalidKey => TextForOwner(owner, "LiveRates.InvalidKey", "The provider key is invalid. Save an active replacement key."),
        LiveExchangeRateError.InactiveAccount => TextForOwner(owner, "LiveRates.InactiveAccount", "The provider account is inactive. Check your ExchangeRate-API account."),
        LiveExchangeRateError.QuotaReached => TextForOwner(owner, "LiveRates.QuotaReached", "The provider quota has been reached. Cached rates remain available; retries are limited."),
        LiveExchangeRateError.NetworkUnavailable => TextForOwner(owner, "LiveRates.Offline", "The provider could not be reached. Cached or manual rates remain available offline."),
        LiveExchangeRateError.TimedOut => TextForOwner(owner, "LiveRates.Timeout", "The rate update timed out. The last good cache is retained; a late completion may still arrive."),
        LiveExchangeRateError.ConfigurationLoading => TextForOwner(owner, "LiveRates.ConnectionLoading", "Checking the protected provider connection. Its saved key and enabled state are not available yet."),
        LiveExchangeRateError.SecureStorageUnavailable => TextForOwner(owner, "LiveRates.StorageError", "Protected provider storage is unavailable. Try again."),
        _ => TextForOwner(owner, "LiveRates.ResponseError", "The provider response could not be used. The last good cache is retained."),
    };

    private string DateText(string key, string fallback, DateTimeOffset? value)
        => value.HasValue ? $"{Text(key, fallback)}: {value.Value.UtcDateTime:dd MMM yyyy, HH:mm} UTC" : string.Empty;

    private string ErrorText(LiveExchangeRateError error) => error switch
    {
        LiveExchangeRateError.Disabled => Text("LiveRates.DisabledError", "Enable live rates before refreshing."),
        LiveExchangeRateError.NotConfigured => Text("LiveRates.SaveKeyFirst", "Save your provider API key before enabling live rates."),
        LiveExchangeRateError.InvalidKey => Text("LiveRates.InvalidKey", "The provider key is invalid. Save an active replacement key."),
        LiveExchangeRateError.InactiveAccount => Text("LiveRates.InactiveAccount", "The provider account is inactive. Check your ExchangeRate-API account."),
        LiveExchangeRateError.QuotaReached => Text("LiveRates.QuotaReached", "The provider quota has been reached. Cached rates remain available; retries are limited."),
        LiveExchangeRateError.NetworkUnavailable => Text("LiveRates.Offline", "The provider could not be reached. Cached or manual rates remain available offline."),
        LiveExchangeRateError.TimedOut => Text("LiveRates.Timeout", "The rate update timed out. The last good cache is retained; a late completion may still arrive."),
        LiveExchangeRateError.ConfigurationLoading => Text("LiveRates.ConnectionLoading", "Checking the protected provider connection. Its saved key and enabled state are not available yet."),
        LiveExchangeRateError.SecureStorageUnavailable => Text("LiveRates.StorageError", "Protected provider storage is unavailable. Try again."),
        _ => Text("LiveRates.ResponseError", "The provider response could not be used. The last good cache is retained."),
    };

    partial void OnApiKeyDraftChanged(string value)
    {
        if (!string.IsNullOrEmpty(value)) _privacyCleared = false;
    }

    private string Text(string key, string fallback) => _localization?.GetString(key, fallback) ?? fallback;
}

public sealed record LiveExchangeRateQuoteRow(string Currency, string Quote);
