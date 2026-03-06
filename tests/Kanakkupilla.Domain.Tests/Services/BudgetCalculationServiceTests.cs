using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Domain.ValueObjects;

namespace Kanakkupilla.Domain.Tests.Services;

public class BudgetCalculationServiceTests
{
    private static Budget CreateBudget(
        string category = "food", decimal limit = 5000m,
        Frequency frequency = Frequency.Monthly, Currency currency = Currency.INR)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Category = category,
            LimitAmount = limit,
            Currency = currency,
            Frequency = frequency,
            StartDate = new DateOnly(2025, 1, 1),
        };

    private static Transaction CreateExpense(
        string category, decimal amount, DateOnly? date = null)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            Amount = amount,
            TransactionType = TransactionType.Expense,
            Category = category,
            TransactionDate = date ?? new DateOnly(2025, 1, 15),
        };

    [Fact]
    public void CalculateSpent_SumsMatchingExpenses()
    {
        var budget = CreateBudget("food", 5000m);
        var expenses = new[]
        {
            CreateExpense("food", 1000m),
            CreateExpense("food", 500m),
            CreateExpense("transport", 200m), // different category
        };

        var spent = BudgetCalculationService.CalculateSpent(budget, expenses);
        Assert.Equal(1500m, spent.Amount);
        Assert.Equal(Currency.INR, spent.Currency);
    }

    [Fact]
    public void CalculateSpent_CaseInsensitiveCategory()
    {
        var budget = CreateBudget("Food", 5000m);
        var expenses = new[] { CreateExpense("food", 1000m), CreateExpense("FOOD", 500m) };

        var spent = BudgetCalculationService.CalculateSpent(budget, expenses);
        Assert.Equal(1500m, spent.Amount);
    }

    [Fact]
    public void CalculateSpent_IgnoresIncomeTransactions()
    {
        var budget = CreateBudget("food", 5000m);
        var transactions = new[]
        {
            CreateExpense("food", 1000m),
            new Transaction
            {
                Id = Guid.NewGuid(), AccountId = Guid.NewGuid(),
                Amount = 500m, TransactionType = TransactionType.Income,
                Category = "food", TransactionDate = new DateOnly(2025, 1, 15),
            },
        };

        var spent = BudgetCalculationService.CalculateSpent(budget, transactions);
        Assert.Equal(1000m, spent.Amount);
    }

    [Fact]
    public void CalculateRemaining_ReturnsLimitMinusSpent()
    {
        var budget = CreateBudget("food", 5000m);
        var expenses = new[] { CreateExpense("food", 3000m) };

        var remaining = BudgetCalculationService.CalculateRemaining(budget, expenses);
        Assert.Equal(2000m, remaining.Amount);
    }

    [Fact]
    public void CalculateRemaining_OverBudget_ReturnsNegative()
    {
        var budget = CreateBudget("food", 5000m);
        var expenses = new[] { CreateExpense("food", 6000m) };

        var remaining = BudgetCalculationService.CalculateRemaining(budget, expenses);
        Assert.True(remaining.IsNegative);
        Assert.Equal(-1000m, remaining.Amount);
    }

    [Fact]
    public void CalculateUsagePercentage_ReturnsCorrectRatio()
    {
        var budget = CreateBudget("food", 5000m);
        var expenses = new[] { CreateExpense("food", 2500m) };

        var pct = BudgetCalculationService.CalculateUsagePercentage(budget, expenses);
        Assert.Equal(0.5, pct, precision: 4);
    }

    [Fact]
    public void CalculateUsagePercentage_ZeroLimit_ReturnsZero()
    {
        var budget = CreateBudget("food", 0m);
        var pct = BudgetCalculationService.CalculateUsagePercentage(budget, []);
        Assert.Equal(0.0, pct);
    }

    [Fact]
    public void GetCurrentPeriod_Daily_ReturnsSingleDay()
    {
        var budget = CreateBudget(frequency: Frequency.Daily);
        var today = new DateOnly(2025, 6, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(today, period.Start);
        Assert.Equal(today, period.End);
    }

    [Fact]
    public void GetCurrentPeriod_Monthly_ReturnsCurrentMonth()
    {
        var budget = CreateBudget(frequency: Frequency.Monthly);
        var today = new DateOnly(2025, 6, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 6, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 6, 30), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_Biweekly_ReturnsFourteenDayCycle()
    {
        var budget = CreateBudget(frequency: Frequency.Biweekly);
        // StartDate = 2025-01-01 (Wednesday). Day 10 = 2025-01-11 => cycle 0 (days 0–13)
        var today = new DateOnly(2025, 1, 11);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 1, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 1, 14), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_Quarterly_ReturnsIndianFYQuarter()
    {
        var budget = CreateBudget(frequency: Frequency.Quarterly);
        var today = new DateOnly(2025, 5, 10); // Indian FY Q1 (Apr-Jun)

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 4, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 6, 30), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_Quarterly_Q4_JanMar()
    {
        var budget = CreateBudget(frequency: Frequency.Quarterly);
        var today = new DateOnly(2026, 2, 15); // Indian FY Q4 (Jan-Mar)

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2026, 1, 1), period.Start);
        Assert.Equal(new DateOnly(2026, 3, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_HalfYearly_ReturnsIndianFYH1()
    {
        var budget = CreateBudget(frequency: Frequency.HalfYearly);
        var today = new DateOnly(2025, 9, 15); // Indian FY H1 (Apr-Sep)

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 4, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 9, 30), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_HalfYearly_ReturnsIndianFYH2()
    {
        var budget = CreateBudget(frequency: Frequency.HalfYearly);
        var today = new DateOnly(2025, 12, 10); // Indian FY H2 (Oct-Mar)

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 10, 1), period.Start);
        Assert.Equal(new DateOnly(2026, 3, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_HalfYearly_H2CrossYear()
    {
        var budget = CreateBudget(frequency: Frequency.HalfYearly);
        var today = new DateOnly(2026, 2, 15); // Indian FY H2 (Oct 2025-Mar 2026)

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 10, 1), period.Start);
        Assert.Equal(new DateOnly(2026, 3, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_Yearly_ReturnsCurrentYear()
    {
        var budget = CreateBudget(frequency: Frequency.Yearly);
        var today = new DateOnly(2025, 8, 1);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 1, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 12, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_OneTime_ReturnsStartDateToToday()
    {
        var budget = CreateBudget(frequency: Frequency.OneTime);
        var today = new DateOnly(2025, 6, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 1, 1), period.Start); // budget StartDate
        Assert.Equal(today, period.End);
    }
}
