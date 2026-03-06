using Foundation;
using Kanakkupilla.Application.Interfaces.Platform;
using UIKit;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>
/// Maps iOS UIContentSizeCategory to a numeric scale factor.
/// Listens to ContentSizeCategoryChangedNotification for runtime changes.
/// </summary>
public sealed class IosAccessibilityService : IAccessibilityService, IDisposable
{
    private double _fontScale;
    private NSObject? _observer;
    private bool _disposed;

    public double FontScale => Interlocked.CompareExchange(ref _fontScale, 0, 0);

    public event Action<double>? FontScaleChanged;

    public IosAccessibilityService()
    {
        _fontScale = ReadCurrentScale();

        _observer = NSNotificationCenter.DefaultCenter.AddObserver(
            UIApplication.ContentSizeCategoryChangedNotification,
            OnContentSizeCategoryChanged);
    }

    private void OnContentSizeCategoryChanged(NSNotification notification)
    {
        var newScale = ReadCurrentScale();
        var oldScale = Interlocked.CompareExchange(ref _fontScale, 0, 0);
        if (Math.Abs(newScale - oldScale) > 0.01)
        {
            Interlocked.Exchange(ref _fontScale, newScale);
            FontScaleChanged?.Invoke(newScale);
        }
    }

    private static double ReadCurrentScale()
    {
        var category = UIApplication.SharedApplication.PreferredContentSizeCategory?.ToString();
        return MapContentSizeToScale(category);
    }

    /// <summary>
    /// Maps UIContentSizeCategory string value to a numeric scale factor.
    /// Default (UICTContentSizeCategoryL) = 1.0. Accessibility sizes go up to 3.1.
    /// </summary>
    private static double MapContentSizeToScale(string? category)
    {
        // UIContentSizeCategory string values from Apple documentation
        return category switch
        {
            "UICTContentSizeCategoryXS" => 0.82,
            "UICTContentSizeCategoryS" => 0.88,
            "UICTContentSizeCategoryM" => 0.94,
            "UICTContentSizeCategoryL" => 1.0,       // Default
            "UICTContentSizeCategoryXL" => 1.12,
            "UICTContentSizeCategoryXXL" => 1.24,
            "UICTContentSizeCategoryXXXL" => 1.35,
            // Accessibility sizes
            "UICTContentSizeCategoryAccessibilityM" => 1.6,
            "UICTContentSizeCategoryAccessibilityL" => 1.9,
            "UICTContentSizeCategoryAccessibilityXL" => 2.35,
            "UICTContentSizeCategoryAccessibilityXXL" => 2.75,
            "UICTContentSizeCategoryAccessibilityXXXL" => 3.1,
            _ => 1.0,
        };
    }

    public void Dispose()
    {
        if (_disposed) return;

        if (_observer != null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(_observer);
            _observer = null;
        }

        _disposed = true;
    }
}
