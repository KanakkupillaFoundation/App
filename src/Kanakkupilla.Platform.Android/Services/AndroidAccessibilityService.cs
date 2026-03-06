using Android.App;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Reads Android Configuration.FontScale (1.0 = default, up to 2.0 on Android 14+).
/// Checks for changes when the app resumes, since Android applies font scale changes
/// on configuration change (which may recreate the Activity).
/// </summary>
public sealed class AndroidAccessibilityService : IAccessibilityService
{
    private readonly object _lock = new();
    private double _fontScale;

    public double FontScale { get { lock (_lock) return _fontScale; } }

    public event Action<double>? FontScaleChanged;

    public AndroidAccessibilityService()
    {
        _fontScale = ReadSystemFontScale();
    }

    /// <summary>
    /// Call from Activity.OnResume to detect font scale changes made while app was in background.
    /// Thread-safe: _fontScale is guarded by lock since the property may be read from any thread
    /// while CheckForChanges is called from the UI thread.
    /// </summary>
    public void CheckForChanges()
    {
        lock (_lock)
        {
            var newScale = ReadSystemFontScale();
            if (Math.Abs(newScale - _fontScale) > 0.01)
            {
                _fontScale = newScale;
                FontScaleChanged?.Invoke(newScale);
            }
        }
    }

    private static double ReadSystemFontScale()
    {
        var context = global::Android.App.Application.Context;
        return context.Resources?.Configuration?.FontScale ?? 1.0;
    }
}
