using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class AccountRepository : IAccountRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly DatabaseRequestConnection? _request;

    public AccountRepository(KanakkupillaDbContext context, TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _timeProvider = timeProvider;
        _request = request;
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

    public async Task<bool> HasDependentsAsync(Guid accountId, CancellationToken ct = default)
    {
        if (await _context.Transactions.AsNoTracking().AnyAsync(
                transaction => (!transaction.IsOpeningBalance && transaction.AccountId == accountId) ||
                    transaction.TransferToAccountId == accountId,
                ct))
            return true;

        if (await _context.RecurringTransactions.AsNoTracking()
                .AnyAsync(rule => rule.AccountId == accountId, ct))
            return true;

        if (await _context.IncomeSources.AsNoTracking()
                .AnyAsync(income => income.CreditAccountId == accountId, ct))
            return true;

        if (await _context.LoanEmis.AsNoTracking()
                .AnyAsync(emi => emi.DebitAccountId == accountId, ct))
            return true;

        if (await _context.Subscriptions.AsNoTracking()
                .AnyAsync(subscription => subscription.DebitAccountId == accountId, ct))
            return true;

        if (await _context.RecurringExpenses.AsNoTracking()
                .AnyAsync(expense => expense.AccountId == accountId, ct))
            return true;

        if (await _context.RecurringInvestments.AsNoTracking()
                .AnyAsync(investment => investment.DebitAccountId == accountId, ct))
            return true;

        if (await _context.RecurringSavings.AsNoTracking()
                .AnyAsync(saving => saving.BankAccountId == accountId || saving.SourceAccountId == accountId, ct))
            return true;

        return await _context.SetupProgress.AsNoTracking()
            .AnyAsync(progress => progress.AccountId == accountId, ct);
    }

    public async Task AddAsync(Account account, CancellationToken ct = default)
    {
        await _context.Accounts.AddAsync(account, ct);
        await SynchronizeOpeningBalanceAsync(account, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Account account, CancellationToken ct = default)
    {
        account.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await SynchronizeOpeningBalanceAsync(account, ct);
        var tracked = _context.Accounts.Local.FirstOrDefault(item => item.Id == account.Id);
        if (tracked is not null && !ReferenceEquals(tracked, account))
            _context.Entry(tracked).State = EntityState.Detached;

        // Mark only the aggregate root. A detached account can retain stale navigation objects;
        // traversing that graph would conflict with the canonical opening transaction loaded above.
        _context.Entry(account).State = EntityState.Modified;
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var account = await _context.Accounts.FindAsync([id], ct);
        if (account is not null)
        {
            var openingBalance = await _context.Transactions
                .FirstOrDefaultAsync(transaction =>
                    transaction.AccountId == id && transaction.IsOpeningBalance,
                    ct);
            if (openingBalance is not null)
                _context.Transactions.Remove(openingBalance);
            _context.Accounts.Remove(account);
            _request?.RevalidateAtEffect();
            await _context.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Calculates current balance from canonical debit and credit ledger entries.
    /// </summary>
    public async Task<decimal> GetCurrentBalanceAsync(Guid accountId, CancellationToken ct = default)
    {
        var account = await _context.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId, ct);

        if (account is null)
            return 0m;

        var netMovement = await _context.LedgerEntries.AsNoTracking()
            .Where(entry => entry.AccountId == accountId)
            .SumAsync(
                entry => entry.Direction == LedgerDirection.Credit
                    ? entry.Amount
                    : -entry.Amount,
                ct);

        return netMovement;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, decimal>> GetCurrentBalancesAsync(
        IEnumerable<Guid> accountIds, CancellationToken ct = default)
    {
        var ids = accountIds.ToList();
        if (ids.Count == 0) return new Dictionary<Guid, decimal>();

        // Query 1: Confirm the requested accounts exist.
        var accounts = await _context.Accounts.AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .Select(a => a.Id)
            .ToListAsync(ct);

        // Query 2: aggregate canonical postings for every requested account.
        var movements = await _context.LedgerEntries.AsNoTracking()
            .Where(entry => ids.Contains(entry.AccountId))
            .GroupBy(entry => entry.AccountId)
            .Select(group => new
            {
                AccountId = group.Key,
                Net = group.Sum(entry =>
                    entry.Direction == LedgerDirection.Credit
                        ? entry.Amount
                        : -entry.Amount),
            })
            .ToListAsync(ct);

        var movementByAccount = movements.ToDictionary(item => item.AccountId, item => item.Net);

        var result = new Dictionary<Guid, decimal>(ids.Count);
        foreach (var accountId in accounts)
        {
            movementByAccount.TryGetValue(accountId, out var net);
            result[accountId] = net;
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<decimal> GetTotalBalanceForUserAsync(Guid userId, CancellationToken ct = default)
    {
        var activeAccounts = await _context.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId && !a.IsArchived)
            .Select(a => a.Id)
            .ToListAsync(ct);

        if (activeAccounts.Count == 0) return 0m;

        var balances = await GetCurrentBalancesAsync(activeAccounts, ct);

        return balances.Values.Sum();
    }

    private async Task SynchronizeOpeningBalanceAsync(Account account, CancellationToken ct)
    {
        var openingBalance = await _context.Transactions
            .Include(transaction => transaction.LedgerEntries)
            .FirstOrDefaultAsync(transaction =>
                transaction.AccountId == account.Id && transaction.IsOpeningBalance,
                ct);

        if (account.InitialBalance == 0m)
        {
            if (openingBalance is not null)
                _context.Transactions.Remove(openingBalance);
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (openingBalance is null)
        {
            openingBalance = OpeningBalanceTransactionFactory.Create(
                account,
                DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime),
                account.CreatedAtUtc);
            await _context.Transactions.AddAsync(openingBalance, ct);
            return;
        }

        OpeningBalanceTransactionFactory.Synchronize(openingBalance, account, now);
    }
}
