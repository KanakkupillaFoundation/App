using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class RecurringContributionScheduleCalculatorTests
{
    [Fact]
    public void MissingEarlierOccurrence_IsReturnedBeforeLaterRecordedRows()
    {
        var next = RecurringContributionScheduleCalculator.GetNextOutstanding(
            new DateOnly(2026, 1, 31),
            1,
            null,
            new HashSet<DateOnly>
            {
                new(2026, 1, 31),
                new(2026, 3, 31),
            });

        Assert.Equal(new DateOnly(2026, 2, 28), next);
    }

    [Fact]
    public void MonthEndAnchor_IsRestoredAfterFebruary()
    {
        var next = RecurringContributionScheduleCalculator.GetNextOutstanding(
            new DateOnly(2024, 1, 31),
            1,
            new DateOnly(2024, 3, 31),
            new HashSet<DateOnly>
            {
                new(2024, 1, 31),
                new(2024, 2, 29),
            });

        Assert.Equal(new DateOnly(2024, 3, 31), next);
    }

    [Fact]
    public void EndedFullyRecordedSchedule_HasNoOutstandingDate()
    {
        var next = RecurringContributionScheduleCalculator.GetNextOutstanding(
            new DateOnly(2026, 1, 1),
            2,
            new DateOnly(2026, 3, 1),
            new HashSet<DateOnly> { new(2026, 1, 1), new(2026, 3, 1) });

        Assert.Null(next);
    }

    [Fact]
    public void UnrecordedMaximumCivilDateRemainsOutstanding()
    {
        Assert.Equal(DateOnly.MaxValue, RecurringContributionScheduleCalculator.GetNextOutstanding(
            DateOnly.MaxValue, 1, DateOnly.MaxValue, new HashSet<DateOnly>()));
    }

    [Fact]
    public void RecordedMaximumCivilDateHasNoFollowingOccurrence()
    {
        var recorded = new HashSet<DateOnly> { DateOnly.MaxValue };

        Assert.Null(RecurringContributionScheduleCalculator.GetNextOutstanding(
            DateOnly.MaxValue, 1, DateOnly.MaxValue, recorded));
        Assert.Equal(new[] { DateOnly.MaxValue }, recorded);
    }

    [Fact]
    public void MinimumCivilAnchorRetainsRecordedEvidenceAndMonthlyInterval()
    {
        var recorded = new HashSet<DateOnly> { DateOnly.MinValue };

        Assert.Equal(new DateOnly(1, 2, 1), RecurringContributionScheduleCalculator.GetNextOutstanding(
            DateOnly.MinValue, 1, null, recorded));
        Assert.Equal(new[] { DateOnly.MinValue }, recorded);
    }

    [Fact]
    public void FullyRecordedTwelveThousandOccurrencePrefixRetainsSafetyLimit()
    {
        var anchor = new DateOnly(1, 1, 1);
        var recorded = Enumerable.Range(0, 12_000).Select(anchor.AddMonths).ToHashSet();

        Assert.Throws<InvalidOperationException>(() =>
            RecurringContributionScheduleCalculator.GetNextOutstanding(anchor, 1, null, recorded));
        Assert.Equal(12_000, recorded.Count);
    }

    [Fact]
    public void RecordedLastRepresentableMonthlyOccurrenceIsExhaustedWithoutChangingEvidence()
    {
        var anchor = new DateOnly(9999, 12, 1);
        var recorded = new HashSet<DateOnly> { anchor };

        Assert.Null(RecurringContributionScheduleCalculator.GetNextOutstanding(
            anchor, 1, DateOnly.MaxValue, recorded));
        Assert.Equal(new[] { anchor }, recorded);
    }
}
