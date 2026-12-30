using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class PrivacyPresentationPreferenceService : IPrivacyPresentationPreferenceService
{
    private readonly IUserRepository _users;
    private readonly TimeProvider _timeProvider;

    public PrivacyPresentationPreferenceService(IUserRepository users, TimeProvider timeProvider)
    {
        _users = users;
        _timeProvider = timeProvider;
    }

    public async Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default)
        => (await _users.GetAsync(ct))?.AreAmountsHidden ?? false;

    public async Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                DisplayName = "Local user",
                AreAmountsHidden = hidden,
                CreatedAtUtc = now,
                LastModifiedAtUtc = now,
            };
            await _users.AddAsync(user, ct);
            return;
        }

        if (user.AreAmountsHidden == hidden)
            return;

        user.AreAmountsHidden = hidden;
        user.LastModifiedAtUtc = now;
        await _users.UpdateAsync(user, ct);
    }
}
