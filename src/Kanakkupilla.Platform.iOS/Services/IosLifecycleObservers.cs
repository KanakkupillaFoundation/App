using Avalonia.Threading;
using Foundation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using UIKit;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>Owns the original three iOS lifecycle observers and their synchronous product callbacks.</summary>
internal sealed class IosLifecycleObservers : IPlatformCallbackLifetime, IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly NSNotificationCenter _center = NSNotificationCenter.DefaultCenter;
    private readonly IAppWorkLifetime _work;
    private readonly IAppLifecycleCoordinator _lifecycle;
    private readonly Action<bool> _presentationActivity;
    private readonly IosPrivacyShield _privacyShield = new();
    private readonly List<NSObject> _observers = [];
    private readonly List<Exception> _callbackFailures = [];
    private bool _initializationAttempted;
    private bool _initializing;
    private Task? _initializationWork;
    private bool _retired;
    private Exception? _retirementFailure;
    private int _callbacks;
    private readonly TaskCompletionSource _callbackDrain = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _disposal;

    public IosLifecycleObservers(IAppWorkLifetime work, IAppLifecycleCoordinator lifecycle,
        Action<bool> presentationActivity)
    {
        _work = work ?? throw new ArgumentNullException(nameof(work));
        _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
        _presentationActivity = presentationActivity ?? throw new ArgumentNullException(nameof(presentationActivity));
    }

    private bool CanDeliver { get { lock (_gate) return !_retired && !_work.IsClosing; } }

    public void InitializeNativeCallbacks()
    {
        if (!NSThread.IsMain) throw new InvalidOperationException("Initialize iOS observers on the main thread.");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = false;
        Exception? initializationFailure = null;
        lock (_gate)
        {
            if (_retired || _work.IsClosing) throw new InvalidOperationException("iOS observers have retired.");
            if (_initializationAttempted) throw new InvalidOperationException("iOS observer initialization was already attempted.");
            _initializationAttempted = true;
        }
        _initializationWork = _work.RunAsync(_ => { entered = true; return completion.Task; });
        ObserveFault(_initializationWork);
        if (!entered) throw new InvalidOperationException("Original iOS observer initialization was not admitted.");
        try
        {
            lock (_gate) _initializing = true;
            // Each returned token enters this owner before the next acquisition.
            AddOriginalObserver(UIApplication.WillResignActiveNotification, OnWillResignActive);
            AddOriginalObserver(UIApplication.DidEnterBackgroundNotification, OnDidEnterBackground);
            AddOriginalObserver(UIApplication.DidBecomeActiveNotification, OnDidBecomeActive);
        }
        catch (Exception failure)
        {
            initializationFailure = failure;
            throw;
        }
        finally
        {
            lock (_gate) _initializing = false;
            if (initializationFailure is not null) completion.TrySetException(initializationFailure);
            else completion.TrySetResult();
        }
    }

    private void AddOriginalObserver(NSString name, Action callback)
    {
        if (!CanDeliver) throw new ObjectDisposedException(nameof(IosLifecycleObservers));
        var observer = _center.AddObserver(name, _ => RunCallback(callback));
        _observers.Add(observer); // Partial setup stays with the already-enrolled owner.
        if (!CanDeliver) throw new ObjectDisposedException(nameof(IosLifecycleObservers));
    }

    private void OnWillResignActive()
    {
        // Preserve immediate snapshot protection on the original notification thread.
        _privacyShield.Show();
    }

    private void OnDidEnterBackground()
    {
        _lifecycle.OnBackgrounded();
        if (CanDeliver) _presentationActivity(false);
    }

    private void OnDidBecomeActive()
    {
        _lifecycle.OnForegrounded();
        if (!CanDeliver) return;
        _privacyShield.Hide();
        if (CanDeliver) _presentationActivity(true);
    }

    private void RunCallback(Action callback)
    {
        lock (_gate) _callbacks++;
        Task actual = Task.CompletedTask;
        try
        {
            if (CanDeliver)
                actual = _work.RunAsync(_ =>
                {
                    try
                    {
                        if (!CanDeliver) return Task.CompletedTask;
                        if (!NSThread.IsMain) throw new InvalidOperationException("iOS lifecycle callbacks require the original main thread.");
                        callback();
                    }
                    catch (Exception failure)
                    {
                        lock (_gate) _callbackFailures.Add(failure);
                        throw;
                    }
                    return Task.CompletedTask;
                });
        }
        catch (Exception failure)
        {
            lock (_gate) _callbackFailures.Add(failure);
        }
        finally
        {
            lock (_gate)
            {
                _callbacks--;
                if (_retired && _callbacks == 0) _callbackDrain.TrySetResult();
            }
        }
        ObserveFault(actual);
        // The SDK's notification-disposal postlude is outside this callback;
        // its actual unregistration/late-delivery behavior remains native verification.
    }

    public void RetireNativeCallbacks()
    {
        lock (_gate)
        {
            if (_retired)
            {
                if (_retirementFailure is not null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_retirementFailure).Throw();
                return;
            }
            _retired = true;
            if (_callbacks == 0) _callbackDrain.TrySetResult();
            if (!NSThread.IsMain)
            {
                _retirementFailure = new InvalidOperationException("Retire iOS observers on the main thread.");
                throw _retirementFailure;
            }
            if (_initializing)
            {
                _retirementFailure = new InvalidOperationException("Original iOS observer initialization is still in progress.");
                throw _retirementFailure;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        TaskCompletionSource? publish = null;
        Task actual;
        lock (_gate)
        {
            if (_disposal is null)
            {
                publish = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _disposal = DisposeOriginalAsync(publish.Task);
            }
            actual = _disposal;
        }
        publish?.TrySetResult();
        return new(actual);
    }

    private async Task DisposeOriginalAsync(Task published)
    {
        await published.ConfigureAwait(false);
        lock (_gate)
            if (!_retired) throw new InvalidOperationException("Retire iOS observers before disposing their owner.");
        await _callbackDrain.Task.ConfigureAwait(false);
        var failures = new List<Exception>();
        void ReleaseOriginalTokens()
        {
            foreach (var observer in _observers)
            {
                // The SDK token's original Dispose owns RemoveObserver and release.
                // This cached disposal task attempts it once; failures are never replayed.
                try { observer.Dispose(); }
                catch (Exception failure) { failures.Add(failure); }
            }
        }
        try
        {
            if (Dispatcher.UIThread.CheckAccess()) ReleaseOriginalTokens();
            else
                await Dispatcher.UIThread.InvokeAsync(ReleaseOriginalTokens,
                    DispatcherPriority.Default, CancellationToken.None).GetTask().ConfigureAwait(false);
        }
        catch (Exception failure) { failures.Add(failure); }
        lock (_gate)
        {
            failures.InsertRange(0, _callbackFailures);
            if (_retirementFailure is not null) failures.Insert(_callbackFailures.Count, _retirementFailure);
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("iOS lifecycle observer retirement failed.", failures);
        // App retains the original token receivers; completion is the observed
        // original Dispose producer, not proof about the OS's outstanding deliveries.
    }

    private static void ObserveFault(Task actual)
    {
        try
        {
            if (ExecutionContext.IsFlowSuppressed()) Register();
            else { using (ExecutionContext.SuppressFlow()) Register(); }
            void Register() => _ = actual.ContinueWith(static completed => { _ = completed.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        catch (Exception failure)
        {
            try { System.Diagnostics.Trace.TraceError("iOS callback outcome observation failed: {0}", failure); }
            catch (Exception) { /* Diagnostics never replace the original outcome. */ }
        }
    }
}
