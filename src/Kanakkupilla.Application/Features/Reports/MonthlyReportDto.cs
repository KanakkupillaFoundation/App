using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

/// <summary>
/// Monthly financial summary for the dashboard and reports screen.
/// </summary>
public record MonthlyReportDto(
    int Year,
    int Month,
    Currency Currency,
    decimal TotalIncome,
    decimal TotalExpense,
    /// <summary>Net = TotalIncome - TotalExpense. Positive = surplus, negative = deficit.</summary>
    decimal NetAmount,
    /// <summary>Savings rate = Net / TotalIncome (0.0 to 1.0). Null if no income.</summary>
    double? SavingsRate,
    IReadOnlyList<CategorySummaryDto> SpendingByCategory,
    int TransactionCount,
    bool IsComplete = true,
    IReadOnlyList<Currency>? MissingExchangeRates = null,
    int ExcludedTransactionCount = 0,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);
