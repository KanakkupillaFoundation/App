namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>
/// Platform abstraction for system accessibility settings.
/// Implemented by Android (Configuration.FontScale) and iOS (UIContentSizeCategory).
/// </summary>
public interface IAccessibilityService
{
    /// <summary>
    /// Current system font scale factor. 1.0 = default, up to 2.0+ on Android, 3.1+ on iOS.
    /// </summary>
    double FontScale { get; }

    /// <summary>
    /// Fired when the user changes system font size (e.g., via Settings → Display → Font Size).
    /// </summary>
    event Action<double>? FontScaleChanged;
}
