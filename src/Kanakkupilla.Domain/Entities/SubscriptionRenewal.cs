using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable local evidence that one subscription renewal was confirmed and posted to the ledger.
/// </summary>
public sealed class SubscriptionRenewal
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid SubscriptionId { get; set; }
    public Guid TransactionId { get; set; }
    public DateOnly OccurrenceDate { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Subscription Subscription { get; set; } = null!;
    public Transaction Transaction { get; set; } = null!;
}
