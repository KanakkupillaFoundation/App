using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class SubscriptionHistoryRepository(KanakkupillaDbContext context,
    DatabaseRequestConnection? request = null) : ISubscriptionHistoryRepository
{
    public async Task<IReadOnlyList<SubscriptionPriceChange>> GetPriceHistoryByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await context.SubscriptionPriceChanges.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderBy(item => item.RecordedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SubscriptionLifecycleEvent>> GetLifecycleEventsByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await context.SubscriptionLifecycleEvents.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderBy(item => item.RecordedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(ct);

    public async Task AddPriceChangeAsync(
        SubscriptionPriceChange priceChange,
        CancellationToken ct = default)
    {
        await context.SubscriptionPriceChanges.AddAsync(priceChange, ct);
        request?.RevalidateAtEffect();
        await context.SaveChangesAsync(ct);
    }

    public async Task AddLifecycleEventAsync(
        SubscriptionLifecycleEvent lifecycleEvent,
        CancellationToken ct = default)
    {
        await context.SubscriptionLifecycleEvents.AddAsync(lifecycleEvent, ct);
        request?.RevalidateAtEffect();
        await context.SaveChangesAsync(ct);
    }
}
