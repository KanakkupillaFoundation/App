using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class ExchangeRateApiKeyPolicyTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(128)]
    public void SupportedBoundedToken_IsNormalizedWithoutRequiringOneAccountKeyLength(int length)
    {
        var input = new string('a', length - 2) + "_-";

        Assert.True(ExchangeRateApiKeyPolicy.TryNormalize("  " + input + "  ", out var normalized));
        Assert.Equal(input, normalized);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(129)]
    public void UnsupportedLength_IsRejected(int length)
        => Assert.False(ExchangeRateApiKeyPolicy.TryNormalize(new string('a', length), out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("test provider key")]
    [InlineData("test-provider/key")]
    [InlineData("test-provider?key")]
    [InlineData("test-provider#key")]
    [InlineData("test-provider\nkey")]
    [InlineData("test-provider\0key")]
    [InlineData("test-provider-kéy")]
    public void WhitespaceControlsUnicodeAndPathDelimiters_AreRejected(string? input)
        => Assert.False(ExchangeRateApiKeyPolicy.TryNormalize(input, out _));
}
