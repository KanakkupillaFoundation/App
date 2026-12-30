namespace Kanakkupilla.Domain.Services;

public sealed record RecurringContributionProjection(
    decimal PlannedContributions,
    decimal ProjectedValue,
    int HorizonMonths,
    string MethodVersion);

/// <summary>Deterministic nominal projection for a recurring contribution schedule.</summary>
public static class RecurringContributionProjectionCalculator
{
    public const string MethodVersion = "recurring-contribution-v1";
    public const int DefaultHorizonMonths = 120;

    public static RecurringContributionProjection Project(
        decimal amount,
        int everyNMonths,
        decimal? expectedAnnualReturnPercent,
        int horizonMonths = DefaultHorizonMonths)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(everyNMonths);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(horizonMonths);
        if (expectedAnnualReturnPercent is < 0m or > 100m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedAnnualReturnPercent),
                "Expected annual return must be between 0 and 100 percent.");
        }

        var monthlyRate = (expectedAnnualReturnPercent ?? 0m) / 1200m;
        var projectedValue = 0m;
        var plannedContributions = 0m;

        // Contributions occur at the start of each scheduled month, followed by monthly compounding.
        for (var month = 0; month < horizonMonths; month++)
        {
            if (month % everyNMonths == 0)
            {
                projectedValue += amount;
                plannedContributions += amount;
            }

            projectedValue *= 1m + monthlyRate;
        }

        return new RecurringContributionProjection(
            RoundMoney(plannedContributions),
            RoundMoney(projectedValue),
            horizonMonths,
            MethodVersion);
    }

    private static decimal RoundMoney(decimal value)
        => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
