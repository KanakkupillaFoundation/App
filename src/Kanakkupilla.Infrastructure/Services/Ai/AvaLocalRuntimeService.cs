using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Innvt.Framework.AI.Ava;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Infrastructure.Services.Ai;

public sealed record AvaLocalRuntimeOptions(
    bool IsEnabled = false,
    string? BaseDirectory = null,
    string? StatePath = null,
    uint PollTimeoutMs = 500,
    int MaxPollAttempts = 64,
    string? WorkspacePath = null);

/// <summary>
/// Fail-closed, disabled-by-default adapter over Innvt.Framework.AI.Ava.
/// Reads and verifies staged manifest/dylib metadata and requires both
/// runtime_open_qualified and bounded_engine_lifetime_qualified before
/// entering native runtime_open.
/// </summary>
public sealed class AvaLocalRuntimeService : IAvaLocalRuntimeService
{
    public const int MaximumPromptUtf8Bytes = 65_536;
    private static readonly IReadOnlyList<string> DefaultV02ProtocolVersions = Array.AsReadOnly(new[] { "0.2" });
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly AvaLocalRuntimeOptions _options;
    private readonly IAvaNativeApi? _nativeApiOverride;
    private readonly AvaNativeManifest? _manifestOverride;
    private readonly object _gate = new();
    private AvaRuntimeStatusDto _cachedStatus;

    public AvaLocalRuntimeService(
        AvaLocalRuntimeOptions? options = null,
        IAvaNativeApi? nativeApiOverride = null,
        AvaNativeManifest? manifestOverride = null)
    {
        _options = options ?? new AvaLocalRuntimeOptions();
        if (_options.PollTimeoutMs == 0 || _options.PollTimeoutMs > AvaAbiConstants.MaxPollTimeoutMs)
            throw new ArgumentOutOfRangeException(nameof(options), $"Poll timeout must be within 1..{AvaAbiConstants.MaxPollTimeoutMs} ms.");
        if (_options.MaxPollAttempts <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Max poll attempts must be positive.");

        _nativeApiOverride = nativeApiOverride;
        _manifestOverride = manifestOverride;
        _cachedStatus = new AvaRuntimeStatusDto(
            IsEnabled: _options.IsEnabled,
            QualificationState: _options.IsEnabled ? AvaRuntimeQualificationState.LoaderStageOnly : AvaRuntimeQualificationState.Disabled,
            QualificationStage: _options.IsEnabled ? "unprobed" : "disabled",
            RuntimeOpenQualified: false,
            BoundedEngineLifetimeQualified: false,
            LoaderSmokeVerified: false,
            AbiVersion: 0,
            DiagnosticSummary: _options.IsEnabled
                ? "Ava loader qualification has not been probed yet."
                : "Ava local AI runtime is disabled by default.");
    }

    public bool IsEnabled => _options.IsEnabled;

    public AvaRuntimeStatusDto GetCachedStatus()
    {
        lock (_gate) return _cachedStatus;
    }

    public AvaRuntimeStatusDto ProbeLoaderQualification()
    {
        var baseDir = string.IsNullOrWhiteSpace(_options.BaseDirectory)
            ? AppContext.BaseDirectory
            : _options.BaseDirectory;

        AvaNativeManifest? manifest = _manifestOverride;
        var memKernelNativeExported = false;
        var firecrawlNativeExported = false;
        if (manifest is null)
        {
            var manifestPath = Path.Combine(baseDir, "runtimes", "ava-native-handoff-manifest.json");
            if (!AvaNativeManifest.TryRead(manifestPath, out manifest, out var manifestError))
            {
                return CacheStatus(new AvaRuntimeStatusDto(
                    IsEnabled: IsEnabled,
                    QualificationState: AvaRuntimeQualificationState.ManifestMissingOrInvalid,
                    QualificationStage: "unverified",
                    RuntimeOpenQualified: false,
                    BoundedEngineLifetimeQualified: false,
                    LoaderSmokeVerified: false,
                    AbiVersion: 0,
                    DiagnosticSummary: manifestError ?? "Ava native handoff manifest is missing or invalid."));
            }

            var stagedBinary = AvaNativeLibraryApi.TryResolveStagedPath(baseDir)
                ?? Path.Combine(baseDir, "runtimes", manifest.Rid, "native", manifest.LibraryFilename);
            if (!manifest.TryVerifyBinary(stagedBinary, out var verifyError))
            {
                return CacheStatus(new AvaRuntimeStatusDto(
                    IsEnabled: IsEnabled,
                    QualificationState: AvaRuntimeQualificationState.BinaryVerificationFailed,
                    QualificationStage: manifest.QualificationStage,
                    RuntimeOpenQualified: manifest.RuntimeOpenQualified,
                    BoundedEngineLifetimeQualified: manifest.BoundedEngineLifetimeQualified,
                    LoaderSmokeVerified: manifest.LoaderSmokeVerified,
                    AbiVersion: manifest.AbiVersion,
                    DiagnosticSummary: verifyError ?? "Staged Ava native binary verification failed."));
            }

            if (_nativeApiOverride is not null)
            {
                if (!VerifyAbiVersion(_nativeApiOverride, manifest, out var overrideStatus))
                    return CacheStatus(overrideStatus);
            }
            else if (string.Equals(manifest.Rid, AvaNativeLibraryApi.GetCurrentHostRid(), StringComparison.Ordinal))
            {
                if (!AvaNativeLibraryApi.TryLoad(stagedBinary, out var loadedApi, out var loadError))
                {
                    return CacheStatus(new AvaRuntimeStatusDto(
                        IsEnabled: IsEnabled,
                        QualificationState: AvaRuntimeQualificationState.BinaryVerificationFailed,
                        QualificationStage: manifest.QualificationStage,
                        RuntimeOpenQualified: manifest.RuntimeOpenQualified,
                        BoundedEngineLifetimeQualified: manifest.BoundedEngineLifetimeQualified,
                        LoaderSmokeVerified: manifest.LoaderSmokeVerified,
                        AbiVersion: manifest.AbiVersion,
                        DiagnosticSummary: loadError ?? "Failed to load staged Ava native binary."));
                }

                try
                {
                    if (!VerifyAbiVersion(loadedApi, manifest, out var nativeStatus))
                        return CacheStatus(nativeStatus);
                    memKernelNativeExported = loadedApi.HasMemKernelExports;
                    firecrawlNativeExported = loadedApi.HasFirecrawlExports;
                }
                finally
                {
                    // Probe never enters runtime_open, so release the unpinned native image cleanly.
                    loadedApi.TryReleaseUnenteredLibrary();
                }
            }
        }
        else if (_nativeApiOverride is not null && !VerifyAbiVersion(_nativeApiOverride, manifest, out var overrideStatus))
        {
            return CacheStatus(overrideStatus);
        }

        var state = !IsEnabled
            ? AvaRuntimeQualificationState.Disabled
            : !manifest.RuntimeOpenQualified || !manifest.BoundedEngineLifetimeQualified
                ? AvaRuntimeQualificationState.LoaderStageOnly
                : AvaRuntimeQualificationState.Ready;

        var summary = state switch
        {
            AvaRuntimeQualificationState.Disabled => "Ava local AI runtime is disabled by default.",
            AvaRuntimeQualificationState.LoaderStageOnly =>
                $"Ava native runtime is at stage '{manifest.QualificationStage}' (runtime_open_qualified={manifest.RuntimeOpenQualified}, bounded_engine_lifetime_qualified={manifest.BoundedEngineLifetimeQualified}).",
            _ => "Ava ABI 1 bounded-engine-lifetime runtime is qualified and enabled."
        };

        return CacheStatus(new AvaRuntimeStatusDto(
            IsEnabled: IsEnabled,
            QualificationState: state,
            QualificationStage: manifest.QualificationStage,
            RuntimeOpenQualified: manifest.RuntimeOpenQualified,
            BoundedEngineLifetimeQualified: manifest.BoundedEngineLifetimeQualified,
            LoaderSmokeVerified: manifest.LoaderSmokeVerified,
            AbiVersion: manifest.AbiVersion,
            DiagnosticSummary: summary,
            MediaArtifactsV1: manifest.MediaArtifactsV1,
            LcUuid: manifest.LcUuid,
            MemKernelV1: manifest.MemKernelV1 || memKernelNativeExported,
            FirecrawlV1: manifest.FirecrawlV1 || firecrawlNativeExported));
    }

    public Task<AvaLocalResponseDto> TryExecuteLocalTextAsync(AvaLocalRequestDto request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (!IsEnabled)
        {
            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Disabled,
                ErrorCode: "ava_disabled",
                ErrorMessage: "Ava local AI runtime is disabled by default."));
        }

        if (string.IsNullOrWhiteSpace(request.Operation) || string.IsNullOrWhiteSpace(request.PromptText))
        {
            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: GetCachedStatus().QualificationState,
                ErrorCode: "invalid_request",
                ErrorMessage: "Operation and prompt text must be non-empty."));
        }

        if (!ValidateBoundedUtf8Text(request.PromptText, out _, out var validationError))
        {
            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: GetCachedStatus().QualificationState,
                ErrorCode: "invalid_request",
                ErrorMessage: validationError));
        }

        var status = ProbeLoaderQualification();
        if (status.QualificationState != AvaRuntimeQualificationState.Ready ||
            !status.RuntimeOpenQualified ||
            !status.BoundedEngineLifetimeQualified)
        {
            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: status.QualificationState,
                ErrorCode: MapUnqualifiedErrorCode(status.QualificationState),
                ErrorMessage: status.DiagnosticSummary ?? "Ava bounded-engine-lifetime runtime is not qualified."));
        }

        if (string.IsNullOrWhiteSpace(_options.StatePath))
        {
            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Unavailable,
                ErrorCode: "missing_state_path",
                ErrorMessage: "Ava runtime state path is missing."));
        }

        AvaNativeLibraryApi? loadedApi = null;
        var api = _nativeApiOverride;
        if (api is null)
        {
            var baseDir = string.IsNullOrWhiteSpace(_options.BaseDirectory)
                ? AppContext.BaseDirectory
                : _options.BaseDirectory;
            if (!AvaNativeLibraryApi.TryLoadDefault(out loadedApi, out var loadError, baseDir))
            {
                return Task.FromResult(new AvaLocalResponseDto(
                    Succeeded: false,
                    QualificationState: AvaRuntimeQualificationState.Unavailable,
                    ErrorCode: "native_load_failed",
                    ErrorMessage: loadError ?? "Failed to load Ava native library."));
            }
            api = loadedApi;
        }

        var openResult = AvaRuntimeClient.Open(api, _options.StatePath);
        if (openResult.Status != AvaStatus.Ok || openResult.Client is null)
        {
            if (loadedApi is not null && !loadedApi.IsPinnedForProcessLifetime)
                loadedApi.TryReleaseUnenteredLibrary();
            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Unavailable,
                ErrorCode: "runtime_open_failed",
                ErrorMessage: openResult.ErrorMessage ?? $"Ava runtime_open returned {openResult.Status}."));
        }

        var client = openResult.Client;
        try
        {
            var payload = new AvaLocalSubmitPayload(
                Operation: request.Operation.Trim(),
                Text: request.PromptText.Trim(),
                Instruction: string.IsNullOrWhiteSpace(request.ExtraInstruction) ? null : request.ExtraInstruction.Trim());
            var submitJson = JsonSerializer.Serialize(payload, AvaLocalJsonContext.Default.AvaLocalSubmitPayload);

            var submitResult = client.SubmitJson(submitJson);
            if (submitResult.Status != AvaStatus.Ok || submitResult.Operation is null)
            {
                return Task.FromResult(new AvaLocalResponseDto(
                    Succeeded: false,
                    QualificationState: AvaRuntimeQualificationState.Unavailable,
                    ErrorCode: "submit_failed",
                    ErrorMessage: $"Ava submit returned {submitResult.Status}."));
            }

            for (var attempt = 0; attempt < _options.MaxPollAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var poll = client.PollNextEvent(_options.PollTimeoutMs);
                if (poll.Status == AvaStatus.Empty)
                    continue;

                if (poll.Status != AvaStatus.Ok)
                {
                    return Task.FromResult(new AvaLocalResponseDto(
                        Succeeded: false,
                        QualificationState: AvaRuntimeQualificationState.Unavailable,
                        ErrorCode: "poll_failed",
                        ErrorMessage: $"Ava next_event returned {poll.Status}."));
                }

                if (poll.BufferReleaseStatus != AvaStatus.Ok)
                {
                    return Task.FromResult(new AvaLocalResponseDto(
                        Succeeded: false,
                        QualificationState: AvaRuntimeQualificationState.Unavailable,
                        ErrorCode: "buffer_release_failed",
                        ErrorMessage: $"Ava buffer_release returned {poll.BufferReleaseStatus}."));
                }

                if (poll.PayloadUtf8 is null ||
                    poll.PayloadUtf8.Length == 0 ||
                    poll.PayloadUtf8.Length > AvaAbiConstants.MaxFrameBytes)
                {
                    return Task.FromResult(new AvaLocalResponseDto(
                        Succeeded: false,
                        QualificationState: AvaRuntimeQualificationState.Unavailable,
                        ErrorCode: "invalid_payload",
                        ErrorMessage: "Ava runtime returned an empty or oversized payload."));
                }

                return Task.FromResult(ParseResponsePayload(poll.PayloadUtf8));
            }

            return Task.FromResult(new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Unavailable,
                ErrorCode: "poll_timeout",
                ErrorMessage: "Ava runtime did not produce an event within the poll budget."));
        }
        finally
        {
            try
            {
                _ = client.Shutdown();
            }
            finally
            {
                _ = client.Close();
            }
        }
    }

    public AvaLocalSmokeResultDto RunMockSmoke(string? prompt = null)
    {
        if (!IsEnabled)
        {
            return new AvaLocalSmokeResultDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Disabled,
                FailureStep: "ava_disabled",
                FailureReason: "Ava local AI runtime is disabled by default.");
        }

        var effectivePrompt = "ping";
        if (prompt is not null && !ValidateBoundedUtf8Text(prompt, out effectivePrompt, out var validationError))
        {
            return new AvaLocalSmokeResultDto(
                Succeeded: false,
                QualificationState: GetCachedStatus().QualificationState,
                FailureStep: "invalid_request",
                FailureReason: validationError);
        }

        var status = ProbeLoaderQualification();
        if (status.QualificationState != AvaRuntimeQualificationState.Ready ||
            !status.RuntimeOpenQualified ||
            !status.BoundedEngineLifetimeQualified)
        {
            return new AvaLocalSmokeResultDto(
                Succeeded: false,
                QualificationState: status.QualificationState,
                FailureStep: MapUnqualifiedErrorCode(status.QualificationState),
                FailureReason: status.DiagnosticSummary ?? "Ava bounded-engine-lifetime runtime is not qualified.");
        }

        if (string.IsNullOrWhiteSpace(_options.StatePath) ||
            (_nativeApiOverride is null && !Directory.Exists(_options.StatePath)))
        {
            return new AvaLocalSmokeResultDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Unavailable,
                FailureStep: "missing_state_path",
                FailureReason: "Ava runtime state directory is missing.");
        }

        if (string.IsNullOrWhiteSpace(_options.WorkspacePath) ||
            (_nativeApiOverride is null && !Directory.Exists(_options.WorkspacePath)))
        {
            return new AvaLocalSmokeResultDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Unavailable,
                FailureStep: "missing_workspace_path",
                FailureReason: "Ava runtime workspace directory is missing.");
        }

        AvaNativeLibraryApi? loadedApi = null;
        var api = _nativeApiOverride;
        if (api is null)
        {
            var baseDir = string.IsNullOrWhiteSpace(_options.BaseDirectory)
                ? AppContext.BaseDirectory
                : _options.BaseDirectory;
            if (!AvaNativeLibraryApi.TryLoadDefault(out loadedApi, out var loadError, baseDir))
            {
                return new AvaLocalSmokeResultDto(
                    Succeeded: false,
                    QualificationState: AvaRuntimeQualificationState.Unavailable,
                    FailureStep: "native_load_failed",
                    FailureReason: loadError ?? "Failed to load Ava native library.");
            }
            api = loadedApi;
        }

        try
        {
            var report = AvaRuntimeSmokeRunner.RunMockSmoke(
                api,
                new AvaRuntimeSmokeOptions(
                    StatePath: _options.StatePath,
                    WorkspacePath: _options.WorkspacePath,
                    WorkspaceLabel: "Kanakkupilla Smoke Workspace",
                    SessionTitle: "Kanakkupilla Smoke Session",
                    Prompt: effectivePrompt,
                    Provider: "mock",
                    PollTimeoutMs: _options.PollTimeoutMs,
                    MaxPollsPerCommand: _options.MaxPollAttempts));

            var ownershipUnresolved = report.IsOwnershipUnresolved || report.UnresolvedBufferIds.Count > 0;
            var succeeded = report.Succeeded && !ownershipUnresolved;
            return new AvaLocalSmokeResultDto(
                Succeeded: succeeded,
                QualificationState: succeeded ? AvaRuntimeQualificationState.Ready : AvaRuntimeQualificationState.Unavailable,
                FailureStep: report.FailureStep ?? (ownershipUnresolved ? "ownership_unresolved" : null),
                FailureReason: report.FailureReason,
                WorkspaceId: report.WorkspaceId,
                SessionId: report.SessionId,
                RunId: report.RunId,
                StreamedEventCount: report.StreamedEventCount,
                SawTerminalRunEvent: report.SawTerminalRunEvent,
                IsOwnershipUnresolved: ownershipUnresolved);
        }
        finally
        {
            if (loadedApi is not null && !loadedApi.IsPinnedForProcessLifetime)
                loadedApi.TryReleaseUnenteredLibrary();
        }
    }

    public async Task<AvaCapabilitiesSnapshotDto> ListCapabilitiesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryPrepareNativeSessionEntry(
                requireWorkspacePath: false,
                out var api,
                out var loadedApi,
                out var failureState,
                out var failureStep,
                out var failureReason))
        {
            return FailureCapabilities(failureState, failureStep, failureReason);
        }

        AvaManagedSessionHost? host = null;
        try
        {
            ct.ThrowIfCancellationRequested();

            var openResult = await AvaManagedSessionHost.OpenAsync(
                api!,
                CreateManagedSessionOptions(),
                ct).ConfigureAwait(false);
            if (!openResult.Succeeded || openResult.Host is null)
            {
                return FailureCapabilities(
                    AvaRuntimeQualificationState.Unavailable,
                    openResult.IsOwnershipUnresolved ? "ownership_unresolved" : "runtime_open_failed",
                    openResult.ErrorMessage ?? $"Ava runtime_open returned {openResult.Status}.");
            }

            host = openResult.Host;
            var capsResult = await host.ListCapabilitiesAsync(ct: ct).ConfigureAwait(false);
            if (!AvaCapabilitiesProtocolParser.TryParseCapabilitiesListResult(capsResult, out var parsed, out var parseError))
            {
                var errorCode = capsResult.ProtocolError?.Code
                    ?? capsResult.StreamError?.Code
                    ?? (capsResult.Succeeded ? "invalid_capabilities_payload" : "capabilities_list_failed");
                return FailureCapabilities(
                    AvaRuntimeQualificationState.Unavailable,
                    errorCode,
                    parseError ?? capsResult.ErrorMessage ?? "Failed to parse Ava capabilities_list response.");
            }

            var closeReport = await host.ShutdownAndCloseAsync(CancellationToken.None).ConfigureAwait(false);
            var ownershipUnresolved = host.IsOwnershipUnresolved ||
                                      closeReport.IsOwnershipUnresolved ||
                                      closeReport.UnresolvedBufferIds.Count > 0;
            host = null;
            if (!closeReport.Succeeded || ownershipUnresolved)
            {
                return FailureCapabilities(
                    AvaRuntimeQualificationState.Unavailable,
                    ownershipUnresolved ? "ownership_unresolved" : "runtime_close_failed",
                    closeReport.ErrorMessage ?? "Ava session shutdown/close failed or left unresolved ownership.");
            }

            return ProjectCapabilitiesSnapshot(parsed);
        }
        finally
        {
            if (host is not null)
                _ = await host.ShutdownAndCloseAsync(CancellationToken.None).ConfigureAwait(false);

            if (loadedApi is not null && !loadedApi.IsPinnedForProcessLifetime)
                loadedApi.TryReleaseUnenteredLibrary();
        }
    }

    public async Task<AvaManagedSessionTurnResultDto> RunManagedSessionTurnAsync(
        AvaManagedSessionTurnRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (!IsEnabled)
        {
            return FailureTurn(
                AvaRuntimeQualificationState.Disabled,
                "ava_disabled",
                "Ava local AI runtime is disabled by default.");
        }

        if (!ValidateBoundedUtf8Text(request.PromptText, out var effectivePrompt, out var promptError))
        {
            return FailureTurn(
                GetCachedStatus().QualificationState,
                "invalid_request",
                promptError);
        }

        if (!ValidateBoundedUtf8Text(request.Provider, out var effectiveProvider, out var providerError))
        {
            return FailureTurn(
                GetCachedStatus().QualificationState,
                "invalid_request",
                $"Invalid provider: {providerError}");
        }

        var effectiveWorkspaceLabel = "Kanakkupilla Managed Workspace";
        if (request.WorkspaceLabel is not null &&
            !ValidateBoundedUtf8Text(request.WorkspaceLabel, out effectiveWorkspaceLabel, out var wsLabelError))
        {
            return FailureTurn(
                GetCachedStatus().QualificationState,
                "invalid_request",
                $"Invalid workspace label: {wsLabelError}");
        }

        var effectiveSessionTitle = "Kanakkupilla Managed Session";
        if (request.SessionTitle is not null &&
            !ValidateBoundedUtf8Text(request.SessionTitle, out effectiveSessionTitle, out var titleError))
        {
            return FailureTurn(
                GetCachedStatus().QualificationState,
                "invalid_request",
                $"Invalid session title: {titleError}");
        }

        if (!TryPrepareNativeSessionEntry(
                requireWorkspacePath: true,
                out var api,
                out var loadedApi,
                out var failureState,
                out var failureStep,
                out var failureReason))
        {
            return FailureTurn(failureState, failureStep, failureReason);
        }

        AvaManagedSessionHost? host = null;
        string? workspaceId = null;
        string? sessionId = null;
        string? runId = null;
        var streamedEventCount = 0;
        var sawTerminalRunEvent = false;
        string? terminalStatus = null;
        var assistantTextBuilder = new StringBuilder();
        string? runFailureStep = null;
        string? runFailureReason = null;
        var ownershipUnresolved = false;

        try
        {
            ct.ThrowIfCancellationRequested();

            var openResult = await AvaManagedSessionHost.OpenAsync(
                api!,
                CreateManagedSessionOptions(),
                ct).ConfigureAwait(false);
            ownershipUnresolved |= openResult.IsOwnershipUnresolved || (openResult.UnresolvedBufferIds?.Count ?? 0) > 0;
            if (!openResult.Succeeded || openResult.Host is null)
            {
                return new AvaManagedSessionTurnResultDto(
                    Succeeded: false,
                    QualificationState: AvaRuntimeQualificationState.Unavailable,
                    IsOwnershipUnresolved: ownershipUnresolved,
                    FailureStep: ownershipUnresolved ? "ownership_unresolved" : "runtime_open",
                    FailureReason: openResult.ErrorMessage ?? $"Ava runtime_open returned {openResult.Status}.");
            }

            host = openResult.Host;

            var wsOpen = await host.OpenWorkspaceAsync(
                _options.WorkspacePath!,
                effectiveWorkspaceLabel,
                ct: ct).ConfigureAwait(false);
            if (!wsOpen.Succeeded || !wsOpen.TryGetResultId(out workspaceId))
            {
                runFailureStep = "workspace_open";
                runFailureReason = wsOpen.ErrorMessage ?? "workspace_open did not return a valid workspace id.";
            }
            else
            {
                var sessCreate = await host.CreateSessionAsync(
                    workspaceId,
                    effectiveSessionTitle,
                    ct: ct).ConfigureAwait(false);
                if (!sessCreate.Succeeded || !sessCreate.TryGetResultId(out sessionId))
                {
                    runFailureStep = "session_create";
                    runFailureReason = sessCreate.ErrorMessage ?? "session_create did not return a valid session id.";
                }
                else
                {
                    var run = await host.SubmitRunAsync(
                        sessionId,
                        effectivePrompt,
                        effectiveProvider,
                        ct: ct).ConfigureAwait(false);

                    var events = new List<AvaManagedRunEvent>();
                    await foreach (var ev in run.ReadEventsAsync(ct).ConfigureAwait(false))
                        events.Add(ev);

                    var completion = await run.CompletionTask.ConfigureAwait(false);
                    runId = completion.RunId;
                    if (runId is null && completion.ResponseEnvelope is not null)
                        _ = completion.ResponseEnvelope.TryGetResultId(out runId);

                    foreach (var ev in events)
                    {
                        if (runId is null ||
                            string.IsNullOrEmpty(ev.EntityId) ||
                            string.Equals(ev.EntityId, runId, StringComparison.Ordinal))
                        {
                            streamedEventCount++;
                            ExtractRunEventDetails(
                                ev,
                                assistantTextBuilder,
                                ref sawTerminalRunEvent,
                                ref terminalStatus);
                        }
                    }

                    sawTerminalRunEvent |= completion.SawTerminalRunEvent;
                    if (!completion.Succeeded)
                    {
                        runFailureStep = "run_submit";
                        runFailureReason = completion.ErrorMessage ?? "Managed session run did not succeed.";
                    }
                    else if (!sawTerminalRunEvent)
                    {
                        runFailureStep = "run_submit";
                        runFailureReason = "Managed session run finished without a terminal run event.";
                    }
                    else if (!string.IsNullOrWhiteSpace(terminalStatus) &&
                             !string.Equals(terminalStatus, "completed", StringComparison.OrdinalIgnoreCase))
                    {
                        runFailureStep = "run_submit";
                        runFailureReason = $"Managed session run ended with terminal status '{terminalStatus}'.";
                    }
                }
            }

            var closeReport = await host.ShutdownAndCloseAsync(CancellationToken.None).ConfigureAwait(false);
            ownershipUnresolved |= host.IsOwnershipUnresolved ||
                                   closeReport.IsOwnershipUnresolved ||
                                   closeReport.UnresolvedBufferIds.Count > 0;
            host = null;

            if (runFailureStep is null)
            {
                if (ownershipUnresolved)
                {
                    runFailureStep = "ownership_unresolved";
                    runFailureReason = closeReport.ErrorMessage ?? "Ava session close reported unresolved buffer or handle ownership.";
                }
                else if (!closeReport.Succeeded)
                {
                    runFailureStep = "runtime_close";
                    runFailureReason = closeReport.ErrorMessage ?? "Ava session shutdown/close failed.";
                }
            }

            var assistantText = assistantTextBuilder.Length > 0 ? assistantTextBuilder.ToString() : null;
            var succeeded = runFailureStep is null && !ownershipUnresolved;

            return new AvaManagedSessionTurnResultDto(
                Succeeded: succeeded,
                QualificationState: succeeded ? AvaRuntimeQualificationState.Ready : AvaRuntimeQualificationState.Unavailable,
                WorkspaceId: workspaceId,
                SessionId: sessionId,
                RunId: runId,
                StreamedEventCount: streamedEventCount,
                SawTerminalRunEvent: sawTerminalRunEvent,
                TerminalStatus: terminalStatus,
                AssistantText: assistantText,
                IsOwnershipUnresolved: ownershipUnresolved,
                FailureStep: runFailureStep,
                FailureReason: runFailureReason);
        }
        finally
        {
            if (host is not null)
                _ = await host.ShutdownAndCloseAsync(CancellationToken.None).ConfigureAwait(false);

            if (loadedApi is not null && !loadedApi.IsPinnedForProcessLifetime)
                loadedApi.TryReleaseUnenteredLibrary();
        }
    }

    private AvaManagedSessionOptions CreateManagedSessionOptions() => new(
        statePath: _options.StatePath!,
        allowRuntimeOpen: true,
        runHelloOnOpen: true,
        pollTimeoutMs: _options.PollTimeoutMs,
        shutdownDrainTimeout: TimeSpan.FromSeconds(5));

    private bool TryPrepareNativeSessionEntry(
        bool requireWorkspacePath,
        out IAvaNativeApi? api,
        out AvaNativeLibraryApi? loadedApi,
        out AvaRuntimeQualificationState failureState,
        out string failureStep,
        out string failureReason)
    {
        api = null;
        loadedApi = null;

        if (!IsEnabled)
        {
            failureState = AvaRuntimeQualificationState.Disabled;
            failureStep = "ava_disabled";
            failureReason = "Ava local AI runtime is disabled by default.";
            return false;
        }

        var status = ProbeLoaderQualification();
        if (status.QualificationState != AvaRuntimeQualificationState.Ready ||
            !status.RuntimeOpenQualified ||
            !status.BoundedEngineLifetimeQualified)
        {
            failureState = status.QualificationState;
            failureStep = MapUnqualifiedErrorCode(status.QualificationState);
            failureReason = status.DiagnosticSummary ?? "Ava bounded-engine-lifetime runtime is not qualified.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(_options.StatePath) ||
            (_nativeApiOverride is null && !Directory.Exists(_options.StatePath)))
        {
            failureState = AvaRuntimeQualificationState.Unavailable;
            failureStep = "missing_state_path";
            failureReason = "Ava runtime state directory is missing.";
            return false;
        }

        if (requireWorkspacePath &&
            (string.IsNullOrWhiteSpace(_options.WorkspacePath) ||
             (_nativeApiOverride is null && !Directory.Exists(_options.WorkspacePath))))
        {
            failureState = AvaRuntimeQualificationState.Unavailable;
            failureStep = "missing_workspace_path";
            failureReason = "Ava runtime workspace directory is missing.";
            return false;
        }

        if (_nativeApiOverride is not null)
        {
            api = _nativeApiOverride;
            failureState = AvaRuntimeQualificationState.Ready;
            failureStep = string.Empty;
            failureReason = string.Empty;
            return true;
        }

        var baseDir = string.IsNullOrWhiteSpace(_options.BaseDirectory)
            ? AppContext.BaseDirectory
            : _options.BaseDirectory;
        if (!AvaNativeLibraryApi.TryLoadDefault(out loadedApi, out var loadError, baseDir))
        {
            failureState = AvaRuntimeQualificationState.Unavailable;
            failureStep = "native_load_failed";
            failureReason = loadError ?? "Failed to load Ava native library.";
            return false;
        }

        api = loadedApi;
        failureState = AvaRuntimeQualificationState.Ready;
        failureStep = string.Empty;
        failureReason = string.Empty;
        return true;
    }

    private static AvaCapabilitiesSnapshotDto ProjectCapabilitiesSnapshot(AvaCapabilitiesListResult parsed)
    {
        var protocol = parsed.EvaCapabilitiesProtocol;
        var supportedVersions = protocol is not null
            ? Array.AsReadOnly(protocol.SupportedVersions.Select(static v => v.ToString()).ToArray())
            : DefaultV02ProtocolVersions;
        var defaultVersion = protocol is not null
            ? protocol.DefaultVersion.ToString()
            : "0.2";
        var supportsV02 = protocol is null || protocol.SupportsVersion(0, 2);
        var supportsV03 = protocol?.SupportsV03 ?? false;
        var negotiatedNativeSchema = protocol?.NegotiatedNativeSchema;

        var descriptors = new Dictionary<string, AvaProviderDescriptorDto>(
            parsed.Providers.Count,
            StringComparer.Ordinal);

        foreach (var (providerName, capabilities) in parsed.Providers)
        {
            AvaCapabilitiesProtocolProfile? profile = null;
            protocol?.Profiles.TryGetValue(providerName, out profile);

            AvaProviderDescriptorSnapshotV1? rawDescriptor = null;
            parsed.ProviderDescriptors?.TryGetValue(providerName, out rawDescriptor);

            var descriptorKindEnum = profile?.DescriptorKind ?? rawDescriptor?.Kind ?? AvaProviderDescriptorKind.Unknown;
            var descriptorKind = descriptorKindEnum switch
            {
                AvaProviderDescriptorKind.Legacy => AvaCapabilitiesProtocolConstants.LegacyDescriptorKind,
                AvaProviderDescriptorKind.Native => AvaCapabilitiesProtocolConstants.NativeDescriptorKind,
                _ when protocol is null => AvaCapabilitiesProtocolConstants.LegacyDescriptorKind,
                _ => "unknown"
            };

            var bindingKind = profile?.BindingKind switch
            {
                AvaCapabilitiesBindingKind.Model => AvaCapabilitiesProtocolConstants.ModelBindingKind,
                AvaCapabilitiesBindingKind.SelectedNativeRuntime => AvaCapabilitiesProtocolConstants.SelectedNativeRuntimeBindingKind,
                _ => null
            };

            var effectiveCaps = profile?.Capabilities ?? capabilities;

            descriptors[providerName] = new AvaProviderDescriptorDto(
                ProviderName: providerName,
                DescriptorKind: descriptorKind,
                Fingerprint: profile?.Fingerprint ?? rawDescriptor?.Fingerprint,
                BindingKind: bindingKind,
                Tools: effectiveCaps.Tools,
                Vision: effectiveCaps.Vision,
                StructuredOutput: effectiveCaps.StructuredOutput,
                Streaming: effectiveCaps.Streaming,
                ContextRequestBytesLimit: ClampLimit(profile?.DeclaredLimits.ContextRequestBytes),
                OutputTokensLimit: ClampLimit(profile?.DeclaredLimits.OutputTokens),
                ProviderKind: profile?.ProviderKind,
                RuntimeProfileRef: profile?.RuntimeProfileRef,
                AdapterId: profile?.AdapterId,
                ModelId: profile?.ModelId);
        }

        return new AvaCapabilitiesSnapshotDto(
            Succeeded: true,
            QualificationState: AvaRuntimeQualificationState.Ready,
            Tools: parsed.Tools,
            Autonomy: parsed.Autonomy ?? string.Empty,
            DesktopAutomation: parsed.DesktopAutomation,
            ProcessExecution: parsed.ProcessExecution,
            SupportedProtocolVersions: supportedVersions,
            DefaultProtocolVersion: defaultVersion,
            SupportsV02: supportsV02,
            SupportsV03: supportsV03,
            NegotiatedNativeSchema: negotiatedNativeSchema,
            ProviderDescriptors: new ReadOnlyDictionary<string, AvaProviderDescriptorDto>(descriptors),
            MediaArtifactsV1: parsed.MediaArtifactsV1);
    }

    private static long? ClampLimit(AvaDeclaredLimit? limit) =>
        limit is null ? null : (long)Math.Min(limit.Value, (ulong)long.MaxValue);

    private static AvaCapabilitiesSnapshotDto FailureCapabilities(
        AvaRuntimeQualificationState qualificationState,
        string errorCode,
        string errorMessage) => new(
            Succeeded: false,
            QualificationState: qualificationState,
            Tools: Array.Empty<string>(),
            Autonomy: string.Empty,
            DesktopAutomation: false,
            ProcessExecution: false,
            SupportedProtocolVersions: Array.Empty<string>(),
            DefaultProtocolVersion: null,
            SupportsV02: false,
            SupportsV03: false,
            NegotiatedNativeSchema: null,
            ProviderDescriptors: ReadOnlyDictionary<string, AvaProviderDescriptorDto>.Empty,
            ErrorCode: errorCode,
            ErrorMessage: errorMessage);

    private static AvaManagedSessionTurnResultDto FailureTurn(
        AvaRuntimeQualificationState qualificationState,
        string failureStep,
        string failureReason) => new(
            Succeeded: false,
            QualificationState: qualificationState,
            FailureStep: failureStep,
            FailureReason: failureReason);

    private static void ExtractRunEventDetails(
        AvaManagedRunEvent ev,
        StringBuilder assistantTextBuilder,
        ref bool sawTerminalRunEvent,
        ref string? terminalStatus)
    {
        if (ev.IsTerminalRunEvent)
            sawTerminalRunEvent = true;

        if (string.IsNullOrWhiteSpace(ev.EventJson))
        {
            if (ev.IsTerminalRunEvent && terminalStatus is null)
                terminalStatus = string.Equals(ev.EventKind, "run.interrupted", StringComparison.Ordinal)
                    ? "interrupted"
                    : "completed";
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(ev.EventJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return;

            if (root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
            {
                if (dataEl.TryGetProperty("event", out var innerEventEl) &&
                    innerEventEl.ValueKind == JsonValueKind.Object &&
                    innerEventEl.TryGetProperty("type", out var typeEl) &&
                    typeEl.ValueKind == JsonValueKind.String &&
                    string.Equals(typeEl.GetString(), "text_delta", StringComparison.Ordinal) &&
                    innerEventEl.TryGetProperty("delta", out var innerDeltaEl) &&
                    innerDeltaEl.ValueKind == JsonValueKind.String &&
                    innerDeltaEl.GetString() is { } innerDelta)
                {
                    assistantTextBuilder.Append(innerDelta);
                }

                if (ev.IsTerminalRunEvent &&
                    dataEl.TryGetProperty("status", out var dataStatusEl) &&
                    dataStatusEl.ValueKind == JsonValueKind.String &&
                    dataStatusEl.GetString() is { } dataStatus &&
                    !string.IsNullOrWhiteSpace(dataStatus))
                {
                    terminalStatus = dataStatus;
                }
            }

            if (string.Equals(ev.EventKind, "text_delta", StringComparison.Ordinal) &&
                root.TryGetProperty("delta", out var rootDeltaEl) &&
                rootDeltaEl.ValueKind == JsonValueKind.String &&
                rootDeltaEl.GetString() is { } rootDelta)
            {
                assistantTextBuilder.Append(rootDelta);
            }

            if (ev.IsTerminalRunEvent && terminalStatus is null)
            {
                if (root.TryGetProperty("status", out var rootStatusEl) &&
                    rootStatusEl.ValueKind == JsonValueKind.String &&
                    rootStatusEl.GetString() is { } rootStatus &&
                    !string.IsNullOrWhiteSpace(rootStatus))
                {
                    terminalStatus = rootStatus;
                }
                else
                {
                    terminalStatus = string.Equals(ev.EventKind, "run.interrupted", StringComparison.Ordinal)
                        ? "interrupted"
                        : "completed";
                }
            }
        }
        catch (JsonException)
        {
            if (ev.IsTerminalRunEvent && terminalStatus is null)
                terminalStatus = string.Equals(ev.EventKind, "run.interrupted", StringComparison.Ordinal)
                    ? "interrupted"
                    : "completed";
        }
    }

    private static string MapUnqualifiedErrorCode(AvaRuntimeQualificationState state) => state switch
    {
        AvaRuntimeQualificationState.LoaderStageOnly => "runtime_open_unqualified",
        AvaRuntimeQualificationState.ManifestMissingOrInvalid => "manifest_invalid",
        AvaRuntimeQualificationState.BinaryVerificationFailed => "binary_verification_failed",
        _ => "ava_unqualified"
    };

    private static bool ValidateBoundedUtf8Text(
        string? rawText,
        out string trimmed,
        out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            trimmed = string.Empty;
            errorMessage = "Text must be non-empty.";
            return false;
        }

        trimmed = rawText.Trim();
        byte[] utf8;
        try
        {
            utf8 = StrictUtf8.GetBytes(trimmed);
        }
        catch (EncoderFallbackException ex)
        {
            errorMessage = ex.Message;
            return false;
        }

        if (utf8.Length == 0 ||
            utf8.Length > MaximumPromptUtf8Bytes ||
            utf8.Length > AvaAbiConstants.MaxFrameBytes ||
            utf8.AsSpan().IndexOf((byte)0) >= 0)
        {
            errorMessage = "Prompt text exceeds bounds or contains invalid NUL bytes.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private bool VerifyAbiVersion(IAvaNativeApi api, AvaNativeManifest manifest, out AvaRuntimeStatusDto failureStatus)
    {
        try
        {
            var actualAbi = api.AbiVersion();
            if (actualAbi == AvaAbiConstants.ExpectedAbiVersion)
            {
                failureStatus = default!;
                return true;
            }

            failureStatus = new AvaRuntimeStatusDto(
                IsEnabled: IsEnabled,
                QualificationState: AvaRuntimeQualificationState.BinaryVerificationFailed,
                QualificationStage: manifest.QualificationStage,
                RuntimeOpenQualified: manifest.RuntimeOpenQualified,
                BoundedEngineLifetimeQualified: manifest.BoundedEngineLifetimeQualified,
                LoaderSmokeVerified: manifest.LoaderSmokeVerified,
                AbiVersion: actualAbi,
                DiagnosticSummary: $"Expected Ava ABI {AvaAbiConstants.ExpectedAbiVersion}, received {actualAbi}.");
            return false;
        }
        catch (Exception ex)
        {
            failureStatus = new AvaRuntimeStatusDto(
                IsEnabled: IsEnabled,
                QualificationState: AvaRuntimeQualificationState.BinaryVerificationFailed,
                QualificationStage: manifest.QualificationStage,
                RuntimeOpenQualified: manifest.RuntimeOpenQualified,
                BoundedEngineLifetimeQualified: manifest.BoundedEngineLifetimeQualified,
                LoaderSmokeVerified: manifest.LoaderSmokeVerified,
                AbiVersion: 0,
                DiagnosticSummary: ex.Message);
            return false;
        }
    }

    private AvaRuntimeStatusDto CacheStatus(AvaRuntimeStatusDto next)
    {
        lock (_gate) _cachedStatus = next;
        return next;
    }

    private static AvaLocalResponseDto ParseResponsePayload(byte[] payloadUtf8)
    {
        try
        {
            _ = StrictUtf8.GetString(payloadUtf8);
            var parsed = JsonSerializer.Deserialize(payloadUtf8, AvaLocalJsonContext.Default.AvaLocalEventPayload);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Text))
            {
                return new AvaLocalResponseDto(
                    Succeeded: false,
                    QualificationState: AvaRuntimeQualificationState.Unavailable,
                    ErrorCode: "invalid_payload",
                    ErrorMessage: "Ava payload returned empty text.");
            }

            if (!string.IsNullOrWhiteSpace(parsed.Status) &&
                !string.Equals(parsed.Status, "ok", StringComparison.OrdinalIgnoreCase))
            {
                return new AvaLocalResponseDto(
                    Succeeded: false,
                    QualificationState: AvaRuntimeQualificationState.Unavailable,
                    ErrorCode: "runtime_error_status",
                    ErrorMessage: $"Ava payload returned status '{parsed.Status}'.");
            }

            return new AvaLocalResponseDto(
                Succeeded: true,
                QualificationState: AvaRuntimeQualificationState.Ready,
                OutputText: parsed.Text.Trim());
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            return new AvaLocalResponseDto(
                Succeeded: false,
                QualificationState: AvaRuntimeQualificationState.Unavailable,
                ErrorCode: "invalid_payload",
                ErrorMessage: "Ava runtime returned malformed UTF-8 or JSON payload.");
        }
    }
}

internal sealed record AvaLocalSubmitPayload(
    [property: JsonPropertyName("operation")] string Operation,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("instruction")] string? Instruction);

internal sealed record AvaLocalEventPayload(
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("text")] string? Text);

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AvaLocalSubmitPayload))]
[JsonSerializable(typeof(AvaLocalEventPayload))]
internal sealed partial class AvaLocalJsonContext : JsonSerializerContext;
