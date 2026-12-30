using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Views;
using AdaptiveLayoutPolicy = Kanakkupilla.UI.Services.AdaptiveLayoutPolicy;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class MultiDeviceWave17IntegrationTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public void AndroidMetricsProjection_ClassifiesFoldablePosturesMultiWindowWatchAndSpatialXr()
    {
        var outerCompact = MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: 412,
            heightDp: 915,
            fontScale: 1.0);
        Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(outerCompact.Viewport));
        Assert.Equal(FoldablePosture.None, outerCompact.Posture);
        Assert.False(outerCompact.Viewport.IsFoldableSpanning);

        var bookHalfOpened = MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: 880,
            heightDp: 900,
            fontScale: 1.15,
            foldWidthDp: 24,
            foldHeightDp: 900,
            isVerticalFold: true,
            isFoldSeparating: true,
            isHalfOpened: true);
        Assert.Equal(DeviceFormFactorClass.FoldableDualPane, AdaptiveLayoutPolicy.ClassifyFormFactor(bookHalfOpened.Viewport));
        Assert.Equal(FoldablePosture.Book, bookHalfOpened.Posture);
        Assert.True(bookHalfOpened.Viewport.IsFoldableSpanning);
        Assert.Equal(24d, bookHalfOpened.Viewport.HingeGap);

        var tabletop = MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: 900,
            heightDp: 860,
            fontScale: 1.0,
            foldWidthDp: 900,
            foldHeightDp: 28,
            isVerticalFold: false,
            isFoldSeparating: true,
            isHalfOpened: true);
        Assert.Equal(FoldablePosture.Tabletop, tabletop.Posture);
        Assert.Equal(28d, tabletop.Viewport.HingeGap);

        var splitMultiWindow = MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: 420,
            heightDp: 900,
            fontScale: 1.0,
            foldWidthDp: 24,
            isVerticalFold: true,
            isFoldSeparating: true,
            isHalfOpened: false,
            isInMultiWindowMode: true);
        Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(splitMultiWindow.Viewport));
        Assert.Equal(0d, splitMultiWindow.Viewport.HingeGap);

        var wearOs = MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: 227,
            heightDp: 227,
            fontScale: 1.0,
            isWatchDevice: true);
        Assert.Equal(DeviceFormFactorClass.Watch, AdaptiveLayoutPolicy.ClassifyFormFactor(wearOs.Viewport));
        Assert.True(wearOs.IsWatchDevice);
        Assert.Equal(40d, wearOs.MinTouchTarget);
        Assert.Equal(10d, wearOs.ContentPadding);

        var androidXr = MultiDeviceViewportProjection.FromAndroidMetrics(
            widthDp: 1180,
            heightDp: 820,
            fontScale: 1.0,
            foldWidthDp: 16,
            isFoldSeparating: true,
            isSpatialXrDevice: true);
        Assert.Equal(DeviceFormFactorClass.SpatialWindow, AdaptiveLayoutPolicy.ClassifyFormFactor(androidXr.Viewport));
        Assert.True(androidXr.IsSpatialDevice);
        Assert.Equal(32d, androidXr.CornerRadius);
    }

    [Fact]
    public void IosSceneMetricsProjection_ClassifiesCompactRegularDualPaneAndAsymmetricSafeAreas()
    {
        var compactOuter = MultiDeviceViewportProjection.FromIosSceneMetrics(
            widthPoints: 390,
            heightPoints: 844,
            fontScale: 1.0,
            horizontalRegular: false,
            verticalRegular: true);
        Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(compactOuter.Viewport));
        Assert.False(compactOuter.Viewport.IsFoldableSpanning);

        var unfoldedDualPane = MultiDeviceViewportProjection.FromIosSceneMetrics(
            widthPoints: 844,
            heightPoints: 780,
            fontScale: 1.0,
            horizontalRegular: true,
            verticalRegular: true,
            safeLeft: 0,
            safeRight: 20);
        Assert.Equal(DeviceFormFactorClass.FoldableDualPane, AdaptiveLayoutPolicy.ClassifyFormFactor(unfoldedDualPane.Viewport));
        Assert.True(unfoldedDualPane.Viewport.IsFoldableSpanning);
        Assert.True(unfoldedDualPane.Viewport.HingeGap >= 24d);

        var slideOverCollapsed = MultiDeviceViewportProjection.FromIosSceneMetrics(
            widthPoints: 375,
            heightPoints: 768,
            fontScale: 1.0,
            horizontalRegular: false,
            verticalRegular: true);
        Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(slideOverCollapsed.Viewport));

        var visionSpatial = MultiDeviceViewportProjection.FromIosSceneMetrics(
            widthPoints: 1280,
            heightPoints: 720,
            fontScale: 1.0,
            horizontalRegular: true,
            verticalRegular: true,
            isSpatial: true);
        Assert.Equal(DeviceFormFactorClass.SpatialWindow, AdaptiveLayoutPolicy.ClassifyFormFactor(visionSpatial.Viewport));
        Assert.True(visionSpatial.IsSpatialDevice);
    }

    [Fact]
    public async Task ContinuityStateViewportChanged_UpdatesDashboardShellAndChildFoldableViews()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MultiDeviceWave17IntegrationTests));
        await session.Dispatch(() =>
        {
            MultiDeviceContinuityState.Shared.Clear();
            var dashboard = new DashboardView();
            var spatialShell = Assert.IsType<InnvtSpatialShell>(dashboard.FindControl<InnvtSpatialShell>("SpatialShell"));
            var txView = new TransactionListView { Width = 880, Height = 900 };
            spatialShell.MainContent = txView;

            var window = new Window { Width = 880, Height = 900, Content = dashboard };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.True(MultiDeviceContinuityState.Shared.TryUpdateViewport(
                    new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 28, IsFoldableSpanning: true)));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.False(spatialShell.IsCompactLayout);

                Assert.True(MultiDeviceContinuityState.Shared.TryUpdateViewport(
                    new ViewportGeometry(1280, 720, FontScale: 1.0, IsSpatial: true)));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.False(spatialShell.IsCompactLayout);
            }
            finally
            {
                window.Close();
                MultiDeviceContinuityState.Shared.Clear();
            }
        }, CancellationToken.None);
    }
}
