using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Reads system font scale from IAccessibilityService and multiplies all typography token
/// resource values. Uses DynamicResource in AXAML so changes take effect immediately.
///
/// Base sizes mirror TypographyTokens.axaml — MUST be kept in sync.
/// </summary>
public sealed class FontScaleService : IFontScaleService, IDisposable
{
    private readonly IAccessibilityService _accessibility;
    private const double MinScale = 0.8;
    private const double MaxScale = 2.5;

    public double CurrentScale { get; private set; } = 1.0;

    /// <summary>
    /// Base font sizes (1x scale). Keys match TypographyTokens.axaml resource keys.
    /// MUST be kept in sync with TypographyTokens.axaml.
    /// </summary>
    internal static readonly Dictionary<string, double> BaseSizes = new()
    {
        // M3 Type Scale
        ["Type.DisplayLarge"] = 57,
        ["Type.DisplayMedium"] = 48,
        ["Type.DisplaySmall"] = 36,
        ["Type.HeadlineLarge"] = 32,
        ["Type.HeadlineMedium"] = 28,
        ["Type.HeadlineSmall"] = 24,
        ["Type.TitleLarge"] = 22,
        ["Type.TitleMedium"] = 18,
        ["Type.TitleSmall"] = 16,
        ["Type.BodyLarge"] = 16,
        ["Type.BodyMedium"] = 14,
        ["Type.BodySmall"] = 12,
        ["Type.LabelLarge"] = 14,
        ["Type.LabelMedium"] = 12,
        ["Type.LabelSmall"] = 11,
        // App-specific
        ["Type.AppTitle"] = 24,
        ["Type.Tagline"] = 9,
        ["Type.MalayalamSubtitle"] = 13,
        ["Type.TipTitle"] = 17,
        ["Type.TipContent"] = 14,
        ["Type.Amount"] = 20,
        ["Type.AmountLarge"] = 32,
        ["Type.MalayalamIcon"] = 36,
        // Line heights scale proportionally
        ["Type.LineHeight.Body"] = 20,
    };

    public FontScaleService(IAccessibilityService accessibility)
    {
        _accessibility = accessibility;
        _accessibility.FontScaleChanged += OnFontScaleChanged;
    }

    public void Initialize()
    {
        ApplyScale(_accessibility.FontScale);
    }

    public void Dispose()
    {
        _accessibility.FontScaleChanged -= OnFontScaleChanged;
    }

    private void OnFontScaleChanged(double newScale)
    {
        // Dispatch to UI thread — platform callbacks may come from background thread
        Dispatcher.UIThread.Post(() => ApplyScale(newScale));
    }

    private void ApplyScale(double rawScale)
    {
        // NaN and Infinity pass through Math.Clamp unchanged (IEEE 754).
        // Fall back to default scale to prevent all font sizes becoming NaN.
        if (!double.IsFinite(rawScale))
            rawScale = 1.0;

        var clamped = Math.Clamp(rawScale, MinScale, MaxScale);
        CurrentScale = clamped;

        if (Avalonia.Application.Current is not { } app)
            return;

        foreach (var (key, baseSize) in BaseSizes)
        {
            app.Resources[key] = Math.Round(baseSize * clamped, 1);
        }
    }
}
