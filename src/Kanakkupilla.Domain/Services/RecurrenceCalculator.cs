using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

/// <summary>
/// Pure domain service for calculating next occurrence dates from recurring transaction rules.
/// No infrastructure dependencies — operates only on domain types.
/// </summary>
public static class RecurrenceCalculator
{
    /// <summary>
    /// Calculates all occurrence dates between <paramref name="from"/> and <paramref name="to"/>
    /// (inclusive) that have not yet been generated.
    /// </summary>
    public static IReadOnlyList<DateOnly> GetPendingOccurrences(
        RecurringTransaction rule, DateOnly from, DateOnly to)
    {
        var results = new List<DateOnly>();
        var current = rule.LastGeneratedDate?.AddDays(1) ?? rule.StartDate;

        // Clamp to requested window
        if (current < from) current = from;

        // Respect rule end date
        var effectiveEnd = rule.EndDate.HasValue && rule.EndDate.Value < to
            ? rule.EndDate.Value
            : to;

        while (current <= effectiveEnd)
        {
            results.Add(current);
            current = GetNextDate(current, rule.Frequency, rule.DayOfMonth);

            if (current <= results[^1])
                break; // Safety: prevent infinite loop on bad frequency
        }

        return results;
    }

    /// <summary>
    /// Calculates the next occurrence date after <paramref name="current"/>.
    /// </summary>
    public static DateOnly GetNextDate(DateOnly current, Frequency frequency, int? dayOfMonth = null)
    {
        return frequency switch
        {
            Frequency.Daily => current.AddDays(1),
            Frequency.Weekly => current.AddDays(7),
            Frequency.Biweekly => current.AddDays(14),
            Frequency.Monthly => AddMonthWithDay(current, 1, dayOfMonth),
            Frequency.Quarterly => AddMonthWithDay(current, 3, dayOfMonth),
            Frequency.HalfYearly => AddMonthWithDay(current, 6, dayOfMonth),
            Frequency.Yearly => AddMonthWithDay(current, 12, dayOfMonth),
            Frequency.OneTime => DateOnly.MaxValue, // no next date
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unknown frequency"),
        };
    }

    /// <summary>
    /// Adds <paramref name="months"/> to <paramref name="current"/>,
    /// snapping to <paramref name="dayOfMonth"/> if provided (capped at month length).
    /// </summary>
    private static DateOnly AddMonthWithDay(DateOnly current, int months, int? dayOfMonth)
    {
        var next = current.AddMonths(months);

        if (dayOfMonth is > 0 and <= 28)
        {
            var maxDay = DateTime.DaysInMonth(next.Year, next.Month);
            var day = Math.Min(dayOfMonth.Value, maxDay);
            next = new DateOnly(next.Year, next.Month, day);
        }

        return next;
    }
}

