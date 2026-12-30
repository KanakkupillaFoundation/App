using Kanakkupilla.Domain.ValueObjects;

namespace Kanakkupilla.Domain.Tests.ValueObjects;

public class DateRangeTests
{
    [Fact]
    public void Constructor_ValidRange_Works()
    {
        var range = new DateRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));
        Assert.Equal(new DateOnly(2025, 1, 1), range.Start);
        Assert.Equal(new DateOnly(2025, 1, 31), range.End);
    }

    [Fact]
    public void Constructor_EndBeforeStart_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new DateRange(new DateOnly(2025, 2, 1), new DateOnly(2025, 1, 1)));
    }

    [Fact]
    public void Constructor_SameDay_IsValid()
    {
        var date = new DateOnly(2025, 6, 15);
        var range = new DateRange(date, date);
        Assert.Equal(1, range.TotalDays);
    }

    [Fact]
    public void TotalDays_IsInclusive()
    {
        var range = new DateRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 10));
        Assert.Equal(10, range.TotalDays);
    }

    [Theory]
    [InlineData(2025, 1, 1, true)]
    [InlineData(2025, 1, 15, true)]
    [InlineData(2025, 1, 31, true)]
    [InlineData(2024, 12, 31, false)]
    [InlineData(2025, 2, 1, false)]
    public void Contains_ReturnsCorrectResult(int year, int month, int day, bool expected)
    {
        var range = new DateRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));
        Assert.Equal(expected, range.Contains(new DateOnly(year, month, day)));
    }

    [Fact]
    public void Overlaps_OverlappingRanges_ReturnsTrue()
    {
        var a = new DateRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));
        var b = new DateRange(new DateOnly(2025, 1, 15), new DateOnly(2025, 2, 15));
        Assert.True(a.Overlaps(b));
        Assert.True(b.Overlaps(a));
    }

    [Fact]
    public void Overlaps_NonOverlapping_ReturnsFalse()
    {
        var a = new DateRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));
        var b = new DateRange(new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 31));
        Assert.False(a.Overlaps(b));
    }

    [Fact]
    public void Overlaps_AdjacentRanges_ReturnsFalse()
    {
        var a = new DateRange(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));
        var b = new DateRange(new DateOnly(2025, 2, 1), new DateOnly(2025, 2, 28));
        Assert.False(a.Overlaps(b));
    }

    [Fact]
    public void ForMonth_ReturnsCorrectRange()
    {
        var range = DateRange.ForMonth(2025, 2);
        Assert.Equal(new DateOnly(2025, 2, 1), range.Start);
        Assert.Equal(new DateOnly(2025, 2, 28), range.End);
    }

    [Fact]
    public void ForMonth_LeapYear_ReturnsCorrectRange()
    {
        var range = DateRange.ForMonth(2024, 2);
        Assert.Equal(new DateOnly(2024, 2, 29), range.End);
    }

    [Fact]
    public void ForYear_ReturnsFullYear()
    {
        var range = DateRange.ForYear(2025);
        Assert.Equal(new DateOnly(2025, 1, 1), range.Start);
        Assert.Equal(new DateOnly(2025, 12, 31), range.End);
        Assert.Equal(365, range.TotalDays);
    }

    [Fact]
    public void ForFinancialYear_ReturnsAprilToMarch()
    {
        var range = DateRange.ForFinancialYear(2025);
        Assert.Equal(new DateOnly(2025, 4, 1), range.Start);
        Assert.Equal(new DateOnly(2026, 3, 31), range.End);
    }

    [Fact]
    public void Equality_RecordStruct_WorksByValue()
    {
        var a = DateRange.ForMonth(2025, 6);
        var b = DateRange.ForMonth(2025, 6);
        Assert.Equal(a, b);
        Assert.True(a == b);
    }

    [Fact]
    public void ToString_FormatsCorrectly()
    {
        var range = new DateRange(new DateOnly(2025, 4, 1), new DateOnly(2026, 3, 31));
        Assert.Equal("2025-04-01 → 2026-03-31", range.ToString());
    }
}

