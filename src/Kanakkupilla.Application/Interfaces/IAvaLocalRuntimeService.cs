namespace Kanakkupilla.Application.Interfaces;

public enum AvaRuntimeQualificationState
{
    Disabled,
    ManifestMissingOrInvalid,
    BinaryVerificationFailed,
    LoaderStageOnly,
    Ready,
    Unavailable
}

public sealed record AvaRuntimeStatusDto(
    bool IsEnabled,
    AvaRuntimeQualificationState QualificationState,
    string QualificationStage,
    bool RuntimeOpenQualified,
    bool BoundedEngineLifetimeQualified,
    bool LoaderSmokeVerified,
    uint AbiVersion,
    string? DiagnosticSummary = null,
    bool MediaArtifactsV1 = false,
    string? LcUuid = null,
    bool MemKernelV1 = false,
    bool FirecrawlV1 = false);

public sealed record AvaLocalRequestDto(
    string Operation,
    string PromptText,
    string? ExtraInstruction = null);

public sealed record AvaLocalResponseDto(
    bool Succeeded,
    AvaRuntimeQualificationState QualificationState,
    string? OutputText = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record AvaLocalSmokeResultDto(
    bool Succeeded,
    AvaRuntimeQualificationState QualificationState,
    string? FailureStep = null,
    string? FailureReason = null,
    string? WorkspaceId = null,
    string? SessionId = null,
    string? RunId = null,
    int StreamedEventCount = 0,
    bool SawTerminalRunEvent = false,
    bool IsOwnershipUnresolved = false);

public sealed record AvaProviderDescriptorDto(
    string ProviderName,
    string DescriptorKind,
    string? Fingerprint = null,
    string? BindingKind = null,
    bool Tools = false,
    bool Vision = false,
    bool StructuredOutput = false,
    bool Streaming = false,
    long? ContextRequestBytesLimit = null,
    long? OutputTokensLimit = null,
    string? ProviderKind = null,
    string? RuntimeProfileRef = null,
    string? AdapterId = null,
    string? ModelId = null);

public sealed record AvaCapabilitiesSnapshotDto(
    bool Succeeded,
    AvaRuntimeQualificationState QualificationState,
    IReadOnlyList<string> Tools,
    string Autonomy,
    bool DesktopAutomation,
    bool ProcessExecution,
    IReadOnlyList<string> SupportedProtocolVersions,
    string? DefaultProtocolVersion,
    bool SupportsV02,
    bool SupportsV03,
    string? NegotiatedNativeSchema,
    IReadOnlyDictionary<string, AvaProviderDescriptorDto> ProviderDescriptors,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    bool MediaArtifactsV1 = false);

public sealed record AvaManagedSessionTurnRequestDto(
    string PromptText,
    string Provider = "mock",
    string? WorkspaceLabel = null,
    string? SessionTitle = null);

public sealed record AvaManagedSessionTurnResultDto(
    bool Succeeded,
    AvaRuntimeQualificationState QualificationState,
    string? WorkspaceId = null,
    string? SessionId = null,
    string? RunId = null,
    int StreamedEventCount = 0,
    bool SawTerminalRunEvent = false,
    string? TerminalStatus = null,
    string? AssistantText = null,
    bool IsOwnershipUnresolved = false,
    string? FailureStep = null,
    string? FailureReason = null);

/// <summary>
/// Portable Application boundary for optional local Ava runtime integration.
/// Disabled by default and strictly fail-closed until runtime_open and bounded engine lifetime are qualified.
/// </summary>
public interface IAvaLocalRuntimeService
{
    bool IsEnabled { get; }
    AvaRuntimeStatusDto GetCachedStatus();
    AvaRuntimeStatusDto ProbeLoaderQualification();
    Task<AvaLocalResponseDto> TryExecuteLocalTextAsync(AvaLocalRequestDto request, CancellationToken ct = default);
    AvaLocalSmokeResultDto RunMockSmoke(string? prompt = null);
    Task<AvaCapabilitiesSnapshotDto> ListCapabilitiesAsync(CancellationToken ct = default);
    Task<AvaManagedSessionTurnResultDto> RunManagedSessionTurnAsync(AvaManagedSessionTurnRequestDto request, CancellationToken ct = default);
}
