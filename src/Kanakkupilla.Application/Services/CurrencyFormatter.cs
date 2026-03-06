using System.Globalization;
using System.Text;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Formats monetary amounts using the Indian numbering system (lakhs/crores)
/// for INR, and standard international formatting for other currencies.
/// All methods are pure — no I/O, no state, no dependencies.
/// </summary>
public static class CurrencyFormatter
{
    /// <summary>
    /// Maps <see cref="Currency"/> to its display symbol.
    /// </summary>
    public static string GetSymbol(Currency currency) => currency switch
    {
        Currency.INR => "₹",
        Currency.USD => "$",
        Currency.EUR => "€",
        Currency.GBP => "£",
        Currency.AED => "د.إ",
        Currency.SGD => "S$",
        _ => currency.ToString(),
    };

    /// <summary>
    /// Formats a decimal amount with the currency symbol.
    /// Uses Indian numbering (XX,XX,XXX) for INR; standard (XXX,XXX) for others.
    /// </summary>
    /// <param name="amount">The amount to format.</param>
    /// <param name="currency">The currency for symbol and grouping.</param>
    /// <param name="decimals">Number of decimal places (default: 2).</param>
    /// <returns>Formatted string, e.g., "₹1,23,456.78" or "$123,456.78".</returns>
    public static string Format(decimal amount, Currency currency, int decimals = 2)
    {
        var symbol = GetSymbol(currency);
        var formatted = currency == Currency.INR
            ? FormatIndian(amount, decimals)
            : FormatInternational(amount, decimals);

        return amount < 0
            ? $"-{symbol}{formatted}"
            : $"{symbol}{formatted}";
    }

    /// <summary>
    /// Formats a large amount in compact Indian notation.
    /// E.g., ₹1.5L (1.5 lakh), ₹2.3Cr (2.3 crore).
    /// Falls back to full formatting for amounts under ₹1,000.
    /// </summary>
    public static string FormatCompact(decimal amount, Currency currency)
    {
        var symbol = GetSymbol(currency);
        var abs = Math.Abs(amount);
        var sign = amount < 0 ? "-" : "";

        if (currency == Currency.INR)
        {
            return abs switch
            {
                >= 1_00_00_000m => $"{sign}{symbol}{abs / 1_00_00_000m:0.##}Cr",
                >= 1_00_000m => $"{sign}{symbol}{abs / 1_00_000m:0.##}L",
                >= 1_000m => $"{sign}{symbol}{abs / 1_000m:0.#}K",
                _ => Format(amount, currency, 0),
            };
        }

        return abs switch
        {
            >= 1_000_000_000m => $"{sign}{symbol}{abs / 1_000_000_000m:0.##}B",
            >= 1_000_000m => $"{sign}{symbol}{abs / 1_000_000m:0.##}M",
            >= 1_000m => $"{sign}{symbol}{abs / 1_000m:0.#}K",
            _ => Format(amount, currency, 0),
        };
    }

    /// <summary>
    /// Formats using Indian numbering: groups of 2 after the first group of 3.
    /// E.g., 12345678 → "1,23,45,678" (but standard is 1,23,45,678).
    /// Correct: 1,23,45,678 → actually: 12,34,56,78 for the integer portion.
    /// Indian system: rightmost 3 digits, then groups of 2.
    /// 123456789 → 12,34,56,789.
    /// </summary>
    private static string FormatIndian(decimal amount, int decimals)
    {
        var abs = Math.Abs(amount);
        var integerPart = (long)Math.Truncate(abs);
        var decimalPart = abs - Math.Truncate(abs);

        var intStr = integerPart.ToString(CultureInfo.InvariantCulture);

        string grouped;
        if (intStr.Length <= 3)
        {
            grouped = intStr;
        }
        else
        {
            // Last 3 digits form the first group (thousands)
            var lastThree = intStr[^3..];
            var remaining = intStr[..^3];

            // Group the remaining digits in pairs from the right
            var sb = new StringBuilder();
            for (var i = remaining.Length; i > 0; i -= 2)
            {
                var start = Math.Max(0, i - 2);
                if (sb.Length > 0) sb.Insert(0, ',');
                sb.Insert(0, remaining[start..i]);
            }

            sb.Append(',');
            sb.Append(lastThree);
            grouped = sb.ToString();
        }

        if (decimals <= 0)
            return grouped;

        var decStr = decimalPart.ToString($"F{decimals}", CultureInfo.InvariantCulture);
        // decStr is like "0.78" — take from the dot onward
        var dotIndex = decStr.IndexOf('.');
        return dotIndex >= 0
            ? grouped + decStr[dotIndex..]
            : grouped;
    }

    private static string FormatInternational(decimal amount, int decimals)
    {
        var abs = Math.Abs(amount);
        return abs.ToString($"N{decimals}", CultureInfo.InvariantCulture);
    }
}

