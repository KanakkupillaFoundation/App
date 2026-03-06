using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class GoalRepository : IGoalRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;

    public GoalRepository(KanakkupillaDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<Goal?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct);

    public async Task<IReadOnlyList<Goal>> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .OrderByDescending(g => g.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Goal>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Goals.AsNoTracking()
            .Where(g => g.UserId == userId && !g.IsCompleted && !g.IsArchived)
            .OrderByDescending(g => g.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task AddAsync(Goal goal, CancellationToken ct = default)
    {
        await _context.Goals.AddAsync(goal, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Goal goal, CancellationToken ct = default)
    {
        goal.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.Goals.Update(goal);
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var goal = await _context.Goals.FindAsync([id], ct);
        if (goal is not null)
        {
            _context.Goals.Remove(goal);
            await _context.SaveChangesAsync(ct);
        }
    }
}
