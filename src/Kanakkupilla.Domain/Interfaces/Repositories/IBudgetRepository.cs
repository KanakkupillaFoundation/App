using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for budget rules.
/// </summary>
public interface IBudgetRepository
{
    Task<Budget?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Budget>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<Budget>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Returns the active budget for a specific category, if any.
    /// </summary>
    Task<Budget?> GetByCategoryAsync(Guid userId, string category, CancellationToken ct = default);

    Task AddAsync(Budget budget, CancellationToken ct = default);
    Task UpdateAsync(Budget budget, CancellationToken ct = default);
}

public interface IBudgetRevisionRepository
{
    Task<IReadOnlyList<BudgetRevision>> GetByBudgetIdAsync(
        Guid budgetId,
        CancellationToken ct = default);
    Task AddAsync(BudgetRevision revision, CancellationToken ct = default);
}
