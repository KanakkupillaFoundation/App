using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class DesktopIsolatedUiAcceptanceTests
{
    [Fact]
    public async Task WrongPinRejected_SavedPinUnlocks_LockNowHonorsCommittedPolicy_AndLockedBackCannotBypass()
    {
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(isLockRequired: true);

        var setup = new IsolatedPinSetupStub(savedPin: "1234");
        var lifecycleInvalidations = 0;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
        {
            if (method.Name == nameof(ILocalDataOperationCoordinator.InvalidateLifecycle))
            {
                lifecycleInvalidations++;
                return null;
            }
            if (method.Name == "get_Generation")
                return 1L;
            throw new NotSupportedException(method.Name);
        });
        var previewInvalidations = 0;
        var previews = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((method, _) =>
        {
            Assert.Equal(nameof(IStatementImportPreviewLifetime.Invalidate), method.Name);
            previewInvalidations++;
            return null;
        });

        var privacyPreferences = new RecordingPrivacyPreferences();
        var privacyState = new PrivacyPresentationState();
        var navPreferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
            method.Name == nameof(INavigationPreferenceService.GetLayoutAsync)
                ? Task.FromResult(new NavigationLayoutDto([FeatureIds.Dashboard, FeatureIds.Accounts, FeatureIds.Plan, FeatureIds.Goals]))
                : throw new NotSupportedException(method.Name));
        var themeService = RecordingServiceProxy.Create<IThemeService>((method, _) => method.Name switch
        {
            "get_CurrentTheme" => AppTheme.Light,
            "add_ThemeChanged" or "remove_ThemeChanged" => null,
            _ => throw new NotSupportedException(method.Name),
        });
        var fontScalePreferences = RecordingServiceProxy.Create<IFontScalePreferenceService>((method, _) =>
            method.Name == nameof(IFontScalePreferenceService.GetScaleAsync)
                ? Task.FromResult(IFontScalePreferenceService.DefaultScale)
                : throw new NotSupportedException(method.Name));
        var fontScaleService = RecordingServiceProxy.Create<IFontScaleService>((method, _) => method.Name switch
        {
            "get_CurrentScale" => 1.0,
            "get_UserScale" => 1.0,
            _ => throw new NotSupportedException(method.Name),
        });
        var backupService = RecordingServiceProxy.Create<IBackupService>((method, _) =>
            method.Name == nameof(IBackupService.GetDatabaseSizeAsync)
                ? Task.FromResult(4096L)
                : throw new NotSupportedException(method.Name));
        var exportService = RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) => throw new NotSupportedException());
        var userFiles = RecordingServiceProxy.Create<IUserFileService>((_, _) => throw new NotSupportedException());
        var resetService = RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) => throw new NotSupportedException());
        var biometrics = new UnavailableBiometricService();

        var services = new ServiceCollection();
        services.AddSingleton(lockState);
        services.AddSingleton<HomeViewModel>(new StubHomeViewModel());
        services.AddSingleton<INavigationService>(provider =>
            new NavigationService(provider, NullLogger<NavigationService>.Instance, lockState));
        services.AddSingleton(provider =>
            new DashboardViewModel(provider, navPreferences));
        services.AddSingleton(provider =>
            new LockViewModel(
                setup,
                biometrics,
                lockState,
                provider.GetRequiredService<INavigationService>(),
                new NullAppReadinessReporter(),
                localDataOperations: operations));

        await using var provider = services.BuildServiceProvider();
        var navigation = Assert.IsType<NavigationService>(provider.GetRequiredService<INavigationService>());
        var main = new MainViewModel(navigation, privacyState);
        var lockViewModel = provider.GetRequiredService<LockViewModel>();
        var settingsViewModel = new SettingsViewModel(
            themeService,
            setup,
            backupService,
            exportService,
            userFiles,
            biometrics,
            new TestLocalizationService(),
            fontScalePreferences,
            fontScaleService,
            resetService,
            navigation,
            TimeProvider.System,
            lockState,
            privacyPresentationPreferences: privacyPreferences,
            privacyPresentationState: privacyState,
            previewLifetime: previews,
            localDataOperations: operations);

        try
        {
            navigation.NavigateTo(lockViewModel);
            Assert.IsType<LockViewModel>(navigation.CurrentView);
            Assert.IsType<LockViewModel>(main.CurrentPage);

            // Wrong PIN 1111 must be rejected and keep lock active.
            lockViewModel.Pin = "1111";
            await lockViewModel.UnlockCommand.ExecuteAsync(null);
            Assert.False(lockState.IsUnlocked);
            Assert.Empty(lockViewModel.Pin);
            Assert.Equal("Incorrect PIN. Try again.", lockViewModel.StatusText);
            Assert.IsType<LockViewModel>(navigation.CurrentView);

            // Saved PIN 1234 must unlock and route to Dashboard.
            lockViewModel.Pin = "1234";
            await lockViewModel.UnlockCommand.ExecuteAsync(null);
            Assert.True(lockState.IsUnlocked);
            Assert.IsType<DashboardViewModel>(navigation.CurrentView);
            Assert.IsType<DashboardViewModel>(main.CurrentPage);

            // Push Settings and uncheck draft IsPinEnabled WITHOUT saving.
            navigation.NavigateTo(settingsViewModel);
            await settingsViewModel.OnNavigatedToAsync();
            Assert.IsType<SettingsViewModel>(navigation.CurrentView);
            settingsViewModel.IsPinEnabled = false;
            Assert.True(lockState.IsLockRequired);

            // LockNow honors committed policy, locks immediately, invalidates data/previews, and routes to Lock.
            settingsViewModel.LockNowCommand.Execute(null);
            Assert.False(lockState.IsUnlocked);
            Assert.Equal(1, lifecycleInvalidations);
            Assert.Equal(1, previewInvalidations);
            Assert.IsType<LockViewModel>(navigation.CurrentView);
            Assert.IsType<LockViewModel>(main.CurrentPage);

            // Back navigation while locked cannot pop or bypass LockViewModel.
            Assert.False(navigation.TryGoBack());
            Assert.False(lockState.IsUnlocked);
            Assert.IsType<LockViewModel>(navigation.CurrentView);
            Assert.IsType<LockViewModel>(main.CurrentPage);

            Assert.False(navigation.TryHandleBackRequest());
            Assert.False(lockState.IsUnlocked);
            Assert.IsType<LockViewModel>(navigation.CurrentView);

            main.GoBackCommand.Execute(null);
            Assert.False(lockState.IsUnlocked);
            Assert.IsType<LockViewModel>(main.CurrentPage);
        }
        finally
        {
            await navigation.RetireAsync();
        }
    }

    [Fact]
    public async Task PrivacyMasking_SettingsToggle_MasksAndRestoresMonetaryDisplaysWithoutMutatingStoredAmounts()
    {
        var preferences = new RecordingPrivacyPreferences();
        var state = new PrivacyPresentationState();
        var viewModel = new SettingsViewModel(
            themeService: null!,
            setupService: null!,
            backupService: null!,
            personalDataExportService: null!,
            userFileService: null!,
            biometricUnlockService: null!,
            localizationService: null!,
            fontScalePreferences: null!,
            fontScaleService: null!,
            preferenceResetService: null!,
            navigationService: null!,
            timeProvider: TimeProvider.System,
            lockState: null!,
            privacyPresentationPreferences: preferences,
            privacyPresentationState: state);

        var control = new SensitiveTextBlock { SensitiveText = "INR 750.00" };
        Assert.Equal("INR 750.00", control.Text);

        await viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);
        PrivacyPresentation.SetAreAmountsHidden(control, state.AreAmountsHidden);
        Assert.True(preferences.AreAmountsHidden);
        Assert.True(state.AreAmountsHidden);
        Assert.Equal("Amount hidden", control.Text);
        Assert.Equal("INR 750.00", control.SensitiveText);

        await viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);
        PrivacyPresentation.SetAreAmountsHidden(control, state.AreAmountsHidden);
        Assert.False(preferences.AreAmountsHidden);
        Assert.False(state.AreAmountsHidden);
        Assert.Equal("INR 750.00", control.Text);
    }

    private sealed class IsolatedPinSetupStub(string savedPin) : SetupServiceStub
    {
        public override Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default)
            => Task.FromResult(new SecuritySettingsDto(IsPinEnabled: true, IsBiometricEnabled: false, HasPin: true));

        public override Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default)
            => Task.FromResult(new AppStartupPreferencesDto(
                ThemePreference.Light,
                "en",
                new SecuritySettingsDto(IsPinEnabled: true, IsBiometricEnabled: false, HasPin: true)));

        public override Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default)
            => Task.FromResult(false);

        public override Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
            => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 0, 1, 0, 0, 0, 0, SetupState.Completed));

        public override Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default)
        {
            var ok = string.Equals(pin, savedPin, StringComparison.Ordinal);
            return Task.FromResult(new PinVerificationResultDto(
                Succeeded: ok,
                IsLockedOut: false,
                RetryAfterSeconds: 0,
                FailedAttempts: ok ? 0 : 1));
        }
    }

    private sealed class StubHomeViewModel() : HomeViewModel(null!, null!, null!, null!, null!)
    {
        public override Task OnNavigatedToAsync() => Task.CompletedTask;
        public override Task OnNavigatedFromAsync() => Task.CompletedTask;
    }

    private sealed class UnavailableBiometricService : IBiometricUnlockService
    {
        public bool IsAvailable => false;
        public Task<bool> AuthenticateAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class RecordingPrivacyPreferences : IPrivacyPresentationPreferenceService
    {
        public bool AreAmountsHidden { get; private set; }

        public Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default)
            => Task.FromResult(AreAmountsHidden);

        public Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default)
        {
            AreAmountsHidden = hidden;
            return Task.CompletedTask;
        }
    }

    private sealed class TestLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
