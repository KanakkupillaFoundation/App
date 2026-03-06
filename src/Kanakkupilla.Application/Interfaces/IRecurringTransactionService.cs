using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for managing recurring transaction rules and generating transactions.
/// </summary>
public interface IRecurringTransactionService
{
    /// <summary>
    /// Generates all pending transactions for active recurring rules up to <paramref name="upToDate"/>.
    /// Should be called on app startup and periodically to catch up on missed days.
    /// </summary>
    Task<int> GeneratePendingTransactionsAsync(DateOnly upToDate, CancellationToken ct = default);

    Task<Guid> AddRuleAsync(
        Guid accountId, decimal amount, TransactionType type,
        string category, Frequency frequency,
        DateOnly startDate,
        string? note = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null,
        CancellationToken ct = default);

    Task UpdateRuleAsync(
        Guid id, decimal amount, string category,
        Frequency frequency, string? note = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null,
        CancellationToken ct = default);

    Task DeactivateRuleAsync(Guid id, CancellationToken ct = default);
    Task DeleteRuleAsync(Guid id, CancellationToken ct = default);
}

