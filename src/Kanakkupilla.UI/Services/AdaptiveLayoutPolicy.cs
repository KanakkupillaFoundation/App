using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using SharedAdaptiveLayoutPolicy = Innvt.Framework.Core.Layout.AdaptiveLayoutPolicy;
using SharedContentLayout = Innvt.Framework.Core.Layout.ContentLayout;
using SharedNavigationLayout = Innvt.Framework.Core.Layout.NavigationLayout;

namespace Kanakkupilla.UI.Services;

public enum AppNavigationLayout
{
    BottomBar,
    NavigationRail,
}

public enum AppContentLayout
{
    Compact,
    Medium,
    Expanded,
}

public readonly record struct FoldablePaneWidths(double PrimaryWidth, double HingeGap, double SecondaryWidth);

public static class AdaptiveLayoutPolicy
{
    public static readonly AdaptiveLayoutBreakpoints KanakkupillaShellBreakpoints = new(840, 600, 720, 840);
    public const double NavigationRailMinimumWidth = SharedAdaptiveLayoutPolicy.NavigationRailMinimumWidth;
    public const double MultiColumnContentMinimumWidth = SharedAdaptiveLayoutPolicy.MultiColumnContentMinimumWidth;
    public const double MasterDetailMinimumWidth = SharedAdaptiveLayoutPolicy.MasterDetailMinimumWidth;

    public static DeviceFormFactorClass ClassifyFormFactor(ViewportGeometry viewport)
        => MultiDeviceLayoutClassifier.Classify(viewport, KanakkupillaShellBreakpoints);

    public static ShellDeviceProfile ToShellDeviceProfile(DeviceFormFactorClass formFactor) => formFactor switch
    {
        DeviceFormFactorClass.Watch => ShellDeviceProfile.Watch,
        DeviceFormFactorClass.FoldableDualPane => ShellDeviceProfile.Foldable,
        DeviceFormFactorClass.SpatialWindow => ShellDeviceProfile.Spatial,
        _ => ShellDeviceProfile.Standard,
    };

    public static double GetRecommendedMinTouchTarget(DeviceFormFactorClass formFactor)
        => MultiDeviceLayoutClassifier.GetRecommendedMinTouchTarget(formFactor);

    public static double GetRecommendedContentPadding(DeviceFormFactorClass formFactor)
        => MultiDeviceLayoutClassifier.GetRecommendedContentPadding(formFactor);

    public static double GetRecommendedHingeGap(ViewportGeometry viewport)
        => MultiDeviceLayoutClassifier.GetRecommendedHingeGap(viewport);

    public static FoldablePaneWidths GetFoldablePaneWidths(ViewportGeometry viewport)
    {
        if (!double.IsFinite(viewport.Width))
            return new FoldablePaneWidths(0, 0, 0);

        var safeWidth = Math.Max(0, viewport.Width);
        if (!viewport.IsValid || viewport.IsSpatial)
            return new FoldablePaneWidths(safeWidth, 0, 0);

        var hingeGap = GetRecommendedHingeGap(viewport);
        var hasDualPane = (viewport.IsFoldableSpanning || hingeGap > 0)
            && UseMasterDetail(viewport.Width);
        if (!hasDualPane || hingeGap <= 0 || safeWidth <= hingeGap)
            return new FoldablePaneWidths(safeWidth, 0, 0);

        var remainingWidth = safeWidth - hingeGap;
        var primaryWidth = remainingWidth / 2d;
        var secondaryWidth = remainingWidth - primaryWidth;
        return new FoldablePaneWidths(primaryWidth, hingeGap, secondaryWidth);
    }

    public static double GetRecommendedWindowCornerRadius(DeviceFormFactorClass formFactor)
        => MultiDeviceLayoutClassifier.GetRecommendedWindowCornerRadius(formFactor);

    public static DeviceContinuityEnvelope CreateContinuityEnvelope(
        string routeKey,
        DeviceFormFactorClass formFactor,
        DateTimeOffset capturedAtUtc,
        string? selectionId = null,
        string? cursorAnchor = null)
        => new(
            DeviceContinuityLimits.CurrentSchemaVersion,
            "kanakkupilla",
            routeKey,
            selectionId,
            cursorAnchor,
            formFactor,
            capturedAtUtc);

    public static AppNavigationLayout GetNavigationLayout(double availableWidth)
        => SharedAdaptiveLayoutPolicy.GetNavigationLayout(availableWidth) == SharedNavigationLayout.NavigationRail
            ? AppNavigationLayout.NavigationRail
            : AppNavigationLayout.BottomBar;

    public static bool UseMultiColumnContent(double availableWidth)
        => SharedAdaptiveLayoutPolicy.UseMultiColumnContent(availableWidth);

    public static bool UseMultiColumnContent(double availableWidth, double appliedFontScale)
        => SharedAdaptiveLayoutPolicy.UseMultiColumnContent(availableWidth, appliedFontScale);

    /// <summary>
    /// Budgets controls against the height remaining after separately pinned content.
    /// Scaled text reserves a larger record viewport; short screens share height evenly.
    /// Unmeasured height has no cap until a finite positive layout size is available.
    /// </summary>
    public static double GetMaximumControlsHeight(double availableHeight, double appliedFontScale)
        => SharedAdaptiveLayoutPolicy.GetMaximumControlsHeight(availableHeight, appliedFontScale);

    public static bool UseMasterDetail(double availableWidth)
        => SharedAdaptiveLayoutPolicy.UseMasterDetail(availableWidth);

    public static AppContentLayout GetContentLayout(double availableWidth)
        => SharedAdaptiveLayoutPolicy.GetContentLayout(availableWidth) switch
        {
            SharedContentLayout.Compact => AppContentLayout.Compact,
            SharedContentLayout.Medium => AppContentLayout.Medium,
            _ => AppContentLayout.Expanded,
        };
}
