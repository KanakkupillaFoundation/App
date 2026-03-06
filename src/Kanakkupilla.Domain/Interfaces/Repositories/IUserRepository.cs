using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for the single-user profile.
/// This is a single-user app — only one User record exists at any time.
/// </summary>
public interface IUserRepository
{
    /// <summary>Returns the single user profile, or null if not yet created.</summary>
    Task<User?> GetAsync(CancellationToken ct = default);

    Task AddAsync(User user, CancellationToken ct = default);
    Task UpdateAsync(User user, CancellationToken ct = default);
}

