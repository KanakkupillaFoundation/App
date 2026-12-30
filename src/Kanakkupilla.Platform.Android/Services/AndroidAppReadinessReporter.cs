using Android.Util;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.Platform.Android.Services;

public sealed class AndroidAppReadinessReporter(AndroidActivityProvider activityProvider)
    : IAppReadinessReporter
{
    private const string LogTag = "KanakkupillaStartup";
    private const int MaximumPayloadLength = 3_500;
    private int _hasReported;

    public void Mark(string milestone) => Log.Info(LogTag, milestone);

    public void ReportFailure(string operation, Exception exception)
    {
        var details = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
            details.Add($"{current.GetType().Name}: {current.Message}");

        var payload = $"{operation}: {string.Join(" <- ", details)}";
        if (payload.Length > MaximumPayloadLength)
            payload = payload[..MaximumPayloadLength];
        Log.Error(LogTag, payload);
    }

    public void ReportReady(string destination)
    {
        if (Interlocked.Exchange(ref _hasReported, 1) != 0)
            return;

        activityProvider.RunWhenAvailable(activity =>
        {
            activity.ReportFullyDrawn();
            Log.Info(LogTag, $"ready:{destination}");
        });
    }
}
