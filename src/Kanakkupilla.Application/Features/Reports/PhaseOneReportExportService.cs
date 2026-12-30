using System.Globalization;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services.Exports;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

public sealed class PhaseOneReportExportService : IPhaseOneReportExportService
{
    private const int PageWidth = 612;
    private const int PageHeight = 792;
    private const int ContentTopY = 760;
    private const int MarginLeft = 40;
    private const int MarginBottomY = 40;
    private const int LineHeight = 14;
    private const int FontSize = 10;
    private const string FinancialSnapshotExportBoundary =
        "not the CFPB Financial Well-Being Scale; not a credit score or lending decision; " +
        "not a household comparison; not personalized advice";

    private readonly IReportService _reports;
    private readonly IPhaseOneDashboardService _dashboard;
    private readonly IPhaseOnePlanService _plan;
    private readonly TimeProvider _timeProvider;

    public PhaseOneReportExportService(
        IReportService reports,
        IPhaseOneDashboardService dashboard,
        IPhaseOnePlanService plan,
        TimeProvider timeProvider)
    {
        _reports = reports;
        _dashboard = dashboard;
        _plan = plan;
        _timeProvider = timeProvider;
    }

    public async Task ExportSummaryCsvAsync(Stream destination, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var rows = await BuildReportRowsAsync(ct);
        await using var writer = new StreamWriter(destination, Encoding.UTF8, leaveOpen: true);
        foreach (var row in rows)
            await writer.WriteLineAsync($"{EscapeCsv(row.Label)},{EscapeCsv(row.DisplayValue)}".AsMemory(), ct);
        await writer.FlushAsync(ct);
    }

    public async Task ExportSummaryXlsxAsync(Stream destination, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        await ReportWorkbookWriter.WriteAsync(destination, await BuildReportRowsAsync(ct), ct);
    }

    public async Task ExportSummaryPdfAsync(Stream destination, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var rows = await BuildReportRowsAsync(ct);
        var lines = rows.Where(row => row.Label != "Recorded-data snapshot boundary")
            .Select(row => row.DisplayValue.Length == 0 ? row.Label : $"{row.Label}: {row.DisplayValue}").ToList();
        lines.AddRange([
            "Snapshot boundary: Not the CFPB Financial Well-Being Scale.",
            "Snapshot boundary: Not a credit score or lending decision.",
            "Snapshot boundary: Not a household comparison.",
            "Snapshot boundary: Not personalized advice.",
            "Generated locally on this device. No financial data was transmitted externally.",
        ]);
        await destination.WriteAsync(GenerateMinimalPdf(lines), ct);
    }

    private async Task<IReadOnlyList<ReportExportRow>> BuildReportRowsAsync(CancellationToken ct)
    {
        var now = _timeProvider.GetLocalNow();
        // All three services share the persistence scope, so reads remain sequential.
        var report = await _reports.GetMonthlyReportAsync(now.Year, now.Month, ct);
        var dashboard = await _dashboard.GetSummaryAsync(ct);
        var plan = await _plan.GetPlanSummaryAsync(ct);
        var recordedComplete = report.IsComplete && report.ExcludedTransactionCount == 0 && (report.MissingExchangeRates?.Count ?? 0) == 0;
        var netWorthComplete = dashboard.BalanceSheet?.IsComplete ?? dashboard.IsCurrencyComplete;
        List<ReportExportRow> rows =
        [
            new("Kanakkupilla Local Phase 1 Report", "", Kind: ReportExportRowKind.Title),
            new("Generated", now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            new("Report month", now.ToString("yyyy-MM", CultureInfo.InvariantCulture)),
            new("Currency conversion boundary", "Converted totals are current indicative estimates; recorded amounts and contribution FX snapshots are unchanged"),
            new("Recorded totals FX source", ExportRateSource(report.ExchangeRateProvenance)),
            new("Dashboard FX source", ExportRateSource(dashboard.ExchangeRateProvenance)),
            new("Planning FX source", ExportRateSource(plan.ExchangeRateProvenance)),
            new("Metric", "Value", Kind: ReportExportRowKind.Header),
            RecordedMoneyRow("Recorded income", report.TotalIncome, report.Currency, recordedComplete),
            RecordedMoneyRow("Recorded expenses", report.TotalExpense, report.Currency, recordedComplete),
            RecordedMoneyRow("Recorded net", report.NetAmount, report.Currency, recordedComplete),
            NumberRow("Recorded transactions", report.TransactionCount),
            NumberRow("Excluded transactions missing FX", report.ExcludedTransactionCount),
            new("Missing FX rates", string.Join(" ", report.MissingExchangeRates ?? [])),
            new("Recorded currency completeness", recordedComplete ? "Complete" : "Partial; totals include only converted transactions"),
            new("Dashboard missing FX rates", string.Join(" ", dashboard.MissingExchangeRates ?? [])),
            new("Plan missing FX rates", string.Join(" ", plan.MissingExchangeRates ?? [])),
            new("Dashboard currency completeness", dashboard.IsCurrencyComplete ? "Complete" : "Incomplete"),
            new("Plan currency completeness", plan.IsCurrencyComplete ? "Complete" : "Incomplete"),
            MoneyRow("Net worth", dashboard.NetWorth, dashboard.Currency, netWorthComplete),
            MoneyRow("Planned recurring income", dashboard.MonthlyIncome, dashboard.Currency, dashboard.IsCurrencyComplete),
            MoneyRow("Committed monthly expenses", dashboard.MonthlyCommittedExpense, dashboard.Currency, dashboard.IsCurrencyComplete),
            MoneyRow("Monthly cash flow", dashboard.MonthlyCashFlow, dashboard.Currency, dashboard.IsCurrencyComplete),
            new("Recorded-data snapshot", ExportFinancialSnapshot(dashboard)),
            new("Recorded-data snapshot boundary", FinancialSnapshotExportBoundary),
            NumberRow("Accounts", dashboard.AccountCount),
            NumberRow("Active EMIs", dashboard.ActiveLoanEmiCount),
            MoneyRow("Monthly EMI total", plan.MonthlyEmiTotal, dashboard.Currency, plan.IsCurrencyComplete),
            NumberRow("Active subscriptions", dashboard.ActiveSubscriptionCount),
            MoneyRow("Monthly subscription total", plan.MonthlySubscriptionTotal, dashboard.Currency, plan.IsCurrencyComplete),
            MoneyRow("Recurring household expenses", plan.MonthlyRecurringExpenseTotal, dashboard.Currency, plan.IsCurrencyComplete),
            new("", "", Kind: ReportExportRowKind.Spacer),
            new("Projection month", "Projected net worth", Kind: ReportExportRowKind.Header),
        ];
        if (plan.IsCurrencyComplete && dashboard.IsCurrencyComplete)
            rows.AddRange(plan.Projection.Take(12).Select(point =>
                MoneyRow(point.MonthNumber.ToString(CultureInfo.InvariantCulture), point.ProjectedNetWorth, dashboard.Currency)
                    with
                { NumericLabel = point.MonthNumber }));
        else
            rows.Add(new("Projection status", "Unavailable (missing FX)"));
        return rows;
    }

    private static string ExportMoney(decimal amount, Currency currency, bool isComplete = true)
        => isComplete ? $"{currency} {amount.ToString("F2", CultureInfo.InvariantCulture)}" : "Unavailable (missing FX)";

    private static ReportExportRow MoneyRow(string label, decimal amount, Currency currency, bool isComplete = true)
        => new(label, ExportMoney(amount, currency, isComplete), isComplete ? amount : null, isComplete ? currency : null);

    private static ReportExportRow RecordedMoneyRow(string label, decimal amount, Currency currency, bool isComplete)
        => isComplete ? MoneyRow(label, amount, currency) : new(label, $"Partial: {ExportMoney(amount, currency)}");

    private static ReportExportRow NumberRow(string label, int value)
        => new(label, value.ToString(CultureInfo.InvariantCulture), value);

    private static string ExportFinancialSnapshot(DashboardSummaryDto dashboard)
        => dashboard.FinancialSnapshot is { IsAvailable: true, Score: int score } snapshot
            ? $"{score}/100 ({snapshot.Version}; unvalidated product index)"
            : "Unavailable";

    private static string ExportRateSource(ValuationExchangeRateProvenanceDto? provenance)
    {
        if (provenance is not { Source: ValuationExchangeRateSourceKind.ExchangeRateApiCache })
            return "Saved manual rates";

        var state = provenance.IsStale ? "stale last-known estimate" : "cached indicative estimate";
        return $"ExchangeRate-API; {state}; as of {ExportUtc(provenance.AsOfUtc)}; " +
            $"fetched {ExportUtc(provenance.LastFetchUtc)}; next provider update {ExportUtc(provenance.NextUpdateUtc)}";
    }

    private static string ExportUtc(DateTimeOffset? value)
        => value?.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) ?? "unavailable";

    private static string EscapeCsv(string value)
        => value.IndexOfAny([',', '"', '\r', '\n']) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    private static IEnumerable<string> WrapPdfLine(string line)
    {
        const int maximumCharacters = 88;
        while (line.Length > maximumCharacters)
        {
            var separator = line.LastIndexOf(' ', maximumCharacters);
            var length = separator > 0 ? separator : maximumCharacters;
            yield return line[..length];
            line = line[length..].TrimStart();
        }

        yield return line;
    }

    private static byte[] GenerateMinimalPdf(IReadOnlyList<string> lines)
    {
        var pages = new List<string>();
        var page = new StringBuilder();
        var y = ContentTopY;

        page.Append($"BT\n/F1 {FontSize} Tf\n");
        foreach (var line in lines.SelectMany(WrapPdfLine))
        {
            if (y < MarginBottomY)
            {
                page.Append("ET\n");
                pages.Add(page.ToString());
                page.Clear();
                page.Append($"BT\n/F1 {FontSize} Tf\n");
                y = ContentTopY;
            }

            var escaped = line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
            page.Append($"1 0 0 1 {MarginLeft} {y} Tm\n({escaped}) Tj\n");
            y -= LineHeight;
        }

        page.Append("ET\n");
        pages.Add(page.ToString());

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
        pdf.Append("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n");

        var kids = string.Join(" ", Enumerable.Range(3, pages.Count).Select(i => $"{i} 0 R"));
        offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
        pdf.Append($"2 0 obj<</Type/Pages/Kids[{kids}]/Count {pages.Count}>>endobj\n");

        var fontObject = 3 + pages.Count * 2;
        for (var index = 0; index < pages.Count; index++)
        {
            var pageObject = 3 + index;
            var contentObject = 3 + pages.Count + index;
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append($"{pageObject} 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 {PageWidth} {PageHeight}]");
            pdf.Append($"/Contents {contentObject} 0 R/Resources<</Font<</F1 {fontObject} 0 R>>>>>>endobj\n");
        }

        for (var index = 0; index < pages.Count; index++)
        {
            var stream = pages[index];
            var contentObject = 3 + pages.Count + index;
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append($"{contentObject} 0 obj<</Length {Encoding.ASCII.GetByteCount(stream)}>>stream\n");
            pdf.Append(stream);
            pdf.Append("endstream\nendobj\n");
        }

        offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
        pdf.Append($"{fontObject} 0 obj<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>endobj\n");

        var xrefOffset = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer<</Size {offsets.Count + 1}/Root 1 0 R>>\nstartxref\n{xrefOffset}\n%%EOF\n");

        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
