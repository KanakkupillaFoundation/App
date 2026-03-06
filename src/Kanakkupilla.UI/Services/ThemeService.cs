using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Kanakkupilla.UI.Tokens;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Singleton service that switches the Avalonia RequestedThemeVariant
/// and optionally updates the mobile status bar color.
/// </summary>
public sealed class ThemeService : IThemeService
{
    private readonly ILogger<ThemeService> _logger;
    private AppTheme _currentTheme = AppTheme.Light;

    public ThemeService(ILogger<ThemeService> logger)
    {
        _logger = logger;
    }

    public AppTheme CurrentTheme => _currentTheme;

    public event Action<AppTheme>? ThemeChanged;

    public void SetTheme(AppTheme theme)
    {
        _currentTheme = theme;

        var variant = theme switch
        {
            AppTheme.Dark => ThemeVariant.Dark,
            AppTheme.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default, // follows OS
        };

        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = variant;
        }

        UpdateStatusBar(theme);
        ThemeChanged?.Invoke(theme);
    }

    /// <summary>
    /// Configures edge-to-edge rendering (no auto safe area padding, transparent system bars).
    /// Call from MainView.OnLoaded after the TopLevel is available.
    /// </summary>
    public static void ConfigureEdgeToEdge(TopLevel topLevel)
    {
        TopLevel.SetAutoSafeAreaPadding(topLevel, false);

        if (topLevel.InsetsManager is { } insets)
        {
            insets.DisplayEdgeToEdgePreference = true;
            // Framework constant for edge-to-edge rendering (not a design token)
            insets.SystemBarColor = Colors.Transparent;
        }
    }

    private void UpdateStatusBar(AppTheme theme)
    {
        // Update status-bar color on platforms that support IInsetsManager (Android/iOS).
        // Wrapped in try-catch because InsetsManager may not be available on all hosts.
        try
        {
            if (Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.ISingleViewApplicationLifetime svl
                && svl.MainView is { } mainView)
            {
                var topLevel = TopLevel.GetTopLevel(mainView);
                if (topLevel?.InsetsManager is { } insets)
                {
                    // Colors synced with ColorTokens.axaml via TokenColors.cs
                    insets.SystemBarColor = theme == AppTheme.Dark
                        ? TokenColors.SurfaceDark
                        : TokenColors.SurfaceLight;
                }
            }
        }
        catch (Exception ex)
        {
            // InsetsManager not available on some hosts (e.g. desktop preview)
            _logger.LogWarning(ex, "Status bar update skipped");
        }
    }
}
