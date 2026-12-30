using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LiveExchangeRateQuotePolicyTests
{
    [Theory]
    [InlineData(Currency.USD)]
    [InlineData(Currency.EUR)]
    [InlineData(Currency.GBP)]
    [InlineData(Currency.AED)]
    [InlineData(Currency.SGD)]
    public void SupportedCurrencies_AcceptConservativeInclusiveBoundsAndPreservePrecision(Currency currency)
    {
        Assert.True(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, LiveExchangeRateQuotePolicy.MinimumRateToInr));
        Assert.True(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, LiveExchangeRateQuotePolicy.MaximumRateToInr));
        Assert.True(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, 81.00000073710000670761m));
        Assert.False(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, 0.0000001m));
        Assert.False(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, 1_000_001m));
        Assert.False(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, 0m));
        Assert.False(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, -1m));
    }

    [Theory]
    [InlineData(Currency.INR)]
    [InlineData((Currency)999)]
    public void ImplicitBaseOrUnknownCurrency_IsNeverAnExternalQuote(Currency currency)
        => Assert.False(LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, 1m));
}
