using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Features.Onboarding;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Non-sensitive startup shell and persistent Wave 33 first-run onboarding orchestrator.
/// Evaluates the 3-state startup gate (FirstRun, WhatsNew, Ready) with zero welcome flashes.
/// </summary>
public partial class OnboardingViewModel : ViewModelBase
{
    private readonly IAppStartupCoordinator _startupCoordinator;
    private readonly INavigationService _navigationService;
    private readonly IThemeService _themeService;
    private readonly ILocalizationService _localizationService;
    private readonly IFontScaleService _fontScaleService;
    private readonly IAppLockState _lockState;
    private readonly IAppReadinessReporter _readinessReporter;
    private readonly ILogger<OnboardingViewModel> _logger;
    private readonly ILocalNotificationActivationRouter? _notificationActivationRouter;
    private readonly IPrivacyPresentationState? _privacyPresentationState;
    private readonly ILocalDataOperationCoordinator? _localDataOperations;
    private readonly ILiveExchangeRateSession? _liveExchangeRates;
    private readonly IAppWorkLifetime? _work;
    private readonly IOnboardingExperienceService? _onboardingExperience;
    private readonly IAppOverlayCoordinator? _overlayCoordinator;
    private readonly IUserFileService? _userFileService;
    private CancellationTokenSource? _startupCts;
    private AppStartupResult? _pendingStartupResult;

    public override string Title => "Welcome";

    [ObservableProperty]
    private TipCardModel? _currentTip;

    [ObservableProperty]
    private bool _isStarting;

    [ObservableProperty]
    private bool _isFirstRunOnboardingActive;

    [ObservableProperty]
    private bool _hasStartupError;

    [ObservableProperty]
    private string _startupErrorMessage = string.Empty;

    [ObservableProperty]
    private AppBackupProvider _selectedBackupProvider = AppBackupProvider.LocalOnly;

    [ObservableProperty]
    private AppBackupCadence _selectedBackupCadence = AppBackupCadence.Daily;

    [ObservableProperty]
    private string? _backupCustomPath;

    [ObservableProperty]
    private IReadOnlyList<AppBackupDestinationOption> _detectedBackupLocations = [];

    public OnboardingViewModel(
        IAppStartupCoordinator startupCoordinator,
        INavigationService navigationService,
        IThemeService themeService,
        ILocalizationService localizationService,
        IFontScaleService fontScaleService,
        IAppLockState lockState,
        IAppReadinessReporter readinessReporter,
        ILogger<OnboardingViewModel> logger,
        ILocalNotificationActivationRouter? notificationActivationRouter = null,
        IPrivacyPresentationState? privacyPresentationState = null,
        ILocalDataOperationCoordinator? localDataOperations = null,
        ILiveExchangeRateSession? liveExchangeRates = null,
        IAppWorkLifetime? work = null,
        IOnboardingExperienceService? onboardingExperience = null,
        IAppOverlayCoordinator? overlayCoordinator = null,
        IUserFileService? userFileService = null)
    {
        _startupCoordinator = startupCoordinator;
        _navigationService = navigationService;
        _themeService = themeService;
        _localizationService = localizationService;
        _fontScaleService = fontScaleService;
        _lockState = lockState;
        _readinessReporter = readinessReporter;
        _logger = logger;
        _notificationActivationRouter = notificationActivationRouter;
        _privacyPresentationState = privacyPresentationState;
        _localDataOperations = localDataOperations;
        _liveExchangeRates = liveExchangeRates;
        _work = work;
        _onboardingExperience = onboardingExperience;
        _overlayCoordinator = overlayCoordinator;
        _userFileService = userFileService;
        CurrentTip = CreateFallbackTip();
        if (_onboardingExperience is not null)
            PopulateBackupOptionsFromService();
    }

    public override Task OnNavigatedToAsync() => StartAsync();

    [RelayCommand]
    private Task RetryAsync() => StartAsync();

    public override Task OnNavigatedFromAsync()
    {
        _startupCts?.Cancel();
        _startupCts?.Dispose();
        _startupCts = null;
        IsStarting = false;
        IsFirstRunOnboardingActive = false;
        return Task.CompletedTask;
    }

    public void CompleteFirstRunOnboarding(
        AppBackupProvider backupProvider,
        string? customFolderPath,
        AppBackupCadence backupCadence)
    {
        if (backupProvider == AppBackupProvider.InnvtOneFuture)
            throw new InvalidOperationException("Innvt One Cloud Sync is coming soon and cannot be selected.");

        if (_onboardingExperience is not null)
        {
            var snapshot = _onboardingExperience.CompleteOnboarding(new AppOnboardingCompletionRequest(
                backupProvider,
                customFolderPath,
                backupCadence,
                _onboardingExperience.CurrentTermsVersion));
            ApplySnapshot(snapshot);
        }

        IsFirstRunOnboardingActive = false;
        if (_pendingStartupResult is { } pending)
        {
            _pendingStartupResult = null;
            CompleteWorkspaceRouting(pending);
            return;
        }

        _ = StartAsync();
    }

    public async Task<string?> BrowseBackupFolderAsync(CancellationToken ct = default)
    {
        if (_userFileService is null)
            return null;

        return await _userFileService.PickFolderAsync(
            "Choose Encrypted Backup Folder",
            UserFilePurpose.BackupSave,
            ct);
    }

    private Task StartAsync()
        => _work is null ? StartCoreAsync(CancellationToken.None) : _work.RunAsync(StartCoreAsync);

    private async Task StartCoreAsync(CancellationToken stopping)
    {
        if (IsStarting)
            return;

        _startupCts?.Cancel();
        _startupCts?.Dispose();
        _startupCts = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var ct = _startupCts.Token;
        var generation = _localDataOperations?.Generation ?? 0;

        IsStarting = true;
        IsFirstRunOnboardingActive = false;
        _pendingStartupResult = null;
        HasStartupError = false;
        StartupErrorMessage = string.Empty;

        try
        {
            _readinessReporter.Mark("initialization-started");
            if (!IsCurrentStartup(ct)) return;
            var result = await _startupCoordinator.InitializeAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentStartup(ct)) return;
            if (_localDataOperations is not null && generation != _localDataOperations.Generation)
            {
                _lockState.Configure(true);
                if (!IsCurrentStartup(ct)) return;
                _lockState.Lock();
                if (!IsCurrentStartup(ct)) return;
                StartupErrorMessage = Res("Onboarding.StartupError",
                    "Your local data could not be prepared. Check available storage and try again.");
                HasStartupError = true;
                _readinessReporter.ReportReady("startup-error");
                return;
            }

            if (!ApplyPreferences(result, ct, generation)) return;

            var isLockRequired = result.SecuritySettings.IsPinEnabled;
            _lockState.Configure(isLockRequired);
            if (!IsCurrentStartup(ct, generation)) return;
            if (isLockRequired)
                _lockState.Lock();
            if (!IsCurrentStartup(ct, generation)) return;

            _liveExchangeRates?.MarkLocalDataReady();
            if (!IsCurrentStartup(ct, generation)) return;

            var startupRoute = _onboardingExperience?.EvaluateStartupRoute(hasWhatsNewContent: true)
                ?? AppStartupRoute.WorkspaceReady;

            if (startupRoute == AppStartupRoute.FirstTimeOnboarding && _onboardingExperience is not null)
            {
                _pendingStartupResult = result;
                PopulateBackupOptionsFromService();
                IsFirstRunOnboardingActive = true;
                _readinessReporter.Mark("onboarding-first-run");
                _readinessReporter.ReportReady("onboarding");
                return;
            }

            if (startupRoute == AppStartupRoute.WhatsNewUpdate)
                _overlayCoordinator?.QueueWhatsNewForVersion();

            CompleteWorkspaceRouting(result, ct, generation);
        }
        catch (OperationCanceledException)
        {
            // Navigation away or app shutdown intentionally cancels startup.
        }
        catch (Exception ex)
        {
            if (!IsCurrentStartup(ct, generation)) return;
            _lockState.Configure(true);
            if (!IsCurrentStartup(ct, generation)) return;
            _lockState.Lock();
            if (!IsCurrentStartup(ct, generation)) return;
            _logger.LogError(ex, "Local app startup failed");
            if (!IsCurrentStartup(ct, generation)) return;
            _readinessReporter.ReportFailure("local-startup", ex);
            if (!IsCurrentStartup(ct, generation)) return;
            StartupErrorMessage = Res(
                "Onboarding.StartupError",
                "Your local data could not be prepared. Check available storage and try again.");
            HasStartupError = true;
            _readinessReporter.ReportReady("startup-error");
        }
        finally
        {
            // A current owner still clears its own busy state after shutdown cancellation.
            // It must never overwrite a replacement startup's state.
            if (_startupCts is not null && _startupCts.Token == ct) IsStarting = false;
        }
    }

    private void CompleteWorkspaceRouting(AppStartupResult result, CancellationToken? ct = null, long? generation = null)
    {
        if (ct is { } token && generation is { } gen && !IsCurrentStartup(token, gen))
            return;

        var isLockRequired = result.SecuritySettings.IsPinEnabled;
        if (result.NeedsSetup && !isLockRequired)
        {
            _readinessReporter.Mark("routing-setup");
            if (ct is { } t1 && generation is { } g1 && !IsCurrentStartup(t1, g1)) return;
            _navigationService.NavigateAndClear<SetupWizardViewModel>();
        }
        else if (isLockRequired)
        {
            _readinessReporter.Mark("routing-lock");
            if (ct is { } t2 && generation is { } g2 && !IsCurrentStartup(t2, g2)) return;
            _navigationService.NavigateAndClear<LockViewModel>();
        }
        else
        {
            _readinessReporter.Mark("routing-dashboard");
            if (ct is { } t3 && generation is { } g3 && !IsCurrentStartup(t3, g3)) return;
            _navigationService.NavigateAndClear<DashboardViewModel>();
        }

        // The selected route intentionally retires this visit. Its pending
        // activation and deferred work still belong to that successful handoff.
        if (_work?.IsClosing != true)
        {
            if (!result.NeedsSetup) _notificationActivationRouter?.TryRoutePending();
            if (_work?.IsClosing != true) _ = RunDeferredWorkSafelyAsync();
        }
    }

    private void PopulateBackupOptionsFromService()
    {
        if (_onboardingExperience is null)
            return;

        ApplySnapshot(_onboardingExperience.GetSnapshot());
    }

    private void ApplySnapshot(AppOnboardingSnapshot snapshot)
    {
        DetectedBackupLocations = snapshot.DetectedLocations;
        SelectedBackupProvider = snapshot.BackupProvider;
        BackupCustomPath = snapshot.BackupCustomPath;
        SelectedBackupCadence = snapshot.BackupCadence;
    }

    private bool IsCurrentStartup(CancellationToken ct)
        => _work?.IsClosing != true && _startupCts is not null
            && _startupCts.Token == ct && !ct.IsCancellationRequested;

    private bool IsCurrentStartup(CancellationToken ct, long generation)
        => IsCurrentStartup(ct)
           && (_localDataOperations is null || _localDataOperations.Generation == generation);

    private bool ApplyPreferences(AppStartupResult result, CancellationToken ct, long generation)
    {
        if (!IsCurrentStartup(ct, generation)) return false;
        _themeService.SetTheme(result.ThemePreference switch
        {
            ThemePreference.Dark => AppTheme.Dark,
            ThemePreference.System => AppTheme.System,
            _ => AppTheme.Light,
        });
        if (!IsCurrentStartup(ct, generation)) return false;
        _localizationService.SetLanguage(ToAppLanguage(result.LanguageCode));
        if (!IsCurrentStartup(ct, generation)) return false;
        _fontScaleService.SetUserScale(result.FontScale);
        if (!IsCurrentStartup(ct, generation)) return false;
        _privacyPresentationState?.SetAmountsHidden(result.AreAmountsHidden);
        return IsCurrentStartup(ct, generation);
    }

    private Task RunDeferredWorkSafelyAsync()
        => _work is null ? RunDeferredWorkCoreAsync() : _work.RunAsync(_ => RunDeferredWorkCoreAsync());

    private async Task RunDeferredWorkCoreAsync()
    {
        try
        {
            await _startupCoordinator.RunDeferredWorkAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deferred startup work failed");
        }
    }

    private static TipCardModel CreateFallbackTip()
    {
        var literacy = CategoryThemeConfig.Categories["financial_literacy"];
        return new TipCardModel(new DailyTipDto(
            0,
            "financial_literacy",
            literacy.DisplayName,
            Res("Onboarding.FallbackTitle1", "Track Your Spending"),
            Res(
                "Onboarding.FallbackContent1",
                "Track your daily expenses for better savings. Small leaks can sink a great ship!"),
            literacy.GradientStart,
            literacy.GradientEnd,
            literacy.IconKey));
    }

    private static AppLanguage ToAppLanguage(string? languageCode)
        => languageCode?.Trim().ToLowerInvariant() switch
        {
            "ml" or "malayalam" => AppLanguage.Malayalam,
            "ta" or "tamil" => AppLanguage.Tamil,
            "hi" or "hindi" => AppLanguage.Hindi,
            "bn" or "bengali" => AppLanguage.Bengali,
            "te" or "telugu" => AppLanguage.Telugu,
            "mr" or "marathi" => AppLanguage.Marathi,
            "kn" or "kannada" => AppLanguage.Kannada,
            "gu" or "gujarati" => AppLanguage.Gujarati,
            "or" or "odia" or "oriya" => AppLanguage.Odia,
            "pa" or "punjabi" => AppLanguage.Punjabi,
            "as" or "assamese" => AppLanguage.Assamese,
            _ => AppLanguage.English,
        };

    /// <summary>
    /// Reads a localized string from the current AXAML resource dictionary.
    /// Returns <paramref name="fallback"/> if the key is not found.
    /// </summary>
    private static string Res(string key, string fallback)
    {
        if (Avalonia.Application.Current?.TryFindResource(key, out var value) == true
            && value is string s)
        {
            return s;
        }
        return fallback;
    }
}
