using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for savings goal management and progress tracking.
/// </summary>
public sealed class GoalService : IGoalService
{
    private readonly IGoalRepository _goalRepo;
    private readonly ICurrentUserProvider _currentUser;
    private readonly TimeProvider _timeProvider;

    public GoalService(IGoalRepository goalRepo, ICurrentUserProvider currentUser, TimeProvider timeProvider)
    {
        _goalRepo = goalRepo;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var goals = await _goalRepo.GetActiveByUserIdAsync(userId.Value, ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return goals.Select(g => MapToDto(g, today)).ToList();
    }

    public async Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default)
    {
        var goal = await _goalRepo.GetByIdAsync(id, ct);
        if (goal is null) return null;
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return MapToDto(goal, today);
    }

    public async Task<Guid> AddAsync(
        string name, decimal targetAmount,
        Currency currency = Currency.INR,
        DateOnly? targetDate = null,
        string? iconKey = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetAmount);

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

        var goal = new Goal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            TargetAmount = targetAmount,
            Currency = currency,
            TargetDate = targetDate,
            IconKey = iconKey,
        };

        await _goalRepo.AddAsync(goal, ct);
        return goal.Id;
    }

    public async Task UpdateAsync(
        Guid id, string name, decimal targetAmount,
        DateOnly? targetDate = null,
        string? iconKey = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetAmount);

        var goal = await _goalRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Goal {id} not found.");

        goal.Name = name;
        goal.TargetAmount = targetAmount;
        goal.TargetDate = targetDate;
        goal.IconKey = iconKey;

        await _goalRepo.UpdateAsync(goal, ct);
    }

    public async Task ContributeAsync(Guid id, decimal amount, CancellationToken ct = default)
    {
        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "Contribution must be positive.");

        var goal = await _goalRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Goal {id} not found.");

        goal.SavedAmount += amount;

        if (goal.SavedAmount >= goal.TargetAmount)
            goal.IsCompleted = true;

        await _goalRepo.UpdateAsync(goal, ct);
    }

    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var goal = await _goalRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Goal {id} not found.");

        goal.IsArchived = true;
        await _goalRepo.UpdateAsync(goal, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _goalRepo.DeleteAsync(id, ct);
    }

    private static GoalProgressDto MapToDto(Goal goal, DateOnly today)
    {
        var remaining = GoalProgressCalculator.GetRemainingAmount(goal);
        var completionPct = GoalProgressCalculator.GetCompletionPercentage(goal);
        var requiredMonthlySavings = GoalProgressCalculator.GetRequiredMonthlySavings(goal, today);
        var isOnTrack = GoalProgressCalculator.IsOnTrack(goal, today);

        return new GoalProgressDto(
            goal.Id,
            goal.Name,
            goal.TargetAmount,
            goal.SavedAmount,
            remaining,
            goal.Currency,
            completionPct,
            goal.TargetDate,
            goal.IconKey,
            isOnTrack,
            requiredMonthlySavings,
            goal.IsCompleted);
    }
}
