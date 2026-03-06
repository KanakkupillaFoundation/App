using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

/// <summary>
/// Budget status for budget dashboard cards.
/// Combines static budget definition with calculated spending data.
/// </summary>
public record BudgetStatusDto(
    Guid Id,
    string Category,
    string CategoryDisplayName,
    decimal LimitAmount,
    decimal SpentAmount,
    decimal RemainingAmount,
    Currency Currency,
    Frequency Frequency,
    /// <summary>Percentage used: 0.0 to 1.0+. Values above 1.0 = over-budget.</summary>
    double UsagePercentage,
    DateOnly PeriodStart,
    DateOnly PeriodEnd);

