using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A recurring subscription or membership with a known renewal cadence.
/// </summary>
public sealed class Subscription
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? DebitAccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "subscription";
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public Frequency BillingFrequency { get; set; } = Frequency.Monthly;
    public int EveryNMonths { get; set; } = 1;
    public DateOnly NextBillingDate { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public DateOnly? TrialEndDate { get; set; }
    public bool IsEssential { get; set; }
    public bool IsAutoRenewing { get; set; } = true;
    public DateOnly? CancellationEffectiveDate { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CancellationRequestedAtUtc { get; set; }
    public bool? WasActiveBeforeCancellation { get; set; }
    public bool? WasAutoRenewingBeforeCancellation { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public Account? DebitAccount { get; set; }
    public ICollection<RecurringOccurrenceSkip> SkippedOccurrences { get; set; } = new List<RecurringOccurrenceSkip>();
    public ICollection<SubscriptionPriceChange> PriceHistory { get; set; } = new List<SubscriptionPriceChange>();
    public ICollection<SubscriptionLifecycleEvent> LifecycleEvents { get; set; } = new List<SubscriptionLifecycleEvent>();
    public ICollection<SubscriptionRenewal> Renewals { get; set; } = new List<SubscriptionRenewal>();
}
