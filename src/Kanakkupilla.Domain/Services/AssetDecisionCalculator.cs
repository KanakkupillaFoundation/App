namespace Kanakkupilla.Domain.Services;

/// <summary>
/// User-supplied assumptions for comparing disposal, holding, and repair scenarios.
/// Every amount must use the same currency.
/// </summary>
public sealed record AssetDecisionInput(
    decimal CurrentValue,
    decimal DebtPayoff,
    decimal SellingCosts,
    decimal RepairCost,
    decimal ValueAfterRepair,
    decimal MonthlyCarryingCost,
    decimal MonthlyCarryingCostAfterRepair,
    int HoldMonths);

public sealed record AssetDecisionFormula(
    string Key,
    string Label,
    string Formula,
    decimal Value);

/// <summary>
/// Deterministic arithmetic comparison. This result does not rank or recommend an option.
/// </summary>
public sealed record AssetDecisionAnalysis(
    decimal SellNetProceeds,
    decimal HoldPosition,
    decimal RepairThenSellNetProceeds,
    decimal RepairThenHoldPosition,
    decimal RepairNetValueChange,
    decimal MonthlyCarryingSavingsAfterRepair,
    decimal? OperatingCostBreakEvenMonths,
    IReadOnlyList<AssetDecisionFormula> Formulas);

public static class AssetDecisionCalculator
{
    public const int MaximumHoldMonths = 600;

    public static AssetDecisionAnalysis Analyze(AssetDecisionInput input)
    {
        ValidateNonNegative(input.CurrentValue, nameof(input.CurrentValue));
        ValidateNonNegative(input.DebtPayoff, nameof(input.DebtPayoff));
        ValidateNonNegative(input.SellingCosts, nameof(input.SellingCosts));
        ValidateNonNegative(input.RepairCost, nameof(input.RepairCost));
        ValidateNonNegative(input.ValueAfterRepair, nameof(input.ValueAfterRepair));
        ValidateNonNegative(input.MonthlyCarryingCost, nameof(input.MonthlyCarryingCost));
        ValidateNonNegative(input.MonthlyCarryingCostAfterRepair, nameof(input.MonthlyCarryingCostAfterRepair));
        if (input.HoldMonths is < 1 or > MaximumHoldMonths)
        {
            throw new ArgumentOutOfRangeException(
                nameof(input.HoldMonths),
                $"Hold months must be between 1 and {MaximumHoldMonths}.");
        }

        var sellNetProceeds = Round(input.CurrentValue - input.DebtPayoff - input.SellingCosts);
        var holdPosition = Round(
            input.CurrentValue
            - input.DebtPayoff
            - (input.MonthlyCarryingCost * input.HoldMonths));
        var repairThenSellNetProceeds = Round(
            input.ValueAfterRepair
            - input.DebtPayoff
            - input.SellingCosts
            - input.RepairCost);
        var repairThenHoldPosition = Round(
            input.ValueAfterRepair
            - input.DebtPayoff
            - input.RepairCost
            - (input.MonthlyCarryingCostAfterRepair * input.HoldMonths));
        var repairNetValueChange = Round(
            input.ValueAfterRepair - input.CurrentValue - input.RepairCost);
        var monthlyCarryingSavings = Round(
            input.MonthlyCarryingCost - input.MonthlyCarryingCostAfterRepair);
        decimal? operatingCostBreakEvenMonths = monthlyCarryingSavings > 0m
            ? Round(input.RepairCost / monthlyCarryingSavings)
            : null;

        return new AssetDecisionAnalysis(
            sellNetProceeds,
            holdPosition,
            repairThenSellNetProceeds,
            repairThenHoldPosition,
            repairNetValueChange,
            monthlyCarryingSavings,
            operatingCostBreakEvenMonths,
            [
                new(
                    "sell_net_proceeds",
                    "Sell now: net proceeds",
                    "current value - debt payoff - selling costs",
                    sellNetProceeds),
                new(
                    "hold_position",
                    $"Hold {input.HoldMonths} months: unchanged-value position",
                    "current value - debt payoff - (monthly carrying cost x hold months)",
                    holdPosition),
                new(
                    "repair_then_sell_net_proceeds",
                    "Repair then sell: net proceeds",
                    "value after repair - debt payoff - selling costs - repair cost",
                    repairThenSellNetProceeds),
                new(
                    "repair_then_hold_position",
                    $"Repair then hold {input.HoldMonths} months: position",
                    "value after repair - debt payoff - repair cost - (monthly post-repair carrying cost x hold months)",
                    repairThenHoldPosition),
                new(
                    "repair_net_value_change",
                    "Repair: net value change",
                    "value after repair - current value - repair cost",
                    repairNetValueChange),
                new(
                    "monthly_carrying_savings",
                    "Repair: monthly carrying-cost change",
                    "monthly carrying cost - monthly post-repair carrying cost",
                    monthlyCarryingSavings),
            ]);
    }

    private static void ValidateNonNegative(decimal value, string parameterName)
    {
        if (value < 0m)
            throw new ArgumentOutOfRangeException(parameterName, "Decision inputs cannot be negative.");
    }

    private static decimal Round(decimal value)
        => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
