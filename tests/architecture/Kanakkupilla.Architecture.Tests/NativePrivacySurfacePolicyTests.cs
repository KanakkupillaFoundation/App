namespace Kanakkupilla.Architecture.Tests;

public sealed class NativePrivacySurfacePolicyTests
{
    [Fact]
    public void Android_suppresses_recents_images_without_disabling_active_screenshots()
    {
        var source = Read("src/Kanakkupilla.Platform.Android/MainActivity.cs");
        var shieldSource = Read("src/Kanakkupilla.Platform.Android/Services/AndroidPrivacyShield.cs");

        Assert.Contains("SetRecentsScreenshotEnabled(false)", source, StringComparison.Ordinal);
        Assert.Contains("Window?.AddFlags(WindowManagerFlags.Secure)", source, StringComparison.Ordinal);
        Assert.Contains("Window?.ClearFlags(WindowManagerFlags.Secure)", source, StringComparison.Ordinal);
        Assert.Contains("protected override void OnUserLeaveHint()", source, StringComparison.Ordinal);
        Assert.Contains("public override void OnWindowFocusChanged(bool hasFocus)", source, StringComparison.Ordinal);
        Assert.Contains("_privacyShield?.Show()", source, StringComparison.Ordinal);
        Assert.Contains("_privacyShield?.Hide()", source, StringComparison.Ordinal);
        Assert.Contains("OperatingSystem.IsAndroidVersionAtLeast(33)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("if (!OperatingSystem.IsAndroidVersionAtLeast(33))", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Window?.SetFlags(WindowManagerFlags.Secure", source, StringComparison.Ordinal);
        Assert.Contains("root.AddView(", shieldSource, StringComparison.Ordinal);
        Assert.Contains("_shield.BringToFront()", shieldSource, StringComparison.Ordinal);
        Assert.Contains("_shield.Visibility = ViewStates.Gone", shieldSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Apple_covers_windows_before_backgrounding_and_uncovers_after_foreground_locking()
    {
        var delegateSource = Read("src/Kanakkupilla.Platform.iOS/AppDelegate.cs");
        var observersSource = Read("src/Kanakkupilla.Platform.iOS/Services/IosLifecycleObservers.cs");
        var shieldSource = Read("src/Kanakkupilla.Platform.iOS/Services/IosPrivacyShield.cs");

        Assert.Contains("new IosLifecycleObservers(", delegateSource, StringComparison.Ordinal);

        var resignStart = observersSource.IndexOf("private void OnWillResignActive()", StringComparison.Ordinal);
        var backgroundStart = observersSource.IndexOf("private void OnDidEnterBackground()", StringComparison.Ordinal);
        var activateStart = observersSource.IndexOf("private void OnDidBecomeActive()", StringComparison.Ordinal);
        var activateEnd = observersSource.IndexOf("private void RunCallback(", StringComparison.Ordinal);
        Assert.True(resignStart >= 0 && backgroundStart > resignStart
            && activateStart > backgroundStart && activateEnd > activateStart);
        var resignSource = observersSource[resignStart..backgroundStart];
        var backgroundSource = observersSource[backgroundStart..activateStart];
        var activateSource = observersSource[activateStart..activateEnd];
        Assert.Contains("_privacyShield.Show()", resignSource, StringComparison.Ordinal);
        Assert.DoesNotContain("OnBackgrounded()", resignSource, StringComparison.Ordinal);
        Assert.Contains("OnBackgrounded()", backgroundSource, StringComparison.Ordinal);
        var activateLock = activateSource.IndexOf("OnForegrounded()", StringComparison.Ordinal);
        var activateHide = activateSource.IndexOf("_privacyShield.Hide()", StringComparison.Ordinal);
        Assert.True(activateLock >= 0 && activateHide > activateLock);
        Assert.Contains("AddOriginalObserver(UIApplication.WillResignActiveNotification, OnWillResignActive)", observersSource, StringComparison.Ordinal);
        Assert.Contains("AddOriginalObserver(UIApplication.DidEnterBackgroundNotification, OnDidEnterBackground)", observersSource, StringComparison.Ordinal);
        Assert.Contains("AddOriginalObserver(UIApplication.DidBecomeActiveNotification, OnDidBecomeActive)", observersSource, StringComparison.Ordinal);
        Assert.Contains("UIApplication.SharedApplication.ConnectedScenes", shieldSource, StringComparison.Ordinal);
        Assert.Contains("window.AddSubview(shield)", shieldSource, StringComparison.Ordinal);
        Assert.Contains("window.BringSubviewToFront(shield)", shieldSource, StringComparison.Ordinal);
        Assert.Contains("shield?.RemoveFromSuperview()", shieldSource, StringComparison.Ordinal);
    }

    private static string Read(string relativePath)
        => RepositoryFiles.Read(relativePath);
}
