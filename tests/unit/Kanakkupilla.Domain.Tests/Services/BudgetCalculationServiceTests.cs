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
    public void CalculateSpent_UsesOnlyMatchingSplitAllocation()
    {
        var budget = CreateBudget("food", 5000m);
        var expense = CreateExpense("split", 1_000m);
        expense.Splits.Add(new TransactionSplit
        {
            Id = Guid.NewGuid(),
            TransactionId = expense.Id,
            Category = "food",
            Amount = 650m,
            SortOrder = 0,
        });
        expense.Splits.Add(new TransactionSplit
        {
            Id = Guid.NewGuid(),
            TransactionId = expense.Id,
            Category = "transport",
            Amount = 350m,
            SortOrder = 1,
        });

        var spent = BudgetCalculationService.CalculateSpent(budget, [expense]);

        Assert.Equal(650m, spent.Amount);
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
    public void CalculateSpent_CrossCurrencyInputRequiresExplicitRatePath()
    {
        var budget = CreateBudget("food", 5_000m, currency: Currency.INR);
        var expense = CreateExpense("food", 10m);
        expense.Currency = Currency.USD;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            BudgetCalculationService.CalculateSpent(budget, [expense]));

        Assert.Contains("explicit exchange rates", exception.Message, StringComparison.OrdinalIgnoreCase);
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
    public void GetCurrentPeriod_Quarterly_RemainsAnchoredToStartDate()
    {
        var budget = CreateBudget(frequency: Frequency.Quarterly);
        var today = new DateOnly(2025, 5, 10);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 4, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 6, 30), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_Quarterly_CrossesYearFromAnchor()
    {
        var budget = CreateBudget(frequency: Frequency.Quarterly);
        var today = new DateOnly(2026, 2, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2026, 1, 1), period.Start);
        Assert.Equal(new DateOnly(2026, 3, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_HalfYearly_UsesStartDateAnchor()
    {
        var budget = CreateBudget(frequency: Frequency.HalfYearly);
        var today = new DateOnly(2025, 9, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 7, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 12, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_HalfYearly_UsesSecondAnchoredCycle()
    {
        var budget = CreateBudget(frequency: Frequency.HalfYearly);
        var today = new DateOnly(2025, 12, 10);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2025, 7, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 12, 31), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_HalfYearly_CrossesYearFromAnchor()
    {
        var budget = CreateBudget(frequency: Frequency.HalfYearly);
        var today = new DateOnly(2026, 2, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        Assert.Equal(new DateOnly(2026, 1, 1), period.Start);
        Assert.Equal(new DateOnly(2026, 6, 30), period.End);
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
    public void GetCurrentPeriod_OneTime_ReturnsFixedConfiguredRange()
    {
        var budget = CreateBudget(frequency: Frequency.OneTime);
        budget.EndDate = new DateOnly(2025, 6, 15);

        var period = BudgetCalculationService.GetCurrentPeriod(budget, new DateOnly(2028, 1, 1));
        Assert.Equal(new DateOnly(2025, 1, 1), period.Start);
        Assert.Equal(new DateOnly(2025, 6, 15), period.End);
    }

    [Fact]
    public void GetCurrentPeriod_MonthEndAnchor_DoesNotDriftAfterFebruary()
    {
        var budget = CreateBudget(frequency: Frequency.Monthly);
        budget.StartDate = new DateOnly(2025, 1, 31);

        var februaryPeriod = BudgetCalculationService.GetCurrentPeriod(
            budget,
            new DateOnly(2025, 2, 27));
        var marchPeriod = BudgetCalculationService.GetCurrentPeriod(
            budget,
            new DateOnly(2025, 3, 31));

        Assert.Equal(new DateRange(new DateOnly(2025, 1, 31), new DateOnly(2025, 2, 27)), februaryPeriod);
        Assert.Equal(new DateRange(new DateOnly(2025, 3, 31), new DateOnly(2025, 4, 29)), marchPeriod);
    }

    [Fact]
    public void GetCurrentPeriod_BeforeStartAndAfterEnd_UsesNearestConfiguredPeriod()
    {
        var budget = CreateBudget(frequency: Frequency.Weekly);
        budget.StartDate = new DateOnly(2025, 6, 10);
        budget.EndDate = new DateOnly(2025, 6, 20);

        var upcoming = BudgetCalculationService.GetCurrentPeriod(budget, new DateOnly(2025, 6, 1));
        var ended = BudgetCalculationService.GetCurrentPeriod(budget, new DateOnly(2025, 7, 1));

        Assert.Equal(new DateRange(new DateOnly(2025, 6, 10), new DateOnly(2025, 6, 16)), upcoming);
        Assert.Equal(new DateRange(new DateOnly(2025, 6, 17), new DateOnly(2025, 6, 20)), ended);
    }

    [Fact]
    public void GetPreviousPeriod_MonthEndAnchorReturnsImmediatelyPrecedingCycle()
    {
        var budget = CreateBudget(frequency: Frequency.Monthly);
        budget.StartDate = new DateOnly(2025, 1, 31);
        var current = BudgetCalculationService.GetCurrentPeriod(
            budget,
            new DateOnly(2025, 3, 31));

        var previous = BudgetCalculationService.GetPreviousPeriod(budget, current);

        Assert.Equal(
            new DateRange(new DateOnly(2025, 2, 28), new DateOnly(2025, 3, 30)),
            previous);
    }

    [Theory]
    [InlineData(Frequency.Monthly)]
    [InlineData(Frequency.OneTime)]
    public void GetPreviousPeriod_FirstOrOneTimePeriodReturnsNone(Frequency frequency)
    {
        var budget = CreateBudget(frequency: frequency);
        if (frequency == Frequency.OneTime)
            budget.EndDate = new DateOnly(2025, 1, 31);
        var current = BudgetCalculationService.GetCurrentPeriod(budget, budget.StartDate);

        Assert.Null(BudgetCalculationService.GetPreviousPeriod(budget, current));
    }

    [Theory]
    [InlineData(2025, 5, 31, 0, 0d)]
    [InlineData(2025, 6, 1, 1, 0.1d)]
    [InlineData(2025, 6, 5, 5, 0.5d)]
    [InlineData(2025, 6, 10, 10, 1d)]
    [InlineData(2025, 6, 11, 10, 1d)]
    public void GetPeriodProgress_UsesInclusiveClampedElapsedDays(
        int year,
        int month,
        int day,
        int expectedDays,
        double expectedPercentage)
    {
        var progress = BudgetCalculationService.GetPeriodProgress(
            new DateRange(new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 10)),
            new DateOnly(year, month, day));

        Assert.Equal(expectedDays, progress.ElapsedDays);
        Assert.Equal(10, progress.TotalDays);
        Assert.Equal(expectedPercentage, progress.ElapsedPercentage, precision: 6);
        Assert.Equal("category-budget-pacing-v1", BudgetCalculationService.PacingMethodVersion);
    }

    [Fact]
    public void CalculateSpending_ConvertsEachCurrencySubtotalIntoBudgetCurrency()
    {
        var budget = CreateBudget("food", 500m, currency: Currency.USD);
        var expenses = new[]
        {
            CreateExpense("food", 8_000m),
            CreateExpense("food", 800m),
        };
        expenses[0].Currency = Currency.INR;
        expenses[1].Currency = Currency.USD;

        var result = BudgetCalculationService.CalculateSpending(
            budget,
            expenses,
            new Dictionary<Currency, decimal> { [Currency.USD] = 80m });

        Assert.True(result.IsCurrencyComplete);
        Assert.Equal(900m, result.Spent.Amount);
        Assert.Empty(result.MissingExchangeRates);
    }

    [Fact]
    public void CalculateSpending_MissingRate_ReturnsExplicitIncompleteState()
    {
        var budget = CreateBudget("food", 500m, currency: Currency.INR);
        var expense = CreateExpense("food", 10m);
        expense.Currency = Currency.USD;

        var result = BudgetCalculationService.CalculateSpending(budget, [expense],
            new Dictionary<Currency, decimal>());

        Assert.False(result.IsCurrencyComplete);
        Assert.Equal(0m, result.Spent.Amount);
        Assert.Equal([Currency.USD], result.MissingExchangeRates);
    }

    [Theory]
    [InlineData(BudgetLifecycleState.Upcoming, true, 1.2, BudgetAlertState.None)]
    [InlineData(BudgetLifecycleState.Current, false, 1.2, BudgetAlertState.CurrencyIncomplete)]
    [InlineData(BudgetLifecycleState.Current, true, 0.79, BudgetAlertState.None)]
    [InlineData(BudgetLifecycleState.Current, true, 0.8, BudgetAlertState.NearLimit)]
    [InlineData(BudgetLifecycleState.Current, true, 1.0, BudgetAlertState.NearLimit)]
    [InlineData(BudgetLifecycleState.Current, true, 1.01, BudgetAlertState.OverBudget)]
    public void GetAlertState_UsesVersionedV1Thresholds(
        BudgetLifecycleState lifecycle,
        bool isCurrencyComplete,
        double usage,
        BudgetAlertState expected)
    {
        Assert.Equal(expected, BudgetCalculationService.GetAlertState(lifecycle, isCurrencyComplete, usage));
        Assert.Equal("category-budget-v1", BudgetCalculationService.MethodVersion);
    }
}
