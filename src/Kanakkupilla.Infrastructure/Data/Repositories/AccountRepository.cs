using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class AccountRepository : IAccountRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;

    public AccountRepository(KanakkupillaDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<Account?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task<IReadOnlyList<Account>> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.SortOrder)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Account>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId && !a.IsArchived)
            .OrderBy(a => a.SortOrder)
            .ToListAsync(ct);

    public async Task AddAsync(Account account, CancellationToken ct = default)
    {
        await _context.Accounts.AddAsync(account, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Account account, CancellationToken ct = default)
    {
        account.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.Accounts.Update(account);
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var account = await _context.Accounts.FindAsync([id], ct);
        if (account is not null)
        {
            _context.Accounts.Remove(account);
            await _context.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Calculates current balance: InitialBalance + Income + TransfersIn - Expense - TransfersOut.
    /// All amounts are stored as positive values; direction is determined by TransactionType.
    /// </summary>
    public async Task<decimal> GetCurrentBalanceAsync(Guid accountId, CancellationToken ct = default)
    {
        var account = await _context.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId, ct);

        if (account is null)
            return 0m;

        // Single query: compute net balance from all related transactions.
        // Income and transfers-in are credits; Expense and transfers-out are debits.
        var netMovement = await _context.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId || t.TransferToAccountId == accountId)
            .Select(t => new
            {
                // Credits: income on this account + transfers arriving into this account
                Credit = (t.AccountId == accountId && t.TransactionType == TransactionType.Income)
                      || (t.TransferToAccountId == accountId && t.TransactionType == TransactionType.Transfer)
                    ? t.Amount : 0m,
                // Debits: expenses on this account + transfers leaving this account
                Debit = (t.AccountId == accountId && t.TransactionType == TransactionType.Expense)
                     || (t.AccountId == accountId && t.TransactionType == TransactionType.Transfer)
                    ? t.Amount : 0m,
            })
            .SumAsync(t => t.Credit - t.Debit, ct);

        return account.InitialBalance + netMovement;
    }
}
