using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class GoalRevisionRepository(KanakkupillaDbContext context,
    DatabaseRequestConnection? request = null) : IGoalRevisionRepository
{
    public async Task<IReadOnlyList<GoalRevision>> GetByGoalIdAsync(
        Guid goalId,
        CancellationToken ct = default)
        => await context.GoalRevisions.AsNoTracking()
            .Where(revision => revision.GoalId == goalId)
            .OrderBy(revision => revision.Sequence)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<GoalRevision>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await context.GoalRevisions.AsNoTracking()
            .Where(revision => revision.UserId == userId)
            .OrderBy(revision => revision.GoalId)
            .ThenBy(revision => revision.Sequence)
            .ToListAsync(ct);

    public async Task AddAsync(GoalRevision revision, CancellationToken ct = default)
    {
        await context.GoalRevisions.AddAsync(revision, ct);
        request?.RevalidateAtEffect();
        await context.SaveChangesAsync(ct);
    }
}
