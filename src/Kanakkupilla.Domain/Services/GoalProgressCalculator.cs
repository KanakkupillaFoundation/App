using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Services;

/// <summary>
/// Pure domain service for savings goal progress calculations.
/// No infrastructure dependencies — operates only on domain types.
/// </summary>
public static class GoalProgressCalculator
{
    /// <summary>
    /// Returns the completion percentage (0.0 to 1.0).
    /// Capped at 1.0 even if saved exceeds target.
    /// </summary>
    public static double GetCompletionPercentage(Goal goal)
    {
        if (goal.TargetAmount <= 0m) return 0.0;
        var ratio = (double)(goal.SavedAmount / goal.TargetAmount);
        return Math.Clamp(ratio, 0.0, 1.0);
    }

    /// <summary>
    /// Returns the remaining amount to reach the goal.
    /// Returns 0 if the goal is already met or exceeded.
    /// </summary>
    public static decimal GetRemainingAmount(Goal goal)
        => Math.Max(0m, goal.TargetAmount - goal.SavedAmount);

    /// <summary>
    /// Calculates the required daily savings rate to meet the goal by its target date.
    /// Returns null if no target date is set or the deadline has passed.
    /// </summary>
    public static decimal? GetRequiredDailySavings(Goal goal, DateOnly today)
    {
        if (goal.TargetDate is null) return null;

        var remaining = GetRemainingAmount(goal);
        if (remaining <= 0m) return 0m;

        var daysLeft = goal.TargetDate.Value.DayNumber - today.DayNumber;
        if (daysLeft <= 0) return null; // deadline passed

        return Math.Round(remaining / daysLeft, 2);
    }

    /// <summary>
    /// Calculates the required monthly savings rate to meet the goal by its target date.
    /// Uses 30.44 days/month average. Returns null if no target date or deadline passed.
    /// </summary>
    public static decimal? GetRequiredMonthlySavings(Goal goal, DateOnly today)
    {
        var daily = GetRequiredDailySavings(goal, today);
        if (daily is null) return null;

        // Average days per month = 365.25 / 12 ≈ 30.44
        return Math.Round(daily.Value * 30.44m, 2);
    }

    /// <summary>
    /// Returns true if the goal is on track to be met by its target date,
    /// given the current savings rate (average daily contribution since creation).
    /// </summary>
    public static bool IsOnTrack(Goal goal, DateOnly today)
    {
        if (goal.TargetDate is null || goal.IsCompleted) return true;

        var totalDays = goal.TargetDate.Value.DayNumber
                        - DateOnly.FromDateTime(goal.CreatedAtUtc.Date).DayNumber;
        if (totalDays <= 0) return false;

        var elapsedDays = today.DayNumber
                          - DateOnly.FromDateTime(goal.CreatedAtUtc.Date).DayNumber;
        if (elapsedDays <= 0) return true;

        var expectedProgress = (double)elapsedDays / totalDays;
        var actualProgress = GetCompletionPercentage(goal);

        return actualProgress >= expectedProgress;
    }
}

