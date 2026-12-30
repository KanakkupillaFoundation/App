using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for financial transactions.
/// </summary>
public interface ITransactionRepository
{
    Task<Transaction?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Transaction>> GetByAccountIdAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// Returns transactions within a date range with optional account, type, category, and text filters.
    /// </summary>
    Task<IReadOnlyList<Transaction>> GetByDateRangeAsync(
        Guid userId,
        DateOnly from,
        DateOnly to,
        Guid? accountId = null,
        TransactionType? type = null,
        string? category = null,
        string? searchText = null,
        CancellationToken ct = default);

    /// <summary>
    /// Returns expense transactions for a specific category within a date range.
    /// Used by <see cref="Kanakkupilla.Domain.Services.BudgetCalculationService"/>.
    /// </summary>
    Task<IReadOnlyList<Transaction>> GetExpensesByCategoryAsync(
        Guid userId,
        string category,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);

    Task<bool> ExistsForRecurringOccurrenceAsync(
        Guid recurringTransactionId,
        DateOnly transactionDate,
        CancellationToken ct = default);
    Task<Transaction?> GetLatestForRecurringRuleAsync(
        Guid recurringTransactionId,
        CancellationToken ct = default);
    Task<IReadOnlyList<Transaction>> GetRecurringByUserCreatedSinceAsync(
        Guid userId,
        DateTime sinceUtc,
        CancellationToken ct = default);

    Task AddAsync(Transaction transaction, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Returns spending totals grouped by category for a date range.
    /// Used for pie charts and spending breakdowns.
    /// </summary>
    Task<IReadOnlyList<(string Category, decimal Total)>> GetSpendingByCategoryAsync(
        Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
