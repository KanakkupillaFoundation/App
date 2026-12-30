using Foundation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using UserNotifications;

namespace Kanakkupilla.Platform.Apple;

public sealed class AppleLocalNotificationService : ILocalNotificationService, IPlatformCallbackLifetime, IAsyncDisposable
{
    private const string CategoryIdentifier = "KANAKKUPILLA_REMINDER";
    private static readonly NSString RouteKey = new("route");
    private static readonly NSString AlertIdKey = new("alert_id");
    private static readonly NSString RelatedEntityIdKey = new("related_entity_id");

    private readonly object _gate = new();
    private readonly UNUserNotificationCenter _center = UNUserNotificationCenter.Current;
    private readonly NotificationCenterDelegate _delegate;
    private readonly IAppWorkLifetime _work;
    private IUNUserNotificationCenterDelegate? _originalDelegate;
    private ObjCRuntime.NativeHandle _originalDelegateHandle;
    private bool _initializationAttempted;
    private bool _installationAttempted;
    private bool _initializing;
    private Task? _initializationWork;
    private bool _retired;
    private bool _retirementAttempted;
    private bool _retirementCompleted;
    private Exception? _retirementFailure;
    private readonly List<Exception> _callbackFailures = [];
    private int _callbacks;
    private readonly TaskCompletionSource _callbackDrain = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _disposal;
    private LocalNotificationActivation? _pendingActivation;

    public AppleLocalNotificationService(IAppWorkLifetime work)
    {
        _work = work ?? throw new ArgumentNullException(nameof(work));
        _delegate = new NotificationCenterDelegate(this);
    }

    public void InitializeNativeCallbacks()
    {
        if (!NSThread.IsMain) throw new InvalidOperationException("Initialize native callbacks on the main thread.");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = false;
        Exception? initializationFailure = null;
        lock (_gate)
        {
            if (_retired || _work.IsClosing) throw new InvalidOperationException("Native callbacks have retired.");
            if (_initializationAttempted) throw new InvalidOperationException("Native callback installation was already attempted.");
            _initializationAttempted = true;
        }
        _initializationWork = _work.RunAsync(_ => { entered = true; return completion.Task; });
        ObserveFault(_initializationWork);
        if (!entered) throw new InvalidOperationException("Original native callback initialization was not admitted.");
        try
        {
            lock (_gate) _initializing = true;
            // Retain the borrowed receiver strongly. Never dispose a borrowed receiver.
            _originalDelegate = _center.Delegate;
            _originalDelegateHandle = _originalDelegate?.Handle ?? ObjCRuntime.NativeHandle.Zero;
            lock (_gate)
            {
                if (_retired || _work.IsClosing) throw new ObjectDisposedException(nameof(AppleLocalNotificationService));
                _installationAttempted = true; // A failed setter may already have taken effect.
            }
            _center.Delegate = _delegate;
            ThrowIfRetired();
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

    public void RetireNativeCallbacks()
    {
        lock (_gate)
        {
            if (_retirementAttempted)
            {
                if (!_retirementCompleted)
                    throw new InvalidOperationException("The original native callback retirement is still in progress.");
                if (_retirementFailure is not null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_retirementFailure).Throw();
                return;
            }
            _retirementAttempted = true;
            _retired = true;
            _pendingActivation = null;
            Activated = null;
        }
        try
        {
            if (!NSThread.IsMain) throw new InvalidOperationException("Retire native callbacks on the main thread.");
            lock (_gate)
                if (_initializing) throw new InvalidOperationException("Original native callback initialization is still in progress.");
            if (_installationAttempted)
            {
                if (_delegate.Handle == ObjCRuntime.NativeHandle.Zero)
                    throw new InvalidOperationException("The original native notification receiver is unavailable.");
                var current = _center.Delegate;
                // Native identity, not wrapper identity; preserve an externally replaced delegate.
                if (current is not null && current.Handle == _delegate.Handle)
                {
                    if (_originalDelegate is not null && (_originalDelegate.Handle == ObjCRuntime.NativeHandle.Zero
                        || _originalDelegate.Handle != _originalDelegateHandle))
                        throw new InvalidOperationException("The original borrowed native delegate is unavailable.");
                    _center.Delegate = _originalDelegate;
                }
            }
        }
        catch (Exception failure)
        {
            lock (_gate) _retirementFailure = failure;
            throw;
        }
        finally
        {
            lock (_gate)
            {
                _retirementCompleted = true;
                if (_callbacks == 0) _callbackDrain.TrySetResult();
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
        {
            if (!_retirementCompleted)
                throw new InvalidOperationException("Retire native callbacks before disposing their owner.");
        }
        await _callbackDrain.Task.ConfigureAwait(false);
        List<Exception> failures;
        lock (_gate)
        {
            failures = [.. _callbackFailures];
            if (_retirementFailure is not null) failures.Add(_retirementFailure);
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Native notification retirement failed.", failures);
        // App retains this original owner and delegate. Do not dispose a receiver
        // while the OS may still deliver a previously queued callback to it.
        // Native unregister/late-delivery guarantees remain platform verification.
    }

    /// <summary>
    /// Original app-owned read-only contributor, created by the retained native cold frame.
    /// It supplies no profile admission, complete inventory, baseline, or native postlude guarantee.
    /// The supplied center is borrowed and must be the original frame's receiver; names are not authority.
    /// </summary>
    public sealed class ColdExistingNotificationCapture : IAsyncDisposable
    {
        private readonly object _gate = new();
        private readonly UNUserNotificationCenter _originalCenter;
        private Task? _capture;
        private Task? _retirement;
        private Task<UNNotificationRequest[]>? _pendingTask;
        private Task<UNNotification[]>? _deliveredTask;
        private Task<UNNotificationSettings>? _settingsTask;
        private UNNotificationRequest[]? _pendingResult;
        private UNNotification[]? _deliveredResult;
        private UNNotificationSettings? _settingsResult;

        public ColdExistingNotificationCapture(UNUserNotificationCenter originalCenter)
            => _originalCenter = originalCenter ?? throw new ArgumentNullException(nameof(originalCenter));

        // These are the returned original native producers, never timeout/cancellation observers.
        public Task<UNNotificationRequest[]>? OriginalPendingTask { get { lock (_gate) return _pendingTask; } }
        public Task<UNNotification[]>? OriginalDeliveredTask { get { lock (_gate) return _deliveredTask; } }
        public Task<UNNotificationSettings>? OriginalSettingsTask { get { lock (_gate) return _settingsTask; } }
        // Null means no result has been returned, never certified absence. Partial results stay retained on failure.
        public IReadOnlyList<UNNotificationRequest>? ReturnedPendingRequests
        {
            get { lock (_gate) { RequireNotRetiring(); return _pendingResult is null ? null : Array.AsReadOnly(_pendingResult); } }
        }
        public IReadOnlyList<UNNotification>? ReturnedDeliveredNotifications
        {
            get { lock (_gate) { RequireNotRetiring(); return _deliveredResult is null ? null : Array.AsReadOnly(_deliveredResult); } }
        }
        public UNNotificationSettings? ReturnedSettings
        {
            get { lock (_gate) { RequireNotRetiring(); return _settingsResult; } }
        }

        public Task CaptureAsync()
        {
            TaskCompletionSource? publish = null;
            Task actual;
            lock (_gate)
            {
                RequireNotRetiring();
                if (_capture is null)
                {
                    publish = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    // Publish custody of this original producer before the first native query can enter.
                    _capture = CaptureOriginalAsync(publish.Task);
                }
                actual = _capture;
            }
            publish?.TrySetResult();
            return actual; // Repeated calls return the same attempted producer, including its failure.
        }

        private async Task CaptureOriginalAsync(Task published)
        {
            await published.ConfigureAwait(false);
            var failures = new List<Exception>();
            try
            {
                // Retain each exact Task as soon as its native call returns, before issuing the next query.
                lock (_gate) _pendingTask = _originalCenter.GetPendingNotificationRequestsAsync()
                    ?? throw new InvalidOperationException("The original pending notification query returned no task.");
                lock (_gate) _deliveredTask = _originalCenter.GetDeliveredNotificationsAsync()
                    ?? throw new InvalidOperationException("The original delivered notification query returned no task.");
                lock (_gate) _settingsTask = _originalCenter.GetNotificationSettingsAsync()
                    ?? throw new InvalidOperationException("The original notification settings query returned no task.");
            }
            catch (Exception failure) { failures.Add(failure); } // Stop new launches; already-entered queries still join.

            if (_pendingTask is { } pending)
            {
                try
                {
                    var result = await pending.ConfigureAwait(false);
                    lock (_gate) _pendingResult = result;
                    if (result is null || result.Any(request => request is null))
                        throw new InvalidOperationException("The original pending notification query returned uncertain state.");
                }
                catch (Exception failure) { failures.Add(failure); }
            }
            if (_deliveredTask is { } delivered)
            {
                try
                {
                    var result = await delivered.ConfigureAwait(false);
                    lock (_gate) _deliveredResult = result;
                    if (result is null || result.Any(notification => notification is null))
                        throw new InvalidOperationException("The original delivered notification query returned uncertain state.");
                }
                catch (Exception failure) { failures.Add(failure); }
            }
            if (_settingsTask is { } settings)
            {
                try
                {
                    var result = await settings.ConfigureAwait(false);
                    lock (_gate) _settingsResult = result;
                    if (result is null)
                        throw new InvalidOperationException("The original notification settings query returned uncertain state.");
                }
                catch (Exception failure) { failures.Add(failure); }
            }
            ThrowFailures(failures);
        }

        public ValueTask DisposeAsync()
        {
            TaskCompletionSource? publish = null;
            Task actual;
            lock (_gate)
            {
                if (_retirement is null)
                {
                    publish = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    _retirement = RetireOriginalAsync(publish.Task);
                }
                actual = _retirement;
            }
            publish?.TrySetResult();
            return new(actual);
        }

        private async Task RetireOriginalAsync(Task published)
        {
            await published.ConfigureAwait(false);
            Task? capture;
            lock (_gate) capture = _capture;
            var failures = new List<Exception>();
            if (capture is not null)
            {
                try { await capture.ConfigureAwait(false); }
                catch (Exception failure) { failures.Add(failure); }
            }
            var returned = new List<NSObject>();
            lock (_gate)
            {
                if (_pendingResult is not null) returned.AddRange(_pendingResult.Where(item => item is not null));
                if (_deliveredResult is not null) returned.AddRange(_deliveredResult.Where(item => item is not null));
                if (_settingsResult is not null) returned.Add(_settingsResult);
            }
            var attempted = new HashSet<NSObject>(ReferenceEqualityComparer.Instance);
            foreach (var receiver in returned)
            {
                if (!attempted.Add(receiver)) continue;
                try { receiver.Dispose(); }
                catch (Exception failure) { failures.Add(failure); }
            }
            // Keep original task/results/failed receivers in this retained owner. Never dispose the borrowed center.
            // Returned Task settlement and wrapper disposal do not prove native callback postlude or OS quiescence.
            ThrowFailures(failures);
        }

        private void RequireNotRetiring()
        {
            if (_retirement is not null) throw new ObjectDisposedException(nameof(ColdExistingNotificationCapture));
        }

        private static void ThrowFailures(List<Exception> failures)
        {
            // Ordered by observed launch failure, then issued query joins, then original retirement failures.
            if (failures.Count == 1)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException("Original cold notification capture failed.", failures);
        }

        public override string ToString() => nameof(ColdExistingNotificationCapture);
    }

    public bool IsSupported => true;

    public LocalNotificationActivation? PendingActivation
    {
        get
        {
            lock (_gate)
                return _pendingActivation;
        }
    }

    public event Action<LocalNotificationActivation>? Activated;

    public async Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfRetired();
        var settings = await _center.GetNotificationSettingsAsync();
        ct.ThrowIfCancellationRequested();
        ThrowIfRetired();
        return MapAuthorization(settings.AuthorizationStatus);
    }

    public async Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(
        CancellationToken ct = default)
    {
        var current = await GetAuthorizationStatusAsync(ct);
        if (current != LocalNotificationAuthorizationStatus.NotDetermined)
            return current;

        ct.ThrowIfCancellationRequested();
        ThrowIfRetired();
        var (approved, error) = await _center.RequestAuthorizationAsync(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
        if (error is not null)
            throw new InvalidOperationException(error.LocalizedDescription);
        ct.ThrowIfCancellationRequested();
        ThrowIfRetired();

        return approved
            ? LocalNotificationAuthorizationStatus.Authorized
            : LocalNotificationAuthorizationStatus.SettingsRequired;
    }

    public async Task ReplaceScheduledAsync(
        IReadOnlyCollection<LocalNotificationRequest> requests,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ct.ThrowIfCancellationRequested();
        ThrowIfRetired();

        var pending = await _center.GetPendingNotificationRequestsAsync();
        ct.ThrowIfCancellationRequested();
        ThrowIfRetired();
        var ownedIdentifiers = pending
            .Select(request => request.Identifier)
            .Where(LocalNotificationIdentifiers.IsOwned)
            .ToArray();
        if (ownedIdentifiers.Length > 0)
            _center.RemovePendingNotificationRequests(ownedIdentifiers);

        foreach (var request in requests
            .Where(request => request.DeliverAt > DateTimeOffset.UtcNow)
            .OrderBy(request => request.DeliverAt)
            .ThenBy(request => request.Identifier, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            ThrowIfRetired();
            using var content = CreateContent(request);
            using var components = new NSDateComponents
            {
                Year = request.LocalDeliveryTime.Year,
                Month = request.LocalDeliveryTime.Month,
                Day = request.LocalDeliveryTime.Day,
                Hour = request.LocalDeliveryTime.Hour,
                Minute = request.LocalDeliveryTime.Minute,
            };
            using var trigger = UNCalendarNotificationTrigger.CreateTrigger(components, false);
            using var nativeRequest = UNNotificationRequest.FromIdentifier(
                request.Identifier,
                content,
                trigger);
            await _center.AddNotificationRequestAsync(nativeRequest);
            ct.ThrowIfCancellationRequested();
            ThrowIfRetired();
        }
    }

    public void ClearPendingActivation()
    {
        lock (_gate)
            _pendingActivation = null;
    }

    private static UNMutableNotificationContent CreateContent(LocalNotificationRequest request)
    {
        var userInfo = new NSMutableDictionary
        {
            [RouteKey] = new NSString(request.Route),
            [AlertIdKey] = new NSString(request.AlertId.ToString("D")),
        };
        if (request.RelatedEntityId is not null)
            userInfo[RelatedEntityIdKey] = new NSString(request.RelatedEntityId.Value.ToString("D"));

        return new UNMutableNotificationContent
        {
            Title = request.Title,
            Body = request.Body,
            CategoryIdentifier = CategoryIdentifier,
            ThreadIdentifier = CategoryIdentifier,
            Sound = UNNotificationSound.Default,
            UserInfo = userInfo,
        };
    }

    private void HandleActivation(UNNotificationContent content)
    {
        var route = content.UserInfo[RouteKey]?.ToString();
        if (string.IsNullOrWhiteSpace(route) ||
            !Guid.TryParse(content.UserInfo[AlertIdKey]?.ToString(), out var alertId))
        {
            return;
        }

        Guid? relatedEntityId = Guid.TryParse(
            content.UserInfo[RelatedEntityIdKey]?.ToString(),
            out var parsedRelatedId)
            ? parsedRelatedId
            : null;
        var notificationActivation = new LocalNotificationActivation(
            route,
            alertId,
            relatedEntityId);
        // Publication is synchronous with the original native response callback.
        // The activation router owns the one UI dispatch and its actual completion.
        PublishActivation(notificationActivation);
    }

    private void PublishActivation(LocalNotificationActivation activation)
    {
        Action<LocalNotificationActivation>? publication;
        lock (_gate)
        {
            if (_retired || _work.IsClosing) return;
            _pendingActivation = activation;
            publication = Activated;
        }

        publication?.Invoke(activation);
    }

    private void ThrowIfRetired()
    {
        lock (_gate)
            if (_retired || _work.IsClosing) throw new ObjectDisposedException(nameof(AppleLocalNotificationService));
    }

    private bool CanDeliver { get { lock (_gate) return !_retired && !_work.IsClosing; } }

    private void RunNativeCallback(Action body, Action acknowledge)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = new List<Exception>();
        var entered = false;
        Task actual = Task.CompletedTask;
        lock (_gate) _callbacks++;
        try
        {
            if (CanDeliver)
            {
                // Reserve the original envelope before publication. It stays pending
                // until this same synchronous callback's ACK finally has returned.
                actual = _work.RunAsync(_ => { entered = true; return completion.Task; });
            }
            if (entered && CanDeliver) body();
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            try { acknowledge(); } // Mandatory exactly once, even after refusal or cancellation.
            catch (Exception failure) { failures.Add(failure); }
            lock (_gate)
            {
                _callbackFailures.AddRange(failures);
                _callbacks--;
                if (_retired && _callbacks == 0) _callbackDrain.TrySetResult();
            }
            if (entered && failures.Count != 0)
                completion.TrySetException(failures.Count == 1 ? failures[0]
                    : new AggregateException("Native notification callback and acknowledgment failed.", failures));
            else completion.TrySetResult();
        }
        ObserveFault(actual);
        if (!entered && failures.Count != 0)
        {
            try { System.Diagnostics.Trace.TraceError("An original native notification callback failed: {0}", failures[0]); }
            catch (Exception) { /* Diagnostics cannot replace the original retained failure. */ }
        }
    }

    private static void ObserveFault(Task actual)
    {
        try
        {
            if (ExecutionContext.IsFlowSuppressed()) Register();
            else { using (ExecutionContext.SuppressFlow()) Register(); }
            void Register() => _ = actual.ContinueWith(static finished => { _ = finished.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        catch (Exception failure)
        {
            try { System.Diagnostics.Trace.TraceError("Native callback outcome observation failed: {0}", failure); }
            catch (Exception) { /* Reporting never changes the actual callback task. */ }
        }
    }

    private static LocalNotificationAuthorizationStatus MapAuthorization(
        UNAuthorizationStatus status)
        => status switch
        {
            UNAuthorizationStatus.NotDetermined => LocalNotificationAuthorizationStatus.NotDetermined,
            UNAuthorizationStatus.Denied => LocalNotificationAuthorizationStatus.SettingsRequired,
            UNAuthorizationStatus.Authorized => LocalNotificationAuthorizationStatus.Authorized,
            UNAuthorizationStatus.Provisional => LocalNotificationAuthorizationStatus.Provisional,
            _ => LocalNotificationAuthorizationStatus.SettingsRequired,
        };

    [Preserve(AllMembers = true)]
    private sealed class NotificationCenterDelegate(AppleLocalNotificationService owner)
        : UNUserNotificationCenterDelegate
    {
        public override void WillPresentNotification(
            UNUserNotificationCenter center,
            UNNotification notification,
            Action<UNNotificationPresentationOptions> completionHandler)
            => owner.RunNativeCallback(static () => { }, () => completionHandler(owner.CanDeliver
                ? UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.Sound
                : UNNotificationPresentationOptions.None));

        public override void DidReceiveNotificationResponse(
            UNUserNotificationCenter center,
            UNNotificationResponse response,
            Action completionHandler)
        {
            owner.RunNativeCallback(() => owner.HandleActivation(response.Notification.Request.Content),
                completionHandler);
        }
    }
}
