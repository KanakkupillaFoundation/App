using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Android.Native;

namespace Kanakkupilla.Platform.Android.Services;

public sealed class AndroidLocalNotificationService : ILocalNotificationService, IPlatformCallbackLifetime
{
    internal const string ChannelId = "kanakkupilla.reminders";
    internal const string NotificationAction = "com.kanakkupilla.kanakkupilla.SHOW_REMINDER";
    internal const string OpenAction = "com.kanakkupilla.kanakkupilla.OPEN_REMINDER";
    internal const string ExtraIdentifier = "notification_identifier";
    internal const string ExtraTitle = "notification_title";
    internal const string ExtraBody = "notification_body";
    internal const string ExtraRoute = "notification_route";
    internal const string ExtraAlertId = "notification_alert_id";
    internal const string ExtraRelatedEntityId = "notification_related_entity_id";

    private const string PreferenceName = "kanakkupilla.local-notifications.v1";
    private const string ScheduledRequestsKey = "scheduled_requests";
    private const string AuthorizationRequestedKey = "authorization_requested";
    private const string PostNotificationsPermission = "android.permission.POST_NOTIFICATIONS";
    private const int PermissionRequestCode = 5201;

    private readonly object _gate = new();
    private readonly IAppWorkLifetime _work;
    private bool _retired;
    private Action<LocalNotificationActivation>? _activated;
    private readonly AndroidActivityProvider _activityProvider;
    private readonly Context _context;
    private readonly CanonicalLocalInstanceRoleBinding? _roleBinding;
    private readonly IAndroidNotificationColdAdmissionSupplier _coldAdmission;
    private TaskCompletionSource<LocalNotificationAuthorizationStatus>? _authorizationCompletion;
    private string? _activePermissionTicketId;
    private long _permissionTicketSequence;
    private LocalNotificationActivation? _pendingActivation;

    internal AndroidLocalNotificationService(
        AndroidActivityProvider activityProvider,
        Context originalContext,
        IAppWorkLifetime work,
        CanonicalLocalInstanceRoleBinding? roleBinding = null,
        IAndroidNotificationColdAdmissionSupplier? coldAdmission = null)
    {
        ArgumentNullException.ThrowIfNull(activityProvider);
        ArgumentNullException.ThrowIfNull(originalContext);
        ArgumentNullException.ThrowIfNull(work);
        _activityProvider = activityProvider;
        _context = originalContext;
        _work = work;
        _roleBinding = roleBinding;
        _coldAdmission = coldAdmission ?? new DefaultAndroidNotificationColdAdmissionSupplier();
    }

    internal IAndroidNotificationColdAdmissionSupplier ColdAdmissionSupplier => _coldAdmission;

    public bool IsSupported => true;

    public LocalNotificationActivation? PendingActivation
    {
        get
        {
            lock (_gate)
                return _pendingActivation;
        }
    }

    public event Action<LocalNotificationActivation>? Activated
    {
        add
        {
            lock (_gate)
                if (!_retired && !_work.IsClosing) _activated += value;
        }
        remove
        {
            lock (_gate)
                _activated -= value;
        }
    }

    public void InitializeNativeCallbacks()
    {
        // Valid original activity delivery can precede this App participation point.
        // Do not clear, replay, or gate its already-buffered activation.
        lock (_gate)
            if (_retired || _work.IsClosing)
                throw new ObjectDisposedException(nameof(AndroidLocalNotificationService));
    }

    public void RetireNativeCallbacks()
    {
        lock (_gate)
        {
            _retired = true;
            _pendingActivation = null;
            _activated = null;
        }
        (_coldAdmission as DefaultAndroidNotificationColdAdmissionSupplier)?.BeginTerminalShutdown();
        // An entered permission result keeps its original completion owner.
    }

    public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(GetAuthorizationStatus());
    }

    public async Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
            return LocalNotificationAuthorizationStatus.Authorized;

        TaskCompletionSource<LocalNotificationAuthorizationStatus> completion;
        bool creator;
        lock (_gate)
        {
            ct.ThrowIfCancellationRequested();
            creator = _authorizationCompletion is null;
            completion = _authorizationCompletion ??= new TaskCompletionSource<LocalNotificationAuthorizationStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // Borrow before status reads: the creator may already have changed the preference.
        // After reservation, cancellation belongs only to this caller's wait.
        if (creator)
        {
            var dispatchEntered = false;
            try
            {
                var status = GetAuthorizationStatus();
                var activity = status is LocalNotificationAuthorizationStatus.NotDetermined
                    or LocalNotificationAuthorizationStatus.Denied ? _activityProvider.Current : null;
                if (status is not LocalNotificationAuthorizationStatus.NotDetermined
                    and not LocalNotificationAuthorizationStatus.Denied || activity is null)
                {
                    CompleteAuthorizationRequest(completion, status);
                }
                else
                {
                    string? ticketId = null;
                    if (_roleBinding is not null)
                    {
                        var nextSeq = Interlocked.Increment(ref _permissionTicketSequence);
                        ticketId = $"notif-perm-{nextSeq}";
                        var contextToken = !string.IsNullOrWhiteSpace(_context.PackageName)
                            ? _context.PackageName
                            : _roleBinding.HostIdentifier;
                        var admitted = _coldAdmission.AdmitColdEntry(new AndroidNotificationColdAdmissionRequest(
                            ticketId,
                            _roleBinding,
                            contextToken,
                            RequiresPostNotificationsPermission: true));
                        if (!admitted.Succeeded)
                        {
                            CompleteAuthorizationRequest(completion, LocalNotificationAuthorizationStatus.Denied);
                            return await completion.Task.WaitAsync(ct);
                        }
                        lock (_gate)
                            _activePermissionTicketId = ticketId;
                    }

                    Preferences(_context)
                        .Edit()!
                        .PutBoolean(AuthorizationRequestedKey, true)!
                        .Apply();

                    if (ticketId is not null)
                        _coldAdmission.RecordPermissionLaunchUnknown(ticketId, "POST_NOTIFICATIONS prompt dispatched.");

                    // A dispatch throw cannot prove its queued body was never accepted.
                    dispatchEntered = true;
                    activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            ActivityCompat.RequestPermissions(
                                activity,
                                [PostNotificationsPermission],
                                PermissionRequestCode);
                        }
                        catch (Exception failure)
                        {
                            FailAuthorizationRequest(completion, failure, releasePending: false);
                        }
                    });
                }
            }
            catch (Exception failure)
            {
                FailAuthorizationRequest(completion, failure, releasePending: !dispatchEntered);
            }
        }

        return await completion.Task.WaitAsync(ct);
    }

    public Task ReplaceScheduledAsync(
        IReadOnlyCollection<LocalNotificationRequest> requests,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ct.ThrowIfCancellationRequested();

        var previous = ReadPersisted(_context);
        foreach (var request in previous)
            Cancel(_context, request);

        var replacement = requests
            .Where(request => request.DeliverAt > DateTimeOffset.UtcNow)
            .OrderBy(request => request.DeliverAt)
            .ThenBy(request => request.Identifier, StringComparer.Ordinal)
            .ToArray();
        WritePersisted(_context, replacement);

        foreach (var request in replacement)
        {
            ct.ThrowIfCancellationRequested();
            Schedule(_context, request);
        }

        return Task.CompletedTask;
    }

    public void ClearPendingActivation()
    {
        lock (_gate)
            _pendingActivation = null;
    }

    public void OnRequestPermissionsResult(
        int requestCode,
        IReadOnlyList<Permission> grantResults)
    {
        if (requestCode != PermissionRequestCode)
            return;

        TaskCompletionSource<LocalNotificationAuthorizationStatus>? completion;
        lock (_gate)
            completion = _authorizationCompletion;
        if (completion is null)
            return;

        try
        {
            var status = grantResults.Count > 0 && grantResults[0] == Permission.Granted
                ? LocalNotificationAuthorizationStatus.Authorized
                : GetAuthorizationStatus();
            CompleteAuthorizationRequest(completion, status);
        }
        catch (Exception failure)
        {
            // A real result arrived; a status getter failure settles that exact ticket.
            FailAuthorizationRequest(completion, failure, releasePending: true);
        }
    }

    private void CompleteAuthorizationRequest(
        TaskCompletionSource<LocalNotificationAuthorizationStatus> completion,
        LocalNotificationAuthorizationStatus status)
    {
        string? ticketToResolve = null;
        lock (_gate)
        {
            completion.TrySetResult(status);
            if (ReferenceEquals(_authorizationCompletion, completion))
            {
                _authorizationCompletion = null;
                ticketToResolve = _activePermissionTicketId;
                _activePermissionTicketId = null;
            }
        }
        if (ticketToResolve is not null)
        {
            _coldAdmission.ResolvePermissionOutcome(
                ticketToResolve,
                status == LocalNotificationAuthorizationStatus.Authorized);
            _coldAdmission.RetireTicket(ticketToResolve);
        }
    }

    private void FailAuthorizationRequest(
        TaskCompletionSource<LocalNotificationAuthorizationStatus> completion,
        Exception failure,
        bool releasePending)
    {
        // Observe a later fault even if every caller has cancelled only its own wait.
        ObserveFault(completion.Task);
        bool recorded;
        string? ticketToRetire = null;
        lock (_gate)
        {
            recorded = completion.TrySetException(failure);
            if (releasePending && ReferenceEquals(_authorizationCompletion, completion))
            {
                _authorizationCompletion = null;
                ticketToRetire = _activePermissionTicketId;
                _activePermissionTicketId = null;
            }
        }
        if (ticketToRetire is not null)
        {
            _coldAdmission.ResolvePermissionOutcome(ticketToRetire, granted: false);
            _coldAdmission.RetireTicket(ticketToRetire);
        }
        if (!recorded)
        {
            try
            {
                System.Diagnostics.Trace.TraceError(
                    "Original Android permission dispatch failed after its ticket settled: {0}", failure);
            }
            catch (Exception) { /* Diagnostics cannot replace the original ticket outcome. */ }
        }
    }

    public void HandleActivation(Intent? intent)
    {
        if (intent?.Action != OpenAction)
            return;

        if (!Guid.TryParse(intent.GetStringExtra(ExtraAlertId), out var alertId))
            return;

        var route = intent.GetStringExtra(ExtraRoute);
        if (string.IsNullOrWhiteSpace(route))
            return;

        Guid? relatedEntityId = Guid.TryParse(
            intent.GetStringExtra(ExtraRelatedEntityId),
            out var parsedRelatedId)
            ? parsedRelatedId
            : null;
        var activation = new LocalNotificationActivation(route, alertId, relatedEntityId);

        PublishActivation(activation);
    }

    private void PublishActivation(LocalNotificationActivation activation)
    {
        lock (_gate)
            if (_retired || _work.IsClosing) return;

        TaskCompletionSource? completion = null;
        Task? actual = null;
        Exception? callbackFailure = null;
        try
        {
            // The existing eager owner reserves before this same callback publishes.
            // Refusal invokes no producer and creates no callback completion.
            actual = _work.RunAsync(_ =>
            {
                completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return completion.Task;
            });
            if (completion is null) return;

            Action<LocalNotificationActivation>? publication;
            lock (_gate)
            {
                if (_retired || _work.IsClosing) return;
                _pendingActivation = activation;
                publication = _activated;
            }
            // Preserve calling thread, multicast order and synchronous exceptions.
            // The router retains its own actual dispatcher Task in the SAME work owner.
            publication?.Invoke(activation);
        }
        catch (Exception failure)
        {
            callbackFailure = failure;
            throw;
        }
        finally
        {
            if (actual is not null) ObserveFault(actual);
            // This completion covers the real synchronous body through this finally.
            // It does not stand in for router dispatch or native callback postlude.
            if (completion is not null)
            {
                if (callbackFailure is null) completion.TrySetResult();
                else completion.TrySetException(callbackFailure);
            }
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
            try { System.Diagnostics.Trace.TraceError("Original Android activation outcome observation failed: {0}", failure); }
            catch (Exception) { /* Diagnostics do not change the retained callback outcome. */ }
        }
    }

    private static ColdNativeProbeMetadata? _lastColdNativeProbe;

    internal sealed record ColdNativeProbeMetadata(
        bool PackagedImageResolved,
        string? PackagedImagePath,
        string? PackagedImageError);

    internal static ColdNativeProbeMetadata? LastColdNativeProbe => Volatile.Read(ref _lastColdNativeProbe);

    // Called only with the exact original captured context's DataDir, under native entry/instance admission.
    // This path constructs no service/channel and never enters the normal preference loader or its repair branch.
    internal static AndroidReadOnlyPreferenceSnapshot.AndroidColdNotificationPreferences CaptureColdExistingPreferences(
        string originalDataDirectory)
        => AndroidReadOnlyPreferenceSnapshot.Read(originalDataDirectory, PreferenceName)
            .ReadColdNotificationState(ScheduledRequestsKey, AuthorizationRequestedKey);

    internal static void ReschedulePersisted(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.IsDeviceProtectedStorage)
            throw new ProtectedStorageUnavailableException(
                "Device-protected storage cannot access credential-protected notification schedules.",
                new InvalidOperationException("Android notification reschedule requires credential-protected storage."));

        string? rawDataParent;
        string? rawDeclaredParent;
        using (var originalDataDirectory = context.DataDir)
        using (var originalApplicationInfo = context.ApplicationInfo)
        {
            rawDataParent = originalDataDirectory?.AbsolutePath;
            rawDeclaredParent = originalApplicationInfo?.DataDir;
        }

        if (string.IsNullOrWhiteSpace(rawDataParent)
            || string.IsNullOrWhiteSpace(rawDeclaredParent)
            || rawDataParent.IndexOf('\0') >= 0
            || rawDeclaredParent.IndexOf('\0') >= 0
            || !Path.IsPathFullyQualified(rawDataParent)
            || !Path.IsPathFullyQualified(rawDeclaredParent))
        {
            throw new ProtectedStorageUnavailableException(
                "The original Android notification storage root is unavailable.",
                new InvalidOperationException("Android data directory metadata is incomplete or non-absolute."));
        }

        var capturedDataParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawDataParent));
        var declaredDataParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawDeclaredParent));
        if (!string.Equals(capturedDataParent, declaredDataParent, StringComparison.Ordinal))
        {
            throw new ProtectedStorageUnavailableException(
                "The original Android notification storage root does not match the application data directory.",
                new InvalidOperationException("Captured DataDir does not match ApplicationInfo.DataDir."));
        }

        // Passive metadata probe only; never grants cold admission or bypasses storage refusals.
        var packagedImageResolved = AndroidCompiledProfileNativeSupplier.TryResolvePackagedImage(
            context,
            out var packagedImagePath,
            out var packagedImageError);
        Volatile.Write(
            ref _lastColdNativeProbe,
            new ColdNativeProbeMetadata(packagedImageResolved, packagedImagePath, packagedImageError));

        // Strictly inspect persisted XML/JSON (and reject .bak/corrupt state) before touching Preferences(context) or alarms.
        var coldState = AndroidReadOnlyPreferenceSnapshot.Read(capturedDataParent, PreferenceName)
            .ReadColdNotificationState(ScheduledRequestsKey, AuthorizationRequestedKey);
        if (!coldState.FilePresent || !coldState.ScheduledValuePresent || coldState.ScheduledRequests.Count == 0)
            return;

        TimeZoneInfo.ClearCachedData();
        foreach (var stored in coldState.ScheduledRequests)
        {
            var request = stored with { DeliverAt = ResolveDelivery(stored.LocalDeliveryTime) };
            if (request.DeliverAt > DateTimeOffset.UtcNow)
                Schedule(context, request);
        }
    }

    internal static void Show(Context context, Intent intent)
    {
        var identifier = intent.GetStringExtra(ExtraIdentifier);
        var title = intent.GetStringExtra(ExtraTitle);
        var body = intent.GetStringExtra(ExtraBody);
        var route = intent.GetStringExtra(ExtraRoute);
        var alertId = intent.GetStringExtra(ExtraAlertId);
        if (string.IsNullOrWhiteSpace(identifier) ||
            string.IsNullOrWhiteSpace(title) ||
            string.IsNullOrWhiteSpace(body) ||
            string.IsNullOrWhiteSpace(route) ||
            string.IsNullOrWhiteSpace(alertId))
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            ContextCompat.CheckSelfPermission(context, PostNotificationsPermission) != Permission.Granted)
        {
            return;
        }

        EnsureChannel(context);

        var openIntent = new Intent(context, typeof(MainActivity))
            .SetAction(OpenAction)
            .SetData(global::Android.Net.Uri.Parse($"kanakkupilla://reminder/{identifier}"))
            .PutExtra(ExtraRoute, route)
            .PutExtra(ExtraAlertId, alertId)
            .PutExtra(ExtraRelatedEntityId, intent.GetStringExtra(ExtraRelatedEntityId))
            .AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var contentIntent = PendingIntent.GetActivity(
            context,
            0,
            openIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var applicationIcon = context.ApplicationInfo?.Icon ?? Resource.Mipmap.ic_launcher;
        var notification = new Notification.Builder(context, ChannelId)
            .SetSmallIcon(applicationIcon)
            .SetContentTitle(title)
            .SetContentText(body)
            .SetCategory(Notification.CategoryReminder)
            .SetVisibility(NotificationVisibility.Private)
            .SetAutoCancel(true)
            .SetContentIntent(contentIntent)
            .Build();

        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        manager?.Notify(StablePlatformId(identifier), notification);
    }

    internal static bool IsRescheduleAction(string? action)
        => action is Intent.ActionBootCompleted
            or Intent.ActionMyPackageReplaced
            or Intent.ActionTimeChanged
            or Intent.ActionTimezoneChanged;

    private LocalNotificationAuthorizationStatus GetAuthorizationStatus()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
            return LocalNotificationAuthorizationStatus.Authorized;

        if (ContextCompat.CheckSelfPermission(_context, PostNotificationsPermission) == Permission.Granted)
            return LocalNotificationAuthorizationStatus.Authorized;

        if (!Preferences(_context).GetBoolean(AuthorizationRequestedKey, false))
            return LocalNotificationAuthorizationStatus.NotDetermined;

        var activity = _activityProvider.Current;
        return activity is not null && ActivityCompat.ShouldShowRequestPermissionRationale(
            activity,
            PostNotificationsPermission)
            ? LocalNotificationAuthorizationStatus.Denied
            : LocalNotificationAuthorizationStatus.SettingsRequired;
    }

    private static void EnsureChannel(Context context)
    {
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null)
            return;

        var channel = new NotificationChannel(
            ChannelId,
            "Financial reminders",
            NotificationImportance.Default)
        {
            Description = "Private reminders created from financial dates stored on this device.",
            LockscreenVisibility = NotificationVisibility.Private,
        };
        manager.CreateNotificationChannel(channel);
    }

    private static void Schedule(Context context, LocalNotificationRequest request)
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarmManager is null)
            return;

        var alarmIntent = CreateAlarmIntent(context, request);
        var pendingIntent = PendingIntent.GetBroadcast(
            context,
            0,
            alarmIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        if (pendingIntent is null)
            return;

        alarmManager.SetAndAllowWhileIdle(
            AlarmType.RtcWakeup,
            request.DeliverAt.ToUnixTimeMilliseconds(),
            pendingIntent);
    }

    private static void Cancel(Context context, LocalNotificationRequest request)
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        var pendingIntent = PendingIntent.GetBroadcast(
            context,
            0,
            CreateAlarmIntent(context, request),
            PendingIntentFlags.NoCreate | PendingIntentFlags.Immutable);
        if (pendingIntent is null)
            return;

        Exception? cancellationFailure = null;
        try
        {
            alarmManager?.Cancel(pendingIntent);
            pendingIntent.Cancel();
        }
        catch (Exception failure)
        {
            cancellationFailure = failure;
        }

        // A disposal failure must not replace an earlier cancellation failure.
        try
        {
            pendingIntent.Dispose();
        }
        catch (Exception cleanupFailure) when (cancellationFailure is not null)
        {
            throw new AggregateException(
                "Android notification cancellation and wrapper cleanup failed.",
                cancellationFailure,
                cleanupFailure);
        }

        if (cancellationFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cancellationFailure).Throw();
    }

    private static Intent CreateAlarmIntent(Context context, LocalNotificationRequest request)
        => new Intent(context, typeof(LocalNotificationReceiver))
            .SetAction(NotificationAction)
            .SetData(global::Android.Net.Uri.Parse($"kanakkupilla://alarm/{request.Identifier}"))
            .PutExtra(ExtraIdentifier, request.Identifier)
            .PutExtra(ExtraTitle, request.Title)
            .PutExtra(ExtraBody, request.Body)
            .PutExtra(ExtraRoute, request.Route)
            .PutExtra(ExtraAlertId, request.AlertId.ToString("D"))
            .PutExtra(ExtraRelatedEntityId, request.RelatedEntityId?.ToString("D"));

    private static DateTimeOffset ResolveDelivery(DateTime localDeliveryTime)
    {
        var local = DateTime.SpecifyKind(localDeliveryTime, DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.Local);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    private static IReadOnlyList<LocalNotificationRequest> ReadPersisted(Context context)
    {
        var originalPreferences = Preferences(context);
        var scheduledPresent = originalPreferences.Contains(ScheduledRequestsKey);
        var json = originalPreferences.GetString(ScheduledRequestsKey, null);
        // A failed representation read preserves the original key; it is not a repair request.
        // The existing owner must still supply genuine native entry/baseline admission.
        return AndroidReadOnlyPreferenceSnapshot.ParseExistingNotificationSchedule(json, scheduledPresent);
    }

    private static void WritePersisted(
        Context context,
        IReadOnlyCollection<LocalNotificationRequest> requests)
    {
        var json = JsonSerializer.Serialize(requests);
        Preferences(context).Edit()!.PutString(ScheduledRequestsKey, json)!.Apply();
    }

    private static ISharedPreferences Preferences(Context context)
        => context.GetSharedPreferences(PreferenceName, FileCreationMode.Private)!;

    private static int StablePlatformId(string value)
    {
        unchecked
        {
            const uint offset = 2166136261;
            const uint prime = 16777619;
            var hash = offset;
            foreach (var character in value)
            {
                hash ^= character;
                hash *= prime;
            }

            return (int)(hash & 0x7fffffff);
        }
    }
}
