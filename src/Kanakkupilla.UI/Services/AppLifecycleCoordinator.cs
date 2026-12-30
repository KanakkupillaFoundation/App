using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

public interface IAppLifecycleCoordinator
{
    void OnBackgrounded();
    void OnForegrounded();
    bool OnUserActivity();
    void CheckInactivity();
}

public sealed class AppLifecycleCoordinator : IAppLifecycleCoordinator, IDisposable
{
    private readonly IAppLockState _lockState;
    private bool _retired;
    private readonly INavigationService _navigation;
    private readonly INativeAccessRationaleState? _nativeAccessRationale;
    private readonly IStatementImportPreviewLifetime? _previewLifetime;
    private readonly ILocalDataOperationCoordinator? _localDataOperations;
    private readonly INativeDocumentSession? _nativeDocumentSession;
    private readonly ILiveExchangeRateSession? _liveExchangeRates;
    private readonly IGatewayConnectionLifetime? _gatewayConnection;

    public AppLifecycleCoordinator(
        IAppLockState lockState,
        INavigationService navigation,
        INativeAccessRationaleState? nativeAccessRationale = null,
        IStatementImportPreviewLifetime? previewLifetime = null,
        ILocalDataOperationCoordinator? localDataOperations = null,
        INativeDocumentSession? nativeDocumentSession = null,
        ILiveExchangeRateSession? liveExchangeRates = null,
        IGatewayConnectionLifetime? gatewayConnection = null)
    {
        _lockState = lockState;
        _navigation = navigation;
        _nativeAccessRationale = nativeAccessRationale;
        _previewLifetime = previewLifetime;
        _localDataOperations = localDataOperations;
        _nativeDocumentSession = nativeDocumentSession;
        _liveExchangeRates = liveExchangeRates;
        _gatewayConnection = gatewayConnection;
    }

    public void OnBackgrounded()
    {
        if (_retired) return;
        try { _gatewayConnection?.OnBackgrounded(); }
        catch (Exception) { /* Optional connection work cannot prevent core protection. */ }
        try { _liveExchangeRates?.OnBackgrounded(); }
        catch (Exception) { /* Optional provider observers cannot prevent core background protection. */ }
        // Android's own document activity pauses its caller. Keep only that pending request,
        // remove its protected view, and require fresh authentication before using its result.
        _previewLifetime?.Invalidate();
        if (_nativeDocumentSession?.TrySuspendForAuthentication() == true)
            return;
        _nativeDocumentSession?.Cancel();
        _localDataOperations?.InvalidateLifecycle();
        _nativeAccessRationale?.TryCancel();
        if (!_lockState.IsLockRequired)
            return;

        _lockState.Lock();
        EnsureLockScreen();
    }

    public void OnForegrounded()
    {
        if (_retired) return;
        try { _gatewayConnection?.OnForegrounded(); }
        catch (Exception) { /* Resuming presentation never requires an optional service. */ }
        if (_lockState.IsLockRequired && !_lockState.IsUnlocked)
            EnsureLockScreen();
        try { _liveExchangeRates?.OnForegrounded(); }
        catch (Exception) { /* Optional provider availability never gates local unlock. */ }
    }

    public bool OnUserActivity()
    {
        if (_retired) return false;
        if (_lockState.LockIfInactive())
        {
            EnsureLockScreen();
            return true;
        }

        _lockState.RecordUserActivity();
        return false;
    }

    public void CheckInactivity()
    {
        if (_retired) return;
        if (_lockState.LockIfInactive())
            EnsureLockScreen();
    }

    private void EnsureLockScreen()
    {
        // Retain an existing native-authentication visit or non-sensitive startup policy/retry screen.
        if (_navigation.CurrentView is LockViewModel or OnboardingViewModel)
            return;
        _localDataOperations?.InvalidateLifecycle();
        _previewLifetime?.Invalidate();
        _nativeAccessRationale?.TryCancel();

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            _navigation.NavigateAndClear<LockViewModel>();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_retired && _lockState.IsLockRequired && !_lockState.IsUnlocked
                && _navigation.CurrentView is not LockViewModel and not OnboardingViewModel)
                _navigation.NavigateAndClear<LockViewModel>();
        });
    }
    public void Dispose()
    {
        if (_retired) return;
        _retired = true;
    }
}
