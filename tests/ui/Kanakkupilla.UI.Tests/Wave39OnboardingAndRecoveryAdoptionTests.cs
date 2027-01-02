// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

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
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Features.Onboarding;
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
public sealed class Wave39OnboardingAndRecoveryAdoptionTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public void Wave39_PrunedOnboardingAndWhatsNewCopy_HasZeroCognitiveLoadAndNoDeveloperJargon()
    {
        static int WordCount(string text)
            => text.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Length;

        Assert.InRange(WordCount(KanakkupillaOnboardingContent.Headline), 2, 8);
        Assert.InRange(WordCount(KanakkupillaOnboardingContent.Subtitle), 2, 10);
        Assert.InRange(WordCount(KanakkupillaOnboardingContent.TermsSummary), 2, 10);
        Assert.InRange(WordCount(KanakkupillaOnboardingContent.WhatsNewHeadline), 2, 8);

        foreach (var card in KanakkupillaOnboardingContent.StoryItems)
        {
            Assert.InRange(WordCount(card.Title), 1, 4);
            Assert.InRange(WordCount(card.Subtitle), 2, 8);
            Assert.DoesNotContain("SQLCipher", card.Subtitle, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("KNKPBAK", card.Subtitle, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Keychain", card.Subtitle, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var term in KanakkupillaOnboardingContent.TermsHighlightItems)
        {
            Assert.InRange(WordCount(term.Title), 1, 4);
            Assert.InRange(WordCount(term.Summary), 2, 8);
            Assert.DoesNotContain("SQLCipher", term.Summary, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var item in KanakkupillaOnboardingContent.WhatsNewHighlights)
        {
            Assert.InRange(WordCount(item.Headline), 1, 4);
            Assert.InRange(WordCount(item.UserBenefit), 2, 8);
            Assert.DoesNotContain("KNKPBAK", item.UserBenefit, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("https://kanakkupilla.in/privacy", KanakkupillaOnboardingContent.LegalTermsUrl);
    }

    [Fact]
    public async Task Wave39_OnboardingView_VisualWelcomeRings_Medallions_And_LiveMotionAndSolidAdaptation()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave39OnboardingAndRecoveryAdoptionTests));
        await session.Dispatch(async () =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            var service = CreateStubOnboarding(AppStartupRoute.FirstTimeOnboarding);
            var overlay = new AppOverlayCoordinator(service);
            var vm = CreateOnboardingVm(service, overlay);
            var view = new OnboardingView { DataContext = vm };
            view.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });

            var window = new Window { Width = 1280, Height = 800, Content = view };
            try
            {
                await vm.OnNavigatedToAsync();
                window.Show();
                Settle(window);

                var flowHost = Assert.Single(view.GetVisualDescendants().OfType<InnvtOnboardingFlowHost>());
                Assert.False(flowHost.IsFinishButtonSecondary);
                Assert.Null(flowHost.ProductQuickStartContent);

                var centerpiece = FindVisualByName<Grid>(flowHost, "PART_HeroCenterpiece");
                var outerHalo = FindVisualByName<Border>(flowHost, "PART_HeroHaloOuter");
                var innerHalo = FindVisualByName<Border>(flowHost, "PART_HeroHaloInner");
                Assert.True(centerpiece.Bounds.Width >= 88d);
                Assert.True(outerHalo.Bounds.Width >= 88d);
                Assert.True(innerHalo.Bounds.Width >= 72d);

                for (var i = 0; i < 3; i++)
                {
                    var badge = FindVisualByName<Border>(flowHost, $"PART_StoryCardIcon_{i}");
                    Assert.True(badge.Bounds.Width >= 40d, $"Expected 40px+ story medallion for index {i}, got {badge.Bounds.Width:F1}");
                }

                // Toggling IsReducedMotion & IsSolid via SolidSurfaceAdaptation propagates cleanly post-Show.
                var toggle = FindVisualByName<ToggleButton>(flowHost, "PART_AgreementToggle");
                var initialTheme = toggle.Theme;
                SolidSurfaceAdaptation.SetIsReducedMotionEffective(window, true);
                SolidSurfaceAdaptation.SetIsSolidEffective(window, true);
                Settle(window);
                Assert.True(flowHost.IsReducedMotion);
                Assert.True(flowHost.IsSolid);
                Assert.Same(initialTheme, toggle.Theme);

                SolidSurfaceAdaptation.SetIsReducedMotionEffective(window, false);
                SolidSurfaceAdaptation.SetIsSolidEffective(window, false);
                Settle(window);
                Assert.False(flowHost.IsReducedMotion);
                Assert.False(flowHost.IsSolid);
                Assert.Same(initialTheme, toggle.Theme);

                // Step 2 renders single primary finish CTA, compact Innvt One pill, and single Back button.
                FindVisualByName<Button>(flowHost, "PART_AgreeAndContinueButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.Equal(InnvtOnboardingStep.Backup, flowHost.CurrentStep);
                Assert.True(FindVisualByName<Border>(flowHost, "PART_InnvtOneComingSoonCard").Bounds.Height <= 56d);
                var continueBtn = FindVisualByName<Button>(flowHost, "PART_BackupContinueButton");
                var backBtn = FindVisualByName<Button>(flowHost, "PART_BackupBackButton");
                Assert.Contains("primary", continueBtn.Classes);
                Assert.DoesNotContain("primary", backBtn.Classes);
            }
            finally
            {
                window.Close();
            }
#else
            await Task.CompletedTask;
#endif
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(LocalStartupRefusalReason.DatabaseKeyUnavailable, false, "VAULT_KEY_MISSING")]
    [InlineData(LocalStartupRefusalReason.DatabaseKeyUnavailable, true, "MIGRATION_LEGACY_READY")]
    [InlineData(LocalStartupRefusalReason.DowngradeRequired, false, "APP_UPDATE_REQUIRED")]
    [InlineData(LocalStartupRefusalReason.MigrationFailedRestored, false, "MIGRATION_LOCKED")]
    public async Task Wave39_StartupRecovery_PassesNonSecretDiagnosticCode_And_WidenedQuitButton(
        LocalStartupRefusalReason reason,
        bool canMigrateLegacy,
        string expectedDiagnosticCode)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave39OnboardingAndRecoveryAdoptionTests));
        await session.Dispatch(() =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: canMigrateLegacy,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Moved")),
                RelaunchApplication: () => { },
                QuitApplication: () => { },
                CanRestoreFromBackup: true,
                BackupSummaryPreview: "Verified snapshot (v0.2.2)",
                RestoreFromBackupAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Restored")),
                RetryAsync: reason == LocalStartupRefusalReason.DowngradeRequired
                    ? null
                    : () => Task.FromResult(new StartupRecoveryOutcome(true, "Retried")));

            var view = new LocalStartupRefusalView(expectedRefusal: true, reason: reason, recoveryHandlers: handlers);
            var window = new Window { Width = 1024, Height = 768, Content = view };
            try
            {
                window.Show();
                Settle(window);

                var host = Assert.Single(view.GetVisualDescendants().OfType<InnvtStartupRecoveryHost>());
                Assert.Equal(expectedDiagnosticCode, host.DiagnosticCode);

                var quitButton = FindVisualByName<Button>(host, "PART_QuitButton");
                Assert.True(quitButton.Bounds.Width >= 96d, $"Expected widened Quit >= 96px, got {quitButton.Bounds.Width:F1}");
                Assert.True(quitButton.Bounds.Height >= 40d, $"Expected Quit height >= 40px, got {quitButton.Bounds.Height:F1}");
                Assert.Contains("secondary", quitButton.Classes);

                var techToggle = FindVisualByName<ToggleButton>(host, "PART_TechnicalDetailsToggle");
                techToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                var codeTag = FindVisualByName<StatusTag>(host, "PART_DiagnosticCodeTag");
                Assert.True(codeTag.IsVisible);
                Assert.Equal(expectedDiagnosticCode, codeTag.Text);
            }
            finally
            {
                window.Close();
            }
#endif
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Wave39_WhatsNewOverlay_UsesFrostedMedallions_And_PropagatesAdaptation()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave39OnboardingAndRecoveryAdoptionTests));
        await session.Dispatch(() =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            var service = CreateStubOnboarding(AppStartupRoute.WhatsNewUpdate);
            var overlay = new AppOverlayCoordinator(service);
            var nav = RecordingServiceProxy.Create<INavigationService>((m, _) =>
                m.Name == "get_CanGoBack" || m.Name == "get_CanHandleBackRequest" ? false : null);
            var mainVm = new MainViewModel(nav, overlayCoordinator: overlay);
            overlay.ShowWhatsNew();
            Assert.True(mainVm.IsWhatsNewVisible);

            var lifecycle = RecordingServiceProxy.Create<IAppLifecycleCoordinator>((m, _) =>
                m.Name == "get_IsForeground" ? true : null);
            var rationale = RecordingServiceProxy.Create<INativeAccessRationaleState>((m, _) =>
                m.Name == "get_IsVisible" ? false : null);
            var sc = new ServiceCollection();
            sc.AddSingleton(lifecycle);
            sc.AddSingleton(nav);
            sc.AddSingleton(rationale);
            sc.AddSingleton<IHostTopLevelAccessor>(new HostTopLevelAccessor());
            using var provider = sc.BuildServiceProvider();

            var mainView = new MainView(provider);
            mainView.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            mainView.SetOwnedDataContext(mainVm);
            var window = new Window { Width = 1100, Height = 760, Content = mainView };
            try
            {
                window.Show();
                Settle(window);

                var dialog = Assert.Single(mainView.GetVisualDescendants().OfType<InnvtWhatsNewDialog>());
                for (var i = 0; i < 3; i++)
                {
                    var badge = FindVisualByName<Border>(dialog, $"PART_HighlightIcon_{i}");
                    Assert.True(badge.Bounds.Width >= 44d, $"Expected 44px+ What's New medallion {i}, got {badge.Bounds.Width:F1}");
                }

                SolidSurfaceAdaptation.SetIsSolidEffective(window, true);
                SolidSurfaceAdaptation.SetIsReducedMotionEffective(window, true);
                Settle(window);
                Assert.True(dialog.IsSolid);
                Assert.True(dialog.IsReducedMotion);
            }
            finally
            {
                window.Close();
            }
#endif
        }, CancellationToken.None);
    }

    private static OnboardingViewModel CreateOnboardingVm(
        IOnboardingExperienceService onboarding,
        IAppOverlayCoordinator overlay)
    {
        var startupResult = new AppStartupResult(
            ThemePreference.Light,
            "en",
            1.0,
            new SecuritySettingsDto(false, false, false),
            NeedsSetup: true);

        return new OnboardingViewModel(
            RecordingServiceProxy.Create<IAppStartupCoordinator>((m, _) =>
                m.Name == nameof(IAppStartupCoordinator.InitializeAsync)
                    ? Task.FromResult(startupResult)
                    : Task.CompletedTask),
            RecordingServiceProxy.Create<INavigationService>((m, _) =>
                m.Name == "get_CanGoBack" || m.Name == "get_CanHandleBackRequest" ? false : null),
            RecordingServiceProxy.Create<IThemeService>((_, _) => null),
            RecordingServiceProxy.Create<ILocalizationService>((m, args) =>
                m.Name == nameof(ILocalizationService.GetString) && args?.Length > 1
                    ? args[1]
                    : AppLanguage.English),
            RecordingServiceProxy.Create<IFontScaleService>((_, _) => null),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            NullLogger<OnboardingViewModel>.Instance,
            onboardingExperience: onboarding,
            overlayCoordinator: overlay);
    }

    private static IOnboardingExperienceService CreateStubOnboarding(AppStartupRoute route)
    {
        IReadOnlyList<AppBackupDestinationOption> locations =
        [
            new(AppBackupProvider.LocalOnly, "On This Device", "Private folder", "/tmp/kp-local", true),
            new(AppBackupProvider.GoogleDrive, "Google Drive", "Sync folder", "/tmp/kp-gdrive", true),
            new(AppBackupProvider.CustomFolder, "Choose Folder", "Any location", null, true),
            new(AppBackupProvider.InnvtOneFuture, "Innvt One", "Coming soon", null, false, IsComingSoon: true),
        ];

        var snapshot = new AppOnboardingSnapshot(
            route != AppStartupRoute.FirstTimeOnboarding,
            "0.2.2",
            "2026-12-30",
            DateTimeOffset.UtcNow,
            AppBackupProvider.LocalOnly,
            null,
            "/tmp/kp-local",
            AppBackupCadence.Daily,
            locations);

        return RecordingServiceProxy.Create<IOnboardingExperienceService>((m, _) => m.Name switch
        {
            "get_CurrentAppVersion" => "0.2.2",
            "get_CurrentTermsVersion" => "2026-12-30",
            "get_StateDirectory" => "/tmp/kp-state",
            nameof(IOnboardingExperienceService.EvaluateStartupRoute) => route,
            nameof(IOnboardingExperienceService.GetSnapshot) => snapshot,
            nameof(IOnboardingExperienceService.DetectBackupLocations) => locations,
            nameof(IOnboardingExperienceService.ResolveBackupDirectory) => "/tmp/kp-local",
            _ => snapshot,
        });
    }

    private static T FindVisualByName<T>(Visual root, string name) where T : Visual
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => string.Equals(c.Name, name, StringComparison.Ordinal));

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
