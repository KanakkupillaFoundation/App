// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave34ClosureTests
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<Avalonia.Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public async Task SettingsViewModel_WhenSetPinLockThrows_PreservesCommittedLockPolicyAndDraftPin()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var lockState = new AppLockState(TimeProvider.System);
            lockState.Configure(isLockRequired: false);

            var navigation = new RecordingNavigationService();
            var biometrics = new UnavailableBiometrics();
            var throwingSetup = new ThrowingPinSetupStub(shouldThrow: true);
            var settings = CreateSettingsViewModel(throwingSetup, biometrics, navigation, lockState);

            settings.PinText = "1234";
            await settings.SavePinLockCommand.ExecuteAsync(null);

            Assert.False(settings.IsPinEnabled);
            Assert.False(lockState.IsLockRequired);
            Assert.Equal("1234", settings.PinText);
            Assert.Contains("PIN lock failed:", settings.SecurityStatus, StringComparison.Ordinal);

            settings.LockNowCommand.Execute(null);
            Assert.Equal("Enable PIN lock before locking the app.", settings.SecurityStatus);
            Assert.Null(navigation.LastNavigatedTo);

            // Simulate already-committed PIN lock and audit-write rollback during disable.
            lockState.Configure(isLockRequired: true);
            lockState.Unlock();
            settings.IsPinEnabled = true;

            await settings.DisablePinLockCommand.ExecuteAsync(null);

            Assert.True(settings.IsPinEnabled);
            Assert.True(lockState.IsLockRequired);
            Assert.True(lockState.IsUnlocked);
            Assert.Contains("Disable failed:", settings.SecurityStatus, StringComparison.Ordinal);

            settings.LockNowCommand.Execute(null);
            Assert.False(lockState.IsUnlocked);
            Assert.Equal(typeof(LockViewModel), navigation.LastNavigatedTo);
        });
    }

    [Fact]
    public async Task LiveExchangeRateVisitBinding_RepublishesIdenticalCachedTableToSubscriberAfterLockAndUnlock()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(Wave34ClosureTests));
        var freshTable = LiveRateTestData.Status();
        var service = new RecordingLiveRateService { Status = freshTable };
        var time = new LiveRateTimeProvider();
        var appLock = new AppLockState(time);
        appLock.Configure(true);
        appLock.Unlock();
        var localData = new LiveRateLocalData();
        var navigation = new LiveRateNavigation();
        using var session = new LiveExchangeRateSession(
            service,
            new LiveRateCurrentUser(),
            navigation,
            appLock,
            localData,
            time);
        var lifecycle = new AppLifecycleCoordinator(
            appLock,
            navigation,
            localDataOperations: localData,
            liveExchangeRates: session);

        var initialRefreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unlockRefreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscriberCalls = 0;

        using var binding = new LiveExchangeRateVisitBinding(session, () =>
        {
            var current = Interlocked.Increment(ref subscriberCalls);
            if (current == 1)
                initialRefreshed.TrySetResult();
            else if (current == 2)
                unlockRefreshed.TrySetResult();
            return Task.CompletedTask;
        });

        await ui.Dispatch(() =>
        {
            binding.Attach();
            session.Initialize();
            session.MarkLocalDataReady();
        }, CancellationToken.None);

        await AwaitWithDispatchAsync(ui, initialRefreshed.Task);
        Assert.Equal(1, Volatile.Read(ref subscriberCalls));

        await ui.Dispatch(() =>
        {
            Dispatcher.UIThread.RunJobs();
            lifecycle.OnBackgrounded();
            Dispatcher.UIThread.RunJobs();
            Assert.False(appLock.IsUnlocked);
            Assert.True(localData.Generation > 0);

            service.Status = freshTable;
            appLock.Unlock();
            navigation.Show(new ProtectedConsumerView());
            session.MarkLocalDataReady();
            lifecycle.OnForegrounded();
        }, CancellationToken.None);

        await AwaitWithDispatchAsync(ui, unlockRefreshed.Task);

        await ui.Dispatch(() =>
        {
            Dispatcher.UIThread.RunJobs();
            service.PublishConfigurationStateChanged();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, Volatile.Read(ref subscriberCalls));
            Assert.Equal(0, service.RefreshCalls);
        }, CancellationToken.None);
    }

    private static async Task AwaitWithDispatchAsync(HeadlessUnitTestSession ui, Task target)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!target.IsCompleted && DateTime.UtcNow < deadline)
        {
            await ui.Dispatch(() => Dispatcher.UIThread.RunJobs(), CancellationToken.None);
            if (!target.IsCompleted)
                await Task.Delay(10);
        }
        await target.WaitAsync(TimeSpan.Zero);
    }

    private static SettingsViewModel CreateSettingsViewModel(
        IPhaseOneSetupService setupService,
        IBiometricUnlockService biometrics,
        INavigationService navigation,
        AppLockState lockState)
        => new(
            RecordingServiceProxy.Create<IThemeService>((method, _) => method.Name switch
            {
                "get_CurrentTheme" => AppTheme.Light,
                "add_ThemeChanged" or "remove_ThemeChanged" => null,
                _ => throw new NotSupportedException(method.Name),
            }),
            setupService,
            RecordingServiceProxy.Create<IBackupService>((method, _) =>
                method.Name == nameof(IBackupService.GetDatabaseSizeAsync)
                    ? Task.FromResult(4096L)
                    : throw new NotSupportedException(method.Name)),
            RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) => throw new NotSupportedException()),
            RecordingServiceProxy.Create<IUserFileService>((_, _) => throw new NotSupportedException()),
            biometrics,
            new StubLocalizationService(),
            RecordingServiceProxy.Create<IFontScalePreferenceService>((_, _) => Task.FromResult(IFontScalePreferenceService.DefaultScale)),
            RecordingServiceProxy.Create<IFontScaleService>((method, _) => method.Name == "get_CurrentScale" ? 1.0 : 1.0),
            RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) => throw new NotSupportedException()),
            navigation,
            TimeProvider.System,
            lockState);

    private sealed class ThrowingPinSetupStub(bool shouldThrow) : SetupServiceStub
    {
        public override Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default)
        {
            if (shouldThrow)
                throw new InvalidOperationException("Simulated SQLite audit-write rollback.");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public Type? LastNavigatedTo { get; private set; }
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase => LastNavigatedTo = typeof(TViewModel);
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase => LastNavigatedTo = typeof(TViewModel);
        public void NavigateTo(ViewModelBase viewModel) => LastNavigatedTo = viewModel.GetType();
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase => LastNavigatedTo = typeof(TViewModel);
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
    }

    private sealed class UnavailableBiometrics : IBiometricUnlockService
    {
        public bool IsAvailable => false;
        public Task<bool> AuthenticateAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }

    private sealed class ProtectedConsumerView : ViewModelBase
    {
        public override string Title => "Protected Consumer";
    }
}
