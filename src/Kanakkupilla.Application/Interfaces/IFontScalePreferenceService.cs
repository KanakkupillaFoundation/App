namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Persists the user's optional app text-size multiplier. The effective UI scale also follows the
/// operating system accessibility scale and is capped by the presentation layer.
/// </summary>
public interface IFontScalePreferenceService
{
    const double MinimumScale = 0.8;
    const double MaximumScale = 1.4;
    const double DefaultScale = 1.0;

    Task<double> GetScaleAsync(CancellationToken ct = default);
    Task SetScaleAsync(double scale, CancellationToken ct = default);
}
