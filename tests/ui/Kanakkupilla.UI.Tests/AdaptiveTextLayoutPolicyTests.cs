using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class AdaptiveTextLayoutPolicyTests
{
    [Theory]
    [InlineData(390, 1, false)]
    [InlineData(390, 2.5, false)]
    [InlineData(1024, 1, true)]
    [InlineData(1120, 2.5, false)]
    [InlineData(1600, 2.5, true)]
    [InlineData(600, 1, true)]
    [InlineData(600, 2, false)]
    [InlineData(520, 0.8, true)]
    public void Content_columns_follow_readable_width_at_the_applied_text_scale(
        double availableWidth,
        double appliedFontScale,
        bool expectedMultipleColumns)
    {
        Assert.Equal(
            expectedMultipleColumns,
            AdaptiveLayoutPolicy.UseMultiColumnContent(availableWidth, appliedFontScale));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_text_scale_keeps_the_layout_compact(double appliedFontScale)
    {
        Assert.False(AdaptiveLayoutPolicy.UseMultiColumnContent(1600, appliedFontScale));
    }
}
