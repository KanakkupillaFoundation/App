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
    DateOnly PeriodEnd,
    DateOnly? ConfiguredEndDate = null,
    bool IsCurrencyComplete = true,
    IReadOnlyList<Currency>? MissingExchangeRates = null,
    BudgetLifecycleState LifecycleState = BudgetLifecycleState.Current,
    BudgetAlertState AlertState = BudgetAlertState.None,
    string CalculationMethodVersion = "category-budget-v1",
    int RevisionCount = 0,
    DateOnly? ConfiguredStartDate = null,
    BudgetPacingDto? Pacing = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record BudgetPacingDto(
    DateOnly AsOfDate,
    int ElapsedDays,
    int TotalDays,
    double ElapsedPercentage,
    string CalculationMethodVersion,
    BudgetPeriodComparisonDto? PreviousPeriod);

public sealed record BudgetPeriodComparisonDto(
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal SpentAmount,
    decimal? DifferenceFromCurrentAmount,
    bool IsCurrencyComplete,
    IReadOnlyList<Currency> MissingExchangeRates);

public record BudgetRevisionDto(
    Guid Id,
    int Sequence,
    BudgetRevisionKind RevisionKind,
    string Category,
    decimal LimitAmount,
    Currency Currency,
    Frequency Frequency,
    DateOnly StartDate,
    DateOnly? EndDate,
    bool IsActive,
    DateOnly EffectiveFromDate,
    DateTime RecordedAtUtc);
