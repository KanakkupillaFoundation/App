using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class PhaseOneReportExportServiceTests
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task Xlsx_StoresCalculableNumbersWithInvariantCurrencyFormatting()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            await using var output = new MemoryStream();
            await CreateService(incomplete: false, netWorth: -500m).ExportSummaryXlsxAsync(output);
            var parts = ReadWorkbook(output);
            var sheet = parts["xl/worksheets/sheet1.xml"];
            var income = ValueCell(sheet, "Recorded income");
            Assert.Equal(123.45m, decimal.Parse(income.Element(Spreadsheet + "v")!.Value, CultureInfo.InvariantCulture));
            Assert.Null(income.Attribute("t"));
            Assert.Equal("-500", ValueCell(sheet, "Net worth").Element(Spreadsheet + "v")!.Value);
            Assert.Equal("1", ValueCell(sheet, "Recorded transactions").Element(Spreadsheet + "v")!.Value);
            Assert.Equal("9999", ValueCell(sheet, "1").Element(Spreadsheet + "v")!.Value);
            var styleId = int.Parse(income.Attribute("s")!.Value, CultureInfo.InvariantCulture);
            var styles = parts["xl/styles.xml"];
            var formatId = styles.Root!.Element(Spreadsheet + "cellXfs")!.Elements().ElementAt(styleId).Attribute("numFmtId")!.Value;
            var format = Assert.Single(styles.Descendants(Spreadsheet + "numFmt"), entry => entry.Attribute("numFmtId")!.Value == formatId);
            Assert.Contains("\"INR \"", format.Attribute("formatCode")!.Value, StringComparison.Ordinal);
            Assert.DoesNotContain(",", income.Element(Spreadsheet + "v")!.Value, StringComparison.Ordinal);
            Assert.Empty(sheet.Descendants(Spreadsheet + "f"));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Xlsx_LeavesPartialOrUnavailableTotalsAsExplicitText(bool recordedIncomplete)
    {
        await using var output = new MemoryStream();
        await CreateService(incomplete: true, recordedIncomplete: recordedIncomplete).ExportSummaryXlsxAsync(output);
        var sheet = ReadWorkbook(output)["xl/worksheets/sheet1.xml"];
        var planned = ValueCell(sheet, "Planned recurring income");
        Assert.Equal("inlineStr", planned.Attribute("t")!.Value);
        Assert.Contains("Unavailable (missing FX)", planned.Value, StringComparison.Ordinal);
        Assert.Null(planned.Element(Spreadsheet + "v"));
        var recorded = ValueCell(sheet, "Recorded income");
        if (recordedIncomplete)
        {
            Assert.Equal("inlineStr", recorded.Attribute("t")!.Value);
            Assert.Contains("Partial: INR 123.45", recorded.Value, StringComparison.Ordinal);
            Assert.Null(recorded.Element(Spreadsheet + "v"));
        }
        else Assert.Equal("123.45", recorded.Element(Spreadsheet + "v")!.Value);
        Assert.Contains("Unavailable (missing FX)", ValueCell(sheet, "Projection status").Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Xlsx_FitsLabelsAndWrapsTheFullReportBoundaryWithLinkedStyles()
    {
        await using var output = new MemoryStream();
        await CreateService(incomplete: false).ExportSummaryXlsxAsync(output);
        var parts = ReadWorkbook(output);
        var sheet = parts["xl/worksheets/sheet1.xml"];
        var columns = sheet.Root!.Element(Spreadsheet + "cols")!.Elements().ToArray();
        Assert.Equal(2, columns.Length);
        Assert.True(double.Parse(columns[0].Attribute("width")!.Value, CultureInfo.InvariantCulture) >= "Recorded currency completeness".Length + 5);
        Assert.True(double.Parse(columns[1].Attribute("width")!.Value, CultureInfo.InvariantCulture) >= 50);
        Assert.Equal("A1:B1", Assert.Single(sheet.Descendants(Spreadsheet + "mergeCell")).Attribute("ref")!.Value);
        var boundary = ValueCell(sheet, "Recorded-data snapshot boundary");
        Assert.Contains("not personalized advice", boundary.Value, StringComparison.Ordinal);
        Assert.True(double.Parse(boundary.Parent!.Attribute("ht")!.Value, CultureInfo.InvariantCulture) >= 48);
        var styleId = int.Parse(boundary.Attribute("s")!.Value, CultureInfo.InvariantCulture);
        Assert.Equal("1", parts["xl/styles.xml"].Root!.Element(Spreadsheet + "cellXfs")!.Elements().ElementAt(styleId)
            .Element(Spreadsheet + "alignment")!.Attribute("wrapText")!.Value);
        XNamespace relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        Assert.Single(parts["xl/_rels/workbook.xml.rels"].Descendants(relationships + "Relationship"),
            entry => entry.Attribute("Target")!.Value == "styles.xml");
    }

    [Fact]
    public async Task Csv_UsesInvariantNumbersAndExplicitlyMarksPartialRecordedTotals()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            await using var output = new MemoryStream();
            await CreateService(incomplete: false, recordedIncomplete: true).ExportSummaryCsvAsync(output);
            var text = Encoding.UTF8.GetString(output.ToArray());
            Assert.Contains("Recorded income,Partial: INR 123.45", text, StringComparison.Ordinal);
            Assert.DoesNotContain("123,45", text, StringComparison.Ordinal);
            Assert.Contains("Planned recurring income,INR 1000.00", text, StringComparison.Ordinal);
            Assert.Contains("Recorded currency completeness,Partial", text, StringComparison.Ordinal);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("xlsx")]
    [InlineData("pdf")]
    public async Task EveryExport_SuppressesIncompletePlannedValuesAndProjections(string format)
    {
        await using var output = new MemoryStream();
        var service = CreateService(incomplete: true);
        string text;
        if (format == "csv")
        {
            await service.ExportSummaryCsvAsync(output);
            text = Encoding.UTF8.GetString(output.ToArray());
        }
        else if (format == "xlsx")
        {
            await service.ExportSummaryXlsxAsync(output);
            output.Position = 0;
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
            using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            text = await reader.ReadToEndAsync();
        }
        else
        {
            await service.ExportSummaryPdfAsync(output);
            text = Encoding.ASCII.GetString(output.ToArray()).Replace("\\(", "(").Replace("\\)", ")");
        }
        Assert.Contains("Unavailable (missing FX)", text, StringComparison.Ordinal);
        Assert.Contains("Dashboard missing FX rates", text, StringComparison.Ordinal);
        Assert.Contains("Plan missing FX rates", text, StringComparison.Ordinal);
        Assert.Contains("USD", text, StringComparison.Ordinal);
        Assert.DoesNotContain("INR 1000.00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("INR 9999.00", text, StringComparison.Ordinal);
    }

    private static Dictionary<string, XDocument> ReadWorkbook(MemoryStream output)
    {
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        return zip.Entries.Where(entry => entry.FullName.EndsWith(".xml", StringComparison.Ordinal) || entry.FullName.EndsWith(".rels", StringComparison.Ordinal))
            .ToDictionary(entry => entry.FullName, entry =>
            {
                using var stream = entry.Open();
                return XDocument.Load(stream);
            });
    }

    private static XElement ValueCell(XDocument sheet, string label)
    {
        var row = Assert.Single(sheet.Descendants(Spreadsheet + "row"),
            row => row.Elements(Spreadsheet + "c").First().Value == label);
        return row.Elements(Spreadsheet + "c").Last();
    }

    private static PhaseOneReportExportService CreateService(bool incomplete, bool recordedIncomplete = false, decimal netWorth = 500m)
    {
        var report = new MonthlyReportDto(2026, 8, Currency.INR, 123.45m, 0m, 123.45m, 1d, [], 1,
            !recordedIncomplete, recordedIncomplete ? [Currency.USD] : [], recordedIncomplete ? 1 : 0);
        var dashboard = new DashboardSummaryDto(Currency.INR, netWorth, 1_000m, 300m, 700m, null, 1, 0, 0m, 0,
            0m, [], new(true, true, 1, 1, 0, 0, 0, 0), IsCurrencyComplete: !incomplete,
            MissingExchangeRates: incomplete ? [Currency.USD] : []);
        var plan = new PlanSummaryDto(0m, 0m, 300m, 0, 0, 1, [new(1, 9_999m)], IsCurrencyComplete: !incomplete,
            MissingExchangeRates: incomplete ? [Currency.USD] : []);
        return new(ServiceTestDoubles.Proxy<IReportService>((method, _) =>
                method == "GetMonthlyReportAsync" ? Task.FromResult(report) : throw new NotSupportedException(method)),
            ServiceTestDoubles.Proxy<IPhaseOneDashboardService>((method, _) =>
                method == "GetSummaryAsync" ? Task.FromResult(dashboard) : throw new NotSupportedException(method)),
            ServiceTestDoubles.Proxy<IPhaseOnePlanService>((method, _) =>
                method == "GetPlanSummaryAsync" ? Task.FromResult(plan) : throw new NotSupportedException(method)),
            new ServiceTestDoubles.Clock());
    }
}
