using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

public sealed class DashboardLifetimeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedLayout_AfterDeparture_DoesNotApplySlotsOrActivateChild(bool hasActiveChild)
    {
        var delayed = new TaskCompletionSource<NavigationLayoutDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestedToken = default;
        var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, args) =>
        {
            Assert.Equal(nameof(INavigationPreferenceService.GetLayoutAsync), method.Name);
            requestedToken = (CancellationToken)args![0]!;
            return delayed.Task; // Deliberately ignore cancellation to exercise publication ownership.
        });
        var home = new RecordingHomeViewModel();
        using var provider = new ServiceCollection().AddSingleton<HomeViewModel>(home).BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        if (hasActiveChild) shell.OpenFeature(FeatureIds.Dashboard);
        var originalSlots = shell.GetCurrentSlotFeatureIds().ToArray();

        var visit = shell.OnNavigatedToAsync();
        await shell.OnNavigatedFromAsync();
        delayed.SetResult(new NavigationLayoutDto(AlternativeSlots));
        await visit;

        Assert.True(requestedToken.IsCancellationRequested);
        Assert.Equal(originalSlots, shell.GetCurrentSlotFeatureIds());
        Assert.Equal(hasActiveChild ? 1 : 0, home.Arrivals);
        Assert.Equal(hasActiveChild ? 1 : 0, home.Departures);
        if (!hasActiveChild) Assert.Null(shell.ActiveTab);
    }

    [Fact]
    public async Task NewVisit_OwnsLayoutAndActivation_WhenOlderReadFinishesLast()
    {
        var older = new TaskCompletionSource<NavigationLayoutDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
        {
            Assert.Equal(nameof(INavigationPreferenceService.GetLayoutAsync), method.Name);
            return ++reads == 1
                ? older.Task
                : Task.FromResult(new NavigationLayoutDto(AlternativeSlots));
        });
        var home = new RecordingHomeViewModel();
        using var provider = new ServiceCollection().AddSingleton<HomeViewModel>(home).BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);

        var firstVisit = shell.OnNavigatedToAsync();
        await shell.OnNavigatedFromAsync();
        await shell.OnNavigatedToAsync();
        older.SetResult(new NavigationLayoutDto(
            [FeatureIds.Income, FeatureIds.Subscriptions, FeatureIds.Dashboard, FeatureIds.Emis]));
        await firstVisit;

        Assert.Equal(AlternativeSlots, shell.GetCurrentSlotFeatureIds());
        Assert.Same(home, shell.ActiveTab);
        Assert.Equal(1, home.Arrivals);
    }

    [Fact]
    public async Task RequestedLayoutSave_AfterDeparture_KeepsSnapshotWithoutLateReadOrPublication()
    {
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IReadOnlyList<string>? recordedSlots = null;
        var reads = 0;
        var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, args) =>
        {
            if (method.Name == nameof(INavigationPreferenceService.GetLayoutAsync))
            {
                reads++;
                return Task.FromResult(new NavigationLayoutDto(
                    [FeatureIds.Income, FeatureIds.Subscriptions, FeatureIds.Dashboard, FeatureIds.Emis]));
            }
            Assert.Equal(nameof(INavigationPreferenceService.SaveLayoutAsync), method.Name);
            recordedSlots = (IReadOnlyList<string>)args![0]!;
            return save.Task;
        });
        var home = new RecordingHomeViewModel();
        using var provider = new ServiceCollection().AddSingleton<HomeViewModel>(home).BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        await shell.OnNavigatedToAsync();
        var originalSlots = shell.GetCurrentSlotFeatureIds().ToArray();
        var requestedSlots = AlternativeSlots.ToList();

        var saving = shell.SaveSlotsAsync(requestedSlots);
        requestedSlots[0] = FeatureIds.Setup;
        await shell.OnNavigatedFromAsync();
        save.SetResult();
        await saving;

        Assert.Equal(AlternativeSlots, recordedSlots);
        Assert.Equal(1, reads);
        Assert.Equal(originalSlots, shell.GetCurrentSlotFeatureIds());
        Assert.Equal(1, home.Arrivals);
        Assert.Equal(1, home.Departures);
    }

    private static readonly IReadOnlyList<string> AlternativeSlots =
        [FeatureIds.Accounts, FeatureIds.Transactions, FeatureIds.Budgets, FeatureIds.Goals];

    private sealed class RecordingHomeViewModel() : HomeViewModel(null!, null!, null!, null!, null!)
    {
        public int Arrivals { get; private set; }
        public int Departures { get; private set; }

        public override Task OnNavigatedToAsync()
        {
            Arrivals++;
            return Task.CompletedTask;
        }

        public override Task OnNavigatedFromAsync()
        {
            Departures++;
            return Task.CompletedTask;
        }
    }
}
