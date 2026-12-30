using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public class CurrencyFormatterTests
{
    // ── GetSymbol ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(Currency.INR, "₹")]
    [InlineData(Currency.USD, "$")]
    [InlineData(Currency.EUR, "€")]
    [InlineData(Currency.GBP, "£")]
    [InlineData(Currency.AED, "د.إ")]
    [InlineData(Currency.SGD, "S$")]
    public void GetSymbol_ReturnsCorrectSymbol(Currency currency, string expected)
    {
        Assert.Equal(expected, CurrencyFormatter.GetSymbol(currency));
    }

    // ── Format (INR — Indian numbering) ───────────────────────────────

    [Theory]
    [InlineData(0, "₹0.00")]
    [InlineData(1, "₹1.00")]
    [InlineData(999, "₹999.00")]
    [InlineData(1000, "₹1,000.00")]
    [InlineData(12345, "₹12,345.00")]
    [InlineData(100000, "₹1,00,000.00")]        // 1 lakh
    [InlineData(1234567, "₹12,34,567.00")]       // 12 lakh+
    [InlineData(10000000, "₹1,00,00,000.00")]    // 1 crore
    [InlineData(123456789, "₹12,34,56,789.00")]  // 12 crore+
    public void Format_INR_UsesIndianNumbering(decimal amount, string expected)
    {
        Assert.Equal(expected, CurrencyFormatter.Format(amount, Currency.INR));
    }

    [Fact]
    public void Format_INR_WithDecimals()
    {
        Assert.Equal("₹1,23,456.78", CurrencyFormatter.Format(123456.78m, Currency.INR));
    }

    [Fact]
    public void Format_INR_NegativeAmount()
    {
        Assert.Equal("-₹1,23,456.78", CurrencyFormatter.Format(-123456.78m, Currency.INR));
    }

    [Fact]
    public void Format_INR_ZeroDecimals()
    {
        Assert.Equal("₹1,23,457", CurrencyFormatter.Format(123456.78m, Currency.INR, 0));
    }

    // ── Format (International — standard grouping) ────────────────────

    [Theory]
    [InlineData(0, "$0.00")]
    [InlineData(1234.56, "$1,234.56")]
    [InlineData(1234567.89, "$1,234,567.89")]
    public void Format_USD_UsesStandardGrouping(decimal amount, string expected)
    {
        Assert.Equal(expected, CurrencyFormatter.Format(amount, Currency.USD));
    }

    [Fact]
    public void Format_USD_NegativeAmount()
    {
        Assert.Equal("-$1,234.56", CurrencyFormatter.Format(-1234.56m, Currency.USD));
    }

    [Theory]
    [InlineData("99.995", Currency.INR, 2, "₹100.00")]
    [InlineData("999.995", Currency.INR, 2, "₹1,000.00")]
    [InlineData("99999.995", Currency.INR, 2, "₹1,00,000.00")]
    [InlineData("-99.995", Currency.INR, 2, "-₹100.00")]
    [InlineData("2.345", Currency.INR, 2, "₹2.35")]
    [InlineData("2.345", Currency.USD, 2, "$2.35")]
    [InlineData("-2.5", Currency.USD, 0, "-$3")]
    [InlineData("100000000000000000000", Currency.INR, 0, "₹10,00,00,00,00,00,00,00,00,000")]
    public void Format_RoundsWholeValueBeforeGrouping(string value, Currency currency, int places, string expected)
        => Assert.Equal(expected, CurrencyFormatter.Format(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), currency, places));

    // ── FormatCompact (INR) ───────────────────────────────────────────

    [Theory]
    [InlineData(500, "₹500")]                     // under 1K → full format, 0 decimals
    [InlineData(1500, "₹1.5K")]
    [InlineData(10000, "₹10K")]
    [InlineData(150000, "₹1.5L")]                 // 1.5 lakh
    [InlineData(100000, "₹1L")]                   // 1 lakh
    [InlineData(1000000, "₹10L")]                 // 10 lakh
    [InlineData(10000000, "₹1Cr")]                // 1 crore
    [InlineData(25000000, "₹2.5Cr")]              // 2.5 crore
    [InlineData(100000000, "₹10Cr")]              // 10 crore
    [InlineData(1234500000, "₹123.45Cr")]         // 123.45 crore
    public void FormatCompact_INR_UsesLakhsCrores(decimal amount, string expected)
    {
        Assert.Equal(expected, CurrencyFormatter.FormatCompact(amount, Currency.INR));
    }

    [Fact]
    public void FormatCompact_INR_Negative()
    {
        Assert.Equal("-₹1.5L", CurrencyFormatter.FormatCompact(-150000m, Currency.INR));
    }

    // ── FormatCompact (International) ─────────────────────────────────

    [Theory]
    [InlineData(1500, "$1.5K")]
    [InlineData(1500000, "$1.5M")]
    [InlineData(1500000000, "$1.5B")]
    public void FormatCompact_USD_UsesKMB(decimal amount, string expected)
    {
        Assert.Equal(expected, CurrencyFormatter.FormatCompact(amount, Currency.USD));
    }

    // ── Edge cases ────────────────────────────────────────────────────

    [Fact]
    public void Format_INR_SmallDecimal()
    {
        Assert.Equal("₹0.50", CurrencyFormatter.Format(0.50m, Currency.INR));
    }

    [Fact]
    public void Format_INR_LargeAmount()
    {
        // 1 arab = 1,00,00,00,000 (100 crore)
        Assert.Equal("₹1,00,00,00,000.00", CurrencyFormatter.Format(1_00_00_00_000m, Currency.INR));
    }

    [Fact]
    public void FormatCompact_Zero()
    {
        Assert.Equal("₹0", CurrencyFormatter.FormatCompact(0m, Currency.INR));
    }
}
