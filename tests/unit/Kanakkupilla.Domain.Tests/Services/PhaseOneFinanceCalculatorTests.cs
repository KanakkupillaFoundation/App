using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public class PhaseOneFinanceCalculatorTests
{
    [Theory]
    [InlineData(1200, Frequency.Yearly, 100)]
    [InlineData(3000, Frequency.Quarterly, 1000)]
    [InlineData(1000, Frequency.Monthly, 1000)]
    public void ToMonthlyAmount_NormalizesRecurringCadences(
        decimal amount, Frequency frequency, decimal expected)
    {
        var result = PhaseOneFinanceCalculator.ToMonthlyAmount(amount, frequency);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(12000, 12, 1000)]
    [InlineData(3000, 3, 1000)]
    [InlineData(1000, 1, 1000)]
    public void ToMonthlyAmount_SupportsWorkbookEveryNMonths(decimal amount, int everyNMonths, decimal expected)
    {
        var result = PhaseOneFinanceCalculator.ToMonthlyAmount(amount, everyNMonths);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(12, Frequency.Daily, 1, 360)]
    [InlineData(12, Frequency.Weekly, 1, 52)]
    [InlineData(12, Frequency.Biweekly, 1, 26)]
    [InlineData(2000, Frequency.Monthly, 2, 1000)]
    [InlineData(3000, Frequency.Quarterly, 3, 1000)]
    [InlineData(5000, Frequency.OneTime, 0, 0)]
    public void ToMonthlyAmount_CombinesCalendarCadenceWithMonthInterval(
        decimal amount,
        Frequency frequency,
        int everyNMonths,
        decimal expected)
    {
        var result = PhaseOneFinanceCalculator.ToMonthlyAmount(amount, frequency, everyNMonths);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void EffectiveEveryNMonths_PreservesLegacyFrequencyWhenNewIntervalWasNotSet()
    {
        var months = PhaseOneFinanceCalculator.EffectiveEveryNMonths(1, Frequency.Yearly);

        Assert.Equal(12, months);
    }

    [Fact]
    public void IsActiveForSelectedMonth_UsesStartAndEndWindow()
    {
        var selectedMonth = new DateOnly(2026, 5, 1);

        Assert.True(PhaseOneFinanceCalculator.IsActiveForSelectedMonth(
            new DateOnly(2026, 1, 10),
            new DateOnly(2026, 5, 31),
            selectedMonth));
        Assert.False(PhaseOneFinanceCalculator.IsActiveForSelectedMonth(
            new DateOnly(2026, 6, 1),
            null,
            selectedMonth));
    }

    [Fact]
    public void ConvertToInr_UsesLocalEditableRates()
    {
        var result = PhaseOneFinanceCalculator.ConvertToInr(
            10m,
            Currency.USD,
            new Dictionary<Currency, decimal> { [Currency.USD] = 91.08m });

        Assert.Equal(910.80m, result);
    }

    [Fact]
    public void Convert_UsesSourceAndPreferredCurrencyRates()
    {
        var result = PhaseOneFinanceCalculator.Convert(
            10m,
            Currency.USD,
            Currency.EUR,
            new Dictionary<Currency, decimal>
            {
                [Currency.INR] = 1m,
                [Currency.USD] = 90m,
                [Currency.EUR] = 100m,
            });

        Assert.Equal(9m, result);
    }

    [Fact]
    public void GetMissingExchangeRates_RequiresOnlyCrossCurrencyRates()
    {
        var sameCurrency = PhaseOneFinanceCalculator.GetMissingExchangeRates(
            Currency.EUR,
            new Dictionary<Currency, decimal> { [Currency.INR] = 1m },
            [Currency.EUR]);
        var crossCurrency = PhaseOneFinanceCalculator.GetMissingExchangeRates(
            Currency.EUR,
            new Dictionary<Currency, decimal> { [Currency.INR] = 1m },
            [Currency.INR, Currency.USD]);

        Assert.Empty(sameCurrency);
        Assert.Equal([Currency.USD, Currency.EUR], crossCurrency);
    }

    [Fact]
    public void GetMissingExchangeRates_TreatsInrAsImplicitBaseRate()
    {
        var missing = PhaseOneFinanceCalculator.GetMissingExchangeRates(
            Currency.INR,
            new Dictionary<Currency, decimal> { [Currency.USD] = 91.08m },
            [Currency.USD]);

        Assert.Empty(missing);
    }

    [Fact]
    public void CalculateEmiFreedomMonths_UsesExtraMonthlyPayment()
    {
        var emi = new LoanEmi
        {
            OutstandingAmount = 120000m,
            EmiAmount = 10000m,
            RemainingMonths = 12,
        };

        var months = PhaseOneFinanceCalculator.CalculateEmiFreedomMonths(emi, 5000m);

        Assert.Equal(8, months);
    }

    [Fact]
    public void ProjectNetWorth_AppliesScenarioAdjustments()
    {
        var scenario = new WhatIfScenario
        {
            ProjectionMonths = 3,
            MonthlyIncomeChange = 1000m,
            MonthlyExpenseChange = 500m,
            OneTimeExpense = 2000m,
            ExtraSavings = 250m,
        };

        var points = PhaseOneFinanceCalculator.ProjectNetWorth(
            startingNetWorth: 10000m,
            monthlyIncome: 5000m,
            monthlyCommittedExpense: 3000m,
            scenario);

        Assert.Equal([10750m, 13500m, 16250m], points);
    }
}
