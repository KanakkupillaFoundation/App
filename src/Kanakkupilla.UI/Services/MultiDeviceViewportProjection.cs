using Innvt.Framework.Core.Layout;

namespace Kanakkupilla.UI.Services;

public enum FoldablePosture
{
    None = 0,
    Flat = 1,
    Book = 2,
    Tabletop = 3,
}

public readonly record struct MultiDeviceProjectionResult(
    ViewportGeometry Viewport,
    FoldablePosture Posture,
    double ContentPadding,
    double MinTouchTarget,
    double CornerRadius,
    bool IsWatchDevice,
    bool IsSpatialDevice);

/// <summary>
/// Normalizes Android WindowMetrics/hinge geometry, iOS scene trait/safe-area geometry,
/// and watch/spatial display constraints into canonical Framework <see cref="ViewportGeometry"/>
/// instances without coupling core UI to native platform SDK types.
/// </summary>
public static class MultiDeviceViewportProjection
{
    private const double MinFoldSpanDimensionDp = 1d;
    private const double DefaultCreaseHingeWidthPt = 24d;
    private const double AsymmetricSafeAreaFoldThresholdPt = 18d;
    private const double UnfoldedRegularMinSidePt = 670d;

    public static MultiDeviceProjectionResult FromAndroidMetrics(
        double widthDp,
        double heightDp,
        double fontScale,
        double foldWidthDp = 0d,
        double foldHeightDp = 0d,
        bool isVerticalFold = false,
        bool isFoldSeparating = false,
        bool isHalfOpened = false,
        bool isInMultiWindowMode = false,
        bool isWatchDevice = false,
        bool isSpatialXrDevice = false)
    {
        var safeWidth = SanitizePositive(widthDp);
        var safeHeight = SanitizePositive(heightDp);
        var safeFontScale = SanitizeFontScale(fontScale);
        var hasValidSize = safeWidth > 0d && safeHeight > 0d;

        if (!hasValidSize)
        {
            return BuildResult(
                new ViewportGeometry(0d, 0d, safeFontScale),
                FoldablePosture.None,
                isWatchDevice: isWatchDevice,
                isSpatialDevice: isSpatialXrDevice);
        }

        if (isSpatialXrDevice)
        {
            var spatialHingeGap = !isInMultiWindowMode && isFoldSeparating
                ? Math.Max(MultiDeviceLayoutClassifier.SpatialOrnamentGap, Math.Max(SanitizePositive(foldWidthDp), SanitizePositive(foldHeightDp)))
                : 0d;
            var viewport = new ViewportGeometry(
                safeWidth,
                safeHeight,
                safeFontScale,
                HingeGap: spatialHingeGap,
                IsFoldableSpanning: !isInMultiWindowMode && isFoldSeparating,
                IsSpatial: true);
            return BuildResult(viewport, FoldablePosture.Flat, isWatchDevice: false, isSpatialDevice: true);
        }

        if (isWatchDevice)
        {
            var watchWidth = Math.Min(safeWidth, MultiDeviceLayoutClassifier.WatchMaximumWidth - 1d);
            var viewport = new ViewportGeometry(watchWidth, safeHeight, safeFontScale);
            return BuildResult(viewport, FoldablePosture.None, isWatchDevice: true, isSpatialDevice: false);
        }

        var hingeSizeDp = isVerticalFold ? SanitizePositive(foldWidthDp) : SanitizePositive(foldHeightDp);
        var hasFoldFeature = !isInMultiWindowMode
            && (isFoldSeparating || isHalfOpened || hingeSizeDp >= MinFoldSpanDimensionDp)
            && AdaptiveLayoutPolicy.UseMasterDetail(safeWidth);

        if (hasFoldFeature)
        {
            var gap = hingeSizeDp >= MinFoldSpanDimensionDp
                ? Math.Clamp(hingeSizeDp, MultiDeviceLayoutClassifier.DefaultFoldableHingeGap, Math.Max(24d, safeWidth * 0.25d))
                : MultiDeviceLayoutClassifier.DefaultFoldableHingeGap;
            var posture = isHalfOpened
                ? (isVerticalFold ? FoldablePosture.Book : FoldablePosture.Tabletop)
                : FoldablePosture.Flat;
            var viewport = new ViewportGeometry(
                safeWidth,
                safeHeight,
                safeFontScale,
                HingeGap: gap,
                IsFoldableSpanning: true,
                IsSpatial: false);
            return BuildResult(viewport, posture, isWatchDevice: false, isSpatialDevice: false);
        }

        return BuildResult(
            new ViewportGeometry(safeWidth, safeHeight, safeFontScale),
            FoldablePosture.None,
            isWatchDevice: false,
            isSpatialDevice: false);
    }

    public static MultiDeviceProjectionResult FromIosSceneMetrics(
        double widthPoints,
        double heightPoints,
        double fontScale,
        bool horizontalRegular,
        bool verticalRegular,
        double safeLeft = 0d,
        double safeRight = 0d,
        double safeTop = 0d,
        double safeBottom = 0d,
        bool isSpatial = false)
    {
        var safeWidth = SanitizePositive(widthPoints);
        var safeHeight = SanitizePositive(heightPoints);
        var safeFontScale = SanitizeFontScale(fontScale);
        if (safeWidth <= 0d || safeHeight <= 0d)
        {
            return BuildResult(
                new ViewportGeometry(0d, 0d, safeFontScale),
                FoldablePosture.None,
                isWatchDevice: false,
                isSpatialDevice: isSpatial);
        }

        if (isSpatial)
        {
            return BuildResult(
                new ViewportGeometry(safeWidth, safeHeight, safeFontScale, IsSpatial: true),
                FoldablePosture.Flat,
                isWatchDevice: false,
                isSpatialDevice: true);
        }

        var leftRightAsymmetry = Math.Abs(SanitizePositive(safeLeft) - SanitizePositive(safeRight));
        var topBottomAsymmetry = Math.Abs(SanitizePositive(safeTop) - SanitizePositive(safeBottom));
        var hasAsymmetricFoldEdge = leftRightAsymmetry >= AsymmetricSafeAreaFoldThresholdPt
            || topBottomAsymmetry >= AsymmetricSafeAreaFoldThresholdPt;

        var isExpandedDualPane = AdaptiveLayoutPolicy.UseMasterDetail(safeWidth)
            && ((horizontalRegular && verticalRegular)
                || (horizontalRegular && Math.Min(safeWidth, safeHeight) >= UnfoldedRegularMinSidePt)
                || hasAsymmetricFoldEdge);

        if (isExpandedDualPane)
        {
            var hingeGap = Math.Max(DefaultCreaseHingeWidthPt, Math.Round(Math.Max(leftRightAsymmetry, topBottomAsymmetry)));
            return BuildResult(
                new ViewportGeometry(
                    safeWidth,
                    safeHeight,
                    safeFontScale,
                    HingeGap: hingeGap,
                    IsFoldableSpanning: true,
                    IsSpatial: false),
                FoldablePosture.Book,
                isWatchDevice: false,
                isSpatialDevice: false);
        }

        return BuildResult(
            new ViewportGeometry(safeWidth, safeHeight, safeFontScale),
            FoldablePosture.None,
            isWatchDevice: false,
            isSpatialDevice: false);
    }

    private static MultiDeviceProjectionResult BuildResult(
        ViewportGeometry viewport,
        FoldablePosture posture,
        bool isWatchDevice,
        bool isSpatialDevice)
    {
        var formFactor = AdaptiveLayoutPolicy.ClassifyFormFactor(viewport);
        return new MultiDeviceProjectionResult(
            Viewport: viewport,
            Posture: posture,
            ContentPadding: AdaptiveLayoutPolicy.GetRecommendedContentPadding(formFactor),
            MinTouchTarget: AdaptiveLayoutPolicy.GetRecommendedMinTouchTarget(formFactor),
            CornerRadius: AdaptiveLayoutPolicy.GetRecommendedWindowCornerRadius(formFactor),
            IsWatchDevice: isWatchDevice || formFactor == DeviceFormFactorClass.Watch,
            IsSpatialDevice: isSpatialDevice || formFactor == DeviceFormFactorClass.SpatialWindow);
    }

    private static double SanitizePositive(double value)
        => double.IsFinite(value) && value > 0d ? value : 0d;

    private static double SanitizeFontScale(double fontScale)
        => double.IsFinite(fontScale) && fontScale > 0d
            ? Math.Clamp(fontScale, 0.5d, 4.0d)
            : 1.0d;
}
