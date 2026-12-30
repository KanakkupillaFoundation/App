using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using Android.Views;
using AndroidX.Activity;
using AndroidX.Core.View;
using Avalonia.Android;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Platform.Android.Services;
using Kanakkupilla.UI;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Platform.Android;

[Activity(
    Label = "Kanakkupilla",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const string ContinuityStateBundleKey = "kanakkupilla.continuity.envelope.v1";

    private AppBackPressedCallback? _backPressedCallback;
    private AndroidPrivacyShield? _privacyShield;
    private bool _isResumed;

    protected override void OnResume()
    {
        base.OnResume();

        App.Services?.GetService<IAppLifecycleCoordinator>()?.OnForegrounded();
        _isResumed = true;
        _privacyShield?.Hide();
        Window?.ClearFlags(WindowManagerFlags.Secure);
        _backPressedCallback?.AttachNavigation(
            App.Services?.GetService<INavigationService>());

        // Check if user changed system font size while app was in background
        if (App.Services?.GetService<IAccessibilityService>() is AndroidAccessibilityService a11y)
        {
            a11y.CheckForChanges();
        }
        UpdateContinuityViewportMetrics();
        UpdatePresentationActivity(true);
    }

    protected override void OnPause()
    {
        _privacyShield?.Show();
        Window?.AddFlags(WindowManagerFlags.Secure);

        _isResumed = false;
        App.Services?.GetService<IAppLifecycleCoordinator>()?.OnBackgrounded();
        UpdatePresentationActivity(false);
        base.OnPause();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);

        if (!hasFocus)
        {
            _privacyShield?.Show();
            Window?.AddFlags(WindowManagerFlags.Secure);
            return;
        }

        if (!_isResumed)
            return;

        App.Services?.GetService<IAppLifecycleCoordinator>()?.OnForegrounded();
        _privacyShield?.Hide();
        Window?.ClearFlags(WindowManagerFlags.Secure);
        UpdatePresentationActivity(true);
    }

    protected override void OnUserLeaveHint()
    {
        _privacyShield?.Show();
        Window?.AddFlags(WindowManagerFlags.Secure);
        base.OnUserLeaveHint();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        if (savedInstanceState?.GetString(ContinuityStateBundleKey) is { } continuityJson)
            MultiDeviceContinuityState.Shared.TryRestoreEnvelopeJson(continuityJson, out _);

        base.OnCreate(savedInstanceState);
        _privacyShield = new AndroidPrivacyShield(this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            SetRecentsScreenshotEnabled(false);

        var originalActivities = App.Services?.GetService<AndroidActivityProvider>();
        originalActivities?.Set(this);
        _backPressedCallback = new AppBackPressedCallback(this, originalActivities);
        _backPressedCallback.AttachNavigation(
            App.Services?.GetService<INavigationService>());
        OnBackPressedDispatcher.AddCallback(_backPressedCallback);
        HandleNotificationActivation(Intent);
        UpdateContinuityViewportMetrics();

        // Reinforce edge-to-edge after Avalonia initializes
        // (Avalonia may reset WindowCompat settings during its init)
        if (Window != null)
        {
            WindowCompat.SetDecorFitsSystemWindows(Window, false);

            // Deprecated on API 35+, but required for edge-to-edge on API 24–34.
            // Android 15 (API 35) enforces edge-to-edge automatically.
#pragma warning disable CA1422
            Window.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
            Window.SetNavigationBarColor(global::Android.Graphics.Color.Transparent);
#pragma warning restore CA1422

            // Contrast enforcement is disabled via XML theme attributes
            // (android:enforceStatusBarContrast and android:enforceNavigationBarContrast)
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        UpdateContinuityViewportMetrics(newConfig);
        if (App.Services?.GetService<IAccessibilityService>() is AndroidAccessibilityService a11y)
            a11y.CheckForChanges();
    }

    public override void OnMultiWindowModeChanged(bool isInMultiWindowMode, Configuration? newConfig)
    {
        base.OnMultiWindowModeChanged(isInMultiWindowMode, newConfig);
        UpdateContinuityViewportMetrics(newConfig);
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (MultiDeviceContinuityState.Shared.CurrentEnvelope is { } envelope
            && envelope.Validate() == DeviceContinuityValidationStatus.Valid)
        {
            outState.PutString(ContinuityStateBundleKey, MultiDeviceContinuityState.Serialize(envelope));
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        HandleNotificationActivation(intent);
    }

    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (App.Services?.GetService<ILocalNotificationService>() is AndroidLocalNotificationService notifications)
            notifications.OnRequestPermissionsResult(requestCode, grantResults);
    }

    protected override void OnDestroy()
    {
        _backPressedCallback?.Detach();
        _backPressedCallback = null;
        _privacyShield?.Dispose();
        _privacyShield = null;
        UpdatePresentationActivity(false);
        App.Services?.GetService<AndroidActivityProvider>()?.Clear(this);
        base.OnDestroy();
    }

    private void UpdatePresentationActivity(bool active)
    {
        try
        {
            if (ReferenceEquals(App.Services?.GetService<AndroidActivityProvider>()?.Current, this))
                App.UpdatePresentationActivity(active);
        }
        catch (Exception failure)
        {
            System.Diagnostics.Trace.TraceError("Optional presentation activity: {0}", failure);
        }
    }

    private void UpdateContinuityViewportMetrics(Configuration? configuration = null)
    {
        var viewport = ReadCurrentViewportMetrics(configuration);
        MultiDeviceContinuityState.Shared.TryUpdateViewport(viewport);
    }

    private ViewportGeometry ReadCurrentViewportMetrics(Configuration? configuration = null)
        => AndroidFoldableWindowHelper.ReadViewportGeometry(this, configuration);

    private static void HandleNotificationActivation(Intent? intent)
    {
        if (App.Services?.GetService<ILocalNotificationService>() is AndroidLocalNotificationService notifications)
            notifications.HandleActivation(intent);
    }

    private sealed class AppBackPressedCallback(MainActivity activity, AndroidActivityProvider? originalActivities)
        : OnBackPressedCallback(false)
    {
        private INavigationService? _navigation;
        private object? _attachmentEpoch;
        private bool _detached;
        private bool _attachmentReady;
        private readonly Func<bool> _isOriginalActivity = () => originalActivities is not null
            && ReferenceEquals(originalActivities.Current, activity) && activity._isResumed
            && !activity.IsFinishing && !activity.IsDestroyed;

        public void AttachNavigation(INavigationService? navigation)
        {
            _attachmentReady = false;
            _attachmentEpoch = null; // Every sameNav/OnResume publication closes old input first.
            if (_detached) { Enabled = false; return; }
            var epoch = new object();
            _attachmentEpoch = epoch;
            if (!ReferenceEquals(_navigation, navigation))
            {
                // Keep the original receiver if its borrowed removal throws; input remains closed.
                if (_navigation is not null)
                    _navigation.BackRequestAvailabilityChanged -= OnBackRequestAvailabilityChanged;
                if (_detached || !ReferenceEquals(epoch, _attachmentEpoch)) return;
                _navigation = navigation; // Retain new receiver before its borrowed subscription.
                if (navigation is not null)
                    navigation.BackRequestAvailabilityChanged += OnBackRequestAvailabilityChanged;
            }
            if (_detached || !ReferenceEquals(epoch, _attachmentEpoch)) return;
            SyncEnabledState();
            if (!_detached && ReferenceEquals(epoch, _attachmentEpoch)) _attachmentReady = true;
        }

        public override void HandleOnBackPressed()
        {
            var navigation = _navigation;
            var epoch = _attachmentEpoch;
            // One immutable event origin; A->B->A or sameNav republication cannot revive it.
            Func<bool> isOriginalEntry = () => !_detached && _attachmentReady && epoch is not null
                && ReferenceEquals(epoch, _attachmentEpoch) && ReferenceEquals(navigation, _navigation)
                && _isOriginalActivity();
            var dashboardOrigin = false;
            try
            {
                // The actual app singleton is this concrete presentation owner; never raw-fallback an unknown one.
                if (navigation is not NavigationService original) return;
                var admitted = original.TryHandleRootBackRequest(isOriginalEntry, out var handled, out dashboardOrigin);
                if (dashboardOrigin)
                {
                    if (admitted && handled) SyncOriginalEnabledState(original, isOriginalEntry);
                    return; // Consumption is distinct from admission and raw false/true.
                }
                if (admitted && handled)
                {
                    SyncEnabledState();
                    return;
                }
            }
            catch
            {
                // The presentation owner already retained original Dashboard failure and closes its input.
                if (dashboardOrigin) return;
                // Preserve the original initial non-Dashboard fallback policy.
            }

            Enabled = false;
            activity.OnBackPressedDispatcher.OnBackPressed();
            SyncEnabledState();
        }

        public void Detach()
        {
            _detached = true;
            _attachmentReady = false;
            _attachmentEpoch = null; // Close before borrowed unsubscribe/Remove callbacks.
            if (_navigation is not null)
            {
                var original = _navigation;
                original.BackRequestAvailabilityChanged -= OnBackRequestAvailabilityChanged;
                _navigation = null;
            }
            Remove();
        }

        private void OnBackRequestAvailabilityChanged(bool canHandleBack)
            => activity.RunOnUiThread(() => Enabled = canHandleBack);

        private void SyncOriginalEnabledState(NavigationService originalNavigation, Func<bool> isOriginalEntry)
        {
            if (!isOriginalEntry()) return;
            var received = originalNavigation.CanHandleBackRequest;
            if (!isOriginalEntry()) return;
            activity.RunOnUiThread(() =>
            {
                if (isOriginalEntry()) Enabled = received;
            });
        }

        private void SyncEnabledState()
        {
            var canHandleBack = _navigation?.CanHandleBackRequest == true;
            if (activity.IsFinishing || activity.IsDestroyed)
                return;

            activity.RunOnUiThread(() => Enabled = canHandleBack);
        }
    }
}
