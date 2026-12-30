using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable evidence of a user-visible subscription lifecycle decision.
/// </summary>
public sealed class SubscriptionLifecycleEvent
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid SubscriptionId { get; set; }
    public SubscriptionLifecycleEventType EventType { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string Note { get; set; } = string.Empty;
    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Subscription Subscription { get; set; } = null!;
}
