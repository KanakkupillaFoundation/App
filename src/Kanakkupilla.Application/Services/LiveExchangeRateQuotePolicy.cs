using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

/// <summary>Conservative whole-table bounds for the app's supported indicative INR quotes.</summary>
public static class LiveExchangeRateQuotePolicy
{
    public const decimal MinimumRateToInr = 0.000001m;
    public const decimal MaximumRateToInr = 1_000_000m;

    public static bool IsSupportedQuote(Currency currency, decimal rateToInr)
        => currency != Currency.INR && Enum.IsDefined(currency) &&
           rateToInr is >= MinimumRateToInr and <= MaximumRateToInr;
}
