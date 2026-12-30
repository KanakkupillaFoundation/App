using Innvt.Framework.Calendar.Core;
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
    /// Returns the first scheduled occurrence on or after <paramref name="onOrAfter"/>,
    /// preserving the original cadence anchor instead of drifting to the query date.
    /// </summary>
    public static DateOnly? GetNextOccurrence(
        DateOnly anchor,
        DateOnly onOrAfter,
        Frequency frequency,
        int? everyNMonths = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null)
    {
        if (!Enum.IsDefined(frequency))
            throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unknown frequency");
        if (dayOfMonth is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(dayOfMonth), "Day must be between 1 and 31.");

        DateOnly candidate;
        if (frequency == Frequency.OneTime)
        {
            candidate = anchor;
        }
        else
        {
            var cadence = CreateCadence(frequency, everyNMonths);
            var intervals = CalendarCivilRecurrence.EstimatePeriodIndex(anchor, onOrAfter, cadence);
            var occurrenceDay = dayOfMonth ?? anchor.Day;
            if (TryFinancialCandidate(anchor, cadence, intervals, occurrenceDay) is not { } first)
                return null;
            candidate = first;
            if (candidate < anchor || candidate < onOrAfter)
            {
                if (TryFinancialCandidate(anchor, cadence, intervals + 1, occurrenceDay) is not { } next)
                    return null;
                candidate = next;
            }
        }

        return candidate < onOrAfter || (endDate is not null && candidate > endDate)
            ? null
            : candidate;
    }

    /// <summary>
    /// Returns the first scheduled occurrence that is not present in the supplied skip set.
    /// </summary>
    public static DateOnly? GetNextUnskippedOccurrence(
        DateOnly anchor,
        DateOnly onOrAfter,
        Frequency frequency,
        IReadOnlySet<DateOnly> skippedOccurrences,
        int? everyNMonths = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null)
    {
        ArgumentNullException.ThrowIfNull(skippedOccurrences);
        var candidate = GetNextOccurrence(
            anchor,
            onOrAfter,
            frequency,
            everyNMonths,
            dayOfMonth,
            endDate);
        while (candidate is { } date && skippedOccurrences.Contains(date))
        {
            if (date == DateOnly.MaxValue)
                return null;
            candidate = GetNextOccurrence(
                anchor,
                date.AddDays(1),
                frequency,
                everyNMonths,
                dayOfMonth,
                endDate);
        }

        return candidate;
    }

    /// <summary>
    /// Returns the earliest occurrence that has neither been recorded nor explicitly skipped.
    /// </summary>
    public static DateOnly? GetNextOutstandingOccurrence(
        DateOnly anchor,
        Frequency frequency,
        IReadOnlySet<DateOnly> resolvedOccurrences,
        int? everyNMonths = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null)
    {
        ArgumentNullException.ThrowIfNull(resolvedOccurrences);
        var candidate = GetNextOccurrence(
            anchor,
            anchor,
            frequency,
            everyNMonths,
            dayOfMonth,
            endDate);
        while (candidate is { } date && resolvedOccurrences.Contains(date))
        {
            if (date == DateOnly.MaxValue)
                return null;
            candidate = GetNextOccurrence(
                anchor,
                date.AddDays(1),
                frequency,
                everyNMonths,
                dayOfMonth,
                endDate);
        }

        return candidate;
    }

    /// <summary>
    /// Calculates all occurrence dates between <paramref name="from"/> and <paramref name="to"/>
    /// (inclusive) that have not yet been generated.
    /// </summary>
    public static IReadOnlyList<DateOnly> GetPendingOccurrences(
        RecurringTransaction rule, DateOnly from, DateOnly to)
    {
        var results = new List<DateOnly>();
        if (rule.LastGeneratedDate == DateOnly.MaxValue)
        {
            // Retain original rule validation before returning an exhausted sequence.
            _ = GetNextOccurrence(rule.StartDate, DateOnly.MaxValue, rule.Frequency,
                dayOfMonth: rule.DayOfMonth, endDate: rule.EndDate);
            return results;
        }
        var earliest = rule.LastGeneratedDate?.AddDays(1) ?? rule.StartDate;
        var searchFrom = earliest > from ? earliest : from;
        var current = GetNextOccurrence(
            rule.StartDate,
            searchFrom,
            rule.Frequency,
            dayOfMonth: rule.DayOfMonth,
            endDate: rule.EndDate);

        // Respect rule end date
        var effectiveEnd = rule.EndDate.HasValue && rule.EndDate.Value < to
            ? rule.EndDate.Value
            : to;

        while (current is not null && current.Value <= effectiveEnd)
        {
            results.Add(current.Value);
            // OneTime's public MaxValue sentinel is not another scheduled row.
            if (rule.Frequency == Frequency.OneTime)
                break;

            var cadence = CreateCadence(rule.Frequency, null);
            var next = TryFinancialCandidate(current.Value, cadence, 1,
                rule.DayOfMonth ?? current.Value.Day);
            if (next is null || next.Value <= results[^1])
                break; // Exhaustion is normal for this bounded optional sequence.

            current = next;
        }

        return results;
    }

    /// <summary>
    /// Calculates the next occurrence date after <paramref name="current"/>.
    /// </summary>
    public static DateOnly GetNextDate(DateOnly current, Frequency frequency, int? dayOfMonth = null)
    {
        if (frequency == Frequency.OneTime)
            return DateOnly.MaxValue;

        // This caller intentionally steps from current, including its clamped day.
        // Anchored queries above continue to use their original immutable anchor.
        var cadence = CreateCadence(frequency, null);
        var occurrenceDay = dayOfMonth is > 0 and <= 31 ? dayOfMonth.Value : current.Day;
        return FinancialCandidate(current, cadence, 1, occurrenceDay);
    }

    private static CalendarRecurrenceCadence CreateCadence(Frequency frequency, int? everyNMonths)
        => frequency switch
        {
            Frequency.Daily => new(CalendarRecurrenceFrequency.Day, 1),
            Frequency.Weekly => new(CalendarRecurrenceFrequency.Week, 1),
            Frequency.Biweekly => new(CalendarRecurrenceFrequency.Week, 2),
            Frequency.Monthly or Frequency.Quarterly or Frequency.HalfYearly or Frequency.Yearly
                => new(CalendarRecurrenceFrequency.Month, ResolveMonthInterval(frequency, everyNMonths)),
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unknown frequency"),
        };

    private static DateOnly FinancialCandidate(DateOnly anchor, CalendarRecurrenceCadence cadence,
        int periodIndex, int occurrenceDay)
        => CalendarCivilRecurrence.AnchorCandidate(anchor, cadence, periodIndex, occurrenceDay,
            CalendarInvalidDayPolicy.Clamp)
            ?? throw new InvalidOperationException("The financial recurrence did not produce its clamped date.");

    private static DateOnly? TryFinancialCandidate(DateOnly anchor, CalendarRecurrenceCadence cadence,
        int periodIndex, int occurrenceDay)
    {
        // Callers have validated cadence/day/index. Only the shared period-domain
        // bound is optional exhaustion; all other invalid arguments still escape.
        try
        {
            return FinancialCandidate(anchor, cadence, periodIndex, occurrenceDay);
        }
        catch (ArgumentOutOfRangeException exception) when (exception.ParamName == nameof(periodIndex))
        {
            return null;
        }
    }

    private static int ResolveMonthInterval(Frequency frequency, int? everyNMonths)
    {
        if (everyNMonths is <= 0)
            throw new ArgumentOutOfRangeException(nameof(everyNMonths), "Month interval must be greater than zero.");

        return everyNMonths ?? frequency switch
        {
            Frequency.Monthly => 1,
            Frequency.Quarterly => 3,
            Frequency.HalfYearly => 6,
            Frequency.Yearly => 12,
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Frequency is not month based."),
        };
    }

}
