using Android.App;

namespace Kanakkupilla.Platform.Android.Services;

public sealed class AndroidActivityProvider
{
    private readonly object _gate = new();
    private WeakReference<Activity>? _current;
    private List<Action<Activity>>? _pendingActions;

    public Activity? Current
    {
        get
        {
            lock (_gate)
                return TryGetCurrent();
        }
    }

    public void Set(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        Action<Activity>[] pendingActions;
        lock (_gate)
        {
            _current = new WeakReference<Activity>(activity);
            pendingActions = _pendingActions?.ToArray() ?? [];
            _pendingActions = null;
        }

        foreach (var action in pendingActions)
            action(activity);
    }

    public void Clear(Activity activity)
    {
        lock (_gate)
        {
            if (ReferenceEquals(TryGetCurrent(), activity))
                _current = null;
        }
    }

    public void RunWhenAvailable(Action<Activity> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Activity? activity;
        lock (_gate)
        {
            activity = TryGetCurrent();
            if (activity is null)
            {
                (_pendingActions ??= []).Add(action);
                return;
            }
        }

        action(activity);
    }

    private Activity? TryGetCurrent()
        => _current?.TryGetTarget(out var activity) == true ? activity : null;
}
