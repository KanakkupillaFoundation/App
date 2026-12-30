using Android.App;
using Android.Content;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Android.Services;

namespace Kanakkupilla.Platform.Android.Native;

[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter([
    Intent.ActionBootCompleted,
    Intent.ActionMyPackageReplaced,
    Intent.ActionTimeChanged,
    Intent.ActionTimezoneChanged,
    AndroidLocalNotificationService.NotificationAction,
])]
public sealed class LocalNotificationReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null)
            return;

        if (context.IsDeviceProtectedStorage)
            return;

        // This entry can run without the UI graph. Refuse a mismatched host
        // before preferences, notification channels, alarms or PendingIntents.
        var originalHostIdentifier = context.PackageName;
        try { _ = CompiledMobileStorageIdentity.Bind(originalHostIdentifier); }
        catch (MobileProfileConfigurationException) { return; }

        var isReschedule = AndroidLocalNotificationService.IsRescheduleAction(intent.Action);
        var isShow = intent.Action == AndroidLocalNotificationService.NotificationAction;
        if (!isReschedule && !isShow)
            return;

        void ExecuteBroadcastWork()
        {
            if (isReschedule)
            {
                AndroidLocalNotificationService.ReschedulePersisted(context);
                return;
            }

            AndroidLocalNotificationService.Show(context, intent);
        }

        // GoAsync() + AndroidBroadcastPendingResultGuard ensures PendingResult.Finish() runs at most once
        // in finally before OnReceive returns (preserving primary and cleanup failures). Note that Android
        // grants no extra execution window beyond the synchronous OnReceive path when Finish() runs before return.
        PendingResult? pendingResult = GoAsync();
        if (pendingResult is not null)
        {
            using var guard = new AndroidBroadcastPendingResultGuard(() => FinishPendingResult(pendingResult));
            guard.Run(ExecuteBroadcastWork);
            return;
        }

        ExecuteBroadcastWork();
    }

    private static void FinishPendingResult(PendingResult pendingResult)
    {
        Exception? finishFailure = null;
        try
        {
            pendingResult.Finish();
        }
        catch (Exception failure)
        {
            finishFailure = failure;
            throw;
        }
        finally
        {
            try
            {
                pendingResult.Dispose();
            }
            catch (Exception disposeFailure) when (finishFailure is not null)
            {
                throw new AggregateException(
                    "Android broadcast PendingResult finish and wrapper disposal failed.",
                    finishFailure,
                    disposeFailure);
            }
        }
    }
}
