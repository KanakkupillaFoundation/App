using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services.Exports;

internal static class ReportWorkbookWriter
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const double LabelWidth = 44;
    private const double ValueWidth = 64;
    private const int NumberStyle = 3;
    private const int FirstCurrencyStyle = 4;

    public static async Task WriteAsync(Stream destination, IReadOnlyList<ReportExportRow> rows, CancellationToken ct)
    {
        var currencies = rows.Where(row => row.Currency.HasValue).Select(row => row.Currency!.Value).Distinct().ToArray();
        var currencyStyles = currencies.Select((currency, index) => (currency, style: index + FirstCurrencyStyle))
            .ToDictionary(pair => pair.currency, pair => pair.style);
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        await WriteEntryAsync(archive, "[Content_Types].xml", """
<?xml version="1.0" encoding="UTF-8"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
</Types>
""", ct);
        await WriteEntryAsync(archive, "_rels/.rels", """
<?xml version="1.0" encoding="UTF-8"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
</Relationships>
""", ct);
        await WriteEntryAsync(archive, "xl/_rels/workbook.xml.rels", """
<?xml version="1.0" encoding="UTF-8"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
</Relationships>
""", ct);
        await WriteEntryAsync(archive, "xl/workbook.xml", """
<?xml version="1.0" encoding="UTF-8"?>
<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <sheets><sheet name="Local report" sheetId="1" r:id="rId1"/></sheets>
</workbook>
""", ct);
        await WriteEntryAsync(archive, "xl/styles.xml", Xml(BuildStyles(currencies)), ct);

        var data = new XElement(Spreadsheet + "sheetData");
        for (var index = 0; index < rows.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[index];
            var number = index + 1;
            var style = row.Kind switch { ReportExportRowKind.Title => 1, ReportExportRowKind.Header => 2, _ => 0 };
            data.Add(new XElement(Spreadsheet + "row", new XAttribute("r", number),
                new XAttribute("ht", RowHeight(row)), new XAttribute("customHeight", 1),
                Cell($"A{number}", row.Label, row.NumericLabel, row.NumericLabel.HasValue ? NumberStyle : style),
                Cell($"B{number}", row.DisplayValue, row.NumericValue,
                    row.Currency is { } currency ? currencyStyles[currency] : row.NumericValue.HasValue ? NumberStyle : style)));
        }

        var sheet = new XElement(Spreadsheet + "worksheet",
            new XElement(Spreadsheet + "dimension", new XAttribute("ref", $"A1:B{rows.Count}")),
            new XElement(Spreadsheet + "sheetViews", new XElement(Spreadsheet + "sheetView", new XAttribute("workbookViewId", 0))),
            new XElement(Spreadsheet + "sheetFormatPr", new XAttribute("defaultRowHeight", 24)),
            new XElement(Spreadsheet + "cols", Column(1, LabelWidth), Column(2, ValueWidth)), data,
            new XElement(Spreadsheet + "mergeCells", new XAttribute("count", 1),
                new XElement(Spreadsheet + "mergeCell", new XAttribute("ref", "A1:B1"))));
        await WriteEntryAsync(archive, "xl/worksheets/sheet1.xml", Xml(sheet), ct);
    }

    private static XElement Column(int number, double width) => new(Spreadsheet + "col",
        new XAttribute("min", number), new XAttribute("max", number),
        new XAttribute("width", width), new XAttribute("customWidth", 1));

    private static double RowHeight(ReportExportRow row) => row.Kind switch
    {
        ReportExportRowKind.Title => 32,
        ReportExportRowKind.Header => 26,
        ReportExportRowKind.Spacer => 12,
        _ => 8 + 16 * Math.Max(1, Math.Max(Math.Ceiling(row.Label.Length / 38d), Math.Ceiling(row.DisplayValue.Length / 56d))),
    };

    private static XElement Cell(string reference, string text, decimal? number, int style)
    {
        var cell = new XElement(Spreadsheet + "c", new XAttribute("r", reference), new XAttribute("s", style));
        if (number is { } value)
            cell.Add(new XElement(Spreadsheet + "v", value.ToString(CultureInfo.InvariantCulture)));
        else
        {
            cell.Add(new XAttribute("t", "inlineStr"));
            cell.Add(new XElement(Spreadsheet + "is",
                new XElement(Spreadsheet + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text)));
        }
        return cell;
    }

    private static XElement BuildStyles(IReadOnlyList<Currency> currencies)
    {
        var formats = new XElement(Spreadsheet + "numFmts", new XAttribute("count", currencies.Count));
        for (var index = 0; index < currencies.Count; index++)
            formats.Add(new XElement(Spreadsheet + "numFmt", new XAttribute("numFmtId", 164 + index),
                new XAttribute("formatCode", $"\"{currencies[index]} \"#,##0.00;\"{currencies[index]} \"-#,##0.00;\"{currencies[index]} \"0.00")));

        var cells = new XElement(Spreadsheet + "cellXfs", new XAttribute("count", FirstCurrencyStyle + currencies.Count),
            Format(0, 0, 0), Format(0, 1, 2), Format(0, 2, 2), Format(0, 0, 0, "right"));
        for (var index = 0; index < currencies.Count; index++)
            cells.Add(Format(164 + index, 0, 0, "right"));
        return new XElement(Spreadsheet + "styleSheet", formats,
            new XElement(Spreadsheet + "fonts", new XAttribute("count", 3),
                Font(11, "FF334155"), Font(16, "FFFFFFFF", bold: true), Font(11, "FFFFFFFF", bold: true)),
            new XElement(Spreadsheet + "fills", new XAttribute("count", 3),
                new XElement(Spreadsheet + "fill", new XElement(Spreadsheet + "patternFill", new XAttribute("patternType", "none"))),
                new XElement(Spreadsheet + "fill", new XElement(Spreadsheet + "patternFill", new XAttribute("patternType", "gray125"))),
                new XElement(Spreadsheet + "fill", new XElement(Spreadsheet + "patternFill", new XAttribute("patternType", "solid"),
                    new XElement(Spreadsheet + "fgColor", new XAttribute("rgb", "FF16324F")),
                    new XElement(Spreadsheet + "bgColor", new XAttribute("indexed", 64))))),
            new XElement(Spreadsheet + "borders", new XAttribute("count", 1), new XElement(Spreadsheet + "border")),
            new XElement(Spreadsheet + "cellStyleXfs", new XAttribute("count", 1), Format(0, 0, 0)), cells,
            new XElement(Spreadsheet + "cellStyles", new XAttribute("count", 1),
                new XElement(Spreadsheet + "cellStyle", new XAttribute("name", "Normal"),
                    new XAttribute("xfId", 0), new XAttribute("builtinId", 0))));
    }

    private static XElement Font(int size, string color, bool bold = false) => new(Spreadsheet + "font",
        bold ? new XElement(Spreadsheet + "b") : null,
        new XElement(Spreadsheet + "sz", new XAttribute("val", size)),
        new XElement(Spreadsheet + "color", new XAttribute("rgb", color)),
        new XElement(Spreadsheet + "name", new XAttribute("val", "Calibri")));

    private static XElement Format(int numberFormat, int font, int fill, string horizontal = "left") => new(Spreadsheet + "xf",
        new XAttribute("numFmtId", numberFormat), new XAttribute("fontId", font),
        new XAttribute("fillId", fill), new XAttribute("borderId", 0), new XAttribute("xfId", 0),
        new XAttribute("applyNumberFormat", 1), new XAttribute("applyAlignment", 1),
        new XAttribute("applyFont", 1), new XAttribute("applyFill", 1),
        new XElement(Spreadsheet + "alignment", new XAttribute("vertical", "center"),
            new XAttribute("horizontal", horizontal), new XAttribute("wrapText", 1)));

    private static string Xml(XElement root) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + root;

    private static async Task WriteEntryAsync(ZipArchive archive, string name, string content, CancellationToken ct)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        await writer.WriteAsync(content.AsMemory(), ct);
    }
}
