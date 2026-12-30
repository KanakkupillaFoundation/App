using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class GatewayConfigurationPolicyTests
{
    [Theory]
    [InlineData("http://gateway.example.invalid")]
    [InlineData("https://user:password@gateway.example.invalid")]
    [InlineData("https://gateway.example.invalid?token=secret")]
    [InlineData("https://gateway.example.invalid/#fragment")]
    [InlineData("https://gateway.example.invalid/has space")]
    [InlineData("https://gateway.example.invalid/\n")]
    [InlineData("/relative")]
    public void UnsafeRecipientsAreRejectedWithoutReturningAddress(string address)
    {
        Assert.False(GatewayConfigurationPolicy.TryNormalizeBaseAddress(address, out var normalized));
        Assert.Empty(normalized);
    }

    [Fact]
    public void PrefixIsPreservedAndOverlongBaseIsRejected()
    {
        Assert.True(GatewayConfigurationPolicy.TryNormalizeBaseAddress("https://gateway.example.invalid/product/prefix", out var normalized));
        Assert.Equal("https://gateway.example.invalid/product/prefix/", normalized);
        Assert.False(GatewayConfigurationPolicy.TryNormalizeBaseAddress("https://gateway.example.invalid/" + new string('a', 2048), out normalized));
        Assert.Empty(normalized);
    }

    [Theory]
    [InlineData("token with spaces and enough characters000000000")]
    [InlineData("token-with-newline-and-enough-length\n")]
    [InlineData("tökén-and-enough-characters-00000000")]
    [InlineData("short")]
    public void HeaderUnsafeOrOutOfRangeTokensAreRejected(string token)
        => Assert.False(GatewayConfigurationPolicy.IsValidAccessToken(token));

    [Fact]
    public void TokenBoundsDoNotSilentlyTrimOrTruncateCredentials()
    {
        Assert.True(GatewayConfigurationPolicy.IsValidAccessToken(new string('a', 32)));
        Assert.True(GatewayConfigurationPolicy.IsValidAccessToken(new string('a', 256)));
        Assert.False(GatewayConfigurationPolicy.IsValidAccessToken(new string('a', 257)));
        Assert.False(GatewayConfigurationPolicy.IsValidAccessToken(" " + new string('a', 32)));
    }
}
