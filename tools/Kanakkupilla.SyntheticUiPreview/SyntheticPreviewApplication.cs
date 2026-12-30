using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using FluentAvalonia.Styling;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.SyntheticUiPreview;

/// <summary>Separate executable; never initializes Kanakkupilla.UI.App or production DI.</summary>
public sealed class SyntheticPreviewApplication : Avalonia.Application
{
    private readonly LocalizationService _localization = new(NullLogger<LocalizationService>.Instance);

    public override void Initialize()
    {
        var product = new Uri("avares://Kanakkupilla.UI/");
        var design = new Uri("avares://Innvt.Framework.Design/");
        Resources.MergedDictionaries.Add(new ResourceInclude(design)
        { Source = new Uri(design, "Themes/DesignTokens.axaml") });
        foreach (var path in new[]
        {
            "Styles/Tokens/ColorTokens.axaml", "Styles/Tokens/TypographyTokens.axaml",
            "Styles/Tokens/SpacingTokens.axaml", "Styles/Tokens/OpacityTokens.axaml",
            "Styles/Tokens/AnimationTokens.axaml", "Styles/Tokens/ThemeBrushes.axaml",
            "Styles/Tokens/FinanceTokens.axaml", "Styles/Tokens/InnvtThemeBridge.axaml",
            "Strings/Strings.gateway.en.axaml",
        })
            Resources.MergedDictionaries.Add(new ResourceInclude(product) { Source = new Uri(product, path) });
        _localization.SetLanguage(AppLanguage.English);
        Styles.Add(new FluentAvaloniaTheme());
        Styles.Add(new StyleInclude(design) { Source = new Uri(design, "Themes/InnvtTheme.axaml") });
        Styles.Add(new StyleInclude(product) { Source = new Uri(product, "Styles/AppStyles.axaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Closing the last window follows its full retained managed retirement.
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnLastWindowClose;
            desktop.MainWindow = new SyntheticPreviewWindow(_localization);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
