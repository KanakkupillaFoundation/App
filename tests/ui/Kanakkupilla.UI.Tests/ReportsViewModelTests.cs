using Kanakkupilla.UI.Services;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class ReportsViewModelTests
{
    [Fact]
    public async Task LoadAsync_DoesNotPresentPlannedAmountsAsRecordedActuals()
    {
        var viewModel = CreateViewModel(new MonthlyReportDto(
            2026,
            7,
            Currency.INR,
            0m,
            0m,
            0m,
            null,
            [],
            0));

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(CurrencyFormatter.Format(0m, Currency.INR), viewModel.IncomeText);
        Assert.Equal(CurrencyFormatter.Format(90_000m, Currency.INR), viewModel.PlannedIncomeText);
        Assert.Equal(CurrencyFormatter.Format(30_000m, Currency.INR), viewModel.CommittedExpenseText);
        Assert.Contains("No recorded expense", Assert.Single(viewModel.CategoryBreakdown));
    }

    [Fact]
    public async Task LoadAsync_SurfacesTransactionsExcludedForMissingRates()
    {
        var viewModel = CreateViewModel(new MonthlyReportDto(
            2026,
            7,
            Currency.INR,
            0m,
            0m,
            0m,
            null,
            [],
            1,
            false,
            [Currency.EUR],
            1));

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.IsReportWarningVisible);
        Assert.Contains("EUR", viewModel.ReportCompletenessStatus);
        Assert.Contains("excluded", viewModel.ReportCompletenessStatus, StringComparison.OrdinalIgnoreCase);
    }


    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Scalar_publication_rechecks_before_commit_and_after_changed(bool changed, bool newerRefresh)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var seen = string.Empty;
            var callbacks = 0;
            Task? nested = null;
            var armed = true;
            h.ObserveScalar(changed, nameof(ReportsViewModel.PeriodText), () =>
            {
                if (!armed) return;
                armed = false;
                callbacks++;
                seen = h.Model.IncomeText;
                if (newerRefresh) { h.Use(3); nested = h.Track(h.Model.RefreshCommand.ExecuteAsync(null)); }
                else nested = h.Track(h.Model.OnNavigatedFromAsync());
            });
            h.Clock.AdvanceMonth();
            h.Use(2);
            var original = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            await original;
            Assert.NotNull(nested);
            await nested!;
            Assert.Equal(1, callbacks);
            Assert.Equal(CurrencyFormatter.Format(changed ? 102m : 101m, Currency.INR), seen);
            if (newerRefresh) AssertReport(h, 3); else AssertEmpty(h);
            Assert.Equal(newerRefresh ? 3 : 2, h.ReportCalls.Count);
            Assert.Equal(newerRefresh ? 3 : 2, h.DashboardCalls.Count);
        });
    }

    [Theory]
    [InlineData("changing", false)]
    [InlineData("changing", true)]
    [InlineData("changed", false)]
    [InlineData("changed", true)]
    [InlineData("reset", false)]
    [InlineData("reset", true)]
    public async Task Category_handover_and_retired_reset_never_clear_a_new_root(string boundary, bool newerVisit)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var old = h.Model.CategoryBreakdown;
            Assert.True(((ICollection<string>)old).IsReadOnly);
            Assert.Throws<NotSupportedException>(() => ((ICollection<string>)old).Add("Not a public mutation port"));
            Assert.Equal(2, old.Count);
            var callbacks = 0;
            var oldActions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
            var exposedCounts = new List<int>();
            Task? nested = null;
            var armed = true;
            void Reenter()
            {
                if (!armed) return;
                armed = false;
                callbacks++;
                if (newerVisit) { h.Use(3); nested = h.Track(h.Model.OnNavigatedToAsync()); }
                else nested = h.Track(h.Model.OnNavigatedFromAsync());
            }
            h.ObserveCollection(old, e =>
            {
                oldActions.Add(e.Action);
                if (boundary == "reset" && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                    Reenter();
            });
            h.ObserveScalar(false, nameof(ReportsViewModel.CategoryBreakdown), () =>
            { if (boundary == "changing") Reenter(); });
            h.ObserveScalar(true, nameof(ReportsViewModel.CategoryBreakdown), () =>
            {
                exposedCounts.Add(h.Model.CategoryBreakdown.Count);
                if (boundary == "changed") Reenter();
            });
            h.Use(2);
            var original = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            await original;
            Assert.NotNull(nested);
            await nested!;
            Assert.Equal(1, callbacks);
            Assert.Empty(old);
            Assert.Equal(new[] { System.Collections.Specialized.NotifyCollectionChangedAction.Reset }, oldActions);
            Assert.All(exposedCounts, count => Assert.True(count is 0 or 2));
            if (newerVisit) AssertReport(h, 3); else AssertEmpty(h);
            Assert.Equal(newerVisit ? 3 : 2, h.ReportCalls.Count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Departure_installs_empty_backing_before_callbacks_and_cannot_clear_new_visit(bool reset)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var old = h.Model.CategoryBreakdown;
            var callbacks = 0;
            bool? safeBeforeEntry = null;
            Task? nested = null;
            var armed = true;
            void Reenter()
            {
                if (!armed) return;
                armed = false;
                callbacks++;
                safeBeforeEntry = Empty(h);
                h.Use(3);
                nested = h.Track(h.Model.OnNavigatedToAsync());
            }
            if (reset) h.ObserveCollection(old, e =>
            { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) Reenter(); });
            else h.ObserveScalar(true, nameof(ReportsViewModel.PeriodText), Reenter);
            var originalDeparture = h.Track(h.Model.OnNavigatedFromAsync());
            await originalDeparture;
            Assert.NotNull(nested);
            await nested!;
            Assert.Equal(1, callbacks);
            Assert.True(safeBeforeEntry);
            Assert.Empty(old);
            AssertReport(h, 3);
            Assert.Equal(1, h.Rates.HandlerCount);
        });
    }

    [Theory]
    [InlineData("changing")]
    [InlineData("changed")]
    [InlineData("reset")]
    public async Task Borrowed_callback_failure_keeps_exact_first_and_safe_backing(string boundary)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var old = h.Model.CategoryBreakdown;
            var first = new IOException("Original Reports callback failure");
            var callbacks = 0;
            var armed = true;
            void Fail()
            {
                if (!armed) return;
                armed = false;
                callbacks++;
                throw first;
            }
            if (boundary == "reset") h.ObserveCollection(old, e =>
            { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) Fail(); });
            else h.ObserveScalar(boundary == "changed", nameof(ReportsViewModel.PeriodText), Fail);
            h.Clock.AdvanceMonth();
            h.Use(2);
            var original = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            var actual = await Assert.ThrowsAsync<IOException>(async () => await original);
            Assert.Same(first, actual);
            h.VerifiedFailures.Add(original);
            Assert.Equal(1, callbacks);
            AssertEmpty(h);
            Assert.Empty(old);
            Assert.Equal(0, h.Rates.HandlerCount);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Held_original_reads_do_not_publish_after_departure_or_new_load(bool holdDashboard, bool newerVisit)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            h.Use(2);
            var report = Report(2);
            var dashboard = Dashboard(2);
            var heldReport = new TaskCompletionSource<MonthlyReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var heldDashboard = new TaskCompletionSource<DashboardSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (holdDashboard) h.HoldDashboard(heldDashboard, dashboard);
            else h.HoldReport(heldReport, report);
            var original = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            Assert.False(original.IsCompleted);
            if (holdDashboard) Assert.Same(heldDashboard.Task, h.DashboardCalls[^1].Original);
            else Assert.Same(heldReport.Task, h.ReportCalls[^1].Original);
            Task replacement;
            if (newerVisit) { h.Use(3); replacement = h.Track(h.Model.OnNavigatedToAsync()); }
            else replacement = h.Track(h.Model.OnNavigatedFromAsync());
            // Departure now owns/join the held Main; release that original before joining it.
            if (holdDashboard) heldDashboard.SetResult(dashboard); else heldReport.SetResult(report);
            await original;
            await replacement;
            if (newerVisit) AssertReport(h, 3); else AssertEmpty(h);
            Assert.Equal(newerVisit ? 3 : 2, h.ReportCalls.Count);
            Assert.Equal(holdDashboard ? (newerVisit ? 3 : 2) : (newerVisit ? 2 : 1), h.DashboardCalls.Count);
        });
    }

    [Fact]
    public async Task Current_export_status_survives_financial_preparation_from_current_entry()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            h.Use(2);
            var held = new TaskCompletionSource<MonthlyReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            h.HoldReport(held, Report(2));
            var originalLoad = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            Assert.Same(held.Task, h.ReportCalls[^1].Original);
            var originalExport = h.Track(h.Model.ExportCsvCommand.ExecuteAsync(null));
            await originalExport;
            var status = h.Model.ExportStatus;
            Assert.Equal("Export canceled. No file was created.", status);
            Assert.Same(h.FileTasks.Single(), h.FilesOriginal);
            held.SetResult(Report(2));
            await originalLoad;
            AssertReport(h, 2);
            Assert.Equal(status, h.Model.ExportStatus);
            Assert.Equal(1, h.FileTasks.Count);
            Assert.Equal(0, h.ExportCalls);
        });
    }

    [Fact]
    public async Task Old_cancellation_receiver_cannot_replace_new_visit_token_or_root()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var oldToken = h.ReportCalls[^1].Token;
            var callbacks = 0;
            bool? sawSafe = null;
            Task? nested = null;
            using var registration = oldToken.Register(() =>
            {
                callbacks++;
                sawSafe = Empty(h);
                h.Use(3);
                nested = h.Track(h.Model.OnNavigatedToAsync());
            });
            var originalDeparture = h.Track(h.Model.OnNavigatedFromAsync());
            await originalDeparture;
            Assert.NotNull(nested);
            await nested!;
            Assert.Equal(1, callbacks);
            Assert.True(sawSafe);
            Assert.True(oldToken.IsCancellationRequested);
            var currentToken = h.ReportCalls[^1].Token;
            Assert.NotEqual(oldToken, currentToken);
            Assert.False(currentToken.IsCancellationRequested);
            AssertReport(h, 3);
            Assert.Equal(1, h.Rates.HandlerCount);
        });
    }

    [Fact]
    public async Task Old_remove_accessor_cannot_erase_new_binding_subscription()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var callbacks = 0;
            bool? sawSafe = null;
            Task? nested = null;
            h.Rates.RemoveCallback = () =>
            {
                h.Rates.RemoveCallback = null;
                callbacks++;
                sawSafe = Empty(h);
                h.Use(3);
                nested = h.Track(h.Model.OnNavigatedToAsync());
            };
            var originalDeparture = h.Track(h.Model.OnNavigatedFromAsync());
            await originalDeparture;
            Assert.NotNull(nested);
            await nested!;
            Assert.Equal(1, callbacks);
            Assert.True(sawSafe);
            AssertReport(h, 3);
            Assert.Equal(1, h.Rates.HandlerCount);
            var currentToken = h.ReportCalls[^1].Token;
            Assert.False(currentToken.IsCancellationRequested);
            var currentDeparture = h.Track(h.Model.OnNavigatedFromAsync());
            await currentDeparture;
            Assert.Equal(0, h.Rates.HandlerCount);
            Assert.True(currentToken.IsCancellationRequested);
            AssertEmpty(h);
        });
    }

    [Fact]
    public async Task Export_notifier_first_survives_final_file_cleanup_after_original_stream_disposal()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var first = new IOException("Original success notification failure");
            var later = new IOException("Original selected file disposal failure");
            var file = new ReportsFile(later);
            h.SelectedFile = file;
            var heldExport = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            h.HoldExport(heldExport);
            var callbacks = 0;
            bool? originalStreamReturned = null;
            var armed = true;
            h.ObserveScalar(true, nameof(ReportsViewModel.ExportStatus), () =>
            {
                if (!armed || !h.Model.ExportStatus.StartsWith("Export saved as ", StringComparison.Ordinal)) return;
                armed = false;
                callbacks++;
                originalStreamReturned = file.Stream.DisposeCount == 1 && file.Stream.DisposeReturnReceived;
                throw first;
            });
            var original = h.Track(h.Model.ExportCsvCommand.ExecuteAsync(null));
            Assert.False(original.IsCompleted);
            Assert.Same(heldExport.Task, Assert.Single(h.ExportTasks));
            Assert.Same(file.Stream, Assert.Single(h.ExportedStreams));
            Assert.Same(file.OpenTask, Assert.Single(file.OpenTasks));
            Assert.Equal(0, file.Stream.DisposeCount);
            heldExport.SetResult(true);
            var actual = await Assert.ThrowsAsync<AggregateException>(async () => await original);
            Assert.Equal(2, actual.InnerExceptions.Count);
            Assert.Same(first, actual.InnerExceptions[0]);
            Assert.Same(later, actual.InnerExceptions[1]);
            h.VerifiedFailures.Add(original);
            Assert.Equal(1, callbacks);
            Assert.True(originalStreamReturned);
            Assert.Equal(1, file.Stream.DisposeCount);
            Assert.Equal(1, file.DisposeCount);
            Assert.Equal(0, file.DeleteCount);
            Assert.Equal(1, h.ExportCalls);
            AssertEmpty(h);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handled_report_and_dashboard_faults_keep_raw_receipts_without_sensitive_copy(bool dashboard)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var failure = new PrivateReportsFailure("/private/profile/report.db; token=synthetic-private");
            Task child;
            if (dashboard)
            {
                var actual = Task.FromException<DashboardSummaryDto>(failure);
                h.QueueDashboard(actual); child = actual;
            }
            else
            {
                var actual = Task.FromException<MonthlyReportDto>(failure);
                h.QueueReport(actual); child = actual;
            }
            var original = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            await original;
            var receipt = LastOperation(h, "load");
            Assert.Same(failure, receipt.Keeper.FirstFailure);
            Assert.Same(child, dashboard ? receipt.DashboardTask : receipt.ReportTask);
            Assert.Equal(new Exception[] { failure }, receipt.OrderedFailures);
            Assert.NotNull(receipt.Main);
            await receipt.Main!;
            Assert.True(receipt.Main!.IsCompletedSuccessfully);
            Assert.Same(receipt.Main, receipt.BodyTask);
            Assert.Equal("Reports could not be loaded. Try Refresh.", h.Model.ReportCompletenessStatus);
            Assert.Equal(CurrencyFormatter.Format(101m, Currency.INR), h.Model.IncomeText);
            Assert.Equal(0, failure.MessageReads);
            Assert.Equal(0, failure.ToStringReads);
            h.VerifiedFailures.Add(child);
        });
    }

    [Theory]
    [InlineData("picker")]
    [InlineData("open")]
    [InlineData("export")]
    public async Task Handled_export_faults_keep_normal_AppWork_Main_and_original_children(string phase)
    {
        var logger = new ReportsWorkLogger();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(logger);
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var failure = new PrivateReportsFailure("/private/export/report.csv; secret=synthetic-private");
            var file = new PrivacyReportsFile();
            h.SelectedFile = file;
            Task child;
            if (phase == "picker")
            {
                var actual = Task.FromException<IUserFile?>(failure);
                h.QueuePicker(actual); child = actual;
            }
            else if (phase == "open")
            {
                file.OpenFailure = failure;
                child = file.OriginalOpen = Task.FromException<Stream>(failure);
            }
            else
            {
                child = Task.FromException(failure);
                h.SetExport(child);
            }
            var original = h.Track(h.Model.ExportCsvCommand.ExecuteAsync(null));
            await original;
            var receipt = LastOperation(h, "export");
            Assert.Same(failure, receipt.Keeper.FirstFailure);
            Assert.Same(child, phase == "picker" ? receipt.PickerTask : phase == "open" ? receipt.OpenTask : receipt.ExportTask);
            await receipt.Main!;
            await receipt.BodyTask!;
            Assert.True(receipt.Main!.IsCompletedSuccessfully);
            Assert.True(receipt.BodyReturned);
            Assert.Equal("The export could not be completed. Check the selected destination before trying again.", h.Model.ExportStatus);
            Assert.Equal(phase == "export" ? 1 : 0, h.ExportCalls);
            Assert.Equal(phase == "picker" ? 0 : 1, file.OpenCount);
            Assert.Equal(phase == "picker" ? 0 : 1, file.DisposeCount);
            Assert.Equal(phase == "export" ? 1 : 0, file.DeleteCount);
            Assert.Empty(logger.Failures); // Actual AppWorkLifetime would log a faulted Main.
            Assert.Equal(0, failure.MessageReads);
            Assert.Equal(0, failure.ToStringReads);
            h.VerifiedFailures.Add(child);
        }, work);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_cleanup_and_safe_copy_failures_have_separate_raw_order_and_Main_outcome(bool changed)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var body = new PrivateReportsFailure("private-body");
            var streamFailure = new PrivateReportsFailure("private-stream");
            var deleteFailure = new PrivateReportsFailure("private-delete");
            var presentation = new IOException("Original safe-copy callback failure");
            var finalCleanup = new IOException("Original final file cleanup failure");
            var file = new PrivacyReportsFile
            {
                DisposeFailure = finalCleanup,
                DeleteFailure = deleteFailure,
            };
            file.Stream.Failure = streamFailure;
            h.SelectedFile = file;
            var export = Task.FromException(body);
            h.SetExport(export);
            var callbacks = 0;
            var armed = true;
            h.ObserveScalar(changed, nameof(ReportsViewModel.ExportStatus), () =>
            {
                if (!armed) return;
                armed = false;
                callbacks++;
                throw presentation;
            });
            var original = h.Track(h.Model.ExportCsvCommand.ExecuteAsync(null));
            var outcome = await Assert.ThrowsAsync<AggregateException>(async () => await original);
            Assert.Equal(new Exception[] { presentation, finalCleanup }, outcome.InnerExceptions);
            var receipt = LastOperation(h, "export");
            Assert.Same(body, receipt.Keeper.FirstFailure);
            Assert.Equal(new Exception[] { body, streamFailure, deleteFailure, presentation, finalCleanup }, receipt.OrderedFailures);
            Assert.Same(file.Stream, receipt.Stream);
            Assert.Same(file, receipt.Destination);
            Assert.Same(export, receipt.ExportTask);
            Assert.Same(file.OriginalDelete, receipt.DeleteTask);
            Assert.True(receipt.StreamDisposeReturned);
            Assert.False(receipt.StreamDisposeAwaitReturned);
            Assert.True(receipt.DeleteEntered);
            Assert.False(receipt.DeleteAwaitReturned); // No successful partial-file deletion is asserted.
            Assert.True(receipt.FileDisposeEntered);
            Assert.False(receipt.FileDisposeReturned);
            Assert.True(receipt.TokenDisposeReturned);
            Assert.Equal(1, callbacks);
            Assert.Equal(1, file.Stream.DisposeCount);
            Assert.Equal(1, file.DeleteCount);
            Assert.Equal(1, file.DisposeCount);
            AssertEmpty(h);
            Assert.All(new[] { body, streamFailure, deleteFailure }, error =>
            { Assert.Equal(0, error.MessageReads); Assert.Equal(0, error.ToStringReads); });
            h.VerifiedFailures.Add(original);
            h.VerifiedFailures.Add(export);
            h.VerifiedFailures.Add(file.OriginalDelete!);
            // This fixture-owned Task is the actual returned ValueTask's backing Task;
            // production consumed its ValueTask once. The test never consumes it again.
            h.Track(file.Stream.OriginalDispose!);
            h.VerifiedFailures.Add(file.Stream.OriginalDispose!);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Late_handled_failure_keeps_retired_receipt_and_new_visit_unchanged(bool export)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var failure = new PrivateReportsFailure("old-profile-private-diagnostic");
            var heldRead = new TaskCompletionSource<MonthlyReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var heldExport = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (export) { h.SelectedFile = new PrivacyReportsFile(); h.HoldExport(heldExport); }
            else h.HoldReport(heldRead, Report(2));
            var original = h.Track(export ? h.Model.ExportCsvCommand.ExecuteAsync(null) : h.Model.RefreshCommand.ExecuteAsync(null));
            var old = LastOperation(h, export ? "export" : "load");
            Assert.False(original.IsCompleted);
            h.Use(3);
            var next = h.Track(h.Model.OnNavigatedToAsync());
            await next;
            var retirement = h.Model.OriginalReportDepartures.Last();
            Assert.False(retirement.IsCompleted);
            if (export) heldExport.SetException(failure); else heldRead.SetException(failure);
            await original;
            await retirement;
            Assert.Same(failure, old.Keeper.FirstFailure);
            Assert.Contains(h.Model.OriginalReportOperations, item => ReferenceEquals(item, old));
            AssertReport(h, 3);
            Assert.Empty(h.Model.ExportStatus);
            Assert.True(old.Main!.IsCompletedSuccessfully);
            Assert.True(retirement.IsCompletedSuccessfully);
            Assert.Equal(0, failure.MessageReads);
            h.VerifiedFailures.Add(export ? heldExport.Task : heldRead.Task);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Null_picker_and_success_copy_keep_original_cleanup_and_Task_receipts(bool success)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var file = new PrivacyReportsFile();
            h.SelectedFile = success ? file : null;
            h.SetExport(Task.CompletedTask);
            var original = h.Track(h.Model.ExportCsvCommand.ExecuteAsync(null));
            await original;
            var receipt = LastOperation(h, "export");
            Assert.Null(receipt.Keeper.FirstFailure);
            Assert.Empty(receipt.OrderedFailures);
            Assert.Equal(success ? "Export saved as managed-private-source.csv." : "Export canceled. No file was created.", h.Model.ExportStatus);
            Assert.Equal(success ? 1 : 0, file.Stream.DisposeCount);
            Assert.Equal(success ? 1 : 0, file.DisposeCount);
            Assert.Equal(0, file.DeleteCount);
            Assert.True(receipt.TokenDisposeReturned);
            if (success)
            {
                Assert.True(receipt.StreamDisposeReturned);
                Assert.True(receipt.StreamDisposeAwaitReturned);
                Assert.True(receipt.FileDisposeReturned);
            }
            await receipt.Main!;
            var retirement = LastOperation(h, "departure");
            var departure = h.Track(h.Model.OnNavigatedFromAsync());
            Assert.Same(departure, retirement.Main); // Public frame includes actual join and release postlude.
            await departure;
            Assert.NotNull(retirement.OwnedDepartureTask);
            Assert.True(retirement.DepartureAwaitReturned);
            Assert.True(retirement.ReleaseEntered);
            Assert.True(retirement.ReleaseReturned);
            Assert.DoesNotContain(receipt, h.Model.OriginalReportOperations);
            Assert.DoesNotContain(retirement, h.Model.OriginalReportOperations);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Expected_visit_cancellation_retains_original_but_does_not_publish_failure(bool export)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var heldRead = new TaskCompletionSource<MonthlyReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var heldExport = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (export) { h.SelectedFile = new PrivacyReportsFile(); h.HoldExport(heldExport); }
            else h.HoldReport(heldRead, Report(2));
            var original = h.Track(export ? h.Model.ExportCsvCommand.ExecuteAsync(null) : h.Model.RefreshCommand.ExecuteAsync(null));
            var receipt = LastOperation(h, export ? "export" : "load");
            var token = export ? receipt.Cancellation!.Token : h.ReportCalls[^1].Token;
            var departure = h.Track(h.Model.OnNavigatedFromAsync());
            Assert.True(token.IsCancellationRequested);
            if (export) heldExport.SetCanceled(token); else heldRead.SetCanceled(token);
            await original;
            await departure;
            Assert.True(receipt.ExpectedCancellation);
            Assert.IsAssignableFrom<OperationCanceledException>(receipt.Keeper.FirstFailure);
            Assert.True(receipt.Main!.IsCompletedSuccessfully);
            AssertEmpty(h);
            h.VerifiedFailures.Add(export ? heldExport.Task : heldRead.Task);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Fixed_copy_callbacks_cannot_publish_an_old_error_over_departure_or_new_visit(bool changed, bool newerVisit)
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var failure = new PrivateReportsFailure("private-old-copy");
            var child = Task.FromException<MonthlyReportDto>(failure);
            h.QueueReport(child);
            Task? nested = null;
            var callbacks = 0;
            var armed = true;
            h.ObserveScalar(changed, nameof(ReportsViewModel.ReportCompletenessStatus), () =>
            {
                if (!armed) return;
                armed = false;
                callbacks++;
                if (newerVisit) { h.Use(3); nested = h.Track(h.Model.OnNavigatedToAsync()); }
                else nested = h.Track(h.Model.OnNavigatedFromAsync());
            });
            var original = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            await original;
            Assert.NotNull(nested);
            await nested!;
            Assert.Equal(1, callbacks);
            var receipt = Assert.Single(h.Model.OriginalReportOperations.Where(item => ReferenceEquals(item.Keeper.FirstFailure, failure)));
            Assert.True(receipt.Main!.IsCompletedSuccessfully);
            if (newerVisit) AssertReport(h, 3); else AssertEmpty(h);
            Assert.Equal(0, failure.MessageReads);
            h.VerifiedFailures.Add(child);
        });
    }

    [Fact]
    public async Task Successive_handled_faults_keep_distinct_prefunded_receipts_after_successful_retirements()
    {
        await WithReportsCase(async h =>
        {
            var first = new PrivateReportsFailure("first-private");
            var second = new PrivateReportsFailure("second-private");
            var firstTask = Task.FromException<MonthlyReportDto>(first);
            h.QueueReport(firstTask);
            await h.Track(h.Model.OnNavigatedToAsync());
            var old = LastOperation(h, "load");
            await h.Track(h.Model.OnNavigatedFromAsync());
            var secondTask = Task.FromException<MonthlyReportDto>(second);
            h.QueueReport(secondTask);
            await h.Track(h.Model.OnNavigatedToAsync());
            var current = LastOperation(h, "load");
            await h.Track(h.Model.OnNavigatedFromAsync());
            Assert.NotSame(old, current);
            Assert.NotSame(old.Keeper, current.Keeper);
            Assert.NotSame(old.Owner, current.Owner);
            Assert.Same(first, old.Keeper.FirstFailure);
            Assert.Same(second, current.Keeper.FirstFailure);
            Assert.Contains(old, h.Model.OriginalReportOperations);
            Assert.Contains(current, h.Model.OriginalReportOperations);
            Assert.All(h.Model.OriginalReportDepartures, actual => Assert.True(actual.IsCompletedSuccessfully));
            Assert.Equal(0, first.MessageReads + second.MessageReads);
            h.VerifiedFailures.Add(firstTask);
            h.VerifiedFailures.Add(secondTask);
        });
    }

    [Fact]
    public async Task Retirement_failure_is_retained_by_exact_cached_departure_without_error_text_projection()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var failure = new PrivateReportsFailure("private-removal");
            h.Rates.RemoveCallback = () => { h.Rates.RemoveCallback = null; throw failure; };
            var actual = Assert.Throws<PrivateReportsFailure>(() => { _ = h.Model.OnNavigatedFromAsync(); });
            Assert.Same(failure, actual);
            var receipt = LastOperation(h, "departure");
            Assert.Same(failure, receipt.Keeper.FirstFailure);
            var departure = h.Track(h.Model.OnNavigatedFromAsync());
            Assert.Same(receipt.Main, departure);
            var outcome = await Assert.ThrowsAsync<PrivateReportsFailure>(async () => await departure);
            Assert.Same(failure, outcome);
            AssertEmpty(h);
            Assert.Equal(0, failure.MessageReads);
            h.VerifiedFailures.Add(departure);
        });
    }

    [Fact]
    public async Task Latest_actual_departure_joins_the_original_held_Main_and_retired_visit_chain()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var held = new TaskCompletionSource<MonthlyReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            h.HoldReport(held, Report(2));
            var oldMain = h.Track(h.Model.RefreshCommand.ExecuteAsync(null));
            Assert.Same(held.Task, h.ReportCalls[^1].Original);
            Assert.False(oldMain.IsCompleted);
            h.Use(3);
            var newMain = h.Track(h.Model.OnNavigatedToAsync());
            await newMain;
            var oldDeparture = h.Model.OriginalReportDepartures.Last();
            var latestDeparture = h.Track(h.Model.OnNavigatedFromAsync());
            Assert.NotSame(oldDeparture, latestDeparture);
            Assert.Same(latestDeparture, h.Model.OnNavigatedFromAsync());
            Assert.False(oldDeparture.IsCompleted);
            Assert.False(latestDeparture.IsCompleted);
            AssertEmpty(h);
            held.SetResult(Report(2));
            await oldMain;
            await oldDeparture;
            await latestDeparture;
            Assert.True(latestDeparture.IsCompletedSuccessfully);
            Assert.True(oldDeparture.IsCompletedSuccessfully);
            AssertEmpty(h);
        });
    }

    [Fact]
    public async Task Same_raw_error_received_in_four_distinct_phases_keeps_four_actual_occurrences()
    {
        await WithReportsCase(async h =>
        {
            await h.Navigate(1);
            var same = new IOException("One synthetic exception object, four actual failures");
            var file = new PrivacyReportsFile { DeleteFailure = same, DisposeFailure = same };
            file.Stream.Failure = same;
            h.SelectedFile = file;
            var child = Task.FromException(same);
            h.SetExport(child);
            var main = h.Track(h.Model.ExportCsvCommand.ExecuteAsync(null));
            var outcome = await Assert.ThrowsAsync<IOException>(async () => await main);
            Assert.Same(same, outcome); // Genuine unhandled final Dispose, not a body-to-Main promotion.
            var receipt = LastOperation(h, "export");
            Assert.Same(same, receipt.Keeper.FirstFailure);
            Assert.Equal(4, receipt.OrderedFailures.Count);
            Assert.All(receipt.OrderedFailures, actual => Assert.Same(same, actual));
            Assert.Same(same, receipt.FailureAt(ReportsViewModel.ReportFailurePhase.Export));
            Assert.Same(same, receipt.FailureAt(ReportsViewModel.ReportFailurePhase.StreamDispose));
            Assert.Same(same, receipt.FailureAt(ReportsViewModel.ReportFailurePhase.Delete));
            Assert.Same(same, receipt.FailureAt(ReportsViewModel.ReportFailurePhase.FileDispose));
            Assert.Equal(1, file.Stream.DisposeCount);
            Assert.Equal(1, file.DeleteCount);
            Assert.Equal(1, file.DisposeCount);
            h.VerifiedFailures.Add(main);
            h.VerifiedFailures.Add(child);
            h.VerifiedFailures.Add(file.OriginalDelete!);
            h.Track(file.Stream.OriginalDispose!);
            h.VerifiedFailures.Add(file.Stream.OriginalDispose!);
        });
    }

    private static ReportsViewModel.ReportOperationReceipt LastOperation(ReportsCase h, string kind)
        => h.Model.OriginalReportOperations.Last(item => item.Kind == kind);

    private static async Task WithReportsCase(Func<ReportsCase, Task> observe,
        Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime? work = null)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var h = new ReportsCase(work);
            Exception? first = null;
            try { await observe(h); }
            catch (Exception error) { first = error; }
            finally
            {
                var cleanup = new Innvt.Framework.Avalonia.Presentation.PresentationCleanup(first);
                cleanup.Attempt(h.Disarm);
                cleanup.Attempt(h.ReleaseKnownReads);
                cleanup.Attempt(() => h.Track(h.Model.OnNavigatedFromAsync()));
                try { cleanup.ThrowIfFailed(); }
                catch (Exception error) { first = error; }
                await h.ObserveOriginalRetirements();
                await OriginalUiTaskSettlement.JoinAsync(first, h.AllTasks, h.VerifiedFailures, work);
            }
        });
    }

    private static void AssertReport(ReportsCase h, int value)
    {
        Assert.Equal(CurrencyFormatter.Format(100m + value, Currency.INR), h.Model.IncomeText);
        Assert.Equal(CurrencyFormatter.Format(40m + value, Currency.INR), h.Model.ExpenseText);
        Assert.Equal(CurrencyFormatter.Format(60m, Currency.INR), h.Model.NetText);
        Assert.Equal(CurrencyFormatter.Format(90_000m + value, Currency.INR), h.Model.PlannedIncomeText);
        Assert.Equal(CurrencyFormatter.Format(30_000m + value, Currency.INR), h.Model.CommittedExpenseText);
        Assert.False(h.Model.IsReportWarningVisible);
        Assert.Contains("recorded transaction", h.Model.ReportCompletenessStatus);
        Assert.Equal(2, h.Model.CategoryBreakdown.Count);
        Assert.Contains($"Category {value}A:", h.Model.CategoryBreakdown[0]);
        Assert.Contains($"Category {value}B:", h.Model.CategoryBreakdown[1]);
    }

    private static bool Empty(ReportsCase h)
        => new[] { h.Model.IncomeText, h.Model.ExpenseText, h.Model.NetText,
            h.Model.PlannedIncomeText, h.Model.CommittedExpenseText, h.Model.PeriodText,
            h.Model.ReportCompletenessStatus, h.Model.ExchangeRateProvenanceText, h.Model.ExportStatus }
            .All(string.IsNullOrEmpty) && !h.Model.IsReportWarningVisible && h.Model.CategoryBreakdown.Count == 0;

    private static void AssertEmpty(ReportsCase h) => Assert.True(Empty(h));

    private static MonthlyReportDto Report(int value) => new(2026, 7, Currency.INR,
        100m + value, 40m + value, 60m, null,
        [new($"category-{value}-a", $"Category {value}A", 10m, Currency.INR, 50, "", ""),
         new($"category-{value}-b", $"Category {value}B", 10m, Currency.INR, 50, "", "")], 2);

    private static DashboardSummaryDto Dashboard(int value) => new(Currency.INR,
        500_000m, 90_000m + value, 30_000m + value, 60_000m, 80, 1, 0, 0m, 0, 0m,
        [], new PhaseOneSetupStatusDto(false, true, 0, 0, 0, 0, 0, 0, SetupState.Completed));

    private sealed class ReportsClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 7, 19, 8, 30, 0, TimeSpan.Zero);
        public void AdvanceMonth() => _now = _now.AddMonths(1);
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class ReportsCase
    {
        private readonly List<Action> _detach = [];
        private readonly List<Action> _release = [];
        private readonly Queue<Task<MonthlyReportDto>> _reports = new();
        private readonly Queue<Task<DashboardSummaryDto>> _dashboards = new();
        private readonly Queue<Task<IUserFile?>> _pickers = new();
        private readonly List<Task?> _originals = [];
        private MonthlyReportDto _report = Report(1);
        private DashboardSummaryDto _dashboard = Dashboard(1);
        public ReportsClock Clock { get; } = new();
        public ReportsRateReceiver Rates { get; } = new();
        public ReportsViewModel Model { get; }
        public List<(int Year, int Month, CancellationToken Token, Task<MonthlyReportDto> Original)> ReportCalls { get; } = [];
        public List<(CancellationToken Token, Task<DashboardSummaryDto> Original)> DashboardCalls { get; } = [];
        public List<Task<IUserFile?>> FileTasks { get; } = [];
        public Task<IUserFile?>? FilesOriginal { get; private set; }
        public int ExportCalls { get; private set; }
        public IUserFile? SelectedFile { get; set; }
        private Task? _exportResult;
        public List<Task> ExportTasks { get; } = [];
        public List<Stream> ExportedStreams { get; } = [];
        public HashSet<Task> VerifiedFailures { get; } = [];
        public IEnumerable<Task?> AllTasks => _originals.Concat(ReportCalls.Select(x => (Task?)x.Original))
            .Concat(DashboardCalls.Select(x => (Task?)x.Original)).Concat(FileTasks.Select(x => (Task?)x))
            .Concat(ExportTasks.Select(x => (Task?)x))
            .Concat(SelectedFile is ReportsFile file
                ? file.OpenTasks.Select(x => (Task?)x) : Array.Empty<Task?>())
            .Concat(Model.OriginalReportOperations.SelectMany(item => new Task?[]
                { item.Main, item.BodyTask, item.ReportTask, item.DashboardTask, item.PickerTask,
                  item.OpenTask, item.ExportTask, item.DeleteTask }))
            .Concat(Model.OriginalReportDepartures.Select(task => (Task?)task));
        public ReportsCase(IAppWorkLifetime? work = null)
        {
            var reports = RecordingServiceProxy.Create<IReportService>((method, args) =>
            {
                if (method.Name != nameof(IReportService.GetMonthlyReportAsync)) throw new NotSupportedException(method.Name);
                var actual = Assert.IsType<object?[]>(args);
                Assert.Equal(3, actual.Length);
                var task = _reports.Count != 0 ? _reports.Dequeue() : Task.FromResult(_report);
                ReportCalls.Add((Assert.IsType<int>(actual[0]), Assert.IsType<int>(actual[1]),
                    Assert.IsType<CancellationToken>(actual[2]), task));
                return task;
            });
            var dashboard = RecordingServiceProxy.Create<IPhaseOneDashboardService>((method, args) =>
            {
                Assert.Equal(nameof(IPhaseOneDashboardService.GetSummaryAsync), method.Name);
                var actual = Assert.IsType<object?[]>(args);
                Assert.Single(actual);
                var task = _dashboards.Count != 0 ? _dashboards.Dequeue() : Task.FromResult(_dashboard);
                DashboardCalls.Add((Assert.IsType<CancellationToken>(actual[0]), task));
                return task;
            });
            var exports = RecordingServiceProxy.Create<IPhaseOneReportExportService>((method, args) =>
            {
                Assert.Equal(nameof(IPhaseOneReportExportService.ExportSummaryCsvAsync), method.Name);
                var actual = Assert.IsType<object?[]>(args);
                Assert.Equal(2, actual.Length);
                ExportCalls++;
                ExportedStreams.Add(Assert.IsAssignableFrom<Stream>(actual[0]));
                Assert.IsType<CancellationToken>(actual[1]);
                var original = _exportResult ?? throw new NotSupportedException("No unselected export belongs to these cases.");
                ExportTasks.Add(original);
                return original;
            });
            var files = RecordingServiceProxy.Create<IUserFileService>((method, _) =>
            {
                Assert.Equal(nameof(IUserFileService.SaveFileAsync), method.Name);
                var task = _pickers.Count != 0 ? _pickers.Dequeue() : Task.FromResult(SelectedFile);
                FilesOriginal = task;
                FileTasks.Add(task);
                return task;
            });
            Model = new(reports, dashboard, exports, files, Clock, Rates, work);
        }
        public void Use(int value) { _report = Report(value); _dashboard = Dashboard(value); }
        public void QueueReport(Task<MonthlyReportDto> original) => _reports.Enqueue(original);
        public void QueueDashboard(Task<DashboardSummaryDto> original) => _dashboards.Enqueue(original);
        public void QueuePicker(Task<IUserFile?> original) => _pickers.Enqueue(original);
        public void SetExport(Task original) => _exportResult = original;
        public async Task ObserveOriginalRetirements()
        {
            static IEnumerable<Exception> Leaves(Exception failure) => failure is AggregateException aggregate
                ? aggregate.InnerExceptions.SelectMany(Leaves) : new[] { failure };
            var known = VerifiedFailures.Where(task => task.Exception is not null)
                .SelectMany(task => task.Exception!.InnerExceptions).SelectMany(Leaves).ToArray();
            // Only already source-asserted original raw failures can excuse a corresponding
            // cached departure/body result. Every unknown failure still reaches the final join.
            foreach (var actual in Model.OriginalReportDepartures.Concat(
                Model.OriginalReportOperations.Select(item => item.BodyTask).OfType<Task>()).Distinct())
            {
                try { await actual; }
                catch (Exception outcome)
                {
                    var failures = Leaves(outcome).ToArray();
                    if (failures.Length != 0 && failures.All(error => known.Any(item => ReferenceEquals(item, error))))
                        VerifiedFailures.Add(actual);
                }
            }
        }
        public Task Track(Task original) { _originals.Add(original); return original; }
        public async Task Navigate(int value) { Use(value); await Track(Model.OnNavigatedToAsync()); }
        public void HoldExport(TaskCompletionSource<bool> held)
        { _exportResult = held.Task; _release.Add(() => held.TrySetResult(true)); }
        public void HoldReport(TaskCompletionSource<MonthlyReportDto> held, MonthlyReportDto value)
        { _reports.Enqueue(held.Task); _release.Add(() => held.TrySetResult(value)); }
        public void HoldDashboard(TaskCompletionSource<DashboardSummaryDto> held, DashboardSummaryDto value)
        { _dashboards.Enqueue(held.Task); _release.Add(() => held.TrySetResult(value)); }
        public void ObserveScalar(bool changed, string property, Action callback)
        {
            if (changed)
            {
                System.ComponentModel.PropertyChangedEventHandler handler = (_, e) =>
                { if (e.PropertyName == property) callback(); };
                Model.PropertyChanged += handler;
                _detach.Add(() => Model.PropertyChanged -= handler);
            }
            else
            {
                System.ComponentModel.PropertyChangingEventHandler handler = (_, e) =>
                { if (e.PropertyName == property) callback(); };
                Model.PropertyChanging += handler;
                _detach.Add(() => Model.PropertyChanging -= handler);
            }
        }
        public void ObserveCollection(System.Collections.Specialized.INotifyCollectionChanged source,
            Action<System.Collections.Specialized.NotifyCollectionChangedEventArgs> callback)
        {
            System.Collections.Specialized.NotifyCollectionChangedEventHandler handler = (_, e) => callback(e);
            source.CollectionChanged += handler;
            _detach.Add(() => source.CollectionChanged -= handler);
        }
        public void Disarm()
        {
            Rates.RemoveCallback = null;
            var cleanup = new Innvt.Framework.Avalonia.Presentation.PresentationCleanup();
            foreach (var detach in _detach) cleanup.Attempt(detach);
            cleanup.ThrowIfFailed();
        }
        public void ReleaseKnownReads()
        {
            foreach (var release in _release) release();
        }
    }

    private sealed class PrivateReportsFailure(string privateText) : IOException(privateText)
    {
        internal int MessageReads, ToStringReads;
        public override string Message { get { MessageReads++; throw new InvalidOperationException("Private Message getter was reached."); } }
        public override string ToString() { ToStringReads++; return "Synthetic private diagnostic must stay in memory."; }
    }

    private sealed class ReportsWorkLogger : Microsoft.Extensions.Logging.ILogger<Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime>
    {
        internal List<Exception> Failures { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id,
            TState state, Exception? failure, Func<TState, Exception?, string> formatter)
        { if (failure is not null) Failures.Add(failure); } // Deliberately never formats a raw exception.
    }

    private sealed class PrivacyReportsFile : IUserFile
    {
        public string Name => "managed-private-source.csv";
        internal PrivacyReportsStream Stream { get; } = new();
        internal Exception? OpenFailure, DeleteFailure, DisposeFailure;
        internal Task<Stream>? OriginalOpen;
        internal Task? OriginalDelete;
        internal int OpenCount, DeleteCount, DisposeCount;
        public Task<Stream> OpenReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default)
        {
            OpenCount++;
            return OriginalOpen ??= OpenFailure is null ? Task.FromResult<Stream>(Stream) : Task.FromException<Stream>(OpenFailure);
        }
        public Task DeleteAsync(CancellationToken ct = default)
        {
            DeleteCount++;
            return OriginalDelete = DeleteFailure is null ? Task.CompletedTask : Task.FromException(DeleteFailure);
        }
        public void Dispose() { DisposeCount++; if (DisposeFailure is not null) throw DisposeFailure; }
    }

    private sealed class PrivacyReportsStream : MemoryStream
    {
        internal Exception? Failure;
        internal Task? OriginalDispose;
        internal int DisposeCount;
        public override ValueTask DisposeAsync()
        {
            DisposeCount++;
            if (Failure is not null)
            {
                OriginalDispose = Task.FromException(Failure);
                return new ValueTask(OriginalDispose);
            }
            return base.DisposeAsync();
        }
    }

    private sealed class ReportsFile(Exception disposalFailure) : IUserFile
    {
        public string Name => "managed-source-report.csv";
        public ReportsStream Stream { get; } = new();
        public List<Task<Stream>> OpenTasks { get; } = [];
        public Task<Stream>? OpenTask { get; private set; }
        public int DeleteCount { get; private set; }
        public int DisposeCount { get; private set; }
        public Task<Stream> OpenReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default)
        {
            var original = Task.FromResult<Stream>(Stream);
            OpenTask = original;
            OpenTasks.Add(original);
            return original;
        }
        public Task DeleteAsync(CancellationToken ct = default)
        { DeleteCount++; return Task.CompletedTask; }
        public void Dispose() { DisposeCount++; throw disposalFailure; }
    }

    private sealed class ReportsStream : MemoryStream
    {
        public int DisposeCount { get; private set; }
        public bool DisposeReturnReceived { get; private set; }
        public ValueTask? ActualDisposeReturn { get; private set; }
        public override ValueTask DisposeAsync()
        {
            DisposeCount++;
            var original = base.DisposeAsync();
            ActualDisposeReturn = original;
            DisposeReturnReceived = true;
            return original; // The production await-using consumes this same returned ValueTask once.
        }
    }

    private sealed class ReportsRateReceiver : Kanakkupilla.UI.Services.ILiveExchangeRateSession
    {
        private Action? _handlers;
        public Action? RemoveCallback { get; set; }
        public int HandlerCount => _handlers?.GetInvocationList().Length ?? 0;
        public event Action? RatesChanged
        {
            add { _handlers += value; }
            remove { _handlers -= value; RemoveCallback?.Invoke(); }
        }
        public event Action? StatusChanged { add { } remove { } }
        public event Action? SensitiveDraftsInvalidated { add { } remove { } }
        public void Initialize() { }
        public void MarkLocalDataReady() { }
        public void OnBackgrounded() { }
        public void OnForegrounded() { }
        public void ConfigurationChanged() { }
        public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
            => throw new NotSupportedException("No provider refresh belongs to these source cases.");
    }

    private static ReportsViewModel CreateViewModel(MonthlyReportDto report)
        => new(
            new StubReportService(report),
            new StubDashboardService(),
            null!,
            null!,
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 19, 8, 30, 0, TimeSpan.Zero)));

    private sealed class StubReportService(MonthlyReportDto report) : IReportService
    {
        public Task<MonthlyReportDto> GetMonthlyReportAsync(
            int year,
            int month,
            CancellationToken ct = default)
            => Task.FromResult(report);

        public Task<IReadOnlyList<MonthlyReportDto>> GetMonthlyTrendAsync(
            int fromYear,
            int fromMonth,
            int toYear,
            int toMonth,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<MonthlyReportDto>>([report]);
    }

    private sealed class StubDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                500_000m,
                90_000m,
                30_000m,
                60_000m,
                80,
                1,
                0,
                0m,
                0,
                0m,
                [],
                new PhaseOneSetupStatusDto(false, true, 0, 0, 0, 0, 0, 0, SetupState.Completed)));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
