// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
#endif

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave33OnboardingUiFlowTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task FirstRunOnboarding_StaysPersistentWithCollapsedTerms_SelectsDriveBackup_AndRoutesOnFinish()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave33OnboardingUiFlowTests));
        await session.Dispatch(async () =>
        {
            var fakeService = new FakeOnboardingExperienceService(AppStartupRoute.FirstTimeOnboarding);
            var overlay = new AppOverlayCoordinator(fakeService);
            var nav = new TestNavigationService();
            var startup = new StubStartupCoordinator(new AppStartupResult(
                ThemePreference.Light,
                "en",
                1.0,
                new SecuritySettingsDto(false, false, false),
                NeedsSetup: true));
            var pickedFolder = Path.Combine(Path.GetTempPath(), "kanakkupilla-custom-test");
            var folderFiles = new FolderPickerStub(pickedFolder);

            var vm = CreateOnboardingViewModel(startup, nav, fakeService, overlay, folderFiles);
            var view = new OnboardingView { DataContext = vm };
            view.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            var window = new Window { Content = view, Width = 1024, Height = 768 };

            try
            {
                window.Show();
                Settle(window);

                // Before startup finishes or when starting, Wave33 host must stay hidden (zero flash).
                var loadingShell = Assert.IsType<StackPanel>(view.FindControl<StackPanel>("LoadingShell"));
                var wave33Container = Assert.IsType<Border>(view.FindControl<Border>("Wave33HostContainer"));
                Assert.True(loadingShell.IsVisible);
                Assert.False(wave33Container.IsVisible);

                await vm.OnNavigatedToAsync();
                Settle(window);

                // First-run onboarding stays visible persistently and NEVER auto-dismisses.
                Assert.True(vm.IsFirstRunOnboardingActive);
                Assert.False(vm.IsStarting);
                Assert.Null(nav.ClearedTo);
                Assert.True(wave33Container.IsVisible);
                Assert.False(loadingShell.IsVisible);

#if !INNVT_FRAMEWORK_OPENSOURCE
                var flowHost = Assert.IsType<InnvtOnboardingFlowHost>(
                    view.FindControl<ContentControl>("Wave33OnboardingHost")!.Content);
                Assert.Equal(InnvtOnboardingStep.Welcome, flowHost.CurrentStep);

                // Expandable agreement card is collapsed by default and toggles cleanly.
                var agreementToggle = FindVisualByName<ToggleButton>(flowHost, "PART_AgreementToggle");
                var agreementBody = FindVisualByName<Border>(flowHost, "PART_AgreementBody");
                Assert.False(agreementBody.IsVisible);
                agreementToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.True(agreementBody.IsVisible);

                // Advance Step 1 -> Step 2 WhatsApp-style backup preference.
                FindVisualByName<Button>(flowHost, "PART_AgreeAndContinueButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.Equal(InnvtOnboardingStep.Backup, flowHost.CurrentStep);
                Assert.True(FindVisualByName<Border>(flowHost, "PART_InnvtOneComingSoonCard").IsVisible);

                FindVisualByName<Button>(flowHost, "PART_Tile_CustomFolder")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                FindVisualByName<Button>(flowHost, "PART_Cadence_Weekly")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                // Browse button invokes IUserFileService.PickFolderAsync cleanly.
                FindVisualByName<Button>(flowHost, "PART_BrowseFolderButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.Equal(pickedFolder, flowHost.BackupCustomPath);

                // Explicit finish persists choice and routes cleanly to SetupWizard.
                FindVisualByName<Button>(flowHost, "PART_BackupContinueButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                Assert.False(vm.IsFirstRunOnboardingActive);
                Assert.NotNull(fakeService.LastCompletion);
                Assert.Equal(AppBackupProvider.CustomFolder, fakeService.LastCompletion!.BackupProvider);
                Assert.Equal(pickedFolder, fakeService.LastCompletion.CustomFolderPath);
                Assert.Equal(AppBackupCadence.Weekly, fakeService.LastCompletion.BackupCadence);
                Assert.Equal(typeof(SetupWizardViewModel), nav.ClearedTo);
#endif
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WhatsNewGate_DefersDuringPinLock_ShowsOnceOnDashboard_AndSkipsOnReadyLaunch()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave33OnboardingUiFlowTests));
        await session.Dispatch(async () =>
        {
            var fakeService = new FakeOnboardingExperienceService(AppStartupRoute.WhatsNewUpdate);
            var overlay = new AppOverlayCoordinator(fakeService);
            var nav = new TestNavigationService();
            var mainVm = new MainViewModel(nav, overlayCoordinator: overlay);

            // Simulate PIN-enabled update startup: queues What's New without showing on Lock screen.
            var pinStartup = new StubStartupCoordinator(new AppStartupResult(
                ThemePreference.Light,
                "en",
                1.0,
                new SecuritySettingsDto(true, false, true),
                NeedsSetup: false));
            var onboardingVm = CreateOnboardingViewModel(pinStartup, nav, fakeService, overlay);
            await onboardingVm.OnNavigatedToAsync();

            Assert.False(onboardingVm.IsFirstRunOnboardingActive);
            Assert.Equal(typeof(LockViewModel), nav.ClearedTo);
            Assert.False(mainVm.IsWhatsNewVisible);

            // Simulate unlock reaching DashboardViewModel: What's New modal appears cleanly.
            var (dashboardProvider, dashboard) = CreateMinimalDashboard(nav);
            using var _ = dashboardProvider;
            nav.RaiseCurrentView(dashboard);
            Assert.True(mainVm.IsWhatsNewVisible);

            var mainView = new MainView(dashboardProvider);
            mainView.SetOwnedDataContext(mainVm);
            var window = new Window { Content = mainView, Width = 1024, Height = 768 };
            try
            {
                window.Show();
                Settle(window);

                var backdrop = Assert.IsType<Border>(mainView.FindControl<Border>("WhatsNewOverlayBackdrop"));
                Assert.True(backdrop.IsVisible);
#if !INNVT_FRAMEWORK_OPENSOURCE
                var dialog = Assert.IsType<InnvtWhatsNewDialog>(
                    mainView.FindControl<ContentControl>("WhatsNewModalHost")!.Content);
                Assert.NotNull(dialog.Release);
#endif
                mainVm.DismissWhatsNewCommand.Execute(null);
                Settle(window);
                Assert.False(mainVm.IsWhatsNewVisible);
                Assert.False(backdrop.IsVisible);
                Assert.Equal(1, fakeService.MarkWhatsNewSeenCalls);

                // Subsequent WorkspaceReady launch never flashes onboarding or What's New.
                fakeService.Route = AppStartupRoute.WorkspaceReady;
                var readyVm = CreateOnboardingViewModel(
                    new StubStartupCoordinator(new AppStartupResult(
                        ThemePreference.Light,
                        "en",
                        1.0,
                        new SecuritySettingsDto(false, false, false),
                        NeedsSetup: false)),
                    nav,
                    fakeService,
                    overlay);
                await readyVm.OnNavigatedToAsync();
                nav.RaiseCurrentView(dashboard);

                Assert.False(readyVm.IsFirstRunOnboardingActive);
                Assert.False(mainVm.IsWhatsNewVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Wave37_OnboardingOverlayChrome_And_GoogleStyleTermsSheet_WorkAcrossLightAndDarkWithoutFluentBlue()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave33OnboardingUiFlowTests));
        await session.Dispatch(async () =>
        {
            foreach (var theme in new[]
            {
                global::Avalonia.Styling.ThemeVariant.Light,
                global::Avalonia.Styling.ThemeVariant.Dark,
            })
            {
                var fakeService = new FakeOnboardingExperienceService(AppStartupRoute.FirstTimeOnboarding);
                var overlay = new AppOverlayCoordinator(fakeService);
                var nav = new TestNavigationService();
                var startup = new StubStartupCoordinator(new AppStartupResult(
                    ThemePreference.Light,
                    "en",
                    1.0,
                    new SecuritySettingsDto(false, false, false),
                    NeedsSetup: true));

                var vm = CreateOnboardingViewModel(startup, nav, fakeService, overlay);
                var view = new OnboardingView { DataContext = vm };
                var window = new Window
                {
                    Width = 1280,
                    Height = 800,
                    RequestedThemeVariant = theme,
                    Content = view,
                };
                try
                {
                    await vm.OnNavigatedToAsync();
                    window.Show();
                    Settle(window);

                    Assert.True(vm.IsFirstRunOnboardingActive);
                    var container = Assert.IsType<Border>(view.FindControl<Border>("Wave33HostContainer"));
                    Assert.True(double.IsPositiveInfinity(container.MaxWidth));
                    Assert.Equal(global::Avalonia.Layout.HorizontalAlignment.Stretch, container.HorizontalAlignment);

                    var scroller = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("LoadingShellScroller"));
                    Assert.False(scroller.IsVisible);

#if !INNVT_FRAMEWORK_OPENSOURCE
                    var flowHost = Assert.Single(view.GetVisualDescendants().OfType<Innvt.Framework.Avalonia.Controls.InnvtOnboardingFlowHost>());
                    Assert.DoesNotContain(
                        flowHost.GetVisualAncestors(),
                        ancestor => ancestor is ScrollViewer);

                    var dragStrip = FindVisualByName<Border>(flowHost, "PART_WindowDragStrip");
                    Assert.True(dragStrip.IsHitTestVisible);
                    Assert.True(dragStrip.Height >= 44d);
                    Assert.Equal(global::Avalonia.Media.Brushes.Transparent, dragStrip.Background);
                    if (OperatingSystem.IsMacOS())
                        Assert.True(dragStrip.Margin.Left >= 78d);

                    var toggle = FindVisualByName<global::Avalonia.Controls.Primitives.ToggleButton>(flowHost, "PART_AgreementToggle");
                    var body = FindVisualByName<Border>(flowHost, "PART_AgreementBody");
                    var fullOverlay = FindVisualByName<Grid>(flowHost, "PART_FullTermsOverlay");
                    Assert.False(body.IsVisible);
                    Assert.False(fullOverlay.IsVisible);

                    toggle.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                    Assert.True(body.IsVisible);

                    var toggleBorder = FindVisualByName<Border>(toggle, "PART_DisclosureToggleBorder");
                    if (toggleBorder.Background is global::Avalonia.Media.ISolidColorBrush solid)
                    {
                        var c = solid.Color;
                        Assert.False(c.A > 180 && c.R < 50 && c.B > 170);
                    }

                    Assert.NotNull(FindVisualByName<Grid>(flowHost, "PART_TermsHighlight_0"));
                    Assert.NotNull(FindVisualByName<Grid>(flowHost, "PART_TermsHighlight_3"));

                    var readMoreButton = FindVisualByName<Button>(flowHost, "PART_ReadFullTermsButton");
                    readMoreButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle(window);

                    Assert.True(flowHost.IsFullTermsOpen);
                    Assert.True(fullOverlay.IsVisible);
                    Assert.True(FindVisualByName<Button>(flowHost, "PART_OpenFullTermsUrlButton").IsVisible);
                    var docText = FindVisualByName<TextBlock>(flowHost, "PART_FullTermsDocumentText").Text ?? string.Empty;
                    Assert.Contains("Optional Innvt One", docText, StringComparison.Ordinal);
                    Assert.Contains(Kanakkupilla.UI.Features.Onboarding.KanakkupillaOnboardingContent.LegalTermsUrl, docText, StringComparison.Ordinal);
                    Assert.DoesNotContain("Pre-Release Template", docText, StringComparison.OrdinalIgnoreCase);

                    FindVisualByName<Button>(flowHost, "PART_CloseFullTermsButton")
                        .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                    Assert.False(flowHost.IsFullTermsOpen);
                    Assert.False(fullOverlay.IsVisible);
#endif
                }
                finally
                {
                    window.Close();
                }
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Wave37_MainViewWhatsNew_And_SettingsTerms_ExposeDraggableChromeAndGoogleStyleTerms()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave33OnboardingUiFlowTests));
        await session.Dispatch(() =>
        {
            var fakeService = new FakeOnboardingExperienceService(AppStartupRoute.WorkspaceReady);
            var overlay = new AppOverlayCoordinator(fakeService);
            var nav = new TestNavigationService();
            var (provider, _) = CreateMinimalDashboard(nav);
            using var _ = provider;
            var mainVm = new MainViewModel(nav, overlayCoordinator: overlay);
            var settingsVm = CreateMinimalSettingsViewModel(nav, fakeService, overlay);
            var settingsView = new SettingsView { DataContext = settingsVm };
            var mainView = new MainView(provider);
            mainView.SetOwnedDataContext(mainVm);

            var window = new Window { Width = 1200, Height = 780, Content = mainView };
            try
            {
                window.Show();
                Settle(window);

                overlay.ShowWhatsNew();
                Settle(window);

                var wnBackdrop = Assert.IsType<Border>(mainView.FindControl<Border>("WhatsNewOverlayBackdrop"));
                var wnHost = Assert.IsType<ContentControl>(mainView.FindControl<ContentControl>("WhatsNewModalHost"));
                Assert.True(wnBackdrop.IsVisible);
#if !INNVT_FRAMEWORK_OPENSOURCE
                Assert.True(double.IsPositiveInfinity(wnHost.MaxWidth));
                var dialog = Assert.IsType<Innvt.Framework.Avalonia.Controls.InnvtWhatsNewDialog>(wnHost.Content);
                Assert.DoesNotContain(dialog.GetVisualAncestors(), ancestor => ancestor is ScrollViewer);
                var wnStrip = FindVisualByName<Border>(dialog, "PART_WindowDragStrip");
                Assert.True(wnStrip.IsHitTestVisible);
                Assert.True(wnStrip.Height >= 44d);
#endif
                mainVm.DismissWhatsNewCommand.Execute(null);
                Settle(window);

                var settingsWin = new Window { Width = 1100, Height = 760, Content = settingsView };
                try
                {
                    settingsWin.Show();
                    Settle(settingsWin);
#if !INNVT_FRAMEWORK_OPENSOURCE
                    var settingsTerms = Assert.IsType<Innvt.Framework.Avalonia.Controls.InnvtExpandableAgreementCard>(
                        settingsView.FindControl<ContentControl>("SettingsTermsHost")!.Content);
                    Assert.Equal(Kanakkupilla.UI.Features.Onboarding.KanakkupillaOnboardingContent.LegalTermsUrl, settingsTerms.FullTermsUrl);
                    Assert.Equal(4, settingsTerms.TermsHighlights!.Count);

                    settingsTerms.IsExpanded = true;
                    Settle(settingsWin);
                    var readFullBtn = FindVisualByName<Button>(settingsTerms, "PART_ReadFullTermsButton");
                    readFullBtn.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle(settingsWin);
                    Assert.True(overlay.IsTermsVisible);
#endif
                }
                finally
                {
                    settingsWin.Close();
                }

                Settle(window);
                Assert.True(mainVm.IsTermsModalVisible);
#if !INNVT_FRAMEWORK_OPENSOURCE
                var modalTerms = Assert.IsType<Innvt.Framework.Avalonia.Controls.InnvtExpandableAgreementCard>(
                    mainView.FindControl<ContentControl>("TermsModalHost")!.Content);
                Assert.Equal(Kanakkupilla.UI.Features.Onboarding.KanakkupillaOnboardingContent.LegalTermsUrl, modalTerms.FullTermsUrl);
                Assert.Equal(4, modalTerms.TermsHighlights!.Count);
                Assert.NotNull(FindVisualByName<Grid>(modalTerms, "PART_TermsHighlight_0"));
                Assert.NotNull(FindVisualByName<Grid>(modalTerms, "PART_TermsHighlight_3"));
#endif
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Wave37_1_PostShow_IsReducedMotion_Toggle_DoesNotThrow_OnOnboardingAndTermsCards()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave33OnboardingUiFlowTests));
        await session.Dispatch(async () =>
        {
            var fakeService = new FakeOnboardingExperienceService(AppStartupRoute.FirstTimeOnboarding);
            var overlay = new AppOverlayCoordinator(fakeService);
            var nav = new TestNavigationService();
            var startup = new StubStartupCoordinator(new AppStartupResult(
                ThemePreference.Light,
                "en",
                1.0,
                new SecuritySettingsDto(false, false, false),
                NeedsSetup: true));

            var vm = CreateOnboardingViewModel(startup, nav, fakeService, overlay);
            var view = new OnboardingView { DataContext = vm };
            var window = new Window { Width = 1100, Height = 760, Content = view };
            try
            {
                await vm.OnNavigatedToAsync();
                window.Show();
                Settle(window);

#if !INNVT_FRAMEWORK_OPENSOURCE
                var flowHost = Assert.Single(view.GetVisualDescendants().OfType<Innvt.Framework.Avalonia.Controls.InnvtOnboardingFlowHost>());
                var toggle = FindVisualByName<global::Avalonia.Controls.Primitives.ToggleButton>(flowHost, "PART_AgreementToggle");

                // Exercise post-Show IsReducedMotion transitions true -> false -> true without recreating ControlTheme.
                foreach (var reduced in new[] { true, false, true })
                {
                    flowHost.IsReducedMotion = reduced;
                    Settle(window);
                    toggle.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                }
#endif
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Settings_Reentry_MountsBackupChoiceAndTerms_AndOpensWhatsNewAndTermsModals()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave33OnboardingUiFlowTests));
        await session.Dispatch(() =>
        {
            var fakeService = new FakeOnboardingExperienceService(AppStartupRoute.WorkspaceReady);
            var overlay = new AppOverlayCoordinator(fakeService);
            var nav = new TestNavigationService();
            var mainVm = new MainViewModel(nav, overlayCoordinator: overlay);
            var settingsVm = CreateMinimalSettingsViewModel(nav, fakeService, overlay);

            var view = new SettingsView { DataContext = settingsVm };
            view.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            var window = new Window { Content = view, Width = 960, Height = 900 };
            try
            {
                window.Show();
                Settle(window);

#if !INNVT_FRAMEWORK_OPENSOURCE
                var backupSettings = Assert.IsType<InnvtBackupDestinationSettingsView>(
                    view.FindControl<ContentControl>("SettingsBackupPreferenceHost")!.Content);
                Assert.False(backupSettings.IsDestinationPickerOpen);
                Assert.NotNull(FindVisualByName<Button>(backupSettings, "PART_BackupNowButton"));
                Assert.NotNull(FindVisualByName<Button>(backupSettings, "PART_ChangeDestinationButton"));

                var termsCard = Assert.IsType<InnvtExpandableAgreementCard>(
                    view.FindControl<ContentControl>("SettingsTermsHost")!.Content);
                Assert.False(termsCard.IsExpanded);
#endif
                // Saving free backup destination persists preference; InnvtOneFuture refuses safely.
                settingsVm.SaveBackupDestinationSelection(
                    AppBackupProvider.GoogleDrive,
                    null,
                    AppBackupCadence.Weekly);
                Assert.Equal(AppBackupProvider.GoogleDrive, fakeService.CurrentSnapshot.BackupProvider);
                Assert.Equal(AppBackupCadence.Weekly, fakeService.CurrentSnapshot.BackupCadence);

                settingsVm.SaveBackupDestinationSelection(
                    AppBackupProvider.InnvtOneFuture,
                    null,
                    AppBackupCadence.Daily);
                Assert.Equal(AppBackupProvider.GoogleDrive, fakeService.CurrentSnapshot.BackupProvider);
                Assert.Contains("coming soon", settingsVm.BackupStatus, StringComparison.OrdinalIgnoreCase);

                settingsVm.OpenWhatsNewCommand.Execute(null);
                Assert.True(mainVm.IsWhatsNewVisible);
                mainVm.DismissWhatsNewCommand.Execute(null);

                settingsVm.OpenTermsAgreementCommand.Execute(null);
                Assert.True(mainVm.IsTermsModalVisible);
                mainVm.DismissTermsModalCommand.Execute(null);
                Assert.False(mainVm.IsTermsModalVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static OnboardingViewModel CreateOnboardingViewModel(
        IAppStartupCoordinator startup,
        INavigationService navigation,
        IOnboardingExperienceService onboardingExperience,
        IAppOverlayCoordinator overlayCoordinator,
        IUserFileService? userFiles = null)
    {
        var lockState = new AppLockState(TimeProvider.System);
        return new OnboardingViewModel(
            startup,
            navigation,
            RecordingServiceProxy.Create<IThemeService>((_, _) => null),
            new StubLocalizationService(),
            RecordingServiceProxy.Create<IFontScaleService>((_, _) => null),
            lockState,
            new NullAppReadinessReporter(),
            NullLogger<OnboardingViewModel>.Instance,
            onboardingExperience: onboardingExperience,
            overlayCoordinator: overlayCoordinator,
            userFileService: userFiles);
    }

    private static (ServiceProvider Provider, DashboardViewModel Dashboard) CreateMinimalDashboard(INavigationService navigation)
    {
        var services = new ServiceCollection();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(false);
        lockState.Unlock();
        services.AddSingleton<IAppLockState>(lockState);
        services.AddSingleton<IPrivacyPresentationState>(new PrivacyPresentationState());
        services.AddSingleton<IHostTopLevelAccessor>(new HostTopLevelAccessor());
        services.AddSingleton<INativeAccessRationaleState>(new NativeAccessRationaleState(new StubLocalizationService()));
        services.AddSingleton<IAppReadinessReporter>(new NullAppReadinessReporter());
        services.AddSingleton<ILiteracyContentService>(new StubLiteracyService());
        services.AddSingleton<ILocalDataOperationCoordinator>(new StubDataCoordinator());
        services.AddSingleton<IAppLifecycleCoordinator>(RecordingServiceProxy.Create<IAppLifecycleCoordinator>((m, _) =>
            m.Name == "get_IsForeground" ? true : null));
        services.AddSingleton<IGatewayConnectionLifetime>(RecordingServiceProxy.Create<IGatewayConnectionLifetime>((_, _) => null));
        services.AddSingleton<IThemeService>(RecordingServiceProxy.Create<IThemeService>((m, _) =>
            m.Name == "get_CurrentTheme" ? AppTheme.Light : null));
        services.AddSingleton<ILocalizationService>(new StubLocalizationService());
        services.AddSingleton<IFontScaleService>(RecordingServiceProxy.Create<IFontScaleService>((m, _) => 1.0));
        services.AddSingleton(navigation);
        services.AddSingleton(RecordingServiceProxy.Create<IBiometricUnlockService>((_, _) => Task.FromResult(false)));
        services.AddSingleton(RecordingServiceProxy.Create<IUserFileService>((_, _) => null));
        services.AddSingleton(TimeProvider.System);
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<INavigationPreferenceService>((m, _) =>
            m.Name == nameof(INavigationPreferenceService.GetLayoutAsync)
                ? Task.FromResult(new NavigationLayoutDto([FeatureIds.Dashboard, FeatureIds.Accounts, FeatureIds.Plan, FeatureIds.Goals]))
                : Task.CompletedTask));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<IPhaseOneDashboardService>((_, _) =>
            Task.FromResult(new DashboardSummaryDto(
                Currency.INR, 1000m, 500m, 100m, 400m, 1, 0, 0, 0m, 0, 0m, [],
                new PhaseOneSetupStatusDto(true, true, 1, 0, 0, 0, 0, 0)))));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<ILocalAssistantService>((_, _) =>
            Task.FromResult(new LocalAssistantResultDto("Ready", FeatureIds.More, false, false, false))));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<IPhaseOneSetupService>((_, _) =>
            Task.FromResult(new PhaseOneSetupStatusDto(true, true, 1, 0, 0, 0, 0, 0))));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<IBackupService>((m, _) =>
            m.Name == nameof(IBackupService.GetDatabaseSizeAsync) ? Task.FromResult(4096L) : null));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) => null));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<IFontScalePreferenceService>((m, _) =>
            m.Name == nameof(IFontScalePreferenceService.GetScaleAsync) ? Task.FromResult(1.0) : null));
        services.AddKeyedSingleton(LocalDataServiceKeys.Ui, RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) => null));
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<DashboardViewModel>();

        var provider = services.BuildServiceProvider();
        return (provider, provider.GetRequiredService<DashboardViewModel>());
    }

    private static SettingsViewModel CreateMinimalSettingsViewModel(
        INavigationService navigation,
        IOnboardingExperienceService onboardingExperience,
        IAppOverlayCoordinator overlayCoordinator)
    {
        return new SettingsViewModel(
            RecordingServiceProxy.Create<IThemeService>((m, _) =>
                m.Name == "get_CurrentTheme" ? AppTheme.Light : null),
            RecordingServiceProxy.Create<IPhaseOneSetupService>((_, _) => null),
            RecordingServiceProxy.Create<IBackupService>((_, _) => null),
            RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) => null),
            RecordingServiceProxy.Create<IUserFileService>((_, _) => null),
            RecordingServiceProxy.Create<IBiometricUnlockService>((_, _) => Task.FromResult(false)),
            new StubLocalizationService(),
            RecordingServiceProxy.Create<IFontScalePreferenceService>((m, _) =>
                m.Name == nameof(IFontScalePreferenceService.GetScaleAsync) ? Task.FromResult(1.0) : null),
            RecordingServiceProxy.Create<IFontScaleService>((m, _) => 1.0),
            RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) => null),
            navigation,
            TimeProvider.System,
            new AppLockState(TimeProvider.System),
            onboardingExperience: onboardingExperience,
            overlayCoordinator: overlayCoordinator);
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

    private sealed class FakeOnboardingExperienceService : IOnboardingExperienceService
    {
        public AppStartupRoute Route { get; set; }
        public int MarkWhatsNewSeenCalls { get; private set; }
        public AppOnboardingCompletionRequest? LastCompletion { get; private set; }
        public AppOnboardingSnapshot CurrentSnapshot { get; private set; }

        public FakeOnboardingExperienceService(AppStartupRoute initialRoute)
        {
            Route = initialRoute;
            IReadOnlyList<AppBackupDestinationOption> locations =
            [
                new(AppBackupProvider.LocalOnly, "This Device Only", "Local encrypted KNKPBAK2 vault", "/tmp/local", true),
                new(AppBackupProvider.AppleICloudDrive, "Apple iCloud Drive", "iCloud container", "/tmp/icloud", true),
                new(AppBackupProvider.GoogleDrive, "Google Drive", "Google Drive sync folder", "/tmp/gdrive", true),
                new(AppBackupProvider.OneDrive, "Microsoft OneDrive", "OneDrive sync folder", "/tmp/onedrive", true),
                new(AppBackupProvider.CustomFolder, "Custom Folder", "Choose any folder", null, true),
                new(AppBackupProvider.InnvtOneFuture, "Innvt One Cloud Sync", "Coming Soon — Paid Subscription", null, false, IsComingSoon: true),
            ];
            CurrentSnapshot = new AppOnboardingSnapshot(
                initialRoute != AppStartupRoute.FirstTimeOnboarding,
                initialRoute == AppStartupRoute.WorkspaceReady ? "0.2.2" : "0.2.1",
                initialRoute != AppStartupRoute.FirstTimeOnboarding ? "2026-12-30" : null,
                DateTimeOffset.UtcNow,
                AppBackupProvider.LocalOnly,
                null,
                "/tmp/local",
                AppBackupCadence.Daily,
                locations);
        }

        public string CurrentAppVersion => "0.2.2";
        public string CurrentTermsVersion => "2026-12-30";
        public string StateDirectory => "/tmp/state";

        public AppStartupRoute EvaluateStartupRoute(bool hasWhatsNewContent) => Route;
        public AppOnboardingSnapshot GetSnapshot() => CurrentSnapshot;
        public IReadOnlyList<AppBackupDestinationOption> DetectBackupLocations() => CurrentSnapshot.DetectedLocations;
        public string ResolveBackupDirectory(AppBackupProvider provider, string? customFolderPath = null)
            => customFolderPath ?? "/tmp/local";

        public AppOnboardingSnapshot CompleteOnboarding(AppOnboardingCompletionRequest request)
        {
            if (request.BackupProvider == AppBackupProvider.InnvtOneFuture)
                throw new ArgumentException("Innvt One Cloud Sync is coming soon.", nameof(request));
            LastCompletion = request;
            Route = AppStartupRoute.WorkspaceReady;
            CurrentSnapshot = CurrentSnapshot with
            {
                HasCompletedOnboarding = true,
                LastSeenAppVersion = CurrentAppVersion,
                AcceptedTermsVersion = CurrentTermsVersion,
                BackupProvider = request.BackupProvider,
                BackupCustomPath = request.CustomFolderPath,
                BackupCadence = request.BackupCadence,
            };
            return CurrentSnapshot;
        }

        public AppOnboardingSnapshot MarkWhatsNewSeen()
        {
            MarkWhatsNewSeenCalls++;
            Route = AppStartupRoute.WorkspaceReady;
            CurrentSnapshot = CurrentSnapshot with { LastSeenAppVersion = CurrentAppVersion };
            return CurrentSnapshot;
        }

        public AppOnboardingSnapshot UpdateBackupPreference(
            AppBackupProvider provider,
            string? customFolderPath,
            AppBackupCadence cadence)
        {
            if (provider == AppBackupProvider.InnvtOneFuture)
                throw new ArgumentException("Innvt One Cloud Sync is coming soon.", nameof(provider));
            CurrentSnapshot = CurrentSnapshot with
            {
                BackupProvider = provider,
                BackupCustomPath = provider == AppBackupProvider.CustomFolder ? customFolderPath : null,
                BackupCadence = cadence,
            };
            return CurrentSnapshot;
        }

        public string? WriteEncryptedBackupSidecarManifest(
            string directoryPath,
            AppBackupProvider provider,
            AppBackupCadence cadence) => null;

        public AppOnboardingSnapshot ResetForFreshStart()
        {
            CurrentSnapshot = CurrentSnapshot with
            {
                HasCompletedOnboarding = false,
                LastSeenAppVersion = null,
                AcceptedTermsVersion = null,
            };
            Route = AppStartupRoute.FirstTimeOnboarding;
            return CurrentSnapshot;
        }
    }

    private sealed class StubStartupCoordinator(AppStartupResult result) : IAppStartupCoordinator
    {
        public Task<AppStartupResult> InitializeAsync(CancellationToken ct = default) => Task.FromResult(result);
        public Task RunDeferredWorkAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TestNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView { get; private set; }
        public Type? ClearedTo { get; private set; }
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged;
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => ClearedTo = typeof(TViewModel);

        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
            => ClearedTo = typeof(TViewModel);

        public void NavigateTo(ViewModelBase viewModel)
            => RaiseCurrentView(viewModel);

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => ClearedTo = typeof(TViewModel);

        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void RaiseCurrentView(ViewModelBase vm)
        {
            CurrentView = vm;
            CurrentViewChanged?.Invoke(vm);
        }
    }

    private sealed class FolderPickerStub(string folderPath) : IUserFileService
    {
        public Task<IUserFile?> SaveFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
            => Task.FromResult<IUserFile?>(null);

        public Task<IUserFile?> OpenFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
            => Task.FromResult<IUserFile?>(null);

        public Task<string?> PickFolderAsync(string title, UserFilePurpose purpose = UserFilePurpose.Unspecified, CancellationToken ct = default)
            => Task.FromResult<string?>(folderPath);
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }

    private sealed class StubLiteracyService : ILiteracyContentService
    {
        public string GetInlineGuidance(string key) => "Local guidance.";
    }

    private sealed class StubDataCoordinator : ILocalDataOperationCoordinator
    {
        public long Generation => 1;
        public void InvalidateLifecycle() { }
        public ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IAsyncDisposable>(new NoopDisposable());

        private sealed class NoopDisposable : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
