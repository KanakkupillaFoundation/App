using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A user-created, local-only phrase that maps a statement description to one prior confirmed
/// category and label choice.
/// </summary>
public sealed class MerchantAlias
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public TransactionType TransactionType { get; set; }
    public string AliasText { get; set; } = string.Empty;
    public string NormalizedAlias { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Labels { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public ICollection<StatementReviewDecision> ReviewDecisions { get; set; } =
        new List<StatementReviewDecision>();
}
