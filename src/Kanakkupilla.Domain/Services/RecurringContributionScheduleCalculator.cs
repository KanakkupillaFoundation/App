namespace Kanakkupilla.Domain.Services;

/// <summary>Finds the first unrecorded occurrence without moving the schedule anchor.</summary>
public static class RecurringContributionScheduleCalculator
{
    private const int MaximumOccurrences = 12_000;

    public static DateOnly? GetNextOutstanding(
        DateOnly anchor,
        int everyNMonths,
        DateOnly? endDate,
        IReadOnlySet<DateOnly> recordedOccurrences)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(everyNMonths);
        ArgumentNullException.ThrowIfNull(recordedOccurrences);

        var candidate = anchor;
        for (var scan = 0; scan < MaximumOccurrences; scan++)
        {
            if (endDate.HasValue && candidate > endDate.Value)
                return null;
            if (!recordedOccurrences.Contains(candidate))
                return candidate;
            if (candidate == DateOnly.MaxValue)
                return null;

            var next = RecurrenceCalculator.GetNextOccurrence(
                anchor,
                candidate.AddDays(1),
                Domain.Enums.Frequency.Monthly,
                everyNMonths,
                anchor.Day,
                endDate);
            if (!next.HasValue)
                return null;
            candidate = next.Value;
        }

        throw new InvalidOperationException("The recurring contribution scan exceeded its safety limit.");
    }
}
