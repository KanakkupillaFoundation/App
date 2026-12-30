using System.Reflection;
using System.Text;
using HarfBuzzSharp;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using SkiaSharp;

namespace Kanakkupilla.UI.Tests;

public sealed class SkiaHarfBuzzCompatibilityTests
{
    [Fact]
    public void SkiaSharpAndHarfBuzzSharp_MatchPinnedLatestStableFamilies()
    {
        var skiaVersion = typeof(SKDocument).Assembly.GetName().Version;
        var hbInfoVersion = typeof(HarfBuzzSharp.Buffer).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        Assert.NotNull(skiaVersion);
        Assert.NotNull(hbInfoVersion);
        Assert.Equal(4, skiaVersion!.Major);
        Assert.Equal(153, skiaVersion.Minor);
        Assert.StartsWith("14.2.", hbInfoVersion!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Kanakkupilla · ₹1,23,456.78")]
    [InlineData("महीने की आय और खर्च")]
    [InlineData("വരുമാനം ചെലവ്")]
    public void HarfBuzzSharp_ShapesUnicodeAndIndicRunsIntoPositiveGlyphs(string sample)
    {
        var report = SkiaHarfBuzzReportPdfRenderer.ShapeUnicodeRun(sample);

        Assert.True(report.GlyphCount > 0, $"Expected shaped glyphs for '{sample}'.");
        Assert.True(report.InputByteCount > 0);
        Assert.NotEmpty(report.SupportedShapers);
    }

    [Fact]
    public void SkiaReportPdfRenderer_ProducesMultiPageValidPdfWithUnicodeIndicText()
    {
        var rows = Enumerable.Range(1, 56)
            .Select(index => new VisualReportPdfRow(
                $"Row {index:D2} · പലചരക്ക് / किराना / Groceries",
                $"₹{index * 125}.50",
                index % 10 == 0))
            .ToArray();

        var doc = new VisualReportPdfDocument(
            Title: "Kanakkupilla Local Report · ₹ Monthly Snapshot",
            Subtitle: "August 2026 · Offline SkiaSharp 4.153.1 + HarfBuzzSharp 14.2.1",
            MetadataLines:
            [
                "Source: On-device SQLCipher ledger (offline)",
                "Indic sample: हिन्दी · മലയാളം · தமிழ்",
            ],
            Rows: rows,
            DisclaimerLines:
            [
                "Not personalized financial advice. Generated locally on this device.",
            ]);

        var renderer = new SkiaHarfBuzzReportPdfRenderer();
        var pdfBytes = renderer.RenderPdf(doc);

        Assert.NotEmpty(pdfBytes);
        var asciiPrefix = Encoding.ASCII.GetString(pdfBytes.AsSpan(0, Math.Min(16, pdfBytes.Length)));
        var asciiSuffix = Encoding.ASCII.GetString(pdfBytes.AsSpan(Math.Max(0, pdfBytes.Length - 32)));
        Assert.StartsWith("%PDF-", asciiPrefix, StringComparison.Ordinal);
        Assert.Contains("%%EOF", asciiSuffix, StringComparison.Ordinal);
        Assert.True(pdfBytes.Length > 2048);
    }

    [Fact]
    public void SkiaSurface_RendersFrostedGlassPreviewWith24PxBlur()
    {
        var png = SkiaHarfBuzzReportPdfRenderer.RenderFrostedGlassCardPreviewPng(
            "Recorded Net Result",
            "₹55,000.00",
            blurSigma: 24f);

        Assert.True(png.Length > 100);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        Assert.Equal((byte)'N', png[2]);
        Assert.Equal((byte)'G', png[3]);
    }
}
