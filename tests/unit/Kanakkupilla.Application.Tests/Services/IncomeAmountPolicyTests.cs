using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class IncomeAmountPolicyTests
{
    [Theory]
    [InlineData(80000d, null, null)]
    [InlineData(80000d, 100000d, null)]
    [InlineData(80000d, 100000d, 15000d)]
    [InlineData(80000d, 95000d, 15000d)]
    public void Validate_AcceptsConsistentRecordedAmounts(
        double netAmount,
        double? grossAmount,
        double? taxWithheldAmount)
    {
        IncomeAmountPolicy.Validate(
            (decimal)netAmount,
            (decimal?)grossAmount,
            (decimal?)taxWithheldAmount);
    }

    [Theory]
    [InlineData(80000d, 75000d, null, "Gross amount")]
    [InlineData(80000d, null, 10000d, "gross amount")]
    [InlineData(80000d, 85000d, 10000d, "cannot exceed")]
    [InlineData(80000d, 100000d, -1d, "Tax withheld")]
    public void Validate_RejectsInconsistentRecordedAmounts(
        double netAmount,
        double? grossAmount,
        double? taxWithheldAmount,
        string expectedMessage)
    {
        var error = Assert.Throws<InvalidOperationException>(() => IncomeAmountPolicy.Validate(
            (decimal)netAmount,
            (decimal?)grossAmount,
            (decimal?)taxWithheldAmount));

        Assert.Contains(expectedMessage, error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
