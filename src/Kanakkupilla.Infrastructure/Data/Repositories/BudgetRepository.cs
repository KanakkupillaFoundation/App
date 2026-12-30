using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class BudgetRepository : IBudgetRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;
    private readonly TimeProvider _timeProvider;

    public BudgetRepository(KanakkupillaDbContext context, TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
        _timeProvider = timeProvider;
    }

    public async Task<Budget?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Budgets.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);

    public async Task<IReadOnlyList<Budget>> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Budgets.AsNoTracking()
            .Where(b => b.UserId == userId)
            .OrderBy(b => b.Category)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Budget>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Budgets.AsNoTracking()
            .Where(b => b.UserId == userId && b.IsActive)
            .OrderBy(b => b.Category)
            .ToListAsync(ct);

    public async Task<Budget?> GetByCategoryAsync(Guid userId, string category, CancellationToken ct = default)
        => await _context.Budgets.AsNoTracking()
            .FirstOrDefaultAsync(b => b.UserId == userId && b.Category == category && b.IsActive, ct);

    public async Task AddAsync(Budget budget, CancellationToken ct = default)
    {
        await _context.Budgets.AddAsync(budget, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Budget budget, CancellationToken ct = default)
    {
        budget.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var tracked = _context.Budgets.Local.FirstOrDefault(item => item.Id == budget.Id);
        if (tracked is not null && !ReferenceEquals(tracked, budget))
            _context.Entry(tracked).State = EntityState.Detached;

        var entry = _context.Attach(budget);
        entry.Property(item => item.LimitAmount).IsModified = true;
        entry.Property(item => item.Frequency).IsModified = true;
        entry.Property(item => item.EndDate).IsModified = true;
        entry.Property(item => item.IsActive).IsModified = true;
        entry.Property(item => item.LastModifiedAtUtc).IsModified = true;
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

}
