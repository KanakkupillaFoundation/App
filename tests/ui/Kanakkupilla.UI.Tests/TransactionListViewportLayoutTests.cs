using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class TransactionListViewportLayoutTests
{
    private const string LongAmount = "₹1,23,45,67,89,01,23,45,67,890.25";
    private const string LongCategory = "A long audit category name that must stay readable at maximum text size";

    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(1d)]
    [InlineData(2.5d)]
    public async Task Controls_cap_releases_at_actual_zero_and_restores_without_requerying_or_losing_drafts(
        double systemScale)
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(TransactionListViewportLayoutTests));
        Task? dispatch = null, sessionDisposal = null;
        Exception? dispatchFailure = null;
        try
        {
            dispatch = session.Dispatch(async () =>
            {
                var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
                var resources = FontScaleService.BaseSizes.Keys.Append("App.AppliedFontScale").Select(key =>
                {
                    var present = app.Resources.TryGetValue(key, out var value);
                    return (Key: key, Present: present, Value: value);
                }).ToArray();
                IReadOnlyList<TransactionDto> rows =
                [
                    new(Guid.NewGuid(), Guid.NewGuid(), "Audit account", 120m, Currency.INR,
                        TransactionType.Expense, "food", "Food", "Source layout case",
                        new DateOnly(2026, 9, 30), [], false),
                ];
                var service = new ViewportTransactionService(rows);
                var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                service.ReadResults.Enqueue(held.Task);
                var reads = new List<(object?[] Arguments, Task<IReadOnlyList<TransactionDto>> Original)>();
                var unexpectedCalls = new List<string>();
                var observedService = RecordingServiceProxy.Create<ITransactionService>((method, arguments) =>
                {
                    if (method.Name != nameof(ITransactionService.GetByDateRangeAsync))
                    {
                        unexpectedCalls.Add(method.Name);
                        throw new NotSupportedException("No financial or other service operation belongs to this layout case.");
                    }
                    var actual = Assert.IsType<object?[]>(arguments);
                    Assert.Equal(7, actual.Length);
                    var original = service.GetByDateRangeAsync(
                        Assert.IsType<DateOnly>(actual[0]), Assert.IsType<DateOnly>(actual[1]),
                        (Guid?)actual[2], (TransactionType?)actual[3], (string?)actual[4],
                        (string?)actual[5], Assert.IsType<CancellationToken>(actual[6]));
                    reads.Add((actual.ToArray(), original));
                    return original; // SAME actual service Task; no replacement or projected Task.
                });
                FontScaleService? fonts = null;
                TransactionListViewModel? model = null;
                Window? window = null;
                Grid? ownedWorkspace = null;
                bool heightWriteAttempted = false;
                Task? load = null, action = null, departure = null;
                Exception? observation = null;
                try
                {
                    fonts = new FontScaleService(new FixedAccessibility(systemScale));
                    fonts.Initialize();
                    var current = new TransactionListViewModel(null!, observedService, app.Localization, new FixedTime());
                    model = current;
                    var view = new TransactionListView { DataContext = current };
                    var shown = new Window { Width = 1100, Height = 1000, Content = view };
                    window = shown;
                    void SettleLayout()
                    {
                        shown.UpdateLayout();
                        Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                        shown.UpdateLayout();
                        Assert.Equal(1100d, shown.ClientSize.Width);
                        Assert.Equal(1000d, shown.ClientSize.Height);
                    }
                    shown.Show();
                    SettleLayout();
                    var workspace = Assert.IsType<Grid>(view.FindControl<Grid>("TransactionWorkspace"));
                    ownedWorkspace = workspace;
                    var controls = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TopControlsScrollViewer"));
                    var header = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("HeaderTitle"));
                    var expectedFrom = current.FromDate;
                    var expectedTo = current.ToDate;
                    load = current.OnNavigatedToAsync(); // Retain before any assertion or later producer.
                    Assert.False(load.IsCompleted);
                    Assert.False(held.Task.IsCompleted);
                    Assert.Same(held.Task, Assert.Single(service.OriginalTasks));
                    var read = Assert.Single(reads);
                    Assert.Same(held.Task, read.Original);
                    Assert.Equal(expectedFrom, Assert.IsType<DateOnly>(read.Arguments[0]));
                    Assert.Equal(expectedTo, Assert.IsType<DateOnly>(read.Arguments[1]));
                    Assert.Null(read.Arguments[2]);
                    Assert.Null(read.Arguments[3]);
                    Assert.Null(read.Arguments[4]);
                    Assert.Null(read.Arguments[5]);
                    var originalToken = Assert.IsType<CancellationToken>(read.Arguments[6]);
                    Assert.True(originalToken.CanBeCanceled);
                    Assert.False(originalToken.IsCancellationRequested);
                    held.SetResult(rows);
                    await load;
                    await read.Original;
                    SettleLayout();
                    Assert.True(current.HasCurrentQueryResults);
                    Assert.Equal(systemScale, fonts.CurrentScale);
                    Assert.Equal(Math.Round(28 * systemScale, 1), header.FontSize);
                    Assert.Equal(systemScale, header.FontSize / FontScaleService.BaseSizes["Type.HeadlineMedium"]);
                    var group = Assert.Single(current.TransactionGroups);
                    var row = Assert.Single(group.Transactions);
                    current.SearchText = "unapplied layout filter draft";
                    row.VoidReason = "keep this unsubmitted reason";
                    var voidButton = view.GetVisualDescendants().OfType<Button>().Single(button =>
                        ReferenceEquals(button.Command, row.VoidCommand) && ReferenceEquals(button.CommandParameter, row));
                    Assert.Same(current.VoidTransactionCommand, row.VoidCommand);
                    Assert.True(row.CanModify);
                    Assert.True(voidButton.IsVisible);
                    Assert.False(row.IsVoidPending);
                    var originalCommand = Assert.IsAssignableFrom<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand<TransactionItemViewModel>>(voidButton.Command);
                    Assert.True(originalCommand.CanExecute(row));
                    action = originalCommand.ExecuteAsync(row); // First stage only: no financial write.
                    await action;
                    SettleLayout();
                    Assert.True(row.IsVoidPending);
                    Assert.Equal(row.ConfirmVoidActionLabel, row.VoidLabel);
                    Assert.Empty(unexpectedCalls);
                    Assert.Single(reads);
                    Assert.Single(service.OriginalTasks);
                    Assert.True(workspace.Bounds.Height > 0);
                    Assert.True(double.IsFinite(controls.MaxHeight) && controls.MaxHeight > 0);
                    Assert.Equal(AdaptiveLayoutPolicy.GetMaximumControlsHeight(workspace.Bounds.Height,
                        header.FontSize / FontScaleService.BaseSizes["Type.HeadlineMedium"]), controls.MaxHeight);
                    var accountFilters = current.AccountFilters.ToArray();
                    var typeFilters = current.TypeFilters.ToArray();
                    var categoryFilters = current.CategoryFilters.ToArray();
                    var selectedAccount = current.SelectedAccountFilter;
                    var selectedType = current.SelectedTypeFilter;
                    var selectedCategory = current.SelectedCategoryFilter;
                    var tags = row.Tags.ToArray();
                    object PreservedState() => new
                    {
                        group.Date,
                        group.DateLabel,
                        row.Id,
                        row.Category,
                        row.CategoryDisplayName,
                        row.AccountName,
                        row.TransferToAccountName,
                        row.Note,
                        row.SplitSummary,
                        row.StatementSource,
                        row.FormattedAmount,
                        row.TransactionType,
                        row.IsOpeningBalance,
                        row.IsContribution,
                        row.IsSubscriptionRenewal,
                        row.IsLoanPayment,
                        row.IsReversal,
                        row.IsReplacement,
                        row.IsCorrected,
                        row.IsVoided,
                        row.CorrectionReason,
                        row.CorrectionStatusText,
                        row.Tags,
                        row.EditCommand,
                        row.VoidCommand,
                        row.VoidActionLabel,
                        row.ConfirmVoidActionLabel,
                        row.VoidReason,
                        row.IsVoidPending,
                        current.SearchText,
                        current.TransactionActionStatus,
                        current.FromDate,
                        current.ToDate,
                        current.PeriodLabel,
                        current.FilterResultLabel,
                        current.HasActiveFilters,
                        current.IsLoading,
                        current.IsEmpty,
                        current.IsQueryLoading,
                        current.HasCurrentQueryResults,
                        current.IsQueryEmpty,
                        current.IsQueryNoMatches,
                        current.HasQueryLoadError,
                        current.RefreshCommand,
                        current.ApplyFiltersCommand,
                        current.ClearFiltersCommand,
                    };
                    var state = PreservedState();
                    Assert.Equal(0d, workspace.MinHeight);
                    Assert.True(double.IsNaN(workspace.Height));
                    Assert.Equal(Avalonia.Data.BindingPriority.Unset,
                        Avalonia.Diagnostics.AvaloniaObjectExtensions.GetDiagnostic(workspace, Avalonia.Layout.Layoutable.HeightProperty).Priority);
                    heightWriteAttempted = true; // Own the attempted write before ordinary callbacks.
                    workspace.Height = 0;
                    SettleLayout();
                    Assert.Equal(0d, workspace.Bounds.Height);
                    Assert.Same(controls, view.FindControl<ScrollViewer>("TopControlsScrollViewer"));
                    Assert.True(double.IsPositiveInfinity(controls.MaxHeight));
                    fonts.SetUserScale(0.8);
                    SettleLayout();
                    var changedScale = Math.Clamp(systemScale * 0.8, 0.8, 2.5);
                    Assert.Equal(changedScale, fonts.CurrentScale);
                    Assert.Equal(Math.Round(28 * changedScale, 1), header.FontSize);
                    Assert.InRange(header.FontSize / FontScaleService.BaseSizes["Type.HeadlineMedium"], changedScale - 1e-12, changedScale + 1e-12);
                    Assert.Equal(0d, workspace.Bounds.Height);
                    Assert.True(double.IsPositiveInfinity(controls.MaxHeight));
                    fonts.SetUserScale(1);
                    SettleLayout();
                    Assert.Equal(systemScale, fonts.CurrentScale);
                    Assert.Equal(Math.Round(28 * systemScale, 1), header.FontSize);
                    Assert.Equal(0d, workspace.Bounds.Height);
                    Assert.True(double.IsPositiveInfinity(controls.MaxHeight));
                    workspace.ClearValue(Avalonia.Layout.Layoutable.HeightProperty);
                    Assert.True(double.IsNaN(workspace.Height));
                    Assert.Equal(Avalonia.Data.BindingPriority.Unset,
                        Avalonia.Diagnostics.AvaloniaObjectExtensions.GetDiagnostic(workspace, Avalonia.Layout.Layoutable.HeightProperty).Priority);
                    heightWriteAttempted = false; // The test's local value is genuinely absent again.
                    SettleLayout();
                    Assert.True(workspace.Bounds.Height > 0);
                    Assert.Same(controls, view.FindControl<ScrollViewer>("TopControlsScrollViewer"));
                    Assert.True(double.IsFinite(controls.MaxHeight));
                    Assert.Equal(AdaptiveLayoutPolicy.GetMaximumControlsHeight(workspace.Bounds.Height,
                        header.FontSize / FontScaleService.BaseSizes["Type.HeadlineMedium"]), controls.MaxHeight);
                    Assert.Same(group, Assert.Single(current.TransactionGroups));
                    Assert.Same(row, Assert.Single(group.Transactions));
                    Assert.Equal(state, PreservedState());
                    Assert.Equal(tags, row.Tags);
                    Assert.Same(selectedAccount, current.SelectedAccountFilter);
                    Assert.Same(selectedType, current.SelectedTypeFilter);
                    Assert.Same(selectedCategory, current.SelectedCategoryFilter);
                    Assert.Equal(accountFilters.Length, current.AccountFilters.Count);
                    Assert.Equal(typeFilters.Length, current.TypeFilters.Count);
                    Assert.Equal(categoryFilters.Length, current.CategoryFilters.Count);
                    for (var i = 0; i < accountFilters.Length; i++) Assert.Same(accountFilters[i], current.AccountFilters[i]);
                    for (var i = 0; i < typeFilters.Length; i++) Assert.Same(typeFilters[i], current.TypeFilters[i]);
                    for (var i = 0; i < categoryFilters.Length; i++) Assert.Same(categoryFilters[i], current.CategoryFilters[i]);
                    Assert.Single(reads);
                    Assert.Same(read.Original, reads[0].Original);
                    Assert.Equal(read.Arguments, reads[0].Arguments);
                    Assert.Same(held.Task, Assert.Single(service.OriginalTasks));
                    Assert.Empty(unexpectedCalls);
                    Assert.Same(row.VoidCommand, view.GetVisualDescendants().OfType<Button>().Single(button =>
                        ReferenceEquals(button.Command, row.VoidCommand) && ReferenceEquals(button.CommandParameter, row)).Command);
                }
                catch (Exception error) { observation = error; }
                finally
                {
                    var cleanup = new Innvt.Framework.Avalonia.Presentation.PresentationCleanup(observation);
                    cleanup.Attempt(() => held.TrySetResult(rows));
                    cleanup.Attempt(() => { if (model is not null) departure = model.OnNavigatedFromAsync(); });
                    cleanup.Attempt(() =>
                    {
                        if (heightWriteAttempted && ownedWorkspace is not null)
                            ownedWorkspace.ClearValue(Avalonia.Layout.Layoutable.HeightProperty);
                    });
                    cleanup.Attempt(() => fonts?.Dispose());
                    foreach (var saved in resources)
                        cleanup.Attempt(() =>
                        {
                            if (saved.Present) app.Resources[saved.Key] = saved.Value;
                            else app.Resources.Remove(saved.Key);
                        });
                    cleanup.Attempt(() => window?.Close());
                    cleanup.Attempt(() => Dispatcher.UIThread.RunJobs());
                    foreach (var saved in resources)
                        cleanup.Attempt(() =>
                        {
                            Assert.Equal(saved.Present, app.Resources.TryGetValue(saved.Key, out var value));
                            if (saved.Present) Assert.Same(saved.Value, value);
                        });
                    cleanup.Attempt(() =>
                    {
                        if (heightWriteAttempted && ownedWorkspace is not null)
                        {
                            Assert.True(double.IsNaN(ownedWorkspace.Height));
                            Assert.Equal(Avalonia.Data.BindingPriority.Unset,
                                Avalonia.Diagnostics.AvaloniaObjectExtensions.GetDiagnostic(ownedWorkspace, Avalonia.Layout.Layoutable.HeightProperty).Priority);
                        }
                    });
                    try { cleanup.ThrowIfFailed(); }
                    catch (Exception error) { observation = error; }
                    await OriginalUiTaskSettlement.JoinAsync(observation,
                        service.OriginalTasks.Concat(new Task?[] { held.Task, load, action, departure }));
                }
                return true;
            }, CancellationToken.None);
            await dispatch;
        }
        catch (Exception error) { dispatchFailure = error; }
        finally
        {
            try { sessionDisposal = session.DisposeAsync().AsTask(); }
            catch (Exception error)
            {
                dispatchFailure = dispatchFailure is null ? error
                    : new AggregateException("Original viewport UI dispatch then session cleanup failed.", dispatchFailure, error);
            }
            await OriginalUiTaskSettlement.JoinAsync(dispatchFailure, [dispatch, sessionDisposal]);
        }
    }

    [Theory]
    [InlineData(390, 719, 2, 280)]
    [InlineData(390, 360, 2.5, 120)]
    [InlineData(844, 320, 2, 100)]
    public async Task Constrained_viewports_keep_filters_and_all_records_independently_reachable(
        double width,
        double height,
        double fontScale,
        double minimumListHeight)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(TransactionListViewportLayoutTests));
        await session.Dispatch(() =>
        {
            using var fonts = new FontScaleService(new FixedAccessibility(fontScale));
            fonts.Initialize();
            var (view, model) = CreateView();
            var window = new Window { Width = width, Height = height, Content = view };
            try
            {
                window.Show();
                window.UpdateLayout();
                var controls = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TopControlsScrollViewer"));
                var records = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TransactionListScrollViewer"));
                var groups = Assert.IsType<ItemsControl>(view.FindControl<ItemsControl>("TransactionGroupsControl"));
                Assert.True(double.IsFinite(controls.Viewport.Height));
                Assert.True(double.IsFinite(records.Viewport.Height));
                Assert.True(records.Viewport.Height >= minimumListHeight);
                Assert.True(controls.Extent.Height > controls.Viewport.Height + 1);
                Assert.True(records.Extent.Height > records.Viewport.Height + 1);
                Assert.DoesNotContain(controls, records.GetVisualAncestors());
                Assert.DoesNotContain(records, controls.GetVisualAncestors());

                controls.Offset = new Vector(0, controls.Extent.Height);
                window.UpdateLayout();
                Assert.True(controls.Offset.Y > 0);
                Assert.Equal(0, records.Offset.Y);
                var clear = Assert.IsType<Button>(view.FindControl<Button>("ClearFiltersButton"));
                AssertCenterInViewport(clear, controls);

                var category = view.GetVisualDescendants().OfType<TextBlock>()
                    .Single(block => block.Text == LongCategory);
                var amount = view.GetVisualDescendants().OfType<SensitiveTextBlock>()
                    .Single(block => block.SensitiveText == LongAmount);
                var cardGrid = Assert.IsType<Grid>(amount.Parent);
                Assert.Equal(TextWrapping.Wrap, category.TextWrapping);
                Assert.Equal(TextWrapping.Wrap, amount.TextWrapping);
                Assert.True(category.Bounds.Width > 0 && category.Bounds.Width <= cardGrid.Bounds.Width);
                Assert.True(amount.Bounds.Width > 0 && amount.Bounds.Right <= cardGrid.Bounds.Width + 1);
                Assert.True(category.Bounds.Height >= category.FontSize * 1.8);
                var unwrappedAmount = new TextBlock
                {
                    Text = LongAmount,
                    FontFamily = amount.FontFamily,
                    FontSize = amount.FontSize,
                };
                unwrappedAmount.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (unwrappedAmount.DesiredSize.Width > amount.Bounds.Width + 1)
                    Assert.True(amount.Bounds.Height >= amount.FontSize * 1.8);
                Assert.Equal(LongAmount, amount.Text);

                var last = view.GetVisualDescendants().OfType<TextBlock>()
                    .Single(block => block.Text == "Audit 6");
                var position = last.TranslatePoint(new Point(0, 0), groups);
                Assert.True(position.HasValue);
                var controlsOffset = controls.Offset;
                records.Offset = new Vector(0, position.GetValueOrDefault().Y);
                window.UpdateLayout();
                Assert.True(records.Offset.Y > 0);
                AssertCenterInViewport(last, records);
                Assert.Equal(controlsOffset, controls.Offset);
                Assert.Equal("keep this filter draft", model.SearchText);
                Assert.Equal("keep this row draft", model.TransactionGroups[0].Transactions[0].VoidReason);
                Assert.Equal(6, model.TransactionGroups[0].Transactions.Count);
                Assert.Equal(LongAmount, model.TransactionGroups[0].Transactions[0].FormattedAmount);
            }
            finally
            {
                window.Close();
                ResetFonts();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Taller_normal_layout_preserves_natural_controls_height_and_rebalances_after_resize()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(TransactionListViewportLayoutTests));
        await session.Dispatch(() =>
        {
            using var fonts = new FontScaleService(new FixedAccessibility(1));
            fonts.Initialize();
            var (view, _) = CreateView();
            var window = new Window { Width = 1100, Height = 1000, Content = view };
            try
            {
                window.Show();
                window.UpdateLayout();
                // Headless client resizes are posted at Send priority.
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();
                Assert.Equal(1000d, window.ClientSize.Height);
                var controls = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TopControlsScrollViewer"));
                var records = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TransactionListScrollViewer"));
                var naturalHeight = controls.Bounds.Height;
                Assert.True(naturalHeight > 0 && naturalHeight + 1 < controls.MaxHeight);
                Assert.InRange(controls.Extent.Height - controls.Viewport.Height, -1, 1);
                Assert.True(records.Viewport.Height > 400);

                window.Height = 320;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();
                Assert.Equal(320d, window.ClientSize.Height);
                Assert.True(controls.Extent.Height > controls.Viewport.Height + 1);
                Assert.True(records.Viewport.Height >= 100);

                window.Height = 1000;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();
                Assert.Equal(1000d, window.ClientSize.Height);
                Assert.InRange(controls.Bounds.Height, naturalHeight - 1, naturalHeight + 1);
                Assert.InRange(controls.Extent.Height - controls.Viewport.Height, -1, 1);
                Assert.True(records.Viewport.Height > 400);
            }
            finally
            {
                window.Close();
                ResetFonts();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(390, 360, 2.5)]
    [InlineData(844, 320, 2)]
    public async Task QueryMessages_FollowActualReadsAndKeepRefreshReachableAtLargeText(
        double width, double height, double fontScale)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(TransactionListViewportLayoutTests));
        await session.Dispatch(async () =>
        {
            using var fonts = new FontScaleService(new FixedAccessibility(fontScale));
            fonts.Initialize();
            var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
            var service = new ViewportTransactionService([]);
            var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            service.ReadResults.Enqueue(held.Task);
            var model = new TransactionListViewModel(null!, service, app.Localization, new FixedTime());
            var view = new TransactionListView { DataContext = model };
            var window = new Window { Width = width, Height = height, Content = view };
            var failure = new IOException("private-path-and-token-must-not-be-shown");
            var heldFailure = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            IReadOnlyList<TransactionDto> contentRows =
            [
                new(Guid.NewGuid(), Guid.NewGuid(), "Audit account", 120m, Currency.INR,
                    TransactionType.Expense, "food", "Food", null, new DateOnly(2026, 9, 30), [], false),
            ];
            Task? loading = null, filtered = null, content = null, failed = null, recovery = null, departure = null;
            var failures = new List<Exception>();
            try
            {
                window.Show();
                var count = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("QueryResultCountLabel"));
                Assert.False(count.IsVisible);
                loading = model.OnNavigatedToAsync();
                window.UpdateLayout();
                Assert.Same(held.Task, Assert.Single(service.OriginalTasks));
                Assert.False(count.IsVisible);
                Assert.True(Assert.IsType<TextBlock>(view.FindControl<TextBlock>("QueryLoadingText")).IsVisible);
                Assert.False(Assert.IsType<TextBlock>(view.FindControl<TextBlock>("QueryEmptyText")).IsVisible);
                Assert.False(Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TransactionListScrollViewer")).IsVisible);
                held.SetResult([]);
                await loading;
                window.UpdateLayout();
                Assert.True(Assert.IsType<TextBlock>(view.FindControl<TextBlock>("QueryEmptyText")).IsVisible);
                model.SelectedTypeFilter = model.TypeFilters.Single(x => x.TransactionType == TransactionType.Expense);
                filtered = model.ApplyFiltersCommand.ExecuteAsync(null);
                await filtered;
                window.UpdateLayout();
                Assert.True(Assert.IsType<StackPanel>(view.FindControl<StackPanel>("QueryNoMatchesPanel")).IsVisible);
                Assert.False(Assert.IsType<TextBlock>(view.FindControl<TextBlock>("QueryEmptyText")).IsVisible);
                service.ReadResults.Enqueue(Task.FromResult(contentRows));
                content = model.RefreshCommand.ExecuteAsync(null);
                await content;
                window.UpdateLayout();
                Assert.True(count.IsVisible);
                Assert.Equal("1 transaction", count.Text);
                model.SearchText = "unapplied draft stays here";
                service.ReadResults.Enqueue(heldFailure.Task);
                failed = model.RefreshCommand.ExecuteAsync(null);
                window.UpdateLayout();
                Assert.False(failed.IsCompleted);
                Assert.False(count.IsVisible);
                Assert.Equal("1 transaction", model.FilterResultLabel); // Retained history is hidden, not relabeled.
                heldFailure.SetException(failure);
                await failed;
                window.UpdateLayout();
                var error = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("QueryErrorText"));
                Assert.True(Assert.IsType<StackPanel>(view.FindControl<StackPanel>("QueryErrorPanel")).IsVisible);
                Assert.Equal("Transactions could not be loaded.", error.Text);
                Assert.False(count.IsVisible);
                Assert.Equal("1 transaction", model.FilterResultLabel);
                Assert.DoesNotContain(failure.Message, error.Text ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal("unapplied draft stays here", model.SearchText);
                var messages = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("QueryStateScrollViewer"));
                Assert.True(messages.Viewport.Height > 0);
                messages.Offset = new Vector(0, messages.Extent.Height);
                window.UpdateLayout();
                var refresh = Assert.IsType<Button>(view.FindControl<Button>("QueryRefreshButton"));
                Assert.Same(model.RefreshCommand, refresh.Command);
                AssertCenterInViewport(refresh, messages);
                service.ReadResults.Enqueue(Task.FromResult(contentRows));
                recovery = model.RefreshCommand.ExecuteAsync(null);
                await recovery;
                window.UpdateLayout();
                Assert.True(count.IsVisible);
                Assert.Equal("1 transaction", count.Text);
                Assert.False(Assert.IsType<StackPanel>(view.FindControl<StackPanel>("QueryErrorPanel")).IsVisible);
            }
            catch (Exception error) { failures.Add(error); }
            finally
            {
                held.TrySetResult([]);
                heldFailure.TrySetResult([]);
                try { departure = model.OnNavigatedFromAsync(); } catch (Exception error) { failures.Add(error); }
                try { window.Close(); } catch (Exception error) { failures.Add(error); }
                try { ResetFonts(); } catch (Exception error) { failures.Add(error); }
            }
            foreach (var task in service.OriginalTasks.Concat(new[] { loading, filtered, content, failed, recovery, departure })
                         .Where(task => task is not null).Distinct())
            {
                try { await task!; }
                catch (Exception error)
                {
                    if (ReferenceEquals(error, failure)) continue;
                    if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error);
                }
            }
            if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException("Query viewport observation and original cleanup.", failures);
            return true;
        }, CancellationToken.None);
    }

    private static (TransactionListView View, TransactionListViewModel Model) CreateView()
    {
        var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
        var transactions = Enumerable.Range(1, 6).Select(index => new TransactionDto(
            Guid.NewGuid(), Guid.NewGuid(), "Audit account",
            index == 1 ? 12345678901234567890.25m : index * 10m,
            Currency.INR, TransactionType.Expense, "audit",
            index == 1 ? LongCategory : $"Audit {index}", "Layout audit only",
            new DateOnly(2026, 9, 30), [], false)).ToArray();
        var service = new ViewportTransactionService(transactions);
        var model = new TransactionListViewModel(null!, service, app.Localization, new FixedTime());
        var originalLoad = model.OnNavigatedToAsync();
        Assert.True(originalLoad.IsCompletedSuccessfully); // All actual fixture reads return synchronously here.
        originalLoad.GetAwaiter().GetResult();
        Assert.True(model.HasCurrentQueryResults);
        Assert.Equal(6, Assert.Single(model.TransactionGroups).Transactions.Count);
        model.SearchText = "keep this filter draft";
        model.TransactionActionStatus = "Layout audit only";
        model.TransactionGroups[0].Transactions[0].VoidReason = "keep this row draft";
        return (new TransactionListView { DataContext = model }, model);
    }

    private sealed class ViewportTransactionService(IReadOnlyList<TransactionDto> rows) : ITransactionService
    {
        public Queue<Task<IReadOnlyList<TransactionDto>>> ReadResults { get; } = new();
        public List<Task> OriginalTasks { get; } = [];
        public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(DateOnly from, DateOnly to,
            Guid? accountId = null, TransactionType? type = null, string? category = null,
            string? searchText = null, CancellationToken ct = default)
        {
            var original = ReadResults.Count > 0 ? ReadResults.Dequeue() : Task.FromResult(rows);
            OriginalTasks.Add(original);
            return original;
        }
        public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Guid> AddAsync(Guid accountId, decimal amount, TransactionType type, string category,
            DateOnly date, string? note = null, Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null, IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task CorrectAsync(Guid id, Guid accountId, decimal amount, TransactionType type,
            string category, DateOnly date, string correctionReason, string? note = null,
            Guid? transferToAccountId = null, IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task VoidAsync(Guid id, string reason, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(DateOnly from,
            DateOnly to, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static void AssertCenterInViewport(Control control, ScrollViewer viewer)
    {
        var center = control.TranslatePoint(new Point(0, control.Bounds.Height / 2), viewer);
        Assert.True(center.HasValue);
        Assert.InRange(center.GetValueOrDefault().Y, 0, viewer.Viewport.Height);
    }

    private static void ResetFonts()
    {
        using var fonts = new FontScaleService(new FixedAccessibility(1));
        fonts.Initialize();
    }

    private sealed class FixedAccessibility(double scale) : IAccessibilityService
    {
        public double FontScale => scale;
        public event Action<double>? FontScaleChanged { add { } remove { } }
    }
}
