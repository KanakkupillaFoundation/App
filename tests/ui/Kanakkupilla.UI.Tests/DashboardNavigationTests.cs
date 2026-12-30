using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Design;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class DashboardNavigationTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task AllAssignableDestinationsKeepTheirIdsAndCanonicalDecorativeMetadata()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            foreach (var group in UiFeatureCatalog.All.Select(item => item.FeatureId).Chunk(4))
            {
                host.Slots = group.Concat(FeatureIds.AllBottomAssignable)
                    .Distinct(StringComparer.Ordinal).Take(4).ToArray();
                await host.EnterAsync();
                Assert.Equal(host.Slots.Append(FeatureIds.More), host.Shell.Navigation.Items.Select(item => item.Id));
                Assert.Equal(5, host.Shell.Navigation.Items.Count);
                foreach (var item in host.Shell.Navigation.Items)
                {
                    Assert.False(string.IsNullOrWhiteSpace(item.Label));
                    Assert.True(IconGeometry.Data.ContainsKey(Assert.IsType<NavigationIcon>(item.Icon).CanonicalId));
                    Assert.True(host.Shell.Navigation.ActivateCommand.CanExecute(item.Id));
                }
                Assert.False(host.Shell.Navigation.ActivateCommand.CanExecute(" DASHBOARD "));
                Assert.False(host.Shell.Navigation.ActivateCommand.CanExecute("unknown"));
                Assert.False(host.Shell.Navigation.ActivateCommand.CanExecute(null));
                await host.Shell.OnNavigatedFromAsync();
            }
            Assert.Equal(22, FeatureIds.AllBottomAssignable.Count);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AutomationRouteUsesFreshExplicitHostViewsAndKeepsThemAcrossShellReflow()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            host.Slots = [FeatureIds.Automation, FeatureIds.Income, FeatureIds.Dashboard, FeatureIds.Emis];
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window { Width = 390, Height = 800, Content = view };
            try
            {
                window.Show();
                using var rootLease = host.Roots.Attach(view);
                Settle(window);
                var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
                var activeContent = view.FindControl<ContentControl>("DashboardActiveContent")!;
                Assert.True(spatialShell.IsCompactLayout);
                Assert.IsType<ViewLocator>(activeContent.ContentTemplate);
                host.Shell.Navigation.ActivateCommand.Execute(FeatureIds.Automation);
                Settle(window);
                Assert.Equal(FeatureIds.Automation, host.Shell.SelectedFeatureId);
                Assert.Same(host.Automation, host.Shell.ActiveTab);
                Assert.Same(host.Automation, activeContent.Content);
                Assert.Same(host.Automation, spatialShell.MainContent is ContentControl content ? content.Content : activeContent.Content);
                var first = view.GetVisualDescendants().OfType<CashFlowAutomationView>().Single();
                Assert.Same(host.Automation, first.DataContext);
                Assert.Equal(1, host.AutomationReads);
                var firstParent = first.GetVisualParent();

                window.Width = 1200;
                Settle(window);
                Assert.False(spatialShell.IsCompactLayout);
                Assert.Same(first, view.GetVisualDescendants().OfType<CashFlowAutomationView>().Single());
                Assert.Same(firstParent, first.GetVisualParent());
                view.IsVisible = false;
                Settle(window);
                view.IsVisible = true;
                Settle(window);
                Assert.Same(first, view.GetVisualDescendants().OfType<CashFlowAutomationView>().Single());
                Assert.Equal(1, host.AutomationReads);

                var template = activeContent.ContentTemplate;
                activeContent.ContentTemplate = null;
                Settle(window);
                activeContent.ContentTemplate = template;
                Settle(window);
                var replacement = view.GetVisualDescendants().OfType<CashFlowAutomationView>().Single();
                Assert.NotSame(first, replacement);
                Assert.Null(first.GetVisualParent());
                Assert.Null(first.DataContext);
                Assert.Same(host.Automation, replacement.DataContext);
                Assert.Equal(1, host.AutomationReads);

                var locator = new ViewLocator();
                var standalone = Assert.IsType<CashFlowAutomationView>(locator.Build(host.Automation));
                Assert.NotSame(replacement, standalone);
                Assert.Null(standalone.GetVisualParent());
                Assert.Null(standalone.DataContext);
                Assert.Null(locator.Build(null));
                Assert.False(locator.Match(new object()));
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("generation")]
    [InlineData("rationale")]
    [InlineData("replacement")]
    [InlineData("departure")]
    [InlineData("during-check")]
    [InlineData("revisit-during-check")]
    public async Task ExecuteRechecksHostAfterAnEarlierEligibilityResult(string change)
    {
        using var host = new Host();
        await host.EnterAsync();
        var command = host.Shell.Navigation.ActivateCommand;
        Assert.True(command.CanExecute(FeatureIds.More));
        Assert.Equal(new[] { "check", "unlock" }, host.Calls);
        var home = host.Shell.ActiveTab;
        switch (change)
        {
            case "lock": host.Unlocked = false; break;
            case "generation": host.Generation++; break;
            case "rationale": host.RationaleVisible = true; break;
            case "replacement": host.CurrentRoot = new MoreViewModel(_ => { }); break;
            case "departure": await host.Shell.OnNavigatedFromAsync(); break;
            case "during-check": host.OnCheck = () => host.Generation++; break;
            case "revisit-during-check": host.OnCheck = () => host.Shell.Navigation.Enter(); break;
        }
        host.Calls.Clear();
        command.Execute(FeatureIds.More);
        Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
        Assert.Same(home, host.Shell.ActiveTab);
        if (host.Calls.Contains("unlock"))
            Assert.True(host.Calls.IndexOf("check") < host.Calls.IndexOf("unlock"));
    }

    [Fact]
    public async Task ActualSharedBarActivatesMoreAndDashboardWhileFocusNeverChangesSelection()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window { Width = 1024, Height = 800, Content = view };
            try
            {
                window.Show();
                using var rootLease = host.Roots.Attach(view);
                Settle(window);
                var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
                var primaryButtons = SpatialPrimaryButtons(spatialShell);
                Assert.Equal(4, primaryButtons.Length);
                Assert.Equal(4, SpatialOrnamentButtons(spatialShell).Length);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(SpatialPart<Button>(spatialShell, "PART_AskAvaButton"))));
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(SpatialPart<Button>(spatialShell, "PART_SettingsButton"))));

                var workspace = SpatialPart<Button>(spatialShell, "PART_WorkspaceButton");
                Assert.True(workspace.Focus());
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
                Assert.Equal("overview", spatialShell.ActiveNavId);
                workspace.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.IsType<MoreViewModel>(host.Shell.ActiveTab);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                Settle(window);

                var dashboard = SpatialPrimaryButton(spatialShell, "overview");
                Assert.True(dashboard.Focus());
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                dashboard.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
                Assert.Equal("overview", spatialShell.ActiveNavId);
                Assert.True(host.Home.Arrivals >= 2);
                Assert.Equal(1, host.Home.Departures);

                host.Shell.SelectedFeatureId = FeatureIds.Assets;
                Assert.Equal(FeatureIds.Assets, host.Shell.SelectedFeatureId);
                Assert.Equal("goals", spatialShell.ActiveNavId);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReplacementHostDuringEligibilityCannotActivateTheStillAttachedOldView()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var oldView = new DashboardView { DataContext = host.Shell };
            var newView = new DashboardView { DataContext = host.Shell };
            var oldWindow = new Window { Width = 390, Height = 800, Content = oldView };
            var newWindow = new Window { Width = 390, Height = 800, Content = newView };
            IHostTopLevelLease? replacement = null;
            try
            {
                oldWindow.Show();
                newWindow.Show();
                using var original = host.Roots.Attach(oldView);
                Settle(oldWindow);
                Settle(newWindow);
                var oldCommand = host.Shell.Navigation.CreateViewCommand(oldView);
                var newCommand = host.Shell.Navigation.CreateViewCommand(newView);
                Assert.True(oldCommand.CanExecute(FeatureIds.More));
                Assert.False(newCommand.CanExecute(FeatureIds.More));
                host.OnCheck = () =>
                {
                    host.OnCheck = null;
                    replacement = host.Roots.Attach(newView);
                };
                oldCommand.Execute(FeatureIds.More);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
                Assert.False(oldCommand.CanExecute(FeatureIds.More));
                original.Dispose();
                Assert.Same(newWindow, host.Roots.Current);
                Assert.True(newCommand.CanExecute(FeatureIds.More));
                newCommand.Execute(FeatureIds.More);
                Assert.IsType<MoreViewModel>(host.Shell.ActiveTab);
                oldWindow.Content = null;
                Settle(oldWindow);
                Assert.False(oldView.TryCaptureDashboardActivation(host.Shell, out _));
                Assert.False(oldCommand.CanExecute(FeatureIds.Dashboard));
            }
            finally
            {
                replacement?.Dispose();
                oldWindow.Close();
                newWindow.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualPaletteAdaptivePlacementAndNewVisitKeepFreshViews(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window
            {
                Width = 390,
                Height = 800,
                Content = view,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                using var rootLease = host.Roots.Attach(view);
                Settle(window);
                var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
                var sidebarSurface = SpatialPart<GlassSurface>(spatialShell, "PART_SidebarSurface");
                var ornamentSurface = SpatialPart<GlassSurface>(spatialShell, "PART_MobileOrnament");
                Assert.True(spatialShell.IsCompactLayout);
                Assert.True(ornamentSurface.IsVisible);
                Assert.False(sidebarSurface.IsVisible);
                Assert.True(SpatialPart<Button>(spatialShell, "PART_CompactAskAvaButton").IsVisible);
                Assert.True(SpatialPart<Button>(spatialShell, "PART_CompactSettingsButton").IsVisible);
                var ornamentIcons = SpatialOrnamentButtons(spatialShell).Select(btn => btn.GetVisualDescendants().OfType<IconView>().Single()).ToArray();
                Assert.Equal(4, ornamentIcons.Length);
                Assert.All(ornamentIcons, icon =>
                {
                    Assert.True(icon.IsResolved);
                    Assert.True(icon.IsDecorative);
                    Assert.False(icon.IsHitTestVisible);
                    Assert.False(icon.Focusable);
                });

                window.Width = 1024;
                Settle(window);
                Assert.False(spatialShell.IsCompactLayout);
                Assert.True(sidebarSurface.IsVisible);
                Assert.False(ornamentSurface.IsVisible);
                var primaryIcons = SpatialPrimaryButtons(spatialShell).Select(btn => btn.GetVisualDescendants().OfType<IconView>().Single()).ToArray();
                Assert.Equal(4, primaryIcons.Length);
                Assert.All(primaryIcons, icon =>
                {
                    Assert.True(icon.IsResolved);
                    Assert.True(icon.IsDecorative);
                    Assert.False(icon.IsHitTestVisible);
                    Assert.False(icon.Focusable);
                });
                Assert.Equal("Kanakkupilla", spatialShell.AppName);
                var selected = SpatialPrimaryButton(spatialShell, "overview");
                var goals = SpatialPrimaryButton(spatialShell, "goals");
                AssertSpatialActivePalette(spatialShell, selected);
                Assert.True(goals.Focus(global::Avalonia.Input.NavigationMethod.Tab));
                Settle(window);
                AssertSpatialFocusAdorner(window, goals);
                var goalsPresenter = NavigationPresenter(goals);
                window.Classes.Add("reduce-motion");
                Settle(window);
                Assert.Null(SpatialPart<Button>(spatialShell, "PART_CompactAskAvaButton").Transitions);
                Assert.Null(SpatialPart<Button>(spatialShell, "PART_CompactSettingsButton").Transitions);
                window.Classes.Remove("reduce-motion");

                window.Classes.Add("high-contrast");
                Settle(window);
                var maskPresenter = NavigationPresenter(view.FindControl<Button>("MaskAmountButton")!);
                AssertResourceBrush(window, "InnvtTextBrush", maskPresenter.BorderBrush);
                Assert.Equal(2, maskPresenter.BorderThickness.Left);
                window.Classes.Remove("high-contrast");
                Settle(window);

                Assert.Equal(1, host.Localization.ListenerCount);
                await host.Shell.OnNavigatedFromAsync();
                var oldItems = host.Shell.Navigation.Items;
                host.Localization.ChangeLanguage(AppLanguage.Tamil);
                Assert.Same(oldItems, host.Shell.Navigation.Items);
                Assert.Equal(0, host.Localization.ListenerCount);
                Assert.False(host.Shell.Navigation.ActivateCommand.CanExecute(FeatureIds.More));
                window.Content = null;
                Settle(window);

                await host.EnterAsync();
                window.Content = view;
                Settle(window);
                Assert.Equal(1, host.Localization.ListenerCount);
                Assert.Contains(host.Shell.Navigation.Items,
                    item => item.Id == FeatureIds.Dashboard && item.Label == "Tamil dashboard label");
                Assert.Equal("overview", spatialShell.ActiveNavId);
                AssertSpatialActivePalette(spatialShell, SpatialPrimaryButton(spatialShell, "overview"));
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualCurrentPaletteInputsUpdateSharedEntriesWithoutLocalStateStyles(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window
            {
                Width = 1024,
                Height = 800,
                Content = view,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                using var rootLease = host.Roots.Attach(view);
                Settle(window);
                var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
                AssertCanonicalSpatialShellStyleOwner(spatialShell);
                var current = SpatialPrimaryButton(spatialShell, "overview");
                var goals = SpatialPrimaryButton(spatialShell, "goals");
                AssertResourceBrush(window, "InnvtAccentBrush", Assert.IsAssignableFrom<IBrush>(spatialShell.Resources["InnvtSpatialResolvedAccentBrush"]));
                AssertSpatialActivePalette(spatialShell, current);

                var customAccent = Color.Parse("#154F7A");
                var customOnAccent = Color.Parse("#FFF5C8");
                window.Resources["InnvtAccentBrush"] = new SolidColorBrush(customAccent);
                window.Resources["InnvtOnAccentBrush"] = new SolidColorBrush(customOnAccent);
                Settle(window);
                current = SpatialPrimaryButton(spatialShell, "overview");
                goals = SpatialPrimaryButton(spatialShell, "goals");
                Assert.Equal(customAccent, Assert.IsAssignableFrom<ISolidColorBrush>(spatialShell.Resources["InnvtSpatialResolvedAccentBrush"]).Color);
                AssertSpatialActivePalette(spatialShell, current);

                goals.BringIntoView();
                Settle(window);
                var goalsPoint = goals.TranslatePoint(new Point(goals.Bounds.Width / 2, goals.Bounds.Height / 2), window);
                Assert.True(goalsPoint.HasValue);
                AssertPointerPointVisible(window, goals, goalsPoint.Value);
                window.Classes.Add("reduce-motion");
                window.MouseMove(goalsPoint.Value);
                Settle(window);
                window.Classes.Remove("reduce-motion");
                Assert.True(goals.IsPointerOver);
                AssertResourceBrush(window, "InnvtHoverBrush", goals.Background);
                AssertSpatialActivePalette(spatialShell, current);

                current.BringIntoView();
                Settle(window);
                var currentPoint = current.TranslatePoint(new Point(current.Bounds.Width / 2, current.Bounds.Height / 2), window);
                Assert.True(currentPoint.HasValue);
                AssertPointerPointVisible(window, current, currentPoint.Value);
                window.MouseMove(currentPoint.Value);
                window.MouseDown(currentPoint.Value, global::Avalonia.Input.MouseButton.Left);
                Settle(window);
                Assert.True(current.IsPointerOver);
                Assert.Contains(":pressed", current.Classes);
                AssertSpatialActivePalette(spatialShell, current);
                window.MouseUp(currentPoint.Value, global::Avalonia.Input.MouseButton.Left);
                Settle(window);
                Assert.Equal("overview", spatialShell.ActiveNavId);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualCurrentPaletteYieldsToSharedContrastDisabledAndRtlFocusRoles(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window
            {
                Width = 1024,
                Height = 800,
                Content = view,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                using var rootLease = host.Roots.Attach(view);
                Settle(window);
                var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
                var selected = SpatialPrimaryButton(spatialShell, "overview");
                var goals = SpatialPrimaryButton(spatialShell, "goals");
                var customAccent = Color.Parse("#154F7A");
                window.Resources["InnvtAccentBrush"] = new SolidColorBrush(customAccent);
                Settle(window);
                selected = SpatialPrimaryButton(spatialShell, "overview");
                goals = SpatialPrimaryButton(spatialShell, "goals");
                Assert.True(goals.Focus(global::Avalonia.Input.NavigationMethod.Tab));
                Settle(window);
                AssertSpatialActivePalette(spatialShell, selected);
                AssertSpatialFocusAdorner(window, goals);

                spatialShell.FlowDirection = FlowDirection.RightToLeft;
                Settle(window);
                Assert.Equal(FlowDirection.RightToLeft, spatialShell.FlowDirection);
                window.Classes.Add("high-contrast");
                Settle(window);
                var maskPresenter = NavigationPresenter(view.FindControl<Button>("MaskAmountButton")!);
                AssertResourceBrush(window, "InnvtTextBrush", maskPresenter.BorderBrush);
                Assert.Equal(new Thickness(2), maskPresenter.BorderThickness);
                spatialShell.IsEnabled = false;
                Settle(window);
                selected = SpatialPrimaryButton(spatialShell, "overview");
                Assert.False(selected.IsEffectivelyEnabled);
                window.Classes.Remove("high-contrast");
                spatialShell.IsEnabled = true;
                Settle(window);
                selected = SpatialPrimaryButton(spatialShell, "overview");
                Assert.True(selected.IsEffectivelyEnabled);
                AssertSpatialActivePalette(spatialShell, selected);
                window.Classes.Add("reduce-motion");
                Settle(window);
                Assert.Null(SpatialPart<Button>(spatialShell, "PART_CompactAskAvaButton").Transitions);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualCurrentPaletteTokenDataSurvivesSelectionThemeAndNewVisit(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window
            {
                Width = 1024,
                Height = 800,
                Content = view,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                using var rootLease = host.Roots.Attach(view);
                Settle(window);
                var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
                AssertSpatialActivePalette(spatialShell, SpatialPrimaryButton(spatialShell, "overview"));
                window.RequestedThemeVariant = dark ? ThemeVariant.Light : ThemeVariant.Dark;
                Settle(window);
                AssertResourceBrush(window, "InnvtAccentBrush", Assert.IsAssignableFrom<IBrush>(spatialShell.Resources["InnvtSpatialResolvedAccentBrush"]));
                AssertSpatialActivePalette(spatialShell, SpatialPrimaryButton(spatialShell, "overview"));

                var customAccent = Color.Parse("#276B51");
                var customOnAccent = Color.Parse("#FEF4DE");
                window.Resources["InnvtAccentBrush"] = new SolidColorBrush(customAccent);
                window.Resources["InnvtOnAccentBrush"] = new SolidColorBrush(customOnAccent);
                Settle(window);
                Assert.Equal(customAccent, Assert.IsAssignableFrom<ISolidColorBrush>(spatialShell.Resources["InnvtSpatialResolvedAccentBrush"]).Color);
                AssertSpatialActivePalette(spatialShell, SpatialPrimaryButton(spatialShell, "overview"));

                var cashflow = SpatialPrimaryButton(spatialShell, "cashflow");
                cashflow.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.Equal("cashflow", spatialShell.ActiveNavId);
                Assert.Equal(FeatureIds.Plan, host.Shell.SelectedFeatureId);
                AssertSpatialActivePalette(spatialShell, SpatialPrimaryButton(spatialShell, "cashflow"));

                await host.Shell.OnNavigatedFromAsync();
                window.Content = null;
                Settle(window);
                await host.EnterAsync();
                window.Content = view;
                Settle(window);
                AssertCanonicalSpatialShellStyleOwner(spatialShell);
                Assert.Equal("cashflow", spatialShell.ActiveNavId);
                AssertSpatialActivePalette(spatialShell, SpatialPrimaryButton(spatialShell, "cashflow"));
                Assert.True(SpatialPart<GlassSurface>(spatialShell, "PART_SidebarSurface").IsVisible);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("items")]
    [InlineData("selected")]
    [InlineData("active-tab")]
    [InlineData("view-context")]
    [InlineData("visit")]
    public Task OwnedShownNavigation_RefusesCapturedSlotAfterSourcePublication(string change)
        => WithOwnedShownNavigation(async (host, view, window) =>
        {
            Assert.True(view.TryCaptureDashboardActivation(host.Shell, out var captured));
            var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
            Assert.True(captured.Terminal!.CanExecute(publishedMore));
            switch (change)
            {
                case "items": host.Localization.ChangeLanguage(AppLanguage.Tamil); break;
                case "selected": host.Shell.SelectedFeatureId = FeatureIds.Assets; break;
                case "active-tab": host.Shell.ActiveTab = new MoreViewModel(_ => { }); break;
                case "view-context": view.DataContext = new object(); break;
                case "visit": await host.Shell.OnNavigatedFromAsync(); await host.EnterAsync(); break;
            }
            var selected = host.Shell.SelectedFeatureId;
            var active = host.Shell.ActiveTab;
            view.ExecuteDashboardActivation(in captured, publishedMore); // Direct Execute, no preceding refreshed query.
            Assert.Equal(selected, host.Shell.SelectedFeatureId);
            Assert.Same(active, host.Shell.ActiveTab);
            Assert.False(captured.Terminal.CanExecute(publishedMore));
        });

    [Theory]
    [InlineData("Items")]
    [InlineData("SelectedFeatureId")]
    [InlineData("ActiveTab")]
    public Task OwnedSourcePropertyChanging_RefusesOriginalVisualCommand(string property)
        => WithOwnedShownNavigation((host, view, window) =>
        {
            Assert.True(view.TryCaptureDashboardActivation(host.Shell, out var captured));
            var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
            Assert.True(captured.Terminal!.CanExecute(publishedMore));
            var selected = host.Shell.SelectedFeatureId;
            var active = host.Shell.ActiveTab;
            var entered = false;
            void Before(object? sender, System.ComponentModel.PropertyChangingEventArgs change)
            {
                if (change.PropertyName != property) return;
                entered = true;
                view.ExecuteDashboardActivation(in captured, publishedMore);
                Assert.Equal(selected, host.Shell.SelectedFeatureId);
                Assert.Same(active, host.Shell.ActiveTab);
            }
            var notifier = property == "Items" ? (System.ComponentModel.INotifyPropertyChanging)host.Shell.Navigation : host.Shell;
            notifier.PropertyChanging += Before;
            try
            {
                if (property == "Items") host.Localization.ChangeLanguage(AppLanguage.Tamil);
                else if (property == "SelectedFeatureId") host.Shell.SelectedFeatureId = FeatureIds.Assets;
                else host.Shell.ActiveTab = new MoreViewModel(_ => { });
                Assert.True(entered);
            }
            finally { notifier.PropertyChanging -= Before; }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("items")]
    [InlineData("root")]
    [InlineData("visit")]
    [InlineData("host")]
    public Task BorrowedDomainCheck_CannotEnterTerminalAfterSourceOrHostChange(string change)
        => WithOwnedShownNavigation((host, view, window) =>
        {
            var original = host.Shell.Navigation.ActivateCommand;
            Assert.True(original.CanExecute(FeatureIds.More));
            Window? replacementWindow = null;
            IHostTopLevelLease? replacement = null;
            Exception? observation = null;
            try
            {
                host.OnCheck = () =>
                {
                    host.OnCheck = null;
                    switch (change)
                    {
                        case "items": host.Localization.ChangeLanguage(AppLanguage.Tamil); break;
                        case "root": host.CurrentRoot = new MoreViewModel(_ => { }); break;
                        case "visit": host.Shell.Navigation.Enter(); break;
                        case "host":
                            var root = new Border();
                            replacementWindow = new Window { Width = 390, Height = 800, Content = root };
                            replacementWindow.Show();
                            replacement = host.Roots.Attach(root);
                            break;
                    }
                };
                original.Execute(FeatureIds.More);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                host.OnCheck = null;
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => replacement?.Dispose());
                cleanup.Attempt(() => replacementWindow?.Close());
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Fact]
    public async Task RootCurrentPagePrecommit_ClosesBothActuallyRegisteredDashboards()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host(useActualNavigation: true);
            await host.EnterAsync();
            var model = new MainViewModel(host.Navigation);
            model.CurrentPage = host.Shell;
            var first = new MainView(host.Services);
            var second = new MainView(host.Services);
            first.DataTemplates.Add(new ViewLocator());
            second.DataTemplates.Add(new ViewLocator());
            first.SetOwnedDataContext(model);
            second.SetOwnedDataContext(model);
            var a = new Window { Width = 390, Height = 800, Content = first };
            var b = new Window { Width = 390, Height = 800, Content = second };
            IHostTopLevelLease? leaseA = null, leaseB = null;
            Exception? observation = null;
            try
            {
                a.Show(); b.Show(); Settle(a); Settle(b);
                var viewA = first.GetVisualDescendants().OfType<DashboardView>().Single();
                var viewB = second.GetVisualDescendants().OfType<DashboardView>().Single();
                Assert.True(viewA.TryCaptureDashboardActivation(host.Shell, out var capA));
                Assert.True(viewB.TryCaptureDashboardActivation(host.Shell, out var capB));
                var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
                Assert.True(capB.Terminal!.CanExecute(publishedMore));
                var checkedBoth = false;
                void Before(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
                {
                    if (e.PropertyName != nameof(MainViewModel.CurrentPage)) return;
                    leaseA = host.Roots.Attach(first);
                    viewA.ExecuteDashboardActivation(in capA, publishedMore);
                    leaseB = host.Roots.Attach(second);
                    viewB.ExecuteDashboardActivation(in capB, publishedMore);
                    Assert.Same(host.Home, host.Shell.ActiveTab);
                    checkedBoth = true;
                }
                model.PropertyChanging += Before;
                try { model.CurrentPage = new MoreViewModel(_ => { }); }
                finally { model.PropertyChanging -= Before; }
                Assert.True(checkedBoth);
                Assert.False(capA.Terminal!.CanExecute(publishedMore));
                Assert.False(capB.Terminal.CanExecute(publishedMore));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => leaseA?.Dispose());
                cleanup.Attempt(() => leaseB?.Dispose());
                cleanup.Attempt(a.Close); cleanup.Attempt(b.Close);
                cleanup.Attempt(first.Retire); cleanup.Attempt(second.Retire); cleanup.Attempt(model.Retire);
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PendingAttachmentAndUnloadedSlot_DoNotBecomeNewSourceAuthority()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            Assert.False(view.TryCaptureDashboardActivation(host.Shell, out _));
            Assert.False(host.Shell.Navigation.CreateViewCommand(view).CanExecute(FeatureIds.More));
            var window = new Window { Width = 390, Height = 800, Content = view };
            Exception? observation = null;
            try
            {
                window.Show();
                using var root = host.Roots.Attach(view);
                Settle(window);
                Assert.True(view.TryCaptureDashboardActivation(host.Shell, out var attached));
                var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
                Assert.True(attached.Terminal!.CanExecute(publishedMore));
                window.Content = null;
                Settle(window);
                view.ExecuteDashboardActivation(in attached, publishedMore);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.False(attached.Terminal.CanExecute(publishedMore));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(window.Close);
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task ThrowingOriginalCommandRemover_RetainsCustodyAndRefusesReplacement()
        => WithOwnedShownNavigation(async (host, view, window) =>
        {
            var epoch = host.Shell.OwnedNavigation.Begin();
            Assert.True(view.TryCapturePendingActivation(host.Shell, out var captured));
            var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
            ICommand? targetCommand = null;
            object? targetParam = null;
            Assert.True(captured.Scope.TryCreateSlot(
                captured.Change,
                view,
                PresentationCommandRole.Primary,
                _ => captured.Terminal,
                _ => publishedMore,
                () => targetCommand,
                cmd => targetCommand = cmd,
                () => targetParam,
                param => targetParam = param,
                null,
                out var slot));
            host.Shell.OwnedNavigation.Complete(epoch);
            Settle(window);
            Assert.True(slot.CanExecute(publishedMore));
            var failure = new IOException("original host forwarder remove");
            host.OnHostRemove = () => throw failure;
            try
            {
                host.Localization.ChangeLanguage(AppLanguage.Tamil);
                slot.Execute(publishedMore);
                Assert.False(slot.CanExecute(publishedMore));
                Assert.Same(host.Home, host.Shell.ActiveTab);
                // A later source refresh cannot replace unresolved original remover debt.
                host.Localization.ChangeLanguage(AppLanguage.English);
                Assert.False(view.TryCaptureDashboardActivation(host.Shell, out _));
                Assert.True(((IOwnedNavigationView)view).HasOwnedNavigationDebt);
            }
            finally { host.OnHostRemove = null; }
            var departure = host.Shell.OnNavigatedFromAsync();
            HashSet<Task> verifiedFailures = [];
            Exception? observation = null;
            try
            {
                var retained = await Assert.ThrowsAsync<AggregateException>(() => departure);
                Assert.Same(failure, retained.InnerExceptions[0]);
                verifiedFailures.Add(departure);
            }
            catch (Exception error) { observation = error; }
            finally
            {
                await OriginalUiTaskSettlement.JoinAsync(observation, [departure],
                    verifiedFailures);
            }
        });

    [Fact]
    public Task CurrentShownSlot_ExecutesOnceAndPreservesOriginalDomainCommand()
        => WithOwnedShownNavigation((host, view, window) =>
        {
            Assert.True(view.TryCaptureDashboardActivation(host.Shell, out var captured));
            var domain = host.Shell.Navigation.ActivateCommand;
            var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
            Assert.NotSame(domain, captured.Terminal);
            Assert.True(captured.Terminal!.CanExecute(publishedMore));
            view.ExecuteDashboardActivation(in captured, publishedMore);
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            Assert.IsType<MoreViewModel>(host.Shell.ActiveTab);
            Assert.Equal(1, host.Home.Departures);
            Assert.Same(domain, host.Shell.Navigation.ActivateCommand);

            var pending = host.Shell.OwnedNavigation.Begin();
            Assert.False(view.TryCaptureDashboardActivation(host.Shell, out _));
            domain.Execute(FeatureIds.Dashboard); // Direct public command cannot borrow an uncommitted epoch.
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            host.Shell.OwnedNavigation.Complete(pending);
            Settle(window);
            domain.Execute(FeatureIds.Dashboard);
            Assert.Same(host.Home, host.Shell.ActiveTab);
            return Task.CompletedTask;
        });

    [Fact]
    public async Task DeferredLoadedRootCompletion_RetainsActualItemsSetterFailureWithoutLayoutEscape()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host(useActualNavigation: true);
            await host.EnterAsync();
            var model = new MainViewModel(host.Navigation) { CurrentPage = new MoreViewModel(_ => { }) };
            var root = new MainView(host.Services);
            var failure = new IOException("deferred original scope notify observer");
            DashboardView? dashboard = null;
            PresentationCommandSlot? registeredSlot = null;
            ICommand? targetCommand = null;
            object? targetParam = null;
            var failNextNotify = false;
            var originalDashboardLoaded = false;
            var sawParentPendingStage = false;
            var enteredDeferredNotify = false;
            void SawDashboardLoaded(object? sender, global::Avalonia.Interactivity.RoutedEventArgs change)
            {
                if (ReferenceEquals(sender, dashboard)) originalDashboardLoaded = true;
            }
            void FailingNotify(object? sender, EventArgs args)
            {
                if (!failNextNotify) return;
                failNextNotify = false;
                enteredDeferredNotify = true;
                throw failure;
            }
            var locator = new ViewLocator();
            root.DataTemplates.Add(new FuncDataTemplate<ViewModelBase>((value, _) =>
            {
                var built = locator.Build(value);
                if (built is DashboardView actual)
                {
                    dashboard = actual;
                    actual.Loaded += SawDashboardLoaded; // Constructor's original Attach handler was registered first.
                }
                return built;
            }));
            root.SetOwnedDataContext(model);
            var window = new Window { Width = 390, Height = 800, Content = root };
            void CompleteRealPendingAttachment(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
            {
                if (change.PropertyName != nameof(MainViewModel.CurrentPage)
                    || !ReferenceEquals(model.CurrentPage, host.Shell)) return;
                // Run the real posted Loaded/Attach while the original outer navigation is still publishing.
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
                Assert.NotNull(dashboard);
                Assert.True(originalDashboardLoaded);
                Assert.Same(root, dashboard.GetVisualAncestors().OfType<MainView>().Single());
                Assert.Same(model, root.DataContext);
                Assert.Same(host.Shell, model.CurrentPage);
                Assert.Same(host.Shell, host.Navigation.CurrentView);
                Assert.Same(host.Shell, dashboard.DataContext);
                Assert.False(dashboard.TryCaptureDashboardActivation(host.Shell, out _)); // Parent remains pending.
                Assert.False(enteredDeferredNotify);
                sawParentPendingStage = true;
            }
            Task? departure = null;
            HashSet<Task> verifiedFailures = [];
            Exception? observation = null;
            try
            {
                window.Show(); Settle(window);
                model.PropertyChanged += CompleteRealPendingAttachment; // After original binding/loaded subscriptions.
                host.Navigation.NavigateTo(host.Shell);
                Assert.True(sawParentPendingStage);
                Assert.Same(root, dashboard!.GetVisualAncestors().OfType<MainView>().Single());
                Assert.True(dashboard.TryCaptureDashboardActivation(host.Shell, out var pendingCapture));
                Assert.True(pendingCapture.Scope.TryCreateSlot(
                    pendingCapture.Change,
                    dashboard,
                    PresentationCommandRole.Primary,
                    _ => pendingCapture.Terminal,
                    _ => FeatureIds.More,
                    () => targetCommand,
                    cmd => targetCommand = cmd,
                    () => targetParam,
                    param => targetParam = param,
                    null,
                    out registeredSlot));
                registeredSlot.CanExecuteChanged += FailingNotify;
                Assert.False(enteredDeferredNotify);
                failNextNotify = true; // Only the real post-navigation LayoutUpdated completion may now throw.
                window.InvalidateMeasure();
                Settle(window); // The actual deferred LayoutUpdated completion must retain failure instead of escaping here.
                Assert.True(enteredDeferredNotify);
                Assert.False(registeredSlot.CanExecute(FeatureIds.More));
                Assert.False(dashboard.TryCaptureDashboardActivation(host.Shell, out _));
                Assert.Same(host.Home, host.Shell.ActiveTab);
                departure = host.Shell.OnNavigatedFromAsync(); // Retain original full departure before observations.
                var retained = await Assert.ThrowsAsync<IOException>(() => departure);
                Assert.Same(failure, retained);
                verifiedFailures.Add(departure);
            }
            catch (Exception error) { observation = error; }
            finally
            {
                // This scene's actual lifecycle services complete synchronously; there is no held Task/barrier to release.
                Exception? settlementFailure = null;
                try { await OriginalUiTaskSettlement.JoinAsync(observation, [departure], verifiedFailures); }
                catch (Exception error) { settlementFailure = error; }
                var cleanup = new PresentationCleanup(settlementFailure);
                cleanup.Attempt(() => model.PropertyChanged -= CompleteRealPendingAttachment);
                cleanup.Attempt(() => { if (registeredSlot is not null) registeredSlot.CanExecuteChanged -= FailingNotify; });
                cleanup.Attempt(() => { if (dashboard is not null) dashboard.Loaded -= SawDashboardLoaded; });
                cleanup.Attempt(window.Close);
                cleanup.Attempt(root.Retire);
                cleanup.Attempt(model.Retire);
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task KeyboardDashboardBack_UsesOriginalShownScopeAndKeepsRawResults(bool altLeft)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            // Avalonia 12 KeyboardNavigationHandler falls back to TabNavigation on arrow keys when no element has focus.
            window.Focusable = true;
            window.Focus();
            var before = host.Home.Arrivals;
            var key = RaiseBack(root, altLeft);
            Assert.True(key.Handled);
            Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
            Assert.Same(host.Home, host.Shell.ActiveTab);
            Assert.Equal(before + 1, host.Home.Arrivals);
            Assert.False(RaiseBack(root, altLeft).Handled);
            Assert.Same(host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("hidden")]
    [InlineData("disabled")]
    [InlineData("pending")]
    [InlineData("modal")]
    public Task KeyboardDashboardBack_RefusesOriginalUnavailablePresentation(string state)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            switch (state)
            {
                case "hidden": view.IsVisible = false; break;
                case "disabled": view.IsEnabled = false; break;
                case "pending": host.Shell.OwnedNavigation.Begin(); break;
                case "modal":
                    Assert.IsAssignableFrom<ContentControl>(view.GetVisualParent()!.GetVisualParent()).IsEnabled = false;
                    break;
            }
            Assert.False(RaiseBack(root).Handled);
            Assert.Equal(0, source.BackCalls);
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            Assert.Same(host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("replacement")]
    [InlineData("aba")]
    [InlineData("retirement")]
    public Task KeyboardDashboardBack_DoesNotReacquireOriginAfterActivity(string action)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            var replacement = new MoreViewModel(_ => { });
            host.OnActivity = () =>
            {
                host.OnActivity = null;
                if (action == "retirement") root.Retire();
                else
                {
                    host.Navigation.NavigateTo(replacement);
                    if (action == "aba") host.Navigation.TryGoBack();
                }
                return false;
            };
            Assert.False(RaiseBack(root).Handled);
            Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            if (action == "replacement") Assert.Same(replacement, host.Navigation.CurrentView);
            else Assert.Same(host.Shell, host.Navigation.CurrentView);
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("availability-aba")]
    [InlineData("host-transfer")]
    [InlineData("root-retirement")]
    public Task KeyboardDashboardBack_RechecksOriginalContextAfterTheGenuineQuery(string action)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            Window? otherWindow = null;
            IHostTopLevelLease? otherLease = null;
            Exception? observation = null;
            try
            {
                source.Query = () =>
                {
                    source.Query = null;
                    if (action == "availability-aba")
                    {
                        source.RaiseBackAvailability();
                        source.RaiseBackAvailability();
                    }
                    else if (action == "root-retirement") root.Retire();
                    else
                    {
                        var other = new Border();
                        otherWindow = new Window { Width = 390, Height = 800, Content = other };
                        otherWindow.Show();
                        otherLease = host.Roots.Attach(other);
                    }
                    return true;
                };
                Assert.False(RaiseBack(root).Handled);
                Assert.Equal(0, source.BackCalls);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                Assert.Same(host.Shell, host.Navigation.CurrentView);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                source.Query = null;
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => otherLease?.Dispose());
                cleanup.Attempt(() => otherWindow?.Close());
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task KeyboardDashboardBack_PreservesOriginalTrueAndNeverPopsAReplacementOnFalse(bool result)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            var replacement = new MoreViewModel(_ => { });
            source.Query = () => true;
            source.Back = () => { host.Navigation.NavigateTo(replacement); return result; };
            Assert.Equal(result, RaiseBack(root).Handled);
            Assert.Equal(1, source.BackCalls);
            Assert.Same(replacement, host.Navigation.CurrentView);
            Assert.True(host.Navigation.CanGoBack);
            return Task.CompletedTask;
        }, withHistory: true);

    [Fact]
    public Task KeyboardDashboardBack_FalseHandlerCanPopOnlyItsOriginalStackTarget()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            source.Query = () => true;
            source.Back = () => false;
            Assert.True(RaiseBack(root).Handled);
            Assert.Equal(1, source.BackCalls);
            Assert.Same(previous, host.Navigation.CurrentView);
            Assert.Same(previous, model.CurrentPage);
            Assert.False(host.Navigation.CanGoBack);
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("root-retirement")]
    [InlineData("global-host-transfer")]
    public Task KeyboardDashboardBack_EnteredStackRetainsPureOriginalDomainCustody(string action)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            source.Query = () => false;
            Window? otherWindow = null;
            IHostTopLevelLease? otherLease = null;
            Exception? observation = null;
            var reads = 0;
            try
            {
                host.OnUnlocked = () =>
                {
                    if (++reads == 2) // Original service prefix first; then original TryGoBack body policy.
                    {
                        host.OnUnlocked = null;
                        if (action == "root-retirement") root.Retire();
                        else
                        {
                            var other = new Border();
                            otherWindow = new Window { Width = 390, Height = 800, Content = other };
                            otherWindow.Show();
                            otherLease = host.Roots.Attach(other);
                        }
                    }
                    return true;
                };
                var key = RaiseBack(root);
                Assert.Equal(2, reads);
                Assert.Equal(action == "global-host-transfer", key.Handled);
                Assert.Same(action == "global-host-transfer" ? previous : host.Shell, host.Navigation.CurrentView);
                // Global transfer AFTER admission is original domain custody, not fresh lease-currentness proof.
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                host.OnUnlocked = null;
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => otherLease?.Dispose());
                cleanup.Attempt(() => otherWindow?.Close());
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("activity")]
    [InlineData("rationale")]
    [InlineData("locked")]
    public Task KeyboardDashboardBack_PreservesSecurityPrefixWhileOrdinaryPresentationIsDisabled(string prefix)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            view.IsEnabled = false;
            if (prefix == "activity") host.OnActivity = () => true;
            else if (prefix == "rationale") host.OnTryCancel = () => true;
            else host.Unlocked = false;
            Assert.True(RaiseBack(root).Handled);
            Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            if (prefix == "locked") Assert.IsType<KeyboardLockViewModel>(host.Navigation.CurrentView);
            else Assert.Same(host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        });

    [Fact]
    public Task KeyboardDashboardBack_UsesExactSenderRatherThanTheFirstRegisteredRoot()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More);
            Settle(window);
            var second = new MainView(host.Services);
            AddKeyboardTemplates(second);
            second.SetOwnedDataContext(model);
            var secondWindow = new Window { Width = 390, Height = 800, Content = second };
            Exception? observation = null;
            try
            {
                secondWindow.Show(); Settle(window); Settle(secondWindow);
                Assert.False(RaiseBack(root).Handled); // Its exact older lease is no longer current.
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                Assert.True(RaiseBack(second).Handled);
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(secondWindow.Close);
                cleanup.Attempt(second.Retire);
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Fact]
    public Task KeyboardDashboardBack_InitialNonDashboardKeepsItsOriginalRawRoute()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var other = new MoreViewModel(_ => { });
            host.Navigation.NavigateTo(other);
            Settle(window);
            Assert.True(RaiseBack(root).Handled);
            Assert.Same(host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        });

    [Fact]
    public async Task KeyboardDashboardBack_RetainsExactQueryFailureAndRefusesHeldReplacement()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host(useActualNavigation: true, keyboardCallbacks: true);
            var model = new MainViewModel(host.Navigation);
            var root = new MainView(host.Services);
            AddKeyboardTemplates(root);
            root.SetOwnedDataContext(model);
            var window = new Window { Width = 390, Height = 800, Content = root };
            var original = new IOException("original keyboard availability query");
            Task? departure = null;
            HashSet<Task> verifiedTasks = [];
            var verifiedRetirements = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
            Exception? observation = null;
            try
            {
                window.Show(); Settle(window);
                host.Navigation.NavigateTo(new MoreViewModel(_ => { }));
                await host.EnterAsync(); Settle(window);
                host.Shell.OpenFeature(FeatureIds.More); Settle(window);
                var source = Assert.IsType<KeyboardDashboard>(host.Shell);
                source.Query = () => throw original; // Genuine original IBackNavigationHandler query.
                var received = Assert.Throws<IOException>(() => RaiseBack(root));
                Assert.Same(original, received);
                source.Query = null;
                Assert.False(RaiseBack(root).Handled); // Clearing the callback does not forgive held original debt.
                Assert.Equal(0, source.BackCalls);
                Assert.Equal(FeatureIds.More, source.SelectedFeatureId);
                departure = source.OnNavigatedFromAsync(); // Retain the full actual Task before fallible assertions.
                Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => departure));
                verifiedTasks.Add(departure);
                var rootFailure = Assert.Throws<IOException>(root.Retire);
                Assert.Same(original, rootFailure);
                verifiedRetirements.Add(rootFailure);
                var modelFailure = Assert.Throws<AggregateException>(model.Retire);
                Assert.Same(original, Assert.Single(modelFailure.InnerExceptions));
                verifiedRetirements.Add(modelFailure);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                if (host.Shell is KeyboardDashboard source) source.Query = null;
                var cleanup = new PresentationCleanup(observation);
                if (departure is null)
                {
                    try { departure = host.Shell.OnNavigatedFromAsync(); }
                    catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [departure], verifiedTasks); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                foreach (var retire in new Action[] { window.Close, root.Retire, model.Retire })
                {
                    try { retire(); }
                    catch (Exception failure)
                    {
                        if (!verifiedRetirements.Contains(failure))
                            cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw());
                    }
                }
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CommandDashboardBack_UsesActualButtonBindingOrUniqueNullOrigin(bool directNull)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var button = root.FindControl<Button>("ShellBackButton")!;
            Assert.Same(model.GoBackCommand, button.Command);
            Assert.Same(root, button.CommandParameter);
            Assert.True(button.IsEffectivelyVisible);
            Assert.True(button.IsEffectivelyEnabled);
            if (directNull) model.GoBackCommand.Execute(null);
            else
            {
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
                Assert.True(point.HasValue);
                window.MouseDown(point.Value, MouseButton.Left);
                window.MouseUp(point.Value, MouseButton.Left); // Actual headless Button command path, no native click claim.
            }
            Assert.Equal(1, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
            Assert.Same(host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("pending")]
    [InlineData("modal")]
    [InlineData("view-hidden")]
    [InlineData("button-hidden")]
    [InlineData("button-disabled")]
    [InlineData("rationale")]
    public Task CommandDashboardBack_DirectExecuteRefusesRealUnavailableInput(string state)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var button = root.FindControl<Button>("ShellBackButton")!;
            Assert.True(model.GoBackCommand.CanExecute(null)); // This old hint cannot authorize Execute.
            switch (state)
            {
                case "pending": host.Shell.OwnedNavigation.Begin(); break;
                case "modal":
                    Assert.IsAssignableFrom<ContentControl>(view.GetVisualParent()!.GetVisualParent()).IsEnabled = false;
                    break;
                case "view-hidden": view.IsVisible = false; break;
                case "button-hidden": button.IsVisible = false; break;
                case "button-disabled": button.IsEnabled = false; break;
                case "rationale": host.RationaleVisible = true; break;
            }
            model.GoBackCommand.Execute(null);
            Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            Assert.Same(host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("replacement")]
    [InlineData("aba")]
    [InlineData("rationale")]
    [InlineData("button-disabled")]
    [InlineData("parameter")]
    [InlineData("command")]
    public Task CommandDashboardBack_RechecksOriginalInputAfterActualAvailability(string action)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var button = root.FindControl<Button>("ShellBackButton")!;
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            var replacement = new MoreViewModel(_ => { });
            var queries = 0;
            source.Query = () =>
            {
                source.Query = null;
                queries++;
                switch (action)
                {
                    case "replacement": host.Navigation.NavigateTo(replacement); break;
                    case "aba": host.Navigation.NavigateTo(replacement); host.Navigation.TryGoBack(); break;
                    case "rationale": host.RationaleVisible = true; break;
                    case "button-disabled": button.IsEnabled = false; break;
                    case "parameter": button.CommandParameter = new object(); break;
                    case "command": button.Command = null; break;
                }
                return true;
            };
            try { model.GoBackCommand.Execute(root); }
            finally { source.Query = null; }
            Assert.Equal(1, queries);
            Assert.Equal(0, source.BackCalls);
            Assert.Equal(FeatureIds.More, source.SelectedFeatureId);
            Assert.Same(action == "replacement" ? replacement : host.Shell, host.Navigation.CurrentView);
            return Task.CompletedTask;
        }, withHistory: true);

    [Fact]
    public Task CommandDashboardBack_NullRefusesAmbiguityAndExplicitSenderUsesItsOwnLease()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var second = new MainView(host.Services); AddKeyboardTemplates(second); second.SetOwnedDataContext(model);
            var secondWindow = new Window { Width = 390, Height = 800, Content = second };
            Exception? observation = null;
            try
            {
                secondWindow.Show(); Settle(window); Settle(secondWindow);
                model.GoBackCommand.Execute(null); // Two retained registrations, even though only one lease is current.
                model.GoBackCommand.Execute(root); // Exact older sender is not promoted to the new active lease.
                Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
                model.GoBackCommand.Execute(second);
                Assert.Equal(1, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(secondWindow.Close); cleanup.Attempt(second.Retire); cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("wrong")]
    [InlineData("missing")]
    [InlineData("wrong-model")]
    public Task CommandDashboardBack_RefusesInvalidOriginWithoutFreshRawFallback(string origin)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            MainViewModel? foreignModel = null; MainView? foreignRoot = null; Window? foreignWindow = null;
            Exception? observation = null;
            try
            {
                object? parameter = new object();
                if (origin == "missing") { root.DataContext = null; parameter = null; }
                if (origin == "wrong-model")
                {
                    foreignModel = new MainViewModel(host.Navigation);
                    foreignModel.CurrentPage = host.Shell;
                    foreignModel.CanGoBack = true; // A UI hint supplies no authority to the original model command.
                    foreignRoot = new MainView(host.Services); AddKeyboardTemplates(foreignRoot);
                    foreignRoot.SetOwnedDataContext(foreignModel);
                    foreignWindow = new Window { Width = 390, Height = 800, Content = foreignRoot };
                    foreignWindow.Show(); Settle(foreignWindow);
                    parameter = foreignRoot;
                }
                model.GoBackCommand.Execute(parameter);
                Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                Assert.Same(host.Shell, host.Navigation.CurrentView);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => foreignWindow?.Close()); cleanup.Attempt(() => foreignRoot?.Retire());
                cleanup.Attempt(() => foreignModel?.Retire()); cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CommandDashboardBack_PreservesOriginalHandlerOutcomeWithoutPoppingReplacement(bool result)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            var replacement = new MoreViewModel(_ => { });
            source.Query = () => true;
            source.Back = () => { host.Navigation.NavigateTo(replacement); return result; };
            try { model.GoBackCommand.Execute(root); }
            finally { source.Query = null; source.Back = null; }
            Assert.Equal(1, source.BackCalls);
            Assert.Same(replacement, host.Navigation.CurrentView);
            Assert.True(host.Navigation.CanGoBack);
            return Task.CompletedTask;
        }, withHistory: true);

    [Fact]
    public Task CommandDashboardBack_FalseHandlerCanPopOnlyItsOriginalStackTarget()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            source.Query = () => true; source.Back = () => false;
            try { model.GoBackCommand.Execute(null); }
            finally { source.Query = null; source.Back = null; }
            Assert.Equal(1, source.BackCalls);
            Assert.Same(previous, host.Navigation.CurrentView);
            Assert.Same(previous, model.CurrentPage);
            Assert.False(host.Navigation.CanGoBack);
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong")]
    [InlineData("ambiguous")]
    public Task CommandDashboardBack_RefusedOriginStillRunsOriginalLockedPrefix(string origin)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            MainView? second = null; Window? secondWindow = null; Exception? observation = null;
            try
            {
                if (origin == "missing") root.DataContext = null;
                if (origin == "ambiguous")
                {
                    second = new MainView(host.Services); AddKeyboardTemplates(second); second.SetOwnedDataContext(model);
                    secondWindow = new Window { Width = 390, Height = 800, Content = second };
                    secondWindow.Show(); Settle(secondWindow);
                }
                host.Unlocked = false;
                model.GoBackCommand.Execute(origin == "wrong" ? new object() : null);
                Assert.IsType<KeyboardLockViewModel>(host.Navigation.CurrentView);
                Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => secondWindow?.Close()); cleanup.Attempt(() => second?.Retire()); cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        }, withHistory: true);

    [Fact]
    public async Task CommandDashboardBack_RetainsOriginalQueryFailureAndFullDepartureDebt()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host(useActualNavigation: true, keyboardCallbacks: true);
            var model = new MainViewModel(host.Navigation);
            var root = new MainView(host.Services);
            AddKeyboardTemplates(root);
            root.SetOwnedDataContext(model);
            var window = new Window { Width = 390, Height = 800, Content = root };
            var original = new IOException("original command availability query");
            Task? departure = null;
            HashSet<Task> verifiedTasks = [];
            var verifiedRetirements = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
            Exception? observation = null;
            try
            {
                window.Show(); Settle(window);
                host.Navigation.NavigateTo(new MoreViewModel(_ => { }));
                await host.EnterAsync(); Settle(window);
                host.Shell.OpenFeature(FeatureIds.More); Settle(window);
                var source = Assert.IsType<KeyboardDashboard>(host.Shell);
                source.Query = () => throw original; // Genuine original IBackNavigationHandler query.
                var received = Assert.Throws<IOException>(() => model.GoBackCommand.Execute(root));
                Assert.Same(original, received);
                source.Query = null;
                model.GoBackCommand.Execute(null); // Clearing the callback does not forgive held original debt.
                Assert.Equal(0, source.BackCalls);
                Assert.Equal(FeatureIds.More, source.SelectedFeatureId);
                departure = source.OnNavigatedFromAsync(); // Retain the full actual Task before fallible assertions.
                Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => departure));
                verifiedTasks.Add(departure);
                var rootFailure = Assert.Throws<IOException>(root.Retire);
                Assert.Same(original, rootFailure);
                verifiedRetirements.Add(rootFailure);
                var modelFailure = Assert.Throws<AggregateException>(model.Retire);
                Assert.Same(original, Assert.Single(modelFailure.InnerExceptions));
                verifiedRetirements.Add(modelFailure);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                if (host.Shell is KeyboardDashboard source) source.Query = null;
                var cleanup = new PresentationCleanup(observation);
                if (departure is null)
                {
                    try { departure = host.Shell.OnNavigatedFromAsync(); }
                    catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [departure], verifiedTasks); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                foreach (var retire in new Action[] { window.Close, root.Retire, model.Retire })
                {
                    try { retire(); }
                    catch (Exception failure)
                    {
                        if (!verifiedRetirements.Contains(failure))
                            cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw());
                    }
                }
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DirectDashboardActivation_UsesPublishedEntryForEqualContentId(bool distinctString)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var id = distinctString ? new string(FeatureIds.More.ToCharArray()) : FeatureIds.More;
            if (distinctString) Assert.NotSame(FeatureIds.More, id);
            Assert.True(command.CanExecute(id));
            command.Execute(id);
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            Assert.IsType<MoreViewModel>(host.Shell.ActiveTab);
            Assert.Equal(1, host.Home.Departures);
            Settle(window);
            command.Execute(new string(FeatureIds.Dashboard.ToCharArray()));
            Assert.Same(host.Home, host.Shell.ActiveTab);
            Assert.Same(command, host.Shell.Navigation.ActivateCommand);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("missing")]
    [InlineData("unshown")]
    [InlineData("wrong-context")]
    public Task DirectDashboardActivation_RefusesMissingUnshownAndWrongContext(string state)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            Assert.True(command.CanExecute(FeatureIds.More));
            DashboardView? unshown = null;
            Exception? observation = null;
            try
            {
                if (state == "wrong-context") view.DataContext = new MoreViewModel(_ => { });
                else
                {
                    window.Content = null;
                    Settle(window);
                    if (state == "unshown") unshown = new DashboardView { DataContext = host.Shell };
                }
                command.Execute(FeatureIds.More);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(0, host.Home.Departures);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => { if (unshown is not null) unshown.DataContext = null; });
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Fact]
    public Task DirectDashboardActivation_RefusesTwoRetainedViews()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var second = new DashboardView { DataContext = host.Shell }; // A real retained registration, never a first-match search.
            Exception? observation = null;
            try
            {
                Settle(window);
                command.Execute(FeatureIds.More);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(0, host.Home.Departures);
                second.DataContext = null;
                Settle(window);
                command.Execute(FeatureIds.More); // The original unique registered view remains usable.
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                Assert.Equal(1, host.Home.Departures);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => second.DataContext = null);
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("pending")]
    [InlineData("hidden")]
    [InlineData("disabled")]
    [InlineData("modal")]
    [InlineData("button-hidden")]
    [InlineData("button-disabled")]
    public Task DirectDashboardActivation_RefusesActualUnavailableAfterQuery(string state)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            Assert.True(view.TryCaptureDashboardActivation(host.Shell, out var captured));
            var spatialShell = view.FindControl<InnvtSpatialShell>("SpatialShell")!;
            var workspaceButton = SpatialPart<Button>(spatialShell, "PART_CompactSettingsButton");
            var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
            ICommand? slotTarget = null;
            object? slotParam = null;
            PresentationCommandSlot? slot = null;
            if (state is "button-hidden" or "button-disabled")
            {
                var pending = host.Shell.OwnedNavigation.Begin();
                Assert.True(view.TryCapturePendingActivation(host.Shell, out var nextCapture));
                Assert.True(nextCapture.Scope.TryCreateSlot(
                    nextCapture.Change,
                    workspaceButton,
                    PresentationCommandRole.Primary,
                    _ => nextCapture.Terminal,
                    _ => publishedMore,
                    () => slotTarget,
                    c => slotTarget = c,
                    () => slotParam,
                    p => slotParam = p,
                    null,
                    out slot));
                host.Shell.OwnedNavigation.Complete(pending);
                Settle(window);
                Assert.True(slot.CanExecute(publishedMore));
            }
            else
            {
                Assert.True(command.CanExecute(FeatureIds.More));
            }

            switch (state)
            {
                case "pending": host.Shell.OwnedNavigation.Begin(); break;
                case "hidden": view.IsVisible = false; break;
                case "disabled": view.IsEnabled = false; break;
                case "modal":
                    Assert.IsAssignableFrom<ContentControl>(view.GetVisualParent()!.GetVisualParent()).IsEnabled = false;
                    break;
                case "button-hidden": workspaceButton.IsVisible = false; break;
                case "button-disabled": workspaceButton.IsEnabled = false; break;
            }
            if (slot is not null)
                slot.Execute(publishedMore);
            else
                command.Execute(FeatureIds.More);
            Assert.Same(host.Home, host.Shell.ActiveTab);
            Assert.Equal(0, host.Home.Departures);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("generation")]
    [InlineData("rationale")]
    [InlineData("lock")]
    [InlineData("visit")]
    [InlineData("items")]
    [InlineData("context")]
    [InlineData("host")]
    [InlineData("layout")]
    public Task DirectDashboardActivation_RechecksOriginalAfterDomainCallbacks(string change)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var otherRoot = new Border();
            var otherWindow = new Window { Content = otherRoot };
            IHostTopLevelLease? otherLease = null;
            var callbacks = 0;
            Exception? observation = null;
            try
            {
                if (change == "host") otherWindow.Show();
                host.OnCheck = () =>
                {
                    host.OnCheck = null;
                    callbacks++;
                    switch (change)
                    {
                        case "generation": host.Generation++; break;
                        case "rationale": host.RationaleVisible = true; break;
                        case "lock": host.Unlocked = false; break;
                        case "visit": host.Shell.Navigation.Enter(); break;
                        case "items": host.Localization.ChangeLanguage(AppLanguage.Tamil); break;
                        case "context": view.DataContext = new MoreViewModel(_ => { }); break;
                        case "host": otherLease = host.Roots.Attach(otherRoot); break;
                        case "layout": host.Shell.OwnedNavigation.Begin(); break;
                    }
                };
                command.Execute(FeatureIds.More);
                Assert.Equal(1, callbacks);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(0, host.Home.Departures);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                host.OnCheck = null;
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => otherLease?.Dispose());
                cleanup.Attempt(otherWindow.Close);
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("items")]
    [InlineData("root")]
    public Task DirectDashboardActivation_DoesNotRebaseAfterUnlockCallback(string change)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var originalItems = host.Shell.Navigation.Items;
            var replacement = new MoreViewModel(_ => { });
            var callbacks = 0;
            host.OnUnlocked = () =>
            {
                host.OnUnlocked = null;
                callbacks++;
                if (change == "items") host.Localization.ChangeLanguage(AppLanguage.Tamil);
                else host.Navigation.NavigateTo(replacement);
                return true;
            };
            try
            {
                command.Execute(FeatureIds.More);
                Assert.Equal(1, callbacks);
                Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
                if (change == "items")
                {
                    Assert.NotSame(originalItems, host.Shell.Navigation.Items);
                    Assert.Same(host.Shell, host.Navigation.CurrentView);
                    Assert.Equal(0, host.Home.Departures);
                }
                else Assert.Same(replacement, host.Navigation.CurrentView);
            }
            finally { host.OnUnlocked = null; }
            return Task.CompletedTask;
        });

    [Fact]
    public Task DirectDashboardActivation_ReentrantQueryEntersOnlyOuterOnce()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var callbacks = 0;
            host.OnCheck = () =>
            {
                host.OnCheck = null;
                callbacks++;
                command.Execute(FeatureIds.More); // Same actual shared preflight is already entered.
                Assert.Same(host.Home, host.Shell.ActiveTab);
            };
            try
            {
                command.Execute(FeatureIds.More);
                Assert.Equal(1, callbacks);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                Assert.Equal(1, host.Home.Departures);
            }
            finally { host.OnCheck = null; }
            return Task.CompletedTask;
        });

    [Fact]
    public Task DirectDashboardActivation_RetainsOriginalQueryFailureThroughDeparture()
        => WithOwnedShownNavigation(async (host, view, window) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var first = new IOException("original direct activation query");
            Task? departure = null;
            HashSet<Task> verified = [];
            Exception? observation = null;
            try
            {
                host.OnCheck = () => throw first;
                Assert.Same(first, Assert.Throws<IOException>(() => command.Execute(FeatureIds.More)));
                host.OnCheck = null;
                command.Execute(FeatureIds.More);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                departure = host.Shell.OnNavigatedFromAsync();
                Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => departure));
                verified.Add(departure); // Only the verified original outcome is expected.
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                host.OnCheck = null;
                if (departure is null) departure = host.Shell.OnNavigatedFromAsync();
                await OriginalUiTaskSettlement.JoinAsync(observation, [departure], verified);
            }
        });

    [Fact]
    public Task DirectDashboardActivation_RefusesHeldOriginalRemover()
        => WithOwnedShownNavigation(async (host, view, window) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var first = new IOException("held original direct-activation forwarder");
            Task? departure = null;
            HashSet<Task> verified = [];
            Exception? observation = null;
            try
            {
                host.OnHostRemove = () => throw first;
                host.Localization.ChangeLanguage(AppLanguage.Tamil);
                command.Execute(FeatureIds.More);
                Assert.Same(host.Home, host.Shell.ActiveTab);
                Assert.Equal(0, host.Home.Departures);
                host.OnHostRemove = null;
                departure = host.Shell.OnNavigatedFromAsync();
                Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => departure));
                verified.Add(departure);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                host.OnHostRemove = null;
                if (departure is null) departure = host.Shell.OnNavigatedFromAsync();
                await OriginalUiTaskSettlement.JoinAsync(observation, [departure], verified);
            }
        });

    [Fact]
    public Task DirectDashboardActivation_RefusesHeldActualShellCleanup()
        => WithOwnedShownNavigation(async (host, view, window) =>
        {
            var command = host.Shell.Navigation.ActivateCommand;
            var epoch = host.Shell.OwnedNavigation.Begin();
            Assert.True(view.TryCapturePendingActivation(host.Shell, out var captured));
            var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
            var first = new IOException("actual primary slot context clear");
            var clears = 0;
            ICommand? slotCommand = null;
            object? slotParam = null;
            Assert.True(captured.Scope.TryCreateSlot(
                captured.Change,
                view,
                PresentationCommandRole.Primary,
                _ => captured.Terminal,
                _ => publishedMore,
                () => slotCommand,
                cmd =>
                {
                    if (cmd is null)
                    {
                        clears++;
                        throw first;
                    }
                    slotCommand = cmd;
                },
                () => slotParam,
                param => slotParam = param,
                null,
                out var slot));
            host.Shell.OwnedNavigation.Complete(epoch);
            Settle(window);

            ((IOwnedNavigationView)view).CloseOwnedNavigation();
            Assert.True(((IOwnedNavigationView)view).HasOwnedNavigationDebt);
            Assert.True(captured.Scope.IsCleanupHeld);
            Assert.False(slot.CanExecute(publishedMore));
            slot.Execute(publishedMore);
            command.Execute(FeatureIds.More);
            Assert.Equal(1, clears);
            Assert.Same(host.Home, host.Shell.ActiveTab);
            Assert.Equal(0, host.Home.Departures);
            var departure = host.Shell.OnNavigatedFromAsync();
            var verified = new HashSet<Task>();
            Exception? observation = null;
            try
            {
                var retained = await Assert.ThrowsAsync<IOException>(() => departure);
                Assert.Same(first, retained);
                verified.Add(departure);
            }
            catch (Exception error) { observation = error; }
            finally
            {
                await OriginalUiTaskSettlement.JoinAsync(observation, [departure], verified);
            }
        });

    [Fact]
    public async Task DirectDashboardActivation_RetainsEnteredOriginalWorkUntilChildReturns()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var host = new Host(work: work);
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window { Width = 390, Height = 800, Content = view };
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? entry = null, actualChild = null, drain = null, stop = null, departure = null;
            IHostTopLevelLease? lease = null;
            Exception? observation = null;
            try
            {
                entry = host.EnterAsync(); await entry;
                window.Show(); lease = host.Roots.Attach(view); Settle(window);
                host.Home.OnDeparture = () => actualChild = held.Task;
                host.Shell.Navigation.ActivateCommand.Execute(FeatureIds.More);
                Assert.Same(held.Task, actualChild);
                Assert.Equal(1, host.Home.Departures);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
                drain = work.CloseAdmission(); stop = work.RequestStop();
                Assert.False(drain.IsCompleted); // The real admitted transition still owns the original child.
                host.Shell.Navigation.ActivateCommand.Execute(FeatureIds.Dashboard);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                held.TrySetResult(); // Release before joining every original and before any owner disposal.
                host.Home.OnDeparture = null;
                var cleanup = new PresentationCleanup(observation);
                try { departure = host.Shell.OnNavigatedFromAsync(); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [entry, actualChild, departure, drain, stop], work: work); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                cleanup.Attempt(() => lease?.Dispose());
                cleanup.Attempt(window.Close);
                cleanup.Attempt(host.Dispose);
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task RootDashboardBack_CurrentShownRouteKeepsReceivedTrue()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var navigation = Assert.IsType<NavigationService>(host.Navigation);
            var admitted = navigation.TryHandleRootBackRequest(() => true, out var received, out var dashboardOrigin);
            Assert.True(dashboardOrigin);
            Assert.True(admitted);
            Assert.True(received);
            Assert.Equal(1, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            Assert.Equal(FeatureIds.Dashboard, host.Shell.SelectedFeatureId);
            Assert.Same(host.Home, host.Shell.ActiveTab);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("hidden")]
    [InlineData("disabled")]
    [InlineData("pending")]
    [InlineData("modal")]
    [InlineData("rationale")]
    [InlineData("origin")]
    public Task RootDashboardBack_RefusesUnavailablePresentation(string state)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            switch (state)
            {
                case "hidden": view.IsVisible = false; break;
                case "disabled": view.IsEnabled = false; break;
                case "pending": host.Shell.OwnedNavigation.Begin(); break;
                case "modal":
                    Assert.IsAssignableFrom<ContentControl>(view.GetVisualParent()!.GetVisualParent()).IsEnabled = false;
                    break;
                case "rationale": host.RationaleVisible = true; break;
            }
            var admitted = Assert.IsType<NavigationService>(host.Navigation)
                .TryHandleRootBackRequest(() => state != "origin", out var received, out var dashboardOrigin);
            Assert.True(dashboardOrigin); // A refused Dashboard is still that original callback origin.
            Assert.False(admitted);
            Assert.False(received);
            Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            Assert.Same(host.Shell, host.Navigation.CurrentView);
            if (state == "pending")
            {
                Assert.True(view.TryCapturePendingActivation(host.Shell, out var pendingCapture));
                var publishedMore = host.Shell.Navigation.Items.Single(item => item.Id == FeatureIds.More).Id;
                var original = new IOException("actual root Back slot clear");
                ICommand? slotCommand = null;
                object? slotParam = null;
                Assert.True(pendingCapture.Scope.TryCreateSlot(
                    pendingCapture.Change,
                    view,
                    PresentationCommandRole.Primary,
                    _ => pendingCapture.Terminal,
                    _ => publishedMore,
                    () => slotCommand,
                    cmd =>
                    {
                        if (cmd is null) throw original;
                        slotCommand = cmd;
                    },
                    () => slotParam,
                    param => slotParam = param,
                    null,
                    out _));
                var scopeCleanup = new PresentationCleanup();
                pendingCapture.Scope.Close(scopeCleanup);
                Assert.Same(original, Assert.Throws<IOException>(scopeCleanup.ThrowIfFailed));
                Assert.True(((IOwnedNavigationView)view).HasOwnedNavigationDebt);
                Assert.True(pendingCapture.Scope.IsCleanupHeld);
                Assert.False(Assert.IsType<NavigationService>(host.Navigation)
                    .TryHandleRootBackRequest(() => true, out var heldResult, out var heldOrigin));
                Assert.True(heldOrigin); Assert.False(heldResult);
                Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("missing")]
    [InlineData("unshown")]
    [InlineData("wrong-context")]
    [InlineData("ambiguous")]
    public Task RootDashboardBack_RefusesMissingOrAmbiguousOriginalRoots(string scene)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            MainView? second = null; Window? secondWindow = null;
            Exception? observation = null;
            try
            {
                if (scene == "missing") model.Retire();
                if (scene == "unshown") window.Hide();
                if (scene == "wrong-context") root.DataContext = new object();
                if (scene == "ambiguous")
                {
                    second = new MainView(host.Services); AddKeyboardTemplates(second);
                    second.SetOwnedDataContext(model);
                    secondWindow = new Window { Width = 390, Height = 800, Content = second };
                    secondWindow.Show(); Settle(secondWindow);
                }
                var admitted = Assert.IsType<NavigationService>(host.Navigation)
                    .TryHandleRootBackRequest(() => true, out var received, out var dashboardOrigin);
                Assert.True(dashboardOrigin); Assert.False(admitted); Assert.False(received);
                Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
                Assert.Equal(FeatureIds.More, host.Shell.SelectedFeatureId);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => secondWindow?.Close()); cleanup.Attempt(() => second?.Retire());
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("replacement")]
    [InlineData("aba")]
    [InlineData("host")]
    [InlineData("layout")]
    [InlineData("retirement")]
    [InlineData("rationale")]
    [InlineData("attachment-aba")]
    [InlineData("same-receiver-reattach")]
    public Task RootDashboardBack_RechecksOriginalAfterOriginQuery(string action)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var navigation = Assert.IsType<NavigationService>(host.Navigation);
            var replacement = new MoreViewModel(_ => { });
            object originalReceiver = navigation, attachedReceiver = navigation;
            object originalEpoch = new(), attachmentEpoch = originalEpoch;
            var calls = 0;
            Window? otherWindow = null; IHostTopLevelLease? otherLease = null;
            Exception? observation = null;
            bool OriginalInput()
            {
                if (calls++ == 0)
                {
                    switch (action)
                    {
                        case "replacement": navigation.NavigateTo(replacement); break;
                        case "aba": navigation.NavigateTo(replacement); navigation.TryGoBack(); break;
                        case "host":
                            var other = new Border(); otherWindow = new Window { Content = other };
                            otherWindow.Show(); otherLease = host.Roots.Attach(other); break;
                        case "layout": host.Shell.OwnedNavigation.Begin(); break;
                        case "retirement": root.Retire(); break;
                        case "rationale": host.RationaleVisible = true; break;
                        case "attachment-aba":
                            attachedReceiver = new object(); attachmentEpoch = new object();
                            attachedReceiver = originalReceiver; attachmentEpoch = new object(); break;
                        case "same-receiver-reattach": attachmentEpoch = new object(); break;
                    }
                }
                return ReferenceEquals(originalReceiver, attachedReceiver)
                    && ReferenceEquals(originalEpoch, attachmentEpoch);
            }
            try
            {
                var admitted = navigation.TryHandleRootBackRequest(OriginalInput, out var received, out var dashboardOrigin);
                Assert.True(dashboardOrigin); Assert.False(admitted); Assert.False(received);
                Assert.True(calls > 0);
                Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
                if (action == "replacement") Assert.Same(replacement, navigation.CurrentView);
                else Assert.Same(host.Shell, navigation.CurrentView);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => otherLease?.Dispose()); cleanup.Attempt(() => otherWindow?.Close());
                cleanup.ThrowIfFailed();
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("origin")]
    [InlineData("context")]
    [InlineData("layout")]
    public Task RootDashboardBack_RechecksOriginalAfterHandlerAvailability(string action)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            var currentOrigin = true;
            source.Query = () =>
            {
                source.Query = null;
                if (action == "origin") currentOrigin = false;
                if (action == "context") root.DataContext = null;
                if (action == "layout") host.Shell.OwnedNavigation.Begin();
                return true;
            };
            try
            {
                var admitted = Assert.IsType<NavigationService>(host.Navigation)
                    .TryHandleRootBackRequest(() => currentOrigin, out var received, out var dashboardOrigin);
                Assert.True(dashboardOrigin); Assert.False(admitted); Assert.False(received);
                Assert.Equal(0, source.BackCalls);
                Assert.Equal(FeatureIds.More, source.SelectedFeatureId);
            }
            finally { source.Query = null; }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RootDashboardBack_PreservesOriginalHandlerOutcomeWithoutReplacementFallback(bool result)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var navigation = Assert.IsType<NavigationService>(host.Navigation);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            var replacement = new MoreViewModel(_ => { });
            source.Query = () => true;
            source.Back = () => { navigation.NavigateTo(replacement); return result; };
            try
            {
                var admitted = navigation.TryHandleRootBackRequest(() => true, out var received, out var dashboardOrigin);
                Assert.True(dashboardOrigin); Assert.True(admitted); Assert.Equal(result, received);
                Assert.Equal(1, source.BackCalls); Assert.Same(replacement, navigation.CurrentView);
                Assert.True(navigation.CanGoBack);
            }
            finally { source.Query = null; source.Back = null; }
            return Task.CompletedTask;
        }, withHistory: true);

    [Fact]
    public Task RootDashboardBack_FalseCanPopOnlyItsOriginalStackTarget()
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            var navigation = Assert.IsType<NavigationService>(host.Navigation);
            var source = Assert.IsType<KeyboardDashboard>(host.Shell);
            source.Query = () => true; source.Back = () => false;
            try
            {
                Assert.True(navigation.TryHandleRootBackRequest(() => true, out var received, out var dashboardOrigin));
                Assert.True(dashboardOrigin); Assert.True(received);
                Assert.Equal(1, source.BackCalls); Assert.Same(previous, navigation.CurrentView);
                Assert.Same(previous, model.CurrentPage); Assert.False(navigation.CanGoBack);
            }
            finally { source.Query = null; source.Back = null; }
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData("missing")]
    [InlineData("origin")]
    public Task RootDashboardBack_RefusedOriginStillRunsOriginalSecurityPrefix(string scene)
        => WithOwnedKeyboardBack((host, model, root, view, window, previous) =>
        {
            host.Shell.OpenFeature(FeatureIds.More); Settle(window);
            if (scene == "missing") root.DataContext = null;
            var queries = 0;
            host.Unlocked = false;
            var admitted = Assert.IsType<NavigationService>(host.Navigation)
                .TryHandleRootBackRequest(() => { queries++; return false; }, out var received, out var dashboardOrigin);
            Assert.True(dashboardOrigin); Assert.True(admitted); Assert.True(received);
            Assert.Equal(0, queries); Assert.IsType<KeyboardLockViewModel>(host.Navigation.CurrentView);
            Assert.Equal(0, Assert.IsType<KeyboardDashboard>(host.Shell).BackCalls);
            return Task.CompletedTask;
        }, withHistory: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RootDashboardBack_InitialNonDashboardKeepsRawOutcome(bool withHistory)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var services = new ServiceCollection().BuildServiceProvider();
            var navigation = new NavigationService(services,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<NavigationService>.Instance);
            var previous = new MoreViewModel(_ => { }); var page = new MoreViewModel(_ => { });
            Task? retirement = null; Exception? observation = null;
            try
            {
                if (withHistory) navigation.NavigateTo(previous);
                navigation.NavigateTo(page);
                var queries = 0;
                Assert.True(navigation.TryHandleRootBackRequest(() => { queries++; throw new IOException(); },
                    out var received, out var dashboardOrigin));
                Assert.False(dashboardOrigin); Assert.Equal(withHistory, received); Assert.Equal(0, queries);
                Assert.Same(withHistory ? previous : page, navigation.CurrentView);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                try { retirement = navigation.RetireAsync(); }
                catch (Exception failure) { observation = observation is null ? failure : new AggregateException(observation, failure); }
                await OriginalUiTaskSettlement.JoinAsync(observation, [retirement]);
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("origin")]
    [InlineData("availability")]
    [InlineData("security")]
    public async Task RootDashboardBack_RetainsOriginalFailureAndInitialClassification(string site)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host(useActualNavigation: true, keyboardCallbacks: true);
            var model = new MainViewModel(host.Navigation); var root = new MainView(host.Services);
            AddKeyboardTemplates(root); root.SetOwnedDataContext(model);
            var window = new Window { Width = 390, Height = 800, Content = root };
            var original = new IOException("original root Back " + site);
            Task? departure = null; HashSet<Task> verifiedTasks = [];
            var verifiedRetirements = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
            Exception? observation = null;
            try
            {
                window.Show(); Settle(window); await host.EnterAsync(); Settle(window);
                host.Shell.OpenFeature(FeatureIds.More); Settle(window);
                var source = Assert.IsType<KeyboardDashboard>(host.Shell);
                if (site == "availability") source.Query = () => throw original;
                if (site == "security") host.OnUnlocked = () => throw original;
                bool Origin() => site == "origin" ? throw original : true;
                var dashboardOrigin = false;
                Assert.Same(original, Assert.Throws<IOException>(() => Assert.IsType<NavigationService>(host.Navigation)
                    .TryHandleRootBackRequest(Origin, out _, out dashboardOrigin)));
                Assert.True(dashboardOrigin); // Classification predates even the security query which threw.
                source.Query = null; host.OnUnlocked = null;
                Assert.False(Assert.IsType<NavigationService>(host.Navigation)
                    .TryHandleRootBackRequest(() => true, out _, out _));
                Assert.Equal(0, source.BackCalls);
                departure = source.OnNavigatedFromAsync();
                Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => departure));
                verifiedTasks.Add(departure);
                var rootFailure = Assert.Throws<IOException>(root.Retire);
                Assert.Same(original, rootFailure); verifiedRetirements.Add(rootFailure);
                var modelFailure = Assert.Throws<AggregateException>(model.Retire);
                Assert.Same(original, Assert.Single(modelFailure.InnerExceptions)); verifiedRetirements.Add(modelFailure);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                host.OnUnlocked = null;
                if (host.Shell is KeyboardDashboard source) source.Query = null;
                var cleanup = new PresentationCleanup(observation);
                if (departure is null)
                {
                    try { departure = host.Shell.OnNavigatedFromAsync(); }
                    catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [departure], verifiedTasks); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                foreach (var retire in new Action[] { window.Close, root.Retire, model.Retire })
                {
                    try { retire(); }
                    catch (Exception failure)
                    {
                        if (!verifiedRetirements.Contains(failure))
                            cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw());
                    }
                }
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RootDashboardBack_EnteredStackKeepsOriginalWorkUntilChildReturns()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var host = new Host(useActualNavigation: true, work: work);
            var model = new MainViewModel(host.Navigation); var root = new MainView(host.Services);
            AddKeyboardTemplates(root); root.SetOwnedDataContext(model);
            var window = new Window { Width = 390, Height = 800, Content = root };
            var previous = new MoreViewModel(_ => { });
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? entry = null, actualChild = null, drain = null, stop = null, departure = null;
            Exception? observation = null;
            try
            {
                window.Show(); Settle(window); host.Navigation.NavigateTo(previous);
                entry = host.EnterAsync(); await entry; Settle(window);
                host.Home.OnDeparture = () => actualChild = held.Task;
                Assert.True(Assert.IsType<NavigationService>(host.Navigation)
                    .TryHandleRootBackRequest(() => true, out var received, out var dashboardOrigin));
                Assert.True(dashboardOrigin); Assert.True(received);
                Assert.Same(held.Task, actualChild); Assert.Same(previous, host.Navigation.CurrentView);
                drain = work.CloseAdmission(); stop = work.RequestStop();
                Assert.False(drain.IsCompleted);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                held.TrySetResult(); host.Home.OnDeparture = null;
                var cleanup = new PresentationCleanup(observation);
                try { departure = host.Shell.OnNavigatedFromAsync(); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [entry, actualChild, departure, stop, drain]); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                cleanup.Attempt(window.Close); cleanup.Attempt(root.Retire); cleanup.Attempt(model.Retire);
                cleanup.Attempt(work.Dispose); cleanup.Attempt(host.Dispose); cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    private static global::Avalonia.Input.KeyEventArgs RaiseBack(MainView root, bool altLeft = false)
    {
        var key = new global::Avalonia.Input.KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = altLeft ? Key.Left : Key.Escape,
            KeyModifiers = altLeft ? KeyModifiers.Alt : KeyModifiers.None,
            Source = root,
        };
        root.RaiseEvent(key); // Real existing routed MainView handler; no private invocation/native key claim.
        return key;
    }

    private static void AddKeyboardTemplates(MainView root)
    {
        var locator = new ViewLocator();
        root.DataTemplates.Add(new FuncDataTemplate<ViewModelBase>((value, _) =>
            value is DashboardViewModel ? new DashboardView()
            : value is HomeViewModel ? new HomeView()
            : locator.Build(value)));
    }

    private static async Task WithOwnedKeyboardBack(
        Func<Host, MainViewModel, MainView, DashboardView, Window, ViewModelBase?, Task> verify,
        bool withHistory = false)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host(useActualNavigation: true, keyboardCallbacks: true);
            var model = new MainViewModel(host.Navigation);
            var root = new MainView(host.Services);
            AddKeyboardTemplates(root);
            root.SetOwnedDataContext(model);
            var window = new Window { Width = 390, Height = 800, Content = root };
            ViewModelBase? previous = withHistory ? new MoreViewModel(_ => { }) : null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                window.Show(); Settle(window);
                if (previous is not null) host.Navigation.NavigateTo(previous);
                await host.EnterAsync(); Settle(window);
                var view = root.GetVisualDescendants().OfType<DashboardView>().Single();
                Assert.Same(host.Shell, view.DataContext);
                await verify(host, model, root, view, window, previous);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                try { departure = host.Shell.OnNavigatedFromAsync(); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [departure]); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                cleanup.Attempt(window.Close);
                cleanup.Attempt(root.Retire);
                cleanup.Attempt(model.Retire);
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    private sealed class KeyboardDashboard(IServiceProvider services, INavigationPreferenceService preferences)
        : DashboardViewModel(services, preferences), IBackNavigationHandler
    {
        private Action? _backChanged;
        public Func<bool>? Query { get; set; }
        public Func<bool>? Back { get; set; }
        public int BackCalls { get; private set; }
        bool IBackNavigationHandler.CanHandleBackRequest => Query?.Invoke() ?? CanHandleBackRequest;
        bool IBackNavigationHandler.HandleBackRequested()
        {
            BackCalls++;
            return Back?.Invoke() ?? HandleBackRequested();
        }
        event Action? IBackNavigationHandler.BackNavigationStateChanged
        {
            add { _backChanged += value; BackNavigationStateChanged += value; }
            remove { _backChanged -= value; BackNavigationStateChanged -= value; }
        }
        public void RaiseBackAvailability() => _backChanged?.Invoke();
    }

    private sealed class KeyboardLockViewModel(IAppLockState state, INavigationService navigation)
        : LockViewModel(new KeyboardSetup(), new KeyboardBiometric(), state, navigation, new NullAppReadinessReporter())
    {
        public override Task OnNavigatedToAsync() => Task.CompletedTask;
    }
    private sealed class KeyboardSetup : SetupServiceStub;
    private sealed class KeyboardBiometric : Kanakkupilla.Application.Interfaces.Platform.IBiometricUnlockService
    {
        public bool IsAvailable => false;
        public Task<bool> AuthenticateAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private static async Task WithOwnedShownNavigation(Func<Host, DashboardView, Window, Task> verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardNavigationTests));
        await session.Dispatch<bool>(async () =>
        {
            using var host = new Host();
            await host.EnterAsync();
            var view = new DashboardView { DataContext = host.Shell };
            var window = new Window { Width = 390, Height = 800, Content = view };
            IHostTopLevelLease? lease = null;
            Exception? observation = null;
            try
            {
                window.Show(); lease = host.Roots.Attach(view); Settle(window);
                await verify(host, view, window);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                cleanup.Attempt(() => lease?.Dispose());
                cleanup.Attempt(window.Close);
                cleanup.ThrowIfFailed();
            }
            return true;
        }, CancellationToken.None);
    }

    private static void AssertCanonicalSpatialShellStyleOwner(InnvtSpatialShell shell)
        => Assert.Equal(new Uri("avares://Innvt.Framework.Avalonia/Themes/InnvtSpatialShell.axaml"),
            Assert.IsType<global::Avalonia.Markup.Xaml.Styling.StyleInclude>(Assert.Single(shell.Styles)).Source);

    private static ContentPresenter NavigationPresenter(Button button)
        => button.GetTemplateDescendants().OfType<ContentPresenter>()
            .Single(part => part.Name == "PART_ContentPresenter");

    private static void AssertSpatialFocusAdorner(Window window, Button button)
    {
        Assert.True(button.IsFocused);
        Assert.Contains(":focus-visible", button.Classes);
        var layer = AdornerLayer.GetAdornerLayer(button);
        var liveRing = layer?.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(border => border.BorderThickness == new Thickness(2));
        if (liveRing is not null)
        {
            AssertResourceBrush(window, "InnvtFocusBrush", liveRing.BorderBrush);
            return;
        }
        var adorner = Assert.IsType<Border>(button.FocusAdorner!.Build());
        Assert.Equal(new Thickness(2), adorner.BorderThickness);
        Assert.True(window.TryFindResource("InnvtFocusBrush", window.ActualThemeVariant, out var focusBrush));
        Assert.IsAssignableFrom<ISolidColorBrush>(focusBrush);
    }

    private static void AssertSpatialActivePalette(InnvtSpatialShell shell, Button button)
    {
        Assert.True(button.Classes.Contains("active"));
        var resolvedAccent = Assert.IsAssignableFrom<ISolidColorBrush>(shell.Resources["InnvtSpatialResolvedAccentBrush"]);
        var resolvedSoft = Assert.IsAssignableFrom<ISolidColorBrush>(shell.Resources["InnvtSpatialResolvedSoftBrush"]);
        var resolvedBorder = Assert.IsAssignableFrom<ISolidColorBrush>(shell.Resources["InnvtSpatialResolvedBorderBrush"]);
        AssertPaletteBrush(resolvedSoft, button.Background);
        AssertPaletteBrush(resolvedBorder, button.BorderBrush);
        AssertPaletteBrush(resolvedAccent, button.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Classes.Contains("innvt-spatial-nav-label")).Foreground);
        AssertPaletteBrush(resolvedAccent, button.GetVisualDescendants().OfType<IconView>().Single().Foreground);
    }

    private static void AssertPaletteBrush(IBrush? expected, IBrush? actual)
        => Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(expected).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(actual).Color);

    private static Button[] SpatialPrimaryButtons(InnvtSpatialShell shell) => shell.GetVisualDescendants().OfType<Button>()
        .Where(button => button.Classes.Contains("innvt-spatial-nav")
            && button.Name is not "PART_AskAvaButton" and not "PART_SettingsButton")
        .ToArray();

    private static Button SpatialPrimaryButton(InnvtSpatialShell shell, string id)
    {
        var label = shell.PrimaryNavItems.Single(item => item.Id == id).Label;
        return SpatialPrimaryButtons(shell).Single(button =>
            button.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == label));
    }

    private static Button[] SpatialOrnamentButtons(InnvtSpatialShell shell) => shell.GetVisualDescendants().OfType<Button>()
        .Where(button => button.Classes.Contains("innvt-spatial-ornament-btn"))
        .ToArray();

    private static T SpatialPart<T>(InnvtSpatialShell shell, string name) where T : Control
        => shell.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    // A translated point can exist outside a scroll viewport; expose the real target first.
    private static void AssertPointerPointVisible(Window window, Button button, Point point)
    {
        var viewport = button.GetVisualAncestors().OfType<ScrollContentPresenter>().First();
        var viewportPoint = window.TranslatePoint(point, viewport);
        Assert.True(viewportPoint.HasValue);
        Assert.True(new Rect(viewport.Bounds.Size).Contains(viewportPoint.Value));
        Assert.True(new Rect(window.ClientSize).Contains(point));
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

    private static void AssertResourceBrush(Control host, string key, IBrush? actual)
    {
        Assert.True(host.TryFindResource(key, host.ActualThemeVariant, out var value));
        Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(value).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(actual).Color);
    }

    private sealed class Host : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly bool _useActualNavigation;
        private NavigationService? _actualNavigation;
        public IServiceProvider Services => _services;
        public INavigationService Navigation => _services.GetRequiredService<INavigationService>();
        public Action? OnHostRemove { get; set; }
        private readonly ForwardingHostAccessor _forwardingRoots;
        public DashboardViewModel Shell { get; }
        public RecordingHome Home { get; } = new();
        public CashFlowAutomationViewModel Automation { get; }
        public int AutomationReads { get; private set; }
        public TestLocalization Localization { get; } = new();
        public HostTopLevelAccessor Roots { get; } = new();
        public ViewModelBase? CurrentRoot { get; set; }
        public bool Unlocked { get; set; } = true;
        public bool RationaleVisible { get; set; }
        public long Generation { get; set; } = 1;
        public Action? OnCheck { get; set; }
        public Func<bool>? OnActivity { get; set; }
        public Func<bool>? OnTryCancel { get; set; }
        public Func<bool>? OnUnlocked { get; set; }
        public List<string> Calls { get; } = [];
        public IReadOnlyList<string> Slots { get; set; } =
            [FeatureIds.Income, FeatureIds.Subscriptions, FeatureIds.Dashboard, FeatureIds.Emis];

        public Host(bool useActualNavigation = false, bool keyboardCallbacks = false, IAppWorkLifetime? work = null)
        {
            _useActualNavigation = useActualNavigation;
            _forwardingRoots = new ForwardingHostAccessor(Roots, () => OnHostRemove?.Invoke());
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
                method.Name == nameof(IAccountService.GetAllAsync)
                    ? Task.FromResult<IReadOnlyList<AccountSummaryDto>>([])
                    : throw new NotSupportedException(method.Name));
            var automation = RecordingServiceProxy.Create<ICashFlowAutomationService>((method, _) =>
            {
                Assert.Equal(nameof(ICashFlowAutomationService.GetSummaryAsync), method.Name);
                AutomationReads++;
                return Task.FromResult(new CashFlowAutomationSummaryDto([], [], [], new(0, 0, 0m, "", "")));
            });
            Automation = new CashFlowAutomationViewModel(automation, accounts, TimeProvider.System);
            var navigation = RecordingServiceProxy.Create<INavigationService>((method, _) =>
                method.Name == "get_CurrentView" ? CurrentRoot : throw new NotSupportedException(method.Name));
            var lockState = RecordingServiceProxy.Create<IAppLockState>((method, _) =>
            {
                if (method.Name == "get_IsLockRequired") return false;
                Assert.Equal("get_IsUnlocked", method.Name);
                Calls.Add("unlock");
                return OnUnlocked?.Invoke() ?? Unlocked;
            });
            var lifecycle = RecordingServiceProxy.Create<IAppLifecycleCoordinator>((method, _) =>
            {
                if (method.Name == nameof(IAppLifecycleCoordinator.OnUserActivity))
                {
                    Calls.Add("activity");
                    return OnActivity?.Invoke() ?? false;
                }
                Assert.Equal(nameof(IAppLifecycleCoordinator.CheckInactivity), method.Name);
                Calls.Add("check");
                OnCheck?.Invoke();
                return null;
            });
            var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
                method.Name == "get_Generation" ? Generation : throw new NotSupportedException(method.Name));
            var rationale = RecordingServiceProxy.Create<INativeAccessRationaleState>((method, _) => method.Name switch
            {
                "get_IsVisible" => RationaleVisible,
                nameof(INativeAccessRationaleState.TryCancel) => OnTryCancel?.Invoke() ?? false,
                _ => throw new NotSupportedException(method.Name),
            });
            var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
                method.Name == nameof(INavigationPreferenceService.GetLayoutAsync)
                    ? Task.FromResult(new NavigationLayoutDto(Slots)) : throw new NotSupportedException(method.Name));
            _services = new ServiceCollection().AddSingleton<HomeViewModel>(Home)
                .AddSingleton<PlanViewModel>(new RecordingPlan())
                .AddSingleton(Automation)
                .AddSingleton<ILocalizationService>(Localization).AddSingleton<IHostTopLevelAccessor>(_forwardingRoots)
                .AddSingleton<INavigationService>(provider => useActualNavigation
                    ? (_actualNavigation ??= new NavigationService(provider,
                        Microsoft.Extensions.Logging.Abstractions.NullLogger<NavigationService>.Instance, lockState, work))
                    : navigation).AddSingleton(lockState)
                .AddSingleton(lifecycle).AddSingleton(operations).AddSingleton(rationale)
                .AddSingleton<LockViewModel>(provider => new KeyboardLockViewModel(lockState,
                    provider.GetRequiredService<INavigationService>())).BuildServiceProvider();
            Shell = keyboardCallbacks ? new KeyboardDashboard(_services, preferences)
                : new DashboardViewModel(_services, preferences, work);
        }

        public Task EnterAsync()
        {
            CurrentRoot = Shell;
            if (_useActualNavigation)
            {
                Navigation.NavigateTo(Shell);
                return Task.CompletedTask; // This scene's layout service returns a completed original Task.
            }
            return Shell.OnNavigatedToAsync();
        }

        public void Dispose()
        {
            Shell.Navigation.Leave();
            _services.Dispose();
        }
    }

    private sealed class ForwardingHostAccessor(HostTopLevelAccessor original, Action beforeRemove) : IHostTopLevelAccessor
    {
        public TopLevel? Current => original.Current;
        public event EventHandler? Changed
        {
            add => original.Changed += value;
            remove { beforeRemove(); original.Changed -= value; }
        }
        public IHostTopLevelLease Attach(Control root) => original.Attach(root);
        public IHostTopLevelLease Attach(Control root, Action<IHostTopLevelLease> retainOwnership)
            => original.Attach(root, retainOwnership);
    }

    private sealed class RecordingPlan() : PlanViewModel(null!, null!, null!, null!)
    {
        public override Task OnNavigatedToAsync() => Task.CompletedTask;
        public override Task OnNavigatedFromAsync() => Task.CompletedTask;
    }

    private sealed class RecordingHome() : HomeViewModel(null!, null!, null!, null!, null!)
    {
        public int Arrivals { get; private set; }
        public int Departures { get; private set; }
        public override Task OnNavigatedToAsync() { Arrivals++; return Task.CompletedTask; }
        public Func<Task>? OnDeparture { get; set; }
        public override Task OnNavigatedFromAsync() { Departures++; return OnDeparture?.Invoke() ?? Task.CompletedTask; }
    }

    private sealed class TestLocalization : ILocalizationService
    {
        private Action<AppLanguage>? _changed;
        public AppLanguage CurrentLanguage { get; private set; }
        public int ListenerCount => _changed?.GetInvocationList().Length ?? 0;
        public event Action<AppLanguage>? LanguageChanged { add => _changed += value; remove => _changed -= value; }
        public string GetString(string key, string fallback)
            => CurrentLanguage == AppLanguage.Tamil && key == "Nav.Dashboard" ? "Tamil dashboard label"
                : Avalonia.Application.Current is DatePickerAccessibilityTests.DatePickerTestApplication app
                    ? app.Localization.GetString(key, fallback) : fallback;
        public void SetLanguage(AppLanguage language) => ChangeLanguage(language);
        public void ChangeLanguage(AppLanguage language) { CurrentLanguage = language; _changed?.Invoke(language); }
    }
}
