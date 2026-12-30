using Avalonia.Media;

namespace Kanakkupilla.UI.Tokens;

/// <summary>
/// C# mirror of ColorTokens.axaml primitives.
/// Used by services that cannot access AXAML resources (e.g., ThemeService for status bar color).
/// MUST be kept in sync with ColorTokens.axaml.
/// </summary>
public static class TokenColors
{
    /// <summary>Ref.WarmWhite — light theme canvas color (#F5F6FA).</summary>
    public static readonly Color SurfaceLight = Color.Parse("#F5F6FA");

    /// <summary>Ref.DarkSurface — dark theme Obsidian canvas color (#09090B).</summary>
    public static readonly Color SurfaceDark = Color.Parse("#09090B");
}
