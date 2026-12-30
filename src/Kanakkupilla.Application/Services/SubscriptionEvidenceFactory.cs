using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

internal static class SubscriptionEvidenceFactory
{
    public const int MaximumNoteLength = 300;

    public static SubscriptionPriceChange CreateInitialPrice(
        Subscription subscription,
        DateOnly effectiveDate,
        DateTime recordedAtUtc)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = subscription.UserId,
            SubscriptionId = subscription.Id,
            NewAmount = subscription.Amount,
            NewCurrency = subscription.Currency,
            EffectiveDate = effectiveDate,
            Reason = "Initial recorded subscription price.",
            IsInitial = true,
            RecordedAtUtc = recordedAtUtc,
        };

    public static SubscriptionPriceChange CreatePriceChange(
        Subscription subscription,
        decimal previousAmount,
        Currency previousCurrency,
        DateOnly effectiveDate,
        string? reason,
        DateTime recordedAtUtc)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = subscription.UserId,
            SubscriptionId = subscription.Id,
            PreviousAmount = previousAmount,
            PreviousCurrency = previousCurrency,
            NewAmount = subscription.Amount,
            NewCurrency = subscription.Currency,
            EffectiveDate = effectiveDate,
            Reason = NormalizeNote(reason, "Subscription price updated."),
            RecordedAtUtc = recordedAtUtc,
        };

    public static SubscriptionLifecycleEvent CreateLifecycleEvent(
        Subscription subscription,
        SubscriptionLifecycleEventType eventType,
        DateOnly effectiveDate,
        string? note,
        DateTime recordedAtUtc)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = subscription.UserId,
            SubscriptionId = subscription.Id,
            EventType = eventType,
            EffectiveDate = effectiveDate,
            Note = NormalizeNote(note, DefaultNote(eventType)),
            RecordedAtUtc = recordedAtUtc,
        };

    public static string NormalizeNote(string? value, string fallback)
    {
        var result = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        if (result.Length > MaximumNoteLength)
            throw new ArgumentOutOfRangeException(nameof(value), $"Notes cannot exceed {MaximumNoteLength} characters.");
        return result;
    }

    public static DateTime NextRecordedAt(DateTime candidateUtc, IEnumerable<DateTime> existingTimestamps)
    {
        var latest = existingTimestamps.DefaultIfEmpty(DateTime.MinValue).Max();
        return latest < candidateUtc
            ? candidateUtc
            : latest.AddTicks(1);
    }

    private static string DefaultNote(SubscriptionLifecycleEventType eventType) => eventType switch
    {
        SubscriptionLifecycleEventType.Created => "Subscription created.",
        SubscriptionLifecycleEventType.TrialConfigured => "Trial period configured.",
        SubscriptionLifecycleEventType.TrialRemoved => "Trial period removed.",
        SubscriptionLifecycleEventType.CancellationScheduled => "Subscription cancellation recorded.",
        SubscriptionLifecycleEventType.CancellationReversed => "Subscription cancellation reversed.",
        _ => "Subscription lifecycle updated.",
    };
}
