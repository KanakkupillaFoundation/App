using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class MacOsNameAndStartupCustodyTests
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public async Task Avalonia_application_name_is_Kanakkupilla_from_construction()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MacOsNameAndStartupCustodyTests));
        await session.Dispatch(() =>
        {
            Assert.Equal("Kanakkupilla", Avalonia.Application.Current?.Name);
            var app = new App();
            Assert.Equal("Kanakkupilla", app.Name);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Welcome_setup_and_locked_states_trigger_zero_background_exchange_rate_storage_reads()
    {
        var rates = new RecordingLiveRateService();
        var user = new LiveRateCurrentUser
        {
            Snapshot = new CurrentUserSnapshot(Guid.NewGuid(), Currency.INR, HasCompletedSetup: false),
        };
        var navigation = new LiveRateNavigation();
        var time = new LiveRateTimeProvider();
        var lockState = new AppLockState(time);
        lockState.Configure(false);
        var localData = new LiveRateLocalData();
        using var work = new AppWorkLifetime();

        using var session = new LiveExchangeRateSession(rates, user, navigation, lockState, localData, time, work: work);
        session.Initialize();

        // SetupWizard active and NeedsSetup=true must never enter BeginGetStatusAsync / secure storage.
        navigation.Show((ViewModelBase)RuntimeHelpers.GetUninitializedObject(typeof(SetupWizardViewModel)));
        session.MarkLocalDataReady();
        await Task.Delay(50);

        Assert.Equal(0, rates.StatusCalls);
        Assert.Equal(0, rates.RefreshCalls);

        // Even if navigated to Dashboard while PIN-locked, locked state still skips storage reads.
        lockState.Configure(true);
        lockState.Lock();
        navigation.NavigateAndClear<ProtectedRateTestView>();
        session.OnForegrounded();
        await Task.Delay(50);

        Assert.Equal(0, rates.StatusCalls);
        Assert.Equal(0, rates.RefreshCalls);
    }

    [Fact]
    public async Task Shutdown_coordinator_exits_quickly_without_triggering_exchange_rate_or_gateway_reads()
    {
        var rates = new RecordingLiveRateService();
        var user = new LiveRateCurrentUser();
        var navigation = new LiveRateNavigation();
        var time = new LiveRateTimeProvider();
        var lockState = new AppLockState(time);
        lockState.Configure(true);
        lockState.Lock();
        var localData = new LiveRateLocalData();
        using var work = new AppWorkLifetime();
        using var session = new LiveExchangeRateSession(rates, user, navigation, lockState, localData, time, work: work);
        session.Initialize();

        var shutdown = new AppShutdownCoordinator(
            work,
            [() => session.Dispose()],
            () => Task.CompletedTask,
            () => Task.CompletedTask);

        var stopwatch = Stopwatch.StartNew();
        await shutdown.CloseAsync();
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(200),
            $"Expected fast shutdown (< 200ms) for Cmd+Q quit path, elapsed {stopwatch.ElapsedMilliseconds}ms.");
        Assert.Equal(0, rates.StatusCalls);
        Assert.Equal(0, rates.RefreshCalls);
    }

    private sealed class ProtectedRateTestView : ViewModelBase
    {
        public override string Title => "Protected local view";
    }
}
