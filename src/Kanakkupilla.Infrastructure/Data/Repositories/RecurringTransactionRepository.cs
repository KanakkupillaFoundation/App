using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class RecurringTransactionRepository : IRecurringTransactionRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;
    private readonly TimeProvider _timeProvider;

    public RecurringTransactionRepository(KanakkupillaDbContext context, TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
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

    public async Task<IReadOnlyList<RecurringTransaction>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await _context.RecurringTransactions.AsNoTracking()
            .Where(rule => rule.Account.UserId == userId)
            .OrderBy(rule => rule.CreatedAtUtc)
            .ThenBy(rule => rule.Id)
            .ToListAsync(ct);

    /// <summary>
    /// Returns active rules where:
    /// - the first occurrence is due, or
    /// - the last generated occurrence precedes both the requested date and the optional end date.
    /// Rules remain eligible after their end date until every occurrence through that date is generated.
    /// </summary>
    public async Task<IReadOnlyList<RecurringTransaction>> GetDueRulesAsync(
        DateOnly upToDate, CancellationToken ct = default)
        => await _context.RecurringTransactions
            .Where(r => r.IsActive
                && (!r.LastGeneratedDate.HasValue
                    ? r.StartDate <= upToDate &&
                      (!r.EndDate.HasValue || r.StartDate <= r.EndDate.Value)
                    : r.LastGeneratedDate.Value < upToDate &&
                      (!r.EndDate.HasValue || r.LastGeneratedDate.Value < r.EndDate.Value)))
            .ToListAsync(ct);

    public async Task AddAsync(RecurringTransaction rule, CancellationToken ct = default)
    {
        await _context.RecurringTransactions.AddAsync(rule, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(RecurringTransaction rule, CancellationToken ct = default)
    {
        rule.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var tracked = _context.RecurringTransactions.Local
            .FirstOrDefault(existing => existing.Id == rule.Id);
        if (tracked is not null && !ReferenceEquals(tracked, rule))
            _context.Entry(tracked).State = EntityState.Detached;
        _context.RecurringTransactions.Update(rule);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _context.RecurringTransactions.FindAsync([id], ct);
        if (rule is not null)
        {
            _context.RecurringTransactions.Remove(rule);
            _request?.RevalidateAtEffect();
            await _context.SaveChangesAsync(ct);
        }
    }
}
