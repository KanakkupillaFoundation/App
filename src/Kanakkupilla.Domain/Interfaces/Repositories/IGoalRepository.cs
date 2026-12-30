using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for savings goals.
/// </summary>
public interface IGoalRepository
{
    Task<Goal?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Goal>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<Goal>> GetVisibleByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(Goal goal, CancellationToken ct = default);
    Task UpdateAsync(Goal goal, CancellationToken ct = default);
}

public interface IGoalRevisionRepository
{
    Task<IReadOnlyList<GoalRevision>> GetByGoalIdAsync(
        Guid goalId,
        CancellationToken ct = default);
    Task<IReadOnlyList<GoalRevision>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default);
    Task AddAsync(GoalRevision revision, CancellationToken ct = default);
}
