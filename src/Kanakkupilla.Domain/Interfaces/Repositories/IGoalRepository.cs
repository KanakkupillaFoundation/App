using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for savings goals.
/// </summary>
public interface IGoalRepository
{
    Task<Goal?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Goal>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<Goal>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(Goal goal, CancellationToken ct = default);
    Task UpdateAsync(Goal goal, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

