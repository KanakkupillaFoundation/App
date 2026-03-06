using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for savings goal management and progress tracking.
/// </summary>
public interface IGoalService
{
    Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default);
    Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default);

    Task<Guid> AddAsync(
        string name, decimal targetAmount,
        Currency currency = Currency.INR,
        DateOnly? targetDate = null,
        string? iconKey = null,
        CancellationToken ct = default);

    Task UpdateAsync(
        Guid id, string name, decimal targetAmount,
        DateOnly? targetDate = null,
        string? iconKey = null,
        CancellationToken ct = default);

    /// <summary>Adds a contribution to the goal's saved amount.</summary>
    Task ContributeAsync(Guid id, decimal amount, CancellationToken ct = default);

    Task ArchiveAsync(Guid id, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

