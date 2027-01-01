using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;
using Avalonia;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.Layout;
using Avalonia.Automation;
using Avalonia.Controls;
using TabItem = Avalonia.Controls.TabItem;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Innvt.Framework.Modules.Calendar;
#if INNVT_FRAMEWORK_LOCALSOURCE
using Innvt.Framework.Calendar.Core;
#endif
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Views;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class UnifiedAgendaViewModelTests
{
    private static readonly DateOnly Today = new(2026, 8, 2);

    [Fact]
    public async Task Departure_InvalidatesPendingAgendaAndPreventsLateFinancialPublication()
    {
        var release = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => release.Task);
        var viewModel = new UnifiedAgendaViewModel(service, null!, null!, null!, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        var load = viewModel.LoadAsync(cancellation.Token);

        viewModel.ClearForDeparture();
        cancellation.Cancel();
        release.TrySetResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 80_000m)));
        await load.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(viewModel.Items);
        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.HasLoadError);
        Assert.Equal("No planned items", viewModel.SummaryText);
    }

    [Fact]
    public async Task LoadAsync_MapsPeriodSummaryAndPrivacyReadyAmount()
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.None, AgendaItemKind.Income, 80_000m),
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var viewModel = CreateViewModel(agenda);

        await viewModel.LoadAsync();

        Assert.Equal("2 items", viewModel.SummaryText);
        Assert.Equal("27 Jul 2026 - 02 Aug 2026", viewModel.DateRangeText);
        Assert.Equal(2, viewModel.Items.Count);
        Assert.Equal("+₹80,000.00", viewModel.Items[0].AmountText);
        Assert.True(viewModel.Items[0].HasAmount);
    }

    [Fact]
    public async Task Confirmation_WritesOnlyAfterSecondExplicitAction()
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var loans = new RecordingLoanService();
        var viewModel = CreateViewModel(agenda, loans);
        var completed = 0;
        viewModel.LocalRecordCompleted += () =>
        {
            completed++;
            return Task.CompletedTask;
        };
        await viewModel.LoadAsync();
        var item = Assert.Single(viewModel.Items);

        item.RequestConfirmationCommand.Execute(null);

        Assert.True(item.IsConfirmationVisible);
        Assert.Equal(0, loans.RecordCount);

        await item.ConfirmCommand.ExecuteAsync(item);

        Assert.Equal(1, loans.RecordCount);
        Assert.Equal(item.SourceId, loans.LastLoanId);
        Assert.Equal(Today, loans.LastOccurrenceDate);
        Assert.Equal(1, completed);
        Assert.True(viewModel.IsStatusVisible);
    }

    [Fact]
    public async Task ConfirmCommand_RefusedBeforeExplicitReviewAdmission()
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var loans = new RecordingLoanService();
        var viewModel = CreateViewModel(agenda, loans);

        await viewModel.LoadAsync();
        var item = Assert.Single(viewModel.Items);

        Assert.False(item.IsConfirmationVisible);
        Assert.True(item.IsRequestVisible);
        Assert.False(item.ConfirmCommand.CanExecute(item));

        await item.ConfirmCommand.ExecuteAsync(item);

        Assert.Equal(0, loans.RecordCount);
        Assert.False(item.IsRecordedLocally);
        Assert.False(viewModel.IsStatusVisible);
    }

    [Fact]
    public async Task ReviewOpen_SuppressesRedundantRequest_AndPreConfirmKeepRestoresWithoutWrite()
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var loans = new RecordingLoanService();
        var viewModel = CreateViewModel(agenda, loans);

        await viewModel.LoadAsync();
        var item = Assert.Single(viewModel.Items);

        item.RequestConfirmationCommand.Execute(null);

        Assert.True(item.IsConfirmationVisible);
        Assert.False(item.IsRequestVisible);
        Assert.False(item.RequestConfirmationCommand.CanExecute(null));
        Assert.True(item.CancelConfirmationCommand.CanExecute(null));
        Assert.Contains("does not contact or pay the lender", item.ConfirmationText, StringComparison.Ordinal);
        Assert.Equal(0, loans.RecordCount);

        item.CancelConfirmationCommand.Execute(null);

        Assert.False(item.IsConfirmationVisible);
        Assert.True(item.IsRequestVisible);
        Assert.True(item.RequestConfirmationCommand.CanExecute(null));
        Assert.False(item.CancelConfirmationCommand.CanExecute(null));
        Assert.False(item.ConfirmCommand.CanExecute(item));
        Assert.Equal(0, loans.RecordCount);
    }

    [Fact]
    public async Task KeepPending_RefusedDuringInFlightConfirm_DoesNotCancelOrUndoSave()
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var gate = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loans = new RecordingLoanService { PendingResult = gate.Task };
        var viewModel = CreateViewModel(agenda, loans);
        var completed = 0;
        viewModel.LocalRecordCompleted += () =>
        {
            completed++;
            return Task.CompletedTask;
        };

        await viewModel.LoadAsync();
        var item = Assert.Single(viewModel.Items);
        item.RequestConfirmationCommand.Execute(null);

        var confirmTask = item.ConfirmCommand.ExecuteAsync(item);

        Assert.False(confirmTask.IsCompleted);
        Assert.True(item.IsConfirming);
        Assert.False(item.IsRequestVisible);
        Assert.False(item.CancelConfirmationCommand.CanExecute(null));
        Assert.False(item.RequestConfirmationCommand.CanExecute(null));
        Assert.False(item.ConfirmCommand.CanExecute(item));

        item.CancelConfirmationCommand.Execute(null);
        item.RequestConfirmationCommand.Execute(null);

        Assert.True(item.IsConfirming);
        Assert.True(item.IsConfirmationVisible);

        gate.SetResult(Guid.NewGuid());
        await confirmTask;

        Assert.Equal(1, loans.RecordCount);
        Assert.Equal(1, completed);
        Assert.False(item.IsConfirming);
        Assert.False(item.IsConfirmationVisible);
        Assert.True(item.IsRecordedLocally);
        Assert.False(item.IsRequestVisible);
        Assert.False(item.ConfirmCommand.CanExecute(item));
        Assert.False(item.RequestConfirmationCommand.CanExecute(null));
        Assert.False(item.CancelConfirmationCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(true, false, "notif failed")]
    [InlineData(false, true, "refresh failed")]
    [InlineData(true, true, "notif failed")]
    public async Task Confirm_HandledPostSaveNotificationOrRefreshFailure_PreservesLocalRecordTruth(
        bool failNotification, bool failRefresh, string expectedFailure)
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var loans = new RecordingLoanService();
        var notifications = new RecordingNotificationCoordinator
        {
            RefreshHandler = failNotification
                ? () => throw new InvalidOperationException("notif failed")
                : null,
        };
        var viewModel = CreateViewModel(agenda, loans, notifications);
        var refreshCalls = 0;
        viewModel.LocalRecordCompleted += () =>
        {
            refreshCalls++;
            if (failRefresh)
                throw new ArgumentException("refresh failed");
            return Task.CompletedTask;
        };

        await viewModel.LoadAsync();
        var item = Assert.Single(viewModel.Items);
        item.RequestConfirmationCommand.Execute(null);

        await item.ConfirmCommand.ExecuteAsync(item);

        Assert.Equal(1, loans.RecordCount);
        Assert.Equal(1, notifications.RefreshCount);
        Assert.Equal(1, refreshCalls);
        Assert.True(item.IsRecordedLocally);
        Assert.False(item.IsConfirmationVisible);
        Assert.False(item.IsConfirming);
        Assert.False(item.IsRequestVisible);
        Assert.False(item.ConfirmCommand.CanExecute(item));
        Assert.False(item.RequestConfirmationCommand.CanExecute(null));
        Assert.True(viewModel.IsStatusVisible);
        Assert.Contains("Recorded", viewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("locally", viewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains(expectedFailure, viewModel.StatusText, StringComparison.Ordinal);

        await item.ConfirmCommand.ExecuteAsync(item);
        Assert.Equal(1, loans.RecordCount);
    }

    [Fact]
    public async Task Confirm_UnexpectedPostSaveFailure_PreservesOrderedErrorsAndLocalRecordTruth()
    {
        var agenda = new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)));
        var loans = new RecordingLoanService();
        var notifications = new RecordingNotificationCoordinator
        {
            RefreshHandler = () => throw new IOException("first unexpected"),
        };
        var viewModel = CreateViewModel(agenda, loans, notifications);
        viewModel.LocalRecordCompleted += () => throw new TimeoutException("second unexpected");

        await viewModel.LoadAsync();
        var item = Assert.Single(viewModel.Items);
        item.RequestConfirmationCommand.Execute(null);

        var thrown = await Assert.ThrowsAsync<AggregateException>(() => item.ConfirmCommand.ExecuteAsync(item));

        Assert.Equal(2, thrown.InnerExceptions.Count);
        Assert.IsType<IOException>(thrown.InnerExceptions[0]);
        Assert.IsType<TimeoutException>(thrown.InnerExceptions[1]);
        Assert.Equal(1, loans.RecordCount);
        Assert.Equal(1, notifications.RefreshCount);
        Assert.True(item.IsRecordedLocally);
        Assert.False(item.IsConfirmationVisible);
        Assert.False(item.IsConfirming);
        Assert.True(viewModel.IsStatusVisible);
        Assert.Contains("Recorded", viewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("first unexpected", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PeriodAndNavigationCommandsIssueDeterministicQueries()
    {
        var agenda = new StubAgendaService(Result());
        var viewModel = CreateViewModel(agenda);

        await viewModel.SelectMonthCommand.ExecuteAsync(null);
        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.Equal(AgendaPeriod.Month, agenda.LastPeriod);
        Assert.Equal(new DateOnly(2026, 9, 2), agenda.LastAnchorDate);
        Assert.True(viewModel.IsMonthSelected);
    }

    [Theory]
    [InlineData(false, 0, 0, "No planned items")]
    [InlineData(false, 1, 0, "1 item")]
    [InlineData(false, 1, 1, "1 item, 1 overdue")]
    [InlineData(false, 512, 0, "512 items")]
    [InlineData(false, 512, 12, "512 items, 12 overdue")]
    [InlineData(true, 0, 0, "Partial agenda")]
    [InlineData(true, 1, 0, "Showing 1 item")]
    [InlineData(true, 1, 1, "Showing 1 item, 1 overdue")]
    [InlineData(true, 512, 0, "Showing 512 items")]
    [InlineData(true, 512, 12, "Showing 512 items, 12 overdue")]
    public async Task LoadAsync_DistinguishesPartialCoverageFromCompleteCounts(
        bool isTruncated, int count, int overdueCount, string expectedSummary)
    {
        var items = Enumerable.Range(0, count)
            .Select(index => Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi,
                8_000m, overdue: index < overdueCount))
            .ToArray();
        var agenda = new StubAgendaService(Result(items) with { IsTruncated = isTruncated });
        var loans = new RecordingLoanService();
        var viewModel = CreateViewModel(agenda, loans);

        await viewModel.LoadAsync();

        Assert.Equal(expectedSummary, viewModel.SummaryText);
        Assert.Equal(isTruncated, viewModel.IsTruncated);
        Assert.Equal(count == 0 && !isTruncated, viewModel.IsEmpty);
        Assert.Equal(count > 0, viewModel.HasItems);
        Assert.Equal(count, viewModel.Items.Count);
        Assert.Equal(items.Select(item => item.SourceId), viewModel.Items.Select(item => item.SourceId));
        Assert.Equal(items.Select(item => item.OccurrenceDate), viewModel.Items.Select(item => item.OccurrenceDate));
        Assert.Equal(overdueCount, viewModel.Items.Count(item => item.IsOverdue));
        Assert.All(viewModel.Items, item =>
        {
            Assert.Equal(AgendaAction.RecordLoanPayment, item.Action);
            Assert.True(item.CanConfirm);
            Assert.False(item.IsConfirmationVisible);
        });
        Assert.Equal("27 Jul 2026 - 02 Aug 2026", viewModel.DateRangeText);
        Assert.Equal(AgendaPeriod.Week, agenda.LastPeriod);
        Assert.Equal(Today, agenda.LastAnchorDate);
        Assert.Equal(0, loans.RecordCount);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(512, 1)]
    public async Task LoadAsync_CompleteResultClearsPreviousPartialCoverage(int partialCount, int completeCount)
    {
        var partialItems = Enumerable.Range(0, partialCount)
            .Select(_ => Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m))
            .ToArray();
        var completeItems = Enumerable.Range(0, completeCount)
            .Select(_ => Item(AgendaAction.None, AgendaItemKind.Income, 80_000m))
            .ToArray();
        var results = new Queue<UnifiedAgendaDto>(new[]
        {
            Result(partialItems) with { IsTruncated = true },
            Result(completeItems),
        });
        var agenda = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => Task.FromResult(results.Dequeue()));
        var loans = new RecordingLoanService();
        var viewModel = CreateViewModel(agenda, loans);

        await viewModel.LoadAsync();

        Assert.True(viewModel.IsTruncated);
        Assert.False(viewModel.IsEmpty);
        Assert.Equal(partialCount, viewModel.Items.Count);

        await viewModel.LoadAsync();

        Assert.False(viewModel.IsTruncated);
        Assert.Equal(completeCount == 0, viewModel.IsEmpty);
        Assert.Equal(completeCount == 0 ? "No planned items" : "1 item", viewModel.SummaryText);
        Assert.Equal(completeItems.Select(item => item.SourceId), viewModel.Items.Select(item => item.SourceId));
        Assert.Empty(results);
        Assert.Equal(0, loans.RecordCount);
    }


    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(512, true)]
    public async Task CoverageCues_UseOnlyAcceptedOriginalCoverageAndRetireForPendingLoad(int count, bool partial)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var items = Enumerable.Range(0, count).Select(_ => Item(AgendaAction.None, AgendaItemKind.Income, 100m)).ToArray();
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
                ++calls == 1 ? Task.FromResult(Result(items) with { IsTruncated = partial }) : pending.Task);
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            await model.LoadAsync(); Settle(host.Window);
            Assert.Equal(partial ? CalendarBrowsePhase.Partial : CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.Equal(count, model.Items.Count);
            AssertCoverageCues(view, model, empty: !partial && count == 0, partial: partial, summary: count == 0);
            var calendar = view.FindControl<CalendarView>("SharedAgenda")!;
            Assert.Equal(count, calendar.Snapshot!.AgendaEntries.Count);
            var sawRetired = false;
            model.PropertyChanging += (_, e) =>
            {
                if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
                    sawRetired |= !model.IsEmpty && !model.IsPartialCoverageVisible && !model.IsCoverageSummaryVisible;
            };
            var actual = model.LoadAsync();
            try
            {
                Settle(host.Window);
                Assert.True(sawRetired);
                Assert.Equal(2, calls);
                Assert.False(actual.IsCompleted);
                Assert.Null(calendar.Snapshot);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
                Assert.True(view.FindControl<Grid>("LoadingFeedback")!.IsEffectivelyVisible);
                pending.SetResult(Result());
                await actual; Settle(host.Window);
                Assert.True(pending.Task.IsCompletedSuccessfully);
                Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
                AssertCoverageCues(view, model, empty: true, partial: false, summary: true);
            }
            finally { pending.TrySetResult(Result()); await actual; }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(512, false)]
    [InlineData(0, true)]
    [InlineData(512, true)]
    public async Task CoverageCues_PriorPartialCannotPaintNewErrorOrCancellation(int count, bool cancel)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var initial = Result(Enumerable.Range(0, count).Select(_ => Item(AgendaAction.None, AgendaItemKind.Income, 100m)).ToArray()) with { IsTruncated = true };
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => ++calls == 1 ? Task.FromResult(initial) : pending.Task);
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            await model.LoadAsync(); Settle(host.Window);
            AssertCoverageCues(view, model, empty: false, partial: true, summary: count == 0);
            using var cancellation = new CancellationTokenSource();
            var actual = model.LoadAsync(cancellation.Token);
            try
            {
                Settle(host.Window);
                Assert.False(actual.IsCompleted);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
                Exception original = cancel ? new OperationCanceledException(cancellation.Token) : new InvalidOperationException("New original agenda query failed");
                if (cancel) cancellation.Cancel();
                pending.SetException(original);
                await actual; Settle(host.Window);
                Assert.Same(original, model.CalendarOriginalFailure);
                Assert.Equal(cancel ? CalendarBrowsePhase.Cancelled : CalendarBrowsePhase.Error, model.CalendarPhase);
                Assert.Equal(!cancel, model.HasLoadError);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
                var retry = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Retry loading agenda");
                Assert.Equal(!cancel, retry.IsEffectivelyVisible);
                if (!cancel) Assert.Equal(original.Message, model.LoadErrorText);
            }
            finally { pending.TrySetResult(Result()); await actual; }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CoverageCues_InitialCancellationAndClosedEmptyNeverInventACompleteRead()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => ++calls == 1 ? pending.Task : Task.FromResult(Result()));
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            Assert.Equal(CalendarBrowsePhase.Unavailable, model.CalendarPhase);
            AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            using var cancellation = new CancellationTokenSource();
            var actual = model.LoadAsync(cancellation.Token);
            try
            {
                var original = new OperationCanceledException(cancellation.Token);
                cancellation.Cancel(); pending.SetException(original);
                await actual; Settle(host.Window);
                Assert.Same(original, model.CalendarOriginalFailure);
                Assert.Equal(CalendarBrowsePhase.Cancelled, model.CalendarPhase);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
                await model.LoadAsync(); Settle(host.Window);
                AssertCoverageCues(view, model, empty: true, partial: false, summary: true);
                model.ClearForDeparture(); Settle(host.Window);
                Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
                Assert.Null(model.CalendarPublication);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            }
            finally { pending.TrySetResult(Result()); await actual; }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoverageCues_ExternalOrUnacceptedRowClearCannotBecomeCompleteEmpty(bool beforeAcceptance)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var model = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))));
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            if (beforeAcceptance)
                model.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading) model.Items.Clear();
                };
            await model.LoadAsync();
            if (!beforeAcceptance) model.Items.Clear();
            Settle(host.Window);
            Assert.Empty(model.Items);
            Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            Assert.Null(view.FindControl<CalendarView>("SharedAgenda")!.Snapshot);
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoverageCues_ObserverReentryStillJoinsBothOriginalQueries(bool finalPartial)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var first = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var received = new List<Task<UnifiedAgendaDto>>();
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
            {
                var original = received.Count == 0 ? first.Task : second.Task; received.Add(original); return original;
            });
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            Task? nested = null;
            var entered = false;
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible))
                {
                    entered = true; nested = model.LoadAsync();
                }
            };
            var outer = model.LoadAsync();
            try
            {
                Assert.Equal(new[] { first.Task, second.Task }, received);
                Assert.False(outer.IsCompleted);
                Assert.False(Assert.IsAssignableFrom<Task>(nested).IsCompleted);
                second.SetResult(Result() with { IsTruncated = true });
                await outer; Settle(host.Window);
                Assert.True(model.IsLoading);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
                first.SetResult(Result() with { IsTruncated = finalPartial });
                await nested!; Settle(host.Window);
                Assert.Equal(finalPartial ? CalendarBrowsePhase.Partial : CalendarBrowsePhase.Ready, model.CalendarPhase);
                AssertCoverageCues(view, model, empty: !finalPartial, partial: finalPartial, summary: true);
            }
            finally
            {
                first.TrySetResult(Result()); second.TrySetResult(Result());
                try { await outer; } finally { if (nested is not null) await nested; }
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoverageCues_ObserverFailureCannotSkipTheOriginalQueryOrLoseItsFailure(bool queryFails)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => { calls++; return pending.Task; });
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            var observerFailure = new InvalidOperationException("Original coverage observer failed");
            var queryFailure = new InvalidOperationException("Original query also failed");
            var entered = false;
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible))
                {
                    entered = true; throw observerFailure;
                }
            };
            var actual = model.LoadAsync();
            try
            {
                Assert.Equal(1, calls);
                Assert.False(actual.IsCompleted);
                if (queryFails) pending.SetException(queryFailure); else pending.SetResult(Result());
                await actual; Settle(host.Window);
                Assert.True(pending.Task.IsCompleted);
                Assert.True(model.HasLoadError);
                Assert.Equal(CalendarBrowsePhase.Error, model.CalendarPhase);
                if (queryFails)
                {
                    var both = Assert.IsType<AggregateException>(model.CalendarOriginalFailure);
                    Assert.Same(observerFailure, both.InnerExceptions[0]); Assert.Same(queryFailure, both.InnerExceptions[1]);
                }
                else Assert.Same(observerFailure, model.CalendarOriginalFailure);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            }
            finally { pending.TrySetResult(Result()); await actual; }
            return true;
        }, CancellationToken.None);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoverageCues_FirstObserverFailureStillHidesPriorPartialWhileOriginalQueryIsPending(bool laterFailure)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
                ++calls == 1 ? Task.FromResult(Result() with { IsTruncated = true }) : pending.Task);
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            await model.LoadAsync(); Settle(host.Window);
            AssertCoverageCues(view, model, empty: false, partial: true, summary: true);
            var first = new InvalidOperationException("First IsEmpty coverage observer failed");
            var later = new ArgumentException("Later partial coverage observer failed");
            var firstSeen = false;
            var laterSeen = false;
            model.PropertyChanged += (_, e) =>
            {
                if (!firstSeen && e.PropertyName == nameof(UnifiedAgendaViewModel.IsEmpty))
                {
                    firstSeen = true; throw first;
                }
                if (laterFailure && !laterSeen && e.PropertyName == nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible))
                {
                    laterSeen = true; throw later;
                }
            };
            var actual = model.LoadAsync();
            try
            {
                Settle(host.Window);
                Assert.True(firstSeen);
                Assert.Equal(laterFailure, laterSeen);
                Assert.Equal(2, calls);
                Assert.False(actual.IsCompleted);
                Assert.False(pending.Task.IsCompleted);
                Assert.Equal(CalendarBrowsePhase.Loading, model.CalendarPhase);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
                Assert.True(view.FindControl<Grid>("LoadingFeedback")!.IsEffectivelyVisible);
                pending.SetResult(Result());
                await actual; Settle(host.Window);
                Assert.True(pending.Task.IsCompletedSuccessfully);
                Assert.Equal(CalendarBrowsePhase.Error, model.CalendarPhase);
                Assert.True(model.HasLoadError);
                if (laterFailure)
                {
                    var ordered = Assert.IsType<AggregateException>(model.CalendarOriginalFailure);
                    Assert.Equal(2, ordered.InnerExceptions.Count);
                    Assert.Same(first, ordered.InnerExceptions[0]); Assert.Same(later, ordered.InnerExceptions[1]);
                }
                else Assert.Same(first, model.CalendarOriginalFailure);
                AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            }
            finally { pending.TrySetResult(Result()); await actual; }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CoverageCues_HasItemsObserverFailureCannotSkipClosedHostCueRetirement()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var model = CreateViewModel(new StubAgendaService(Result() with { IsTruncated = true }));
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            await model.LoadAsync(); Settle(host.Window);
            AssertCoverageCues(view, model, empty: false, partial: true, summary: true);
            var original = new InvalidOperationException("Original HasItems observer failed");
            var entered = false;
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.HasItems))
                {
                    entered = true; throw original;
                }
            };
            Assert.Same(original, Assert.Throws<InvalidOperationException>(model.ClearForDeparture));
            Settle(host.Window);
            Assert.True(entered);
            Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            return true;
        }, CancellationToken.None);
    }


    [Fact]
    public async Task CoverageCues_PublicationObserverFailureStillPublishesActualPartialWarning()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var originalQuery = Task.FromResult(Result() with { IsTruncated = true });
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
            {
                calls++; return originalQuery;
            });
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            var original = new InvalidOperationException("Original publication observer failed");
            var entered = false;
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.CalendarPublication))
                {
                    entered = true; throw original;
                }
            };
            var actual = model.LoadAsync();
            Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            Settle(host.Window);
            Assert.True(entered);
            Assert.Equal(1, calls);
            Assert.True(originalQuery.IsCompletedSuccessfully);
            Assert.True(actual.IsFaulted);
            Assert.Equal(CalendarBrowsePhase.Partial, model.CalendarPhase);
            Assert.NotNull(model.CalendarPublication);
            Assert.Null(model.CalendarOriginalFailure);
            Assert.False(model.HasLoadError);
            Assert.False(model.IsLoading);
            AssertCoverageCues(view, model, empty: false, partial: true, summary: true);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CoverageCues_DepartureCollectionObserverFailureCannotSkipClosedHostCueRetirement()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var model = CreateViewModel(new StubAgendaService(Result() with { IsTruncated = true }));
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            await model.LoadAsync(); Settle(host.Window);
            AssertCoverageCues(view, model, empty: false, partial: true, summary: true);
            var original = new InvalidOperationException("Original departure collection observer failed");
            var entered = false;
            model.Items.CollectionChanged += (_, _) =>
            {
                if (!entered) { entered = true; throw original; }
            };
            Assert.Same(original, Assert.Throws<InvalidOperationException>(model.ClearForDeparture));
            Settle(host.Window);
            Assert.True(entered);
            Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CoverageCues_OriginalLoadingPrefixFailureRetiresPriorPartialWithoutEnteringAnotherQuery()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
            {
                calls++; return Task.FromResult(Result() with { IsTruncated = true });
            });
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            await model.LoadAsync(); Settle(host.Window);
            AssertCoverageCues(view, model, empty: false, partial: true, summary: true);
            var original = new InvalidOperationException("Original IsLoading prefix observer failed");
            var entered = false;
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
                {
                    entered = true; throw original;
                }
            };
            var actual = model.LoadAsync();
            Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            Settle(host.Window);
            Assert.True(entered);
            Assert.Equal(1, calls); // The original fail-fast prefix never entered a second GetAsync.
            Assert.True(actual.IsFaulted);
            Assert.False(model.IsLoading);
            Assert.False(view.FindControl<Grid>("LoadingFeedback")!.IsEffectivelyVisible);
            Assert.Equal(CalendarBrowsePhase.Unavailable, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            Assert.Null(model.CalendarOriginalFailure);
            AssertCoverageCues(view, model, empty: false, partial: false, summary: false);
            return true;
        }, CancellationToken.None);
    }


    [Theory]
    [InlineData(nameof(UnifiedAgendaViewModel.HasLoadError))]
    [InlineData(nameof(UnifiedAgendaViewModel.LoadErrorText))]
    public async Task PrefixFailure_AfterOtherResetSettersClearsOnlyOwnedBusy(string property)
    {
        var previousFailure = new InvalidOperationException("Previous original query failure");
        var previousQuery = Task.FromException<UnifiedAgendaDto>(previousFailure);
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            if (calls != 1) throw new InvalidOperationException("Prefix failure entered another query.");
            received.Add(previousQuery);
            return previousQuery;
        });
        var model = CreateViewModel(service);
        var original = new InvalidOperationException("Original reset-prefix observer failed");
        var entered = false;
        var verified = new HashSet<Task>();
        Task? warmLoad = null;
        Task? actual = null;
        Exception? observation = null;
        try
        {
            warmLoad = model.LoadAsync();
            await warmLoad;
            Assert.Same(previousFailure, model.CalendarOriginalFailure);
            verified.Add(previousQuery);
            Assert.True(model.HasLoadError);
            Assert.Equal(previousFailure.Message, model.LoadErrorText);
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == property)
                {
                    entered = true;
                    throw original;
                }
            };
            actual = model.LoadAsync();
            Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            verified.Add(actual);
            Assert.True(entered);
            Assert.Equal(1, calls);
            Assert.False(model.IsLoading);
            Assert.False(model.HasLoadError);
            Assert.Equal(property == nameof(UnifiedAgendaViewModel.HasLoadError)
                ? previousFailure.Message : string.Empty, model.LoadErrorText);
            Assert.Equal(CalendarBrowsePhase.Unavailable, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            Assert.Null(model.CalendarOriginalFailure);
            Assert.False(model.IsEmpty);
            Assert.False(model.IsPartialCoverageVisible);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            await OriginalUiTaskSettlement.JoinAsync(observation, [warmLoad, actual, .. received], verified);
        }
    }

    [Fact]
    public async Task PrefixChangingFailure_AlreadyFalseHasNoSyntheticFalseTransition()
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            throw new InvalidOperationException("A failed prefix must not enter GetAsync.");
        });
        var model = CreateViewModel(service);
        var original = new InvalidOperationException("Original changing prefix failed before assignment");
        var changing = 0;
        var changed = 0;
        var cues = new List<string?>();
        model.PropertyChanging += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
            {
                changing++;
                throw original;
            }
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading)) changed++;
            if (e.PropertyName is nameof(UnifiedAgendaViewModel.IsEmpty)
                or nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible)
                or nameof(UnifiedAgendaViewModel.IsCoverageSummaryVisible)) cues.Add(e.PropertyName);
        };
        Task? actual = null;
        var verified = new HashSet<Task>();
        Exception? observation = null;
        try
        {
            actual = model.LoadAsync();
            Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            verified.Add(actual);
            Assert.Equal(0, calls);
            Assert.Equal(1, changing);
            Assert.Equal(0, changed);
            Assert.False(model.IsLoading);
            Assert.Equal(CalendarBrowsePhase.Unavailable, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            Assert.Equal(new[] { nameof(UnifiedAgendaViewModel.IsEmpty),
                nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible),
                nameof(UnifiedAgendaViewModel.IsCoverageSummaryVisible) }, cues);
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, [actual], verified); }
    }

    [Fact]
    public async Task PrefixFailure_RetainsOrderedCleanupFailuresAndAttemptsAllCues()
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            throw new InvalidOperationException("A failed prefix must not enter GetAsync.");
        });
        var model = CreateViewModel(service);
        var original = new InvalidOperationException("Original changed prefix failed");
        var changingFailure = new InvalidOperationException("Owned false-changing cleanup failed");
        var cueFailure = new InvalidOperationException("Owned first coverage cue failed");
        var prefixFailed = false;
        var falseChanged = 0;
        var cues = new List<string?>();
        model.PropertyChanging += (_, e) =>
        {
            if (prefixFailed && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
                throw changingFailure;
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
            {
                if (!prefixFailed && model.IsLoading)
                {
                    prefixFailed = true;
                    throw original;
                }
                if (!model.IsLoading) falseChanged++;
            }
            if (e.PropertyName is nameof(UnifiedAgendaViewModel.IsEmpty)
                or nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible)
                or nameof(UnifiedAgendaViewModel.IsCoverageSummaryVisible))
            {
                cues.Add(e.PropertyName);
                if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsEmpty)) throw cueFailure;
            }
        };
        Task? actual = null;
        var verified = new HashSet<Task>();
        Exception? observation = null;
        try
        {
            actual = model.LoadAsync();
            var failure = await Assert.ThrowsAsync<AggregateException>(() => actual);
            Assert.Collection(failure.InnerExceptions,
                first => Assert.Same(original, first),
                second => Assert.Same(changingFailure, second),
                third => Assert.Same(cueFailure, third));
            verified.Add(actual);
            Assert.False(model.IsLoading);
            Assert.Equal(1, falseChanged);
            Assert.Equal(0, calls);
            Assert.Equal(CalendarBrowsePhase.Unavailable, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            Assert.Equal(new[] { nameof(UnifiedAgendaViewModel.IsEmpty),
                nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible),
                nameof(UnifiedAgendaViewModel.IsCoverageSummaryVisible) }, cues);
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, [actual], verified); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrefixFailure_CleanupReentryCannotClearNewerHeldOriginalLoad(bool beforeWrite)
    {
        var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            received.Add(pending.Task);
            return pending.Task;
        });
        var model = CreateViewModel(service);
        var original = new InvalidOperationException("Original prefix failed before cleanup reentry");
        var prefixFailed = false;
        var cleanupEntered = false;
        Task? nestedLoad = null;
        Task? actual = null;
        var verified = new HashSet<Task>();
        Exception? observation = null;
        model.PropertyChanged += (_, e) =>
        {
            if (!prefixFailed && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
            {
                prefixFailed = true;
                throw original;
            }
            if (!beforeWrite && prefixFailed && !cleanupEntered
                && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading)
            {
                cleanupEntered = true;
                nestedLoad = model.LoadAsync();
            }
        };
        model.PropertyChanging += (_, e) =>
        {
            if (beforeWrite && prefixFailed && !cleanupEntered
                && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
            {
                cleanupEntered = true;
                nestedLoad = model.LoadAsync();
            }
        };
        try
        {
            actual = model.LoadAsync();
            Assert.True(actual.IsFaulted);
            Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            verified.Add(actual);
            Assert.True(cleanupEntered);
            Assert.NotNull(nestedLoad);
            Assert.False(nestedLoad!.IsCompleted);
            Assert.Same(pending.Task, Assert.Single(received));
            Assert.Equal(1, calls);
            Assert.True(model.IsLoading);
            Assert.Equal(CalendarBrowsePhase.Loading, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            var newer = Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m));
            pending.SetResult(newer);
            await nestedLoad;
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.Equal(newer.Items[0].SourceId, Assert.Single(model.Items).SourceId);
            Assert.False(model.IsLoading);
            Assert.Equal(1, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            pending.TrySetResult(Result());
            await OriginalUiTaskSettlement.JoinAsync(observation, [actual, nestedLoad, .. received], verified);
        }
    }

    [Fact]
    public async Task PrefixFailure_AlreadyStaleOwnerKeepsNewerHeldLoad()
    {
        var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            received.Add(pending.Task);
            return pending.Task;
        });
        var model = CreateViewModel(service);
        var original = new InvalidOperationException("Original prefix became stale before its catch");
        var entered = false;
        var oldFalseChanging = 0;
        Task? nestedLoad = null;
        Task? actual = null;
        var verified = new HashSet<Task>();
        Exception? observation = null;
        model.PropertyChanged += (_, e) =>
        {
            if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
            {
                entered = true;
                nestedLoad = model.LoadAsync();
                throw original;
            }
        };
        model.PropertyChanging += (_, e) =>
        {
            if (entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading)) oldFalseChanging++;
        };
        try
        {
            actual = model.LoadAsync();
            Assert.True(actual.IsFaulted);
            Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            verified.Add(actual);
            Assert.True(entered);
            Assert.NotNull(nestedLoad);
            Assert.False(nestedLoad!.IsCompleted);
            Assert.Same(pending.Task, Assert.Single(received));
            Assert.Equal(1, calls);
            Assert.Equal(0, oldFalseChanging);
            Assert.True(model.IsLoading);
            Assert.Equal(CalendarBrowsePhase.Loading, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            var newer = Result(Item(AgendaAction.None, AgendaItemKind.Income, 300m));
            pending.SetResult(newer);
            await nestedLoad;
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.Equal(newer.Items[0].SourceId, Assert.Single(model.Items).SourceId);
            Assert.False(model.IsLoading);
            Assert.Equal(1, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            pending.TrySetResult(Result());
            await OriginalUiTaskSettlement.JoinAsync(observation, [actual, nestedLoad, .. received], verified);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NormalFinally_ReentryKeepsNewerHeldOriginalLoad(bool beforeWrite)
    {
        var oldResult = Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m));
        var firstQuery = Task.FromResult(oldResult);
        var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            var original = calls switch
            {
                1 => firstQuery,
                2 => pending.Task,
                _ => throw new InvalidOperationException("Normal finally replayed an original query."),
            };
            received.Add(original);
            return original;
        });
        var model = CreateViewModel(service);
        var entered = false;
        Task? nestedLoad = null;
        Task? outer = null;
        Exception? observation = null;
        model.PropertyChanging += (_, e) =>
        {
            if (beforeWrite && !entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
            {
                entered = true;
                nestedLoad = model.LoadAsync();
            }
        };
        model.PropertyChanged += (_, e) =>
        {
            if (!beforeWrite && !entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading)
            {
                entered = true;
                nestedLoad = model.LoadAsync();
            }
        };
        try
        {
            outer = model.LoadAsync();
            Assert.True(outer.IsCompletedSuccessfully);
            await outer;
            Assert.True(entered);
            Assert.NotNull(nestedLoad);
            Assert.False(nestedLoad!.IsCompleted);
            Assert.Collection(received,
                first => Assert.Same(firstQuery, first),
                second => Assert.Same(pending.Task, second));
            Assert.Equal(2, calls);
            Assert.True(model.IsLoading);
            Assert.Equal(CalendarBrowsePhase.Loading, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            Assert.False(model.IsEmpty);
            Assert.False(model.IsPartialCoverageVisible);
            var newer = Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m));
            pending.SetResult(newer);
            await nestedLoad;
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.Equal(newer.Items[0].SourceId, Assert.Single(model.Items).SourceId);
            Assert.NotNull(model.CalendarPublication);
            Assert.True(model.IsCalendarPublicationCurrent(model.CalendarPublication!));
            Assert.False(model.IsLoading);
            Assert.Equal(2, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            pending.TrySetResult(Result());
            await OriginalUiTaskSettlement.JoinAsync(observation, [outer, nestedLoad, .. received]);
        }
    }

    [Fact]
    public async Task NormalFinally_AlreadyClearedHasNoDuplicateFalseChanged()
    {
        var result = Result(Item(AgendaAction.None, AgendaItemKind.Income, 300m));
        var query = Task.FromResult(result);
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            received.Add(query);
            return query;
        });
        var model = CreateViewModel(service);
        var entered = false;
        var falseChanging = 0;
        var falseChanged = 0;
        Task? actual = null;
        Exception? observation = null;
        model.PropertyChanging += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
            {
                falseChanging++;
                if (!entered)
                {
                    entered = true;
                    model.IsLoading = false;
                }
            }
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading) falseChanged++;
        };
        try
        {
            actual = model.LoadAsync();
            Assert.True(actual.IsCompletedSuccessfully);
            await actual;
            Assert.True(entered);
            Assert.Equal(2, falseChanging); // Outer attempted transition and the listener's actual inner transition.
            Assert.Equal(1, falseChanged);
            Assert.Equal(1, calls);
            Assert.Same(query, Assert.Single(received));
            Assert.False(model.IsLoading);
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.Equal(result.Items[0].SourceId, Assert.Single(model.Items).SourceId);
            Assert.NotNull(model.CalendarPublication);
            Assert.True(model.IsCalendarPublicationCurrent(model.CalendarPublication!));
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, [actual, .. received]); }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task NormalFinally_NotificationFailureRemainsDirectAndFailFast(bool beforeWrite, bool queryFails)
    {
        var queryFailure = new InvalidOperationException("Original query failed before normal cleanup.");
        var query = queryFails ? Task.FromException<UnifiedAgendaDto>(queryFailure)
            : Task.FromResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 400m)));
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            received.Add(query);
            return query;
        });
        var model = CreateViewModel(service);
        var notificationFailure = new InvalidOperationException("Original normal-finally notification failed.");
        var normalEntered = false;
        var falseChanged = 0;
        var laterCues = new List<string?>();
        var verified = new HashSet<Task>();
        Task? actual = null;
        Exception? observation = null;
        model.PropertyChanging += (_, e) =>
        {
            if (beforeWrite && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
            {
                normalEntered = true;
                throw notificationFailure;
            }
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading)
            {
                falseChanged++;
                if (!beforeWrite)
                {
                    normalEntered = true;
                    throw notificationFailure;
                }
            }
            if (normalEntered && e.PropertyName is nameof(UnifiedAgendaViewModel.IsEmpty)
                or nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible)
                or nameof(UnifiedAgendaViewModel.IsCoverageSummaryVisible)) laterCues.Add(e.PropertyName);
        };
        try
        {
            actual = model.LoadAsync();
            Assert.True(actual.IsFaulted);
            Assert.Same(notificationFailure, await Assert.ThrowsAsync<InvalidOperationException>(() => actual));
            verified.Add(actual);
            if (queryFails)
            {
                Assert.Same(queryFailure, await Assert.ThrowsAsync<InvalidOperationException>(() => query));
                verified.Add(query);
                Assert.Same(queryFailure, model.CalendarOriginalFailure);
            }
            else
            {
                Assert.True(query.IsCompletedSuccessfully);
                Assert.Null(model.CalendarOriginalFailure);
            }
            Assert.True(normalEntered);
            Assert.Equal(beforeWrite, model.IsLoading);
            Assert.Equal(beforeWrite ? 0 : 1, falseChanged);
            Assert.Empty(laterCues);
            Assert.Equal(1, calls);
            Assert.Same(query, Assert.Single(received));
            Assert.Equal(queryFails ? CalendarBrowsePhase.Error : CalendarBrowsePhase.Loading, model.CalendarPhase);
            Assert.Equal(queryFails, model.HasLoadError);
            Assert.Null(model.CalendarPublication);
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, [actual, .. received], verified); }
    }

    [Fact]
    public async Task NormalFinally_DepartureDuringChangingOmitsStaleChanged()
    {
        var query = Task.FromResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 500m)));
        var received = new List<Task<UnifiedAgendaDto>>();
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            calls++;
            received.Add(query);
            return query;
        });
        var model = CreateViewModel(service);
        var entered = false;
        var falseChanged = 0;
        Task? actual = null;
        Exception? observation = null;
        model.PropertyChanging += (_, e) =>
        {
            if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && model.IsLoading)
            {
                entered = true;
                model.ClearForDeparture();
            }
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading) falseChanged++;
        };
        try
        {
            actual = model.LoadAsync();
            Assert.True(actual.IsCompletedSuccessfully);
            await actual;
            Assert.True(entered);
            Assert.Equal(1, falseChanged);
            Assert.Equal(1, calls);
            Assert.Same(query, Assert.Single(received));
            Assert.False(model.IsLoading);
            Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            Assert.Empty(model.Items);
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, [actual, .. received]); }
    }

    [Fact]
    public async Task CoverageCues_ErrorCueReentryCannotOverwriteACompletedNewerOriginalLoad()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var original = new InvalidOperationException("Original agenda query failed before cue reentry");
            var originalQuery = Task.FromException<UnifiedAgendaDto>(original);
            var newerQuery = Task.FromResult(Result());
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
                ++calls == 1 ? originalQuery : newerQuery);
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            host.Window.Show(); Settle(host.Window);
            var entered = false;
            object? observedOriginalFailure = null;
            Task? newerLoad = null;
            model.PropertyChanged += (_, e) =>
            {
                if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsPartialCoverageVisible)
                    && model.CalendarPhase == CalendarBrowsePhase.Error)
                {
                    entered = true;
                    observedOriginalFailure = model.CalendarOriginalFailure;
                    newerLoad = model.LoadAsync();
                    Assert.True(newerLoad.IsCompletedSuccessfully);
                }
            };
            var actual = model.LoadAsync();
            await actual;
            Assert.NotNull(newerLoad);
            await newerLoad!;
            Settle(host.Window);
            Assert.True(entered);
            Assert.Equal(2, calls);
            Assert.True(actual.IsCompletedSuccessfully); // Preserve the original handled-query-error behavior.
            Assert.True(originalQuery.IsFaulted);
            Assert.Same(original, originalQuery.Exception!.InnerException);
            Assert.Same(original, observedOriginalFailure);
            Assert.True(newerQuery.IsCompletedSuccessfully);
            Assert.True(newerLoad!.IsCompletedSuccessfully);
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.NotNull(model.CalendarPublication);
            Assert.Null(model.CalendarOriginalFailure);
            Assert.False(model.IsLoading);
            Assert.False(model.HasLoadError);
            Assert.Equal(string.Empty, model.LoadErrorText);
            Assert.Equal("No planned items", model.SummaryText);
            AssertCoverageCues(view, model, empty: true, partial: false, summary: true);
            return true;
        }, CancellationToken.None);
    }

    private static void AssertCoverageCues(UnifiedAgendaView view, UnifiedAgendaViewModel model,
        bool empty, bool partial, bool summary)
    {
        Assert.Equal(empty, model.IsEmpty);
        Assert.Equal(partial, model.IsPartialCoverageVisible);
        Assert.Equal(summary, model.IsCoverageSummaryVisible);
        Assert.Equal(empty, view.FindControl<TextBlock>("AgendaEmptyCue")!.IsEffectivelyVisible);
        Assert.Equal(partial, view.FindControl<TextBlock>("AgendaPartialCue")!.IsEffectivelyVisible);
        Assert.Equal(summary, view.FindControl<TextBlock>("AgendaCoverageSummary")!.IsEffectivelyVisible);
    }

    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(0, true)]
    [InlineData(512, true)]
    [InlineData(0, false)]
    public async Task SharedAgenda_PreservesEveryOriginalRowAndVisibleCoverage(int count, bool partial)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var original = Enumerable.Range(0, count)
                .Select(_ => Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)).ToArray();
            var model = CreateViewModel(new StubAgendaService(Result(original) with { IsTruncated = partial }));
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 390, 620);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                await model.LoadAsync(); Settle(window);
                Settle(window);
                var calendar = Assert.IsType<CalendarView>(view.FindControl<CalendarView>("SharedAgenda"));
                var snapshot = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                Assert.Equal(CalendarPresentationMode.Agenda, snapshot.Mode);
                Assert.Equal(CalendarPresentationState.Ready, snapshot.State);
                Assert.Equal(partial ? CalendarBrowsePhase.Partial : CalendarBrowsePhase.Ready, model.CalendarPhase);
                Assert.Equal(typeof(CalendarBrowseSnapshot<,>), model.CalendarPublication!.GetType().GetGenericTypeDefinition());
                Assert.Empty(snapshot.MonthDays);
                Assert.Null(snapshot.Timeline);
                Assert.Null(snapshot.SelectEntryCommand);
                Assert.Equal(count, snapshot.AgendaEntries.Count);
                for (var index = 0; index < count; index++)
                {
                    Assert.Same(model.Items[index], snapshot.AgendaEntries[index].Payload);
                    Assert.Same(model.Items[index], snapshot.AgendaEntries[index].SelectionIntent.Payload);
                    Assert.Same(snapshot.Scope, snapshot.AgendaEntries[index].SelectionIntent.Scope);
                }
                Assert.Equal(model.SummaryText, snapshot.RangeLabel);
                Assert.Equal(partial, model.IsTruncated);
                Assert.Equal(count == 0 && !partial, model.IsEmpty);
                Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), block =>
                    block.Text == (partial ? "This agenda is incomplete. Narrow the selected period to review more local items." : model.SummaryText)
                    && (partial ? block.IsVisible : true));
                Assert.True(snapshot.IsScopeCurrent(snapshot.Scope));
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAgenda_UsesOriginalTwoStepCommandAndInheritedAmountMasking()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var loans = new RecordingLoanService();
            var model = CreateViewModel(new StubAgendaService(Result(
                Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m))), loans);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 820);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                await model.LoadAsync(); Settle(window);
                Settle(window);
                var row = Assert.Single(model.Items);
                var calendar = Assert.IsType<CalendarView>(view.FindControl<CalendarView>("SharedAgenda"));
                var list = Assert.Single(calendar.GetVisualDescendants().OfType<ListBox>());
                list.SelectedItem = Assert.Single(calendar.Snapshot!.AgendaEntries);
                Assert.Equal(0, loans.RecordCount);
                Assert.False(row.IsConfirmationVisible);
                var request = view.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Review local agenda confirmation");
                Assert.Null(request.CommandParameter);
                ClickOriginalButton(window, request);
                Settle(window);
                Assert.True(row.IsConfirmationVisible);
                Assert.Equal(0, loans.RecordCount);
                var amount = Assert.Single(view.GetVisualDescendants().OfType<SensitiveTextBlock>());
                PrivacyPresentation.SetAreAmountsHidden(view, true);
                Assert.Equal("Amount hidden", amount.Text);
                Assert.Equal("Amount hidden", AutomationProperties.GetName(amount));
                Assert.Equal(row.AmountText, amount.SensitiveText);
                Assert.DoesNotContain(row.AmountText, calendar.Snapshot!.AgendaEntries[0].AccessibleLabel);
                var confirm = view.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Confirm local agenda record");
                Assert.Same(row, confirm.CommandParameter);
                ClickOriginalButton(window, confirm); // Real cached Button enablement and activation path.
                var actualCommandTask = Assert.IsAssignableFrom<Task>(row.ConfirmCommand.ExecutionTask);
                await actualCommandTask;
                Assert.Equal(1, loans.RecordCount);
                Assert.Equal(row.SourceId, loans.LastLoanId);
                Assert.Equal(row.OccurrenceDate, loans.LastOccurrenceDate);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAgenda_RetiresBeforeLoadingAndCollectionCallbacksAndJoinsOriginalLoad()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
                ++calls == 1 ? Task.FromResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))) : pending.Task);
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                await model.LoadAsync(); Settle(window);
                var calendar = Assert.IsType<CalendarView>(view.FindControl<CalendarView>("SharedAgenda"));
                var original = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                var sawRetiredBeforeChanging = false;
                model.PropertyChanging += (_, e) =>
                {
                    if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
                        sawRetiredBeforeChanging |= !original.IsScopeCurrent(original.Scope);
                };
                var actualLoad = model.LoadAsync();
                Assert.True(sawRetiredBeforeChanging);
                Assert.False(actualLoad.IsCompleted);
                Assert.Null(calendar.Snapshot);
                pending.SetResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m)));
                await actualLoad; Settle(window);
                var replacement = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                Assert.NotSame(original.Scope, replacement.Scope);
                Assert.False(original.IsScopeCurrent(original.Scope));
                var retiredBeforeRowsObserver = false;
                model.Items.CollectionChanged += (_, _) =>
                    retiredBeforeRowsObserver |= !replacement.IsScopeCurrent(replacement.Scope);
                model.ClearForDeparture();
                Assert.True(retiredBeforeRowsObserver);
                Assert.Null(calendar.Snapshot);
                Assert.False(replacement.IsScopeCurrent(replacement.Scope));
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAgenda_DataContextReplacementAndDetachRetireBorrowedPublication()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var first = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))));
            var second = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m))));
            var view = new UnifiedAgendaView { DataContext = first };
            using var host = new AgendaHost(view, first, 900, 620);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                await first.LoadAsync(); Settle(window);
                var calendar = Assert.IsType<CalendarView>(view.FindControl<CalendarView>("SharedAgenda"));
                var original = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                view.DataContext = second;
                Assert.Null(calendar.Snapshot);
                Assert.False(original.IsScopeCurrent(original.Scope));
                await second.LoadAsync();
                Settle(window);
                Assert.Null(calendar.Snapshot); // The original Plan still owns first, not a guessed foreign parent.
                host.Model.CurrentPage = AgendaHost.PlanFor(second);
                Settle(window);
                var currentView = host.Root.GetVisualDescendants().OfType<UnifiedAgendaView>().Single();
                var currentCalendar = currentView.FindControl<CalendarView>("SharedAgenda")!;
                var current = Assert.IsType<CalendarPresentationSnapshot>(currentCalendar.Snapshot);
                first.ClearForDeparture();
                Assert.Same(current, currentCalendar.Snapshot);
                window.Content = null;
                Assert.False(current.IsScopeCurrent(current.Scope));
                Assert.Null(currentCalendar.Snapshot);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(390, 360, 2.5)]
    [InlineData(1100, 820, 1)]
    public async Task PlanHostsSharedAgendaAndOriginalFormsInSeparateOwnedScrollers(double width, double height, double scale)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var agenda = CreateViewModel(new StubAgendaService(Result(
                Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m))));
            var model = new PlanViewModel(null!, null!, null!, null!, agenda: agenda)
            { LoanName = "retain the same draft", GoalName = "retain the same goal" };
            var view = new PlanView { DataContext = model };
            using var host = new AgendaHost(view, model, width, height);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                var tabs = Assert.IsType<TabControl>(view.FindControl<TabControl>("PlanSections"));
                var agendaTab = Assert.IsType<TabItem>(view.FindControl<TabItem>("AgendaTab"));
                var details = Assert.IsType<TabItem>(view.FindControl<TabItem>("PlanDetailsTab"));
                Assert.Same(agendaTab, tabs.SelectedItem);
                var agendaView = Assert.IsType<UnifiedAgendaView>(agendaTab.Content);
                var calendar = Assert.IsType<CalendarView>(agendaView.FindControl<CalendarView>("SharedAgenda"));
                calendar.AppliedFontScale = scale;
                await agenda.LoadAsync();
                Settle(window);
                Assert.DoesNotContain(calendar.GetVisualAncestors(), ancestor => ancestor is ScrollViewer);
                var controls = Assert.IsType<ScrollViewer>(agendaView.FindControl<ScrollViewer>("AgendaControlsScrollViewer"));
                Assert.True(double.IsFinite(controls.MaxHeight) && controls.MaxHeight > 0);
                Assert.True(calendar.Bounds.Height > 0);
                tabs.SelectedItem = details;
                Settle(window);
                var forms = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("PlanDetailsScrollViewer"));
                Assert.True(forms.IsEffectivelyVisible);
                Assert.DoesNotContain(forms.GetVisualAncestors(), ancestor => ancestor is CalendarView);
                Assert.Contains(forms.GetVisualDescendants().OfType<Button>(), button => ReferenceEquals(button.Command, model.AddLoanEmiCommand));
                Assert.Contains(forms.GetVisualDescendants().OfType<Button>(), button => ReferenceEquals(button.Command, model.EditGoalCommand)
                    || ReferenceEquals(button.Command, model.AddGoalCommand));
                tabs.SelectedItem = agendaTab;
                Settle(window);
                Assert.Equal("retain the same draft", model.LoanName);
                Assert.Equal("retain the same goal", model.GoalName);
                Assert.Same(model, view.DataContext);
                Assert.Same(agenda, agendaView.DataContext);
                var noAgenda = new PlanViewModel(null!, null!, null!, null!);
                view.DataContext = noAgenda;
                Settle(window);
                Assert.False(agendaTab.IsVisible);
                Assert.Same(details, tabs.SelectedItem);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(390, 844, true)]
    [InlineData(360, 760, false)]
    public async Task PlanAgenda_EmptyCueFitsWithoutClip_AndAgendaSelectedPipeUsesBrandGold(double width, double height, bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var app = Assert.IsAssignableFrom<Avalonia.Application>(Avalonia.Application.Current);
            var previousTheme = app.RequestedThemeVariant;
            app.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;

            var agenda = CreateViewModel(new StubAgendaService(Result()));
            var model = AgendaHost.PlanFor(agenda);
            var view = new PlanView { DataContext = model };
            view.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude((Uri?)null)
            {
                Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
            });
            using var host = new AgendaHost(view, model, width, height, shell: true);
            var window = host.Window;
            window.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            try
            {
                window.Show();
                Settle(window);
                await agenda.LoadAsync();
                Settle(window);

                var agendaTab = Assert.IsType<TabItem>(view.FindControl<TabItem>("AgendaTab"));
                Assert.True(agendaTab.IsSelected);
                Assert.True(window.TryFindResource("InnvtAccentBrush", window.ActualThemeVariant, out var accentObj));
                var resolvedAccent = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(accentObj);
                var pipe = Assert.Single(
                    agendaTab.GetTemplateDescendants().OfType<Control>(),
                    control => control.Name == "PART_SelectedPipe");
                Assert.True(pipe.IsEffectivelyVisible);
                var pipeBrush = pipe switch
                {
                    Avalonia.Controls.Shapes.Shape shape => Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(shape.Fill),
                    Border border => Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(border.Background),
                    _ => throw new Xunit.Sdk.XunitException($"Unexpected PART_SelectedPipe type: {pipe.GetType().FullName}"),
                };
                Assert.Equal(resolvedAccent.Color, pipeBrush.Color);

                var agendaView = Assert.IsType<UnifiedAgendaView>(agendaTab.Content);
                var workspace = Assert.IsType<Grid>(agendaView.FindControl<Grid>("AgendaWorkspace"));
                var controls = Assert.IsType<ScrollViewer>(agendaView.FindControl<ScrollViewer>("AgendaControlsScrollViewer"));
                var cue = Assert.IsType<TextBlock>(agendaView.FindControl<TextBlock>("AgendaEmptyCue"));
                Assert.True(cue.IsEffectivelyVisible);
                Assert.Equal(1, Grid.GetRow(cue));
                Assert.Equal("Nothing planned for this period.", cue.Text);
                Assert.Equal(Avalonia.Media.TextWrapping.Wrap, cue.TextWrapping);
                Assert.True(cue.LineHeight >= 20d);
                Assert.True(cue.Padding.Bottom >= 4d);
                Assert.True(cue.Bounds.Height >= cue.LineHeight && cue.Bounds.Width > 0d);
                Assert.True(controls.Extent.Height <= controls.Viewport.Height + 0.5,
                    $"Empty agenda controls overflowed scroll viewport: extent={controls.Extent.Height}, viewport={controls.Viewport.Height}.");

                var topLeft = cue.TranslatePoint(new Point(0, 0), workspace);
                var bottomRight = cue.TranslatePoint(new Point(cue.Bounds.Width, cue.Bounds.Height), workspace);
                Assert.NotNull(topLeft);
                Assert.NotNull(bottomRight);
                Assert.True(topLeft!.Value.Y >= 0d && bottomRight!.Value.Y <= workspace.Bounds.Height + 0.5,
                    $"AgendaEmptyCue vertical bounds ({topLeft.Value.Y}..{bottomRight!.Value.Y}) exceed AgendaWorkspace height ({workspace.Bounds.Height}).");
                Assert.True(bottomRight.Value.X <= workspace.Bounds.Width + 0.5,
                    $"AgendaEmptyCue right ({bottomRight.Value.X}) exceeds AgendaWorkspace width ({workspace.Bounds.Width}).");
            }
            finally
            {
                window.Close();
                app.RequestedThemeVariant = previousTheme;
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2.5)]
    public async Task PlanAgendaControls_ClearFiniteCapAtActualZeroHeightAndRestoreCurrentBudget(double scale)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var suppliedItem = Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m);
            var stub = new StubAgendaService(Result(suppliedItem));
            var entries = new List<(DateOnly Anchor, AgendaPeriod Period, CancellationToken Token)>();
            var queries = new List<Task<UnifiedAgendaDto>>();
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((method, args) =>
            {
                if (method.Name != nameof(IUnifiedAgendaService.GetAsync))
                    throw new InvalidOperationException($"Unexpected agenda service call: {method.Name}");
                var entry = ((DateOnly)args![0]!, (AgendaPeriod)args[1]!, (CancellationToken)args[2]!);
                entries.Add(entry); // Count the actual service boundary, not a presumed lack of reloads.
                var originalQuery = stub.GetAsync(entry.Item1, entry.Item2, entry.Item3);
                queries.Add(originalQuery); // Retain the exact Task before returning it to the original loader.
                return originalQuery;
            });
            var loans = new RecordingLoanService();
            var agenda = CreateViewModel(service, loans);
            var plan = AgendaHost.PlanFor(agenda);
            plan.LoanName = "preserve this loan draft";
            plan.GoalName = "preserve this goal draft";
            var view = new PlanView { DataContext = plan };
            using var cancellation = new CancellationTokenSource();
            AgendaHost? host = null;
            Grid? workspace = null;
            Task? originalLoad = null;
            Task? originalDeparture = null;
            var heightWriteAttempted = false;
            Exception? observation = null;
            try
            {
                host = new AgendaHost(view, plan, 1100, 820);
                var window = host.Window;
                void SettleActualLayout()
                {
                    Settle(window);
                    Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                    Settle(window);
                }
                window.Show();
                SettleActualLayout();
                originalLoad = agenda.LoadAsync(cancellation.Token);
                await originalLoad;
                var originalQuery = Assert.Single(queries);
                await originalQuery;
                SettleActualLayout();
                Assert.True(originalLoad.IsCompletedSuccessfully);
                Assert.True(originalQuery.IsCompletedSuccessfully);
                var originalEntry = Assert.Single(entries);
                Assert.Equal(cancellation.Token, originalEntry.Token);
                Assert.Equal(AgendaPeriod.Week, originalEntry.Period);
                Assert.Equal(stub.LastAnchorDate, originalEntry.Anchor);
                var tabs = Assert.IsType<TabControl>(view.FindControl<TabControl>("PlanSections"));
                var tab = Assert.IsType<TabItem>(view.FindControl<TabItem>("AgendaTab"));
                Assert.Same(tab, tabs.SelectedItem);
                var agendaView = Assert.IsType<UnifiedAgendaView>(tab.Content);
                var calendar = Assert.IsType<CalendarView>(agendaView.FindControl<CalendarView>("SharedAgenda"));
                workspace = Assert.IsType<Grid>(agendaView.FindControl<Grid>("AgendaWorkspace"));
                var controls = Assert.IsType<ScrollViewer>(agendaView.FindControl<ScrollViewer>("AgendaControlsScrollViewer"));
                calendar.AppliedFontScale = scale;
                SettleActualLayout();
                Assert.Equal(scale, calendar.AppliedFontScale); // After actual original load and layout publication.
                Assert.Equal(0d, workspace.MinHeight);
                Assert.True(double.IsNaN(workspace.Height));
                Assert.Equal(BindingPriority.Unset, workspace.GetDiagnostic(Layoutable.HeightProperty).Priority);
                // Exact known default/Unset proves this fixture has no local Height to overwrite.
                var publication = agenda.CalendarPublication;
                Assert.NotNull(publication);
                var snapshot = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                var row = Assert.Single(agenda.Items);
                Assert.Same(row, Assert.Single(snapshot.AgendaEntries).Payload);
                var period = agenda.SelectedPeriod;
                var queryCount = entries.Count;
                Assert.True(workspace.Bounds.Height > 0);
                Assert.True(double.IsFinite(controls.MaxHeight) && controls.MaxHeight > 0);
                Assert.Equal(AdaptiveLayoutPolicy.GetMaximumControlsHeight(workspace.Bounds.Height, scale), controls.MaxHeight);
                var review = ActionButton(agendaView, "Review local agenda confirmation");
                Assert.Null(review.CommandParameter);
                Assert.True(review.Command!.CanExecute(review.CommandParameter));
                ClickOriginalButton(window, review);
                SettleActualLayout();
                Assert.True(row.IsConfirmationVisible);
                Assert.Equal(0, loans.RecordCount);
                heightWriteAttempted = true; // Cleanup owns this attempted public assignment even if its callback throws.
                workspace.Height = 0;
                SettleActualLayout();
                Assert.Equal(0d, workspace.Bounds.Height); // Direct real layout evidence precedes the cap oracle.
                Assert.Same(controls, agendaView.FindControl<ScrollViewer>("AgendaControlsScrollViewer"));
                Assert.True(double.IsPositiveInfinity(controls.MaxHeight));
                calendar.AppliedFontScale = scale == 1 ? 2.5 : 1;
                SettleActualLayout();
                Assert.Equal(scale == 1 ? 2.5 : 1, calendar.AppliedFontScale);
                Assert.Equal(0d, workspace.Bounds.Height);
                Assert.True(double.IsPositiveInfinity(controls.MaxHeight));
                calendar.AppliedFontScale = scale;
                SettleActualLayout();
                Assert.Equal(scale, calendar.AppliedFontScale);
                Assert.True(double.IsPositiveInfinity(controls.MaxHeight));
                workspace.ClearValue(Layoutable.HeightProperty);
                SettleActualLayout();
                Assert.True(double.IsNaN(workspace.Height));
                Assert.Equal(BindingPriority.Unset, workspace.GetDiagnostic(Layoutable.HeightProperty).Priority);
                Assert.True(workspace.Bounds.Height > 0);
                Assert.Equal(scale, calendar.AppliedFontScale);
                Assert.True(double.IsFinite(controls.MaxHeight) && controls.MaxHeight > 0);
                Assert.Equal(AdaptiveLayoutPolicy.GetMaximumControlsHeight(workspace.Bounds.Height, scale), controls.MaxHeight);
                Assert.Same(controls, agendaView.FindControl<ScrollViewer>("AgendaControlsScrollViewer"));
                Assert.Equal(queryCount, entries.Count);
                Assert.Single(queries);
                Assert.Same(originalQuery, queries[0]);
                Assert.Equal(period, agenda.SelectedPeriod);
                Assert.Same(publication, agenda.CalendarPublication);
                Assert.Same(snapshot, calendar.Snapshot);
                Assert.Same(row, Assert.Single(agenda.Items));
                Assert.Same(row, Assert.Single(snapshot.AgendaEntries).Payload);
                Assert.Equal(suppliedItem.SourceId, row.SourceId);
                Assert.Equal(suppliedItem.OccurrenceDate, row.OccurrenceDate);
                Assert.Equal("preserve this loan draft", plan.LoanName);
                Assert.Equal("preserve this goal draft", plan.GoalName);
                Assert.True(row.IsConfirmationVisible);
                // Reacquire the current realized receiver after layout/virtualization; do not invent row-visual identity.
                var cancel = ActionButton(agendaView, "Keep agenda item pending");
                Assert.Null(cancel.CommandParameter);
                Assert.True(cancel.Command!.CanExecute(cancel.CommandParameter));
                ClickOriginalButton(window, cancel);
                SettleActualLayout();
                Assert.False(row.IsConfirmationVisible);
                Assert.Equal(0, loans.RecordCount);
                Assert.Null(row.ConfirmCommand.ExecutionTask); // Review/Cancel never entered the financial async command.
                Assert.Equal(queryCount, entries.Count);
                Assert.Same(publication, agenda.CalendarPublication);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new PresentationCleanup(observation);
                if (heightWriteAttempted && workspace is not null)
                    cleanup.Attempt(() =>
                    {
                        workspace.ClearValue(Layoutable.HeightProperty);
                        Assert.True(double.IsNaN(workspace.Height));
                        Assert.Equal(BindingPriority.Unset, workspace.GetDiagnostic(Layoutable.HeightProperty).Priority);
                    });
                cleanup.Attempt(() => originalDeparture = plan.OnNavigatedFromAsync());
                Exception? first = null;
                try { cleanup.ThrowIfFailed(); }
                catch (Exception failure) { first = failure; }
                await OriginalUiTaskSettlement.JoinAsync(first, [originalLoad, .. queries, originalDeparture], owner: host);
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAgenda_ErrorRetryAndPeriodButtonsRetainOriginalCommandTasks()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var calls = 0;
            var successful = new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m)));
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, args) =>
                ++calls == 1 ? Task.FromException<UnifiedAgendaDto>(new InvalidOperationException("Local agenda unavailable"))
                    : successful.GetAsync((DateOnly)args![0]!, (AgendaPeriod)args[1]!, (CancellationToken)args[2]!));
            var model = CreateViewModel(service);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                await model.LoadAsync(); Settle(window);
                Settle(window);
                var calendar = Assert.IsType<CalendarView>(view.FindControl<CalendarView>("SharedAgenda"));
                Assert.True(model.HasLoadError);
                Assert.Null(calendar.Snapshot);
                var retry = view.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Retry loading agenda");
                Assert.Same(model.TodayCommand, retry.Command);
                Assert.Null(retry.CommandParameter);
                retry.Command!.Execute(retry.CommandParameter);
                var actualRetry = Assert.IsAssignableFrom<Task>(model.TodayCommand.ExecutionTask);
                await actualRetry;
                Assert.False(model.HasLoadError);
                Assert.Equal(2, calls);
                var snapshot = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                Assert.Same(model.Items[0], snapshot.AgendaEntries[0].Payload);
                foreach (var command in new System.Windows.Input.ICommand[]
                         { model.SelectDayCommand, model.SelectWeekCommand, model.SelectMonthCommand,
                           model.PreviousCommand, model.TodayCommand, model.NextCommand })
                    Assert.Contains(view.GetVisualDescendants().OfType<Button>(), button =>
                        ReferenceEquals(button.Command, command) && button.CommandParameter is null);
                model.SelectDayCommand.Execute(null);
                var originalPeriodTask = Assert.IsAssignableFrom<Task>(model.SelectDayCommand.ExecutionTask);
                await originalPeriodTask;
                Assert.Equal(AgendaPeriod.Day, successful.LastPeriod);
                Assert.False(snapshot.IsScopeCurrent(snapshot.Scope));
                Assert.Equal(CalendarPresentationMode.Agenda, calendar.Snapshot!.Mode);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAgenda_ReentrantSnapshotReplacementCannotClearTheNewOwner()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var first = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))));
            var second = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m))));
            await second.LoadAsync();
            var view = new UnifiedAgendaView { DataContext = first };
            using var host = new AgendaHost(view, first, 900, 620);
            var window = host.Window;
            try
            {
                window.Show(); Settle(window);
                var calendar = Assert.IsType<CalendarView>(view.FindControl<CalendarView>("SharedAgenda"));
                var replaced = false;
                calendar.PropertyChanged += (_, change) =>
                {
                    if (!replaced && change.Property == CalendarView.SnapshotProperty && calendar.Snapshot is not null)
                    {
                        replaced = true;
                        host.Model.CurrentPage = AgendaHost.PlanFor(second);
                    }
                };
                await first.LoadAsync(); Settle(window);
                Settle(window);
                Assert.True(replaced);
                var currentView = host.Root.GetVisualDescendants().OfType<UnifiedAgendaView>().Single();
                var currentCalendar = currentView.FindControl<CalendarView>("SharedAgenda")!;
                var current = Assert.IsType<CalendarPresentationSnapshot>(currentCalendar.Snapshot);
                Assert.Same(second, currentView.DataContext);
                Assert.Same(Assert.Single(second.Items), Assert.Single(current.AgendaEntries).Payload);
                Assert.True(current.IsScopeCurrent(current.Scope));
                first.ClearForDeparture();
                Assert.Same(current, currentCalendar.Snapshot);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, "loading")]
    [InlineData(true, "loading")]
    [InlineData(false, "row")]
    [InlineData(true, "row")]
    [InlineData(false, "context")]
    [InlineData(true, "context")]
    [InlineData(false, "detach")]
    [InlineData(true, "detach")]
    public async Task SharedAgenda_RetainedButtonsRefuseOriginalRetirementBoundaries(bool shell, string boundary)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => ++calls == 1
                ? Task.FromResult(Result(Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)))
                : pending.Task);
            var loans = new RecordingLoanService();
            var model = CreateViewModel(service, loans);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 1100, 820, shell);
            var window = host.Window;
            Task? actualLoad = null;
            try
            {
                window.Show(); Settle(window);
                await model.LoadAsync(); Settle(window);
                var row = Assert.Single(model.Items);
                var request = ActionButton(view, "Review local agenda confirmation");
                var confirm = ActionButton(view, "Confirm local agenda record");
                var keep = ActionButton(view, "Keep agenda item pending");
                var originalRequest = Assert.IsAssignableFrom<PresentationCommandSlot>(request.Command);
                var originalConfirm = Assert.IsAssignableFrom<PresentationCommandSlot>(confirm.Command);
                var originalKeep = Assert.IsAssignableFrom<PresentationCommandSlot>(keep.Command);
                Assert.True(originalRequest.CanExecute(null));
                Assert.False(originalConfirm.CanExecute(row)); // Actual confirmation ancestor is hidden.
                Assert.False(originalKeep.CanExecute(null));
                originalRequest.Execute(null); Settle(window);
                Assert.True(row.IsConfirmationVisible);
                Assert.True(originalConfirm.CanExecute(row));
                Assert.True(confirm.IsEffectivelyEnabled); // Manual slot query cannot bypass a stale Button cache.
                Assert.True(originalKeep.CanExecute(null));
                ClickOriginalButton(window, keep); Settle(window);
                Assert.False(row.IsConfirmationVisible);
                Assert.False(originalConfirm.CanExecute(row));
                Assert.False(confirm.IsEffectivelyEnabled);
                originalRequest.Execute(null); Settle(window);
                Assert.True(row.IsConfirmationVisible);
                void RefuseOriginalButtons()
                {
                    Assert.False(originalRequest.CanExecute(null));
                    Assert.False(originalKeep.CanExecute(null));
                    Assert.False(originalConfirm.CanExecute(row));
                    originalKeep.Execute(null);
                    originalRequest.Execute(null);
                    originalConfirm.Execute(row);
                    Assert.True(row.IsConfirmationVisible); // Stale local presentation commands also refused.
                    Assert.Equal(0, loans.RecordCount);
                    Assert.Null(row.ConfirmCommand.ExecutionTask); // No new original asynchronous invocation.
                }
                if (boundary == "loading")
                {
                    var observed = false;
                    Task? refusedOriginal = null;
                    void Before(object? _, System.ComponentModel.PropertyChangingEventArgs e)
                    {
                        if (e.PropertyName != nameof(UnifiedAgendaViewModel.IsLoading)) return;
                        observed = true;
                        RefuseOriginalButtons(); // Before Changed has closed the visual frame.
                        row.ConfirmCommand.Execute(row); // Original command's own first-effect check, too.
                        refusedOriginal = Assert.IsAssignableFrom<Task>(row.ConfirmCommand.ExecutionTask);
                        Assert.Equal(0, loans.RecordCount);
                    }
                    model.PropertyChanging += Before;
                    try { actualLoad = model.LoadAsync(); }
                    finally { model.PropertyChanging -= Before; }
                    Assert.True(observed);
                    await Assert.IsAssignableFrom<Task>(refusedOriginal);
                    Assert.False(actualLoad.IsCompleted);
                    pending.SetResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m)));
                    await actualLoad; Settle(window);
                }
                else if (boundary == "row")
                {
                    var replacement = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))));
                    await replacement.LoadAsync();
                    var observed = false;
                    model.Items.CollectionChanged += (_, _) => { observed = true; RefuseOriginalButtons(); };
                    model.Items[0] = Assert.Single(replacement.Items);
                    Assert.True(observed);
                }
                else if (boundary == "context")
                {
                    view.DataContext = CreateViewModel(new StubAgendaService(Result()));
                    RefuseOriginalButtons();
                }
                else
                {
                    window.Content = null;
                    RefuseOriginalButtons();
                }
                Assert.Equal(0, loans.RecordCount);
            }
            finally
            {
                pending.TrySetResult(Result());
                if (actualLoad is not null) await actualLoad;
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedAgenda_GenuineParentChangeRefusesRetainedButtonsBeforeSourceNotifications(bool shell)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var loans = new RecordingLoanService();
            var model = CreateViewModel(new StubAgendaService(Result(
                Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m))), loans);
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 1100, 820, shell);
            try
            {
                host.Window.Show(); Settle(host.Window);
                await model.LoadAsync(); Settle(host.Window);
                var row = Assert.Single(model.Items);
                ActionButton(view, "Review local agenda confirmation").Command!.Execute(null); Settle(host.Window);
                var confirm = ActionButton(view, "Confirm local agenda record").Command!;
                Assert.True(confirm.CanExecute(row));
                var observed = false;
                void Before(object? _, System.ComponentModel.PropertyChangingEventArgs e)
                {
                    if (e.PropertyName != (shell ? nameof(DashboardViewModel.ActiveTab) : nameof(MainViewModel.CurrentPage))) return;
                    observed = true;
                    Assert.False(confirm.CanExecute(row));
                    confirm.Execute(row);
                    Assert.Equal(0, loans.RecordCount);
                }
                if (host.Dashboard is { } dashboard)
                {
                    dashboard.PropertyChanging += Before;
                    try { dashboard.ActiveTab = new MoreViewModel(_ => { }); }
                    finally { dashboard.PropertyChanging -= Before; }
                }
                else
                {
                    host.Model.PropertyChanging += Before;
                    try { host.Model.CurrentPage = new MoreViewModel(_ => { }); }
                    finally { host.Model.PropertyChanging -= Before; }
                }
                Assert.True(observed);
                Assert.Equal(0, loans.RecordCount);
            }
            finally { host.Window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAgenda_CleanVirtualizedRowGraphIsCollectableWhileQueryRemainsCurrent()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(UnifiedAgendaViewModelTests));
        await session.Dispatch<bool>(async () =>
        {
            var model = CreateViewModel(new StubAgendaService(Result(Enumerable.Range(0, 512)
                .Select(_ => Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m)).ToArray())));
            var view = new UnifiedAgendaView { DataContext = model };
            using var host = new AgendaHost(view, model, 900, 620);
            try
            {
                host.Window.Show(); Settle(host.Window);
                await model.LoadAsync(); Settle(host.Window);
                var calendar = view.FindControl<CalendarView>("SharedAgenda")!;
                var snapshot = Assert.IsType<CalendarPresentationSnapshot>(calendar.Snapshot);
                var originalRowGraph = CaptureOriginalRowGraph(view);
                var list = Assert.Single(calendar.GetVisualDescendants().OfType<ListBox>());
                list.ScrollIntoView(511); Settle(host.Window);
                list.ScrollIntoView(0); Settle(host.Window);
                list.ScrollIntoView(511); Settle(host.Window);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                Assert.False(originalRowGraph.TryGetTarget(out _)); // Same query no longer roots clean retired UI graphs.
                Assert.Same(snapshot, calendar.Snapshot);
                Assert.True(snapshot.IsScopeCurrent(snapshot.Scope));
                Assert.Equal(512, model.Items.Count);
            }
            finally { host.Window.Close(); }
            return true;
        }, CancellationToken.None);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference<SensitiveTextBlock> CaptureOriginalRowGraph(Control view)
        => new(view.GetVisualDescendants().OfType<SensitiveTextBlock>().First());

    private static void ClickOriginalButton(Window window, Button button)
    {
        Assert.True(button.IsEffectivelyVisible);
        Assert.True(button.IsEffectivelyEnabled);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
        Assert.True(point.HasValue);
        window.MouseDown(point.Value, global::Avalonia.Input.MouseButton.Left);
        window.MouseUp(point.Value, global::Avalonia.Input.MouseButton.Left);
    }

    [Fact]
    public async Task PortableBrowseState_LoadingOwnsTheSamePendingOriginalQueryAndRetiresOldRows()
    {
        var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        UnifiedAgendaViewModel? model = null;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            Assert.Equal(CalendarBrowsePhase.Loading, model!.CalendarPhase);
            return ++calls == 1 ? Task.FromResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))) : pending.Task;
        });
        model = CreateViewModel(service);
        await model.LoadAsync();
        var publication = model.CalendarPublication!;
        var retiredBeforeChanging = false;
        model.PropertyChanging += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
                retiredBeforeChanging |= !model.IsCalendarPublicationCurrent(publication);
        };
        var originalLoad = model.LoadAsync();
        try
        {
            Assert.True(retiredBeforeChanging);
            Assert.False(originalLoad.IsCompleted);
            Assert.Equal(CalendarBrowsePhase.Loading, model.CalendarPhase);
            Assert.Null(model.CalendarPublication);
            pending.SetResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m)));
            await originalLoad;
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.False(model.IsCalendarPublicationCurrent(publication));
            Assert.Equal(2, calls);
        }
        finally { pending.TrySetResult(Result()); await originalLoad; }
    }

    [Fact]
    public async Task PortableBrowseState_ReentrantStaleOuterStillInvokesAndAwaitsItsOriginalQuery()
    {
        var firstQuery = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondQuery = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<Task<UnifiedAgendaDto>>();
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) =>
        {
            var original = received.Count == 0 ? firstQuery.Task : secondQuery.Task;
            received.Add(original);
            return original;
        });
        var model = CreateViewModel(service);
        Task? nestedLoad = null;
        var entered = false;
        model.PropertyChanging += (_, e) =>
        {
            if (!entered && e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading))
            {
                entered = true;
                nestedLoad = model.LoadAsync(); // Original nested query is first; stale outer query must still be second.
            }
        };
        var outerLoad = model.LoadAsync();
        try
        {
            Assert.Equal(new[] { firstQuery.Task, secondQuery.Task }, received);
            Assert.False(outerLoad.IsCompleted);
            Assert.False(Assert.IsAssignableFrom<Task>(nestedLoad).IsCompleted);
            secondQuery.SetResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m)));
            await outerLoad;
            Assert.True(model.IsLoading);
            Assert.Null(model.CalendarPublication);
            firstQuery.SetResult(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m)));
            await nestedLoad!;
            Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
            Assert.Equal("+₹200.00", Assert.Single(model.Items).AmountText);
        }
        finally
        {
            firstQuery.TrySetResult(Result());
            secondQuery.TrySetResult(Result());
            try { await outerLoad; }
            finally { if (nestedLoad is not null) await nestedLoad; }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortableBrowseState_RetainsOriginalErrorOrCancellationCarrier(bool cancel)
    {
        var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => pending.Task);
        var model = CreateViewModel(service);
        using var cancellation = new CancellationTokenSource();
        var originalLoad = model.LoadAsync(cancellation.Token);
        Exception original = cancel ? new OperationCanceledException(cancellation.Token) : new InvalidOperationException("Original query failure");
        if (cancel) cancellation.Cancel();
        pending.SetException(original);
        await originalLoad;
        Assert.Same(original, model.CalendarOriginalFailure);
        Assert.Equal(cancel ? CalendarBrowsePhase.Cancelled : CalendarBrowsePhase.Error, model.CalendarPhase);
        Assert.Null(model.CalendarPublication);
        Assert.False(model.IsLoading);
        Assert.Equal(!cancel, model.HasLoadError);
        if (!cancel) Assert.Equal(original.Message, model.LoadErrorText);
    }

    [Fact]
    public async Task PortableBrowseState_ExternalRowReplacementAndDepartureRetireActualSnapshot()
    {
        var model = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))));
        await model.LoadAsync();
        var original = model.CalendarPublication!;
        var another = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m))));
        await another.LoadAsync();
        var observed = false;
        model.Items.CollectionChanged += (_, _) => observed |= !model.IsCalendarPublicationCurrent(original);
        model.Items[0] = Assert.Single(another.Items);
        Assert.True(observed);
        Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
        Assert.Null(model.CalendarPublication);
        await model.LoadAsync();
        var current = model.CalendarPublication!;
        model.ClearForDeparture();
        Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
        Assert.False(model.IsCalendarPublicationCurrent(current));
        await model.LoadAsync();
        Assert.Equal(CalendarBrowsePhase.Ready, model.CalendarPhase);
        Assert.NotSame(current, model.CalendarPublication);
    }

    [Fact]
    public async Task PortableBrowseState_FinalCallbackRowReplacementCannotPublishAnAssembledResult()
    {
        var model = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 100m))));
        var another = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m))));
        await another.LoadAsync();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnifiedAgendaViewModel.IsLoading) && !model.IsLoading)
                model.Items[0] = Assert.Single(another.Items);
        };
        await model.LoadAsync();
        Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
        Assert.Null(model.CalendarPublication);
        Assert.Same(another.Items[0], model.Items[0]);
    }

    [Fact]
    public async Task PortableBrowseState_SetupFailureStillInvokesAndJoinsTheOriginalQuery()
    {
        var pending = new TaskCompletionSource<UnifiedAgendaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => { calls++; return pending.Task; });
        var model = CreateViewModel(service);
        model.SelectedPeriod = (AgendaPeriod)99; // Actual public request factory refuses before any shared attempt exists.
        var originalLoad = model.LoadAsync();
        try
        {
            Assert.Equal(1, calls);
            Assert.False(originalLoad.IsCompleted);
            pending.SetResult(Result());
            await originalLoad;
            Assert.True(pending.Task.IsCompletedSuccessfully);
            Assert.True(model.HasLoadError);
            Assert.Contains("period", model.LoadErrorText);
            Assert.Null(model.CalendarPublication);
            Assert.Null(model.CalendarOriginalFailure); // No invented shared receipt for an attempt that never existed.
        }
        finally { pending.TrySetResult(Result()); await originalLoad; }
    }

    [Fact]
    public async Task PortableBrowseState_ResultNormalizationFailureFollowsActualOriginalQuerySettlement()
    {
        var originalQuery = Task.FromResult(Result(Enumerable.Range(0, 513)
            .Select(_ => Item(AgendaAction.None, AgendaItemKind.Income, 100m)).ToArray()));
        var calls = 0;
        var service = RecordingServiceProxy.Create<IUnifiedAgendaService>((_, _) => { calls++; return originalQuery; });
        var model = CreateViewModel(service);
        await model.LoadAsync();
        Assert.True(originalQuery.IsCompletedSuccessfully);
        Assert.Equal(1, calls);
        Assert.Equal(CalendarBrowsePhase.Error, model.CalendarPhase);
        Assert.IsType<ArgumentException>(model.CalendarOriginalFailure);
        Assert.True(model.HasLoadError);
        Assert.Empty(model.Items);
        Assert.Null(model.CalendarPublication);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortableBrowseState_ExactWholeRowsRefuseBeforeCollectionChanged(bool replace)
    {
        var loans = new RecordingLoanService();
        var model = CreateViewModel(new StubAgendaService(Result(
            Item(AgendaAction.RecordLoanPayment, AgendaItemKind.LoanEmi, 8_000m),
            Item(AgendaAction.None, AgendaItemKind.Income, 100m))), loans);
        var another = CreateViewModel(new StubAgendaService(Result(Item(AgendaAction.None, AgendaItemKind.Income, 200m))));
        await model.LoadAsync();
        await another.LoadAsync();
        var originalRow = model.Items[0];
        Assert.False(originalRow.ConfirmCommand.CanExecute(originalRow));
        originalRow.RequestConfirmationCommand.Execute(null);
        Assert.True(originalRow.IsConfirmationVisible);
        Assert.True(originalRow.ConfirmCommand.CanExecute(originalRow));
        Task? actualRefusedTask = null;
        var observed = false;
        ((System.ComponentModel.INotifyPropertyChanged)model.Items).PropertyChanged += (_, _) =>
        {
            if (observed) return;
            observed = true; // ObservableCollection publishes Count/Item[] before CollectionChanged retirement.
            Assert.Null(model.CalendarPublication);
            Assert.False(originalRow.ConfirmCommand.CanExecute(originalRow));
            actualRefusedTask = originalRow.ConfirmCommand.ExecuteAsync(originalRow);
            Assert.Equal(0, loans.RecordCount);
        };
        if (replace) model.Items[1] = another.Items[0];
        else model.Items.Add(another.Items[0]);
        Assert.True(observed);
        await Assert.IsAssignableFrom<Task>(actualRefusedTask);
        Assert.Equal(0, loans.RecordCount);
        Assert.Equal(CalendarBrowsePhase.Closed, model.CalendarPhase);
    }

    private static Button ActionButton(Control view, string name)
        => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    // Real Main / Dashboard product publishers own the parent; no test-created ForHost grant.
    private sealed class AgendaHost : IDisposable
    {
        private readonly ServiceProvider _services;
        public MainView Root { get; }
        public MainViewModel Model { get; }
        public DashboardViewModel? Dashboard { get; }
        public Window Window { get; }

        public AgendaHost(UnifiedAgendaView view, UnifiedAgendaViewModel agenda, double width, double height, bool shell = false)
            : this(AttachOriginalAgenda(view, PlanFor(agenda)), width, height, shell) { }

        private AgendaHost(PlanView original, double width, double height, bool shell)
            : this(original, (PlanViewModel)original.DataContext!, width, height, shell) { }

        public AgendaHost(PlanView view, PlanViewModel plan, double width, double height, bool shell = false)
        {
            var navigation = RecordingServiceProxy.Create<INavigationService>((method, _) => method.Name switch
            {
                "add_CurrentViewChanged" or "remove_CurrentViewChanged"
                    or "add_BackRequestAvailabilityChanged" or "remove_BackRequestAvailabilityChanged" => null,
                "get_CanGoBack" or "get_CanHandleBackRequest" => false,
                _ => throw new InvalidOperationException($"Unexpected navigation: {method.Name}"),
            });
            Model = new MainViewModel(navigation);
            var lifecycle = RecordingServiceProxy.Create<IAppLifecycleCoordinator>((method, _) => method.Name switch
            {
                "OnUserActivity" => false,
                _ => throw new InvalidOperationException($"Unexpected lifecycle: {method.Name}"),
            });
            _services = new ServiceCollection().AddSingleton(navigation).AddSingleton(lifecycle)
                .AddSingleton<IHostTopLevelAccessor>(new HostTopLevelAccessor())
                .AddSingleton<INativeAccessRationaleState>(Model.NativeAccessRationale).BuildServiceProvider();
            if (shell)
            {
                var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
                    throw new InvalidOperationException($"Unexpected preferences: {method.Name}"));
                Dashboard = new DashboardViewModel(_services, preferences) { ActiveTab = plan };
            }
            Model.CurrentPage = Dashboard ?? (ViewModelBase)plan;
            Root = new MainView(_services);
            Root.DataTemplates.Add(new FuncDataTemplate<ViewModelBase>((source, _) =>
            {
                if (ReferenceEquals(source, plan)) return view;
                if (source is DashboardViewModel)
                {
                    var actual = new DashboardView();
                    var activeContent = actual.FindControl<ContentControl>("DashboardActiveContent")!;
                    activeContent.ContentTemplate =
                        new FuncDataTemplate<ViewModelBase>((feature, _) => ReferenceEquals(feature, plan) ? view : new ViewLocator().Build(feature));
                    return actual;
                }
                return new ViewLocator().Build(source);
            }));
            Root.SetOwnedDataContext(Model);
            Window = new Window { Width = width, Height = height, Content = Root };
        }

        public static PlanViewModel PlanFor(UnifiedAgendaViewModel agenda) => new(null!, null!, null!, null!, agenda: agenda);
        private static PlanView AttachOriginalAgenda(UnifiedAgendaView original, PlanViewModel plan)
        {
            var view = new PlanView { DataContext = plan };
            view.FindControl<TabItem>("AgendaTab")!.Content = original;
            return view;
        }

        public void Dispose()
        {
            var cleanup = new PresentationCleanup();
            cleanup.Attempt(Window.Close);
            cleanup.Attempt(Root.Retire);
            cleanup.Attempt(Model.Retire);
            cleanup.Attempt(_services.Dispose);
            cleanup.ThrowIfFailed();
        }
    }

    private static UnifiedAgendaViewModel CreateViewModel(
        IUnifiedAgendaService agenda,
        RecordingLoanService? loans = null,
        ILocalNotificationCoordinator? notifications = null)
        => new(
            agenda,
            loans ?? new RecordingLoanService(),
            new StubSubscriptionService(),
            new StubContributionService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 8, 2, 9, 0, 0, TimeSpan.Zero)),
            notifications: notifications);

    private static UnifiedAgendaDto Result(params UnifiedAgendaItemDto[] items)
        => new(
            Today,
            AgendaPeriod.Week,
            new DateOnly(2026, 7, 27),
            Today,
            items,
            items.Count(item => item.IsOverdue),
            false);

    private static UnifiedAgendaItemDto Item(
        AgendaAction action,
        AgendaItemKind kind,
        decimal amount,
        bool overdue = false)
    {
        var id = Guid.NewGuid();
        var occurrenceDate = overdue ? Today.AddDays(-1) : Today;
        var direction = kind == AgendaItemKind.Income
            ? AgendaAmountDirection.Inflow
            : AgendaAmountDirection.Outflow;
        return new UnifiedAgendaItemDto(
            $"{kind}:{id:N}:{occurrenceDate:yyyyMMdd}",
            kind,
            id,
            kind.ToString(),
            occurrenceDate,
            amount,
            Currency.INR,
            direction,
            overdue,
            action,
            action != AgendaAction.None,
            "Local plan");
    }

    private sealed class StubAgendaService(UnifiedAgendaDto result) : IUnifiedAgendaService
    {
        public DateOnly LastAnchorDate { get; private set; }
        public AgendaPeriod LastPeriod { get; private set; }

        public Task<UnifiedAgendaDto> GetAsync(DateOnly anchorDate, AgendaPeriod period, CancellationToken ct = default)
        {
            LastAnchorDate = anchorDate;
            LastPeriod = period;
            return Task.FromResult(result with
            {
                Period = period,
                PeriodStart = AgendaDateRange(period, anchorDate).StartDate,
                PeriodEnd = AgendaDateRange(period, anchorDate).EndDate,
            });
        }

        private static AgendaDateRangeDto AgendaDateRange(AgendaPeriod period, DateOnly anchor)
            => Kanakkupilla.Application.Services.AgendaDateRangeCalculator.GetRange(anchor, period);
    }

    private sealed class RecordingLoanService : ILoanEmiServicingService
    {
        public int RecordCount { get; private set; }
        public Guid LastLoanId { get; private set; }
        public DateOnly LastOccurrenceDate { get; private set; }
        public Task<Guid>? PendingResult { get; set; }

        public Task<Guid> RecordScheduledPaymentAsync(Guid loanEmiId, DateOnly occurrenceDate, CancellationToken ct = default)
        {
            RecordCount++;
            LastLoanId = loanEmiId;
            LastOccurrenceDate = occurrenceDate;
            return PendingResult ?? Task.FromResult(Guid.NewGuid());
        }

        public Task<IReadOnlyList<LoanEmiServicingEventDto>> GetHistoryAsync(Guid? loanEmiId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LoanAmortizationDto?> GetAmortizationAsync(Guid loanEmiId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> RecordPrepaymentAsync(Guid loanEmiId, LoanPrepaymentDto prepayment, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> ChangeRateAsync(Guid loanEmiId, LoanRateChangeDto rateChange, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> CloseExternallyAsync(Guid loanEmiId, LoanExternalClosureDto closure, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> ReopenExternalClosureAsync(Guid loanEmiId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class StubSubscriptionService : ISubscriptionRenewalService
    {
        public Task<IReadOnlyList<SubscriptionRenewalDto>> GetHistoryAsync(Guid? subscriptionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> RecordAsync(Guid subscriptionId, DateOnly occurrenceDate, CancellationToken ct = default) => Task.FromResult(Guid.NewGuid());
    }

    private sealed class StubContributionService : IRecurringContributionService
    {
        public Task<IReadOnlyList<RecurringContributionDto>> GetHistoryAsync(Guid? scheduleId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> RecordInvestmentAsync(Guid recurringInvestmentId, DateOnly occurrenceDate, CancellationToken ct = default) => Task.FromResult(Guid.NewGuid());
        public Task<Guid> RecordSavingAsync(Guid recurringSavingId, DateOnly occurrenceDate, CancellationToken ct = default) => Task.FromResult(Guid.NewGuid());
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingNotificationCoordinator : ILocalNotificationCoordinator
    {
        public int RefreshCount { get; private set; }
        public Func<Task<LocalNotificationRefreshResult>>? RefreshHandler { get; set; }

        public Task<LocalNotificationRefreshResult> RefreshAsync(CancellationToken ct = default)
        {
            RefreshCount++;
            return RefreshHandler is not null
                ? RefreshHandler()
                : Task.FromResult(new LocalNotificationRefreshResult(default, true, 0));
        }

        public Task<LocalNotificationRefreshResult> EnableAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task DisableAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
