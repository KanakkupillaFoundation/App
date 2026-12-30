using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public class GoalProgressCalculatorTests
{
    private static Goal CreateGoal(
        decimal target = 100_000m, decimal saved = 0m,
        DateOnly? targetDate = null, DateTime? createdAt = null)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Emergency Fund",
            TargetAmount = target,
            SavedAmount = saved,
            Currency = Currency.INR,
            TargetDate = targetDate,
            CreatedAtUtc = createdAt ?? new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            StartDate = DateOnly.FromDateTime(
                createdAt ?? new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        };

    [Theory]
    [InlineData(100_000, 0, 0.0)]
    [InlineData(100_000, 50_000, 0.5)]
    [InlineData(100_000, 100_000, 1.0)]
    [InlineData(100_000, 150_000, 1.0)] // capped at 1.0
    public void GetCompletionPercentage_ReturnsCorrectValue(
        decimal target, decimal saved, double expected)
    {
        var goal = CreateGoal(target, saved);
        Assert.Equal(expected, GoalProgressCalculator.GetCompletionPercentage(goal), precision: 4);
    }

    [Fact]
    public void GetCompletionPercentage_ZeroTarget_ReturnsZero()
    {
        var goal = CreateGoal(0m, 50m);
        Assert.Equal(0.0, GoalProgressCalculator.GetCompletionPercentage(goal));
    }

    [Theory]
    [InlineData(100_000, 0, 100_000)]
    [InlineData(100_000, 60_000, 40_000)]
    [InlineData(100_000, 100_000, 0)]
    [InlineData(100_000, 150_000, 0)] // over-saved returns 0
    public void GetRemainingAmount_ReturnsCorrectValue(
        decimal target, decimal saved, decimal expected)
    {
        var goal = CreateGoal(target, saved);
        Assert.Equal(expected, GoalProgressCalculator.GetRemainingAmount(goal));
    }

    [Fact]
    public void GetRequiredDailySavings_WithTargetDate_ReturnsCorrectRate()
    {
        var goal = CreateGoal(100_000m, 0m, targetDate: new DateOnly(2025, 4, 11));
        var today = new DateOnly(2025, 1, 1);

        var daily = GoalProgressCalculator.GetRequiredDailySavings(goal, today);
        Assert.NotNull(daily);
        Assert.Equal(1000m, daily.Value); // 100,000 / 100 days
    }

    [Fact]
    public void GetRequiredDailySavings_NoTargetDate_ReturnsNull()
    {
        var goal = CreateGoal(100_000m, 0m, targetDate: null);
        Assert.Null(GoalProgressCalculator.GetRequiredDailySavings(goal, new DateOnly(2025, 6, 1)));
    }

    [Fact]
    public void GetRequiredDailySavings_DeadlinePassed_ReturnsNull()
    {
        var goal = CreateGoal(100_000m, 0m, targetDate: new DateOnly(2025, 1, 1));
        Assert.Null(GoalProgressCalculator.GetRequiredDailySavings(goal, new DateOnly(2025, 6, 1)));
    }

    [Fact]
    public void GetRequiredDailySavings_GoalMet_ReturnsZero()
    {
        var goal = CreateGoal(100_000m, 100_000m, targetDate: new DateOnly(2025, 12, 31));
        var daily = GoalProgressCalculator.GetRequiredDailySavings(goal, new DateOnly(2025, 6, 1));
        Assert.Equal(0m, daily);
    }

    [Fact]
    public void GetRequiredMonthlySavings_ReturnsApproximateMonthlyRate()
    {
        var goal = CreateGoal(100_000m, 0m, targetDate: new DateOnly(2025, 4, 11));
        var today = new DateOnly(2025, 1, 1);

        var monthly = GoalProgressCalculator.GetRequiredMonthlySavings(goal, today);
        Assert.NotNull(monthly);
        // 1000/day * 30.44 ≈ 30,440
        Assert.Equal(30440m, monthly.Value);
    }

    [Fact]
    public void IsOnTrack_AheadOfSchedule_ReturnsTrue()
    {
        var goal = CreateGoal(100_000m, 60_000m,
            targetDate: new DateOnly(2025, 12, 31),
            createdAt: new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Halfway through the year with 60% saved → on track
        Assert.True(GoalProgressCalculator.IsOnTrack(goal, new DateOnly(2025, 7, 1)));
    }

    [Fact]
    public void IsOnTrack_BehindSchedule_ReturnsFalse()
    {
        var goal = CreateGoal(100_000m, 10_000m,
            targetDate: new DateOnly(2025, 12, 31),
            createdAt: new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Halfway through the year with only 10% saved → behind
        Assert.False(GoalProgressCalculator.IsOnTrack(goal, new DateOnly(2025, 7, 1)));
    }

    [Fact]
    public void IsOnTrack_NoTargetDate_ReturnsTrue()
    {
        var goal = CreateGoal(100_000m, 0m, targetDate: null);
        Assert.True(GoalProgressCalculator.IsOnTrack(goal, new DateOnly(2025, 6, 1)));
    }

    [Fact]
    public void IsOnTrack_Completed_ReturnsTrue()
    {
        var goal = CreateGoal(100_000m, 100_000m, targetDate: new DateOnly(2025, 12, 31));
        goal.IsCompleted = true;
        Assert.True(GoalProgressCalculator.IsOnTrack(goal, new DateOnly(2025, 6, 1)));
    }

    [Theory]
    [InlineData("2025-06-01", GoalLifecycleState.NoDeadline, GoalAlertState.None)]
    [InlineData("2025-12-31", GoalLifecycleState.DueToday, GoalAlertState.DueToday)]
    [InlineData("2026-01-01", GoalLifecycleState.Overdue, GoalAlertState.Overdue)]
    public void LifecycleAndAlertState_AreDeterministic(
        string todayText,
        GoalLifecycleState lifecycle,
        GoalAlertState alert)
    {
        var goal = CreateGoal(
            targetDate: lifecycle == GoalLifecycleState.NoDeadline
                ? null
                : new DateOnly(2025, 12, 31));
        var today = DateOnly.Parse(todayText);

        Assert.Equal(lifecycle, GoalProgressCalculator.GetLifecycleState(goal, today));
        Assert.Equal(alert, GoalProgressCalculator.GetAlertState(goal, today));
    }

    [Fact]
    public void DueToday_RequiresTheRemainingAmountToday()
    {
        var today = new DateOnly(2025, 12, 31);
        var goal = CreateGoal(100_000m, 40_000m, today);

        Assert.Equal(60_000m, GoalProgressCalculator.GetRequiredDailySavings(goal, today));
        Assert.Equal(60_000m, GoalProgressCalculator.GetRequiredMonthlySavings(goal, today));
        Assert.False(GoalProgressCalculator.IsOnTrack(goal, today));
    }

    [Fact]
    public void BehindLinearPace_ProducesWarningState()
    {
        var goal = CreateGoal(
            100_000m,
            10_000m,
            new DateOnly(2025, 12, 31),
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(
            GoalAlertState.BehindSchedule,
            GoalProgressCalculator.GetAlertState(goal, new DateOnly(2025, 7, 1)));
    }
}
