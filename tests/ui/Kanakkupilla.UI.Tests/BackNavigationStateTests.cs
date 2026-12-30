using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

public sealed class BackNavigationStateTests
{
    [Fact]
    public void Dashboard_OnlyConsumesBackOutsideTheHomeFeature()
    {
        var viewModel = new DashboardViewModel(
            new ServiceCollection()
                .AddSingleton(new HomeViewModel(null!, null!, null!, null!, null!))
                .BuildServiceProvider(),
            new StubNavigationPreferenceService());
        var states = new List<bool>();
        viewModel.BackNavigationStateChanged += () =>
            states.Add(viewModel.CanHandleBackRequest);

        Assert.False(viewModel.CanHandleBackRequest);

        viewModel.OpenFeature(FeatureIds.More);

        Assert.True(viewModel.CanHandleBackRequest);
        Assert.True(viewModel.HandleBackRequested());
        Assert.Equal(FeatureIds.Dashboard, viewModel.SelectedFeatureId);
        Assert.False(viewModel.CanHandleBackRequest);
        Assert.False(viewModel.HandleBackRequested());
        Assert.Equal([true, false], states);
    }

    [Fact]
    public void Dashboard_SelectsMoreForAFeatureThatIsNotPinned()
    {
        var viewModel = new DashboardViewModel(
            new ServiceCollection().BuildServiceProvider(),
            new StubNavigationPreferenceService());

        viewModel.SelectedFeatureId = FeatureIds.Assets;

        Assert.Equal(FeatureIds.More, viewModel.Navigation.SelectedId);
        Assert.Equal(FeatureIds.Assets, viewModel.SelectedFeatureId);
    }

    [Fact]
    public async Task Dashboard_ForwardsNavigatedFromToActiveFinancialTab()
    {
        var home = new HomeViewModel(null!, null!, null!, null!, null!);
        var viewModel = new DashboardViewModel(
            new ServiceCollection()
                .AddSingleton(home)
                .BuildServiceProvider(),
            new StubNavigationPreferenceService());

        viewModel.OpenFeature(FeatureIds.Dashboard);
        home.NetWorthFormatted = "Sensitive value";
        viewModel.OpenFeature(FeatureIds.More);

        Assert.Equal("N/A", home.NetWorthFormatted);

        viewModel.OpenFeature(FeatureIds.Dashboard);
        home.NetWorthFormatted = "Sensitive value";
        await viewModel.OnNavigatedFromAsync();

        Assert.Equal("N/A", home.NetWorthFormatted);
    }

    private sealed class StubNavigationPreferenceService : INavigationPreferenceService
    {
        public Task<NavigationLayoutDto> GetLayoutAsync(CancellationToken ct = default)
            => Task.FromResult(new NavigationLayoutDto(
                [FeatureIds.Dashboard, FeatureIds.Accounts, FeatureIds.Plan, FeatureIds.Goals]));

        public Task SaveLayoutAsync(
            IReadOnlyList<string> slotFeatureIds,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
