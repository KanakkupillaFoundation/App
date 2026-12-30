using System.Globalization;
using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Tests.Entities;

public sealed class AssetOwnershipTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-0.0001")]
    [InlineData("100.0001")]
    [InlineData("0.00001")]
    [InlineData("33.33335")]
    public void RejectsUnrepresentableOrOutOfRangeShares(string text)
    {
        var share = decimal.Parse(text, CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentOutOfRangeException>(() => AssetOwnership.Create(
            Guid.NewGuid(), null, share, DateTime.UtcNow));
    }

    [Theory]
    [InlineData("0.0001")]
    [InlineData("33.3333")]
    [InlineData("33.333300")]
    [InlineData("100.00000")]
    public void PreservesRepresentableSharesIncludingTrailingZeros(string text)
    {
        var share = decimal.Parse(text, CultureInfo.InvariantCulture);
        var item = AssetOwnership.Create(Guid.NewGuid(), null, share, DateTime.UtcNow);
        Assert.Equal(share, item.SharePercentage);
    }
}
