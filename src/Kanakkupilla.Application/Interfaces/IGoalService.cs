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
    Task<IReadOnlyList<GoalRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<GoalContributionDto>> GetContributionHistoryAsync(
        Guid id,
        CancellationToken ct = default);

    Task<Guid> AddAsync(
        string name, decimal targetAmount,
        Currency currency = Currency.INR,
        DateOnly? targetDate = null,
        string? iconKey = null,
        decimal manualSavedAmount = 0m,
        CancellationToken ct = default);

    Task UpdateAsync(
        Guid id, string name, decimal targetAmount,
        DateOnly? targetDate = null,
        string? iconKey = null,
        decimal manualSavedAmount = 0m,
        CancellationToken ct = default);

    Task ArchiveAsync(Guid id, CancellationToken ct = default);
}
