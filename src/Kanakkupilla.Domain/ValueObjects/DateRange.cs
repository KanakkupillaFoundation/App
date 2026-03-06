namespace Kanakkupilla.Domain.ValueObjects;

/// <summary>
/// Immutable value object representing an inclusive date range [Start, End].
/// Used for budget periods, goal timelines, and report date filters.
/// </summary>
public readonly record struct DateRange
{
    /// <summary>Start date (inclusive).</summary>
    public DateOnly Start { get; }

    /// <summary>End date (inclusive).</summary>
    public DateOnly End { get; }

    public DateRange(DateOnly start, DateOnly end)
    {
        if (end < start)
            throw new ArgumentException(
                $"End date ({end}) cannot be before start date ({start}).", nameof(end));

        Start = start;
        End = end;
    }

    /// <summary>Number of days in the range (inclusive).</summary>
    public int TotalDays => End.DayNumber - Start.DayNumber + 1;

    /// <summary>True if <paramref name="date"/> falls within [Start, End].</summary>
    public bool Contains(DateOnly date) => date >= Start && date <= End;

    /// <summary>True if this range overlaps with <paramref name="other"/>.</summary>
    public bool Overlaps(DateRange other) => Start <= other.End && other.Start <= End;

    /// <summary>Creates a DateRange for the given month (1st to last day).</summary>
    public static DateRange ForMonth(int year, int month)
    {
        var start = new DateOnly(year, month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        return new DateRange(start, end);
    }

    /// <summary>Creates a DateRange for the given calendar year.</summary>
    public static DateRange ForYear(int year)
        => new(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));

    /// <summary>
    /// Creates a DateRange for the Indian financial year (April 1 to March 31).
    /// E.g., FY 2025 = April 1, 2025 → March 31, 2026.
    /// </summary>
    public static DateRange ForFinancialYear(int startYear)
        => new(new DateOnly(startYear, 4, 1), new DateOnly(startYear + 1, 3, 31));

    public override string ToString() => $"{Start:yyyy-MM-dd} → {End:yyyy-MM-dd}";
}

