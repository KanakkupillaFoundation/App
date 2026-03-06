using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for generating financial reports and summaries.
/// </summary>
public interface IReportService
{
    /// <summary>
    /// Generates a monthly financial report with income, expense, savings rate,
    /// and category breakdown.
    /// </summary>
    Task<MonthlyReportDto> GetMonthlyReportAsync(
        int year, int month, CancellationToken ct = default);

    /// <summary>
    /// Returns monthly reports for a range of months (for trend charts).
    /// </summary>
    Task<IReadOnlyList<MonthlyReportDto>> GetMonthlyTrendAsync(
        int fromYear, int fromMonth,
        int toYear, int toMonth,
        CancellationToken ct = default);
}

