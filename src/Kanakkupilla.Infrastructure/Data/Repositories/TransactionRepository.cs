using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class TransactionRepository : ITransactionRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;

    public TransactionRepository(KanakkupillaDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<Transaction?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Transactions.AsNoTracking()
            .Include(t => t.TransactionTags)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<IReadOnlyList<Transaction>> GetByAccountIdAsync(Guid accountId, CancellationToken ct = default)
        => await _context.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId)
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Transaction>> GetByDateRangeAsync(
        Guid userId,
        DateOnly from,
        DateOnly to,
        Guid? accountId = null,
        TransactionType? type = null,
        CancellationToken ct = default)
    {
        var query = _context.Transactions.AsNoTracking()
            .Where(t => t.Account.UserId == userId
                && t.TransactionDate >= from
                && t.TransactionDate <= to);

        if (accountId.HasValue)
            query = query.Where(t => t.AccountId == accountId.Value);

        if (type.HasValue)
            query = query.Where(t => t.TransactionType == type.Value);

        return await query
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.CreatedAtUtc)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Transaction>> GetExpensesByCategoryAsync(
        Guid userId,
        string category,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default)
    {
        return await _context.Transactions.AsNoTracking()
            .Where(t => t.Account.UserId == userId
                && t.TransactionType == TransactionType.Expense
                && t.Category == category
                && t.TransactionDate >= from
                && t.TransactionDate <= to)
            .OrderByDescending(t => t.TransactionDate)
            .ToListAsync(ct);
    }

    public async Task AddAsync(Transaction transaction, CancellationToken ct = default)
    {
        await _context.Transactions.AddAsync(transaction, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Transaction transaction, CancellationToken ct = default)
    {
        transaction.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.Transactions.Update(transaction);
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var transaction = await _context.Transactions.FindAsync([id], ct);
        if (transaction is not null)
        {
            _context.Transactions.Remove(transaction);
            await _context.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<(string Category, decimal Total)>> GetSpendingByCategoryAsync(
        Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var results = await _context.Transactions.AsNoTracking()
            .Where(t => t.Account.UserId == userId
                && t.TransactionType == TransactionType.Expense
                && t.TransactionDate >= from
                && t.TransactionDate <= to)
            .GroupBy(t => t.Category)
            .Select(g => new { Category = g.Key, Total = g.Sum(t => t.Amount) })
            .ToListAsync(ct);

        return results.Select(r => (r.Category, r.Total)).ToList();
    }
}
