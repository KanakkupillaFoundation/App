using CoreFoundation;
using CoreGraphics;
using Foundation;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using UIKit;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>
/// Tracks active iOS window-scene geometry and Dynamic Type scaling without deprecated
/// screen or application-window APIs, updating <see cref="MultiDeviceContinuityState.Shared"/>.
/// </summary>
public sealed class IosAdaptiveViewportObserver : IPlatformCallbackLifetime, IDisposable
{
    private readonly object _gate = new();
    private readonly IAccessibilityService? _accessibilityService;
    private readonly List<NSObject> _observers = [];
    private bool _initialized;
    private bool _accessibilitySubscribed;
    private bool _retired;
    private bool _disposed;

    public IosAdaptiveViewportObserver(IAccessibilityService? accessibilityService = null)
    {
        _accessibilityService = accessibilityService;
    }

    public static ViewportGeometry CreateViewportGeometry(
        nfloat widthPoints,
        nfloat heightPoints,
        double fontScale,
        bool hasDualPaneHinge = false)
    {
        var rawWidth = (double)widthPoints;
        var rawHeight = (double)heightPoints;
        var safeWidth = double.IsFinite(rawWidth) && rawWidth > 0 ? rawWidth : 0d;
        var safeHeight = double.IsFinite(rawHeight) && rawHeight > 0 ? rawHeight : 0d;
        var safeFontScale = double.IsFinite(fontScale) && fontScale > 0
            ? Math.Clamp(fontScale, 0.5d, 4.0d)
            : 1.0d;
        var hingeGap = hasDualPaneHinge ? MultiDeviceLayoutClassifier.DefaultFoldableHingeGap : 0d;
        return new ViewportGeometry(
            safeWidth,
            safeHeight,
            safeFontScale,
            HingeGap: hingeGap,
            IsFoldableSpanning: hasDualPaneHinge);
    }

    public void InitializeNativeCallbacks()
    {
        if (!NSThread.IsMain)
            throw new InvalidOperationException("Initialize iOS viewport observer on the main thread.");

        var addedObservers = new List<NSObject>(4);
        lock (_gate)
        {
            if (_retired || _disposed)
                throw new ObjectDisposedException(nameof(IosAdaptiveViewportObserver));
            if (_initialized)
                return;
            _initialized = true;
        }

        try
        {
            var center = NSNotificationCenter.DefaultCenter;
            addedObservers.Add(center.AddObserver(UIScene.WillConnectNotification, OnNotification));
            addedObservers.Add(center.AddObserver(UIScene.DidActivateNotification, OnNotification));
            addedObservers.Add(center.AddObserver(UIScene.DidDisconnectNotification, OnNotification));
            addedObservers.Add(center.AddObserver(UIWindow.DidBecomeVisibleNotification, OnNotification));
            addedObservers.Add(center.AddObserver(UIDevice.OrientationDidChangeNotification, OnNotification));
            addedObservers.Add(center.AddObserver(UIApplication.ContentSizeCategoryChangedNotification, OnNotification));

            var shouldRelease = false;
            lock (_gate)
            {
                if (_retired || _disposed)
                {
                    shouldRelease = true;
                }
                else
                {
                    _observers.AddRange(addedObservers);
                    if (_accessibilityService is not null && !_accessibilitySubscribed)
                    {
                        _accessibilityService.FontScaleChanged += OnAccessibilityFontScaleChanged;
                        _accessibilitySubscribed = true;
                    }
                }
            }

            if (shouldRelease)
            {
                ReleaseObservers(addedObservers.ToArray());
                return;
            }
        }
        catch
        {
            ReleaseObservers(addedObservers.ToArray());
            throw;
        }

        PublishActiveViewport();
    }

    public void RetireNativeCallbacks()
    {
        NSObject[] tokens;
        var unsubscribeAccessibility = false;
        lock (_gate)
        {
            if (_retired)
                return;
            _retired = true;
            tokens = _observers.ToArray();
            _observers.Clear();
            if (_accessibilitySubscribed)
            {
                _accessibilitySubscribed = false;
                unsubscribeAccessibility = true;
            }
        }

        if (unsubscribeAccessibility && _accessibilityService is not null)
            _accessibilityService.FontScaleChanged -= OnAccessibilityFontScaleChanged;

        if (tokens.Length == 0)
            return;

        if (NSThread.IsMain)
            ReleaseObservers(tokens);
        else
            DispatchQueue.MainQueue.DispatchAsync(() => ReleaseObservers(tokens));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        RetireNativeCallbacks();
    }

    private void OnNotification(NSNotification notification)
        => DispatchPublish();

    private void OnAccessibilityFontScaleChanged(double _)
        => DispatchPublish();

    private void DispatchPublish()
    {
        lock (_gate)
        {
            if (_retired || _disposed)
                return;
        }

        if (NSThread.IsMain)
            PublishActiveViewport();
        else
            DispatchQueue.MainQueue.DispatchAsync(PublishActiveViewport);
    }

    private void PublishActiveViewport()
    {
        lock (_gate)
        {
            if (_retired || _disposed)
                return;
        }

        var scene = FindActiveWindowScene();
        if (scene is null)
            return;

        var bounds = ReadSceneBounds(scene);
        var fontScale = ReadCurrentFontScale(scene);
        var geometry = CreateSceneViewportGeometry(scene, bounds, fontScale);
        MultiDeviceContinuityState.Shared.TryUpdateViewport(geometry);
    }

    private static ViewportGeometry CreateSceneViewportGeometry(
        UIWindowScene scene,
        CGRect bounds,
        double fontScale)
    {
        var traits = scene.TraitCollection;
        var horizontalRegular = traits.HorizontalSizeClass == UIUserInterfaceSizeClass.Regular;
        var verticalRegular = traits.VerticalSizeClass == UIUserInterfaceSizeClass.Regular;
        var safeArea = ReadSafeAreaInsets(scene);

        return MultiDeviceViewportProjection.FromIosSceneMetrics(
            widthPoints: bounds.Width,
            heightPoints: bounds.Height,
            fontScale: fontScale,
            horizontalRegular: horizontalRegular,
            verticalRegular: verticalRegular,
            safeLeft: safeArea.Left,
            safeRight: safeArea.Right,
            safeTop: safeArea.Top,
            safeBottom: safeArea.Bottom,
            isSpatial: false).Viewport;
    }

    private static UIEdgeInsets ReadSafeAreaInsets(UIWindowScene scene)
    {
        if (scene.KeyWindow is { } keyWindow)
            return keyWindow.SafeAreaInsets;

        foreach (var window in scene.Windows)
        {
            if (!window.Hidden)
                return window.SafeAreaInsets;
        }

        return UIEdgeInsets.Zero;
    }

    private static UIWindowScene? FindActiveWindowScene()
    {
        var scenes = UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .ToArray();
        return scenes.FirstOrDefault(scene => scene.ActivationState == UISceneActivationState.ForegroundActive)
            ?? scenes.FirstOrDefault(scene => scene.ActivationState == UISceneActivationState.ForegroundInactive)
            ?? scenes.FirstOrDefault();
    }

    private static CGRect ReadSceneBounds(UIWindowScene scene)
    {
        if (OperatingSystem.IsIOSVersionAtLeast(26))
        {
            var effectiveBounds = scene.EffectiveGeometry.CoordinateSpace.Bounds;
            if (effectiveBounds.Width > 0 && effectiveBounds.Height > 0)
                return effectiveBounds;
        }

        if (scene.KeyWindow is { } keyWindow && keyWindow.Bounds.Width > 0 && keyWindow.Bounds.Height > 0)
            return keyWindow.Bounds;

        foreach (var window in scene.Windows)
        {
            if (!window.Hidden && window.Bounds.Width > 0 && window.Bounds.Height > 0)
                return window.Bounds;
        }

        return scene.EffectiveGeometry.SystemFrame;
    }

    private double ReadCurrentFontScale(UIWindowScene scene)
    {
        var category = scene.TraitCollection.PreferredContentSizeCategory;
        if (string.IsNullOrEmpty(category))
            category = UIApplication.SharedApplication.PreferredContentSizeCategory?.ToString();

        if (string.IsNullOrEmpty(category) && _accessibilityService is not null)
            return _accessibilityService.FontScale;

        return MapContentSizeToScale(category);
    }

    private static double MapContentSizeToScale(string? category)
        => category switch
        {
            "UICTContentSizeCategoryXS" => 0.82,
            "UICTContentSizeCategoryS" => 0.88,
            "UICTContentSizeCategoryM" => 0.94,
            "UICTContentSizeCategoryL" => 1.0,
            "UICTContentSizeCategoryXL" => 1.12,
            "UICTContentSizeCategoryXXL" => 1.24,
            "UICTContentSizeCategoryXXXL" => 1.35,
            "UICTContentSizeCategoryAccessibilityM" => 1.6,
            "UICTContentSizeCategoryAccessibilityL" => 1.9,
            "UICTContentSizeCategoryAccessibilityXL" => 2.35,
            "UICTContentSizeCategoryAccessibilityXXL" => 2.75,
            "UICTContentSizeCategoryAccessibilityXXXL" => 3.1,
            _ => 1.0,
        };

    private static void ReleaseObservers(NSObject[] observers)
    {
        var center = NSNotificationCenter.DefaultCenter;
        foreach (var observer in observers)
        {
            try { center.RemoveObserver(observer); }
            finally { observer.Dispose(); }
        }
    }
}
