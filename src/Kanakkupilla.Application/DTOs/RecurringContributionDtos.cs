using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record RecurringContributionDto(
    Guid Id,
    Guid TransactionId,
    Guid ScheduleId,
    bool IsInvestment,
    DateOnly OccurrenceDate,
    decimal Amount,
    Currency Currency,
    string? GoalName,
    decimal? GoalAmount,
    Currency? GoalCurrency,
    DateTime CreatedAtUtc);
