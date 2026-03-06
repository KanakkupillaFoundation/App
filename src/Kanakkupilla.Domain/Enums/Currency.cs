namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Supported currencies. INR is the primary currency.
/// Additional currencies allow tracking foreign income/expenses
/// (e.g., NRI remittances, foreign travel).
/// ISO 4217 codes used as member names.
/// </summary>
public enum Currency
{
    /// <summary>Indian Rupee (₹) — primary currency.</summary>
    INR = 0,

    /// <summary>United States Dollar ($).</summary>
    USD = 1,

    /// <summary>Euro (€).</summary>
    EUR = 2,

    /// <summary>British Pound Sterling (£).</summary>
    GBP = 3,

    /// <summary>United Arab Emirates Dirham (د.إ) — common for Gulf NRIs.</summary>
    AED = 4,

    /// <summary>Singapore Dollar (S$).</summary>
    SGD = 5,
}

