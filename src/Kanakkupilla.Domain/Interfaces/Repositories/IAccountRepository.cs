using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for user financial accounts.
/// </summary>
public interface IAccountRepository
{
    Task<Account?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Account>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<Account>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<bool> HasDependentsAsync(Guid accountId, CancellationToken ct = default);
    Task AddAsync(Account account, CancellationToken ct = default);
    Task UpdateAsync(Account account, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Calculates the current balance from the account's canonical credit and debit postings.
    /// </summary>
    Task<decimal> GetCurrentBalanceAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// Batch-computes current balances for multiple accounts in a single database round-trip.
    /// Returns a dictionary mapping account ID to its computed balance.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetCurrentBalancesAsync(
        IEnumerable<Guid> accountIds, CancellationToken ct = default);

    /// <summary>
    /// Computes the total balance across all active (non-archived) accounts for a user in one query.
    /// </summary>
    Task<decimal> GetTotalBalanceForUserAsync(Guid userId, CancellationToken ct = default);
}
