#if INNVT_FRAMEWORK_LOCALSOURCE
using Innvt.Framework.Calendar.Core;
#endif
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public class RecurrenceCalculatorTests
{
    [Fact]
    public void GetNextUnskippedOccurrence_PreservesCustomMonthAnchorAcrossConsecutiveSkips()
    {
        var result = RecurrenceCalculator.GetNextUnskippedOccurrence(
            new DateOnly(2026, 1, 31),
            new DateOnly(2026, 1, 1),
            Frequency.Monthly,
            new HashSet<DateOnly>
            {
                new(2026, 1, 31),
                new(2026, 3, 31),
            },
            everyNMonths: 2,
            dayOfMonth: 31);

        Assert.Equal(new DateOnly(2026, 5, 31), result);
    }

    [Fact]
    public void GetNextUnskippedOccurrence_ReturnsNullWhenOneTimeOccurrenceWasSkipped()
    {
        var date = new DateOnly(2026, 7, 19);

        var result = RecurrenceCalculator.GetNextUnskippedOccurrence(
            date,
            date,
            Frequency.OneTime,
            new HashSet<DateOnly> { date });

        Assert.Null(result);
    }

    [Fact]
    public void GetNextOutstandingOccurrence_AdvancesAcrossRecordedAndSkippedEvidence()
    {
        var result = RecurrenceCalculator.GetNextOutstandingOccurrence(
            new DateOnly(2026, 1, 31),
            Frequency.Monthly,
            new HashSet<DateOnly>
            {
                new(2026, 1, 31),
                new(2026, 2, 28),
            },
            dayOfMonth: 31,
            endDate: new DateOnly(2026, 3, 31));

        Assert.Equal(new DateOnly(2026, 3, 31), result);
    }

    [Fact]
    public void GetNextOutstandingOccurrence_ReturnsNullWhenAllBoundedOccurrencesAreResolved()
    {
        var result = RecurrenceCalculator.GetNextOutstandingOccurrence(
            new DateOnly(2026, 7, 1),
            Frequency.Weekly,
            new HashSet<DateOnly>
            {
                new(2026, 7, 1),
                new(2026, 7, 8),
            },
            endDate: new DateOnly(2026, 7, 8));

        Assert.Null(result);
    }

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
    public void GetNextDate_Monthly_Day31_CapsThenReturnsToRequestedDay()
    {
        var february = RecurrenceCalculator.GetNextDate(
            new DateOnly(2025, 1, 31),
            Frequency.Monthly,
            dayOfMonth: 31);
        var march = RecurrenceCalculator.GetNextDate(
            february,
            Frequency.Monthly,
            dayOfMonth: 31);

        Assert.Equal(new DateOnly(2025, 2, 28), february);
        Assert.Equal(new DateOnly(2025, 3, 31), march);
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

    [Fact]
    public void GetPendingOccurrences_QueryWindowDoesNotShiftMonthlyAnchor()
    {
        var rule = CreateRule(Frequency.Monthly, new DateOnly(2026, 1, 5));
        rule.DayOfMonth = 5;

        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule,
            new DateOnly(2026, 1, 20),
            new DateOnly(2026, 3, 31));

        Assert.Equal(
            [new DateOnly(2026, 2, 5), new DateOnly(2026, 3, 5)],
            occurrences);
    }

    [Fact]
    public void GetPendingOccurrences_DailyRule_IncludesLeapDay()
    {
        var rule = CreateRule(Frequency.Daily, new DateOnly(2028, 2, 28));

        var occurrences = RecurrenceCalculator.GetPendingOccurrences(
            rule,
            new DateOnly(2028, 2, 28),
            new DateOnly(2028, 3, 1));

        Assert.Equal(
            new[] { new DateOnly(2028, 2, 28), new DateOnly(2028, 2, 29), new DateOnly(2028, 3, 1) },
            occurrences);
    }

    [Fact]
    public void GetNextOccurrence_WeeklyQueryPreservesOriginalWeekday()
    {
        var result = RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(2026, 7, 6),
            new DateOnly(2026, 7, 15),
            Frequency.Weekly);

        Assert.Equal(new DateOnly(2026, 7, 20), result);
    }

    [Fact]
    public void GetNextOccurrence_MonthEndRestoresRequestedDayAfterShortMonth()
    {
        var february = RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(2028, 1, 31),
            new DateOnly(2028, 2, 1),
            Frequency.Monthly,
            dayOfMonth: 31);
        var march = RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(2028, 1, 31),
            new DateOnly(2028, 3, 1),
            Frequency.Monthly,
            dayOfMonth: 31);

        Assert.Equal(new DateOnly(2028, 2, 29), february);
        Assert.Equal(new DateOnly(2028, 3, 31), march);
    }

    [Fact]
    public void GetNextOccurrence_CustomMonthIntervalRemainsAnchored()
    {
        var result = RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(2026, 1, 10),
            new DateOnly(2026, 6, 1),
            Frequency.Monthly,
            everyNMonths: 2,
            dayOfMonth: 10);

        Assert.Equal(new DateOnly(2026, 7, 10), result);
    }

    [Fact]
    public void GetNextOccurrence_ReturnsNullPastInclusiveEndDate()
    {
        var result = RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(2026, 1, 15),
            new DateOnly(2026, 7, 1),
            Frequency.Monthly,
            endDate: new DateOnly(2026, 6, 15));

        Assert.Null(result);
    }

    [Fact]
    public void GetNextOccurrence_OneTimePastAnchorReturnsNull()
    {
        var result = RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(2026, 7, 1),
            new DateOnly(2026, 7, 2),
            Frequency.OneTime);

        Assert.Null(result);
    }

    [Fact]
    public void GetNextOccurrence_RejectsNonPositiveCustomMonthInterval()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecurrenceCalculator.GetNextOccurrence(
                new DateOnly(2026, 7, 1),
                new DateOnly(2026, 7, 1),
                Frequency.Monthly,
                everyNMonths: 0));
    }

    [Theory]
    [InlineData(Frequency.Daily)]
    [InlineData(Frequency.Weekly)]
    [InlineData(Frequency.Biweekly)]
    [InlineData(Frequency.Monthly)]
    [InlineData(Frequency.Quarterly)]
    [InlineData(Frequency.HalfYearly)]
    [InlineData(Frequency.Yearly)]
    public void GetNextOccurrence_ExactCivilLimitsRemainValid(Frequency frequency)
    {
        Assert.Equal(DateOnly.MinValue,
            RecurrenceCalculator.GetNextOccurrence(DateOnly.MinValue, DateOnly.MinValue, frequency));
        Assert.Equal(DateOnly.MaxValue,
            RecurrenceCalculator.GetNextOccurrence(DateOnly.MaxValue, DateOnly.MaxValue, frequency));
    }

    [Theory]
    [InlineData(Frequency.Daily)]
    [InlineData(Frequency.Weekly)]
    [InlineData(Frequency.Biweekly)]
    [InlineData(Frequency.Monthly)]
    [InlineData(Frequency.Quarterly)]
    [InlineData(Frequency.HalfYearly)]
    [InlineData(Frequency.Yearly)]
    public void GetNextDate_RequiredNextDatePastMaximumStillThrows(Frequency frequency)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecurrenceCalculator.GetNextDate(DateOnly.MaxValue, frequency));
    }

    [Fact]
    public void MonthlyCurrentStepAndImmutableAnchorRemainDifferent()
    {
        var anchor = new DateOnly(2025, 1, 31);
        var february = RecurrenceCalculator.GetNextDate(anchor, Frequency.Monthly);
        var marchStep = RecurrenceCalculator.GetNextDate(february, Frequency.Monthly);
        var marchAnchor = RecurrenceCalculator.GetNextOccurrence(anchor, new DateOnly(2025, 3, 1), Frequency.Monthly);

        Assert.Equal(new DateOnly(2025, 2, 28), february);
        Assert.Equal(new DateOnly(2025, 3, 28), marchStep);
        Assert.Equal(new DateOnly(2025, 3, 31), marchAnchor);
    }

    [Fact]
    public void GetPendingOccurrences_RetainsCurrentSteppedMonthlyDates()
    {
        var rule = CreateRule(Frequency.Monthly, new DateOnly(2025, 1, 31));

        var result = RecurrenceCalculator.GetPendingOccurrences(rule, rule.StartDate, new DateOnly(2025, 3, 31));

        Assert.Equal(new[] { new DateOnly(2025, 1, 31), new DateOnly(2025, 2, 28), new DateOnly(2025, 3, 28) }, result);
    }

#if INNVT_FRAMEWORK_LOCALSOURCE
    [Fact]
    public void FinancialClampIsExplicitlyDifferentFromCalendarSkip()
    {
        var anchor = new DateOnly(2025, 1, 31);
        var skipped = CalendarCivilRecurrence.AnchorCandidate(anchor,
            new CalendarRecurrenceCadence(CalendarRecurrenceFrequency.Month, 1), 1, 31,
            CalendarInvalidDayPolicy.Skip);

        Assert.Null(skipped);
        Assert.Equal(new DateOnly(2025, 2, 28),
            RecurrenceCalculator.GetNextOccurrence(anchor, new DateOnly(2025, 2, 1), Frequency.Monthly));
    }
#endif

    [Fact]
    public void FinancialClampPreservesOriginalEndOfMonthAnchorAcrossShortAndLeapMonths()
    {
        var nonLeapAnchor = new DateOnly(2025, 1, 31);
        Assert.Equal(new DateOnly(2025, 2, 28),
            RecurrenceCalculator.GetNextOccurrence(nonLeapAnchor, new DateOnly(2025, 2, 1), Frequency.Monthly));
        Assert.Equal(new DateOnly(2025, 3, 31),
            RecurrenceCalculator.GetNextOccurrence(nonLeapAnchor, new DateOnly(2025, 3, 1), Frequency.Monthly));
        Assert.Equal(new DateOnly(2025, 4, 30),
            RecurrenceCalculator.GetNextOccurrence(nonLeapAnchor, new DateOnly(2025, 4, 1), Frequency.Monthly));

        var leapAnchor = new DateOnly(2024, 1, 31);
        Assert.Equal(new DateOnly(2024, 2, 29),
            RecurrenceCalculator.GetNextOccurrence(leapAnchor, new DateOnly(2024, 2, 1), Frequency.Monthly));
        Assert.Equal(new DateOnly(2024, 3, 31),
            RecurrenceCalculator.GetNextOccurrence(leapAnchor, new DateOnly(2024, 3, 1), Frequency.Monthly));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(32)]
    public void GetNextDate_RetainsLegacyIgnoredInvalidDay(int day)
    {
        Assert.Equal(new DateOnly(2025, 2, 28),
            RecurrenceCalculator.GetNextDate(new DateOnly(2025, 1, 31), Frequency.Monthly, day));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void GetNextOccurrence_StillRejectsInvalidDayForDailyRules(int day)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecurrenceCalculator.GetNextOccurrence(new DateOnly(2026, 8, 2), new DateOnly(2026, 8, 2),
                Frequency.Daily, dayOfMonth: day));
    }

    [Fact]
    public void BiweeklyQueryAndInclusiveEndRetainOriginalWeekday()
    {
        var anchor = new DateOnly(2026, 7, 6);
        var end = new DateOnly(2026, 7, 20);

        Assert.Equal(end, RecurrenceCalculator.GetNextOccurrence(anchor, new DateOnly(2026, 7, 15),
            Frequency.Biweekly, endDate: end));
        Assert.Null(RecurrenceCalculator.GetNextOccurrence(anchor, end.AddDays(1),
            Frequency.Biweekly, endDate: end));
    }

    [Theory]
    [InlineData(Frequency.Weekly, 9999, 12, 25)]
    [InlineData(Frequency.Biweekly, 9999, 12, 24)]
    [InlineData(Frequency.Monthly, 9999, 12, 1)]
    [InlineData(Frequency.Quarterly, 9999, 10, 1)]
    [InlineData(Frequency.HalfYearly, 9999, 7, 1)]
    [InlineData(Frequency.Yearly, 9999, 1, 1)]
    public void GetNextOccurrence_ValidExhaustedCadenceReturnsNoDate(
        Frequency frequency, int year, int month, int day)
    {
        Assert.Null(RecurrenceCalculator.GetNextOccurrence(
            new DateOnly(year, month, day), DateOnly.MaxValue, frequency));
    }

    [Fact]
    public void GetNextOccurrence_LargeValidIntervalIsExhaustionRatherThanInvalidInput()
    {
        Assert.Null(RecurrenceCalculator.GetNextOccurrence(DateOnly.MinValue, DateOnly.MinValue.AddDays(1),
            Frequency.Monthly, everyNMonths: int.MaxValue));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(9999, 12, 31)]
    public void GetPendingOccurrences_OneTimeHasOneActualRowEvenThroughMaximum(int year, int month, int day)
    {
        var anchor = new DateOnly(year, month, day);
        var rule = CreateRule(Frequency.OneTime, anchor);

        var result = RecurrenceCalculator.GetPendingOccurrences(rule, DateOnly.MinValue, DateOnly.MaxValue);

        Assert.Equal(new[] { anchor }, result);
    }

    [Theory]
    [InlineData(Frequency.Daily, 9999, 12, 30, 2, 9999, 12, 31)]
    [InlineData(Frequency.Weekly, 9999, 12, 24, 2, 9999, 12, 31)]
    [InlineData(Frequency.Monthly, 9999, 11, 30, 2, 9999, 12, 30)]
    [InlineData(Frequency.Quarterly, 9999, 10, 31, 1, 9999, 10, 31)]
    public void GetPendingOccurrences_RetainsFinalRealRowsBeforeCivilExhaustion(
        Frequency frequency, int year, int month, int day, int count, int lastYear, int lastMonth, int lastDay)
    {
        var anchor = new DateOnly(year, month, day);
        var rule = CreateRule(frequency, anchor);

        var result = RecurrenceCalculator.GetPendingOccurrences(rule, anchor, DateOnly.MaxValue);

        Assert.Equal(count, result.Count);
        Assert.Equal(anchor, result[0]);
        Assert.Equal(new DateOnly(lastYear, lastMonth, lastDay), result[^1]);
    }

    [Fact]
    public void GetPendingOccurrences_MaximumLastGeneratedDateIsAlreadyExhausted()
    {
        var rule = CreateRule(Frequency.Monthly, new DateOnly(9999, 11, 30));
        rule.LastGeneratedDate = DateOnly.MaxValue;

        Assert.Empty(RecurrenceCalculator.GetPendingOccurrences(rule, DateOnly.MinValue, DateOnly.MaxValue));
        Assert.Equal(DateOnly.MaxValue, rule.LastGeneratedDate);
    }

    [Theory]
    [InlineData((Frequency)99, null)]
    [InlineData(Frequency.Daily, 0)]
    [InlineData(Frequency.Monthly, 32)]
    public void GetPendingOccurrences_MaximumLastGeneratedDateDoesNotHideInvalidRule(
        Frequency frequency, int? day)
    {
        var rule = CreateRule(frequency, DateOnly.MinValue);
        rule.DayOfMonth = day;
        rule.LastGeneratedDate = DateOnly.MaxValue;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecurrenceCalculator.GetPendingOccurrences(rule, DateOnly.MinValue, DateOnly.MaxValue));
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
