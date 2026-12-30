using Innvt.Framework.Core.Layout;

namespace Kanakkupilla.UI.Tests;

public sealed class SharedAdaptiveLayoutPolicyTests
{
    private static readonly AdaptiveLayoutBreakpoints HostBreakpoints = new(
        navigationRailMinimumWidth: 600,
        multiColumnContentMinimumWidth: 600,
        masterDetailMinimumWidth: 1240,
        expandedContentMinimumWidth: 960);

    [Theory]
    [InlineData(599.99, 1, NavigationLayout.BottomBar, ContentLayout.Compact, false, false)]
    [InlineData(600, 1, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(959.99, 1, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(960, 1, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(1239.99, 1, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(1240, 1, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, true)]
    [InlineData(899.99, 1.5, NavigationLayout.BottomBar, ContentLayout.Compact, false, false)]
    [InlineData(900, 1.5, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(1439.99, 1.5, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(1440, 1.5, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(1859.99, 1.5, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(1860, 1.5, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, true)]
    [InlineData(1199.99, 2, NavigationLayout.BottomBar, ContentLayout.Compact, false, false)]
    [InlineData(1200, 2, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(1919.99, 2, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(1920, 2, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(2479.99, 2, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(2480, 2, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, true)]
    public void Scaled_host_boundaries_keep_space_for_readable_navigation_and_content(
        double width,
        double fontScale,
        NavigationLayout expectedNavigation,
        ContentLayout expectedContent,
        bool expectedColumns,
        bool expectedMasterDetail)
    {
        Assert.Equal(expectedNavigation, AdaptiveLayoutPolicy.GetNavigationLayout(width, fontScale, HostBreakpoints));
        Assert.Equal(expectedContent, AdaptiveLayoutPolicy.GetContentLayout(width, fontScale, HostBreakpoints));
        Assert.Equal(expectedColumns, AdaptiveLayoutPolicy.UseMultiColumnContent(width, fontScale, HostBreakpoints));
        Assert.Equal(expectedMasterDetail, AdaptiveLayoutPolicy.UseMasterDetail(width, fontScale, HostBreakpoints));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_font_scales_choose_conservative_layouts_even_on_a_wide_host(double fontScale)
    {
        Assert.Equal(NavigationLayout.BottomBar, AdaptiveLayoutPolicy.GetNavigationLayout(5000, fontScale, HostBreakpoints));
        Assert.Equal(ContentLayout.Compact, AdaptiveLayoutPolicy.GetContentLayout(5000, fontScale, HostBreakpoints));
        Assert.False(AdaptiveLayoutPolicy.UseMultiColumnContent(5000, fontScale, HostBreakpoints));
        Assert.False(AdaptiveLayoutPolicy.UseMasterDetail(5000, fontScale, HostBreakpoints));
    }

    [Theory]
    [InlineData(double.NaN, 1)]
    [InlineData(double.PositiveInfinity, 1.5)]
    [InlineData(double.NegativeInfinity, 2)]
    [InlineData(double.MaxValue, double.Epsilon)]
    [InlineData(-double.MaxValue, double.Epsilon)]
    public void Nonfinite_or_overflowing_readable_widths_choose_conservative_layouts(double width, double fontScale)
    {
        Assert.Equal(NavigationLayout.BottomBar, AdaptiveLayoutPolicy.GetNavigationLayout(width, fontScale, HostBreakpoints));
        Assert.Equal(ContentLayout.Compact, AdaptiveLayoutPolicy.GetContentLayout(width, fontScale, HostBreakpoints));
        Assert.False(AdaptiveLayoutPolicy.UseMultiColumnContent(width, fontScale, HostBreakpoints));
        Assert.False(AdaptiveLayoutPolicy.UseMasterDetail(width, fontScale, HostBreakpoints));
    }

    [Theory]
    [InlineData(599.99, NavigationLayout.BottomBar, ContentLayout.Compact, false, false)]
    [InlineData(600, NavigationLayout.BottomBar, ContentLayout.Medium, true, false)]
    [InlineData(719.99, NavigationLayout.BottomBar, ContentLayout.Medium, true, false)]
    [InlineData(720, NavigationLayout.BottomBar, ContentLayout.Medium, true, true)]
    [InlineData(839.99, NavigationLayout.BottomBar, ContentLayout.Medium, true, true)]
    [InlineData(840, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, true)]
    public void Existing_width_only_signatures_retain_the_default_breakpoints(
        double width,
        NavigationLayout expectedNavigation,
        ContentLayout expectedContent,
        bool expectedColumns,
        bool expectedMasterDetail)
    {
        Assert.Equal(expectedNavigation, AdaptiveLayoutPolicy.GetNavigationLayout(width));
        Assert.Equal(expectedContent, AdaptiveLayoutPolicy.GetContentLayout(width));
        Assert.Equal(expectedColumns, AdaptiveLayoutPolicy.UseMultiColumnContent(width));
        Assert.Equal(expectedMasterDetail, AdaptiveLayoutPolicy.UseMasterDetail(width));
    }

    [Theory]
    [InlineData(599.99, NavigationLayout.BottomBar, ContentLayout.Compact, false, false)]
    [InlineData(600, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(959.99, NavigationLayout.NavigationRail, ContentLayout.Medium, true, false)]
    [InlineData(960, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(1239.99, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, false)]
    [InlineData(1240, NavigationLayout.NavigationRail, ContentLayout.Expanded, true, true)]
    public void Existing_width_only_signatures_accept_host_breakpoints(
        double width,
        NavigationLayout expectedNavigation,
        ContentLayout expectedContent,
        bool expectedColumns,
        bool expectedMasterDetail)
    {
        Assert.Equal(expectedNavigation, AdaptiveLayoutPolicy.GetNavigationLayout(width, HostBreakpoints));
        Assert.Equal(expectedContent, AdaptiveLayoutPolicy.GetContentLayout(width, HostBreakpoints));
        Assert.Equal(expectedColumns, AdaptiveLayoutPolicy.UseMultiColumnContent(width, HostBreakpoints));
        Assert.Equal(expectedMasterDetail, AdaptiveLayoutPolicy.UseMasterDetail(width, HostBreakpoints));
    }

    [Theory]
    [InlineData(1440, NavigationLayout.BottomBar, ContentLayout.Medium)]
    [InlineData(1680, NavigationLayout.NavigationRail, ContentLayout.Expanded)]
    public void Scaled_overloads_use_default_breakpoints_when_no_host_policy_is_supplied(
        double width,
        NavigationLayout expectedNavigation,
        ContentLayout expectedContent)
    {
        Assert.Equal(expectedNavigation, AdaptiveLayoutPolicy.GetNavigationLayout(width, 2));
        Assert.Equal(expectedContent, AdaptiveLayoutPolicy.GetContentLayout(width, 2));
        Assert.True(AdaptiveLayoutPolicy.UseMultiColumnContent(width, 2));
        Assert.True(AdaptiveLayoutPolicy.UseMasterDetail(width, 2));
    }
}
