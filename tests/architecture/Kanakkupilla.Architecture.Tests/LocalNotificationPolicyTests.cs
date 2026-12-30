using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class LocalNotificationPolicyTests
{
    [Fact]
    public void Shared_scheduler_uses_private_generic_content_and_stable_alert_identifiers()
    {
        var source = Read("src/Kanakkupilla.Application/Services/LocalNotificationSchedulePlanner.cs");

        Assert.Contains("Kanakkupilla reminder", source, StringComparison.Ordinal);
        Assert.Contains("Unlock Kanakkupilla to review it.", source, StringComparison.Ordinal);
        Assert.Contains("$\"{LocalNotificationIdentifiers.AlertPrefix}{alert.Id:N}\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("alert.Title", source, StringComparison.Ordinal);
        Assert.DoesNotContain("alert.Message", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Android_uses_inexact_private_alarms_without_remote_notification_code()
    {
        var manifest = RepositoryFiles.LoadXml(
            "src/Kanakkupilla.Platform.Android/Properties/AndroidManifest.xml");
        XNamespace android = "http://schemas.android.com/apk/res/android";
        var permissions = manifest
            .Descendants("uses-permission")
            .Select(element => (string?)element.Attribute(android + "name"))
            .Where(name => name is not null)
            .ToArray();
        var source = Read(
            "src/Kanakkupilla.Platform.Android/Services/AndroidLocalNotificationService.cs");

        Assert.Contains("android.permission.POST_NOTIFICATIONS", permissions);
        Assert.Contains("android.permission.RECEIVE_BOOT_COMPLETED", permissions);
        Assert.DoesNotContain("android.permission.SCHEDULE_EXACT_ALARM", permissions);
        Assert.DoesNotContain("android.permission.USE_EXACT_ALARM", permissions);
        // INTERNET belongs to the independently reviewed optional FX adapter.
        // Notification delivery and its persisted content remain entirely local.
        Assert.DoesNotContain("HttpClient", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ExchangeRateApi", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Firebase", source, StringComparison.Ordinal);
        Assert.Contains("SetAndAllowWhileIdle", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SetExact", source, StringComparison.Ordinal);
        Assert.Contains("FileCreationMode.Private", source, StringComparison.Ordinal);
        Assert.Contains("NotificationVisibility.Private", source, StringComparison.Ordinal);
        Assert.Contains("ShouldShowRequestPermissionRationale", source, StringComparison.Ordinal);
        Assert.Contains("LocalNotificationAuthorizationStatus.SettingsRequired", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Android_reschedules_owned_requests_after_reboot_app_update_and_clock_changes()
    {
        var source = Read(
            "src/Kanakkupilla.Platform.Android/Services/AndroidLocalNotificationService.cs");
        var receiver = Read(
            "src/Kanakkupilla.Platform.Android/Native/LocalNotificationReceiver.cs");

        Assert.Contains("Intent.ActionBootCompleted", receiver, StringComparison.Ordinal);
        Assert.Contains("Intent.ActionMyPackageReplaced", receiver, StringComparison.Ordinal);
        Assert.Contains("Intent.ActionTimeChanged", receiver, StringComparison.Ordinal);
        Assert.Contains("Intent.ActionTimezoneChanged", receiver, StringComparison.Ordinal);
        Assert.Contains("Exported = false", receiver, StringComparison.Ordinal);
        Assert.Contains("ReschedulePersisted(context)", receiver, StringComparison.Ordinal);
        Assert.Contains("ResolveDelivery(stored.LocalDeliveryTime)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Apple_hosts_share_contextual_authorization_and_owned_calendar_requests()
    {
        var source = Read("src/Kanakkupilla.Platform.Apple/AppleLocalNotificationService.cs");

        Assert.Contains("RequestAuthorizationAsync", source, StringComparison.Ordinal);
        Assert.Contains("UNCalendarNotificationTrigger.CreateTrigger", source, StringComparison.Ordinal);
        Assert.Contains(".Where(LocalNotificationIdentifiers.IsOwned)", source, StringComparison.Ordinal);
        Assert.Contains("RemovePendingNotificationRequests(ownedIdentifiers)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RemoveAllPendingNotificationRequests", source, StringComparison.Ordinal);
        Assert.Contains("DidReceiveNotificationResponse", source, StringComparison.Ordinal);
        Assert.Contains("PublishActivation(notificationActivation)", source, StringComparison.Ordinal);
        Assert.Contains("owner.RunNativeCallback(() => owner.HandleActivation", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Desktop_hosts_use_native_Apple_and_Windows_notification_implementations()
    {
        var project = Read(
            "src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj");
        var factory = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/DesktopLocalNotificationFactory.cs");
        var windows = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/Windows/WindowsLocalNotificationService.cs");
        var manifest = Read("packaging/windows/Package.appxmanifest");

        Assert.Contains("net10.0-macos", project, StringComparison.Ordinal);
        Assert.Contains("net10.0-windows10.0.19041.0", project, StringComparison.Ordinal);
        Assert.Contains("Microsoft.WindowsAppSDK", project, StringComparison.Ordinal);
        Assert.Contains("WindowsAppSDKSelfContained", project, StringComparison.Ordinal);
        Assert.Contains("new AppleLocalNotificationService(work)", factory, StringComparison.Ordinal);
        Assert.Contains("new WindowsLocalNotificationService()", factory, StringComparison.Ordinal);
        Assert.Contains("ScheduledToastNotification", windows, StringComparison.Ordinal);
        Assert.Contains("NotificationInvoked", windows, StringComparison.Ordinal);
        Assert.Contains("AppNotificationSetting.Enabled", windows, StringComparison.Ordinal);
        Assert.Contains("windows.toastNotificationActivation", manifest, StringComparison.Ordinal);
        Assert.Contains("windows.comServer", manifest, StringComparison.Ordinal);
    }

    [Fact]
    public void Consent_is_two_stage_and_activation_never_bypasses_lock()
    {
        var settings = Read("src/Kanakkupilla.UI/Features/Settings/SettingsViewModel.cs");
        var router = Read("src/Kanakkupilla.UI/Services/LocalNotificationActivationRouter.cs");

        var toggle = settings.IndexOf("private async Task ToggleNotificationsAsync()", StringComparison.Ordinal);
        Assert.True(toggle >= 0);
        var rationale = settings.IndexOf(
            "NativeAccessPurpose.LocalNotifications",
            toggle,
            StringComparison.Ordinal);
        var request = rationale < 0
            ? -1
            : settings.IndexOf("_localNotificationCoordinator.EnableAsync(owner.Token)", rationale, StringComparison.Ordinal);
        Assert.True(toggle >= 0 && toggle < rationale && rationale < request);

        var routeStart = router.IndexOf("public bool TryRoutePending()", StringComparison.Ordinal);
        var routeEnd = router.IndexOf("private void OnActivated(", StringComparison.Ordinal);
        Assert.True(routeStart >= 0 && routeEnd > routeStart);
        var routeSource = router[routeStart..routeEnd];
        var lockRead = routeSource.IndexOf("var unlocked = _lockState.IsUnlocked;", StringComparison.Ordinal);
        Assert.True(lockRead >= 0);
        var locked = routeSource.IndexOf("if (!unlocked)", lockRead, StringComparison.Ordinal);
        Assert.True(locked > lockRead);
        var lockView = routeSource.IndexOf("NavigateAndClear<LockViewModel>()", locked, StringComparison.Ordinal);
        Assert.True(lockView > locked);
        var lockedReturn = routeSource.IndexOf("return false;", lockView, StringComparison.Ordinal);
        var clear = routeSource.IndexOf("_notifications.ClearPendingActivation()", locked, StringComparison.Ordinal);
        var route = routeSource.IndexOf("Route(activation.Route)", locked, StringComparison.Ordinal);
        Assert.True(lockView < lockedReturn && lockedReturn < clear && clear < route);
    }

    [Fact]
    public void Android_activity_declares_resize_soft_input_for_form_and_reminder_flows()
    {
        var activitySource = Read("src/Kanakkupilla.Platform.Android/MainActivity.cs");
        Assert.Contains("WindowSoftInputMode = SoftInput.AdjustResize", activitySource, StringComparison.Ordinal);
    }

    private static string Read(string relativePath)
        => RepositoryFiles.Read(relativePath);
}
