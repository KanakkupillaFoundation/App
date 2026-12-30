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
    public const string MethodVersion = "category-budget-v1";
    public const string PacingMethodVersion = "category-budget-pacing-v1";
    public const double NearLimitThreshold = 0.8d;

    /// <summary>
    /// Calculates how much of a budget has been spent in the current period.
    /// </summary>
    /// <param name="budget">The budget to evaluate.</param>
    /// <param name="expenses">Expense transactions in the budget's category for the current period.</param>
    /// <returns>Total spent as a <see cref="Money"/> value.</returns>
    public static Money CalculateSpent(Budget budget, IReadOnlyList<Transaction> expenses)
    {
        var applicableExpenses = expenses
            .Where(transaction => transaction.TransactionType == TransactionType.Expense)
            .Select(transaction => new
            {
                transaction.Currency,
                Amount = CalculateCategoryAmount(transaction, budget.Category),
            })
            .Where(item => item.Amount != 0m)
            .ToList();
        if (applicableExpenses.Any(item => item.Currency != budget.Currency))
        {
            throw new InvalidOperationException(
                "Cross-currency budgets require explicit exchange rates and CalculateSpending.");
        }

        return new Money(applicableExpenses.Sum(item => item.Amount), budget.Currency);
    }

    /// <summary>
    /// Calculates category spending in the budget currency. Category allocations are first
    /// aggregated by source currency, then each currency subtotal is converted once.
    /// </summary>
    public static BudgetSpendingResult CalculateSpending(
        Budget budget,
        IReadOnlyList<Transaction> expenses,
        IReadOnlyDictionary<Currency, decimal> ratesToInr)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(expenses);
        ArgumentNullException.ThrowIfNull(ratesToInr);

        var sourceTotals = expenses
            .Where(transaction => transaction.TransactionType == TransactionType.Expense)
            .Select(transaction => new
            {
                transaction.Currency,
                Amount = CalculateCategoryAmount(transaction, budget.Category),
            })
            .Where(item => item.Amount != 0m)
            .GroupBy(item => item.Currency)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var missingRates = PhaseOneFinanceCalculator.GetMissingExchangeRates(
            budget.Currency,
            ratesToInr,
            sourceTotals.Keys);

        if (missingRates.Count > 0)
        {
            return new BudgetSpendingResult(
                new Money(0m, budget.Currency),
                missingRates,
                false);
        }

        var total = sourceTotals.Sum(item =>
            PhaseOneFinanceCalculator.Convert(item.Value, item.Key, budget.Currency, ratesToInr));
        return new BudgetSpendingResult(
            new Money(decimal.Round(total, 2, MidpointRounding.AwayFromZero), budget.Currency),
            [],
            true);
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
        ArgumentNullException.ThrowIfNull(budget);
        if (!Enum.IsDefined(budget.Frequency))
        {
            throw new ArgumentOutOfRangeException(
                nameof(budget), budget.Frequency, "Unsupported budget frequency.");
        }
        if (budget.EndDate.HasValue && budget.EndDate.Value < budget.StartDate)
            throw new ArgumentException("Budget end date cannot precede its start date.", nameof(budget));

        if (budget.Frequency == Frequency.OneTime)
        {
            return new DateRange(
                budget.StartDate,
                budget.EndDate ?? budget.StartDate);
        }

        var referenceDate = today < budget.StartDate
            ? budget.StartDate
            : budget.EndDate.HasValue && today > budget.EndDate.Value
                ? budget.EndDate.Value
                : today;
        var period = budget.Frequency switch
        {
            Frequency.Daily => GetCurrentCycleRange(budget.StartDate, referenceDate, 1),
            Frequency.Weekly => GetCurrentCycleRange(budget.StartDate, referenceDate, 7),
            Frequency.Biweekly => GetCurrentCycleRange(budget.StartDate, referenceDate, 14),
            Frequency.Monthly => GetCurrentMonthCycleRange(budget.StartDate, referenceDate, 1),
            Frequency.Quarterly => GetCurrentMonthCycleRange(budget.StartDate, referenceDate, 3),
            Frequency.HalfYearly => GetCurrentMonthCycleRange(budget.StartDate, referenceDate, 6),
            Frequency.Yearly => GetCurrentMonthCycleRange(budget.StartDate, referenceDate, 12),
            _ => throw new ArgumentOutOfRangeException(
                nameof(budget), budget.Frequency, "Unsupported budget frequency."),
        };

        return budget.EndDate.HasValue && period.End > budget.EndDate.Value
            ? new DateRange(period.Start, budget.EndDate.Value)
            : period;
    }

    public static BudgetLifecycleState GetLifecycleState(Budget budget, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(budget);
        if (today < budget.StartDate)
            return BudgetLifecycleState.Upcoming;
        return budget.EndDate.HasValue && today > budget.EndDate.Value
            ? BudgetLifecycleState.Ended
            : BudgetLifecycleState.Current;
    }

    /// <summary>
    /// Resolves the immediately preceding anchored period. The first configured period and
    /// one-time budgets do not have a comparison period.
    /// </summary>
    public static DateRange? GetPreviousPeriod(Budget budget, DateRange currentPeriod)
    {
        ArgumentNullException.ThrowIfNull(budget);
        if (budget.Frequency == Frequency.OneTime || currentPeriod.Start <= budget.StartDate)
            return null;

        var previous = GetCurrentPeriod(budget, currentPeriod.Start.AddDays(-1));
        return previous.Start < currentPeriod.Start ? previous : null;
    }

    /// <summary>
    /// Calculates inclusive elapsed days for a period without predicting future spending.
    /// </summary>
    public static BudgetPeriodProgress GetPeriodProgress(DateRange period, DateOnly asOfDate)
    {
        var elapsedDays = asOfDate < period.Start
            ? 0
            : asOfDate > period.End
                ? period.TotalDays
                : asOfDate.DayNumber - period.Start.DayNumber + 1;

        return new BudgetPeriodProgress(
            elapsedDays,
            period.TotalDays,
            (double)elapsedDays / period.TotalDays);
    }

    public static BudgetAlertState GetAlertState(
        BudgetLifecycleState lifecycleState,
        bool isCurrencyComplete,
        double usagePercentage)
    {
        if (!isCurrencyComplete)
            return BudgetAlertState.CurrencyIncomplete;
        if (lifecycleState != BudgetLifecycleState.Current)
            return BudgetAlertState.None;
        if (usagePercentage > 1d)
            return BudgetAlertState.OverBudget;
        return usagePercentage >= NearLimitThreshold
            ? BudgetAlertState.NearLimit
            : BudgetAlertState.None;
    }

    private static DateRange GetCurrentCycleRange(DateOnly budgetStart, DateOnly today, int cycleDays)
    {
        var daysSinceStart = today.DayNumber - budgetStart.DayNumber;
        var cycleNumber = daysSinceStart / cycleDays;
        var cycleStart = budgetStart.AddDays(cycleNumber * cycleDays);
        var cycleEnd = cycleStart.AddDays(cycleDays - 1);
        return new DateRange(cycleStart, cycleEnd);
    }

    private static DateRange GetCurrentMonthCycleRange(
        DateOnly budgetStart,
        DateOnly today,
        int intervalMonths)
    {
        var monthOffset = ((today.Year - budgetStart.Year) * 12) + today.Month - budgetStart.Month;
        var cycle = Math.Max(0, monthOffset / intervalMonths);
        var cycleStart = GetAnchoredMonthDate(budgetStart, cycle * intervalMonths);
        if (cycleStart > today && cycle > 0)
        {
            cycle--;
            cycleStart = GetAnchoredMonthDate(budgetStart, cycle * intervalMonths);
        }

        var nextStart = GetAnchoredMonthDate(budgetStart, (cycle + 1) * intervalMonths);
        return new DateRange(cycleStart, nextStart.AddDays(-1));
    }

    private static DateOnly GetAnchoredMonthDate(DateOnly anchor, int monthOffset)
    {
        var targetMonth = new DateOnly(anchor.Year, anchor.Month, 1).AddMonths(monthOffset);
        return new DateOnly(
            targetMonth.Year,
            targetMonth.Month,
            Math.Min(anchor.Day, DateTime.DaysInMonth(targetMonth.Year, targetMonth.Month)));
    }

    private static decimal CalculateCategoryAmount(Transaction transaction, string category)
    {
        if (transaction.Splits.Count == 0)
        {
            return transaction.Category.Equals(category, StringComparison.OrdinalIgnoreCase)
                ? transaction.Amount
                : 0m;
        }

        return transaction.Splits
            .Where(split => split.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .Sum(split => split.Amount);
    }

}

public sealed record BudgetSpendingResult(
    Money Spent,
    IReadOnlyList<Currency> MissingExchangeRates,
    bool IsCurrencyComplete);

public sealed record BudgetPeriodProgress(
    int ElapsedDays,
    int TotalDays,
    double ElapsedPercentage);
