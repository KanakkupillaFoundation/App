using System.Globalization;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// On-device transaction export to CSV and PDF.
/// All processing happens locally.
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
        await writer.WriteLineAsync(
            "Date,Type,Category,Split allocations,Amount,Currency,Account,Source,Correction status,Correction reason,Note,Tags");

        foreach (var tx in transactions.OrderBy(t => t.TransactionDate))
        {
            var line = string.Join(",",
                tx.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                tx.TransactionType.ToString(),
                CsvEscape(tx.CategoryDisplayName),
                CsvEscape(FormatSplits(tx)),
                tx.Amount.ToString("F2", CultureInfo.InvariantCulture),
                tx.Currency.ToString(),
                CsvEscape(tx.AccountName),
                CsvEscape(GetSource(tx)),
                CsvEscape(GetCorrectionStatus(tx)),
                CsvEscape(tx.CorrectionReason ?? string.Empty),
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
        var reportable = ordered.Where(t => !t.IsOpeningBalance && t.IsActiveRecord).ToList();

        foreach (var transaction in ordered)
        {
            if (FormatReportCategory(transaction).Any(character => character > 127 || char.IsControl(character)) ||
                FormatReportNote(transaction).Any(character => character > 127 || char.IsControl(character)))
                throw new InvalidOperationException("Transaction PDF export supports plain ASCII labels and notes. Use CSV to preserve Unicode text or line breaks.");
        }

        // Build a minimal, valid PDF document (no external library needed — AOT safe)
        var content = new StringBuilder();
        content.AppendLine("Kanakkupilla - Transaction Report");
        content.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Period: {from:dd MMM yyyy} to {to:dd MMM yyyy}"));
        content.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Generated: {_timeProvider.GetLocalNow():dd MMM yyyy HH:mm}"));
        content.AppendLine();
        foreach (var currencyGroup in reportable.GroupBy(transaction => transaction.Currency).OrderBy(group => group.Key))
        {
            var income = currencyGroup.Where(transaction => transaction.TransactionType == TransactionType.Income).Sum(transaction => transaction.Amount);
            var expense = currencyGroup.Where(transaction => transaction.TransactionType == TransactionType.Expense).Sum(transaction => transaction.Amount);
            content.AppendLine($"Total Income:  {FormatPdfMoney(income, currencyGroup.Key)}");
            content.AppendLine($"Total Expense: {FormatPdfMoney(expense, currencyGroup.Key)}");
            content.AppendLine($"Net:           {FormatPdfMoney(income - expense, currencyGroup.Key)}");
        }
        if (reportable.Count == 0)
            content.AppendLine("No current income or expense totals in this period.");
        content.AppendLine();
        content.AppendLine(new string('-', 80));
        content.AppendLine($"{"Date",-12} {"Type",-10} {"Category",-20} {"Amount",15}  {"Note"}");
        content.AppendLine(new string('-', 80));

        foreach (var tx in ordered)
        {
            content.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0,-12} {1,-10} {2,-20} {3,15}  {4}",
                tx.TransactionDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
                tx.IsOpeningBalance ? "Opening" : GetReportType(tx),
                Truncate(FormatReportCategory(tx), 20),
                FormatPdfMoney(tx.Amount, tx.Currency),
                Truncate(FormatReportNote(tx), 30)));
        }

        content.AppendLine(new string('-', 80));
        content.AppendLine();

        // Educational financial disclaimer for investment categories
        if (ordered.Any(t => IsInvestmentCategory(t.Category) ||
                             t.Splits.Any(split => IsInvestmentCategory(split.Category))))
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
    /// Generates a minimal valid PDF containing the given text with multi-page support.
    /// No external library — just raw PDF operators. Fully AOT/trimmer safe.
    /// </summary>
    private static byte[] GenerateMinimalPdf(string text)
    {
        var lines = text.Split('\n');

        // Split lines into pages
        var pages = new List<string>();
        var pageContent = new StringBuilder();
        var y = ContentTopY;

        pageContent.Append($"BT\n/F1 {FontSize} Tf\n");
        foreach (var line in lines)
        {
            if (y < MarginBottomY)
            {
                // Finish current page, start a new one
                pageContent.Append("ET\n");
                pages.Add(pageContent.ToString());
                pageContent.Clear();
                pageContent.Append($"BT\n/F1 {FontSize} Tf\n");
                y = ContentTopY;
            }

            var escaped = line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)").TrimEnd('\r');
            pageContent.Append($"1 0 0 1 {MarginLeft} {y} Tm\n({escaped}) Tj\n");
            y -= LineHeight;
        }
        pageContent.Append("ET\n");
        pages.Add(pageContent.ToString());

        var pageCount = pages.Count;

        // Build PDF with multiple pages
        // Object layout: 1=Catalog, 2=Pages, 3..3+N-1=Page objects, 3+N..3+2N-1=Content streams, 3+2N=Font
        var pdf = new StringBuilder();
        pdf.Append("%PDF-1.4\n");
        var offsets = new List<int>();

        // Object 1: Catalog
        offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
        pdf.Append("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n");

        // Object 2: Pages (parent)
        var kidsStr = string.Join(" ", Enumerable.Range(3, pageCount).Select(i => $"{i} 0 R"));
        offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
        pdf.Append($"2 0 obj<</Type/Pages/Kids[{kidsStr}]/Count {pageCount}>>endobj\n");

        var fontObjNum = 3 + 2 * pageCount; // Font object number

        // Page objects (3 to 3+N-1) — each references its content stream
        for (var p = 0; p < pageCount; p++)
        {
            var pageObjNum = 3 + p;
            var contentObjNum = 3 + pageCount + p;
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append($"{pageObjNum} 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 {PageWidth} {PageHeight}]");
            pdf.Append($"/Contents {contentObjNum} 0 R/Resources<</Font<</F1 {fontObjNum} 0 R>>>>>>endobj\n");
        }

        // Content stream objects (3+N to 3+2N-1)
        for (var p = 0; p < pageCount; p++)
        {
            var stream = pages[p];
            var streamBytes = Encoding.ASCII.GetByteCount(stream);
            var contentObjNum = 3 + pageCount + p;
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append($"{contentObjNum} 0 obj<</Length {streamBytes}>>stream\n{stream}endstream\nendobj\n");
        }

        // Font object
        offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
        pdf.Append($"{fontObjNum} 0 obj<</Type/Font/Subtype/Type1/BaseFont/Courier>>endobj\n");

        // Cross-reference table
        var totalObjects = offsets.Count + 1; // +1 for the free object (0)
        var xrefOffset = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {totalObjects}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer<</Size {totalObjects}/Root 1 0 R>>\nstartxref\n{xrefOffset}\n%%EOF\n");

        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string CsvEscape(string value)
    {
        var safeValue = StartsSpreadsheetFormula(value) ? $"'{value}" : value;
        if (safeValue.Contains(',') || safeValue.Contains('"') || safeValue.Contains('\n'))
            return $"\"{safeValue.Replace("\"", "\"\"")}\"";
        return safeValue;
    }

    private static bool StartsSpreadsheetFormula(string value)
    {
        var trimmed = value.TrimStart();
        return trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@';
    }

    private static string GetSource(TransactionDto transaction)
        => transaction.IsOpeningBalance
            ? "Opening balance"
            : transaction.IsStatementImported
                ? $"Statement import: {transaction.StatementReference}"
                : "Recorded transaction";

    private static string FormatReportNote(TransactionDto transaction)
        => transaction.IsStatementImported
            ? $"Statement {transaction.StatementReference} - {transaction.Note}"
            : transaction.Note ?? string.Empty;

    private static string FormatPdfMoney(decimal amount, Currency currency)
        => string.Create(CultureInfo.InvariantCulture, $"{currency} {amount:N2}");

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..(maxLength - 3)] + "...";

    private static string FormatSplits(TransactionDto transaction)
        => string.Join(
            "; ",
            transaction.Splits.Select(split => string.Create(
                CultureInfo.InvariantCulture,
                $"{split.CategoryDisplayName}: {split.Amount:F2}")));

    private static string FormatReportCategory(TransactionDto transaction)
        => transaction.IsSplit
            ? $"Split: {string.Join("; ", transaction.Splits.Select(split => split.CategoryDisplayName))}"
            : transaction.CategoryDisplayName;

    private static bool IsInvestmentCategory(string category) =>
        category.Contains("invest", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("mutual", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("stock", StringComparison.OrdinalIgnoreCase) ||
        category.Contains("sip", StringComparison.OrdinalIgnoreCase);

    private static string GetCorrectionStatus(TransactionDto transaction)
    {
        if (transaction.IsReversal) return "Reversal";
        if (transaction.IsCorrected) return "Corrected original";
        if (transaction.IsVoided) return "Voided original";
        if (transaction.IsReplacement) return "Replacement";
        return "Current";
    }

    private static string GetReportType(TransactionDto transaction)
        => transaction.IsReversal
            ? "Reversal"
            : transaction.IsCorrected
                ? "Corrected"
                : transaction.IsVoided
                    ? "Voided"
                    : transaction.TransactionType.ToString();
}
