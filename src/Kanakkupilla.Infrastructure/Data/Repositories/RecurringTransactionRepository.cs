using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class RecurringTransactionRepository : IRecurringTransactionRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;

    public RecurringTransactionRepository(KanakkupillaDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<RecurringTransaction?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.RecurringTransactions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<IReadOnlyList<RecurringTransaction>> GetActiveByAccountIdAsync(
        Guid accountId, CancellationToken ct = default)
        => await _context.RecurringTransactions.AsNoTracking()
            .Where(r => r.AccountId == accountId && r.IsActive)
            .ToListAsync(ct);

    /// <summary>
    /// Returns active rules where:
    /// - LastGeneratedDate is null (never generated) and StartDate ≤ upToDate, OR
    /// - LastGeneratedDate &lt; upToDate (have pending occurrences)
    /// AND EndDate is null or EndDate ≥ upToDate (rule hasn't expired).
    /// </summary>
    public async Task<IReadOnlyList<RecurringTransaction>> GetDueRulesAsync(
        DateOnly upToDate, CancellationToken ct = default)
        => await _context.RecurringTransactions.AsNoTracking()
            .Where(r => r.IsActive
                && (!r.EndDate.HasValue || r.EndDate.Value >= upToDate)
                && (!r.LastGeneratedDate.HasValue
                    ? r.StartDate <= upToDate
                    : r.LastGeneratedDate.Value < upToDate))
            .ToListAsync(ct);

    public async Task AddAsync(RecurringTransaction rule, CancellationToken ct = default)
    {
        await _context.RecurringTransactions.AddAsync(rule, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(RecurringTransaction rule, CancellationToken ct = default)
    {
        rule.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.RecurringTransactions.Update(rule);
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _context.RecurringTransactions.FindAsync([id], ct);
        if (rule is not null)
        {
            _context.RecurringTransactions.Remove(rule);
            await _context.SaveChangesAsync(ct);
        }
    }
}
