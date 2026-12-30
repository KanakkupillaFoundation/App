using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Append-only evidence of one explicit statement-review action.
/// Financial changes point to the canonical correction transaction created by that action.
/// </summary>
public sealed class StatementReviewDecision
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid StatementImportRowId { get; set; }
    public Guid TransactionId { get; set; }
    public StatementReviewAction Action { get; set; }
    public Guid? MerchantAliasId { get; set; }
    public Guid? ReversesDecisionId { get; set; }
    public string PreviousCategory { get; set; } = string.Empty;
    public string PreviousLabels { get; set; } = string.Empty;
    public string SelectedCategory { get; set; } = string.Empty;
    public string SelectedLabels { get; set; } = string.Empty;
    public string MatchReason { get; set; } = string.Empty;
    public DateTime RecordedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public StatementImportRow StatementImportRow { get; set; } = null!;
    public Transaction Transaction { get; set; } = null!;
    public MerchantAlias? MerchantAlias { get; set; }
    public StatementReviewDecision? ReversesDecision { get; set; }
    public StatementReviewDecision? ReversedByDecision { get; set; }
}
