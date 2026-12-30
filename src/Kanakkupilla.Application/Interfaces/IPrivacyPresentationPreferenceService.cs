namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Persists the user's local-only financial presentation preference.
/// </summary>
public interface IPrivacyPresentationPreferenceService
{
    Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default);
    Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default);
}
