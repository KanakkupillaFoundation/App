using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable evidence of the initial subscription price or a later price change.
/// </summary>
public sealed class SubscriptionPriceChange
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid SubscriptionId { get; set; }
    public decimal? PreviousAmount { get; set; }
    public Currency? PreviousCurrency { get; set; }
    public decimal NewAmount { get; set; }
    public Currency NewCurrency { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool IsInitial { get; set; }
    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Subscription Subscription { get; set; } = null!;
}
