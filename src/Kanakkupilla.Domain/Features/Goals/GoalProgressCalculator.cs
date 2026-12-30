using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

/// <summary>
/// Pure domain service for savings goal progress calculations.
/// No infrastructure dependencies — operates only on domain types.
/// </summary>
public static class GoalProgressCalculator
{
    public const string MethodVersion = "goal-progress-v1";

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
        if (daysLeft < 0) return null;
        if (daysLeft == 0) return remaining;

        return decimal.Round(remaining / daysLeft, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Calculates the required monthly savings rate to meet the goal by its target date.
    /// Uses 30.44 days/month average. Returns null if no target date or deadline passed.
    /// </summary>
    public static decimal? GetRequiredMonthlySavings(Goal goal, DateOnly today)
    {
        if (goal.TargetDate == today)
            return GetRemainingAmount(goal);

        var daily = GetRequiredDailySavings(goal, today);
        if (daily is null) return null;

        // Average days per month = 365.25 / 12 ≈ 30.44
        return decimal.Round(daily.Value * 30.44m, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Returns true if the goal is on track to be met by its target date,
    /// given the current savings rate (average daily contribution since creation).
    /// </summary>
    public static bool IsOnTrack(Goal goal, DateOnly today)
    {
        if (goal.TargetDate is null || GetRemainingAmount(goal) == 0m) return true;
        if (today >= goal.TargetDate.Value) return false;
        if (today <= goal.StartDate) return true;

        var totalDays = goal.TargetDate.Value.DayNumber
                        - goal.StartDate.DayNumber;
        if (totalDays <= 0) return false;

        var elapsedDays = today.DayNumber
                          - goal.StartDate.DayNumber;

        var expectedProgress = (double)elapsedDays / totalDays;
        var actualProgress = GetCompletionPercentage(goal);

        return actualProgress >= expectedProgress;
    }

    public static GoalLifecycleState GetLifecycleState(Goal goal, DateOnly today)
    {
        if (GetRemainingAmount(goal) == 0m)
            return GoalLifecycleState.Completed;
        if (!goal.TargetDate.HasValue)
            return GoalLifecycleState.NoDeadline;
        if (today > goal.TargetDate.Value)
            return GoalLifecycleState.Overdue;
        if (today == goal.TargetDate.Value)
            return GoalLifecycleState.DueToday;
        return GoalLifecycleState.Active;
    }

    public static GoalAlertState GetAlertState(Goal goal, DateOnly today)
        => GetLifecycleState(goal, today) switch
        {
            GoalLifecycleState.Overdue => GoalAlertState.Overdue,
            GoalLifecycleState.DueToday => GoalAlertState.DueToday,
            GoalLifecycleState.Active when !IsOnTrack(goal, today) => GoalAlertState.BehindSchedule,
            _ => GoalAlertState.None,
        };
}
