using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class BudgetRepository : IBudgetRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;

    public BudgetRepository(KanakkupillaDbContext context, TimeProvider timeProvider)
    {
        _context = context;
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
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Budget budget, CancellationToken ct = default)
    {
        budget.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.Budgets.Update(budget);
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var budget = await _context.Budgets.FindAsync([id], ct);
        if (budget is not null)
        {
            _context.Budgets.Remove(budget);
            await _context.SaveChangesAsync(ct);
        }
    }
}
