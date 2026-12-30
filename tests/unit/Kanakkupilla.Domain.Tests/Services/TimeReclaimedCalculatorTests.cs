using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class TimeReclaimedCalculatorTests
{
    [Fact]
    public void Calculate_UsesVisibleEightMinuteEstimate()
    {
        var result = TimeReclaimedCalculator.Calculate(23);

        Assert.Equal(23, result.HandledEventCount);
        Assert.Equal(184, result.EstimatedMinutes);
        Assert.Equal(3.1m, result.EstimatedHours);
        Assert.Equal("23 handled event(s) x 8 estimated minutes", result.Formula);
    }

    [Fact]
    public void Calculate_ZeroEventsReturnsZeroTime()
    {
        var result = TimeReclaimedCalculator.Calculate(0);

        Assert.Equal(0, result.EstimatedMinutes);
        Assert.Equal(0m, result.EstimatedHours);
    }

    [Fact]
    public void Calculate_RejectsNegativeEventCount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TimeReclaimedCalculator.Calculate(-1));
    }

    [Fact]
    public void Calculate_FailsOnIntegerOverflow()
    {
        Assert.Throws<OverflowException>(
            () => TimeReclaimedCalculator.Calculate(int.MaxValue));
    }
}
