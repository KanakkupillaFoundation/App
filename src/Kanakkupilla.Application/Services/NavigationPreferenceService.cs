using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class NavigationPreferenceService : INavigationPreferenceService
{
    private static readonly string[] DefaultSlots = ["dashboard", "accounts", "plan", "goals"];

    private readonly IUserRepository _users;
    private readonly TimeProvider _timeProvider;

    public NavigationPreferenceService(IUserRepository users, TimeProvider timeProvider)
    {
        _users = users;
        _timeProvider = timeProvider;
    }

    public async Task<NavigationLayoutDto> GetLayoutAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        var slots = Parse(user?.BottomNavigationLayout);
        return new NavigationLayoutDto(slots);
    }

    public async Task SaveLayoutAsync(IReadOnlyList<string> slotFeatureIds, CancellationToken ct = default)
    {
        var normalized = Normalize(slotFeatureIds);
        var user = await _users.GetAsync(ct);
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                DisplayName = "Local user",
                BottomNavigationLayout = string.Join("|", normalized),
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            };
            await _users.AddAsync(user, ct);
            return;
        }

        user.BottomNavigationLayout = string.Join("|", normalized);
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _users.UpdateAsync(user, ct);
    }

    private static IReadOnlyList<string> Parse(string? persisted)
    {
        if (string.IsNullOrWhiteSpace(persisted))
            return DefaultSlots;

        return Normalize(persisted.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static IReadOnlyList<string> Normalize(IReadOnlyList<string> featureIds)
    {
        var allowed = FeatureIds.AllBottomAssignable;
        var result = new List<string>(4);
        foreach (var featureId in featureIds)
        {
            var normalized = featureId.Trim().ToLowerInvariant();
            if (!allowed.Contains(normalized) || result.Contains(normalized))
                continue;

            result.Add(normalized);
            if (result.Count == 4)
                break;
        }

        foreach (var fallback in DefaultSlots)
        {
            if (result.Count == 4)
                break;
            if (!result.Contains(fallback))
                result.Add(fallback);
        }

        return result;
    }
}

