using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class TransactionRepository : ITransactionRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;

    public TransactionRepository(KanakkupillaDbContext context, TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
        ArgumentNullException.ThrowIfNull(timeProvider);
    }

    public async Task<Transaction?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Transactions.AsNoTracking()
            .Include(t => t.TransactionTags)
                .ThenInclude(transactionTag => transactionTag.Tag)
            .Include(t => t.LedgerEntries)
            .Include(t => t.Splits)
            .Include(t => t.StatementImportRows)
            .Include(t => t.StatementReviewDecisions)
                .ThenInclude(decision => decision.StatementImportRow)
            .Include(t => t.RecurringContribution)
            .Include(t => t.SubscriptionRenewal)
            .Include(t => t.LoanEmiServicingEvent)
            .Include(t => t.ReversalTransaction)
            .Include(t => t.ReplacementTransaction)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken ct = default)
        => await _context.Transactions
            .Include(t => t.TransactionTags)
                .ThenInclude(transactionTag => transactionTag.Tag)
            .Include(t => t.LedgerEntries)
            .Include(t => t.Splits)
            .Include(t => t.StatementImportRows)
            .Include(t => t.StatementReviewDecisions)
                .ThenInclude(decision => decision.StatementImportRow)
            .Include(t => t.RecurringContribution)
            .Include(t => t.SubscriptionRenewal)
            .Include(t => t.LoanEmiServicingEvent)
            .Include(t => t.ReversalTransaction)
            .Include(t => t.ReplacementTransaction)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<IReadOnlyList<Transaction>> GetByAccountIdAsync(Guid accountId, CancellationToken ct = default)
        => await _context.Transactions.AsNoTracking()
            .Include(transaction => transaction.Splits)
            .Include(transaction => transaction.StatementImportRows)
            .Include(transaction => transaction.StatementReviewDecisions)
                .ThenInclude(decision => decision.StatementImportRow)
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
        string? category = null,
        string? searchText = null,
        CancellationToken ct = default)
    {
        var query = _context.Transactions.AsNoTracking()
            .Include(transaction => transaction.TransactionTags)
                .ThenInclude(transactionTag => transactionTag.Tag)
            .Include(transaction => transaction.Splits)
            .Include(transaction => transaction.StatementImportRows)
            .Include(transaction => transaction.StatementReviewDecisions)
                .ThenInclude(decision => decision.StatementImportRow)
            .Include(transaction => transaction.RecurringContribution)
            .Include(transaction => transaction.SubscriptionRenewal)
            .Include(transaction => transaction.LoanEmiServicingEvent)
            .Include(transaction => transaction.ReversalTransaction)
            .Include(transaction => transaction.ReplacementTransaction)
            .Where(t => t.Account.UserId == userId
                && t.TransactionDate >= from
                && t.TransactionDate <= to);

        if (accountId.HasValue)
        {
            query = query.Where(t =>
                t.AccountId == accountId.Value ||
                (t.TransactionType == TransactionType.Transfer &&
                 t.TransferToAccountId == accountId.Value));
        }

        if (type.HasValue)
            query = query.Where(t => t.TransactionType == type.Value);

        if (!string.IsNullOrWhiteSpace(category))
        {
            var normalizedCategory = category.Trim().ToLower();
            query = query.Where(transaction =>
                transaction.Category.ToLower() == normalizedCategory ||
                transaction.Splits.Any(split => split.Category.ToLower() == normalizedCategory));
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var normalizedSearch = searchText.Trim().ToLower();
            query = query.Where(transaction =>
                transaction.Category.ToLower().Contains(normalizedSearch) ||
                transaction.Splits.Any(split => split.Category.ToLower().Contains(normalizedSearch)) ||
                (transaction.Note != null && transaction.Note.ToLower().Contains(normalizedSearch)) ||
                (transaction.CorrectionReason != null &&
                 transaction.CorrectionReason.ToLower().Contains(normalizedSearch)) ||
                transaction.Account.Name.ToLower().Contains(normalizedSearch) ||
                (transaction.TransferToAccount != null &&
                 transaction.TransferToAccount.Name.ToLower().Contains(normalizedSearch)) ||
                transaction.TransactionTags.Any(transactionTag =>
                    transactionTag.Tag.Name.ToLower().Contains(normalizedSearch)));
        }

        return await query
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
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
            .Include(transaction => transaction.Splits)
            .Where(t => t.Account.UserId == userId
                && !t.IsOpeningBalance
                && t.ReversalOfTransactionId == null
                && t.ReversalTransaction == null
                && t.TransactionType == TransactionType.Expense
                && (t.Category == category || t.Splits.Any(split => split.Category == category))
                && t.TransactionDate >= from
                && t.TransactionDate <= to)
            .OrderByDescending(t => t.TransactionDate)
            .ToListAsync(ct);
    }

    public Task<bool> ExistsForRecurringOccurrenceAsync(
        Guid recurringTransactionId,
        DateOnly transactionDate,
        CancellationToken ct = default)
        => _context.Transactions.AsNoTracking().AnyAsync(
            transaction =>
                transaction.RecurringTransactionId == recurringTransactionId &&
                transaction.TransactionDate == transactionDate,
            ct);

    public async Task<Transaction?> GetLatestForRecurringRuleAsync(
        Guid recurringTransactionId,
        CancellationToken ct = default)
        => await _context.Transactions.AsNoTracking()
            .Where(transaction => transaction.RecurringTransactionId == recurringTransactionId)
            .OrderByDescending(transaction => transaction.TransactionDate)
            .ThenByDescending(transaction => transaction.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<Transaction>> GetRecurringByUserCreatedSinceAsync(
        Guid userId,
        DateTime sinceUtc,
        CancellationToken ct = default)
        => await _context.Transactions.AsNoTracking()
            .Where(transaction => transaction.Account.UserId == userId
                && transaction.RecurringTransactionId.HasValue
                && transaction.CreatedAtUtc >= sinceUtc)
            .OrderByDescending(transaction => transaction.CreatedAtUtc)
            .ThenByDescending(transaction => transaction.Id)
            .ToListAsync(ct);

    public async Task AddAsync(Transaction transaction, CancellationToken ct = default)
    {
        await _context.Transactions.AddAsync(transaction, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var transaction = await _context.Transactions.FindAsync([id], ct);
        if (transaction is not null)
        {
            _context.Transactions.Remove(transaction);
            _request?.RevalidateAtEffect();
            await _context.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<(string Category, decimal Total)>> GetSpendingByCategoryAsync(
        Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var expenseQuery = _context.Transactions.AsNoTracking()
            .Where(t => t.Account.UserId == userId
                && t.ReversalOfTransactionId == null
                && t.ReversalTransaction == null
                && t.TransactionType == TransactionType.Expense
                && t.TransactionDate >= from
                && t.TransactionDate <= to);

        var unsplit = expenseQuery
            .Where(transaction => !transaction.Splits.Any())
            .Select(transaction => new { transaction.Category, transaction.Amount });
        var split = expenseQuery
            .SelectMany(transaction => transaction.Splits)
            .Select(allocation => new { allocation.Category, allocation.Amount });
        var results = await unsplit
            .Concat(split)
            .GroupBy(item => item.Category)
            .Select(group => new { Category = group.Key, Total = group.Sum(item => item.Amount) })
            .ToListAsync(ct);

        return results.Select(r => (r.Category, r.Total)).ToList();
    }
}
