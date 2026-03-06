using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Resolves the current user's ID from the single-user repository.
/// Replaces the duplicated GetUserIdAsync pattern across services.
/// </summary>
public sealed class CurrentUserProvider : ICurrentUserProvider
{
    private readonly IUserRepository _userRepo;

    public CurrentUserProvider(IUserRepository userRepo)
    {
        _userRepo = userRepo;
    }

    public async Task<Guid?> GetUserIdAsync(CancellationToken ct = default)
    {
        var user = await _userRepo.GetAsync(ct);
        return user?.Id;
    }
}
