namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Recurrence frequency for recurring transactions and budgets.
/// </summary>
public enum Frequency
{
    /// <summary>No recurrence — one-time transaction.</summary>
    OneTime = 0,

    /// <summary>Repeats every day.</summary>
    Daily = 1,

    /// <summary>Repeats every week.</summary>
    Weekly = 2,

    /// <summary>Repeats every two weeks (fortnightly).</summary>
    Biweekly = 3,

    /// <summary>Repeats every month.</summary>
    Monthly = 4,

    /// <summary>Repeats every three months (quarterly).</summary>
    Quarterly = 5,

    /// <summary>Repeats every six months (half-yearly).</summary>
    HalfYearly = 6,

    /// <summary>Repeats every year.</summary>
    Yearly = 7,
}

