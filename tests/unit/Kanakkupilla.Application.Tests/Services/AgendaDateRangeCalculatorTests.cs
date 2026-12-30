using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class AgendaDateRangeCalculatorTests
{
    [Fact]
    public void GetRange_UsesMondayWeekAndInclusiveCalendarMonth()
    {
        var anchor = new DateOnly(2026, 8, 2);

        var week = AgendaDateRangeCalculator.GetRange(anchor, AgendaPeriod.Week);
        var month = AgendaDateRangeCalculator.GetRange(anchor, AgendaPeriod.Month);

        Assert.Equal(new DateOnly(2026, 7, 27), week.StartDate);
        Assert.Equal(new DateOnly(2026, 8, 2), week.EndDate);
        Assert.Equal(new DateOnly(2026, 8, 1), month.StartDate);
        Assert.Equal(new DateOnly(2026, 8, 31), month.EndDate);
    }

    [Fact]
    public void Move_PreservesCalendarSemanticsAtMonthEnd()
    {
        var january = new DateOnly(2028, 1, 31);

        Assert.Equal(new DateOnly(2028, 2, 29),
            AgendaDateRangeCalculator.Move(january, AgendaPeriod.Month, 1));
        Assert.Equal(new DateOnly(2028, 1, 24),
            AgendaDateRangeCalculator.Move(january, AgendaPeriod.Week, -1));
    }

    [Fact]
    public void GetRange_RejectsUnknownPeriod()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AgendaDateRangeCalculator.GetRange(new DateOnly(2026, 8, 2), (AgendaPeriod)99));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2028, 2, 29)]
    [InlineData(9999, 12, 31)]
    public void GetRange_DayRetainsExactCivilDate(int year, int month, int day)
    {
        var date = new DateOnly(year, month, day);
        var result = AgendaDateRangeCalculator.GetRange(date, AgendaPeriod.Day);

        Assert.Equal(date, result.StartDate);
        Assert.Equal(date, result.EndDate);
    }

    [Theory]
    [InlineData(1, 1, 1, 31)]
    [InlineData(2028, 2, 29, 29)]
    [InlineData(9999, 12, 31, 31)]
    public void GetRange_MonthRemainsInclusiveAtCivilLimits(int year, int month, int day, int lastDay)
    {
        var result = AgendaDateRangeCalculator.GetRange(new DateOnly(year, month, day), AgendaPeriod.Month);

        Assert.Equal(new DateOnly(year, month, 1), result.StartDate);
        Assert.Equal(new DateOnly(year, month, lastDay), result.EndDate);
    }

    [Fact]
    public void Move_RepeatedMonthsUseTheCurrentClampedCursor()
    {
        var february = AgendaDateRangeCalculator.Move(new DateOnly(2028, 1, 31), AgendaPeriod.Month, 1);
        var march = AgendaDateRangeCalculator.Move(february, AgendaPeriod.Month, 1);

        Assert.Equal(new DateOnly(2028, 2, 29), february);
        Assert.Equal(new DateOnly(2028, 3, 29), march);
    }

    [Theory]
    [InlineData(AgendaPeriod.Day, -1, 1, 1, 1)]
    [InlineData(AgendaPeriod.Day, 1, 9999, 12, 31)]
    [InlineData(AgendaPeriod.Week, 1, 9999, 12, 31)]
    [InlineData(AgendaPeriod.Month, -1, 1, 1, 1)]
    [InlineData(AgendaPeriod.Month, 1, 9999, 12, 31)]
    public void Move_RequiredDateOutsideCivilDomainStillThrows(
        AgendaPeriod period, int direction, int year, int month, int day)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AgendaDateRangeCalculator.Move(new DateOnly(year, month, day), period, direction));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-2)]
    public void Move_RejectsInvalidDirectionBeforePeriod(int direction)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            AgendaDateRangeCalculator.Move(new DateOnly(2026, 8, 2), (AgendaPeriod)99, direction));

        Assert.Equal("direction", error.ParamName);
    }

    [Fact]
    public void GetRange_IncompleteBoundaryWeekStillThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AgendaDateRangeCalculator.GetRange(DateOnly.MaxValue, AgendaPeriod.Week));
    }
}
