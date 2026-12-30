using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class SubscriptionLifecycleCalculatorTests
{
    [Theory]
    [InlineData(2026, 7, 1, SubscriptionTrialStatus.Scheduled)]
    [InlineData(2026, 7, 10, SubscriptionTrialStatus.Active)]
    [InlineData(2026, 7, 14, SubscriptionTrialStatus.Active)]
    [InlineData(2026, 7, 15, SubscriptionTrialStatus.Ended)]
    public void GetTrialStatus_UsesInclusiveTrialEnd(
        int year,
        int month,
        int day,
        SubscriptionTrialStatus expected)
    {
        var result = SubscriptionLifecycleCalculator.GetTrialStatus(
            new DateOnly(2026, 7, 5),
            new DateOnly(2026, 7, 14),
            new DateOnly(year, month, day));

        Assert.Equal(expected, result);
    }

    [Fact]
    public void GetLastBillableDate_TreatsCancellationAsExclusiveAndKeepsEarlierEnd()
    {
        Assert.Equal(
            new DateOnly(2026, 7, 31),
            SubscriptionLifecycleCalculator.GetLastBillableDate(
                null,
                new DateOnly(2026, 8, 1)));
        Assert.Equal(
            new DateOnly(2026, 7, 20),
            SubscriptionLifecycleCalculator.GetLastBillableDate(
                new DateOnly(2026, 7, 20),
                new DateOnly(2026, 8, 1)));
    }
}
