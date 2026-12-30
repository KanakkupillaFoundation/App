using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record StatementReviewQueueDto(
    int PendingCount,
    IReadOnlyList<StatementReviewItemDto> Items,
    IReadOnlyList<StatementReviewDecisionDto> RecentDecisions,
    IReadOnlyList<MerchantAliasDto> Aliases);

public sealed record StatementReviewItemDto(
    Guid StatementImportRowId,
    Guid TransactionId,
    string AccountName,
    DateOnly TransactionDate,
    TransactionType TransactionType,
    decimal Amount,
    Currency Currency,
    string SourceReference,
    string? SourceText,
    string CurrentCategory,
    string CurrentCategoryDisplayName,
    IReadOnlyList<string> CurrentLabels,
    Guid? SuggestedAliasId,
    string? SuggestedAliasText,
    string? SuggestedCategory,
    string? SuggestedCategoryDisplayName,
    IReadOnlyList<string> SuggestedLabels,
    string MatchReason,
    bool IsAmbiguous)
{
    public bool IsReviewEligible { get; init; } = true;
    public string? UnavailableReason { get; init; }
    public bool HasSuggestion => IsReviewEligible && SuggestedAliasId.HasValue && !IsAmbiguous;
}

public sealed record StatementReviewApplyRequest(
    Guid StatementImportRowId,
    string Category,
    IReadOnlyList<string> Labels,
    bool SaveAlias,
    string? AliasText);

public sealed record StatementReviewDecisionDto(
    Guid Id,
    Guid StatementImportRowId,
    Guid TransactionId,
    StatementReviewAction Action,
    string SourceReference,
    string? SourceText,
    string PreviousCategory,
    IReadOnlyList<string> PreviousLabels,
    string SelectedCategory,
    IReadOnlyList<string> SelectedLabels,
    string MatchReason,
    DateTime RecordedAtUtc,
    bool CanUndo)
{
    public TransactionType TransactionType { get; init; } = TransactionType.Expense;
}

public sealed record MerchantAliasDto(
    Guid Id,
    TransactionType TransactionType,
    string AliasText,
    string Category,
    string CategoryDisplayName,
    IReadOnlyList<string> Labels,
    bool IsActive,
    DateTime UpdatedAtUtc);
