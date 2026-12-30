using Innvt.Framework.Avalonia.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Avalonia.Threading;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.AI.Abstractions;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;

using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Explicit optional-service actions; saved addresses and tokens never reach presentation.</summary>
public partial class GatewayConnectionSettingsViewModel : ViewModelBase
{
    private readonly IOptionalGatewayConnectionService _connection;
    private readonly IProviderCapabilitySource _providerCapabilities;
    private readonly IGatewayConnectionLifetime _lifetime;
    private readonly ILocalDataOperationCoordinator? _localData;
    private readonly IAppLockState _lockState;
    private readonly ILocalizationService? _localization;
    private readonly PresentationVisit _visit = new();
    private readonly IAppWorkLifetime? _work;
    private readonly TimeProvider _timeProvider;
    private bool _recoveryActive = true;
    private OriginalProviderAction? _currentOriginalAction;
    public OriginalProviderAction? CurrentOriginalAction { get => LegacyRecoveryDiagnostic(_currentOriginalAction); private set => _currentOriginalAction = value; }
    internal OriginalActionFullTaskObserver? LastOriginalFullTaskObservation { get; private set; }
    internal FormRecoveryActions<GatewayFormRawInput>.OriginalWork? LastOriginalActionCustody { get; private set; }
    internal bool HasDraftRecoveryAdapter => _draftRecovery is not null;

    private FormRecoverySession<GatewayFormRawInput>? _rawRecovery;
    private bool _recipientPrivacyCleared;
    private bool _credentialPrivacyCleared;

    public GatewayFormRawInput CaptureRawRecoveryInput() => new(ConsentDraft, true, _recipientPrivacyCleared, _credentialPrivacyCleared);
    public FormRecoverySnapshot<GatewayFormRawInput> CaptureRawRecoverySnapshot()
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original snapshot borrow is required.");
        var visit = _visit.Capture();
        var raw = CaptureRawRecoveryInput();
        if (!TryAcceptRawRecoveryInput(visit, raw, out var session))
            throw new InvalidOperationException("The current editor recovery publication is detached.");
        return session.Current;
    }

    private bool TryAcceptRawRecoveryInput(PresentationVisitSnapshot visit, GatewayFormRawInput raw,
        [NotNullWhen(true)] out FormRecoverySession<GatewayFormRawInput>? session)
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

        var visibleBefore = CaptureRawRecoveryInput(); // Four flags only; never recipient/token strings.
        var store = CreateDraftStore();
        if (!_recoveryActive || !_visit.IsCurrent(visit) || !ReferenceEquals(_rawRecovery, expected)
            || CaptureRawRecoveryInput() != visibleBefore) return false;

        session = _recoveryRetentionScope is null ? new(this, raw, store) :
            new(this, raw, store, long.MaxValue, new FormRecoveryRetentionPolicy(3, 1),
                _recoveryRetentionScope, _formRecoveryStores!, _recoveryHistoryUseIdentity!); // Legacy construction has no external callbacks.
        _rawRecovery = session;
        return true;
    }
    private CancellationTokenSource? _operationCancellation;
    private long _request;
    private long _generation;
    private EventHandler? _stateHandler;
    private Action? _sensitiveHandler, _availabilityHandler;
    private bool _statusChangePending;

    public override string Title => Text("Gateway.Title", "Optional services");
    private string _serviceAddressDraft = string.Empty;
    private string _accessTokenDraft = string.Empty;
    private bool _consentDraft;
    private bool _isBusy;
    private bool _isConfigurationLoaded;
    private bool _hasConfiguration;
    private bool _isConnectionEnabled;
    private bool _hasAccessToken;
    private string _connectionStatus = string.Empty;
    private string _tokenStatus = string.Empty;
    private string _checkedAtText = string.Empty;
    private string _capabilityStatus = string.Empty;
    private string _actionStatus = string.Empty;

    private bool CanAct => _work?.IsClosing != true && _visit.IsCurrent(_visit.Capture()) && _lifetime.IsForeground
        && _lockState.IsUnlocked && _generation == Generation;
    public bool CanLoad => CanAct && !IsBusy;
    public bool CanSave => CanLoad && IsConfigurationLoaded;
    public bool CanCheck => CanSave && HasConfiguration && HasAccessToken && IsConnectionEnabled
        && string.IsNullOrEmpty(ServiceAddressDraft) && string.IsNullOrEmpty(AccessTokenDraft);
    public bool CanDisable => CanSave && HasConfiguration && IsConnectionEnabled;
    public bool CanForget => CanSave && HasConfiguration;

    public GatewayConnectionSettingsViewModel(
        IOptionalGatewayConnectionService connection,
        IGatewayConnectionLifetime lifetime,
        IAppLockState lockState,
        ILocalDataOperationCoordinator? localData = null,
        ILocalizationService? localization = null,
        IProviderCapabilitySource? providerCapabilities = null,
        IAppWorkLifetime? work = null,
        TimeProvider? timeProvider = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        [FromKeyedServices(FormRecoveryKind.Gateway)] FormRecoveryRetentionScope? recoveryRetentionScope = null)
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

        _connection = connection;
        _providerCapabilities = providerCapabilities ?? new GatewayProviderCapabilitySource(connection);
        _lifetime = lifetime;
        _lockState = lockState;
        _localData = localData;
        _localization = localization;
        _work = work;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _recoveryActive = false;
        _visit.Leave();
    }

    public override Task OnNavigatedToAsync()
    {
        var repeatedActiveEntry = _hasEnteredProviderVisit && _recoveryActive;
        var oldCancellation = _operationCancellation; _operationCancellation = null;
        _statusChangePending = false;
        var tokenChanged = repeatedActiveEntry && !string.Equals(_accessTokenDraft, string.Empty, StringComparison.Ordinal);
        var recipientChanged = repeatedActiveEntry && !string.Equals(_serviceAddressDraft, string.Empty, StringComparison.Ordinal);
        var consentChanged = repeatedActiveEntry && _consentDraft;
        if (repeatedActiveEntry)
        {
            if (tokenChanged || recipientChanged) MarkCredentialDraftChanged();
            _accessTokenDraft = _serviceAddressDraft = string.Empty; _consentDraft = false;
            _recipientPrivacyCleared = _credentialPrivacyCleared = true;
            _isBusy = _isConfigurationLoaded = _hasConfiguration = _isConnectionEnabled = _hasAccessToken = false;
            _connectionStatus = _tokenStatus = _checkedAtText = _capabilityStatus = _actionStatus = string.Empty;
        }
        var oldVisit = _visit.Capture();
        var ordinal = ++_transitionOrdinal;
        _recoveryActive = false; _publicationFrame = null; _request++;
        var cleanup = new PresentationCleanup();
        var retireOriginal = CaptureOriginalRetirement(ordinal, includeSubscriptions: true);
        retireOriginal(cleanup);
        if (oldCancellation is not null) cleanup.Attempt(oldCancellation.Cancel);
        if (repeatedActiveEntry && ordinal == _transitionOrdinal) cleanup.Attempt(() => NotifyRetiredPresentation(ordinal, tokenChanged, recipientChanged, consentChanged));
        if (cleanup.FailureCount != 0)
        {
            if (_visit.Capture() == oldVisit) cleanup.Attempt(_visit.Leave);
            cleanup.ThrowIfFailed();
        }
        if (ordinal != _transitionOrdinal) return Task.CompletedTask;
        _visit.Enter();
        if (ordinal != _transitionOrdinal) return Task.CompletedTask;
        _recoveryActive = true; _hasEnteredProviderVisit = true;
        var visit = _visit.Capture();
        var generation = Generation;
        if (ordinal != _transitionOrdinal || !_visit.IsCurrent(visit)) return Task.CompletedTask;
        _generation = generation;
        AttachOriginalSubscriptions(visit, ordinal);
        if (ordinal != _transitionOrdinal || !_visit.IsCurrent(visit)) return Task.CompletedTask;
        var owner = CapturePublicationOwner();
        if (CanAct) ApplyCached(owner);
        if (IsCurrentPublicationOwner(owner)) NotifyAvailability(owner);
        return Task.CompletedTask;
    }

    public override Task OnNavigatedFromAsync()
    {
        var oldVisit = _visit.Capture();
        var ordinal = ++_transitionOrdinal;
        _recoveryActive = false; _publicationFrame = null; _request++;
        var cancellation = _operationCancellation; _operationCancellation = null;
        _statusChangePending = false;
        var tokenChanged = !string.Equals(_accessTokenDraft, string.Empty, StringComparison.Ordinal);
        var recipientChanged = !string.Equals(_serviceAddressDraft, string.Empty, StringComparison.Ordinal);
        var consentChanged = _consentDraft;
        if (tokenChanged || recipientChanged) MarkCredentialDraftChanged();
        _accessTokenDraft = _serviceAddressDraft = string.Empty; _consentDraft = false;
        _recipientPrivacyCleared = _credentialPrivacyCleared = true;
        _isBusy = _isConfigurationLoaded = _hasConfiguration = _isConnectionEnabled = _hasAccessToken = false;
        _connectionStatus = _tokenStatus = _checkedAtText = _capabilityStatus = _actionStatus = string.Empty;
        var cleanup = new PresentationCleanup();
        var retireOriginal = CaptureOriginalRetirement(ordinal, includeSubscriptions: true);
        retireOriginal(cleanup);
        if (_visit.Capture() == oldVisit) cleanup.Attempt(_visit.Leave);
        if (cancellation is not null) cleanup.Attempt(cancellation.Cancel);
        if (ordinal == _transitionOrdinal) cleanup.Attempt(_connection.CancelPendingCheck);
        if (ordinal == _transitionOrdinal) cleanup.Attempt(() => NotifyRetiredPresentation(ordinal, tokenChanged, recipientChanged, consentChanged));
        cleanup.ThrowIfFailed();
        return Task.CompletedTask;
    }

    public void ReconcileAfterLocalDataAction() => ReconcileAfterLocalDataActionCore(applyCached: true);

    private void ReconcileAfterLocalDataActionCore(bool applyCached)
    {
        var visit = _visit.Capture(); var ordinal = _transitionOrdinal; var request = _request;
        var generation = Generation;
        if (_visit.Capture() != visit || ordinal != _transitionOrdinal || request != _request) return;
        // Retire the old generation's qualification before draft/token callbacks can observe it.
        _isConfigurationLoaded = _hasConfiguration = _isConnectionEnabled = _hasAccessToken = false;
        _connectionStatus = _tokenStatus = _checkedAtText = _capabilityStatus = _actionStatus = string.Empty;
        InvalidateDrafts();
        if (_visit.Capture() != visit || _transitionOrdinal != ordinal + 1 || _request != request + 1 || generation != Generation) return;
        _generation = generation;
        var owner = CapturePublicationOwner();
        var expected = CaptureProviderCopy();
        bool Current() => IsCurrentPublicationOwner(owner) && SameProviderCopy(expected);
        string[] names = [nameof(IsConfigurationLoaded), nameof(HasConfiguration), nameof(IsConnectionEnabled), nameof(HasAccessToken),
            nameof(ConnectionStatus), nameof(TokenStatus), nameof(CheckedAtText), nameof(CapabilityStatus), nameof(ActionStatus)];
        foreach (var name in names)
        {
            if (!Current()) return;
            OnPropertyChanged(name);
        }
        if (applyCached && Current() && CanAct && !ApplyCached(owner)) return;
        if (IsCurrentPublicationOwner(owner)) NotifyAvailability(owner);
    }

    private void InvalidateDrafts()
    {
        var ordinal = ++_transitionOrdinal;
        _publicationFrame = null; _request++;
        var cancellation = _operationCancellation; _operationCancellation = null;
        _statusChangePending = false;
        var tokenChanged = !string.Equals(_accessTokenDraft, string.Empty, StringComparison.Ordinal);
        var recipientChanged = !string.Equals(_serviceAddressDraft, string.Empty, StringComparison.Ordinal);
        var consentChanged = _consentDraft;
        if (tokenChanged || recipientChanged) MarkCredentialDraftChanged();
        _accessTokenDraft = _serviceAddressDraft = string.Empty; _consentDraft = false;
        _recipientPrivacyCleared = _credentialPrivacyCleared = true;
        _isConfigurationLoaded = _hasConfiguration = _isConnectionEnabled = _hasAccessToken = false;
        _checkedAtText = _actionStatus = string.Empty;
        var owner = CapturePublicationOwner();
        var cleanup = new PresentationCleanup();
        DetachOriginalPublication(ordinal, cleanup);
        if (cancellation is not null) cleanup.Attempt(cancellation.Cancel);
        if (ordinal == _transitionOrdinal && SamePublicationOwner(owner))
            cleanup.Attempt(() => NotifyPrivateDraftClear(owner, tokenChanged, recipientChanged, consentChanged));
        if (ordinal == _transitionOrdinal && SamePublicationOwner(owner))
            cleanup.Attempt(() => PublishOriginal(owner, () => IsBusy = false));
        if (ordinal == _transitionOrdinal && SamePublicationOwner(owner))
        {
            string[] clearedState = [nameof(IsConfigurationLoaded), nameof(HasConfiguration), nameof(IsConnectionEnabled), nameof(HasAccessToken), nameof(CheckedAtText), nameof(ActionStatus)];
            foreach (var name in clearedState)
            {
                if (ordinal != _transitionOrdinal || !SamePublicationOwner(owner)) break;
                cleanup.Attempt(() => OnPropertyChanged(name));
            }
            if (ordinal == _transitionOrdinal && SamePublicationOwner(owner))
                cleanup.Attempt(() => NotifyAvailability(owner));
        }
        cleanup.ThrowIfFailed();
    }

    private void OnAvailabilityChanged()
    {
        var owner = CapturePublicationOwner();
        if (!IsCurrentPublicationOwner(owner)) return;
        var generation = Generation;
        if (!IsCurrentPublicationOwner(owner)) return;
        if (_lifetime.IsForeground && _generation != generation)
        {
            ReconcileAfterLocalDataActionCore(applyCached: false);
            return;
        }
        NotifyAvailability(owner);
    }

    private void OnStateChanged(object? sender, EventArgs args)
    {
        var visit = _visit.Capture();
        var request = _request;
        var generation = _generation;
        void Deliver()
        {
            if (!IsCurrent(visit, request, generation)) return;
            if (IsBusy) { _statusChangePending = true; return; }
            try { var publication = CapturePublicationOwner(); ApplyCached(publication); }
            catch (Exception) { /* Optional cached projection has no authority over core UI. */ }
        }
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess()) Deliver();
        else Dispatcher.UIThread.Post(Deliver);
    }

    [RelayCommand]
    private Task LoadConnectionAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        if (!CanLoad || !IsCurrentPublicationOwner(owner)) return Task.CompletedTask;
        var success = TextForOwner(owner, "Gateway.Loaded", "Protected connection settings checked. No service request was sent.");
        return ExecuteConnectionAsync(ct => OriginalConnection.BeginLoadConfigurationAsync(ct), success, "load", TimeSpan.FromSeconds(2), owner, raw, editVersion);
    }

    [RelayCommand]
    private Task SaveConnectionAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        var canSave = CanSave;
        if (!SamePublicationOwner(owner) || _credentialEditVersion != editVersion) return Task.CompletedTask;
        if (!canSave)
        {
            ClearRefusedTokenDraft(owner, editVersion);
            return Task.CompletedTask;
        }
        if (!IsCurrentPublicationOwner(owner)) return Task.CompletedTask;
        var address = ServiceAddressDraft; var token = AccessTokenDraft; var consent = ConsentDraft;
        if (!ClearOperationDrafts(owner, expectedCredentialEditVersion: editVersion)) return Task.CompletedTask;
        editVersion = _credentialEditVersion;
        var expected = raw with { RecipientDraftWasPrivacyCleared = true, CredentialDraftWasPrivacyCleared = true };
        if (!IsCurrentPublicationOwner(owner) || CaptureRawRecoveryInput() != expected) return Task.CompletedTask;
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(token))
        {
            PublishActionStatus(owner, CaptureProviderCopy(), TextForOwner(owner, "Gateway.CompleteInput", "Enter the service address and its access token. Saved tokens cannot be read or reused from this form.")); return Task.CompletedTask;
        }
        if (!GatewayConfigurationPolicy.TryNormalizeBaseAddress(address, out var normalizedAddress) || !GatewayConfigurationPolicy.IsValidAccessToken(token))
        {
            PublishActionStatus(owner, CaptureProviderCopy(), ErrorTextForOwner(owner, ProviderDiscoveryError.InvalidConfiguration)); return Task.CompletedTask;
        }
        var success = TextForOwner(owner, "Gateway.Saved", "Connection settings saved in protected device storage. Select Check connection to contact the service.");
        return ExecuteConnectionAsync(ct => OriginalConnection.BeginSaveConfigurationAsync(normalizedAddress, token, consent, ct), success,
            "save", TimeSpan.FromSeconds(4), owner, expected, editVersion);
    }

    [RelayCommand]
    private Task CheckConnectionAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        if (!CanCheck || !IsCurrentPublicationOwner(owner)) return Task.CompletedTask;
        var success = TextForOwner(owner, "Gateway.Checked", "Connection checked. This confirms the service response only; no financial data was sent.");
        return ExecuteConnectionAsync(BeginSameOriginalCheck, success, "check", TimeSpan.FromSeconds(15), owner, raw, editVersion);
    }

    private Task<GatewayConnectionStatusDto> BeginSameOriginalCheck(CancellationToken ct)
        => _providerCapabilities is GatewayProviderCapabilitySource source && source.UsesConnection(_connection)
            ? source.BeginCheckCapabilitiesAsync(ct)
            : throw new InvalidOperationException("The original gateway receiver does not match.");

    private IOptionalGatewayOriginalOperations OriginalConnection => _connection as IOptionalGatewayOriginalOperations
        ?? throw new InvalidOperationException("The original gateway operation is unavailable.");

    [RelayCommand]
    private Task DisableConnectionAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        if (!CanDisable || !IsCurrentPublicationOwner(owner)) return Task.CompletedTask;
        var success = TextForOwner(owner, "Gateway.DisabledAction", "Optional connection disabled. The device-owned address and token are retained.");
        return ExecuteConnectionAsync(ct => OriginalConnection.BeginDisableAsync(ct), success, "disable", TimeSpan.FromSeconds(4), owner, raw, editVersion);
    }

    [RelayCommand]
    private Task ForgetConnectionAsync()
    {
        var owner = CapturePublicationOwner(); var raw = CaptureRawRecoveryInput(); var editVersion = _credentialEditVersion;
        if (!CanForget || !IsCurrentPublicationOwner(owner)) return Task.CompletedTask;
        var success = TextForOwner(owner, "Gateway.Forgotten", "Optional connection settings and access token removed from this device.");
        return ExecuteConnectionAsync(ct => OriginalConnection.BeginForgetAsync(ct), success, "forget", TimeSpan.FromSeconds(2), owner, raw, editVersion);
    }

    private async Task ExecuteConnectionAsync(
        Func<CancellationToken, Task<GatewayConnectionStatusDto>> action, string successText,
        string kind, TimeSpan? budget = null, PublicationOwner? capturedOwner = null, GatewayFormRawInput? capturedRaw = null, long? capturedCredentialEditVersion = null)
    {
        var originalOwner = capturedOwner ?? CapturePublicationOwner();
        var owner = originalOwner;
        var originalRaw = capturedRaw ?? CaptureRawRecoveryInput();
        var originalEditVersion = capturedCredentialEditVersion ?? _credentialEditVersion;
        if (!IsCurrentPublicationOwner(originalOwner) || CaptureRawRecoveryInput() != originalRaw || _credentialEditVersion != originalEditVersion) return;
        if (UsesOwnedRecovery)
        {
            await RunOwnedProviderAsync(new(originalOwner, originalRaw, originalEditVersion), action, successText, kind,
                budget ?? TimeSpan.FromSeconds(4));
            return;
        }

        var visit = _visit.Capture();
        if (!CanLoad || _work?.IsClosing == true) return;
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
                if (_visit.IsCurrent(visit) && Generation == refusalGeneration && CanAct)
                    PublishActionStatus(owner, CaptureProviderCopy(), Text("Gateway.ActionFailed", "The optional connection action could not be completed. Local features remain available."));
                return; // Preserve the optional provider caller's existing refusal behavior.
            }
            return;
        }
        Exception? callerFailure = null;
        FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
        try
        {
            if (!IsCurrentPublicationOwner(originalOwner) || CaptureRawRecoveryInput() != originalRaw || _credentialEditVersion != originalEditVersion) return;
            var request = ++_request;
            owner = originalOwner with { Request = request };
            var generation = _generation;
            var raw = originalRaw;
            if (!TryAcceptRawRecoveryInput(visit, raw, out var session)
                || !IsCurrent(visit, request, generation) || !CanLoad || !IsCurrentPublicationOwner(owner) ||
                _credentialEditVersion != originalEditVersion || CaptureRawRecoveryInput() != raw)
                throw new InvalidOperationException("The original gateway action is no longer current.");
            var originalCustody = FormRecoveryActions<GatewayFormRawInput>.RetainOriginalActionWork(
                session, raw, observation);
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
            Task<GatewayConnectionStatusDto?>? producedBody = null;
            Task<GatewayConnectionStatusDto?> Produce(CancellationToken stopping)
            {
                entered = true;
                producedBody = RunOriginalActionAsync(context, entry.Task, action, successText, budget ?? TimeSpan.FromSeconds(4),
                    visit, request, generation, stopping);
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
                if (IsCurrent(visit, request, generation)) PublishActionStatus(owner, CaptureProviderCopy(), Text("Gateway.ActionFailed", "The optional connection action could not be completed. Local features remain available."));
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

    private async Task<GatewayConnectionStatusDto?> RunOriginalActionAsync(
        OriginalProviderAction context, Task<Exception?> entry,
        Func<CancellationToken, Task<GatewayConnectionStatusDto>> action, string successText, TimeSpan budget,
        PresentationVisitSnapshot visit, long request, long generation, CancellationToken stopping)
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
                if (!ClearOperationDrafts(owner, expectedCredentialEditVersion: context.ExpectedCredentialEditVersion)) return null;
                context.ExpectedInput = CaptureRawRecoveryInput(); context.ExpectedCredentialEditVersion = _credentialEditVersion;
                if (!PublishBusy(owner, true)) return null;
                PublishActionStatus(owner, CaptureProviderCopy(), string.Empty);

                if (IsCurrent(visit, request, generation) && !cancellation.IsCancellationRequested &&
                    context.HasCurrentInput)
                {
                    // Retain the literal original returned Task before any observation/projection.
                    var decisionStarted = _timeProvider.GetTimestamp();
                    if (!IsCurrent(visit, request, generation) || !context.HasCurrentInput) return null;
                    context.BeforeCall(1);
                    var child = context.Own(action(cancellation.Token));
                    GatewayConnectionStatusDto? result = null;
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
                            PublishActionStatus(owner, CaptureProviderCopy(), ErrorText(ProviderDiscoveryError.TimedOut));
                        }
                    }
                    catch (OperationCanceledException) { /* Observer cancellation is not original settlement. */ }
                    if (result is not null)
                    {
                        context.Returned(result);
                        if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                        {
                            if (!context.HasCurrentInput) return result;
                            if (!Apply(GatewayProviderCapabilitySource.Project(result), owner)) return result;

                            if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                                PublishActionStatus(owner, CaptureProviderCopy(), result.Error == GatewayConnectionError.None ? successText : ErrorText(GatewayProviderCapabilitySource.Project(result).Error));
                        }
                    }
                }
            }
        }
        catch (Exception failure)
        {
            context.Keep(failure);
            if (IsCurrent(visit, request, generation) && context.HasCurrentInput)
                try { PublishActionStatus(owner, CaptureProviderCopy(), TextForOwner(owner, "Gateway.ActionFailed", "The optional connection action could not be completed. Local features remain available.")); } catch (Exception cleanup) { context.Keep(cleanup); }
        }
        finally
        {
            // The UI decision is bounded; the actual producer remains in original app custody.
            try
            {
                if (ReferenceEquals(_operationCancellation, cancellation)) _operationCancellation = null;
                if (_visit.IsCurrent(visit) && request == _request)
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
        internal OriginalProviderAction(string kind, FormRecoverySession<GatewayFormRawInput> session)
        { Kind = kind; Session = session; }
        internal FormRecoverySession<GatewayFormRawInput> Session { get; }
        internal FormRecoverySession<GatewayFormRawInput>.OriginalAction? Action { get; set; }
        internal readonly List<Task<GatewayConnectionStatusDto>> Children = new();
        internal FormRecoveryActions<GatewayFormRawInput>.OriginalWork? Custody;
        internal FormRecoverySession<GatewayFormRawInput>.ReturnFacts? Facts;
        internal PublicationOwner? Owner;
        internal bool PrimaryInvocationEntered;
        internal GatewayFormRawInput? ExpectedInput;
        internal Func<GatewayFormRawInput>? ReadCurrentInput;
        internal long ExpectedCredentialEditVersion;
        internal Func<long>? ReadCredentialEditVersion;
        internal bool HasCurrentInput => (ReadCurrentInput is null || ReadCurrentInput() == ExpectedInput) &&
            (ReadCredentialEditVersion is null || ReadCredentialEditVersion() == ExpectedCredentialEditVersion);
        private Task<GatewayConnectionStatusDto>? _primary, _refresh;
        internal void BeforeCall(int index)
        {
            if (Facts is { } facts) Session.BeginRequiredReturn(facts, index);
            if (index == 1) PrimaryInvocationEntered = true; // No callback before the genuine borrowed primary invocation.
        }
        internal Task<GatewayConnectionStatusDto>? PrimaryTask => _primary;
        internal Task<GatewayConnectionStatusDto>? RefreshTask => _refresh;

        internal readonly TaskCompletionSource Observer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _failureGate = new();
        private Exception? _firstFailure;
        private readonly List<Exception> _failures = new();
        public string Kind { get; }
        public Task<GatewayConnectionStatusDto?>? ActualFullTask { get; internal set; }
        internal OriginalActionFullTaskObserver? FullTaskObservation { get; set; }
        public IReadOnlyList<Task<GatewayConnectionStatusDto>> ActualProviderTasks => Children.AsReadOnly();
        public GatewayConnectionStatusDto? ActualReturnedStatus { get; private set; }
        public bool ActualChildReturnObserved { get; private set; }
        public Exception? FirstFailure { get { lock (_failureGate) return _firstFailure; } }
        public IReadOnlyList<Exception> Failures { get { lock (_failureGate) return _failures.ToArray(); } }
        public FormRecoverySession<GatewayFormRawInput>.OriginalAction? RecoveryAction => Action;
        internal Task<GatewayConnectionStatusDto> Own(Task<GatewayConnectionStatusDto> actual, int index = 1)
        {
            // These fixed prefunded fields are the original roots before any list or common bookkeeping.
            if (index == 1) _primary = actual; else _refresh = actual;
            if (Custody is { } custody) { if (index == 1) custody.ActionDomainTask = actual; else custody.ActionDefaultTask = actual; }
            if (Facts is { } facts) Session.RetainRequiredTask(facts, index, actual);
            Children.Add(actual); // Diagnostic order only; never the required root/return roster.
            return actual;
        }
        internal void Returned(GatewayConnectionStatusDto? actual, int index = 1)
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
        var canAct = CanAct;
        var currentGeneration = Generation;
        return _recoveryActive && canAct && _visit.IsCurrent(visit) && request == _request && generation == currentGeneration;
    }

    private bool Apply(ProviderCapabilitySnapshot status, PublicationOwner? originalOwner = null, ProviderCopy? originalCopy = null)
    {
        var owner = originalOwner ?? CapturePublicationOwner();
        var expected = originalCopy ?? CaptureProviderCopy();
        bool Current() => IsCurrentPublicationOwner(owner) && SameProviderCopy(expected);
        if (!Current()) return false;
        var ConsentDraft = expected.ConsentDraft;
        var IsBusy = expected.IsBusy;
        var IsConfigurationLoaded = expected.IsConfigurationLoaded;
        var HasConfiguration = expected.HasConfiguration;
        var IsConnectionEnabled = expected.IsConnectionEnabled;
        var HasAccessToken = expected.HasAccessToken;
        var ConnectionStatus = expected.ConnectionStatus;
        var TokenStatus = expected.TokenStatus;
        var CheckedAtText = expected.CheckedAtText;
        var CapabilityStatus = expected.CapabilityStatus;
        var ActionStatus = expected.ActionStatus;

        IsConfigurationLoaded = status.IsConfigurationLoaded;
        if (!Current()) return false;
        HasConfiguration = IsConfigurationLoaded && status.HasConfiguration;
        if (!Current()) return false;
        IsConnectionEnabled = IsConfigurationLoaded && status.ConsentEnabled;
        if (!Current()) return false;
        HasAccessToken = IsConfigurationLoaded && status.HasCredential;
        if (!Current()) return false;
        TokenStatus = !IsConfigurationLoaded
            ? TextForOwner(owner, "Gateway.TokenUnknown", "The saved access-token state is unknown until protected settings can be loaded.")
            : HasAccessToken ? TextForOwner(owner, "Gateway.TokenSaved", "An access token is saved in protected device storage.")
                : TextForOwner(owner, "Gateway.NoToken", "No access token is saved on this device.");
        if (!Current()) return false;
        ConnectionStatus = !IsConfigurationLoaded
            ? status.Error == ProviderDiscoveryError.ConfigurationLoading
                ? TextForOwner(owner, "Gateway.Loading", "Protected connection settings are still loading. A late completion may arrive.")
                : TextForOwner(owner, "Gateway.Unknown", "Connection settings have not been loaded or are unavailable. Local features remain available.")
            : status.ConnectionState switch
            {
                ProviderConnectionState.Checking => TextForOwner(owner, "Gateway.Checking", "Checking the optional service…"),
                ProviderConnectionState.Connected => TextForOwner(owner, "Gateway.Connected", "The optional service responded successfully. Local data remains on this device."),
                ProviderConnectionState.Disabled => TextForOwner(owner, "Gateway.Disabled", "The optional connection is off. Local features remain available."),
                ProviderConnectionState.NotConfigured => TextForOwner(owner, "Gateway.NotConfigured", "No optional service is configured. Local features remain available."),
                ProviderConnectionState.Failed => TextForOwner(owner, "Gateway.Failed", "The connection could not be confirmed. Local features remain available."),
                _ => TextForOwner(owner, "Gateway.Ready", "Connection settings are saved. Select Check connection to contact the service."),
            };
        if (!Current()) return false;
        if (status.Error != ProviderDiscoveryError.None
            && !(status.Error == ProviderDiscoveryError.ConfigurationLoading && !IsConfigurationLoaded)
            && !(status.Error == ProviderDiscoveryError.Disabled && status.ConnectionState == ProviderConnectionState.Disabled)
            && !(status.Error == ProviderDiscoveryError.NotConfigured && status.ConnectionState == ProviderConnectionState.NotConfigured))
            ConnectionStatus += " " + ErrorTextForOwner(owner, status.Error);
        if (!Current()) return false;
        CheckedAtText = IsConfigurationLoaded && status.CheckedAtUtc.HasValue
            ? $"{TextForOwner(owner, "Gateway.CheckedAt", "Last successful check on this device")}: {status.CheckedAtUtc.Value.ToLocalTime():g}"
            : string.Empty;
        if (!Current()) return false;
        CapabilityStatus = IsConfigurationLoaded && status.ConnectionState == ProviderConnectionState.Connected
            ? status.Capabilities.Length == 0
                ? TextForOwner(owner, "Gateway.NoCapabilities", "The service currently offers no connected features. This check does not enable AI or financial actions.")
                : $"{TextForOwner(owner, "Gateway.AdvertisedCount", "Service capabilities reported")}: {status.Capabilities.Length}. {TextForOwner(owner, "Gateway.MetadataOnly", "Reported availability does not enable an action or prove an AI feature works.")}"
            : string.Empty;
        if (!Current()) return false;

        {
            if (!Current()) return false;
            var after = expected with { IsConfigurationLoaded = IsConfigurationLoaded };
            PublishOriginal(owner, () => this.IsConfigurationLoaded = IsConfigurationLoaded, expected, after, nameof(IsConfigurationLoaded));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { HasConfiguration = HasConfiguration };
            PublishOriginal(owner, () => this.HasConfiguration = HasConfiguration, expected, after, nameof(HasConfiguration));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { IsConnectionEnabled = IsConnectionEnabled };
            PublishOriginal(owner, () => this.IsConnectionEnabled = IsConnectionEnabled, expected, after, nameof(IsConnectionEnabled));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { HasAccessToken = HasAccessToken };
            PublishOriginal(owner, () => this.HasAccessToken = HasAccessToken, expected, after, nameof(HasAccessToken));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { ConnectionStatus = ConnectionStatus };
            PublishOriginal(owner, () => this.ConnectionStatus = ConnectionStatus, expected, after, nameof(ConnectionStatus));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { TokenStatus = TokenStatus };
            PublishOriginal(owner, () => this.TokenStatus = TokenStatus, expected, after, nameof(TokenStatus));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { CheckedAtText = CheckedAtText };
            PublishOriginal(owner, () => this.CheckedAtText = CheckedAtText, expected, after, nameof(CheckedAtText));
            expected = after; if (!Current()) return false;
        }
        {
            if (!Current()) return false;
            var after = expected with { CapabilityStatus = CapabilityStatus };
            PublishOriginal(owner, () => this.CapabilityStatus = CapabilityStatus, expected, after, nameof(CapabilityStatus));
            expected = after; if (!Current()) return false;
        }
        return Current();
    }

    private string ErrorTextForOwner(PublicationOwner owner, ProviderDiscoveryError error) => error switch
    {
        ProviderDiscoveryError.Disabled => TextForOwner(owner, "Gateway.Disabled", "The optional connection is off. Local features remain available."),
        ProviderDiscoveryError.NotConfigured => TextForOwner(owner, "Gateway.NotConfigured", "No optional service is configured. Local features remain available."),
        ProviderDiscoveryError.InvalidConfiguration => TextForOwner(owner, "Gateway.InvalidConfiguration", "Enter a valid HTTPS service address and the complete access token supplied by its owner."),
        ProviderDiscoveryError.ConfigurationLoading => TextForOwner(owner, "Gateway.Loading", "Protected connection settings are still loading. A late completion may arrive."),
        ProviderDiscoveryError.SecureStorageUnavailable => TextForOwner(owner, "Gateway.StorageUnavailable", "Protected connection settings could not be accessed. Their saved state has not been confirmed."),
        ProviderDiscoveryError.Unauthorized => TextForOwner(owner, "Gateway.Unauthorized", "The service did not accept this access token. Check the owner's connection details."),
        ProviderDiscoveryError.GatewayDisabled or ProviderDiscoveryError.GatewayUnavailable => TextForOwner(owner, "Gateway.Unavailable", "The optional service is unavailable. Local features remain available."),
        ProviderDiscoveryError.RateLimited => TextForOwner(owner, "Gateway.RateLimited", "The service has reached its request limit. Try again later; there is no automatic retry."),
        ProviderDiscoveryError.NetworkUnavailable => TextForOwner(owner, "Gateway.NetworkUnavailable", "The optional service could not be reached. Check the address and connection when convenient."),
        ProviderDiscoveryError.TimedOut => TextForOwner(owner, "Gateway.TimedOut", "The action timed out. Its outcome is not confirmed; an entered protected-storage operation may still finish."),
        ProviderDiscoveryError.UnsupportedProtocol => TextForOwner(owner, "Gateway.Incompatible", "This service version is not supported by the app."),
        _ => TextForOwner(owner, "Gateway.InvalidResponse", "The service response could not be used. No connected feature was enabled."),
    };

    private string ErrorText(ProviderDiscoveryError error) => error switch
    {
        ProviderDiscoveryError.Disabled => Text("Gateway.Disabled", "The optional connection is off. Local features remain available."),
        ProviderDiscoveryError.NotConfigured => Text("Gateway.NotConfigured", "No optional service is configured. Local features remain available."),
        ProviderDiscoveryError.InvalidConfiguration => Text("Gateway.InvalidConfiguration", "Enter a valid HTTPS service address and the complete access token supplied by its owner."),
        ProviderDiscoveryError.ConfigurationLoading => Text("Gateway.Loading", "Protected connection settings are still loading. A late completion may arrive."),
        ProviderDiscoveryError.SecureStorageUnavailable => Text("Gateway.StorageUnavailable", "Protected connection settings could not be accessed. Their saved state has not been confirmed."),
        ProviderDiscoveryError.Unauthorized => Text("Gateway.Unauthorized", "The service did not accept this access token. Check the owner's connection details."),
        ProviderDiscoveryError.GatewayDisabled or ProviderDiscoveryError.GatewayUnavailable => Text("Gateway.Unavailable", "The optional service is unavailable. Local features remain available."),
        ProviderDiscoveryError.RateLimited => Text("Gateway.RateLimited", "The service has reached its request limit. Try again later; there is no automatic retry."),
        ProviderDiscoveryError.NetworkUnavailable => Text("Gateway.NetworkUnavailable", "The optional service could not be reached. Check the address and connection when convenient."),
        ProviderDiscoveryError.TimedOut => Text("Gateway.TimedOut", "The action timed out. Its outcome is not confirmed; an entered protected-storage operation may still finish."),
        ProviderDiscoveryError.UnsupportedProtocol => Text("Gateway.Incompatible", "This service version is not supported by the app."),
        _ => Text("Gateway.InvalidResponse", "The service response could not be used. No connected feature was enabled."),
    };

    private void NotifyAvailability()
    {
        OnPropertyChanged(nameof(CanLoad));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CanDisable));
        OnPropertyChanged(nameof(CanForget));
    }

    partial void OnAccessTokenDraftChanged(string value)
    {
        if (!string.IsNullOrEmpty(value)) _credentialPrivacyCleared = false;
    }

    partial void OnServiceAddressDraftChanged(string value)
    {
        if (!string.IsNullOrEmpty(value)) _recipientPrivacyCleared = false;
    }

    private string Text(string key, string fallback) => _localization?.GetString(key, fallback) ?? fallback;
}
