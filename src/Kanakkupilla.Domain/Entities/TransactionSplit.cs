namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// An immutable category allocation within one recorded expense transaction.
/// Account movement remains represented by the parent transaction's ledger posting.
/// </summary>
public sealed class TransactionSplit
{
    public Guid Id { get; set; }
    public Guid TransactionId { get; set; }
    public string Category { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Transaction Transaction { get; set; } = null!;
}
