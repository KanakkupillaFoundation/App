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
    bool IsCompleted);

