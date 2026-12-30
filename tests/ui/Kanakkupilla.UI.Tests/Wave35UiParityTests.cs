// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave35UiParityTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task SpatialShell_SettingsAndAskAva_ActivateHighlightWithoutFalseOverviewFallback_AndExposeCompact44pxTriggers()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch<bool>(async () =>
        {
            var (provider, dashboardVm) = BuildDashboardServices();
            await using var _ = provider;
            var view = new DashboardView { DataContext = dashboardVm };
            var window = new Window { Content = view, Width = 1120, Height = 760 };
            try
            {
                window.Show();
                await dashboardVm.OnNavigatedToAsync();
                Settle(window);

                var shell = Assert.Single(view.GetVisualDescendants().OfType<InnvtSpatialShell>());
                Assert.False(shell.IsAskAvaActive);
                Assert.False(shell.IsSettingsActive);
                Assert.Equal("overview", shell.ActiveNavId);
                Assert.True(dashboardVm.SpatialPrimaryNavItems.Single(x => x.Id == "overview").IsActive);

                dashboardVm.OpenFeature(FeatureIds.Settings);
                Settle(window);

                Assert.True(dashboardVm.IsSettingsActive);
                Assert.False(dashboardVm.IsAskAvaActive);
                Assert.True(shell.IsSettingsActive);
                Assert.False(shell.IsAskAvaActive);
                Assert.Null(shell.ActiveNavId);
                Assert.False(dashboardVm.SpatialPrimaryNavItems.Single(x => x.Id == "overview").IsActive);
                Assert.Contains("active", Assert.IsType<Button>(FindVisualByName<Button>(shell, "PART_SettingsButton")).Classes);
                Assert.True(FindVisualByName<Border>(shell, "PART_SettingsIndicator").IsVisible);
                Assert.False(FindVisualByName<Border>(shell, "PART_AskAvaIndicator").IsVisible);

                dashboardVm.OpenFeature(FeatureIds.Assistant);
                Settle(window);

                Assert.True(dashboardVm.IsAskAvaActive);
                Assert.False(dashboardVm.IsSettingsActive);
                Assert.True(shell.IsAskAvaActive);
                Assert.False(shell.IsSettingsActive);
                Assert.Null(shell.ActiveNavId);
                Assert.False(dashboardVm.SpatialPrimaryNavItems.Single(x => x.Id == "overview").IsActive);
                Assert.Contains("active", Assert.IsType<Button>(FindVisualByName<Button>(shell, "PART_AskAvaButton")).Classes);
                Assert.True(FindVisualByName<Border>(shell, "PART_AskAvaIndicator").IsVisible);
                Assert.False(FindVisualByName<Border>(shell, "PART_SettingsIndicator").IsVisible);

                // Switch to compact portrait phone width and verify >=44x44 compact header actions.
                window.Width = 390;
                window.Height = 844;
                Settle(window);

                var compactPanel = FindVisualByName<Control>(shell, "PART_CompactActionsPanel");
                var compactAskAva = FindVisualByName<Button>(shell, "PART_CompactAskAvaButton");
                var compactSettings = FindVisualByName<Button>(shell, "PART_CompactSettingsButton");
                Assert.True(compactPanel.IsVisible);
                Assert.True(compactAskAva.IsVisible);
                Assert.True(compactSettings.IsVisible);
                Assert.True(compactAskAva.Bounds.Width >= 44 && compactAskAva.Bounds.Height >= 44,
                    $"Compact Ask Ava button must be >=44x44, got {compactAskAva.Bounds.Width}x{compactAskAva.Bounds.Height}.");
                Assert.True(compactSettings.Bounds.Width >= 44 && compactSettings.Bounds.Height >= 44,
                    $"Compact Settings button must be >=44x44, got {compactSettings.Bounds.Width}x{compactSettings.Bounds.Height}.");

                // Landscape compact transition preserves active Settings highlight without restoring Overview highlight.
                dashboardVm.OpenFeature(FeatureIds.Settings);
                Settle(window);
                Assert.True(shell.IsSettingsActive);
                Assert.Null(shell.ActiveNavId);
                Assert.False(dashboardVm.SpatialPrimaryNavItems.Single(x => x.Id == "overview").IsActive);

                await dashboardVm.OnNavigatedFromAsync();
            }
            finally
            {
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SovereignGold_GlobalProgressBar_AndAccountTrend_ResolveInnvtAccentBrush(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch(() =>
        {
            var app = Assert.IsAssignableFrom<Avalonia.Application>(Avalonia.Application.Current);
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

            var standardProgress = new ProgressBar { Value = 55, Maximum = 100 };
            var loadingBar = new ProgressBar { Value = 40, Maximum = 100, Classes = { "LoadingBar" } };
            var accountView = new AccountWorkspaceDetailView();
            var host = new StackPanel
            {
                Spacing = 8,
                Children = { standardProgress, loadingBar, accountView },
            };
            var window = new Window
            {
                Content = host,
                Width = 640,
                Height = 720,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                Settle(window);

                Assert.True(window.TryFindResource("InnvtAccentBrush", window.ActualThemeVariant, out var accentObj));
                var resolvedAccent = Assert.IsAssignableFrom<ISolidColorBrush>(accentObj);
                var progressForeground = Assert.IsAssignableFrom<ISolidColorBrush>(standardProgress.Foreground);
                Assert.Equal(resolvedAccent.Color, progressForeground.Color);
                Assert.NotEqual(Color.FromRgb(0x19, 0x76, 0xD2), progressForeground.Color);
                Assert.Equal(0d, standardProgress.BorderThickness.Top);
                Assert.Equal(3d, loadingBar.Bounds.Height, 1d);

                window.Classes.Add("high-contrast");
                Settle(window);
                Assert.Equal(new Thickness(2), standardProgress.BorderThickness);
                window.Classes.Remove("high-contrast");

                var trend = Assert.IsType<BalanceTrendChart>(accountView.FindControl<BalanceTrendChart>("AccountTrend"));
                var trendStroke = Assert.IsAssignableFrom<ISolidColorBrush>(trend.Stroke);
                var trendAccent = Assert.IsAssignableFrom<ISolidColorBrush>(trend.AccentBrush);
                Assert.Equal(resolvedAccent.Color, trendStroke.Color);
                Assert.Equal(resolvedAccent.Color, trendAccent.Color);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HomeView_CompactWidth_ReflowsSavingsChipTopRight_AndPreventsDeltaBadgeClip()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch<bool>(async () =>
        {
            var (provider, _) = BuildDashboardServices();
            await using var _ = provider;
            var homeVm = provider.GetRequiredService<HomeViewModel>();
            var homeView = new HomeView { DataContext = homeVm };
            var window = new Window { Content = homeView, Width = 1024, Height = 760 };
            try
            {
                window.Show();
                await homeVm.OnNavigatedToAsync();
                Settle(window);

                var label = Assert.IsType<TextBlock>(homeView.FindControl<TextBlock>("HeroNetWorthLabel"));
                var stack = Assert.IsType<StackPanel>(homeView.FindControl<StackPanel>("HeroNetWorthStack"));
                var chip = Assert.IsAssignableFrom<Control>(homeView.FindControl<Control>("SavingsRateChip"));
                var sparklineStack = Assert.IsType<StackPanel>(homeView.FindControl<StackPanel>("HeroSparklineStack"));
                var chart = Assert.IsType<BalanceTrendChart>(homeView.FindControl<BalanceTrendChart>("HeroBalanceTrendChart"));
                Assert.Equal(0, Grid.GetRow(label));
                Assert.Equal(0, Grid.GetColumn(label));
                Assert.Equal(1, Grid.GetRow(stack));
                Assert.Equal(0, Grid.GetColumn(stack));
                Assert.Equal(1, Grid.GetColumnSpan(stack));
                Assert.Equal(1, Grid.GetRow(sparklineStack));
                Assert.Equal(1, Grid.GetColumn(sparklineStack));
                Assert.Equal(1, Grid.GetColumnSpan(sparklineStack));
                Assert.Equal(160d, chart.Width);

                window.Width = 390;
                window.Height = 844;
                Settle(window);

                Assert.Equal(0, Grid.GetRow(label));
                Assert.Equal(0, Grid.GetColumn(label));
                Assert.Equal(0, Grid.GetRow(chip));
                Assert.Equal(1, Grid.GetColumn(chip));
                Assert.Equal(1, Grid.GetRow(stack));
                Assert.Equal(0, Grid.GetColumn(stack));
                Assert.Equal(2, Grid.GetColumnSpan(stack));
                Assert.Equal(2, Grid.GetRow(sparklineStack));
                Assert.Equal(0, Grid.GetColumn(sparklineStack));
                Assert.Equal(2, Grid.GetColumnSpan(sparklineStack));
                Assert.True(double.IsNaN(chart.Width));

                var positiveBadge = Assert.IsType<Border>(homeView.FindControl<Border>("NetWorthPositiveBadge"));
                var badgeText = Assert.Single(positiveBadge.GetVisualDescendants().OfType<SensitiveTextBlock>());
                Assert.True(positiveBadge.IsVisible);
                Assert.Equal(TextWrapping.Wrap, badgeText.TextWrapping);
                Assert.False(string.IsNullOrWhiteSpace(badgeText.Text));
                Assert.True(stack.Bounds.Width >= 300d,
                    $"Compact HeroNetWorthStack should span full card width at 390px, got {stack.Bounds.Width}.");
                Assert.True(positiveBadge.Bounds.Width > 0 && positiveBadge.Bounds.Right <= stack.Bounds.Right + 0.5,
                    $"Compact delta badge clipped: badgeRight={positiveBadge.Bounds.Right}, stackRight={stack.Bounds.Right}.");
                Assert.True(badgeText.Bounds.Width > 0 && badgeText.Bounds.Right <= positiveBadge.Bounds.Width + 0.5,
                    $"Compact delta text clipped inside badge: textRight={badgeText.Bounds.Right}, badgeWidth={positiveBadge.Bounds.Width}.");

                await homeVm.OnNavigatedFromAsync();
            }
            finally
            {
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SovereignGold_PlanView_SelectedTabPipe_ResolvesInnvtAccentBrush_InLightAndDark(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch(() =>
        {
            var app = Assert.IsAssignableFrom<Avalonia.Application>(Avalonia.Application.Current);
            var previousTheme = app.RequestedThemeVariant;
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

            var planVm = new PlanViewModel(null!, null!, null!, null!);
            var view = new PlanView { DataContext = planVm };
            view.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            var window = new Window
            {
                Content = view,
                Width = 390,
                Height = 844,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                Settle(window);

                Assert.True(window.TryFindResource("InnvtAccentBrush", window.ActualThemeVariant, out var accentObj));
                var resolvedAccent = Assert.IsAssignableFrom<ISolidColorBrush>(accentObj);

                var detailsTab = Assert.IsType<Avalonia.Controls.TabItem>(view.FindControl<Avalonia.Controls.TabItem>("PlanDetailsTab"));
                Assert.True(detailsTab.IsSelected);
                var pipe = Assert.Single(
                    detailsTab.GetTemplateDescendants().OfType<Control>(),
                    control => control.Name == "PART_SelectedPipe");
                Assert.True(pipe.IsEffectivelyVisible);
                var pipeBrush = pipe switch
                {
                    Avalonia.Controls.Shapes.Shape shape => Assert.IsAssignableFrom<ISolidColorBrush>(shape.Fill),
                    Border border => Assert.IsAssignableFrom<ISolidColorBrush>(border.Background),
                    _ => throw new Xunit.Sdk.XunitException($"Unexpected PART_SelectedPipe control type: {pipe.GetType().FullName}"),
                };
                Assert.Equal(resolvedAccent.Color, pipeBrush.Color);
            }
            finally
            {
                window.Close();
                app.RequestedThemeVariant = previousTheme;
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task UnifiedAgendaView_EmptyCue_HasLineHeightAndBottomPadding_ToPreventBaselineClip()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch(() =>
        {
            var agendaView = new UnifiedAgendaView();
            agendaView.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            var window = new Window
            {
                Content = agendaView,
                Width = 390,
                Height = 844,
                RequestedThemeVariant = ThemeVariant.Dark,
            };
            try
            {
                window.Show();
                Settle(window);

                var emptyCue = Assert.IsType<TextBlock>(agendaView.FindControl<TextBlock>("AgendaEmptyCue"));
                Assert.True(emptyCue.LineHeight >= 26d, $"Expected AgendaEmptyCue.LineHeight >= 26, got {emptyCue.LineHeight}.");
                Assert.True(emptyCue.Padding.Bottom >= 10d, $"Expected AgendaEmptyCue.Padding.Bottom >= 10, got {emptyCue.Padding.Bottom}.");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PlanView_LoanEmiSubmitRow_SitsBelowInterestInput_AndReflowsWithInputPane()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch(() =>
        {
            var planVm = new PlanViewModel(null!, null!, null!, null!);
            var planView = new PlanView { DataContext = planVm };
            planView.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            var shell = new InnvtSpatialShell
            {
                AppName = "Kanakkupilla",
                Content = planView,
            };
            var window = new Window { Content = shell, Width = 390, Height = 844 };
            try
            {
                window.Show();
                Settle(window);

                var rateBox = Assert.IsType<TextBox>(planView.FindControl<TextBox>("LoanInterestRateInput"));
                var addLoanButton = Assert.IsType<Button>(planView.FindControl<Button>("AddLoanEmiButton"));
                var rateContainer = Assert.IsAssignableFrom<Control>(rateBox.Parent);
                var buttonContainer = Assert.IsAssignableFrom<Control>(addLoanButton.Parent);
                Assert.True(Grid.GetRow(buttonContainer) > Grid.GetRow(rateContainer),
                    $"AddLoanEmiButton row ({Grid.GetRow(buttonContainer)}) must be below LoanInterestRateInput row ({Grid.GetRow(rateContainer)}).");

                var rateBottom = rateBox.TranslatePoint(new Point(0, rateBox.Bounds.Height), planView);
                var buttonTop = addLoanButton.TranslatePoint(new Point(0, 0), planView);
                Assert.True(rateBottom.HasValue && buttonTop.HasValue);
                Assert.True(buttonTop.Value.Y >= rateBottom.Value.Y - 0.5,
                    $"AddLoanEmiButton top ({buttonTop.Value.Y}) must sit below LoanInterestRateInput bottom ({rateBottom.Value.Y}).");

                shell.ApplyInputPaneStateForTesting(InputPaneState.Open, new Rect(0, 520, 390, 324));
                Settle(window);
                Assert.True(shell.KeyboardInsetBottom >= 320d,
                    $"Expected InnvtSpatialShell KeyboardInsetBottom >= 320, got {shell.KeyboardInsetBottom}.");
                shell.ApplyInputPaneStateForTesting(InputPaneState.Closed, default);
                Settle(window);
                Assert.Equal(0d, shell.KeyboardInsetBottom);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OnboardingView_ReflowsPhilosophyCardsAndTipBadge_AtCompactPhoneWidth()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave35UiParityTests));
        await session.Dispatch(() =>
        {
            var view = new OnboardingView();
            view.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            var window = new Window { Content = view, Width = 390, Height = 844 };
            try
            {
                window.Show();
                Settle(window);

                var philosophyGrid = Assert.IsType<Grid>(view.FindControl<Grid>("PhilosophyGrid"));
                var card0 = Assert.IsType<Border>(view.FindControl<Border>("PhilosophyCard0"));
                var card1 = Assert.IsType<Border>(view.FindControl<Border>("PhilosophyCard1"));
                var card2 = Assert.IsType<Border>(view.FindControl<Border>("PhilosophyCard2"));
                var tipGrid = Assert.IsType<Grid>(view.FindControl<Grid>("FinancialTipGrid"));
                var tipContent = Assert.IsType<StackPanel>(view.FindControl<StackPanel>("FinancialTipContent"));
                var currencyBadge = Assert.IsType<Border>(view.FindControl<Border>("CurrencyBadge"));

                Assert.Single(philosophyGrid.ColumnDefinitions);
                Assert.Equal(0, Grid.GetRow(card0));
                Assert.Equal(1, Grid.GetRow(card1));
                Assert.Equal(2, Grid.GetRow(card2));
                Assert.True(card0.Bounds.Width >= 280d,
                    $"Compact PhilosophyCard0 width ({card0.Bounds.Width}) must avoid narrow clipping.");

                Assert.Equal(2, tipGrid.ColumnDefinitions.Count);
                Assert.Equal(1, Grid.GetColumn(currencyBadge));
                Assert.Equal(1, Grid.GetRow(currencyBadge));
                Assert.True(tipContent.Bounds.Width >= 220d,
                    $"Compact FinancialTipContent width ({tipContent.Bounds.Width}) must prevent mid-word wrapping.");

                window.Width = 1280;
                window.Height = 800;
                Settle(window);

                Assert.Equal(3, philosophyGrid.ColumnDefinitions.Count);
                Assert.Equal(0, Grid.GetColumn(card0));
                Assert.Equal(1, Grid.GetColumn(card1));
                Assert.Equal(2, Grid.GetColumn(card2));
                Assert.Equal(0, Grid.GetRow(card2));
                Assert.Equal(3, tipGrid.ColumnDefinitions.Count);
                Assert.Equal(2, Grid.GetColumn(currencyBadge));
                Assert.Equal(0, Grid.GetRow(currencyBadge));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static (ServiceProvider Provider, DashboardViewModel Dashboard) BuildDashboardServices()
    {
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(isLockRequired: false);
        lockState.Unlock();

        var services = new ServiceCollection();
        var localization = new LocalizationStub();
        services.AddSingleton<IAppLockState>(lockState);
        services.AddSingleton<IPrivacyPresentationState>(new PrivacyPresentationState());
        services.AddSingleton<IHostTopLevelAccessor>(new HostTopLevelAccessor());
        services.AddSingleton<INativeAccessRationaleState>(new NativeAccessRationaleState(localization));
        services.AddSingleton<IAppReadinessReporter>(new NullAppReadinessReporter());
        services.AddSingleton<ILiteracyContentService>(new Wave35LiteracyStub());
        services.AddSingleton(TimeProvider.System);

        var themeService = RecordingServiceProxy.Create<IThemeService>((method, _) => method.Name switch
        {
            "get_CurrentTheme" => AppTheme.Light,
            "add_ThemeChanged" or "remove_ThemeChanged" => null,
            _ => null,
        });
        var fontPrefs = RecordingServiceProxy.Create<IFontScalePreferenceService>((method, _) =>
            method.Name == nameof(IFontScalePreferenceService.GetScaleAsync)
                ? Task.FromResult(IFontScalePreferenceService.DefaultScale)
                : null);
        var fontService = RecordingServiceProxy.Create<IFontScaleService>((method, _) => method.Name switch
        {
            "get_CurrentScale" or "get_UserScale" => 1.0,
            _ => null,
        });
        var navigation = RecordingServiceProxy.Create<INavigationService>((method, _) => method.Name switch
        {
            "get_CanGoBack" or "get_CanHandleBackRequest" => false,
            "TryGoBack" or "TryHandleBackRequest" => false,
            _ => null,
        });
        var lifecycle = RecordingServiceProxy.Create<IAppLifecycleCoordinator>((_, _) => null);
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) => method.Name switch
        {
            "get_Generation" => 1L,
            _ => null,
        });
        var gatewayLifetime = RecordingServiceProxy.Create<IGatewayConnectionLifetime>((method, _) => method.Name switch
        {
            "get_IsForeground" => true,
            _ => null,
        });
        var dashboardService = new DashboardSummaryStub();
        var navPreferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
            method.Name == nameof(INavigationPreferenceService.GetLayoutAsync)
                ? Task.FromResult(new NavigationLayoutDto([FeatureIds.Dashboard, FeatureIds.Accounts, FeatureIds.Plan, FeatureIds.Goals]))
                : Task.CompletedTask);
        var assistantService = RecordingServiceProxy.Create<ILocalAssistantService>((_, _) =>
            Task.FromResult(new LocalAssistantResultDto("Ready", FeatureIds.More, false, false, false)));
        var backupService = RecordingServiceProxy.Create<IBackupService>((method, _) =>
            method.Name == nameof(IBackupService.GetDatabaseSizeAsync)
                ? Task.FromResult(4096L)
                : null);
        var setupService = new Wave35SetupStub();
        var exportService = RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) => null);
        var userFiles = RecordingServiceProxy.Create<IUserFileService>((_, _) => null);
        var biometrics = RecordingServiceProxy.Create<IBiometricUnlockService>((method, _) =>
            method.Name == "get_IsAvailable" ? false : Task.FromResult(false));
        var resetService = RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) => null);

        services.AddSingleton(themeService);
        services.AddSingleton<ILocalizationService>(localization);
        services.AddSingleton(fontService);
        services.AddSingleton(navigation);
        services.AddSingleton(lifecycle);
        services.AddSingleton(operations);
        services.AddSingleton(gatewayLifetime);
        services.AddSingleton(userFiles);
        services.AddSingleton(biometrics);

        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, navPreferences);
        services.AddKeyedSingleton<IPhaseOneDashboardService>(LocalDataServiceKeys.Ui, dashboardService);
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, assistantService);
        services.AddKeyedSingleton<IPhaseOneSetupService>(LocalDataServiceKeys.Ui, setupService);
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, backupService);
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, exportService);
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, fontPrefs);
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, resetService);

        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<DashboardViewModel>();

        var provider = services.BuildServiceProvider();
        return (provider, provider.GetRequiredService<DashboardViewModel>());
    }

    private static T FindVisualByName<T>(Visual root, string name) where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), control => control.Name == name);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private sealed class Wave35LiteracyStub : ILiteracyContentService
    {
        public string GetInlineGuidance(string key) => "Local guidance.";
    }

    private sealed class Wave35SetupStub : SetupServiceStub
    {
        public override Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default)
            => Task.FromResult(new SecuritySettingsDto(false, false, false));

        public override Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default)
            => Task.FromResult(false);

        public override Task<string> GetPreferredLanguageAsync(CancellationToken ct = default)
            => Task.FromResult("en");

        public override Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default)
            => Task.FromResult(ThemePreference.System);
    }

    private sealed class LocalizationStub : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }

    private sealed class DashboardSummaryStub : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                4_862_450m,
                248_000m,
                163_500m,
                84_500m,
                21,
                2,
                1,
                18_500m,
                1,
                1_490m,
                [],
                new PhaseOneSetupStatusDto(true, true, 2, 1, 1, 0, 0, 0),
                BalanceSheet: new BalanceSheetSnapshotDto(
                    Currency.INR,
                    2_000_000m,
                    3_712_450m,
                    0m,
                    5_712_450m,
                    850_000m,
                    4_862_450m,
                    true,
                    [],
                    [],
                    [],
                    [])));
    }
}
