using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class LocalNotificationSettingsTests
{
    [Fact]
    public async Task FirstToggle_ShowsSharedExplanationBeforeRequestingSystemPermission()
    {
        var notifications = new RecordingCoordinator
        {
            RefreshResult = Result(LocalNotificationAuthorizationStatus.NotDetermined),
            EnableResult = Result(LocalNotificationAuthorizationStatus.Authorized, true, 2),
        };
        var rationale = CreateRationale();
        var viewModel = CreateViewModel(notifications, rationale);
        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);

        var toggle = viewModel.ToggleNotificationsCommand.ExecuteAsync(null);

        Assert.True(rationale.IsVisible);
        Assert.Equal(NativeAccessPurpose.LocalNotifications, rationale.CurrentPurpose);
        Assert.False(viewModel.IsNotificationsEnabled);
        Assert.Equal(0, notifications.EnableCalls);

        rationale.ContinueCommand.Execute(null);
        await toggle;

        Assert.True(viewModel.IsNotificationsEnabled);
        Assert.Equal(1, notifications.EnableCalls);
        Assert.Contains("2 pending", viewModel.NotificationStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelExplanation_RepaintsToggleWithoutRequestingPermission()
    {
        var notifications = new RecordingCoordinator
        {
            RefreshResult = Result(LocalNotificationAuthorizationStatus.NotDetermined),
        };
        var rationale = CreateRationale();
        var viewModel = CreateViewModel(notifications, rationale);
        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);
        var toggleUpdates = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.IsNotificationsEnabled))
                toggleUpdates++;
        };

        var toggle = viewModel.ToggleNotificationsCommand.ExecuteAsync(null);
        rationale.CancelCommand.Execute(null);
        await toggle;

        Assert.False(rationale.IsVisible);
        Assert.False(viewModel.IsNotificationsEnabled);
        Assert.True(toggleUpdates > 0);
        Assert.Equal(0, notifications.EnableCalls);
        Assert.Contains("No system permission", viewModel.NotificationStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PermanentlyDenied_ShowsSettingsAndRetryPathWithoutRequestingAgain()
    {
        var notifications = new RecordingCoordinator
        {
            RefreshResult = Result(LocalNotificationAuthorizationStatus.SettingsRequired),
        };
        var rationale = CreateRationale();
        var viewModel = CreateViewModel(notifications, rationale);
        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);

        await viewModel.ToggleNotificationsCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsNotificationRetryVisible);
        Assert.False(rationale.IsVisible);
        Assert.Equal(0, notifications.EnableCalls);
        Assert.Contains("Settings", viewModel.NotificationStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetryAfterSystemSettingsChange_EnablesWithoutAnotherSystemPrompt()
    {
        var notifications = new RecordingCoordinator
        {
            RefreshResult = Result(LocalNotificationAuthorizationStatus.SettingsRequired),
            EnableResult = Result(LocalNotificationAuthorizationStatus.Authorized, true, 1),
        };
        var rationale = CreateRationale();
        var viewModel = CreateViewModel(notifications, rationale);
        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);
        notifications.RefreshResult = Result(LocalNotificationAuthorizationStatus.Authorized);

        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);
        await viewModel.ToggleNotificationsCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsNotificationRetryVisible);
        Assert.False(rationale.IsVisible);
        Assert.True(viewModel.IsNotificationsEnabled);
        Assert.Equal(1, notifications.EnableCalls);
    }

    [Fact]
    public async Task RetryableDenial_RepeatsExplanationBeforeASecondSystemRequest()
    {
        var notifications = new RecordingCoordinator
        {
            RefreshResult = Result(LocalNotificationAuthorizationStatus.Denied),
            EnableResult = Result(LocalNotificationAuthorizationStatus.Authorized, true, 1),
        };
        var rationale = CreateRationale();
        var viewModel = CreateViewModel(notifications, rationale);
        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);

        var toggle = viewModel.ToggleNotificationsCommand.ExecuteAsync(null);

        Assert.True(rationale.IsVisible);
        Assert.Equal(0, notifications.EnableCalls);
        rationale.ContinueCommand.Execute(null);
        await toggle;

        Assert.True(viewModel.IsNotificationsEnabled);
        Assert.Equal(1, notifications.EnableCalls);
    }

    [Fact]
    public async Task DeniedSystemResult_RepaintsToggleOffAndShowsRetryableStatus()
    {
        var notifications = new RecordingCoordinator
        {
            RefreshResult = Result(LocalNotificationAuthorizationStatus.NotDetermined),
            EnableResult = Result(LocalNotificationAuthorizationStatus.Denied),
        };
        var rationale = CreateRationale();
        var viewModel = CreateViewModel(notifications, rationale);
        await viewModel.RetryNotificationAuthorizationCommand.ExecuteAsync(null);
        var toggleUpdates = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.IsNotificationsEnabled))
                toggleUpdates++;
        };

        var toggle = viewModel.ToggleNotificationsCommand.ExecuteAsync(null);
        rationale.ContinueCommand.Execute(null);
        await toggle;

        Assert.False(viewModel.IsNotificationsEnabled);
        Assert.True(toggleUpdates > 0);
        Assert.Equal(1, notifications.EnableCalls);
        Assert.Contains("review and retry", viewModel.NotificationStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnabledToggle_DisablesPreferenceAndCancelsPendingRequests()
    {
        var notifications = new RecordingCoordinator();
        var viewModel = CreateViewModel(notifications, CreateRationale());
        viewModel.IsNotificationsSupported = true;
        viewModel.IsNotificationsEnabled = true;

        await viewModel.ToggleNotificationsCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsNotificationsEnabled);
        Assert.Equal(1, notifications.DisableCalls);
        Assert.Contains("canceled", viewModel.NotificationStatus, StringComparison.OrdinalIgnoreCase);
    }

    private static LocalNotificationRefreshResult Result(
        LocalNotificationAuthorizationStatus status,
        bool enabled = false,
        int count = 0) => new(status, enabled, count);

    private static NativeAccessRationaleState CreateRationale()
        => new(new FallbackLocalizationService());

    private static SettingsViewModel CreateViewModel(
        ILocalNotificationCoordinator notifications,
        INativeAccessRationaleState rationale) => new(
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            TimeProvider.System,
            null!,
            notifications,
            nativeAccessRationale: rationale);

    private sealed class RecordingCoordinator : ILocalNotificationCoordinator
    {
        public LocalNotificationRefreshResult RefreshResult { get; set; } =
            Result(LocalNotificationAuthorizationStatus.SettingsRequired);

        public LocalNotificationRefreshResult EnableResult { get; set; } =
            Result(LocalNotificationAuthorizationStatus.SettingsRequired);

        public int EnableCalls { get; private set; }
        public int DisableCalls { get; private set; }

        public Task<LocalNotificationRefreshResult> RefreshAsync(CancellationToken ct = default)
            => Task.FromResult(RefreshResult);

        public Task<LocalNotificationRefreshResult> EnableAsync(CancellationToken ct = default)
        {
            EnableCalls++;
            return Task.FromResult(EnableResult);
        }

        public Task DisableAsync(CancellationToken ct = default)
        {
            DisableCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
