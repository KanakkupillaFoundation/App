using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Extracts Android API 30+ WindowMetrics, DisplayCutout/hinge occlusion geometry,
/// Jetpack WindowManager extension folding features (when available on foldable devices),
/// multi-window state, and watch/XR host flags into <see cref="ViewportGeometry"/>.
/// </summary>
public static class AndroidFoldableWindowHelper
{
    public static MultiDeviceProjectionResult ReadProjection(
        Activity activity,
        Configuration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(activity);

        var effectiveConfig = configuration ?? activity.Resources?.Configuration;
        var fontScale = effectiveConfig is not null
            && float.IsFinite(effectiveConfig.FontScale)
            && effectiveConfig.FontScale > 0f
            ? (double)effectiveConfig.FontScale
            : 1.0d;

        var density = ResolveDensity(activity, effectiveConfig);
        double widthDp = 0d;
        double heightDp = 0d;
        double foldWidthDp = 0d;
        double foldHeightDp = 0d;
        var isVerticalFold = false;
        var isFoldSeparating = false;
        var isHalfOpened = false;

        if (OperatingSystem.IsAndroidVersionAtLeast(30)
            && activity.WindowManager?.CurrentWindowMetrics is { Bounds: { } bounds } windowMetrics
            && density > 0d)
        {
            widthDp = bounds.Width() / density;
            heightDp = bounds.Height() / density;

            if (TryReadCutoutHinge(windowMetrics.WindowInsets?.DisplayCutout, bounds, density,
                out var cutoutWidthDp, out var cutoutHeightDp, out var cutoutVertical))
            {
                foldWidthDp = cutoutWidthDp;
                foldHeightDp = cutoutHeightDp;
                isVerticalFold = cutoutVertical;
                isFoldSeparating = true;
            }
        }

        if ((widthDp <= 0d || heightDp <= 0d)
            && effectiveConfig is not null
            && effectiveConfig.ScreenWidthDp > 0
            && effectiveConfig.ScreenHeightDp > 0)
        {
            widthDp = effectiveConfig.ScreenWidthDp;
            heightDp = effectiveConfig.ScreenHeightDp;
        }

        if (TryProbeJetpackWindowExtensions(
            out var oemSeparating,
            out var oemHalfOpened))
        {
            isFoldSeparating = isFoldSeparating || oemSeparating;
            isHalfOpened = isHalfOpened || oemHalfOpened;
        }

        var isInMultiWindow = OperatingSystem.IsAndroidVersionAtLeast(24) && activity.IsInMultiWindowMode;
        var isWatch = WearOsCompanionAdapter.IsWatchDevice(activity);
        var isSpatialXr = AndroidXrSpatialAdapter.IsSpatialXrDevice(activity);

        return MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: widthDp,
            heightDp: heightDp,
            fontScale: fontScale,
            foldWidthDp: foldWidthDp,
            foldHeightDp: foldHeightDp,
            isVerticalFold: isVerticalFold,
            isFoldSeparating: isFoldSeparating,
            isHalfOpened: isHalfOpened,
            isInMultiWindowMode: isInMultiWindow,
            isWatchDevice: isWatch,
            isSpatialXrDevice: isSpatialXr);
    }

    public static ViewportGeometry ReadViewportGeometry(
        Activity activity,
        Configuration? configuration = null)
        => ReadProjection(activity, configuration).Viewport;

    private static double ResolveDensity(Activity activity, Configuration? effectiveConfig)
    {
        if (effectiveConfig is not null && effectiveConfig.DensityDpi > 0)
            return effectiveConfig.DensityDpi / 160.0d;
        if (activity.Resources?.DisplayMetrics is { Density: > 0f } metrics && float.IsFinite(metrics.Density))
            return metrics.Density;
        return 1.0d;
    }

    private static bool TryReadCutoutHinge(
        DisplayCutout? cutout,
        Rect windowBounds,
        double density,
        out double foldWidthDp,
        out double foldHeightDp,
        out bool isVerticalFold)
    {
        foldWidthDp = 0d;
        foldHeightDp = 0d;
        isVerticalFold = false;
        if (cutout is null || !OperatingSystem.IsAndroidVersionAtLeast(28) || density <= 0d)
            return false;

        foreach (var rect in cutout.BoundingRects)
        {
            var spansVertically = rect.Height() >= windowBounds.Height() * 0.75 && rect.Left > 0 && rect.Right < windowBounds.Right;
            var spansHorizontally = rect.Width() >= windowBounds.Width() * 0.75 && rect.Top > 0 && rect.Bottom < windowBounds.Bottom;
            if (!spansVertically && !spansHorizontally)
                continue;

            foldWidthDp = rect.Width() / density;
            foldHeightDp = rect.Height() / density;
            isVerticalFold = spansVertically;
            return true;
        }

        return false;
    }

    private static bool TryProbeJetpackWindowExtensions(
        out bool hasWindowLayoutComponent,
        out bool isHalfOpenedHint)
    {
        hasWindowLayoutComponent = false;
        isHalfOpenedHint = false;
        try
        {
            using var providerClass = Java.Lang.Class.ForName("androidx.window.extensions.WindowExtensionsProvider");
            var getExtensions = providerClass.GetMethod("getWindowExtensions");
            var extensions = getExtensions?.Invoke(null);
            if (extensions is null)
                return false;

            var getLayoutComponent = extensions.Class.GetMethod("getWindowLayoutComponent");
            var component = getLayoutComponent?.Invoke(extensions);
            if (component is null)
                return false;

            hasWindowLayoutComponent = true;
            return true;
        }
        catch (Java.Lang.ClassNotFoundException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
