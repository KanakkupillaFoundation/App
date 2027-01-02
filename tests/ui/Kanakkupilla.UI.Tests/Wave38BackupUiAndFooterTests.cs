// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.Logging.Abstractions;
#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
#endif

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave38BackupUiAndFooterTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task Wave38_PillarA_OnboardingSplitFooter_HasCrispBackButton_InLightAndDark()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave38BackupUiAndFooterTests));
        await session.Dispatch(async () =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                var onboarding = new StubOnboardingExperienceService(AppStartupRoute.FirstTimeOnboarding);
                var overlay = new AppOverlayCoordinator(onboarding);
                var nav = new LocalNavService();
                var startup = new StubStartup(new AppStartupResult(
                    ThemePreference.Light,
                    "en",
                    1.0,
                    new SecuritySettingsDto(false, false, false),
                    NeedsSetup: true));
                var vm = CreateOnboardingVm(startup, nav, onboarding, overlay);
                var view = new OnboardingView { DataContext = vm };
                view.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
                {
                    Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
                });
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

                    var host = Assert.Single(view.GetVisualDescendants().OfType<InnvtOnboardingFlowHost>());
                    host.IsReducedMotion = true;
                    Settle(window);

                    FindByName<Button>(host, "PART_AgreeAndContinueButton")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                    Assert.Equal(InnvtOnboardingStep.Backup, host.CurrentStep);

                    var backBtn = FindByName<Button>(host, "PART_BackupBackButton");
                    var backIcon = FindByName<IconView>(backBtn, "PART_BackupBackButton_Icon");
                    var setupLaterBtn = FindByName<Button>(host, "PART_SetupLaterButton");
                    var continueBtn = FindByName<Button>(host, "PART_BackupContinueButton");

                    Assert.Equal("chevron-left", backIcon.IconId);
                    Assert.True(backBtn.Bounds.Width >= 96d, $"Expected >=96w back button, found {backBtn.Bounds.Width:F1}");
                    Assert.True(backBtn.Bounds.Height >= 40d, $"Expected >=40h back button, found {backBtn.Bounds.Height:F1}");
                    Assert.True(backBtn.Bounds.Width >= backBtn.Bounds.Height * 1.4d);

                    var backX = backBtn.TranslatePoint(new Point(0, 0), host)!.Value.X;
                    var laterX = setupLaterBtn.TranslatePoint(new Point(0, 0), host)!.Value.X;
                    var continueX = continueBtn.TranslatePoint(new Point(0, 0), host)!.Value.X;
                    Assert.True(backX < laterX && laterX < continueX);

                    // Verify Step 3 QuickStart split Back footer parity when content is provided
                    host.ProductQuickStartContent = new TextBlock { Text = "Quick Start" };
                    continueBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                    Assert.Equal(InnvtOnboardingStep.ProductQuickStart, host.CurrentStep);

                    var quickBackBtn = FindByName<Button>(host, "PART_QuickStartBackButton");
                    var quickBackIcon = FindByName<IconView>(quickBackBtn, "PART_QuickStartBackButton_Icon");
                    var quickFinishBtn = FindByName<Button>(host, "PART_FinishButton");
                    Assert.Equal("chevron-left", quickBackIcon.IconId);
                    Assert.True(quickBackBtn.Bounds.Width >= 96d);
                    Assert.True(quickBackBtn.Bounds.Height >= 40d);
                    Assert.True(quickBackBtn.TranslatePoint(new Point(0, 0), host)!.Value.X <
                        quickFinishBtn.TranslatePoint(new Point(0, 0), host)!.Value.X);
                }
                finally
                {
                    window.Close();
                }
            }
#else
            await Task.CompletedTask;
#endif
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Wave38_PillarB_SettingsBackupDestinationView_SupportsBackupNow_ConflictResolution_Cancel_And_SolidReducedMotion()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave38BackupUiAndFooterTests));
        await session.Dispatch(async () =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            var onboarding = new StubOnboardingExperienceService(AppStartupRoute.WorkspaceReady);
            var overlay = new AppOverlayCoordinator(onboarding);
            var nav = new LocalNavService();
            var pickedCustomFolder = Path.Combine(Path.GetTempPath(), "kp-ui-picked-" + Guid.NewGuid().ToString("N")[..6]);
            var folderPicker = new FolderPickerMock(pickedCustomFolder);
            var migration = new StubBackupMigrationService(onboarding);

            var vm = CreateSettingsVm(nav, onboarding, overlay, folderPicker, migration);
            var settingsView = new SettingsView { DataContext = vm };
            settingsView.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });

            var window = new Window
            {
                Width = 1040,
                Height = 860,
                RequestedThemeVariant = ThemeVariant.Light,
                Content = settingsView,
            };

            try
            {
                await vm.OnNavigatedToAsync();
                window.Show();
                Settle(window);

                var host = Assert.IsType<InnvtBackupDestinationSettingsView>(
                    settingsView.FindControl<ContentControl>("SettingsBackupPreferenceHost")!.Content);

                // SolidSurfaceAdaptation propagation
                SolidSurfaceAdaptation.SetIsSolidEffective(window, true);
                Settle(window);
                Assert.True(host.IsSolid);
                Assert.True(host.MigrationSheet.IsSolid);
                SolidSurfaceAdaptation.SetIsSolidEffective(window, false);
                Settle(window);
                Assert.False(host.IsSolid);
                Assert.False(host.MigrationSheet.IsSolid);

                // Post-Show IsReducedMotion toggles cleanly in Light and Dark
                host.IsReducedMotion = false;
                Settle(window);
                window.RequestedThemeVariant = ThemeVariant.Dark;
                Settle(window);
                host.IsReducedMotion = true;
                Settle(window);

                // 1. Live "Back up now"
                var backupNowBtn = FindByName<Button>(host, "PART_BackupNowButton");
                backupNowBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => vm.LastBackupUtc is not null && host.StatusResult?.Status == InnvtBackupMigrationStatus.Succeeded, window);
                Assert.Equal(1, migration.BackupNowCalls);
                Assert.Equal(65536L, host.LastBackupSizeBytes);
                Assert.True(FindByName<Border>(host, "PART_MigrationStatusBanner").IsVisible);

                // 2. Open picker, browse Custom Folder, and trigger conflict prompt
                var changeBtn = FindByName<Button>(host, "PART_ChangeDestinationButton");
                changeBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.True(host.IsDestinationPickerOpen);

                FindByName<Button>(host, $"PART_SettingsTile_{InnvtBackupProvider.CustomFolder}")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                FindByName<Button>(host, "PART_SettingsBrowseFolderButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => host.PendingCustomFolderPath == pickedCustomFolder, window);

                migration.ReturnConflictOnPrompt = true;
                var applyBtn = host.GetVisualDescendants().OfType<Button>()
                    .First(b => string.Equals(b.Content?.ToString(), "Save & migrate", StringComparison.Ordinal));
                applyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => host.MigrationSheet.IsOpen && host.MigrationSheet.Mode == InnvtBackupMigrationSheetMode.ConflictResolution, window);

                // Cancel conflict leaves destination unchanged and closes sheet
                FindByName<Button>(host.MigrationSheet, "PART_ConflictCancelButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => !host.MigrationSheet.IsOpen, window);
                Assert.Equal(AppBackupProvider.LocalOnly, vm.PreferredBackupProvider);
                Assert.Equal(InnvtBackupMigrationStatus.Cancelled, host.StatusResult?.Status);

                // Re-trigger conflict and resolve with OverwriteTargetWithCurrent -> completes migration
                applyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => host.MigrationSheet.IsOpen && host.MigrationSheet.Mode == InnvtBackupMigrationSheetMode.ConflictResolution, window);

                FindByName<Button>(host.MigrationSheet, "PART_ConflictOverwriteButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => !host.MigrationSheet.IsOpen && vm.PreferredBackupProvider == AppBackupProvider.CustomFolder, window);

                Assert.Equal(InnvtBackupProvider.CustomFolder, host.ActiveProvider);
                Assert.Equal(InnvtBackupMigrationStatus.Succeeded, host.StatusResult?.Status);
                Assert.False(host.IsDestinationPickerOpen);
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

    private static OnboardingViewModel CreateOnboardingVm(
        IAppStartupCoordinator startup,
        INavigationService navigation,
        IOnboardingExperienceService onboarding,
        IAppOverlayCoordinator overlay)
    {
        return new OnboardingViewModel(
            startup,
            navigation,
            RecordingServiceProxy.Create<IThemeService>((_, _) => null),
            new StubLocService(),
            RecordingServiceProxy.Create<IFontScaleService>((_, _) => null),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(),
            NullLogger<OnboardingViewModel>.Instance,
            onboardingExperience: onboarding,
            overlayCoordinator: overlay);
    }

    private static SettingsViewModel CreateSettingsVm(
        INavigationService navigation,
        IOnboardingExperienceService onboarding,
        IAppOverlayCoordinator overlay,
        IUserFileService files,
        IBackupDestinationMigrationService migration)
    {
        return new SettingsViewModel(
            RecordingServiceProxy.Create<IThemeService>((m, _) =>
                m.Name == "get_CurrentTheme" ? AppTheme.Light : null),
            RecordingServiceProxy.Create<IPhaseOneSetupService>((_, _) => null),
            RecordingServiceProxy.Create<IBackupService>((m, _) =>
                m.Name == nameof(IBackupService.GetDatabaseSizeAsync) ? Task.FromResult(4096L) : null),
            RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) => null),
            files,
            RecordingServiceProxy.Create<IBiometricUnlockService>((_, _) => Task.FromResult(false)),
            new StubLocService(),
            RecordingServiceProxy.Create<IFontScalePreferenceService>((m, _) =>
                m.Name == nameof(IFontScalePreferenceService.GetScaleAsync) ? Task.FromResult(1.0) : null),
            RecordingServiceProxy.Create<IFontScaleService>((m, _) => 1.0),
            RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) => null),
            navigation,
            TimeProvider.System,
            new AppLockState(TimeProvider.System),
            onboardingExperience: onboarding,
            overlayCoordinator: overlay,
            backupMigrationService: migration);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, Window window)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
            Settle(window);
        }

        Assert.True(predicate(), "Timed out waiting for headless UI condition.");
    }

    private static T FindByName<T>(Visual root, string name) where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), control => control.Name == name);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private sealed class StubBackupMigrationService(StubOnboardingExperienceService onboarding) : IBackupDestinationMigrationService
    {
        public bool ReturnConflictOnPrompt { get; set; }
        public int BackupNowCalls { get; private set; }
        private DateTimeOffset? _lastUtc;
        private long? _lastSize;

        public async Task<AppBackupSwitchOutcome> SwitchBackupDestinationAsync(
            AppBackupSwitchRequest request,
            IProgress<AppBackupMigrationProgress>? progress = null,
            CancellationToken ct = default)
        {
            progress?.Report(new AppBackupMigrationProgress(AppBackupMigrationStage.ProbingTarget, 20d, "Checking folder…"));
            await Task.Delay(10, ct);

            if (request.ConflictResolution == AppBackupTargetConflictResolution.Cancel)
            {
                var snap = onboarding.GetSnapshot();
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.Cancelled,
                    "Backup destination switch cancelled.",
                    snap.BackupProvider,
                    snap.ResolvedBackupDirectory,
                    snap.BackupCadence,
                    RolledBackCleanly: true);
            }

            if (ReturnConflictOnPrompt && request.ConflictResolution == AppBackupTargetConflictResolution.Prompt)
            {
                var snap = onboarding.GetSnapshot();
                var targetDir = onboarding.ResolveBackupDirectory(request.TargetProvider, request.CustomFolderPath);
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.TargetBackupConflict,
                    "The selected folder already contains an encrypted backup.",
                    snap.BackupProvider,
                    snap.ResolvedBackupDirectory,
                    snap.BackupCadence,
                    Conflict: new AppBackupConflictSummary(
                        targetDir,
                        HasManifest: true,
                        IsVerifiedIntact: true,
                        KeyFingerprintMatches: true,
                        TotalSizeBytes: 65536L,
                        FileCount: 2,
                        SummaryText: "Encrypted backup v0.2.2 verified (64 KB)"));
            }

            progress?.Report(new AppBackupMigrationProgress(AppBackupMigrationStage.ExportingSnapshot, 65d, "Exporting SQLCipher snapshot…"));
            await Task.Delay(10, ct);

            var updated = onboarding.UpdateBackupPreference(request.TargetProvider, request.CustomFolderPath, request.Cadence);
            _lastUtc = DateTimeOffset.UtcNow;
            _lastSize = 65536L;
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Succeeded,
                "Encrypted backup switched and verified at the new destination.",
                updated.BackupProvider,
                updated.ResolvedBackupDirectory,
                updated.BackupCadence,
                LastBackupUtc: _lastUtc,
                LastBackupSizeBytes: _lastSize);
        }

        public Task<AppBackupSwitchOutcome> RunBackupNowAsync(CancellationToken ct = default)
        {
            BackupNowCalls++;
            _lastUtc = DateTimeOffset.UtcNow;
            _lastSize = 65536L;
            var snap = onboarding.GetSnapshot();
            return Task.FromResult(new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Succeeded,
                "Encrypted SQLCipher backup completed.",
                snap.BackupProvider,
                snap.ResolvedBackupDirectory,
                snap.BackupCadence,
                LastBackupUtc: _lastUtc,
                LastBackupSizeBytes: _lastSize));
        }

        public Task<AppBackupMetadataSummary> ReadCurrentBackupMetadataAsync(CancellationToken ct = default)
            => Task.FromResult(new AppBackupMetadataSummary(_lastUtc, _lastSize));

        public Task<int> RecoverInterruptedMigrationAsync(CancellationToken ct = default)
            => Task.FromResult(0);
    }

    private sealed class StubOnboardingExperienceService : IOnboardingExperienceService
    {
        public AppOnboardingSnapshot Snapshot { get; private set; }

        public StubOnboardingExperienceService(AppStartupRoute initialRoute)
        {
            IReadOnlyList<AppBackupDestinationOption> locations =
            [
                new(AppBackupProvider.LocalOnly, "This Device Only", "Local encrypted KNKPBAK2 vault", "/tmp/kp-local", true),
                new(AppBackupProvider.AppleICloudDrive, "Apple iCloud Drive", "iCloud container", "/tmp/kp-icloud", true),
                new(AppBackupProvider.GoogleDrive, "Google Drive", "Google Drive sync folder", "/tmp/kp-gdrive", true),
                new(AppBackupProvider.OneDrive, "Microsoft OneDrive", "OneDrive sync folder", "/tmp/kp-onedrive", true),
                new(AppBackupProvider.CustomFolder, "Custom Folder", "Choose any folder", null, true),
                new(AppBackupProvider.InnvtOneFuture, "Innvt One Cloud Sync", "Coming Soon — Paid Subscription", null, false, IsComingSoon: true),
            ];
            Snapshot = new AppOnboardingSnapshot(
                initialRoute != AppStartupRoute.FirstTimeOnboarding,
                "0.2.2",
                "2026-12-30",
                DateTimeOffset.UtcNow,
                AppBackupProvider.LocalOnly,
                null,
                "/tmp/kp-local",
                AppBackupCadence.Daily,
                locations);
        }

        public string CurrentAppVersion => "0.2.2";
        public string CurrentTermsVersion => "2026-12-30";
        public string StateDirectory => "/tmp/kp-state";
        public AppStartupRoute EvaluateStartupRoute(bool hasWhatsNewContent) => AppStartupRoute.WorkspaceReady;
        public AppOnboardingSnapshot GetSnapshot() => Snapshot;
        public IReadOnlyList<AppBackupDestinationOption> DetectBackupLocations() => Snapshot.DetectedLocations;

        public string ResolveBackupDirectory(AppBackupProvider provider, string? customFolderPath = null) => provider switch
        {
            AppBackupProvider.CustomFolder => Path.Combine(customFolderPath ?? "/tmp/kp-custom", "Kanakkupilla", "Backups"),
            _ => Snapshot.DetectedLocations.FirstOrDefault(l => l.Provider == provider)?.ResolvedDirectoryPath ?? "/tmp/kp-local",
        };

        public AppOnboardingSnapshot CompleteOnboarding(AppOnboardingCompletionRequest request)
        {
            Snapshot = Snapshot with
            {
                HasCompletedOnboarding = true,
                BackupProvider = request.BackupProvider,
                BackupCustomPath = request.CustomFolderPath,
                BackupCadence = request.BackupCadence,
            };
            return Snapshot;
        }

        public AppOnboardingSnapshot MarkWhatsNewSeen() => Snapshot;
        public AppOnboardingSnapshot ResetForFreshStart() => Snapshot;

        public AppOnboardingSnapshot UpdateBackupPreference(AppBackupProvider provider, string? customFolderPath, AppBackupCadence cadence)
        {
            Snapshot = Snapshot with
            {
                BackupProvider = provider,
                BackupCustomPath = customFolderPath,
                ResolvedBackupDirectory = ResolveBackupDirectory(provider, customFolderPath),
                BackupCadence = cadence,
            };
            return Snapshot;
        }

        public string? WriteEncryptedBackupSidecarManifest(string directoryPath, AppBackupProvider provider, AppBackupCadence cadence) => null;
    }

    private sealed class FolderPickerMock(string folderPath) : IUserFileService
    {
        public Task<IUserFile?> OpenFileAsync(UserFilePickerRequest request, CancellationToken ct = default) => Task.FromResult<IUserFile?>(null);
        public Task<IUserFile?> SaveFileAsync(UserFilePickerRequest request, CancellationToken ct = default) => Task.FromResult<IUserFile?>(null);
        public Task<string?> PickFolderAsync(string title, UserFilePurpose purpose = UserFilePurpose.Unspecified, CancellationToken ct = default) => Task.FromResult<string?>(folderPath);
    }

    private sealed class StubStartup(AppStartupResult result) : IAppStartupCoordinator
    {
        public Task<AppStartupResult> InitializeAsync(CancellationToken ct = default) => Task.FromResult(result);
        public Task RunDeferredWorkAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubLocService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }

    private sealed class LocalNavService : INavigationService
    {
        public ViewModelBase? CurrentView { get; private set; }
        public Type? ClearedTo { get; private set; }
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged;
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase => ClearedTo = typeof(TViewModel);
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase => ClearedTo = typeof(TViewModel);
        public void NavigateTo(ViewModelBase viewModel)
        {
            CurrentView = viewModel;
            CurrentViewChanged?.Invoke(viewModel);
        }

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase => ClearedTo = typeof(TViewModel);
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
    }
}
