namespace Kanakkupilla.UI.Services;

/// <summary>
/// Application theme mode.
/// </summary>
public enum AppTheme
{
    /// <summary>Light color scheme (warm off-white surfaces).</summary>
    Light,

    /// <summary>Dark color scheme (dark surfaces, lighter text).</summary>
    Dark,

    /// <summary>Follow the operating system setting.</summary>
    System,
}

/// <summary>
/// Manages the app-wide color theme (light / dark / system).
/// Registered as Singleton — theme is global and persists across views.
/// </summary>
public interface IThemeService
{
    /// <summary>Gets the currently active theme.</summary>
    AppTheme CurrentTheme { get; }

    /// <summary>Switches the app to the specified theme.</summary>
    void SetTheme(AppTheme theme);

    /// <summary>Raised after the theme has been applied.</summary>
    event Action<AppTheme>? ThemeChanged;
}
