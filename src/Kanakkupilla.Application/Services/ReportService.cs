using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.ValueObjects;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for generating financial reports.
/// Aggregates transaction data into monthly summaries with category breakdowns.
/// </summary>
public sealed class ReportService : IReportService
{
    private readonly ITransactionRepository _transactionRepo;
    private readonly ICurrentUserProvider _currentUser;

    public ReportService(ITransactionRepository transactionRepo, ICurrentUserProvider currentUser)
    {
        _transactionRepo = transactionRepo;
        _currentUser = currentUser;
    }

    public async Task<MonthlyReportDto> GetMonthlyReportAsync(
        int year, int month, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null)
            return EmptyReport(year, month);

        var period = DateRange.ForMonth(year, month);
        var transactions = await _transactionRepo.GetByDateRangeAsync(
            userId.Value, period.Start, period.End, ct: ct);

        var totalIncome = transactions
            .Where(t => t.TransactionType == TransactionType.Income)
            .Sum(t => t.Amount);

        var totalExpense = transactions
            .Where(t => t.TransactionType == TransactionType.Expense)
            .Sum(t => t.Amount);

        var net = totalIncome - totalExpense;
        double? savingsRate = totalIncome > 0 ? (double)(net / totalIncome) : null;

        // Category breakdown (expenses only)
        var categoryTotals = await _transactionRepo.GetSpendingByCategoryAsync(
            userId.Value, period.Start, period.End, ct);

        var grandTotal = categoryTotals.Sum(c => c.Total);

        var categoryDtos = categoryTotals
            .OrderByDescending(c => c.Total)
            .Select(c =>
            {
                var theme = CategoryThemeConfig.GetTheme(c.Category);
                return new CategorySummaryDto(
                    c.Category,
                    theme.DisplayName,
                    c.Total,
                    Currency.INR,
                    grandTotal > 0 ? (double)(c.Total / grandTotal) : 0,
                    theme.GradientStart,
                    theme.GradientEnd);
            })
            .ToList();

        return new MonthlyReportDto(
            year, month, Currency.INR,
            totalIncome, totalExpense, net, savingsRate,
            categoryDtos, transactions.Count);
    }

    public async Task<IReadOnlyList<MonthlyReportDto>> GetMonthlyTrendAsync(
        int fromYear, int fromMonth,
        int toYear, int toMonth,
        CancellationToken ct = default)
    {
        var reports = new List<MonthlyReportDto>();
        var current = new DateOnly(fromYear, fromMonth, 1);
        var end = new DateOnly(toYear, toMonth, 1);

        while (current <= end)
        {
            var report = await GetMonthlyReportAsync(current.Year, current.Month, ct);
            reports.Add(report);
            current = current.AddMonths(1);
        }

        return reports;
    }

    private static MonthlyReportDto EmptyReport(int year, int month)
        => new(year, month, Currency.INR, 0m, 0m, 0m, null, [], 0);
}
