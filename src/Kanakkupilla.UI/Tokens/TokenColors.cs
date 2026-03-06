using Avalonia.Media;

namespace Kanakkupilla.UI.Tokens;

/// <summary>
/// C# mirror of ColorTokens.axaml primitives.
/// Used by services that cannot access AXAML resources (e.g., ThemeService for status bar color).
/// MUST be kept in sync with ColorTokens.axaml.
/// </summary>
public static class TokenColors
{
    /// <summary>Ref.WarmWhite — light theme surface color.</summary>
    public static readonly Color SurfaceLight = Color.Parse("#FFFCF2");

    /// <summary>Ref.DarkSurface — dark theme surface color.</summary>
    public static readonly Color SurfaceDark = Color.Parse("#1E1E2E");
}
