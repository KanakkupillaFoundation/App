using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for recurring transaction rules.
/// </summary>
public interface IRecurringTransactionRepository
{
    Task<RecurringTransaction?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<RecurringTransaction>> GetActiveByAccountIdAsync(Guid accountId, CancellationToken ct = default);
    Task<IReadOnlyList<RecurringTransaction>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Returns all active rules that have pending occurrences up to <paramref name="upToDate"/>.
    /// Used by the recurring transaction generation service.
    /// </summary>
    Task<IReadOnlyList<RecurringTransaction>> GetDueRulesAsync(DateOnly upToDate, CancellationToken ct = default);

    Task AddAsync(RecurringTransaction rule, CancellationToken ct = default);
    Task UpdateAsync(RecurringTransaction rule, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
