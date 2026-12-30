namespace Kanakkupilla.Domain.Services;

public enum FinancialSnapshotFactorKind
{
    MonthlyObligationRoom = 0,
    DebtPaymentRoom = 1,
    LiquidRunway = 2,
    NetPosition = 3,
}

public enum FinancialSnapshotMissingInput
{
    Income = 0,
    LiquidAccount = 1,
    ExchangeRate = 2,
}

public sealed record FinancialSnapshotInput(
    decimal NetWorth,
    decimal LiquidBalance,
    decimal MonthlyIncome,
    decimal MonthlyRequiredObligations,
    decimal MonthlyDebtPayments,
    bool HasIncomeData,
    bool HasLiquidAccount,
    bool IsCurrencyComplete);

public sealed record FinancialSnapshotFactorResult(
    FinancialSnapshotFactorKind Kind,
    int Points,
    int MaximumPoints,
    decimal ObservedValue);

public sealed record FinancialSnapshotResult(
    string Version,
    int? Score,
    IReadOnlyList<FinancialSnapshotFactorResult> Factors,
    IReadOnlyList<FinancialSnapshotMissingInput> MissingInputs)
{
    public bool IsAvailable => Score.HasValue;
}

/// <summary>
/// Produces a transparent index from recorded household amounts. This is a product-defined planning
/// indicator, not a validated financial-well-being scale, credit score, or personalized advice.
/// </summary>
public static class FinancialSnapshotCalculator
{
    public const string Version = "recorded-data-v1";
    public const int MaximumScore = 100;

    public static FinancialSnapshotResult Calculate(FinancialSnapshotInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfNegative(input.LiquidBalance);
        ArgumentOutOfRangeException.ThrowIfNegative(input.MonthlyIncome);
        ArgumentOutOfRangeException.ThrowIfNegative(input.MonthlyRequiredObligations);
        ArgumentOutOfRangeException.ThrowIfNegative(input.MonthlyDebtPayments);
        if (input.MonthlyDebtPayments > input.MonthlyRequiredObligations)
        {
            throw new ArgumentException(
                "Monthly debt payments cannot exceed total required obligations.",
                nameof(input));
        }

        var missing = new List<FinancialSnapshotMissingInput>();
        if (!input.HasIncomeData || input.MonthlyIncome <= 0m)
            missing.Add(FinancialSnapshotMissingInput.Income);
        if (!input.HasLiquidAccount)
            missing.Add(FinancialSnapshotMissingInput.LiquidAccount);
        if (!input.IsCurrencyComplete)
            missing.Add(FinancialSnapshotMissingInput.ExchangeRate);
        if (missing.Count > 0)
            return new FinancialSnapshotResult(Version, null, [], missing);

        var obligationRoom = Math.Max(
            0m,
            (input.MonthlyIncome - input.MonthlyRequiredObligations) / input.MonthlyIncome);
        var debtPaymentRoom = Math.Max(
            0m,
            (input.MonthlyIncome - input.MonthlyDebtPayments) / input.MonthlyIncome);
        var liquidRunway = input.MonthlyRequiredObligations == 0m
            ? 6m
            : input.LiquidBalance / input.MonthlyRequiredObligations;
        var annualIncomeMultiple = input.NetWorth / (input.MonthlyIncome * 12m);

        FinancialSnapshotFactorResult[] factors =
        [
            new(
                FinancialSnapshotFactorKind.MonthlyObligationRoom,
                Scale(obligationRoom, 35),
                35,
                obligationRoom),
            new(
                FinancialSnapshotFactorKind.DebtPaymentRoom,
                Scale(debtPaymentRoom, 25),
                25,
                input.MonthlyDebtPayments / input.MonthlyIncome),
            new(
                FinancialSnapshotFactorKind.LiquidRunway,
                Scale(liquidRunway / 6m, 25),
                25,
                liquidRunway),
            new(
                FinancialSnapshotFactorKind.NetPosition,
                Scale(annualIncomeMultiple, 15),
                15,
                annualIncomeMultiple),
        ];

        return new FinancialSnapshotResult(
            Version,
            factors.Sum(factor => factor.Points),
            factors,
            []);
    }

    private static int Scale(decimal ratio, int maximumPoints)
    {
        var bounded = Math.Clamp(ratio, 0m, 1m);
        return decimal.ToInt32(decimal.Round(
            bounded * maximumPoints,
            0,
            MidpointRounding.AwayFromZero));
    }
}
