using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable source snapshot and resolution for one row in a statement import.
/// </summary>
public sealed class StatementImportRow
{
    public Guid Id { get; set; }
    public Guid StatementImportId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TransactionId { get; set; }
    public int RowNumber { get; set; }
    public string SourceReference { get; set; } = string.Empty;
    public string ReferenceKey { get; set; } = string.Empty;
    public string DeduplicationKey { get; set; } = string.Empty;
    public DateOnly TransactionDate { get; set; }
    public TransactionType TransactionType { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public string Category { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string Tags { get; set; } = string.Empty;
    public decimal? RunningBalance { get; set; }
    public StatementImportRowResolution Resolution { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public StatementImport StatementImport { get; set; } = null!;
    public Account Account { get; set; } = null!;
    public Transaction Transaction { get; set; } = null!;
    public ICollection<StatementReviewDecision> ReviewDecisions { get; set; } =
        new List<StatementReviewDecision>();
}
