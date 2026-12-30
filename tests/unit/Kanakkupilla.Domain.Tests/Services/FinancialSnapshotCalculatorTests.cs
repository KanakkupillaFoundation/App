using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class FinancialSnapshotCalculatorTests
{
    public static TheoryData<FinancialSnapshotInput, int?> GoldenHouseholds => new()
    {
        {
            new FinancialSnapshotInput(
                1_200_000m,
                600_000m,
                100_000m,
                40_000m,
                20_000m,
                true,
                true,
                true),
            81
        },
        {
            new FinancialSnapshotInput(
                -100_000m,
                0m,
                50_000m,
                60_000m,
                10_000m,
                true,
                true,
                true),
            20
        },
        {
            new FinancialSnapshotInput(
                1_000m,
                1_000m,
                0m,
                0m,
                0m,
                false,
                true,
                true),
            null
        },
        {
            new FinancialSnapshotInput(
                0m,
                300_000m,
                100_000m,
                80_000m,
                60_000m,
                true,
                true,
                true),
            33
        },
        {
            new FinancialSnapshotInput(
                1_200_000m,
                600_000m,
                100_000m,
                40_000m,
                20_000m,
                true,
                true,
                false),
            null
        },
    };

    [Theory]
    [MemberData(nameof(GoldenHouseholds))]
    public void Calculate_UsesVersionedTransparentGoldenHouseholds(
        FinancialSnapshotInput input,
        int? expectedScore)
    {
        var result = FinancialSnapshotCalculator.Calculate(input);

        Assert.Equal(FinancialSnapshotCalculator.Version, result.Version);
        Assert.Equal(expectedScore, result.Score);
        if (expectedScore.HasValue)
        {
            Assert.Equal(4, result.Factors.Count);
            Assert.Equal(expectedScore.Value, result.Factors.Sum(factor => factor.Points));
            Assert.Equal(100, result.Factors.Sum(factor => factor.MaximumPoints));
            Assert.Empty(result.MissingInputs);
        }
        else
        {
            Assert.Empty(result.Factors);
            Assert.NotEmpty(result.MissingInputs);
        }
    }
}
