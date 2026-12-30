// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave26SpatialShellTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task DashboardView_PlugsIntoInnvtSpatialShell_WithUnifiedOrderAndZone3Footer()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave26SpatialShellTests));
        await session.Dispatch<bool>(async () =>
        {
            var services = BuildServices(cashflow: -699m);
            await using var provider = services;
            var vm = provider.GetRequiredService<DashboardViewModel>();
            await vm.OnNavigatedToAsync();

            var view = new DashboardView { DataContext = vm };
            var window = new Window { Width = 1280, Height = 800, Content = view };
            try
            {
                window.RequestedThemeVariant = ThemeVariant.Dark;
                InnvtWindowChrome.SetEnableUnifiedChrome(window, true);
                InnvtWindowChrome.ApplyForMaterial(window, isSolid: false);
                window.Show();
                Settle(window);

                Assert.Equal(Brushes.Transparent, window.Background);
                Assert.Contains(WindowTransparencyLevel.AcrylicBlur, window.TransparencyLevelHint);
                Assert.Equal(52d, window.ExtendClientAreaTitleBarHeightHint);
                Assert.Equal(Brushes.Transparent, view.Background);

                var shell = Assert.IsType<InnvtSpatialShell>(view.FindControl<InnvtSpatialShell>("SpatialShell"));
                Assert.Equal("Kanakkupilla", shell.AppName);
                Assert.Equal("home", shell.AppIconId);
                Assert.Equal("overview", shell.ActiveNavId);
                Assert.Equal("Overview", shell.ActiveSectionTitle);
                Assert.Equal(["overview", "accounts", "cashflow", "goals"],
                    shell.PrimaryNavItems.Select(item => item.Id).ToArray());
                Assert.Equal(["Overview", "Accounts", "Cashflow & Budget", "Goals & Assets"],
                    shell.PrimaryNavItems.Select(item => item.Label).ToArray());
                Assert.True(shell.PrimaryNavItems[0].IsActive);
                Assert.Equal(FeatureIds.Dashboard, vm.SelectedFeatureId);

                Assert.Equal("Ask Ava", shell.AskAvaLabel);
                Assert.Equal("50/50", shell.AskAvaBadge);
                Assert.Equal("Settings", shell.SettingsLabel);
                Assert.Equal("Personal Workspace", shell.WorkspaceName);
                Assert.Equal("Encrypted · Local", shell.WorkspaceStatus);

                Assert.Null(view.FindControl<Control>("VaultStatusPill"));
                Assert.Null(view.FindControl<Control>("SidebarFooterBadge"));

                var topBarButtons = new[]
                {
                    view.FindControl<Button>("MaskAmountButton")!,
                    view.FindControl<Button>("ThemeToggleButton")!,
                    view.FindControl<Button>("AddEntryButton")!,
                };
                foreach (var btn in topBarButtons)
                {
                    Assert.True(btn.IsVisible);
                    Assert.Equal(32d, btn.MinHeight);
                    Assert.Equal(new CornerRadius(8), btn.CornerRadius);
                }

                // Responsive mobile collapses sidebar to 50px VisionOS ornament dock and keeps topbar unclipped
                window.Width = 390;
                window.Height = 844;
                Settle(window);
                Assert.True(shell.IsCompactLayout);
                Assert.False(view.FindControl<Button>("MaskAmountButton")!.IsVisible);
                Assert.False(view.FindControl<Button>("ThemeToggleButton")!.IsVisible);
                Assert.True(view.FindControl<Button>("AddEntryButton")!.IsVisible);
                var ornament = shell.GetVisualDescendants().OfType<GlassSurface>()
                    .First(s => s.Name == "PART_MobileOrnament");
                Assert.True(ornament.IsVisible);
                Assert.Equal(50d, ornament.Bounds.Height);
                Assert.Equal(new CornerRadius(25), ornament.CornerRadius);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DashboardView_Zone3AskAva_RendersAvaSereneHoverMonochromeMark_AcrossLightAndDark()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave26SpatialShellTests));
        await session.Dispatch<bool>(async () =>
        {
            var services = BuildServices(cashflow: 84500m);
            await using var provider = services;
            var vm = provider.GetRequiredService<DashboardViewModel>();
            await vm.OnNavigatedToAsync();

            var view = new DashboardView { DataContext = vm };
            var window = new Window { Width = 1280, Height = 800, Content = view };
            try
            {
                InnvtWindowChrome.SetEnableUnifiedChrome(window, true);
                InnvtWindowChrome.ApplyForMaterial(window, isSolid: false);
                window.Show();

                foreach (var isDark in new[] { false, true })
                {
                    window.RequestedThemeVariant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
                    Settle(window);

                    var shell = Assert.IsType<InnvtSpatialShell>(view.FindControl<InnvtSpatialShell>("SpatialShell"));
                    var askAvaBtn = shell.GetVisualDescendants().OfType<Button>()
                        .Single(b => b.Name == "PART_AskAvaButton");

                    Assert.Empty(askAvaBtn.GetVisualDescendants().OfType<IconView>());

                    var askAvaMark = askAvaBtn.GetVisualDescendants()
                        .OfType<global::Avalonia.Controls.Shapes.Path>()
                        .Single(p => p.Name == "PART_AskAvaMark");

                    Assert.True(askAvaMark.IsVisible);
                    Assert.Equal(Stretch.Uniform, askAvaMark.Stretch);
                    Assert.Equal(15d, askAvaMark.Width);
                    Assert.Equal(15d, askAvaMark.Height);
                    Assert.True(askAvaMark.Bounds.Width > 0d);
                    Assert.True(askAvaMark.Bounds.Height > 0d);
                    Assert.Null(askAvaMark.Effect);

                    var geometry = Assert.IsAssignableFrom<Geometry>(askAvaMark.Data);
                    var expectedBounds = InnvtBrandMarks.CreateAvaSereneHoverMonochromeGeometry().Bounds;
                    Assert.Equal(expectedBounds, geometry.Bounds);
                    // Head spans right/top (~813, ~113), Fin reaches left (211.5), Hull reaches bottom (916.1).
                    Assert.True(geometry.Bounds.Left <= 212d && geometry.Bounds.Top <= 120d);
                    Assert.True(geometry.Bounds.Right >= 808d && geometry.Bounds.Bottom >= 915d);
                    Assert.Contains(InnvtBrandMarks.AvaSereneHoverHeadPathData, InnvtBrandMarks.AvaSereneHoverMonochromePathData, StringComparison.Ordinal);
                    Assert.Contains(InnvtBrandMarks.AvaSereneHoverFinPathData, InnvtBrandMarks.AvaSereneHoverMonochromePathData, StringComparison.Ordinal);
                    Assert.Contains(InnvtBrandMarks.AvaSereneHoverHullPathData, InnvtBrandMarks.AvaSereneHoverMonochromePathData, StringComparison.Ordinal);

                    var buttonFg = Assert.IsAssignableFrom<ISolidColorBrush>(askAvaBtn.Foreground);
                    var fillBrush = Assert.IsAssignableFrom<ISolidColorBrush>(askAvaMark.Fill);
                    Assert.Equal(buttonFg.Color, fillBrush.Color);
                    if (isDark)
                    {
                        Assert.True(fillBrush.Color.R >= 0xF0 && fillBrush.Color.G >= 0xF0 && fillBrush.Color.B >= 0xF0);
                    }
                    else
                    {
                        Assert.True(fillBrush.Color.R <= 0x20 && fillBrush.Color.G <= 0x20 && fillBrush.Color.B <= 0x25);
                    }
                }
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HomeViewModel_And_BrushedChampagneGold_Tokens_RespectPolarityContrastAndTransparency()
    {
        var lockState = new AppLockState(TimeProvider.System);
        var negHome = new HomeViewModel(
            new StubDashboard(cashflow: -699m),
            new StubLiteracy(),
            new StubNav(),
            lockState,
            new StubReadiness());
        await negHome.OnNavigatedToAsync();

        Assert.True(negHome.IsMonthlyCashFlowNegative);
        Assert.False(negHome.IsMonthlyCashFlowPositive);
        Assert.False(negHome.IsMonthlyCashFlowNeutral);
        Assert.StartsWith("-", negHome.MonthlyCashFlowDisplayText, StringComparison.Ordinal);

        var posHome = new HomeViewModel(
            new StubDashboard(cashflow: 84500m),
            new StubLiteracy(),
            new StubNav(),
            lockState,
            new StubReadiness());
        await posHome.OnNavigatedToAsync();

        Assert.True(posHome.IsMonthlyCashFlowPositive);
        Assert.False(posHome.IsMonthlyCashFlowNegative);
        Assert.StartsWith("+", posHome.MonthlyCashFlowDisplayText, StringComparison.Ordinal);

        var zeroHome = new HomeViewModel(
            new StubDashboard(cashflow: 0m),
            new StubLiteracy(),
            new StubNav(),
            lockState,
            new StubReadiness());
        await zeroHome.OnNavigatedToAsync();

        Assert.True(zeroHome.IsMonthlyCashFlowNeutral);
        Assert.False(zeroHome.IsMonthlyCashFlowPositive);
        Assert.False(zeroHome.IsMonthlyCashFlowNegative);

        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave26SpatialShellTests));
        await session.Dispatch(() =>
        {
            var app = Avalonia.Application.Current!;
            Assert.True(app.Resources.TryGetResource("InnvtAccentBrush", ThemeVariant.Dark, out var darkAccent));
            Assert.Equal(Color.Parse("#E0B44A"), Assert.IsAssignableFrom<ISolidColorBrush>(darkAccent).Color);
            Assert.True(app.Resources.TryGetResource("InnvtOnAccentBrush", ThemeVariant.Dark, out var darkOnAccent));
            Assert.Equal(Color.Parse("#14120A"), Assert.IsAssignableFrom<ISolidColorBrush>(darkOnAccent).Color);
            Assert.True(app.Resources.TryGetResource("InnvtErrorBrush", ThemeVariant.Dark, out var darkErr));
            Assert.Equal(Color.Parse("#FB7185"), Assert.IsAssignableFrom<ISolidColorBrush>(darkErr).Color);
            Assert.True(app.Resources.TryGetResource("InnvtGlassBrush", ThemeVariant.Dark, out var darkGlass));
            Assert.Equal(Color.Parse("#A30F1117"), Assert.IsAssignableFrom<ISolidColorBrush>(darkGlass).Color);

            Assert.True(app.Resources.TryGetResource("InnvtAccentBrush", ThemeVariant.Light, out var lightAccent));
            Assert.Equal(Color.Parse("#996E0F"), Assert.IsAssignableFrom<ISolidColorBrush>(lightAccent).Color);
            Assert.True(app.Resources.TryGetResource("InnvtOnAccentBrush", ThemeVariant.Light, out var lightOnAccent));
            Assert.Equal(Color.Parse("#FFFFFF"), Assert.IsAssignableFrom<ISolidColorBrush>(lightOnAccent).Color);
            Assert.True(app.Resources.TryGetResource("InnvtErrorBrush", ThemeVariant.Light, out var lightErr));
            Assert.Equal(Color.Parse("#BE123C"), Assert.IsAssignableFrom<ISolidColorBrush>(lightErr).Color);
            Assert.True(app.Resources.TryGetResource("InnvtGlassBrush", ThemeVariant.Light, out var lightGlass));
            Assert.Equal(Color.Parse("#A3FFFFFF"), Assert.IsAssignableFrom<ISolidColorBrush>(lightGlass).Color);
        }, CancellationToken.None);
    }

    private static ServiceProvider BuildServices(decimal cashflow)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppLockState>(new AppLockState(TimeProvider.System));
        services.AddSingleton<IAppReadinessReporter>(new StubReadiness());
        services.AddSingleton<ILiteracyContentService>(new StubLiteracy());
        services.AddSingleton<INavigationService>(new StubNav());
        services.AddSingleton<INavigationPreferenceService>(new StubNavPrefs());
        services.AddKeyedSingleton<INavigationPreferenceService>(LocalDataServiceKeys.Ui, new StubNavPrefs());
        services.AddKeyedSingleton<IPhaseOneDashboardService>(LocalDataServiceKeys.Ui, new StubDashboard(cashflow));
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<DashboardViewModel>();
        return services.BuildServiceProvider();
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
        window.UpdateLayout();
    }

    private sealed class StubReadiness : IAppReadinessReporter
    {
        public void Mark(string state) { }
        public void ReportFailure(string operation, Exception exception) { }
        public void ReportReady(string destination) { }
    }

    private sealed class StubLiteracy : ILiteracyContentService
    {
        public string GetInlineGuidance(string key) => "Dining spend is 8% above monthly rhythm — on track overall.";
    }

    private sealed class StubNav : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { }
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
    }

    private sealed class StubNavPrefs : INavigationPreferenceService
    {
        public Task<NavigationLayoutDto> GetLayoutAsync(CancellationToken ct = default)
            => Task.FromResult(new NavigationLayoutDto([FeatureIds.Dashboard, FeatureIds.Accounts, FeatureIds.Plan, FeatureIds.Goals]));
        public Task SaveLayoutAsync(IReadOnlyList<string> slotFeatureIds, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubDashboard(decimal cashflow) : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency: Currency.INR,
                NetWorth: 4862450m,
                MonthlyIncome: 248000m,
                MonthlyCommittedExpense: 248000m - cashflow,
                MonthlyCashFlow: cashflow,
                FinancialSnapshotScore: 84,
                AccountCount: 4,
                ActiveLoanEmiCount: 1,
                MonthlyEmiTotal: 12000m,
                ActiveSubscriptionCount: 2,
                MonthlySubscriptionTotal: 6450m,
                Alerts: [],
                SetupStatus: new PhaseOneSetupStatusDto(true, true, 1, 4, 1, 2, 0, 1, SetupState.Completed),
                SelectedMonth: new DateOnly(2026, 12, 1),
                BalanceSheet: new BalanceSheetSnapshotDto(
                    Currency.INR, 1850000m, 3862450m, 0m, 5712450m, 850000m, 4862450m,
                    true, [], [], [], []),
                IsCurrencyComplete: true,
                MonthlyRequiredObligations: 18450m,
                AreRequiredObligationsCurrencyComplete: true));
    }
}
