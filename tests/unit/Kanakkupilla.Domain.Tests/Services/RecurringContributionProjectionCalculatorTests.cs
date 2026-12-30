using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class RecurringContributionProjectionCalculatorTests
{
    [Fact]
    public void ZeroReturn_ReportsExactPlannedContributions()
    {
        var result = RecurringContributionProjectionCalculator.Project(1_000m, 1, null, 12);

        Assert.Equal(12_000m, result.PlannedContributions);
        Assert.Equal(12_000m, result.ProjectedValue);
        Assert.Equal("recurring-contribution-v1", result.MethodVersion);
    }

    [Fact]
    public void PositiveReturn_UsesDocumentedStartOfMonthCompounding()
    {
        var result = RecurringContributionProjectionCalculator.Project(1_000m, 1, 12m, 2);

        Assert.Equal(2_000m, result.PlannedContributions);
        Assert.Equal(2_030.10m, result.ProjectedValue);
    }

    [Fact]
    public void CustomCadence_ContributesOnlyOnScheduledMonths()
    {
        var result = RecurringContributionProjectionCalculator.Project(2_500m, 3, 0m, 10);

        Assert.Equal(10_000m, result.PlannedContributions);
        Assert.Equal(10_000m, result.ProjectedValue);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    public void InvalidReturn_IsRejected(double annualReturn)
        => Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecurringContributionProjectionCalculator.Project(100m, 1, (decimal)annualReturn));
}
