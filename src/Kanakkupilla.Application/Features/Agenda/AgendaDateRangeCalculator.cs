#if INNVT_FRAMEWORK_LOCALSOURCE
using Innvt.Framework.Calendar.Core;
#endif
using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Services;

public static class AgendaDateRangeCalculator
{
#if INNVT_FRAMEWORK_LOCALSOURCE
    private static readonly CalendarCivilConfiguration Configuration = new(
        weekStart: DayOfWeek.Monday,
        monthCursor: CalendarMonthCursorPolicy.PreserveClampedDay,
        boundary: CalendarBoundaryPolicy.Throw,
        monthGrid: false,
        agendaNavigationDays: 1,
        agendaLookBehindDays: 0,
        agendaForwardExclusiveDays: 1,
        maximumRows: 512,
        selectableTruncated: true);

    public static AgendaDateRangeDto GetRange(DateOnly anchorDate, AgendaPeriod period)
    {
        var plan = CalendarCivilPlanner.Plan(CreateRequest(anchorDate, period));
        return new AgendaDateRangeDto(plan.QueryStart, plan.QueryEnd);
    }

    public static DateOnly Move(DateOnly anchorDate, AgendaPeriod period, int direction)
    {
        if (direction is not (-1 or 1))
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Direction must be -1 or 1.");

        return CalendarCivilPlanner.Move(CreateRequest(anchorDate, period), direction)
            ?? throw new InvalidOperationException("The required agenda navigation date was unavailable.");
    }

    public static CalendarCivilRequest CreateRequest(DateOnly anchorDate, AgendaPeriod period)
        => new(anchorDate, period switch
        {
            AgendaPeriod.Day => CalendarCivilMode.Day,
            AgendaPeriod.Week => CalendarCivilMode.Week,
            AgendaPeriod.Month => CalendarCivilMode.Month,
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown agenda period."),
        }, singleDay: false, Configuration);
#else
    public static AgendaDateRangeDto GetRange(DateOnly anchorDate, AgendaPeriod period)
        => period switch
        {
            AgendaPeriod.Day => new AgendaDateRangeDto(anchorDate, anchorDate),
            AgendaPeriod.Week => GetWeekRange(anchorDate),
            AgendaPeriod.Month => GetMonthRange(anchorDate),
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown agenda period."),
        };

    private static AgendaDateRangeDto GetWeekRange(DateOnly anchorDate)
    {
        var offset = ((int)anchorDate.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        var startNumber = anchorDate.DayNumber - offset;
        var endNumber = startNumber + 6;
        if (startNumber < DateOnly.MinValue.DayNumber || endNumber > DateOnly.MaxValue.DayNumber)
            throw new ArgumentOutOfRangeException(nameof(anchorDate),
                "The complete requested civil dates are outside the supported range.");
        return new AgendaDateRangeDto(DateOnly.FromDayNumber(startNumber), DateOnly.FromDayNumber(endNumber));
    }

    private static AgendaDateRangeDto GetMonthRange(DateOnly anchorDate)
    {
        var start = new DateOnly(anchorDate.Year, anchorDate.Month, 1);
        var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
        return new AgendaDateRangeDto(start, end);
    }

    public static DateOnly Move(DateOnly anchorDate, AgendaPeriod period, int direction)
    {
        if (direction is not (-1 or 1))
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Direction must be -1 or 1.");

        return period switch
        {
            AgendaPeriod.Day => anchorDate.AddDays(direction),
            AgendaPeriod.Week => anchorDate.AddDays(direction * 7),
            AgendaPeriod.Month => anchorDate.AddMonths(direction),
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown agenda period."),
        };
    }
#endif
}
