using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class LoanAmortizationCalculatorTests
{
    [Fact]
    public void CalculateEmi_MatchesStandardReducingBalanceVector()
    {
        var emi = LoanAmortizationCalculator.CalculateEmi(100_000m, 12m, 12);

        Assert.Equal(8_884.88m, emi);
    }

    [Fact]
    public void CalculatePayment_SplitsInterestAndPrincipalAndAdjustsFinalPayment()
    {
        var first = LoanAmortizationCalculator.CalculatePayment(100_000m, 12m, 8_884.88m);
        var final = LoanAmortizationCalculator.CalculatePayment(500m, 12m, 8_884.88m);

        Assert.Equal(new LoanPaymentBreakdown(8_884.88m, 7_884.88m, 1_000m, 92_115.12m), first);
        Assert.Equal(new LoanPaymentBreakdown(505m, 500m, 5m, 0m), final);
    }

    [Fact]
    public void BuildSchedule_UsesMonthEndAnchorAndDisclosesRoundingResidual()
    {
        var schedule = LoanAmortizationCalculator.BuildSchedule(
            100_000m,
            12m,
            8_884.88m,
            12,
            new DateOnly(2026, 1, 31),
            31);

        Assert.Equal(12, schedule.Rows.Count);
        Assert.Equal(new DateOnly(2026, 2, 28), schedule.Rows[1].DueDate);
        Assert.Equal(new DateOnly(2026, 3, 31), schedule.Rows[2].DueDate);
        Assert.True(schedule.IsFullyAmortized);
        Assert.Equal(0m, schedule.RemainingBalance);
    }

    [Fact]
    public void CalculateTenure_ReflectsPrincipalPrepayment()
    {
        var original = LoanAmortizationCalculator.CalculateTenureMonths(100_000m, 12m, 8_884.88m);
        var afterPrepayment = LoanAmortizationCalculator.CalculateTenureMonths(80_000m, 12m, 8_884.88m);

        Assert.Equal(12, original);
        Assert.Equal(10, afterPrepayment);
    }

    [Fact]
    public void CalculatePayment_RejectsNegativeAmortization()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            LoanAmortizationCalculator.CalculatePayment(100_000m, 24m, 1_000m));

        Assert.Contains("interest", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
