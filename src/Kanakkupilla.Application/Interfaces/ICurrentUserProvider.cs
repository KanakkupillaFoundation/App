using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

public sealed record CurrentUserSnapshot(
    Guid? UserId,
    Currency PreferredCurrency,
    bool HasCompletedSetup);

/// <summary>
/// Provides the current user's identity and preferences.
/// Centralizes user retrieval that was previously duplicated across services.
/// </summary>
public interface ICurrentUserProvider
{
    /// <summary>
    /// Reads identity and dashboard startup preferences in one repository operation.
    /// </summary>
    Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns the current user's ID, or null if no user profile exists (pre-onboarding).
    /// </summary>
    Task<Guid?> GetUserIdAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns the current user's preferred currency, or <see cref="Currency.INR"/> as default
    /// if no user profile exists yet.
    /// </summary>
    Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default);
}
