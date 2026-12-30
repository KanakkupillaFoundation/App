using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class AssetDecisionCalculatorTests
{
    [Fact]
    public void Analyze_ReturnsEveryExplainableOptionWithoutRanking()
    {
        var result = AssetDecisionCalculator.Analyze(new AssetDecisionInput(
            CurrentValue: 1_000_000m,
            DebtPayoff: 200_000m,
            SellingCosts: 50_000m,
            RepairCost: 100_000m,
            ValueAfterRepair: 1_200_000m,
            MonthlyCarryingCost: 10_000m,
            MonthlyCarryingCostAfterRepair: 6_000m,
            HoldMonths: 12));

        Assert.Equal(750_000m, result.SellNetProceeds);
        Assert.Equal(680_000m, result.HoldPosition);
        Assert.Equal(850_000m, result.RepairThenSellNetProceeds);
        Assert.Equal(828_000m, result.RepairThenHoldPosition);
        Assert.Equal(100_000m, result.RepairNetValueChange);
        Assert.Equal(4_000m, result.MonthlyCarryingSavingsAfterRepair);
        Assert.Equal(25m, result.OperatingCostBreakEvenMonths);
        Assert.Equal(6, result.Formulas.Count);
        Assert.All(result.Formulas, formula => Assert.False(string.IsNullOrWhiteSpace(formula.Formula)));
    }

    [Fact]
    public void Analyze_PreservesNegativePositionsInsteadOfHidingDebtShortfall()
    {
        var result = AssetDecisionCalculator.Analyze(new AssetDecisionInput(
            100m,
            150m,
            0m,
            0m,
            100m,
            0m,
            0m,
            12));

        Assert.Equal(-50m, result.SellNetProceeds);
        Assert.Equal(-50m, result.HoldPosition);
    }

    [Fact]
    public void Analyze_OmitsOperatingBreakEvenWhenRepairDoesNotReduceMonthlyCost()
    {
        var result = AssetDecisionCalculator.Analyze(new AssetDecisionInput(
            100m,
            0m,
            0m,
            20m,
            125m,
            5m,
            5m,
            12));

        Assert.Null(result.OperatingCostBreakEvenMonths);
    }

    [Fact]
    public void Analyze_RejectsInvalidAssumptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AssetDecisionCalculator.Analyze(new AssetDecisionInput(
                -1m,
                0m,
                0m,
                0m,
                0m,
                0m,
                0m,
                12)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AssetDecisionCalculator.Analyze(new AssetDecisionInput(
                1m,
                0m,
                0m,
                0m,
                1m,
                0m,
                0m,
                AssetDecisionCalculator.MaximumHoldMonths + 1)));
    }
}
