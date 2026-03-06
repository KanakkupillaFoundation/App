using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

/// <summary>
/// Spending summary for a single category. Used for pie charts and spending breakdowns.
/// </summary>
public record CategorySummaryDto(
    string CategoryKey,
    string CategoryDisplayName,
    decimal TotalAmount,
    Currency Currency,
    /// <summary>Percentage of total spending in the period (0.0 to 1.0).</summary>
    double Percentage,
    string GradientStart,
    string GradientEnd);

