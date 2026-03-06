using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.ValueObjects;

namespace Kanakkupilla.Domain.Services;

/// <summary>
/// Pure domain service for budget-related calculations.
/// No dependencies on infrastructure — operates only on domain types.
/// </summary>
public static class BudgetCalculationService
{
    /// <summary>
    /// Calculates how much of a budget has been spent in the current period.
    /// </summary>
    /// <param name="budget">The budget to evaluate.</param>
    /// <param name="expenses">Expense transactions in the budget's category for the current period.</param>
    /// <returns>Total spent as a <see cref="Money"/> value.</returns>
    public static Money CalculateSpent(Budget budget, IReadOnlyList<Transaction> expenses)
    {
        var total = expenses
            .Where(t => t.TransactionType == TransactionType.Expense
                        && t.Category.Equals(budget.Category, StringComparison.OrdinalIgnoreCase))
            .Sum(t => t.Amount);

        return new Money(total, budget.Currency);
    }

    /// <summary>
    /// Calculates remaining budget = limit - spent.
    /// Negative result means over-budget.
    /// </summary>
    public static Money CalculateRemaining(Budget budget, IReadOnlyList<Transaction> expenses)
    {
        var limit = new Money(budget.LimitAmount, budget.Currency);
        var spent = CalculateSpent(budget, expenses);
        return limit - spent;
    }

    /// <summary>
    /// Returns the percentage of budget used (0.0 to 1.0+).
    /// Values above 1.0 indicate over-budget.
    /// </summary>
    public static double CalculateUsagePercentage(Budget budget, IReadOnlyList<Transaction> expenses)
    {
        if (budget.LimitAmount == 0m) return 0.0;

        var spent = CalculateSpent(budget, expenses);
        return (double)(spent.Amount / budget.LimitAmount);
    }

    /// <summary>
    /// Determines the current period's date range for a budget based on its frequency.
    /// </summary>
    public static DateRange GetCurrentPeriod(Budget budget, DateOnly today)
    {
        return budget.Frequency switch
        {
            Frequency.Daily => new DateRange(today, today),
            Frequency.Weekly => GetCurrentCycleRange(budget.StartDate, today, 7),
            Frequency.Biweekly => GetCurrentCycleRange(budget.StartDate, today, 14),
            Frequency.Monthly => DateRange.ForMonth(today.Year, today.Month),
            Frequency.Quarterly => GetCurrentQuarterRange(today),
            Frequency.HalfYearly => GetCurrentHalfYearRange(today),
            Frequency.Yearly => DateRange.ForYear(today.Year),
            Frequency.OneTime => new DateRange(budget.StartDate, today),
            _ => throw new ArgumentOutOfRangeException(
                nameof(budget), budget.Frequency, "Unsupported budget frequency."),
        };
    }

    private static DateRange GetCurrentCycleRange(DateOnly budgetStart, DateOnly today, int cycleDays)
    {
        var daysSinceStart = today.DayNumber - budgetStart.DayNumber;
        var cycleNumber = daysSinceStart / cycleDays;
        var cycleStart = budgetStart.AddDays(cycleNumber * cycleDays);
        var cycleEnd = cycleStart.AddDays(cycleDays - 1);
        return new DateRange(cycleStart, cycleEnd);
    }

    /// <summary>
    /// Indian Financial Year quarters: Q1=Apr-Jun, Q2=Jul-Sep, Q3=Oct-Dec, Q4=Jan-Mar.
    /// </summary>
    private static DateRange GetCurrentQuarterRange(DateOnly today)
    {
        // Indian FY months offset: Apr=1, May=2, ..., Mar=12
        var fyMonth = (today.Month + 8) % 12 + 1;
        var quarterIndex = (fyMonth - 1) / 3;
        // Quarter start months in calendar order: Apr(4), Jul(7), Oct(10), Jan(1)
        var quarterStartMonth = quarterIndex switch
        {
            0 => 4,  // Q1: Apr
            1 => 7,  // Q2: Jul
            2 => 10, // Q3: Oct
            _ => 1,  // Q4: Jan
        };
        var year = quarterStartMonth <= 3 && today.Month >= 4
            ? today.Year + 1
            : quarterStartMonth >= 4 && today.Month <= 3
            ? today.Year - 1
            : today.Year;
        var start = new DateOnly(year, quarterStartMonth, 1);
        var end = start.AddMonths(3).AddDays(-1);
        return new DateRange(start, end);
    }

    /// <summary>
    /// Indian Financial Year halves: H1=Apr-Sep, H2=Oct-Mar.
    /// </summary>
    private static DateRange GetCurrentHalfYearRange(DateOnly today)
    {
        // H1: Apr-Sep, H2: Oct-Mar
        if (today.Month >= 4 && today.Month <= 9)
        {
            var start = new DateOnly(today.Year, 4, 1);
            var end = new DateOnly(today.Year, 9, 30);
            return new DateRange(start, end);
        }
        else
        {
            // Oct-Mar spans two calendar years
            var octYear = today.Month >= 10 ? today.Year : today.Year - 1;
            var start = new DateOnly(octYear, 10, 1);
            var end = new DateOnly(octYear + 1, 3, 31);
            return new DateRange(start, end);
        }
    }
}
