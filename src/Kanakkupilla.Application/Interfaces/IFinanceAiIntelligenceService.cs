using Innvt.Framework.AI.Abstractions;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Privacy and routing posture for personal-finance AI operations routed through Framework <c>Ava</c>.
/// Offline local execution is always the default; cloud escalation requires explicit user opt-in.
/// </summary>
public enum FinanceAiPrivacyMode
{
    OfflineOnly = 0,
    LocalFirst = 1,
    HybridWithPiiGuard = 2,
}

/// <summary>
/// Execution options governing routing, explicit cloud opt-in, and session binding for finance AI calls.
/// </summary>
public sealed record FinanceAiExecutionOptions(
    FinanceAiPrivacyMode PrivacyMode = FinanceAiPrivacyMode.OfflineOnly,
    bool ExplicitCloudOptIn = false,
    string? ExplicitModelId = null,
    string? ExplicitProviderId = null,
    string? SessionId = null,
    string? WorkspaceId = null,
    int? MaxOutputTokens = null,
    AiLanguageTrack? LanguageTrack = null,
    bool AutoDetectIndicLanguageTrack = false);

public sealed record ReceiptCategorizationRequestDto(
    string ReceiptText,
    string? CurrencyCode = null,
    IReadOnlyList<string>? CandidateCategories = null,
    FinanceAiExecutionOptions? Options = null);

public sealed record ReceiptCategorizationResultDto(
    bool Succeeded,
    string? SuggestedCategory,
    string SummaryText,
    AiBackendKind ExecutedBackend,
    ProviderModelProvenance? ModelProvenance = null,
    AiSafetyDecision? SafetyDecision = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    AiLanguageTrack? LanguageTrack = null);

public sealed record CashflowInsightRequestDto(
    string LedgerWindowLabel,
    string CashflowSummaryText,
    FinanceAiExecutionOptions? Options = null);

public sealed record CashflowInsightResultDto(
    bool Succeeded,
    string InsightText,
    AiBackendKind ExecutedBackend,
    ProviderModelProvenance? ModelProvenance = null,
    AiSafetyDecision? SafetyDecision = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    AiLanguageTrack? LanguageTrack = null);

public sealed record LedgerQueryRequestDto(
    string Question,
    string LedgerContextText,
    FinanceAiExecutionOptions? Options = null);

public sealed record LedgerQueryResultDto(
    bool Succeeded,
    string AnswerText,
    AiBackendKind ExecutedBackend,
    ProviderModelProvenance? ModelProvenance = null,
    AiSafetyDecision? SafetyDecision = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    AiLanguageTrack? LanguageTrack = null);

public sealed record LedgerSemanticEmbeddingRequestDto(
    IReadOnlyList<string> Entries,
    int? ExpectedDimensions = null,
    bool Normalize = true,
    FinanceAiExecutionOptions? Options = null);

public sealed record LedgerSemanticEmbeddingResultDto(
    bool Succeeded,
    IReadOnlyList<AiEmbeddingVector> Vectors,
    int Dimensions,
    AiBackendKind ExecutedBackend,
    ProviderModelProvenance? ModelProvenance = null,
    AiSafetyDecision? SafetyDecision = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    AiLanguageTrack? LanguageTrack = null);

/// <summary>
/// Application boundary routing Kanakkupilla personal-finance AI tasks (receipt categorization,
/// cashflow anomaly insights, natural-language ledger queries, and semantic ledger embeddings)
/// exclusively through <see cref="IUnifiedAiClient"/> backed by compiled <c>Ava (Ava Core)</c>.
/// Outputs are strictly advisory and never mutate accounting balances or credentials directly.
/// </summary>
public interface IFinanceAiIntelligenceService
{
    Task<AiRuntimeAvailabilitySnapshot> GetAvailabilityAsync(CancellationToken ct = default);

    Task<AiSafetyDecision> EvaluateSafetyAsync(
        string content,
        AiSafetyDirection direction,
        AiBackendKind targetBackend,
        bool allowRedaction = true,
        CancellationToken ct = default);

    Task<ReceiptCategorizationResultDto> CategorizeReceiptAsync(
        ReceiptCategorizationRequestDto request,
        CancellationToken ct = default);

    Task<CashflowInsightResultDto> AnalyzeCashflowAnomaliesAsync(
        CashflowInsightRequestDto request,
        CancellationToken ct = default);

    Task<LedgerQueryResultDto> QueryLedgerAsync(
        LedgerQueryRequestDto request,
        CancellationToken ct = default);

    Task<LedgerSemanticEmbeddingResultDto> EmbedLedgerEntriesAsync(
        LedgerSemanticEmbeddingRequestDto request,
        CancellationToken ct = default);

    Task<bool> ConfigureLanguageTrackAsync(
        AiLanguageTrack languageTrack,
        FinanceAiExecutionOptions? options = null,
        CancellationToken ct = default);

    Task<bool> UnloadLocalBrainAsync(CancellationToken ct = default);
}
