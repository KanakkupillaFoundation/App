using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public class RecurrenceCalculatorTests
{
    [Theory]
    [InlineData(Frequency.Daily, 2025, 1, 2)]
    [InlineData(Frequency.Weekly, 2025, 1, 8)]
    [InlineData(Frequency.Biweekly, 2025, 1, 15)]
    [InlineData(Frequency.Monthly, 2025, 2, 1)]
    [InlineData(Frequency.Quarterly, 2025, 4, 1)]
    [InlineData(Frequency.HalfYearly, 2025, 7, 1)]
    [InlineData(Frequency.Yearly, 2026, 1, 1)]
    public void GetNextDate_ReturnsCorrectDate(Frequency freq, int year, int month, int day)
    {
        var current = new DateOnly(2025, 1, 1);
        var next = RecurrenceCalculator.GetNextDate(current, freq);
        Assert.Equal(new DateOnly(year, month, day), next);
    }

    [Fact]
    public void GetNextDate_OneTime_ReturnsMaxValue()
    {
        var next = RecurrenceCalculator.GetNextDate(new DateOnly(2025, 1, 1), Frequency.OneTime);
        Assert.Equal(DateOnly.MaxValue, next);
    }

    [Fact]
    public void GetNextDate_Monthly_WithDayOfMonth_SnapsToDay()
    {
        var current = new DateOnly(2025, 1, 15);
        var next = RecurrenceCalculator.GetNextDate(current, Frequency.Monthly, dayOfMonth: 5);
        Assert.Equal(new DateOnly(2025, 2, 5), next);
    }

    [Fact]
    public void GetNextDate_Monthly_DayOfMonth28_InFeb_CapsCorrectly()
    {
        var current = new DateOnly(2025, 1, 28);
        var next = RecurrenceCalculator.GetNextDate(current, Frequency.Monthly, dayOfMonth: 28);
        Assert.Equal(new DateOnly(2025, 2, 28), next);
    }

    [Fact]
    public void GetPendingOccurrences_DailyRule_ReturnsAllDays()
    {
        var rule = CreateRule(Frequency.Daily, new DateOnly(2025, 1, 1));
        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 5));

        Assert.Equal(5, occurrences.Count);
        Assert.Equal(new DateOnly(2025, 1, 1), occurrences[0]);
        Assert.Equal(new DateOnly(2025, 1, 5), occurrences[4]);
    }

    [Fact]
    public void GetPendingOccurrences_WithLastGenerated_SkipsPastDates()
    {
        var rule = CreateRule(Frequency.Daily, new DateOnly(2025, 1, 1));
        rule.LastGeneratedDate = new DateOnly(2025, 1, 3);

        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 7));

        Assert.Equal(4, occurrences.Count);
        Assert.Equal(new DateOnly(2025, 1, 4), occurrences[0]);
    }

    [Fact]
    public void GetPendingOccurrences_RespectsEndDate()
    {
        var rule = CreateRule(Frequency.Daily, new DateOnly(2025, 1, 1));
        rule.EndDate = new DateOnly(2025, 1, 3);

        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 10));

        Assert.Equal(3, occurrences.Count);
        Assert.Equal(new DateOnly(2025, 1, 3), occurrences[^1]);
    }

    [Fact]
    public void GetPendingOccurrences_MonthlyRule_ReturnsMonthlyDates()
    {
        var rule = CreateRule(Frequency.Monthly, new DateOnly(2025, 1, 1));
        rule.DayOfMonth = 1;

        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule, new DateOnly(2025, 1, 1), new DateOnly(2025, 6, 30));

        Assert.Equal(6, occurrences.Count);
        Assert.Equal(new DateOnly(2025, 1, 1), occurrences[0]);
        Assert.Equal(new DateOnly(2025, 6, 1), occurrences[5]);
    }

    [Fact]
    public void GetPendingOccurrences_EmptyRange_ReturnsEmpty()
    {
        var rule = CreateRule(Frequency.Monthly, new DateOnly(2025, 6, 1));

        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule, new DateOnly(2025, 1, 1), new DateOnly(2025, 5, 31));

        Assert.Empty(occurrences);
    }

    private static RecurringTransaction CreateRule(Frequency frequency, DateOnly startDate)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            Amount = 1000m,
            TransactionType = TransactionType.Expense,
            Category = "rent",
            Frequency = frequency,
            StartDate = startDate,
        };
}

