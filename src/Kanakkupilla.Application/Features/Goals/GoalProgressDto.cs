using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

/// <summary>
/// Goal progress for goal dashboard cards.
/// Combines static goal definition with calculated progress data.
/// </summary>
public record GoalProgressDto(
    Guid Id,
    string Name,
    decimal TargetAmount,
    decimal SavedAmount,
    decimal RemainingAmount,
    Currency Currency,
    /// <summary>Completion percentage: 0.0 to 1.0.</summary>
    double CompletionPercentage,
    DateOnly? TargetDate,
    string? IconKey,
    bool IsOnTrack,
    /// <summary>Required monthly savings to meet goal, or null if no target date.</summary>
    decimal? RequiredMonthlySavings,
    bool IsCompleted,
    decimal ManualSavedAmount = 0m,
    decimal RecordedContributionAmount = 0m,
    int ContributionCount = 0,
    DateOnly StartDate = default,
    GoalLifecycleState LifecycleState = GoalLifecycleState.Active,
    GoalAlertState AlertState = GoalAlertState.None,
    decimal? RequiredDailySavings = null,
    string CalculationMethodVersion = "goal-progress-v1",
    int RevisionCount = 0);

public sealed record GoalRevisionDto(
    Guid Id,
    int Sequence,
    GoalRevisionKind RevisionKind,
    string Name,
    decimal TargetAmount,
    decimal ManualSavedAmount,
    Currency Currency,
    DateOnly StartDate,
    DateOnly? TargetDate,
    string? IconKey,
    bool IsArchived,
    DateOnly EffectiveFromDate,
    DateTime RecordedAtUtc);

public sealed record GoalContributionDto(
    Guid Id,
    Guid TransactionId,
    DateOnly OccurrenceDate,
    decimal SourceAmount,
    Currency SourceCurrency,
    decimal GoalAmount,
    Currency GoalCurrency,
    string ScheduleKind,
    string? GoalNameSnapshot,
    decimal? SourceRateToInr,
    decimal? GoalRateToInr,
    DateTime RecordedAtUtc);
