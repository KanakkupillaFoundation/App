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
public sealed class ThemeService : IThemeService, IDisposable
{
    private readonly ILogger<ThemeService> _logger;
    private readonly IHostTopLevelAccessor? _hostTopLevels;
    private AppTheme _currentTheme = AppTheme.Light;
    private int _disposed;

    public ThemeService(ILogger<ThemeService> logger, IHostTopLevelAccessor? hostTopLevels = null)
    {
        _logger = logger;
        _hostTopLevels = hostTopLevels;
        if (_hostTopLevels is not null)
            _hostTopLevels.Changed += OnHostChanged;
    }

    public AppTheme CurrentTheme => _currentTheme;

    public event Action<AppTheme>? ThemeChanged;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_hostTopLevels is not null)
            _hostTopLevels.Changed -= OnHostChanged;
    }

    private void OnHostChanged(object? sender, EventArgs e)
    {
        if (Volatile.Read(ref _disposed) == 0) UpdateStatusBar(_currentTheme);
    }

    public void SetTheme(AppTheme theme)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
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
            var topLevel = _hostTopLevels is not null
                ? _hostTopLevels.Current
                : Avalonia.Application.Current?.ApplicationLifetime
                    is Avalonia.Controls.ApplicationLifetimes.ISingleViewApplicationLifetime { MainView: { } mainView }
                        ? TopLevel.GetTopLevel(mainView)
                        : null;
            if (topLevel?.InsetsManager is { } insets)
            {
                // Colors synced with ColorTokens.axaml via TokenColors.cs
                insets.SystemBarColor = theme == AppTheme.Dark
                    ? TokenColors.SurfaceDark
                    : TokenColors.SurfaceLight;
            }
        }
        catch (Exception ex)
        {
            // InsetsManager not available on some hosts (e.g. desktop preview)
            _logger.LogWarning(ex, "Status bar update skipped");
        }
    }
}
