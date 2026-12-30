using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class GoalRepository : IGoalRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;
    private readonly TimeProvider _timeProvider;

    public GoalRepository(KanakkupillaDbContext context, TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
        _timeProvider = timeProvider;
    }

    public async Task<Goal?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct);

    public async Task<IReadOnlyList<Goal>> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .OrderByDescending(g => g.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Goal>> GetVisibleByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Goals.AsNoTracking()
            .Where(g => g.UserId == userId && !g.IsArchived)
            .OrderBy(g => g.IsCompleted)
            .ThenBy(g => g.TargetDate == null)
            .ThenBy(g => g.TargetDate)
            .ThenByDescending(g => g.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task AddAsync(Goal goal, CancellationToken ct = default)
    {
        await _context.Goals.AddAsync(goal, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Goal goal, CancellationToken ct = default)
    {
        goal.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var tracked = _context.Goals.Local.FirstOrDefault(g => g.Id == goal.Id);
        if (tracked is not null && !ReferenceEquals(tracked, goal))
            _context.Entry(tracked).State = EntityState.Detached;

        var entry = _context.Attach(goal);
        entry.Property(item => item.Name).IsModified = true;
        entry.Property(item => item.TargetAmount).IsModified = true;
        entry.Property(item => item.SavedAmount).IsModified = true;
        entry.Property(item => item.ManualSavedAmount).IsModified = true;
        entry.Property(item => item.TargetDate).IsModified = true;
        entry.Property(item => item.IconKey).IsModified = true;
        entry.Property(item => item.IsCompleted).IsModified = true;
        entry.Property(item => item.IsArchived).IsModified = true;
        entry.Property(item => item.LastModifiedAtUtc).IsModified = true;
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }
}
