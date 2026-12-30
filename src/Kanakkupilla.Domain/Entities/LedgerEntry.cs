using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// An account movement posted by a user-facing transaction aggregate.
/// Transfers have one debit and one equal credit entry linked by TransactionId.
/// </summary>
public sealed class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid TransactionId { get; set; }
    public Guid AccountId { get; set; }
    public LedgerDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Transaction Transaction { get; set; } = null!;
    public Account Account { get; set; } = null!;
}
