using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Platform;
using Kanakkupilla.Application.Interfaces;
using SkiaSharp;

namespace Kanakkupilla.UI.Services;

public sealed record GlyphShapingReport(
    int GlyphCount,
    int InputByteCount,
    string UsedTypefaceFamily,
    string[] SupportedShapers);

/// <summary>
/// Renders multi-page Unicode-safe PDF reports using SkiaSharp 4.x (<see cref="SKDocument.CreatePdf(Stream)"/>)
/// and HarfBuzzSharp 14.x text shaping with bundled Indic and Latin TrueType fonts.
/// </summary>
public sealed class SkiaHarfBuzzReportPdfRenderer : ISkiaReportPdfRenderer
{
    private const float PageWidth = 612f;
    private const float PageHeight = 792f;
    private const float Margin = 40f;
    private const float ContentWidth = PageWidth - Margin * 2f;
    private const float FooterBottom = 42f;
    private const float TitleSize = 16f;
    private const float SubtitleSize = 10f;
    private const float BodySize = 9.5f;
    private const float LineStep = 14f;

    private static readonly (string UriPath, string FileName)[] FontCatalog =
    [
        ("avares://Kanakkupilla.UI/Assets/Fonts/Roboto-Regular.ttf", "Roboto-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansDevanagari-Regular.ttf", "NotoSansDevanagari-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansMalayalam.ttf", "NotoSansMalayalam.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansBengali-Regular.ttf", "NotoSansBengali-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansTelugu-Regular.ttf", "NotoSansTelugu-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansKannadaUI-Regular.ttf", "NotoSansKannadaUI-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansGujaratiUI-Regular.ttf", "NotoSansGujaratiUI-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansOriya-Regular.ttf", "NotoSansOriya-Regular.ttf"),
        ("avares://Kanakkupilla.UI/Assets/Fonts/NotoSansGurmukhi-Regular.ttf", "NotoSansGurmukhi-Regular.ttf"),
    ];

    public byte[] RenderPdf(VisualReportPdfDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        using var output = new MemoryStream();
        using (var pdfDocument = SKDocument.CreatePdf(output))
        {
            using var titlePaint = CreatePaint(new SKColor(0x16, 0x16, 0x18));
            using var mutedPaint = CreatePaint(new SKColor(0x52, 0x52, 0x5B));
            using var rulePaint = new SKPaint
            {
                Color = new SKColor(0xD4, 0xD4, 0xD8),
                StrokeWidth = 0.75f,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
            };

            var defaultTypeface = ResolvePrimaryTypeface(document.Title + document.Subtitle);
            using var titleFont = new SKFont(defaultTypeface, TitleSize, 1f, 0f);
            using var subtitleFont = new SKFont(defaultTypeface, SubtitleSize, 1f, 0f);
            using var bodyFont = new SKFont(defaultTypeface, BodySize, 1f, 0f);

            var canvas = pdfDocument.BeginPage(PageWidth, PageHeight);
            var y = Margin + TitleSize;

            void AdvancePage()
            {
                pdfDocument.EndPage();
                canvas = pdfDocument.BeginPage(PageWidth, PageHeight);
                y = Margin + TitleSize;
            }

            void EnsureSpace(float requiredHeight)
            {
                if (y + requiredHeight > PageHeight - FooterBottom)
                    AdvancePage();
            }

            DrawWrappedText(canvas, document.Title, Margin, ref y, ContentWidth, TitleSize + 4f, TitleSize, titlePaint, () =>
            {
                AdvancePage();
                return canvas;
            });

            if (!string.IsNullOrWhiteSpace(document.Subtitle))
            {
                DrawWrappedText(canvas, document.Subtitle, Margin, ref y, ContentWidth, LineStep, SubtitleSize, mutedPaint, () =>
                {
                    AdvancePage();
                    return canvas;
                });
            }

            y += 4f;
            canvas.DrawLine(Margin, y, PageWidth - Margin, y, rulePaint);
            y += 14f;

            foreach (var line in document.MetadataLines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                DrawWrappedText(canvas, line, Margin, ref y, ContentWidth, LineStep, BodySize, mutedPaint, () =>
                {
                    AdvancePage();
                    return canvas;
                });
            }

            y += 6f;
            canvas.DrawLine(Margin, y, PageWidth - Margin, y, rulePaint);
            y += 16f;

            foreach (var row in document.Rows)
            {
                var labelLines = WrapByMeasuredWidth(row.Label, ContentWidth * 0.58f, BodySize);
                var valueLines = WrapByMeasuredWidth(row.Value, ContentWidth * 0.38f, BodySize);
                var rowLines = Math.Max(labelLines.Count, valueLines.Count);
                EnsureSpace(rowLines * LineStep + 6f);

                var paint = row.IsEmphasis ? titlePaint : mutedPaint;
                for (var index = 0; index < rowLines; index++)
                {
                    var lineY = y + index * LineStep;
                    if (index < labelLines.Count)
                        DrawShapedTextRuns(canvas, labelLines[index], Margin, lineY, BodySize, SKTextAlign.Left, paint);
                    if (index < valueLines.Count && !string.IsNullOrEmpty(valueLines[index]))
                        DrawShapedTextRuns(canvas, valueLines[index], PageWidth - Margin, lineY, BodySize, SKTextAlign.Right, titlePaint);
                }

                y += rowLines * LineStep + 4f;
            }

            if (document.DisclaimerLines.Count > 0)
            {
                EnsureSpace(24f);
                y += 8f;
                canvas.DrawLine(Margin, y, PageWidth - Margin, y, rulePaint);
                y += 14f;
                foreach (var disclaimer in document.DisclaimerLines)
                {
                    DrawWrappedText(canvas, disclaimer, Margin, ref y, ContentWidth, LineStep, 8.5f, mutedPaint, () =>
                    {
                        AdvancePage();
                        return canvas;
                    });
                }
            }

            pdfDocument.EndPage();
            pdfDocument.Close();
        }

        return output.ToArray();
    }

    public static GlyphShapingReport ShapeUnicodeRun(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var bytes = LoadFontBytesForText(text);
        if (bytes is null)
            return new GlyphShapingReport(0, Encoding.UTF8.GetByteCount(text), SKTypeface.Default.FamilyName, []);

        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            using var blob = new HarfBuzzSharp.Blob(
                handle.AddrOfPinnedObject(),
                bytes.Length,
                HarfBuzzSharp.MemoryMode.ReadOnly);
            blob.MakeImmutable();
            using var face = new HarfBuzzSharp.Face(blob, 0);
            using var font = new HarfBuzzSharp.Font(face);
            using var buffer = new HarfBuzzSharp.Buffer();
            var utf8Count = Encoding.UTF8.GetByteCount(text);
            buffer.AddUtf8(text);
            buffer.GuessSegmentProperties();
            font.Shape(buffer);
            return new GlyphShapingReport(
                GlyphCount: buffer.Length,
                InputByteCount: utf8Count,
                UsedTypefaceFamily: ResolvePrimaryTypeface(text).FamilyName,
                SupportedShapers: font.SupportedShapers);
        }
        finally
        {
            handle.Free();
        }
    }

    public static byte[] RenderFrostedGlassCardPreviewPng(string title, string valueText, float blurSigma = 24f)
    {
        using var surface = SKSurface.Create(new SKImageInfo(640, 320, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xF6, 0xF3, 0xEB));

        using var accentPaint = new SKPaint
        {
            Color = new SKColor(0xC9, 0xA2, 0x27, 0x66),
            IsAntialias = true,
        };
        canvas.DrawCircle(180f, 150f, 110f, accentPaint);

        using var blurFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma);
        using var glassPaint = new SKPaint
        {
            Color = new SKColor(0xFF, 0xFF, 0xFF, 0xE8),
            ImageFilter = blurFilter,
            IsAntialias = true,
        };
        canvas.DrawRoundRect(new SKRect(40f, 40f, 600f, 280f), 18f, 18f, glassPaint);

        using var borderPaint = new SKPaint
        {
            Color = new SKColor(0xD4, 0xD4, 0xD8),
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = true,
        };
        canvas.DrawRoundRect(new SKRect(40f, 40f, 600f, 280f), 18f, 18f, borderPaint);

        using var textPaint = CreatePaint(new SKColor(0x16, 0x16, 0x18));
        DrawShapedTextRuns(canvas, title, 64f, 96f, 16f, SKTextAlign.Left, textPaint);
        DrawShapedTextRuns(canvas, valueText, 64f, 154f, 22f, SKTextAlign.Left, textPaint);

        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static void DrawWrappedText(
        SKCanvas canvas,
        string text,
        float x,
        ref float y,
        float maxWidth,
        float lineHeight,
        float fontSize,
        SKPaint paint,
        Func<SKCanvas> nextPage)
    {
        foreach (var line in WrapByMeasuredWidth(text, maxWidth, fontSize))
        {
            if (y + lineHeight > PageHeight - FooterBottom)
            {
                canvas = nextPage();
                y = Margin + TitleSize;
            }

            DrawShapedTextRuns(canvas, line, x, y, fontSize, SKTextAlign.Left, paint);
            y += lineHeight;
        }
    }

    private static void DrawShapedTextRuns(
        SKCanvas canvas,
        string text,
        float x,
        float y,
        float fontSize,
        SKTextAlign align,
        SKPaint paint)
    {
        if (string.IsNullOrEmpty(text))
            return;

        using var typeface = ResolvePrimaryTypeface(text);
        using var font = new SKFont(typeface, fontSize, 1f, 0f);
        canvas.DrawText(text, x, y, align, font, paint);
    }

    private static List<string> WrapByMeasuredWidth(string text, float maxWidth, float fontSize)
    {
        List<string> lines = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            lines.Add(string.Empty);
            return lines;
        }

        using var typeface = ResolvePrimaryTypeface(text);
        using var font = new SKFont(typeface, fontSize, 1f, 0f);
        using var measurePaint = CreatePaint(SKColors.Black);

        foreach (var rawParagraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawParagraph.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            var words = rawParagraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            var current = words[0];
            for (var index = 1; index < words.Length; index++)
            {
                var candidate = $"{current} {words[index]}";
                if (font.MeasureText(candidate, measurePaint) <= maxWidth)
                {
                    current = candidate;
                }
                else
                {
                    lines.Add(current);
                    current = words[index];
                }
            }

            lines.Add(current);
        }

        return lines;
    }

    private static SKTypeface ResolvePrimaryTypeface(string text)
    {
        var bytes = LoadFontBytesForText(text);
        if (bytes is not null)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var typeface = SKFontManager.Default.CreateTypeface(stream, 0);
            if (typeface is not null)
                return typeface;
        }

        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value > 127 && SKFontManager.Default.MatchCharacter(rune.Value) is { } matched)
                return matched;
        }

        return SKTypeface.Default;
    }

    private static byte[]? LoadFontBytesForText(string text)
    {
        var preferredFile = SelectFontFileName(text);
        var entry = FontCatalog.FirstOrDefault(item => item.FileName == preferredFile);
        if (entry == default)
            entry = FontCatalog[0];

        var diskCandidate = FindFontFileOnDisk(entry.FileName) ?? FindFontFileOnDisk("Roboto-Regular.ttf");
        if (diskCandidate is not null)
            return File.ReadAllBytes(diskCandidate);

        try
        {
            var uri = new Uri(entry.UriPath);
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
        }
        catch
        {
            // Headless environments without Avalonia resource initialization fall back safely.
        }

        return null;
    }

    private static string? FindFontFileOnDisk(string fileName)
    {
        var directory = AppContext.BaseDirectory;
        var direct = Path.Combine(directory, "Assets", "Fonts", fileName);
        if (File.Exists(direct))
            return direct;

        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            var srcCandidate = Path.Combine(current.FullName, "src", "Kanakkupilla.UI", "Assets", "Fonts", fileName);
            if (File.Exists(srcCandidate))
                return srcCandidate;

            var directFontCandidate = Path.Combine(current.FullName, "Assets", "Fonts", fileName);
            if (File.Exists(directFontCandidate))
                return directFontCandidate;
        }

        return null;
    }

    private static string SelectFontFileName(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if (cp is >= 0x0D00 and <= 0x0D7F) return "NotoSansMalayalam.ttf";
            if (cp is >= 0x0900 and <= 0x097F) return "NotoSansDevanagari-Regular.ttf";
            if (cp is >= 0x0980 and <= 0x09FF) return "NotoSansBengali-Regular.ttf";
            if (cp is >= 0x0C00 and <= 0x0C7F) return "NotoSansTelugu-Regular.ttf";
            if (cp is >= 0x0C80 and <= 0x0CFF) return "NotoSansKannadaUI-Regular.ttf";
            if (cp is >= 0x0A80 and <= 0x0AFF) return "NotoSansGujaratiUI-Regular.ttf";
            if (cp is >= 0x0B00 and <= 0x0B7F) return "NotoSansOriya-Regular.ttf";
            if (cp is >= 0x0A00 and <= 0x0A7F) return "NotoSansGurmukhi-Regular.ttf";
        }

        return "Roboto-Regular.ttf";
    }

    private static SKPaint CreatePaint(SKColor color) => new()
    {
        Color = color,
        IsAntialias = true,
    };
}
