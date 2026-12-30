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
    private const double MinimumEffectiveScale = 0.8;
    private const double MaximumEffectiveScale = 2.5;
    private const double MinimumUserScale = 0.8;
    private const double MaximumUserScale = 1.4;
    private double _systemScale = 1.0;
    private int _disposed;

    public double CurrentScale { get; private set; } = 1.0;
    public double UserScale { get; private set; } = 1.0;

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
        ["Type.AmountLarge"] = 36,
        ["Type.MalayalamIcon"] = 36,
        // Shared presentation aliases preserve the app's current typography scale + Wave 16 additions.
        ["InnvtFontMicro"] = 11,
        ["InnvtFontCaption"] = 12,
        ["InnvtFontBodyDesktop"] = 14,
        ["InnvtFontBody"] = 16,
        ["InnvtFontSection"] = 24,
        ["InnvtFontHeading"] = 28,
        ["InnvtFontDisplay"] = 57,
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
        if (Volatile.Read(ref _disposed) != 0) return;
        _systemScale = NormalizeSystemScale(_accessibility.FontScale);
        ApplyEffectiveScale();
    }

    public void SetUserScale(double scale)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        UserScale = double.IsFinite(scale)
            ? Math.Clamp(scale, MinimumUserScale, MaximumUserScale)
            : 1.0;
        ApplyEffectiveScale();
    }

    public void Dispose()
    {
        // Close admission before the external event removal. Work already admitted may finish.
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _accessibility.FontScaleChanged -= OnFontScaleChanged;
    }

    private void OnFontScaleChanged(double newScale)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        // Dispatch to UI thread — platform callbacks may come from background thread
        Dispatcher.UIThread.Post(() =>
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            _systemScale = NormalizeSystemScale(newScale);
            ApplyEffectiveScale();
        });
    }

    private void ApplyEffectiveScale()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        CurrentScale = Math.Clamp(
            _systemScale * UserScale,
            MinimumEffectiveScale,
            MaximumEffectiveScale);

        if (Avalonia.Application.Current is not { } app)
            return;

        // Shared layout uses the same effective scale as the app's typography resources.
        app.Resources["App.AppliedFontScale"] = CurrentScale;
        foreach (var (key, baseSize) in BaseSizes)
        {
            app.Resources[key] = Math.Round(baseSize * CurrentScale, 1);
        }
    }

    private static double NormalizeSystemScale(double scale)
        => double.IsFinite(scale) ? scale : 1.0;
}
