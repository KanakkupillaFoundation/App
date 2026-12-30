namespace Kanakkupilla.Application.Services;

public static class IncomeAmountPolicy
{
    public const decimal MaximumAmount = 999_999_999_999.99m;

    public static void Validate(
        decimal netAmount,
        decimal? grossAmount,
        decimal? taxWithheldAmount)
    {
        if (netAmount is <= 0m or > MaximumAmount)
            throw new InvalidOperationException($"Net amount credited must be between 0.01 and {MaximumAmount:N2}.");

        if (grossAmount is <= 0m or > MaximumAmount)
            throw new InvalidOperationException($"Gross amount must be between 0.01 and {MaximumAmount:N2} when provided.");

        if (grossAmount.HasValue && grossAmount.Value < netAmount)
            throw new InvalidOperationException("Gross amount cannot be less than the net amount credited.");

        if (taxWithheldAmount is < 0m or > MaximumAmount)
            throw new InvalidOperationException($"Tax withheld must be between 0 and {MaximumAmount:N2} when provided.");

        if (taxWithheldAmount.HasValue && !grossAmount.HasValue)
            throw new InvalidOperationException("Enter the gross amount when recording tax withheld.");

        if (taxWithheldAmount.HasValue &&
            netAmount + taxWithheldAmount.Value > grossAmount!.Value)
        {
            throw new InvalidOperationException("Net amount plus tax withheld cannot exceed the gross amount.");
        }
    }
}
