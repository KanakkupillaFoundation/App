using System.Collections.Immutable;
using System.Text;
using Innvt.Framework.AI.Abstractions;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Routes personal-finance receipt categorization, cashflow anomaly insights, natural-language
/// ledger queries, and semantic embeddings through Framework's unified <see cref="IUnifiedAiClient"/>
/// with offline-first defaults and deterministic Indian/global financial PII redaction.
/// </summary>
public sealed class FinanceAiIntelligenceService : IFinanceAiIntelligenceService
{
    public const int MaxInputTextLength = 32_768;

    private static readonly string[] AccountKeywords = ["account", "acct", "a/c"];
    private static readonly string[] IndicFinanceKeywords =
        ["gstin", "cgst", "sgst", "igst", "gst", "upi", "ifsc", "aadhaar", "pan", "inr", "rupee", "rupees"];

    private readonly IUnifiedAiClient _unifiedClient;
    private readonly Func<CancellationToken, Task<bool>>? _unloadLocalBrainAsync;
    private readonly Func<AiRoutingPolicy, CancellationToken, Task<bool>>? _configureLanguageTrackAsync;
    private int _configuredLanguageTrack = -1;

    public FinanceAiIntelligenceService(
        IUnifiedAiClient unifiedClient,
        Func<CancellationToken, Task<bool>>? unloadLocalBrainAsync = null,
        Func<AiRoutingPolicy, CancellationToken, Task<bool>>? configureLanguageTrackAsync = null)
    {
        _unifiedClient = unifiedClient ?? throw new ArgumentNullException(nameof(unifiedClient));
        _unloadLocalBrainAsync = unloadLocalBrainAsync;
        _configureLanguageTrackAsync = configureLanguageTrackAsync;
    }

    public Task<AiRuntimeAvailabilitySnapshot> GetAvailabilityAsync(CancellationToken ct = default)
        => _unifiedClient.GetAvailabilityAsync(ct);

    public async Task<AiSafetyDecision> EvaluateSafetyAsync(
        string content,
        AiSafetyDirection direction,
        AiBackendKind targetBackend,
        bool allowRedaction = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ct.ThrowIfCancellationRequested();

        var baseline = await _unifiedClient.EvaluateAsync(
            new AiSafetyCheckRequest(content, direction, targetBackend, allowRedaction),
            ct).ConfigureAwait(false);

        if (baseline.Action == AiSafetyAction.Block)
            return baseline;

        var effectiveText = baseline.RedactedContent ?? content;
        var (redacted, finSpans) = RedactFinancialPii(effectiveText);
        if (finSpans.IsEmpty)
            return baseline;

        return MergeFinancialSpans(
            baseline,
            targetBackend,
            allowRedaction,
            content,
            redacted,
            finSpans);
    }

    public async Task<ReceiptCategorizationResultDto> CategorizeReceiptAsync(
        ReceiptCategorizationRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (!ValidateText(request.ReceiptText, "receipt text", out var validationError))
        {
            return new ReceiptCategorizationResultDto(
                Succeeded: false,
                SuggestedCategory: null,
                SummaryText: string.Empty,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: "invalid_request",
                ErrorMessage: validationError);
        }

        if (request.CurrencyCode is not null &&
            (string.IsNullOrWhiteSpace(request.CurrencyCode) || request.CurrencyCode.Contains('\0', StringComparison.Ordinal)))
        {
            return new ReceiptCategorizationResultDto(
                Succeeded: false,
                SuggestedCategory: null,
                SummaryText: string.Empty,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: "invalid_request",
                ErrorMessage: "CurrencyCode must not be empty or contain NUL characters.");
        }

        var categoryClause = request.CandidateCategories is { Count: > 0 }
            ? $" Candidate categories: {string.Join(", ", request.CandidateCategories.Where(c => !string.IsNullOrWhiteSpace(c)))}."
            : string.Empty;
        var currencyClause = !string.IsNullOrWhiteSpace(request.CurrencyCode)
            ? $" Currency: {request.CurrencyCode.Trim().ToUpperInvariant()}."
            : string.Empty;

        const string systemPrompt =
            "You are a private offline personal-finance receipt categorization assistant for Kanakkupilla. " +
            "Suggest one category and concise summary without inventing balances or initiating mutations.";
        var userContent = $"Categorize receipt.{currencyClause}{categoryClause}\nReceipt:\n{request.ReceiptText.Trim()}";

        var execution = await ExecuteChatAsync(systemPrompt, userContent, request.Options, request.ReceiptText, request.CurrencyCode, ct).ConfigureAwait(false);
        if (!execution.Succeeded)
        {
            return new ReceiptCategorizationResultDto(
                Succeeded: false,
                SuggestedCategory: null,
                SummaryText: string.Empty,
                ExecutedBackend: execution.ExecutedBackend,
                ModelProvenance: execution.ModelProvenance,
                SafetyDecision: execution.SafetyDecision,
                ErrorCode: execution.ErrorCode,
                ErrorMessage: execution.ErrorMessage,
                LanguageTrack: execution.LanguageTrack);
        }

        var suggestedCategory = ResolveSuggestedCategory(execution.Content, request.CandidateCategories);
        return new ReceiptCategorizationResultDto(
            Succeeded: true,
            SuggestedCategory: suggestedCategory,
            SummaryText: execution.Content,
            ExecutedBackend: execution.ExecutedBackend,
            ModelProvenance: execution.ModelProvenance,
            SafetyDecision: execution.SafetyDecision,
            LanguageTrack: execution.LanguageTrack);
    }

    public async Task<CashflowInsightResultDto> AnalyzeCashflowAnomaliesAsync(
        CashflowInsightRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (!ValidateText(request.LedgerWindowLabel, "ledger window label", out var windowErr) ||
            !ValidateText(request.CashflowSummaryText, "cashflow summary", out windowErr))
        {
            return new CashflowInsightResultDto(
                Succeeded: false,
                InsightText: string.Empty,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: "invalid_request",
                ErrorMessage: windowErr);
        }

        const string systemPrompt =
            "You are a private offline cashflow analyst for Kanakkupilla. " +
            "Identify spending spikes, recurring drift, and anomaly highlights strictly from the supplied summary.";
        var userContent = $"Window: {request.LedgerWindowLabel.Trim()}\nSummary:\n{request.CashflowSummaryText.Trim()}";

        var execution = await ExecuteChatAsync(systemPrompt, userContent, request.Options, request.CashflowSummaryText, currencyCode: null, ct).ConfigureAwait(false);
        return new CashflowInsightResultDto(
            Succeeded: execution.Succeeded,
            InsightText: execution.Succeeded ? execution.Content : string.Empty,
            ExecutedBackend: execution.ExecutedBackend,
            ModelProvenance: execution.ModelProvenance,
            SafetyDecision: execution.SafetyDecision,
            ErrorCode: execution.ErrorCode,
            ErrorMessage: execution.ErrorMessage,
            LanguageTrack: execution.LanguageTrack);
    }

    public async Task<LedgerQueryResultDto> QueryLedgerAsync(
        LedgerQueryRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (!ValidateText(request.Question, "question", out var queryErr) ||
            !ValidateText(request.LedgerContextText, "ledger context", out queryErr))
        {
            return new LedgerQueryResultDto(
                Succeeded: false,
                AnswerText: string.Empty,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: "invalid_request",
                ErrorMessage: queryErr);
        }

        const string systemPrompt =
            "You are a private read-only personal-finance ledger assistant for Kanakkupilla. " +
            "Answer accurately using only the provided ledger context.";
        var userContent = $"Question: {request.Question.Trim()}\nLedger Context:\n{request.LedgerContextText.Trim()}";

        var execution = await ExecuteChatAsync(
            systemPrompt,
            userContent,
            request.Options,
            $"{request.Question}\n{request.LedgerContextText}",
            currencyCode: null,
            ct).ConfigureAwait(false);
        return new LedgerQueryResultDto(
            Succeeded: execution.Succeeded,
            AnswerText: execution.Succeeded ? execution.Content : string.Empty,
            ExecutedBackend: execution.ExecutedBackend,
            ModelProvenance: execution.ModelProvenance,
            SafetyDecision: execution.SafetyDecision,
            ErrorCode: execution.ErrorCode,
            ErrorMessage: execution.ErrorMessage,
            LanguageTrack: execution.LanguageTrack);
    }

    public async Task<LedgerSemanticEmbeddingResultDto> EmbedLedgerEntriesAsync(
        LedgerSemanticEmbeddingRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (request.Entries is null || request.Entries.Count == 0)
        {
            return new LedgerSemanticEmbeddingResultDto(
                Succeeded: false,
                Vectors: Array.Empty<AiEmbeddingVector>(),
                Dimensions: 0,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: "invalid_request",
                ErrorMessage: "At least one ledger entry is required for embedding generation.");
        }

        if (request.ExpectedDimensions is <= 0)
        {
            return new LedgerSemanticEmbeddingResultDto(
                Succeeded: false,
                Vectors: Array.Empty<AiEmbeddingVector>(),
                Dimensions: 0,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: "invalid_request",
                ErrorMessage: "ExpectedDimensions must be positive when specified.");
        }

        if (!TryBuildRoutingPolicy(
                request.Options,
                string.Join('\n', request.Entries),
                currencyCode: null,
                out var policy,
                out var effectiveOptions,
                out var routeErrCode,
                out var routeErrMsg))
        {
            return new LedgerSemanticEmbeddingResultDto(
                Succeeded: false,
                Vectors: Array.Empty<AiEmbeddingVector>(),
                Dimensions: 0,
                ExecutedBackend: AiBackendKind.Unknown,
                ErrorCode: routeErrCode,
                ErrorMessage: routeErrMsg);
        }

        var targetBackend = policy!.AllowCloudEgress ? AiBackendKind.CloudProvider : AiBackendKind.LocalAvaCore;
        var sanitizedBuilder = ImmutableArray.CreateBuilder<string>(request.Entries.Count);
        AiSafetyDecision? aggregatedSafety = null;

        foreach (var entry in request.Entries)
        {
            if (!ValidateText(entry, "ledger entry", out var entryError))
            {
                return new LedgerSemanticEmbeddingResultDto(
                    Succeeded: false,
                    Vectors: Array.Empty<AiEmbeddingVector>(),
                    Dimensions: 0,
                    ExecutedBackend: AiBackendKind.Unknown,
                    ErrorCode: "invalid_request",
                    ErrorMessage: entryError);
            }

            var trimmed = entry.Trim();
            var guard = await CheckPayloadSafetyAsync(trimmed, policy.AllowCloudEgress, targetBackend, ct).ConfigureAwait(false);
            if (!guard.Allowed)
            {
                return new LedgerSemanticEmbeddingResultDto(
                    Succeeded: false,
                    Vectors: Array.Empty<AiEmbeddingVector>(),
                    Dimensions: 0,
                    ExecutedBackend: AiBackendKind.Unknown,
                    SafetyDecision: guard.Decision,
                    ErrorCode: guard.ErrorCode,
                    ErrorMessage: guard.ErrorMessage);
            }

            sanitizedBuilder.Add(guard.SanitizedContent);
            aggregatedSafety ??= guard.Decision;
        }

        await EnsureLanguageTrackConfiguredAsync(policy, ct).ConfigureAwait(false);

        var embRequest = new AiEmbeddingRequest(
            Inputs: sanitizedBuilder.ToImmutable(),
            Routing: policy,
            ExpectedDimensions: request.ExpectedDimensions,
            Normalize: request.Normalize,
            WorkspaceId: effectiveOptions.WorkspaceId);

        var response = await _unifiedClient.CreateEmbeddingsAsync(embRequest, ct).ConfigureAwait(false);
        return new LedgerSemanticEmbeddingResultDto(
            Succeeded: response.Succeeded,
            Vectors: response.Vectors.IsDefault ? Array.Empty<AiEmbeddingVector>() : response.Vectors,
            Dimensions: response.Dimensions,
            ExecutedBackend: response.ExecutedBackend,
            ModelProvenance: response.ModelProvenance,
            SafetyDecision: response.SafetyDecision ?? aggregatedSafety,
            ErrorCode: response.ErrorCode,
            ErrorMessage: response.ErrorMessage,
            LanguageTrack: policy.LanguageTrack);
    }

    public async Task<bool> ConfigureLanguageTrackAsync(
        AiLanguageTrack languageTrack,
        FinanceAiExecutionOptions? options = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(languageTrack) || languageTrack == AiLanguageTrack.Unspecified)
            throw new ArgumentOutOfRangeException(nameof(languageTrack), languageTrack, "LanguageTrack must be Global or Indic.");

        if (_configureLanguageTrackAsync is null)
            return false;

        var effective = (options ?? new FinanceAiExecutionOptions()) with { LanguageTrack = languageTrack };
        if (!TryBuildRoutingPolicy(effective, sampleText: null, currencyCode: null, out var policy, out _, out _, out _))
            return false;

        var configured = await _configureLanguageTrackAsync(policy!, ct).ConfigureAwait(false);
        if (configured)
            Volatile.Write(ref _configuredLanguageTrack, (int)languageTrack);
        return configured;
    }

    public Task<bool> UnloadLocalBrainAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Volatile.Write(ref _configuredLanguageTrack, -1);
        return _unloadLocalBrainAsync is null
            ? Task.FromResult(false)
            : _unloadLocalBrainAsync(ct);
    }

    /// <summary>
    /// Deterministically redacts Indian and global financial identifiers (PAN, IFSC, Aadhaar,
    /// IBAN, and labeled account numbers) in linear time prior to cloud egress.
    /// </summary>
    public static (string RedactedContent, ImmutableArray<AiPiiSpan> Spans) RedactFinancialPii(string text)
    {
        if (string.IsNullOrEmpty(text))
            return (text ?? string.Empty, ImmutableArray<AiPiiSpan>.Empty);

        var candidates = new List<(int Priority, AiPiiSpan Span)>();
        CollectPanSpans(text, candidates);
        CollectIfscSpans(text, candidates);
        CollectIbanSpans(text, candidates);
        CollectLabeledAccountSpans(text, candidates);
        CollectAadhaarSpans(text, candidates);

        if (candidates.Count == 0)
            return (text, ImmutableArray<AiPiiSpan>.Empty);

        candidates.Sort(static (a, b) =>
        {
            var cmp = a.Span.Start.CompareTo(b.Span.Start);
            if (cmp != 0)
                return cmp;
            cmp = b.Span.Length.CompareTo(a.Span.Length);
            return cmp != 0 ? cmp : a.Priority.CompareTo(b.Priority);
        });

        var merged = ImmutableArray.CreateBuilder<AiPiiSpan>(candidates.Count);
        var cursor = 0;
        foreach (var (_, candidate) in candidates)
        {
            if (candidate.Start < cursor)
                continue;

            merged.Add(candidate);
            cursor = candidate.Start + candidate.Length;
        }

        var spans = merged.ToImmutable();
        return (ApplyRedactions(text, spans), spans);
    }

    private async Task<ChatExecutionOutcome> ExecuteChatAsync(
        string systemPrompt,
        string userContent,
        FinanceAiExecutionOptions? options,
        string? sampleText,
        string? currencyCode,
        CancellationToken ct)
    {
        if (!TryBuildRoutingPolicy(options, sampleText, currencyCode, out var policy, out var effectiveOptions, out var routeErrCode, out var routeErrMsg))
        {
            return new ChatExecutionOutcome(
                Succeeded: false,
                Content: string.Empty,
                ExecutedBackend: AiBackendKind.Unknown,
                ModelProvenance: null,
                SafetyDecision: null,
                ErrorCode: routeErrCode,
                ErrorMessage: routeErrMsg,
                LanguageTrack: null);
        }

        var targetBackend = policy!.AllowCloudEgress ? AiBackendKind.CloudProvider : AiBackendKind.LocalAvaCore;
        var guard = await CheckPayloadSafetyAsync(userContent, policy.AllowCloudEgress, targetBackend, ct).ConfigureAwait(false);
        if (!guard.Allowed)
        {
            return new ChatExecutionOutcome(
                Succeeded: false,
                Content: string.Empty,
                ExecutedBackend: AiBackendKind.Unknown,
                ModelProvenance: null,
                SafetyDecision: guard.Decision,
                ErrorCode: guard.ErrorCode,
                ErrorMessage: guard.ErrorMessage,
                LanguageTrack: policy.LanguageTrack);
        }

        await EnsureLanguageTrackConfiguredAsync(policy, ct).ConfigureAwait(false);

        var chatRequest = new AiChatRequest(
            Messages:
            [
                new AiChatMessage(AiChatRole.System, systemPrompt),
                new AiChatMessage(AiChatRole.User, guard.SanitizedContent),
            ],
            Routing: policy,
            SessionId: effectiveOptions.SessionId,
            WorkspaceId: effectiveOptions.WorkspaceId,
            MaxOutputTokens: effectiveOptions.MaxOutputTokens);

        var result = await _unifiedClient.CompleteChatAsync(chatRequest, ct).ConfigureAwait(false);
        return new ChatExecutionOutcome(
            Succeeded: result.Succeeded,
            Content: result.Content,
            ExecutedBackend: result.ExecutedBackend,
            ModelProvenance: result.ModelProvenance,
            SafetyDecision: result.SafetyDecision ?? guard.Decision,
            ErrorCode: result.ErrorCode,
            ErrorMessage: result.ErrorMessage,
            LanguageTrack: policy.LanguageTrack);
    }

    private async Task EnsureLanguageTrackConfiguredAsync(AiRoutingPolicy policy, CancellationToken ct)
    {
        if (policy.AllowCloudEgress ||
            policy.LanguageTrack is not { } track ||
            _configureLanguageTrackAsync is null ||
            Volatile.Read(ref _configuredLanguageTrack) == (int)track)
        {
            return;
        }

        if (await _configureLanguageTrackAsync(policy, ct).ConfigureAwait(false))
            Volatile.Write(ref _configuredLanguageTrack, (int)track);
    }

    private async Task<PayloadSafetyOutcome> CheckPayloadSafetyAsync(
        string content,
        bool allowCloudEgress,
        AiBackendKind targetBackend,
        CancellationToken ct)
    {
        var inboundDecision = await _unifiedClient.EvaluateAsync(
            new AiSafetyCheckRequest(
                content,
                AiSafetyDirection.InboundPrompt,
                targetBackend,
                AllowRedaction: true),
            ct).ConfigureAwait(false);

        if (inboundDecision.Action == AiSafetyAction.Block)
        {
            return new PayloadSafetyOutcome(
                Allowed: false,
                SanitizedContent: string.Empty,
                Decision: inboundDecision,
                ErrorCode: inboundDecision.DiagnosticCode ?? "safety_blocked",
                ErrorMessage: inboundDecision.Reason ?? "Request blocked by System-1 safety guard.");
        }

        if (!allowCloudEgress)
            return new PayloadSafetyOutcome(true, content, inboundDecision, null, null);

        var cloudDecision = await EvaluateSafetyAsync(
            content,
            AiSafetyDirection.OutboundCloudPayload,
            AiBackendKind.CloudProvider,
            allowRedaction: true,
            ct).ConfigureAwait(false);

        if (cloudDecision.Action is AiSafetyAction.Block or AiSafetyAction.RouteLocalOnly)
        {
            return new PayloadSafetyOutcome(
                Allowed: false,
                SanitizedContent: string.Empty,
                Decision: cloudDecision,
                ErrorCode: cloudDecision.DiagnosticCode ?? "cloud_payload_blocked",
                ErrorMessage: cloudDecision.Reason ?? "Cloud payload blocked by System-1 and financial PII guard.");
        }

        var outboundText = cloudDecision.RedactedContent ?? content;
        return new PayloadSafetyOutcome(true, outboundText, cloudDecision, null, null);
    }

    private static bool TryBuildRoutingPolicy(
        FinanceAiExecutionOptions? options,
        string? sampleText,
        string? currencyCode,
        out AiRoutingPolicy? policy,
        out FinanceAiExecutionOptions effectiveOptions,
        out string? errorCode,
        out string? errorMessage)
    {
        policy = null;
        effectiveOptions = options ?? new FinanceAiExecutionOptions();
        errorCode = null;
        errorMessage = null;

        if (!Enum.IsDefined(effectiveOptions.PrivacyMode))
        {
            errorCode = "invalid_request";
            errorMessage = "FinanceAiPrivacyMode must be a defined enum value.";
            return false;
        }

        if (!TryResolveLanguageTrack(effectiveOptions, sampleText, currencyCode, out var languageTrack, out errorCode, out errorMessage))
            return false;

        if (effectiveOptions.MaxOutputTokens is <= 0)
        {
            errorCode = "invalid_request";
            errorMessage = "MaxOutputTokens must be positive when specified.";
            return false;
        }

        if (ContainsInvalidIdChars(effectiveOptions.ExplicitModelId) ||
            ContainsInvalidIdChars(effectiveOptions.ExplicitProviderId) ||
            ContainsInvalidIdChars(effectiveOptions.SessionId) ||
            ContainsInvalidIdChars(effectiveOptions.WorkspaceId))
        {
            errorCode = "invalid_request";
            errorMessage = "Model, provider, session, and workspace identifiers must not be empty or contain NUL characters.";
            return false;
        }

        var allowCloud = effectiveOptions.PrivacyMode == FinanceAiPrivacyMode.HybridWithPiiGuard;
        if (allowCloud && !effectiveOptions.ExplicitCloudOptIn)
        {
            errorCode = "cloud_opt_in_required";
            errorMessage = "Cloud AI escalation requires explicit user opt-in and remains disabled offline by default.";
            return false;
        }

        var hasExplicitTarget = !string.IsNullOrWhiteSpace(effectiveOptions.ExplicitModelId) ||
                                !string.IsNullOrWhiteSpace(effectiveOptions.ExplicitProviderId);

        policy = effectiveOptions.PrivacyMode switch
        {
            FinanceAiPrivacyMode.OfflineOnly => hasExplicitTarget
                ? new AiRoutingPolicy(
                    AiExecutionRoutingMode.ExplicitModel,
                    ExplicitProviderId: effectiveOptions.ExplicitProviderId,
                    ExplicitModelId: effectiveOptions.ExplicitModelId,
                    AllowCloudEgress: false,
                    RequireSystem1PiiGuard: true,
                    MaxOutputTokens: effectiveOptions.MaxOutputTokens)
                    {
                        LanguageTrack = languageTrack,
                    }
                : AiRoutingPolicy.OfflineOnlyDefault with { MaxOutputTokens = effectiveOptions.MaxOutputTokens, LanguageTrack = languageTrack },
            FinanceAiPrivacyMode.LocalFirst => hasExplicitTarget
                ? new AiRoutingPolicy(
                    AiExecutionRoutingMode.ExplicitModel,
                    ExplicitProviderId: effectiveOptions.ExplicitProviderId,
                    ExplicitModelId: effectiveOptions.ExplicitModelId,
                    AllowCloudEgress: false,
                    RequireSystem1PiiGuard: true,
                    MaxOutputTokens: effectiveOptions.MaxOutputTokens)
                    {
                        LanguageTrack = languageTrack,
                    }
                : AiRoutingPolicy.LocalFirstDefault with { MaxOutputTokens = effectiveOptions.MaxOutputTokens, LanguageTrack = languageTrack },
            FinanceAiPrivacyMode.HybridWithPiiGuard => hasExplicitTarget
                ? new AiRoutingPolicy(
                    AiExecutionRoutingMode.ExplicitModel,
                    ExplicitProviderId: effectiveOptions.ExplicitProviderId,
                    ExplicitModelId: effectiveOptions.ExplicitModelId,
                    AllowCloudEgress: true,
                    RequireSystem1PiiGuard: true,
                    MaxOutputTokens: effectiveOptions.MaxOutputTokens)
                    {
                        LanguageTrack = languageTrack,
                    }
                : AiRoutingPolicy.HybridWithPiiGuardDefault(allowCloudEgress: true) with { MaxOutputTokens = effectiveOptions.MaxOutputTokens, LanguageTrack = languageTrack },
            _ => AiRoutingPolicy.OfflineOnlyDefault with { LanguageTrack = languageTrack },
        };

        policy.Validate();
        return true;
    }

    /// <summary>
    /// Resolves the Stage 2 language track from an explicit option or deterministic Indic script/GST signals.
    /// </summary>
    public static AiLanguageTrack ResolveIndicOrGlobalTrack(string? text, string? currencyCode = null)
    {
        if (!string.IsNullOrWhiteSpace(currencyCode) &&
            string.Equals(currencyCode.Trim(), "INR", StringComparison.OrdinalIgnoreCase))
        {
            return AiLanguageTrack.Indic;
        }

        if (string.IsNullOrWhiteSpace(text))
            return AiLanguageTrack.Global;

        foreach (var ch in text)
        {
            if (ch == '\u20B9' || ch is >= '\u0900' and <= '\u0D7F')
                return AiLanguageTrack.Indic;
        }

        foreach (var keyword in IndicFinanceKeywords)
        {
            if (ContainsWholePhraseIgnoreCase(text, keyword))
                return AiLanguageTrack.Indic;
        }

        return AiLanguageTrack.Global;
    }

    private static bool TryResolveLanguageTrack(
        FinanceAiExecutionOptions options,
        string? sampleText,
        string? currencyCode,
        out AiLanguageTrack? resolvedTrack,
        out string? errorCode,
        out string? errorMessage)
    {
        errorCode = null;
        errorMessage = null;

        if (options.LanguageTrack is { } explicitTrack)
        {
            if (!Enum.IsDefined(explicitTrack) || explicitTrack == AiLanguageTrack.Unspecified)
            {
                resolvedTrack = null;
                errorCode = "invalid_request";
                errorMessage = "LanguageTrack must be a defined non-Unspecified value (Global or Indic).";
                return false;
            }

            resolvedTrack = explicitTrack;
            return true;
        }

        resolvedTrack = options.AutoDetectIndicLanguageTrack
            ? ResolveIndicOrGlobalTrack(sampleText, currencyCode)
            : null;
        return true;
    }

    private static bool ContainsInvalidIdChars(string? value)
        => value is not null && (string.IsNullOrWhiteSpace(value) || value.Contains('\0', StringComparison.Ordinal));

    private static bool ValidateText(string? value, string fieldName, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errorMessage = $"The {fieldName} must not be empty or whitespace.";
            return false;
        }

        if (value.Contains('\0', StringComparison.Ordinal))
        {
            errorMessage = $"The {fieldName} must not contain NUL characters.";
            return false;
        }

        if (value.Length > MaxInputTextLength)
        {
            errorMessage = $"The {fieldName} exceeds the {MaxInputTextLength} character limit.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private static AiSafetyDecision MergeFinancialSpans(
        AiSafetyDecision baseline,
        AiBackendKind targetBackend,
        bool allowRedaction,
        string originalContent,
        string redacted,
        ImmutableArray<AiPiiSpan> financialSpans)
    {
        if (targetBackend != AiBackendKind.CloudProvider)
        {
            return baseline with
            {
                Action = AiSafetyAction.Allow,
                RiskCategories = baseline.RiskCategories | AiSafetyRiskCategory.PiiExposure,
                AllowsCloudEgress = false,
                DiagnosticCode = baseline.DiagnosticCode == "clean" ? "financial_pii_kept_local" : baseline.DiagnosticCode,
                Reason = "Financial PII permitted for local-only execution.",
            };
        }

        if (!allowRedaction)
        {
            return new AiSafetyDecision(
                Action: AiSafetyAction.RouteLocalOnly,
                RiskCategories: baseline.RiskCategories | AiSafetyRiskCategory.PiiExposure,
                AllowsCloudEgress: false,
                RedactedContent: null,
                Spans: financialSpans,
                DiagnosticCode: "financial_pii_requires_local_routing",
                Reason: $"Detected {financialSpans.Length} financial PII span(s); cloud redaction disabled.");
        }

        var combinedSpans = baseline.Spans.IsDefaultOrEmpty
            ? financialSpans
            : baseline.Spans.AddRange(financialSpans);
        var diagnostic = baseline.Action == AiSafetyAction.RedactAndAllow
            ? baseline.DiagnosticCode
            : "financial_pii_redacted_for_cloud";

        return new AiSafetyDecision(
            Action: AiSafetyAction.RedactAndAllow,
            RiskCategories: baseline.RiskCategories | AiSafetyRiskCategory.PiiExposure,
            AllowsCloudEgress: true,
            RedactedContent: string.IsNullOrEmpty(redacted) ? originalContent : redacted,
            Spans: combinedSpans,
            DiagnosticCode: diagnostic,
            Reason: $"Redacted PII across {combinedSpans.Length} span(s) prior to cloud egress.");
    }

    private static string? ResolveSuggestedCategory(string content, IReadOnlyList<string>? candidates)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        if (candidates is { Count: > 0 })
        {
            foreach (var candidate in candidates
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .OrderByDescending(c => c.Trim().Length))
            {
                var trimmed = candidate.Trim();
                if (ContainsWholePhraseIgnoreCase(content, trimmed))
                    return trimmed;
            }
        }

        return null;
    }

    private static bool ContainsWholePhraseIgnoreCase(string text, string phrase)
    {
        var searchFrom = 0;
        while (searchFrom < text.Length)
        {
            var idx = text.IndexOf(phrase, searchFrom, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return false;

            var leftOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            var end = idx + phrase.Length;
            var rightOk = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (leftOk && rightOk)
                return true;

            searchFrom = idx + 1;
        }

        return false;
    }

    private static void CollectPanSpans(string text, List<(int Priority, AiPiiSpan Span)> output)
    {
        for (var i = 0; i <= text.Length - 10; i++)
        {
            if (i > 0 && char.IsAsciiLetterOrDigit(text[i - 1]))
                continue;
            if (i + 10 < text.Length && char.IsAsciiLetterOrDigit(text[i + 10]))
                continue;

            if (char.IsAsciiLetterUpper(text[i]) &&
                char.IsAsciiLetterUpper(text[i + 1]) &&
                char.IsAsciiLetterUpper(text[i + 2]) &&
                char.IsAsciiLetterUpper(text[i + 3]) &&
                char.IsAsciiLetterUpper(text[i + 4]) &&
                char.IsAsciiDigit(text[i + 5]) &&
                char.IsAsciiDigit(text[i + 6]) &&
                char.IsAsciiDigit(text[i + 7]) &&
                char.IsAsciiDigit(text[i + 8]) &&
                char.IsAsciiLetterUpper(text[i + 9]))
            {
                output.Add((0, new AiPiiSpan("FinancialPAN", i, 10, "[REDACTED_PAN]")));
                i += 9;
            }
        }
    }

    private static void CollectIfscSpans(string text, List<(int Priority, AiPiiSpan Span)> output)
    {
        for (var i = 0; i <= text.Length - 11; i++)
        {
            if (i > 0 && char.IsAsciiLetterOrDigit(text[i - 1]))
                continue;
            if (i + 11 < text.Length && char.IsAsciiLetterOrDigit(text[i + 11]))
                continue;

            if (char.IsAsciiLetterUpper(text[i]) &&
                char.IsAsciiLetterUpper(text[i + 1]) &&
                char.IsAsciiLetterUpper(text[i + 2]) &&
                char.IsAsciiLetterUpper(text[i + 3]) &&
                text[i + 4] == '0' &&
                IsAsciiUpperOrDigit(text[i + 5]) &&
                IsAsciiUpperOrDigit(text[i + 6]) &&
                IsAsciiUpperOrDigit(text[i + 7]) &&
                IsAsciiUpperOrDigit(text[i + 8]) &&
                IsAsciiUpperOrDigit(text[i + 9]) &&
                IsAsciiUpperOrDigit(text[i + 10]))
            {
                output.Add((0, new AiPiiSpan("FinancialIFSC", i, 11, "[REDACTED_IFSC]")));
                i += 10;
            }
        }
    }

    private static void CollectIbanSpans(string text, List<(int Priority, AiPiiSpan Span)> output)
    {
        var i = 0;
        while (i <= text.Length - 15)
        {
            if (i > 0 && char.IsAsciiLetterOrDigit(text[i - 1]))
            {
                i++;
                continue;
            }

            if (char.IsAsciiLetterUpper(text[i]) &&
                char.IsAsciiLetterUpper(text[i + 1]) &&
                char.IsAsciiDigit(text[i + 2]) &&
                char.IsAsciiDigit(text[i + 3]))
            {
                var end = i + 4;
                while (end < text.Length && IsAsciiUpperOrDigit(text[end]) && end - i < 34)
                    end++;

                var len = end - i;
                var boundedRight = end == text.Length || !char.IsAsciiLetterOrDigit(text[end]);
                if (len is >= 15 and <= 34 && boundedRight)
                {
                    output.Add((0, new AiPiiSpan("FinancialIBAN", i, len, "[REDACTED_IBAN]")));
                    i = end;
                    continue;
                }
            }

            i++;
        }
    }

    private static void CollectAadhaarSpans(string text, List<(int Priority, AiPiiSpan Span)> output)
    {
        for (var i = 0; i <= text.Length - 12; i++)
        {
            if (i > 0 && char.IsAsciiDigit(text[i - 1]))
                continue;
            if (!char.IsAsciiDigit(text[i]))
                continue;

            // Formatted: 4-4-4 or 4 4 4
            if (i <= text.Length - 14)
            {
                var sep = text[i + 4];
                if (sep is ' ' or '-' &&
                    text[i + 9] == sep &&
                    AllAsciiDigits(text, i, 4) &&
                    AllAsciiDigits(text, i + 5, 4) &&
                    AllAsciiDigits(text, i + 10, 4) &&
                    (i + 14 == text.Length || !char.IsAsciiDigit(text[i + 14])))
                {
                    output.Add((1, new AiPiiSpan("FinancialAadhaar", i, 14, "[REDACTED_AADHAAR]")));
                    i += 13;
                    continue;
                }
            }

            // Contiguous 12 digits bounded by non-digits
            if (AllAsciiDigits(text, i, 12) &&
                (i + 12 == text.Length || !char.IsAsciiDigit(text[i + 12])))
            {
                output.Add((1, new AiPiiSpan("FinancialAadhaar", i, 12, "[REDACTED_AADHAAR]")));
                i += 11;
            }
        }
    }

    private static void CollectLabeledAccountSpans(string text, List<(int Priority, AiPiiSpan Span)> output)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (i > 0 && char.IsAsciiLetterOrDigit(text[i - 1]))
                continue;

            string? matchedKw = null;
            foreach (var kw in AccountKeywords)
            {
                if (text.Length - i >= kw.Length &&
                    string.Compare(text, i, kw, 0, kw.Length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    var afterKw = i + kw.Length;
                    if (afterKw == text.Length || !char.IsAsciiLetter(text[afterKw]))
                    {
                        matchedKw = kw;
                        break;
                    }
                }
            }

            if (matchedKw is null)
                continue;

            var pos = i + matchedKw.Length;
            while (pos < text.Length && pos - (i + matchedKw.Length) <= 16)
            {
                var c = text[pos];
                if (char.IsAsciiDigit(c))
                    break;
                if (c is ' ' or '\t' or ':' or '#' or '.' or '-')
                {
                    pos++;
                    continue;
                }
                if (pos + 2 <= text.Length && string.Compare(text, pos, "no", 0, 2, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    pos += 2;
                    continue;
                }
                if (pos + 6 <= text.Length && string.Compare(text, pos, "number", 0, 6, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    pos += 6;
                    continue;
                }
                pos = -1;
                break;
            }

            if (pos < 0 || pos >= text.Length || !char.IsAsciiDigit(text[pos]))
                continue;

            var numStart = pos;
            var digitCount = 0;
            var lastWasSep = false;
            while (pos < text.Length)
            {
                var c = text[pos];
                if (char.IsAsciiDigit(c))
                {
                    digitCount++;
                    lastWasSep = false;
                    pos++;
                }
                else if ((c == '-' || c == ' ') && !lastWasSep && pos + 1 < text.Length && char.IsAsciiDigit(text[pos + 1]))
                {
                    lastWasSep = true;
                    pos++;
                }
                else
                {
                    break;
                }
            }

            if (digitCount is >= 6 and <= 18 && (pos == text.Length || !char.IsAsciiDigit(text[pos])))
            {
                output.Add((0, new AiPiiSpan("FinancialAccount", numStart, pos - numStart, "[REDACTED_ACCOUNT]")));
                i = pos - 1;
            }
        }
    }

    private static bool AllAsciiDigits(string text, int start, int length)
    {
        for (var j = 0; j < length; j++)
        {
            if (!char.IsAsciiDigit(text[start + j]))
                return false;
        }
        return true;
    }

    private static bool IsAsciiUpperOrDigit(char c) =>
        char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c);

    private static string ApplyRedactions(string text, ImmutableArray<AiPiiSpan> spans)
    {
        var sb = new StringBuilder(text.Length);
        var pos = 0;
        foreach (var span in spans)
        {
            if (span.Start > pos)
                sb.Append(text, pos, span.Start - pos);
            sb.Append(span.ReplacementToken);
            pos = span.Start + span.Length;
        }

        if (pos < text.Length)
            sb.Append(text, pos, text.Length - pos);

        return sb.ToString();
    }

    private readonly record struct PayloadSafetyOutcome(
        bool Allowed,
        string SanitizedContent,
        AiSafetyDecision Decision,
        string? ErrorCode,
        string? ErrorMessage);

    private readonly record struct ChatExecutionOutcome(
        bool Succeeded,
        string Content,
        AiBackendKind ExecutedBackend,
        ProviderModelProvenance? ModelProvenance,
        AiSafetyDecision? SafetyDecision,
        string? ErrorCode,
        string? ErrorMessage,
        AiLanguageTrack? LanguageTrack);
}
