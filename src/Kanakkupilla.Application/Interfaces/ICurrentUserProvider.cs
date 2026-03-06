namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Provides the current user's identity.
/// Centralizes user ID retrieval that was previously duplicated across 5 services.
/// </summary>
public interface ICurrentUserProvider
{
    /// <summary>
    /// Returns the current user's ID, or null if no user profile exists (pre-onboarding).
    /// </summary>
    Task<Guid?> GetUserIdAsync(CancellationToken ct = default);
}

