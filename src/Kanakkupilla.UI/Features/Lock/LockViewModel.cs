using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class LockViewModel : ViewModelBase
{
    private readonly IAppWorkLifetime? _work;
    private readonly IPhaseOneSetupService _setupService;
    private readonly IBiometricUnlockService _biometricUnlockService;
    private readonly IAppLockState _lockState;
    private readonly INavigationService _navigationService;
    private readonly IAppReadinessReporter _readinessReporter;
    private readonly ILocalNotificationActivationRouter? _notificationActivationRouter;
    private readonly ILocalDataOperationCoordinator? _localDataOperations;
    private readonly INativeDocumentSession? _nativeDocumentSession;
    private readonly ILiveExchangeRateSession? _liveExchangeRates;
    private CancellationTokenSource? _visitCancellation = new();
    private long _navigationVersion;
    private long _unlockRequestVersion;
    private bool _isActive = true;

    public override string Title => "Unlock";

    [ObservableProperty]
    private string _pin = string.Empty;

    [ObservableProperty]
    private string _statusText = "Enter your local PIN to unlock Kanakkupilla.";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isBiometricVisible;

    [ObservableProperty]
    private string _biometricStatusText = "Use PIN to unlock.";

    public LockViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneSetupService setupService,
        IBiometricUnlockService biometricUnlockService,
        IAppLockState lockState,
        INavigationService navigationService,
        IAppReadinessReporter readinessReporter,
        ILocalNotificationActivationRouter? notificationActivationRouter = null,
        ILocalDataOperationCoordinator? localDataOperations = null,
        INativeDocumentSession? nativeDocumentSession = null,
        ILiveExchangeRateSession? liveExchangeRates = null,
        IAppWorkLifetime? work = null)
    {
        _work = work;
        _setupService = setupService;
        _biometricUnlockService = biometricUnlockService;
        _lockState = lockState;
        _navigationService = navigationService;
        _readinessReporter = readinessReporter;
        _notificationActivationRouter = notificationActivationRouter;
        _localDataOperations = localDataOperations;
        _nativeDocumentSession = nativeDocumentSession;
        _liveExchangeRates = liveExchangeRates;
    }

    public override async Task OnNavigatedToAsync()
    {
        _visitCancellation?.Cancel();
        _visitCancellation?.Dispose();
        _visitCancellation = new CancellationTokenSource();
        _isActive = true;
        var navigationVersion = ++_navigationVersion;
        _unlockRequestVersion++;
        IsBusy = false;
        Pin = string.Empty;
        var generation = _localDataOperations?.Generation ?? 0;
        var ct = _visitCancellation.Token;
        try
        {
            var security = await _setupService.GetSecuritySettingsAsync(ct);
            if (!IsCurrentVisit(navigationVersion) || !IsCurrentGeneration(generation)) return;
            IsBiometricVisible = security.IsBiometricEnabled && _biometricUnlockService.IsAvailable;
            BiometricStatusText = IsBiometricVisible
                ? "Biometric unlock is available on this device."
                : "Biometric unlock is unavailable here. Use your local PIN.";
            _readinessReporter.Mark("lock-state-ready");
            _readinessReporter.ReportReady("lock");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Departure cancels only this visit's read and authentication work.
        }
    }

    public override Task OnNavigatedFromAsync()
    {
        _isActive = false;
        _navigationVersion++;
        _unlockRequestVersion++;
        _visitCancellation?.Cancel();
        _visitCancellation?.Dispose();
        _visitCancellation = null;
        Pin = string.Empty;
        IsBusy = false;
        return Task.CompletedTask;
    }

    private bool IsCurrentVisit(long navigationVersion)
        => _work?.IsClosing != true && _isActive && navigationVersion == _navigationVersion;

    private bool IsCurrentGeneration(long generation)
        => _localDataOperations is null || generation == _localDataOperations.Generation;

    private bool IsCurrentAuthentication(long navigationVersion, long requestVersion, long generation)
        => IsCurrentVisit(navigationVersion)
            && requestVersion == _unlockRequestVersion
            && IsCurrentGeneration(generation);

    [RelayCommand]
    private async Task UnlockAsync()
    {
        if (IsBusy || !_isActive) return;
        var navigationVersion = _navigationVersion;
        var requestVersion = ++_unlockRequestVersion;
        var generation = _localDataOperations?.Generation ?? 0;
        var ct = _visitCancellation?.Token ?? CancellationToken.None;
        var pin = Pin;
        try
        {
            IsBusy = true;
            if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
            var verification = await _setupService.VerifyPinAsync(pin, ct);
            if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
            if (verification.Succeeded)
            {
                await CompleteUnlockAsync(navigationVersion, requestVersion, generation, ct);
                return;
            }

            StatusText = verification.IsLockedOut
                ? $"Incorrect PIN. Try again in {FormatRetryDelay(verification.RetryAfterSeconds)}."
                : "Incorrect PIN. Try again.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsCurrentAuthentication(navigationVersion, requestVersion, generation))
                StatusText = "Unlock could not be completed. Try again.";
        }
        finally
        {
            if (requestVersion == _unlockRequestVersion)
            {
                Pin = string.Empty;
                IsBusy = false;
            }
        }
    }

    [RelayCommand]
    private Task UnlockWithBiometricAsync()
        => _work is null ? UnlockWithBiometricCoreAsync() : _work.RunAsync(_ => UnlockWithBiometricCoreAsync());

    private async Task UnlockWithBiometricCoreAsync()
    {
        if (IsBusy || !IsBiometricVisible || !_isActive) return;
        var navigationVersion = _navigationVersion;
        var requestVersion = ++_unlockRequestVersion;
        var generation = _localDataOperations?.Generation ?? 0;
        var ct = _visitCancellation?.Token ?? CancellationToken.None;
        try
        {
            IsBusy = true;
            if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
            var succeeded = await _biometricUnlockService.AuthenticateAsync(ct);
            if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
            if (succeeded)
            {
                await CompleteUnlockAsync(navigationVersion, requestVersion, generation, ct);
                return;
            }

            StatusText = "Biometric unlock was cancelled. Use PIN to continue.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsCurrentAuthentication(navigationVersion, requestVersion, generation))
                StatusText = "Biometric unlock could not be completed. Use PIN to continue.";
        }
        finally
        {
            if (requestVersion == _unlockRequestVersion)
            {
                Pin = string.Empty;
                IsBusy = false;
            }
        }
    }

    private async Task CompleteUnlockAsync(
        long navigationVersion,
        long requestVersion,
        long generation,
        CancellationToken ct)
    {
        var setupStatus = await _setupService.GetStatusAsync(ct);
        if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
        _lockState.Unlock();
        if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
        _liveExchangeRates?.MarkLocalDataReady();
        if (!IsCurrentAuthentication(navigationVersion, requestVersion, generation)) return;
        Pin = string.Empty;
        if (setupStatus.NeedsSetup)
        {
            _navigationService.NavigateAndClear<SetupWizardViewModel>();
            return;
        }

        if (_nativeDocumentSession?.TryResumeAfterUnlock() == true)
            return;

        if (_notificationActivationRouter?.TryRoutePending() != true)
            _navigationService.NavigateAndClear<DashboardViewModel>();
    }

    private static string FormatRetryDelay(int seconds)
    {
        if (seconds < 60)
            return seconds == 1 ? "1 second" : $"{seconds} seconds";

        var minutes = (int)Math.Ceiling(seconds / 60d);
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }
}
