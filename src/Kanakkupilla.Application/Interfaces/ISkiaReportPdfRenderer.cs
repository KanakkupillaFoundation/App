namespace Kanakkupilla.Application.Interfaces;

public sealed record VisualReportPdfRow(
    string Label,
    string Value,
    bool IsEmphasis = false);

public sealed record VisualReportPdfDocument(
    string Title,
    string Subtitle,
    IReadOnlyList<string> MetadataLines,
    IReadOnlyList<VisualReportPdfRow> Rows,
    IReadOnlyList<string> DisclaimerLines,
    string LocaleCode = "en-IN");

/// <summary>
/// Renders Unicode-capable visual PDF reports using the shared SkiaSharp and HarfBuzzSharp graphics stack.
/// </summary>
public interface ISkiaReportPdfRenderer
{
    byte[] RenderPdf(VisualReportPdfDocument document);
}
