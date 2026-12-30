using System.Collections.Immutable;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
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
    private readonly IExchangeRateRepository _exchangeRates;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly IValuationExchangeRateSource? _valuationExchangeRates;

    public ReportService(
        ITransactionRepository transactionRepo,
        ICurrentUserProvider currentUser,
        IExchangeRateRepository exchangeRates,
        ICategoryPresentationService? categoryPresentation = null,
        IValuationExchangeRateSource? valuationExchangeRates = null)
    {
        _transactionRepo = transactionRepo;
        _currentUser = currentUser;
        _exchangeRates = exchangeRates;
        _categoryPresentation = categoryPresentation;
        _valuationExchangeRates = valuationExchangeRates;
    }

    public async Task<MonthlyReportDto> GetMonthlyReportAsync(
        int year, int month, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        var currency = await _currentUser.GetPreferredCurrencyAsync(ct);

        if (userId is null)
            return EmptyReport(year, month, currency);

        var rates = await GetRateSnapshotAsync(userId.Value, ct);
        return await BuildMonthlyReportAsync(year, month, userId.Value, currency, rates, ct);
    }

    private async Task<MonthlyReportDto> BuildMonthlyReportAsync(
        int year,
        int month,
        Guid userId,
        Currency currency,
        ValuationExchangeRateSnapshotDto rateSnapshot,
        CancellationToken ct)
    {
        var period = DateRange.ForMonth(year, month);
        var transactions = await _transactionRepo.GetByDateRangeAsync(
            userId, period.Start, period.End, ct: ct);
        var reportableTransactions = transactions
            .Where(transaction =>
                !transaction.IsOpeningBalance &&
                transaction.ReversalOfTransactionId is null &&
                transaction.ReversalTransaction is null)
            .ToList();
        var rates = rateSnapshot.RatesToInr;

        var converted = new List<(Transaction Transaction, decimal Amount)>();
        var missingRates = new HashSet<Currency>();
        var excludedTransactionCount = 0;
        foreach (var transaction in reportableTransactions.Where(transaction =>
                     transaction.TransactionType is TransactionType.Income or TransactionType.Expense))
        {
            if (TryConvert(transaction.Amount, transaction.Currency, currency, rates, out var convertedAmount, missingRates))
            {
                converted.Add((transaction, convertedAmount));
            }
            else
            {
                excludedTransactionCount++;
            }
        }

        var totalIncome = converted
            .Where(item => item.Transaction.TransactionType == TransactionType.Income)
            .Sum(item => item.Amount);

        var totalExpense = converted
            .Where(item => item.Transaction.TransactionType == TransactionType.Expense)
            .Sum(item => item.Amount);

        var net = totalIncome - totalExpense;
        double? savingsRate = totalIncome > 0 ? (double)(net / totalIncome) : null;

        var categoryTotals = converted
            .Where(item => item.Transaction.TransactionType == TransactionType.Expense)
            .SelectMany(item => ExpandCategoryAmounts(item.Transaction, item.Amount))
            .GroupBy(item => item.Category)
            .Select(group => new { Category = group.Key, Total = group.Sum(item => item.Amount) })
            .OrderByDescending(item => item.Total)
            .ThenBy(item => item.Category, StringComparer.Ordinal)
            .ToList();
        var grandTotal = categoryTotals.Sum(item => item.Total);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            [TransactionType.Expense],
            ct);

        var categoryDtos = categoryTotals
            .Select(item =>
            {
                var presentation = categories.Resolve(TransactionType.Expense, item.Category);
                return new CategorySummaryDto(
                    item.Category,
                    presentation.DisplayName,
                    item.Total,
                    currency,
                    grandTotal > 0 ? (double)(item.Total / grandTotal) : 0,
                    presentation.ColorStart,
                    presentation.ColorEnd);
            })
            .ToList();

        return new MonthlyReportDto(
            year, month, currency,
            totalIncome, totalExpense, net, savingsRate,
            categoryDtos,
            reportableTransactions.Count,
            excludedTransactionCount == 0,
            missingRates.OrderBy(value => value).ToList(),
            excludedTransactionCount,
            rateSnapshot.Provenance);
    }

    public async Task<IReadOnlyList<MonthlyReportDto>> GetMonthlyTrendAsync(
        int fromYear, int fromMonth,
        int toYear, int toMonth,
        CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        var currency = await _currentUser.GetPreferredCurrencyAsync(ct);
        var rateSnapshot = userId.HasValue ? await GetRateSnapshotAsync(userId.Value, ct) : null;
        var reports = new List<MonthlyReportDto>();
        var current = new DateOnly(fromYear, fromMonth, 1);
        var end = new DateOnly(toYear, toMonth, 1);

        while (current <= end)
        {
            var report = userId.HasValue && rateSnapshot is not null
                ? await BuildMonthlyReportAsync(current.Year, current.Month, userId.Value, currency, rateSnapshot, ct)
                : EmptyReport(current.Year, current.Month, currency);
            reports.Add(report);
            current = current.AddMonths(1);
        }

        return reports;
    }

    private async Task<ValuationExchangeRateSnapshotDto> GetRateSnapshotAsync(Guid userId, CancellationToken ct)
    {
        if (_valuationExchangeRates is not null)
            return await _valuationExchangeRates.GetSnapshotAsync(userId, ct);

        var rates = (await _exchangeRates.GetByUserIdAsync(userId, ct))
            .Where(rate => rate.IsActive && rate.RateToInr > 0m)
            .GroupBy(rate => rate.Currency)
            .ToImmutableDictionary(group => group.Key, group => group.First().RateToInr)
            .SetItem(Currency.INR, 1m);
        return new ValuationExchangeRateSnapshotDto(rates, ValuationExchangeRateProvenanceDto.Manual);
    }

    private static MonthlyReportDto EmptyReport(int year, int month, Currency currency = Currency.INR)
        => new(year, month, currency, 0m, 0m, 0m, null, [], 0);

    private static IEnumerable<(string Category, decimal Amount)> ExpandCategoryAmounts(
        Transaction transaction,
        decimal convertedAmount)
    {
        if (transaction.Splits.Count == 0)
        {
            yield return (transaction.Category, convertedAmount);
            yield break;
        }

        foreach (var split in transaction.Splits.OrderBy(split => split.SortOrder))
        {
            yield return (
                split.Category,
                convertedAmount * split.Amount / transaction.Amount);
        }
    }

    private static bool TryConvert(
        decimal amount,
        Currency source,
        Currency target,
        IReadOnlyDictionary<Currency, decimal> rates,
        out decimal converted,
        ISet<Currency> missingRates)
    {
        if (source == target)
        {
            converted = amount;
            return true;
        }

        var hasSource = rates.TryGetValue(source, out var sourceToInr);
        var hasTarget = rates.TryGetValue(target, out var targetToInr);
        if (!hasSource)
            missingRates.Add(source);
        if (!hasTarget)
            missingRates.Add(target);
        if (!hasSource || !hasTarget)
        {
            converted = 0m;
            return false;
        }

        converted = amount * sourceToInr / targetToInr;
        return true;
    }
}
