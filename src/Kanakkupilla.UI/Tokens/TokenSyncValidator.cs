using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tokens;

/// <summary>
/// Debug-only validation that C# token mirrors match AXAML resource values.
/// Call during app startup in DEBUG builds to catch sync drift early.
/// </summary>
#if DEBUG
public static class TokenSyncValidator
{
    public static void Validate()
    {
        var app = Avalonia.Application.Current;
        if (app is null) return;

        // Validate TokenColors match ColorTokens.axaml
        ValidateColor(app, "Ref.WarmWhite", TokenColors.SurfaceLight);
        ValidateColor(app, "Ref.DarkSurface", TokenColors.SurfaceDark);

        // Validate FontScaleService base sizes match TypographyTokens.axaml
        foreach (var (key, expectedSize) in FontScaleService.BaseSizes)
        {
            if (app.TryFindResource(key, out var resource) && resource is double actualSize)
            {
                Debug.Assert(
                    Math.Abs(actualSize - expectedSize) < 0.01,
                    $"[TokenSync] Font size mismatch: {key} AXAML={actualSize} C#={expectedSize}");
            }
        }

        var overlayResult = KanakkupillaDesignTokenBridge.EvaluateBrandOverlay();
        Debug.Assert(
            overlayResult.IsValid,
            $"[TokenSync] Brand overlay contrast/schema failed: {overlayResult.RefusalReason}");

        Debug.WriteLine("[Kanakkupilla] Token sync validation passed.");
    }

    private static void ValidateColor(Avalonia.Application app, string key, Color expected)
    {
        if (app.TryFindResource(key, out var resource))
        {
            if (resource is Color actual)
            {
                Debug.Assert(
                    actual.Equals(expected),
                    $"[TokenSync] Color mismatch: {key} AXAML={actual} C#={expected}");
            }
        }
    }
}
#endif
