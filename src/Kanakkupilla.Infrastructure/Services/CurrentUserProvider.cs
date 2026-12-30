using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Resolves the current user's identity and preferences from the single-user repository.
/// Replaces the duplicated GetUserIdAsync pattern across services.
/// </summary>
public sealed class CurrentUserProvider : ICurrentUserProvider
{
    private readonly IUserRepository _userRepo;

    public CurrentUserProvider(IUserRepository userRepo)
    {
        _userRepo = userRepo;
    }

    public async Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        var user = await _userRepo.GetAsync(ct);
        return new CurrentUserSnapshot(
            user?.Id,
            user?.PreferredCurrency ?? Currency.INR,
            user?.HasCompletedSetup ?? false);
    }

    public async Task<Guid?> GetUserIdAsync(CancellationToken ct = default)
    {
        var user = await _userRepo.GetAsync(ct);
        return user?.Id;
    }

    public async Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default)
    {
        var user = await _userRepo.GetAsync(ct);
        return user?.PreferredCurrency ?? Currency.INR;
    }
}
