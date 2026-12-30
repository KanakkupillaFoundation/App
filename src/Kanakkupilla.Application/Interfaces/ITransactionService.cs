using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for transaction operations.
/// Orchestrates repository calls, DTO mapping, and cross-cutting concerns.
/// </summary>
public interface ITransactionService
{
    Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
        DateOnly from, DateOnly to,
        Guid? accountId = null,
        TransactionType? type = null,
        string? category = null,
        string? searchText = null,
        CancellationToken ct = default);

    Task<Guid> AddAsync(
        Guid accountId, decimal amount, TransactionType type,
        string category, DateOnly date,
        string? note = null,
        Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null,
        IReadOnlyList<TransactionSplitInput>? splits = null,
        CancellationToken ct = default);

    Task CorrectAsync(
        Guid id, Guid accountId, decimal amount, TransactionType type,
        string category, DateOnly date, string correctionReason,
        string? note = null,
        Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null,
        IReadOnlyList<TransactionSplitInput>? splits = null,
        CancellationToken ct = default);

    Task VoidAsync(Guid id, string reason, CancellationToken ct = default);

    /// <summary>
    /// Returns spending grouped by category for the given period.
    /// </summary>
    Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
        DateOnly from, DateOnly to, CancellationToken ct = default);
}
