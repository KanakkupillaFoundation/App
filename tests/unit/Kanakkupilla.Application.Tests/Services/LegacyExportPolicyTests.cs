using System.Globalization;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class LegacyExportPolicyTests
{
    [Fact]
    public async Task PdfKeepsCurrentIncomeExpenseSubtotalsSeparateByCurrency()
    {
        var rows = new[] { Row(100m, Currency.INR, TransactionType.Income), Row(20m, Currency.USD, TransactionType.Expense),
            Row(999m, Currency.INR, TransactionType.Income) with { IsCorrected = true },
            Row(888m, Currency.USD, TransactionType.Income) with { IsOpeningBalance = true } };
        await using var output = new MemoryStream();
        await Service(rows).ExportToPdfAsync(output, new(2026, 8, 1), new(2026, 8, 31));
        var text = Encoding.ASCII.GetString(output.ToArray());
        Assert.Contains("Total Income:  INR 100.00", text, StringComparison.Ordinal);
        Assert.Contains("Total Expense: USD 20.00", text, StringComparison.Ordinal);
        Assert.Contains("Net:           INR 100.00", text, StringComparison.Ordinal);
        Assert.Contains("Net:           USD -20.00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Total Income:  INR 999.00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("INR 80.00", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("പഠനം")]
    [InlineData("two\nlines")]
    public async Task PdfRejectsUnsupportedDetailTextBeforeWritingAndCsvPreservesIt(string note)
    {
        var service = Service([Row(100m, Currency.INR, TransactionType.Expense) with { Note = note }]);
        await using var pdf = new MemoryStream();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportToPdfAsync(pdf, new(2026, 8, 1), new(2026, 8, 31)));
        Assert.Contains("CSV", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, pdf.Length);
        await using var csv = new MemoryStream();
        await service.ExportToCsvAsync(csv, new(2026, 8, 1), new(2026, 8, 31));
        Assert.Contains(note, Encoding.UTF8.GetString(csv.ToArray()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PdfUsesAsciiCurrencyCodesAndInvariantDatesAndAmounts()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-AE");
            await using var pdf = new MemoryStream();
            await Service([Row(123.45m, Currency.AED, TransactionType.Income)]).ExportToPdfAsync(pdf, new(2026, 8, 1), new(2026, 8, 31));
            var text = Encoding.ASCII.GetString(pdf.ToArray());
            Assert.Contains("AED 123.45", text, StringComparison.Ordinal);
            Assert.Contains("01 Aug 2026", text, StringComparison.Ordinal);
            Assert.DoesNotContain("?", text, StringComparison.Ordinal);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    private static TransactionDto Row(decimal amount, Currency currency, TransactionType type)
        => new(Guid.NewGuid(), Guid.NewGuid(), "Main", amount, currency, type, "education", "Education", null,
            new(2026, 8, 2), [], false);
    private static ExportService Service(IReadOnlyList<TransactionDto> rows)
        => new(ServiceTestDoubles.Proxy<ITransactionService>((method, _) => method == "GetByDateRangeAsync"
            ? Task.FromResult(rows) : throw new NotSupportedException(method)), new ServiceTestDoubles.Clock());
}
