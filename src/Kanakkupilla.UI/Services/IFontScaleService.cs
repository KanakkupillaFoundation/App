namespace Kanakkupilla.UI.Services;

/// <summary>
/// Multiplies typography token values by the system font scale factor
/// and updates Application.Resources at runtime so DynamicResource picks up changes.
/// </summary>
public interface IFontScaleService
{
    /// <summary>Current effective scale (clamped 0.8–2.5).</summary>
    double CurrentScale { get; }

    /// <summary>
    /// Reads initial scale from IAccessibilityService and applies to all font tokens.
    /// Call once after ServiceProvider is built and Application.Resources exist.
    /// </summary>
    void Initialize();
}
