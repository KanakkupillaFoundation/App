using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for budget management and status calculations.
/// </summary>
public interface IBudgetService
{
    Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default);
    Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default);

    Task<Guid> AddAsync(
        string category, decimal limitAmount,
        Frequency frequency = Frequency.Monthly,
        Currency currency = Currency.INR,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        CancellationToken ct = default);

    Task UpdateAsync(
        Guid id, decimal limitAmount,
        Frequency frequency,
        DateOnly? endDate = null,
        CancellationToken ct = default);

    /// <summary>Archives the budget and preserves its immutable revision history.</summary>
    Task ArchiveAsync(Guid id, CancellationToken ct = default);
}
