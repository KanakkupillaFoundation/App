using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class SubscriptionRenewalRepository(KanakkupillaDbContext context,
    DatabaseRequestConnection? request = null)
    : ISubscriptionRenewalRepository
{
    public async Task<IReadOnlyList<SubscriptionRenewal>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await context.SubscriptionRenewals.AsNoTracking()
            .Where(renewal => renewal.UserId == userId)
            .OrderByDescending(renewal => renewal.OccurrenceDate)
            .ThenByDescending(renewal => renewal.RecordedAtUtc)
            .ThenByDescending(renewal => renewal.Id)
            .ToListAsync(ct);

    public Task<bool> ExistsForOccurrenceAsync(
        Guid subscriptionId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
        => context.SubscriptionRenewals.AsNoTracking().AnyAsync(
            renewal => renewal.SubscriptionId == subscriptionId &&
                renewal.OccurrenceDate == occurrenceDate,
            ct);

    public Task<bool> AnyForSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default)
        => context.SubscriptionRenewals.AsNoTracking().AnyAsync(
            renewal => renewal.SubscriptionId == subscriptionId,
            ct);

    public async Task AddAsync(SubscriptionRenewal renewal, CancellationToken ct = default)
    {
        await context.SubscriptionRenewals.AddAsync(renewal, ct);
        request?.RevalidateAtEffect();
        await context.SaveChangesAsync(ct);
    }
}
