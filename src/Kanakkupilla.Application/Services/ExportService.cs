using System.Globalization;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// On-device transaction export to CSV and PDF.
/// All processing happens locally (DPDPA 2023 compliant).
/// </summary>
public sealed class ExportService : IExportService
{
    // ── PDF layout constants (US Letter, 72 dpi) ────────────────────
    private const int PageWidth = 612;
    private const int PageHeight = 792;
    private const int ContentTopY = 780;
    private const int MarginLeft = 40;
    private const int MarginBottomY = 40;
    private const int LineHeight = 12;
    private const int FontSize = 9;

    private readonly ITransactionService _transactionService;
    private readonly TimeProvider _timeProvider;

    public ExportService(ITransactionService transactionService, TimeProvider timeProvider)
    {
        _transactionService = transactionService;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task ExportToCsvAsync(
        Stream destination, DateOnly from, DateOnly to,
        Guid? accountId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var transactions = await _transactionService.GetByDateRangeAsync(from, to, accountId, ct: ct);

        await using var writer = new StreamWriter(destination, Encoding.UTF8, leaveOpen: true);

        // Header row
        await writer.WriteLineAsync("Date,Type,Category,Amount,Currency,Account,Note,Tags");

        foreach (var tx in transactions.OrderBy(t => t.TransactionDate))
        {
            var line = string.Join(",",
                tx.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                tx.TransactionType.ToString(),
                CsvEscape(tx.CategoryDisplayName),
                tx.Amount.ToString("F2", CultureInfo.InvariantCulture),
                tx.Currency.ToString(),
                CsvEscape(tx.AccountName),
                CsvEscape(tx.Note ?? string.Empty),
                CsvEscape(string.Join("; ", tx.Tags)));

            await writer.WriteLineAsync(line);
        }

        await writer.FlushAsync(ct);
    }

    /// <inheritdoc />
    public async Task ExportToPdfAsync(
        Stream destination, DateOnly from, DateOnly to,
        Guid? accountId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var transactions = await _transactionService.GetByDateRangeAsync(from, to, accountId, ct: ct);
        var ordered = transactions.OrderBy(t => t.TransactionDate).ToList();

        var totalIncome = ordered.Where(t => t.TransactionType == TransactionType.Income).Sum(t => t.Amount);
        var totalExpense = ordered.Where(t => t.TransactionType == TransactionType.Expense).Sum(t => t.Amount);

        // Use the most frequent currency in the transaction set (fallback to INR)
        var dominantCurrency = ordered
            .GroupBy(t => t.Currency)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault(Currency.INR);

        // Build a minimal, valid PDF document (no external library needed — AOT safe)
        var content = new StringBuilder();
        content.AppendLine($"Kanakkupilla — Transaction Report");
        content.AppendLine($"Period: {from:dd MMM yyyy} to {to:dd MMM yyyy}");
        content.AppendLine($"Generated: {_timeProvider.GetLocalNow():dd MMM yyyy HH:mm}");
        content.AppendLine();
        content.AppendLine($"Total Income:  {CurrencyFormatter.Format(totalIncome, dominantCurrency)}");
        content.AppendLine($"Total Expense: {CurrencyFormatter.Format(totalExpense, dominantCurrency)}");
        content.AppendLine($"Net:           {CurrencyFormatter.Format(totalIncome - totalExpense, dominantCurrency)}");
        content.AppendLine();
        content.AppendLine(new string('-', 80));
        content.AppendLine($"{"Date",-12} {"Type",-10} {"Category",-20} {"Amount",15}  {"Note"}");
        content.AppendLine(new string('-', 80));

        foreach (var tx in ordered)
        {
            content.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0,-12} {1,-10} {2,-20} {3,15}  {4}",
                tx.TransactionDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
                tx.TransactionType.ToString(),
                Truncate(tx.CategoryDisplayName, 20),
                CurrencyFormatter.Format(tx.Amount, tx.Currency),
                Truncate(tx.Note ?? string.Empty, 30)));
        }

        content.AppendLine(new string('-', 80));
        content.AppendLine();

        // SEBI-compliant disclaimer for investment categories
        if (ordered.Any(t => IsInvestmentCategory(t.Category)))
        {
            content.AppendLine("DISCLAIMER: This report is for personal record-keeping only.");
            content.AppendLine("Investment figures shown are user-entered and not verified.");
            content.AppendLine("Consult a SEBI-registered advisor for investment decisions.");
            content.AppendLine();
        }

        content.AppendLine("This report was generated on-device. No data was transmitted externally.");

        var pdfBytes = GenerateMinimalPdf(content.ToString());
        await destination.WriteAsync(pdfBytes, ct);
    }

    /// <summary>
    /// Generates a minimal valid PDF containing the given text.
    /// No external library — just raw PDF operators. Fully AOT/trimmer safe.
    /// </summary>
    private static byte[] GenerateMinimalPdf(string text)
    {
        var lines = text.Split('\n');
        var streamContent = new StringBuilder();

        // Use Courier for fixed-width table alignment
        streamContent.Append($"BT\n/F1 {FontSize} Tf\n");
        var y = ContentTopY;
        foreach (var line in lines)
        {
            if (y < MarginBottomY) break; // simple page overflow guard
            var escaped = line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)").TrimEnd('\r');
            streamContent.Append($"1 0 0 1 {MarginLeft} {y} Tm\n({escaped}) Tj\n");
            y -= LineHeight;
        }
        streamContent.Append("ET\n");

        var stream = streamContent.ToString();
        var streamBytes = Encoding.ASCII.GetByteCount(stream);

        var pdf = new StringBuilder();
        pdf.Append("%PDF-1.4\n");

        var offsets = new int[5];

        offsets[0] = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n");

        offsets[1] = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append("2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n");

        offsets[2] = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 {PageWidth} {PageHeight}]");
        pdf.Append("/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>endobj\n");

        offsets[3] = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"4 0 obj<</Length {streamBytes}>>stream\n{stream}endstream\nendobj\n");

        offsets[4] = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append("5 0 obj<</Type/Font/Subtype/Type1/BaseFont/Courier>>endobj\n");

        var xrefOffset = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append("xref\n0 6\n0000000000 65535 f \n");
        for (var i = 0; i < 5; i++)
            pdf.Append($"{offsets[i]:D10} 00000 n \n");
        pdf.Append($"trailer<</Size 6/Root 1 0 R>>\nstartxref\n{xrefOffset}\n%%EOF\n");

        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";

    private static bool IsInvestmentCategory(string category) =>
        category.Contains("invest", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("mutual", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("stock", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("sip", StringComparison.OrdinalIgnoreCase);
}
