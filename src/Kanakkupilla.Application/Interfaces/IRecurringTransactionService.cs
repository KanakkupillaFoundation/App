using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Legacy recurring-rule maintenance and batch materialization API.
/// It is retained for compatibility testing but is not registered in the production app.
/// </summary>
public interface IRecurringTransactionService
{
    /// <summary>
    /// Materializes pending transactions for an explicit maintenance caller.
    /// Production UI and startup paths must use <see cref="ICashFlowAutomationService"/> instead.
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
