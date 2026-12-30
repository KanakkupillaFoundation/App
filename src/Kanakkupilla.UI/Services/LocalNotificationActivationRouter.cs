using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.ViewModels;
using System.Runtime.CompilerServices;

namespace Kanakkupilla.UI.Services;

public interface ILocalNotificationActivationRouter
{
    void Initialize();
    bool TryRoutePending();
}

public sealed class LocalNotificationActivationRouter : ILocalNotificationActivationRouter, IDisposable
{
    private readonly object _gate = new();
    private readonly ILocalNotificationService _notifications;
    private readonly IAppLockState _lockState;
    private readonly INavigationService _navigation;
    private readonly IAppWorkLifetime _work;
    // Identity follows the original payload object, not its route or alert value.
    // Weak keys remain available to queued closures without retaining past clicks.
    private readonly ConditionalWeakTable<LocalNotificationActivation, object> _consumedActivations = new();
    private LocalNotificationActivation? _pending;
    private bool _isInitialized;
    private bool _disposed;

    public LocalNotificationActivationRouter(
        ILocalNotificationService notifications,
        IAppLockState lockState,
        INavigationService navigation,
        IAppWorkLifetime work)
    {
        _notifications = notifications;
        _lockState = lockState;
        _navigation = navigation;
        _work = work;
    }

    private bool IsRetired { get { lock (_gate) return _disposed || _work.IsClosing; } }

    public void Initialize()
    {
        lock (_gate)
        {
            if (_disposed || _work.IsClosing || _isInitialized) return;
            _isInitialized = true;
        }
        // Native getters and event accessors can synchronously reenter retirement.
        // Invoke them outside the app lock, then recheck terminal ownership.
        var pending = _notifications.PendingActivation;
        lock (_gate)
        {
            if (_disposed || _work.IsClosing) return;
            _pending ??= pending;
        }
        _notifications.Activated += OnActivated;
        if (IsRetired)
        {
            _notifications.Activated -= OnActivated;
            return;
        }
        TryRoutePending();
    }

    public bool TryRoutePending()
    {
        LocalNotificationActivation? activation;
        lock (_gate)
        {
            if (_disposed || _work.IsClosing) return false;
            activation = _pending;
        }
        activation ??= _notifications.PendingActivation;
        if (activation is null) return false;
        lock (_gate)
        {
            if (_disposed || _work.IsClosing || _consumedActivations.TryGetValue(activation, out _)) return false;
        }

        // A cold native activation can arrive before persisted lock policy is read.
        var view = _navigation.CurrentView;
        if (IsRetired || view is null or OnboardingViewModel or SetupWizardViewModel) return false;
        var unlocked = _lockState.IsUnlocked;
        if (IsRetired) return false;
        if (!unlocked)
        {
            if (view is not LockViewModel) _navigation.NavigateAndClear<LockViewModel>();
            return false;
        }
        lock (_gate)
        {
            // Getters can reenter routing. Recheck and mark the selected original
            // occurrence before an external clear or navigation can do so again.
            if (_disposed || _work.IsClosing || _consumedActivations.TryGetValue(activation, out _)) return false;
            _ = _consumedActivations.GetValue(activation, static _ => new object());
            if (ReferenceEquals(_pending, activation)) _pending = null;
        }
        _notifications.ClearPendingActivation();
        if (IsRetired) return false;
        Route(activation.Route);
        return !IsRetired;
    }

    private void OnActivated(LocalNotificationActivation activation)
    {
        // Admission precedes both pending-state mutation and queue creation.
        // The original work envelope awaits the actual dispatcher operation;
        // cancellation never substitutes a shorter wait for queue completion.
        var actual = _work.RunAsync(_ =>
        {
            lock (_gate)
            {
                if (_disposed || _work.IsClosing) return Task.CompletedTask;
            }

            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplyActivation(activation);
                return Task.CompletedTask;
            }
            return Dispatcher.UIThread.InvokeAsync(() => ApplyActivation(activation),
                DispatcherPriority.Default, CancellationToken.None).GetTask();
        });
        ObserveFault(actual);
    }

    private void ApplyActivation(LocalNotificationActivation activation)
    {
        // Apply the captured payload on the same UI operation that consumes it.
        // An earlier route can clear platform state before this callback runs.
        lock (_gate)
        {
            if (_disposed || _work.IsClosing || _consumedActivations.TryGetValue(activation, out _)) return;
            _pending = activation;
        }
        TryRoutePending();
    }

    private static void ObserveFault(Task actual)
    {
        // Diagnostics own no product resources and never replace the original outcome.
        if (ExecutionContext.IsFlowSuppressed()) Register();
        else { using (ExecutionContext.SuppressFlow()) Register(); }
        void Register() => _ = actual.ContinueWith(static completed => { _ = completed.Exception; },
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void Route(string route)
    {
        if (route.StartsWith("plans/", StringComparison.Ordinal))
        {
            _navigation.NavigateAndClear<PlanViewModel>();
            return;
        }

        if (route.StartsWith("accounts/", StringComparison.Ordinal))
        {
            _navigation.NavigateAndClear<AccountListViewModel>();
            if (IsRetired) return;
            if (Guid.TryParse(route["accounts/".Length..], out var accountId))
            {
                _navigation.NavigateTo<AccountDetailViewModel>(viewModel =>
                {
                    if (!IsRetired) viewModel.Configure(accountId);
                });
            }
            return;
        }

        if (route.StartsWith("budgets/", StringComparison.Ordinal))
        {
            _navigation.NavigateAndClear<BudgetListViewModel>();
            return;
        }

        if (route.StartsWith("goals/", StringComparison.Ordinal))
        {
            _navigation.NavigateAndClear<GoalListViewModel>();
            return;
        }

        if (string.Equals(route, "setup", StringComparison.Ordinal))
        {
            _navigation.NavigateAndClear<SetupWizardViewModel>();
            return;
        }

        _navigation.NavigateAndClear<AlertsCenterViewModel>();
    }
    public void Dispose()
    {
        bool initialized;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            initialized = _isInitialized;
            _pending = null;
        }
        if (initialized) _notifications.Activated -= OnActivated;
    }
}
