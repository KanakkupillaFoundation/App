namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Restores non-security app preferences without changing the local profile or financial data.
/// </summary>
public interface IUserPreferenceResetService
{
    Task ResetAsync(CancellationToken ct = default);
}
