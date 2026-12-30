using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

/// <summary>
/// Deterministic Phase 1 calculations. No network and no AI.
/// </summary>
public static class PhaseOneFinanceCalculator
{
    public static decimal ToMonthlyAmount(decimal amount, Frequency frequency) => frequency switch
    {
        Frequency.Daily => amount * 30m,
        Frequency.Weekly => amount * 52m / 12m,
        Frequency.Biweekly => amount * 26m / 12m,
        Frequency.Monthly => amount,
        Frequency.Quarterly => amount / 3m,
        Frequency.HalfYearly => amount / 6m,
        Frequency.Yearly => amount / 12m,
        Frequency.OneTime => 0m,
        _ => 0m,
    };

    public static decimal ToYearlyAmount(decimal amount, Frequency frequency)
        => ToMonthlyAmount(amount, frequency) * 12m;

    public static int ToEveryNMonths(Frequency frequency) => frequency switch
    {
        Frequency.OneTime => 0,
        Frequency.Monthly => 1,
        Frequency.Quarterly => 3,
        Frequency.HalfYearly => 6,
        Frequency.Yearly => 12,
        Frequency.Weekly => 1,
        Frequency.Biweekly => 1,
        Frequency.Daily => 1,
        _ => 1,
    };

    public static Frequency ToNearestFrequency(int everyNMonths) => Math.Max(0, everyNMonths) switch
    {
        0 => Frequency.OneTime,
        1 => Frequency.Monthly,
        3 => Frequency.Quarterly,
        6 => Frequency.HalfYearly,
        12 => Frequency.Yearly,
        _ => Frequency.Monthly,
    };

    public static int NormalizeEveryNMonths(int everyNMonths)
        => everyNMonths <= 0 ? 0 : Math.Clamp(everyNMonths, 1, 120);

    public static int EffectiveEveryNMonths(int everyNMonths, Frequency frequency)
    {
        var normalized = NormalizeEveryNMonths(everyNMonths);
        if (normalized == 1 && frequency is not Frequency.Monthly)
            return ToEveryNMonths(frequency);

        return normalized;
    }

    public static decimal ToMonthlyAmount(decimal amount, int everyNMonths)
    {
        var normalized = NormalizeEveryNMonths(everyNMonths);
        return normalized == 0 ? 0m : amount / normalized;
    }

    public static decimal ToMonthlyAmount(
        decimal amount,
        Frequency frequency,
        int everyNMonths)
        => frequency is Frequency.Daily or Frequency.Weekly or Frequency.Biweekly or Frequency.OneTime
            ? ToMonthlyAmount(amount, frequency)
            : ToMonthlyAmount(amount, EffectiveEveryNMonths(everyNMonths, frequency));

    public static decimal ToYearlyAmount(decimal amount, int everyNMonths)
        => ToMonthlyAmount(amount, everyNMonths) * 12m;

    public static bool IsActiveForSelectedMonth(DateOnly? startDate, DateOnly? endDate, DateOnly selectedMonth)
    {
        var monthStart = new DateOnly(selectedMonth.Year, selectedMonth.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        return (startDate is null || startDate.Value <= monthEnd)
            && (endDate is null || endDate.Value >= monthStart);
    }

    public static decimal ConvertToInr(decimal amount, Currency currency, IReadOnlyDictionary<Currency, decimal> ratesToInr)
    {
        return TryConvert(amount, currency, Currency.INR, ratesToInr, out var converted)
            ? converted
            : 0m;
    }

    public static bool TryConvertToInr(
        decimal amount,
        Currency currency,
        IReadOnlyDictionary<Currency, decimal> ratesToInr,
        out decimal converted)
        => TryConvert(amount, currency, Currency.INR, ratesToInr, out converted);

    public static decimal Convert(
        decimal amount,
        Currency sourceCurrency,
        Currency targetCurrency,
        IReadOnlyDictionary<Currency, decimal> ratesToInr)
    {
        return TryConvert(amount, sourceCurrency, targetCurrency, ratesToInr, out var converted)
            ? converted
            : 0m;
    }

    public static bool TryConvert(
        decimal amount,
        Currency sourceCurrency,
        Currency targetCurrency,
        IReadOnlyDictionary<Currency, decimal> ratesToInr,
        out decimal converted)
    {
        if (sourceCurrency == targetCurrency)
        {
            converted = amount;
            return true;
        }

        if (TryGetRateToInr(sourceCurrency, ratesToInr, out var sourceRate)
            && TryGetRateToInr(targetCurrency, ratesToInr, out var targetRate))
        {
            converted = decimal.Round(amount * sourceRate / targetRate, 2, MidpointRounding.AwayFromZero);
            return true;
        }

        converted = 0m;
        return false;
    }

    public static IReadOnlyList<Currency> GetMissingExchangeRates(
        Currency targetCurrency,
        IReadOnlyDictionary<Currency, decimal> ratesToInr,
        IEnumerable<Currency> sourceCurrencies)
    {
        var missing = new HashSet<Currency>();
        foreach (var sourceCurrency in sourceCurrencies.Distinct())
        {
            if (sourceCurrency == targetCurrency)
                continue;

            if (!TryGetRateToInr(sourceCurrency, ratesToInr, out _))
                missing.Add(sourceCurrency);
            if (!TryGetRateToInr(targetCurrency, ratesToInr, out _))
                missing.Add(targetCurrency);
        }

        return missing.OrderBy(currency => currency).ToList();
    }

    private static bool TryGetRateToInr(
        Currency currency,
        IReadOnlyDictionary<Currency, decimal> ratesToInr,
        out decimal rate)
    {
        if (currency == Currency.INR)
        {
            rate = 1m;
            return true;
        }

        return ratesToInr.TryGetValue(currency, out rate) && rate > 0m;
    }

    public static DateOnly GetNextDueDate(int dueDay, DateOnly today)
    {
        var safeDay = Math.Clamp(dueDay, 1, 28);
        var candidate = new DateOnly(today.Year, today.Month, safeDay);
        return candidate >= today ? candidate : new DateOnly(today.AddMonths(1).Year, today.AddMonths(1).Month, safeDay);
    }

    public static int CalculateMonthsLeft(DateOnly? endDate, DateOnly today)
    {
        if (endDate is null)
            return 0;
        if (endDate.Value <= today)
            return 0;

        return ((endDate.Value.Year - today.Year) * 12) + endDate.Value.Month - today.Month + 1;
    }

    public static decimal GetMonthlyIncome(IEnumerable<IncomeSource> incomeSources)
        => incomeSources.Where(i => i.IsActive)
            .Sum(i => ToMonthlyAmount(i.Amount, i.Frequency));

    public static decimal GetMonthlyCommittedExpense(
        IEnumerable<LoanEmi> emis,
        IEnumerable<Subscription> subscriptions,
        IEnumerable<RecurringExpense> recurringExpenses)
    {
        var emiTotal = emis.Where(e => e.IsActive && !e.IsArchived).Sum(e => e.EmiAmount);
        var subscriptionTotal = subscriptions.Where(s => s.IsActive && !s.IsArchived)
            .Sum(s => ToMonthlyAmount(s.Amount, s.BillingFrequency));
        var recurringTotal = recurringExpenses.Where(e => e.IsActive && !e.IsArchived)
            .Sum(e => ToMonthlyAmount(e.Amount, e.Frequency));

        return emiTotal + subscriptionTotal + recurringTotal;
    }

    public static int CalculateEmiFreedomMonths(LoanEmi emi, decimal extraMonthlyPayment)
    {
        if (emi.OutstandingAmount <= 0m) return 0;

        var monthlyPayment = emi.EmiAmount + Math.Max(0m, extraMonthlyPayment);
        if (monthlyPayment <= 0m) return emi.RemainingMonths;

        return (int)Math.Ceiling(emi.OutstandingAmount / monthlyPayment);
    }

    public static IReadOnlyList<decimal> ProjectNetWorth(
        decimal startingNetWorth,
        decimal monthlyIncome,
        decimal monthlyCommittedExpense,
        WhatIfScenario? scenario = null)
    {
        var months = Math.Clamp(scenario?.ProjectionMonths ?? 12, 1, 120);
        var points = new List<decimal>(months);
        var current = startingNetWorth - Math.Max(0m, scenario?.OneTimeExpense ?? 0m);

        var monthlyNet = monthlyIncome - monthlyCommittedExpense
            + (scenario?.MonthlyIncomeChange ?? 0m)
            - (scenario?.MonthlyExpenseChange ?? 0m)
            + (scenario?.ExtraSavings ?? 0m);

        for (var month = 0; month < months; month++)
        {
            current += monthlyNet;
            points.Add(current);
        }

        return points;
    }
}
