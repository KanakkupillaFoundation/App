using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class HomeCurrencyCompletenessTests
{
    [Fact]
    public async Task RapidReentry_WaitsForCurrentVisitDataBeforeReportingReady()
    {
        var dashboard = new DelayedDashboardService();
        var readiness = new RecordingReadinessReporter();
        var viewModel = new HomeViewModel(dashboard, new StubLiteracyContentService(),
            new RecordingNavigationService(), new AppLockState(TimeProvider.System), readiness);

        var firstVisit = viewModel.OnNavigatedToAsync();
        await viewModel.OnNavigatedFromAsync();
        var currentVisit = viewModel.OnNavigatedToAsync();
        Assert.False(currentVisit.IsCompleted);
        Assert.Equal(0, readiness.ReadyCount);

        dashboard.Release.TrySetResult(await new AvailableDashboardService().GetSummaryAsync());
        await Task.WhenAll(firstVisit, currentVisit).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(2, dashboard.RequestCount);
        Assert.Equal(1, readiness.ReadyCount);
        Assert.NotEqual("N/A", viewModel.NetWorthFormatted);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task DepartedAgendaFailure_DoesNotPublishIntoClearedHome()
    {
        var agenda = new DelayedAgendaService();
        var viewModel = new HomeViewModel(new AvailableDashboardService(), new StubLiteracyContentService(),
            new RecordingNavigationService(), new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter(), agendaService: agenda);

        var visit = viewModel.OnNavigatedToAsync();
        await viewModel.OnNavigatedFromAsync();
        var clearedSummary = viewModel.AgendaSummaryText;
        agenda.Release.TrySetException(new IOException("late local read failure"));
        await visit.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(clearedSummary, viewModel.AgendaSummaryText);
        Assert.Empty(viewModel.AgendaItems);
        Assert.False(viewModel.HasAgendaItems);
    }

    private sealed class DelayedDashboardService : IPhaseOneDashboardService
    {
        public int RequestCount { get; private set; }
        public TaskCompletionSource<DashboardSummaryDto> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => ++RequestCount == 1 ? Release.Task : new AvailableDashboardService().GetSummaryAsync(ct);
    }

    private sealed class DelayedAgendaService : IUnifiedAgendaService
    {
        public TaskCompletionSource<UnifiedAgendaDto> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<UnifiedAgendaDto> GetAsync(DateOnly anchorDate, AgendaPeriod period, CancellationToken ct = default)
            => Release.Task;
    }

    private sealed class RecordingReadinessReporter : IAppReadinessReporter
    {
        public int ReadyCount { get; private set; }
        public void Mark(string state) { }
        public void ReportFailure(string operation, Exception exception) { }
        public void ReportReady(string destination) => ReadyCount++;
    }

    [Fact]
    public async Task DashboardWarning_OpensManualExchangeRateEditor()
    {
        var navigation = new RecordingNavigationService();
        var viewModel = new HomeViewModel(
            new IncompleteDashboardService(),
            new StubLiteracyContentService(),
            navigation,
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter());

        await viewModel.OnNavigatedToAsync();
        viewModel.ManageExchangeRatesCommand.Execute(null);

        Assert.True(viewModel.IsCurrencyWarningVisible);
        Assert.Contains("EUR", viewModel.CurrencyWarningText, StringComparison.Ordinal);
        Assert.Equal("N/A", viewModel.SnapshotIndexText);
        Assert.False(viewModel.IsFinancialSnapshotAvailable);
        Assert.Equal(typeof(BalanceSheetViewModel), navigation.LastNavigation);
    }

    [Fact]
    public async Task DashboardSnapshot_ExposesVersionBoundaryAndFactorFormula()
    {
        var viewModel = new HomeViewModel(
            new AvailableDashboardService(),
            new StubLiteracyContentService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter());

        await viewModel.OnNavigatedToAsync();

        Assert.Equal("21", viewModel.SnapshotIndexText);
        Assert.True(viewModel.IsFinancialSnapshotAvailable);
        Assert.Contains("recorded-data-v1", viewModel.FinancialSnapshotVersionText);
        Assert.Contains("not a validated", viewModel.FinancialSnapshotBoundaryText);
        Assert.Equal("21/35", Assert.Single(viewModel.FinancialSnapshotFactors).PointsText);
        Assert.Equal("July 2026 plan · balances as of now", viewModel.DashboardPeriodText);
    }

    [Fact]
    public async Task NavigatingAway_ClearsSensitiveDashboardState()
    {
        var viewModel = new HomeViewModel(
            new AvailableDashboardService(),
            new StubLiteracyContentService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System),
            new NullAppReadinessReporter());

        await viewModel.OnNavigatedToAsync();
        await viewModel.OnNavigatedFromAsync();

        Assert.Equal("N/A", viewModel.NetWorthFormatted);
        Assert.Equal("N/A", viewModel.MonthlyCashFlowFormatted);
        Assert.Equal("N/A", viewModel.SnapshotIndexText);
        Assert.Empty(viewModel.FinancialSnapshotFactors);
        Assert.Empty(viewModel.AlertSummaries);
        Assert.Empty(viewModel.AccountItems);
        Assert.Empty(viewModel.BudgetItems);
        Assert.Empty(viewModel.GoalItems);
        Assert.Equal("N/A", viewModel.AccountOverviewValue);
        Assert.Equal("N/A", viewModel.RequiredObligationsOverviewValue);
        Assert.Equal("N/A", viewModel.BudgetPaceHeadline);
        Assert.Equal("N/A", viewModel.GoalProgressHeadline);
        Assert.False(viewModel.IsCurrencyWarningVisible);
    }

    [Fact]
    public async Task LockedDashboard_DoesNotRequestOrRetainFinancialData()
    {
        var dashboard = new CountingDashboardService();
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(isLockRequired: true);
        var viewModel = new HomeViewModel(
            dashboard,
            new StubLiteracyContentService(),
            navigation,
            lockState,
            new NullAppReadinessReporter());

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(0, dashboard.RequestCount);
        Assert.Equal(typeof(LockViewModel), navigation.LastNavigation);
        Assert.Equal("N/A", viewModel.NetWorthFormatted);
        Assert.Empty(viewModel.FinancialSnapshotFactors);
        Assert.Empty(viewModel.AlertSummaries);
        Assert.Empty(viewModel.AccountItems);
        Assert.Empty(viewModel.BudgetItems);
        Assert.Empty(viewModel.GoalItems);
    }

    private sealed class IncompleteDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                0m,
                0m,
                0m,
                0m,
                0,
                0,
                0,
                0m,
                0,
                0m,
                [],
                new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0),
                IsCurrencyComplete: false,
                MissingExchangeRates: [Currency.EUR]));
    }

    private sealed class AvailableDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                1_200_000m,
                100_000m,
                40_000m,
                60_000m,
                21,
                1,
                1,
                20_000m,
                0,
                0m,
                [],
                new PhaseOneSetupStatusDto(true, true, 1, 1, 1, 0, 0, 0),
                SelectedMonth: new DateOnly(2026, 7, 1),
                FinancialSnapshot: new FinancialSnapshotDto(
                    "recorded-data-v1",
                    21,
                    true,
                    "Calculated from recorded monthly amounts.",
                    "This unvalidated product index is not a validated financial-well-being scale.",
                    [
                        new FinancialSnapshotFactorDto(
                            "monthly-obligation-room",
                            "Monthly obligation room",
                            21,
                            35,
                            "60% remains",
                            "max(0, room) x 35",
                            "Recorded amounts only."),
                    ])));
    }

    private sealed class CountingDashboardService : IPhaseOneDashboardService
    {
        public int RequestCount { get; private set; }

        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
        {
            RequestCount++;
            throw new Xunit.Sdk.XunitException("A locked dashboard must not request financial data.");
        }
    }

    private sealed class StubLiteracyContentService : ILiteracyContentService
    {
        public string GetInlineGuidance(string key) => "Local guidance.";
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public Type? LastNavigation { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;

        public event Action<ViewModelBase>? CurrentViewChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? BackRequestAvailabilityChanged
        {
            add { }
            remove { }
        }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);

        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);

        public void NavigateTo(ViewModelBase viewModel) => LastNavigation = viewModel.GetType();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);
    }
}
