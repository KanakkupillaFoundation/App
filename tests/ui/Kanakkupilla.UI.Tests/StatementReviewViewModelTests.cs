using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class StatementReviewViewModelTests
{
    [Fact]
    public async Task CorrectedImportedFinancialEvidence_RemainsVisibleWithoutReviewMutations()
    {
        var queue = CreateQueue();
        var unavailable = queue.Items[0] with
        {
            IsReviewEligible = false,
            UnavailableReason = "The current amount was manually corrected.",
        };
        var service = new RecordingReviewService(queue with { Items = [unavailable] });
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        var item = Assert.Single(viewModel.Items);
        item.LabelsText = "changed";
        item.IsSelected = true;
        await item.ApplyCommand.ExecuteAsync(item);
        await item.DismissCommand.ExecuteAsync(item);
        await viewModel.ApplyBulkCommand.ExecuteAsync(null);

        Assert.False(item.HasSuggestion);
        Assert.False(item.CanApply);
        Assert.False(item.CanDismiss);
        Assert.False(viewModel.CanApplyBulk);
        Assert.Contains("manually corrected", item.UnavailableReason, StringComparison.Ordinal);
        Assert.StartsWith("Imported source:", item.AccountAndDate, StringComparison.Ordinal);
        Assert.Null(service.LastApply);
        Assert.Null(service.DismissedRowId);
        Assert.Null(service.LastBulk);
    }

    [Fact]
    public async Task Navigation_ExposesLocalReasonsSuggestionsHistoryAndAliases()
    {
        var service = new RecordingReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(2, viewModel.Items.Count);
        Assert.Contains("2 imported", viewModel.QueueSummary, StringComparison.Ordinal);
        Assert.True(viewModel.Items[0].HasSuggestion);
        Assert.Contains("complete phrase", viewModel.Items[0].MatchReason, StringComparison.Ordinal);
        Assert.False(viewModel.Items[1].HasSuggestion);
        Assert.True(viewModel.HasHistory);
        Assert.True(viewModel.CanUndoLatest);
        Assert.True(viewModel.HasAliases);

        viewModel.Items[0].IsSelected = true;

        Assert.True(viewModel.CanApplyBulk);
    }

    [Fact]
    public async Task IndividualApply_RequiresTwoStagesAndCarriesExplicitAliasChoice()
    {
        var service = new RecordingReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        var item = viewModel.Items[0];
        item.SaveAlias = true;
        item.AliasText = "Fresh Market";
        item.LabelsText = "family, weekly";

        await item.ApplyCommand.ExecuteAsync(item);

        Assert.Null(service.LastApply);
        Assert.True(item.IsApplyConfirmationPending);
        Assert.Contains("then confirm", viewModel.StatusText, StringComparison.Ordinal);

        await item.ApplyCommand.ExecuteAsync(item);

        Assert.NotNull(service.LastApply);
        Assert.Equal(item.StatementImportRowId, service.LastApply!.StatementImportRowId);
        Assert.Equal("groceries", service.LastApply.Category);
        Assert.Equal(["family", "weekly"], service.LastApply.Labels);
        Assert.True(service.LastApply.SaveAlias);
        Assert.Equal("Fresh Market", service.LastApply.AliasText);
        Assert.Contains("append-only", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BulkApply_RequiresTwoStagesAndIncludesOnlySelectedSuggestions()
    {
        var service = new RecordingReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        viewModel.Items[0].IsSelected = true;
        viewModel.Items[1].IsSelected = true;

        await viewModel.ApplyBulkCommand.ExecuteAsync(null);

        Assert.Null(service.LastBulk);
        Assert.True(viewModel.IsBulkConfirmationPending);

        await viewModel.ApplyBulkCommand.ExecuteAsync(null);

        Assert.Equal([viewModel.Items[0].StatementImportRowId], service.LastBulk);
        Assert.Contains("Applied 1", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DismissAndUndoRemainExplicitCommands()
    {
        var service = new RecordingReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        var item = viewModel.Items[1];

        await item.DismissCommand.ExecuteAsync(item);
        Assert.Null(service.DismissedRowId);
        Assert.True(item.IsDismissConfirmationPending);

        await item.DismissCommand.ExecuteAsync(item);
        Assert.Equal(item.StatementImportRowId, service.DismissedRowId);

        await viewModel.UndoLatestCommand.ExecuteAsync(null);
        Assert.Equal(1, service.UndoCount);
    }

    [Theory]
    [InlineData("apply", "throw")]
    [InlineData("apply", "leave")]
    [InlineData("apply", "reenter")]
    [InlineData("dismiss", "throw")]
    [InlineData("dismiss", "leave")]
    [InlineData("dismiss", "reenter")]
    [InlineData("bulk", "throw")]
    [InlineData("bulk", "leave")]
    [InlineData("bulk", "reenter")]
    [InlineData("undo", "throw")]
    [InlineData("undo", "leave")]
    [InlineData("undo", "reenter")]
    [InlineData("alias", "throw")]
    [InlineData("alias", "leave")]
    [InlineData("alias", "reenter")]
    public async Task MutationBusyCallback_RefusesOldVisitAndReleasesGate(string route, string callback)
    {
        var service = new CallbackReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        var armed = false;
        Task? reentry = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(viewModel.IsLoading) || !viewModel.IsLoading) return;
            armed = false;
            if (callback == "throw") throw new InvalidOperationException("review busy callback failed");
            tasks.Add(viewModel.OnNavigatedFromAsync());
            if (callback == "reenter")
            {
                service.HoldNextLoad = true;
                reentry = viewModel.OnNavigatedToAsync();
                tasks.Add(reentry);
            }
        };
        viewModel.PropertyChanged += handler;
        try
        {
            var initial = viewModel.OnNavigatedToAsync();
            tasks.Add(initial);
            await initial.WaitAsync(TimeSpan.FromSeconds(2));
            var invoke = await PrepareReviewRouteAsync(viewModel, route, tasks);
            armed = true;
            var command = invoke();
            tasks.Add(command);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Empty(service.Routes);
            if (callback == "throw")
                Assert.Equal("review busy callback failed", viewModel.StatusText);
            if (callback == "reenter")
            {
                await service.LoadEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(viewModel.IsLoading);
                Assert.False(service.LoadTask.IsCompleted);
                service.ReleaseLoad();
                await Assert.IsAssignableFrom<Task>(reentry).WaitAsync(TimeSpan.FromSeconds(2));
            }
            else if (callback == "leave")
            {
                var entry = viewModel.OnNavigatedToAsync();
                tasks.Add(entry);
                await entry.WaitAsync(TimeSpan.FromSeconds(2));
            }
            Assert.False(viewModel.IsLoading);

            service.ReleaseMutation();
            var retryInvoke = await PrepareReviewRouteAsync(viewModel, route, tasks);
            var retry = retryInvoke();
            tasks.Add(retry);
            await retry.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(route, Assert.Single(service.Routes));
            AssertReviewRouteArguments(service, route);
            Assert.False(viewModel.IsLoading);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            viewModel.PropertyChanged -= handler;
            service.ReleaseMutation();
            service.ReleaseLoad();
            tasks.AddRange(service.Children);
            if (service.EnteredLoad is not null) tasks.Add(service.EnteredLoad);
            Exception? departureFailure = null;
            try
            {
                var cleanupDeparture = viewModel.OnNavigatedFromAsync();
                tasks.Add(cleanupDeparture);
            }
            catch (Exception failure) { departureFailure = failure; }
            await SettleReviewTasksAsync(tasks, observation, null, failures);
            if (departureFailure is not null) AddReviewFailure(failures, departureFailure, observation);
        }
        ThrowReviewFailures(observation, failures);
    }

    [Theory]
    [InlineData("apply")]
    [InlineData("dismiss")]
    [InlineData("bulk")]
    [InlineData("undo")]
    [InlineData("alias")]
    public async Task MutationSuccessfulCallback_OwnsEnteredChildAndOriginalReload(string route)
    {
        var service = new CallbackReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        var notifications = 0;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.IsLoading) && viewModel.IsLoading) ++notifications;
        };
        try
        {
            var initial = viewModel.OnNavigatedToAsync();
            tasks.Add(initial);
            await initial.WaitAsync(TimeSpan.FromSeconds(2));
            var invoke = await PrepareReviewRouteAsync(viewModel, route, tasks);
            viewModel.PropertyChanged += handler;
            var command = invoke();
            tasks.Add(command);
            await service.MutationEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, notifications);
            Assert.True(viewModel.IsLoading);
            Assert.False(command.IsCompleted);
            Assert.Same(service.MutationTask, service.EnteredChild);
            AssertReviewRouteArguments(service, route);
            service.ReleaseMutation();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(2, service.QueueCalls);
            Assert.False(viewModel.IsLoading);
            Assert.False(string.IsNullOrEmpty(viewModel.StatusText));
            var retryInvoke = await PrepareReviewRouteAsync(viewModel, route, tasks);
            var retry = retryInvoke();
            tasks.Add(retry);
            await retry.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(new[] { route, route }, service.Routes);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            viewModel.PropertyChanged -= handler;
            service.ReleaseMutation();
            service.ReleaseLoad();
            tasks.AddRange(service.Children);
            if (service.EnteredLoad is not null) tasks.Add(service.EnteredLoad);
            Exception? departureFailure = null;
            try
            {
                var cleanupDeparture = viewModel.OnNavigatedFromAsync();
                tasks.Add(cleanupDeparture);
            }
            catch (Exception failure) { departureFailure = failure; }
            await SettleReviewTasksAsync(tasks, observation, null, failures);
            if (departureFailure is not null) AddReviewFailure(failures, departureFailure, observation);
        }
        ThrowReviewFailures(observation, failures);
    }

    [Fact]
    public async Task EnteredMutationFailure_SettlesAfterDepartureWithoutOverwritingNewLoad()
    {
        var service = new CallbackReviewService(CreateQueue());
        var viewModel = new StatementReviewViewModel(new StubNavigationService(), service);
        var tasks = new List<Task>();
        var childFailure = new InvalidOperationException("old review child failed");
        Exception? observation = null;
        var failures = new List<Exception>();
        try
        {
            var initial = viewModel.OnNavigatedToAsync();
            tasks.Add(initial);
            await initial.WaitAsync(TimeSpan.FromSeconds(2));
            var invoke = await PrepareReviewRouteAsync(viewModel, "apply", tasks);
            var command = invoke();
            tasks.Add(command);
            await service.MutationEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var departure = viewModel.OnNavigatedFromAsync();
            tasks.Add(departure);
            await departure;
            service.HoldNextLoad = true;
            var entry = viewModel.OnNavigatedToAsync();
            tasks.Add(entry);
            Assert.False(command.IsCompleted);
            service.ReleaseMutation(childFailure);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            await service.LoadEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(service.MutationTask.IsCompleted);
            Assert.Same(service.MutationTask, service.EnteredChild);
            Assert.True(viewModel.IsLoading);
            Assert.False(entry.IsCompleted);
            Assert.Equal(string.Empty, viewModel.StatusText);
            Assert.Equal(2, service.QueueCalls);
            AssertReviewRouteArguments(service, "apply");
            service.ReleaseLoad();
            await entry.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(viewModel.IsLoading);
            Assert.Equal(string.Empty, viewModel.StatusText);
            Assert.Equal(2, viewModel.Items.Count);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            service.ReleaseMutation(childFailure);
            service.ReleaseLoad();
            tasks.AddRange(service.Children);
            if (service.EnteredLoad is not null) tasks.Add(service.EnteredLoad);
            Exception? departureFailure = null;
            try
            {
                var cleanupDeparture = viewModel.OnNavigatedFromAsync();
                tasks.Add(cleanupDeparture);
            }
            catch (Exception failure) { departureFailure = failure; }
            await SettleReviewTasksAsync(tasks, observation, childFailure, failures);
            if (departureFailure is not null) AddReviewFailure(failures, departureFailure, observation);
        }
        ThrowReviewFailures(observation, failures);
    }

    private static async Task<Func<Task>> PrepareReviewRouteAsync(
        StatementReviewViewModel viewModel, string route, List<Task> tasks)
    {
        var item = viewModel.Items[0];
        switch (route)
        {
            case "apply":
                item.SaveAlias = true;
                item.AliasText = "Fresh Market";
                item.LabelsText = "family, weekly";
                var applyConfirmation = item.ApplyCommand.ExecuteAsync(item);
                tasks.Add(applyConfirmation);
                await applyConfirmation.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(item.IsApplyConfirmationPending);
                return () => item.ApplyCommand.ExecuteAsync(item);
            case "dismiss":
                var dismissConfirmation = item.DismissCommand.ExecuteAsync(item);
                tasks.Add(dismissConfirmation);
                await dismissConfirmation.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(item.IsDismissConfirmationPending);
                return () => item.DismissCommand.ExecuteAsync(item);
            case "bulk":
                item.IsSelected = true;
                var bulkConfirmation = viewModel.ApplyBulkCommand.ExecuteAsync(null);
                tasks.Add(bulkConfirmation);
                await bulkConfirmation.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(viewModel.IsBulkConfirmationPending);
                return () => viewModel.ApplyBulkCommand.ExecuteAsync(null);
            case "undo": return () => viewModel.UndoLatestCommand.ExecuteAsync(null);
            case "alias":
                var alias = Assert.Single(viewModel.Aliases);
                return () => alias.ToggleCommand.ExecuteAsync(alias);
            default: throw new ArgumentOutOfRangeException(nameof(route));
        }
    }

    private static void AssertReviewRouteArguments(CallbackReviewService service, string route)
    {
        Assert.All(service.MutationTokens, token => Assert.Equal(default(CancellationToken), token));
        switch (route)
        {
            case "apply":
                var request = Assert.IsType<StatementReviewApplyRequest>(service.LastApply);
                Assert.Equal(service.Queue.Items[0].StatementImportRowId, request.StatementImportRowId);
                Assert.Equal("groceries", request.Category);
                Assert.Equal(new[] { "family", "weekly" }, request.Labels);
                Assert.True(request.SaveAlias);
                Assert.Equal("Fresh Market", request.AliasText);
                break;
            case "dismiss": Assert.Equal(service.Queue.Items[0].StatementImportRowId, service.DismissedRow); break;
            case "bulk": Assert.Equal(new[] { service.Queue.Items[0].StatementImportRowId }, service.BulkRows); break;
            case "undo": Assert.True(service.UndoEntered); break;
            case "alias":
                Assert.Equal(service.Queue.Aliases[0].Id, service.AliasId);
                Assert.False(service.AliasActive);
                break;
        }
    }

    private static async Task SettleReviewTasksAsync(
        IEnumerable<Task> tasks, Exception? observation, Exception? expectedChildFailure, List<Exception> failures)
    {
        var distinct = new List<Task>();
        foreach (var task in tasks)
            if (!distinct.Any(prior => ReferenceEquals(prior, task))) distinct.Add(task);
        foreach (var task in distinct)
        {
            try { await task; }
            catch (Exception failure)
            {
                if (observation is not null || !ReferenceEquals(failure, expectedChildFailure))
                    AddReviewFailure(failures, failure, observation);
            }
        }
    }

    private static void AddReviewFailure(List<Exception> failures, Exception failure, Exception? observation)
    {
        if (!ReferenceEquals(failure, observation) && !failures.Any(prior => ReferenceEquals(prior, failure)))
            failures.Add(failure);
    }

    private static void ThrowReviewFailures(Exception? observation, List<Exception> failures)
    {
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private sealed class CallbackReviewService(StatementReviewQueueDto queue) : IStatementReviewService
    {
        private readonly TaskCompletionSource _mutation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<StatementReviewQueueDto> _load = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _holdMutation = true;
        public StatementReviewQueueDto Queue => queue;
        public List<string> Routes { get; } = new();
        public List<Task> Children { get; } = new();
        public List<CancellationToken> MutationTokens { get; } = new();
        public TaskCompletionSource MutationEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource LoadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task MutationTask => _mutation.Task;
        public Task<StatementReviewQueueDto> LoadTask => _load.Task;
        public Task? EnteredChild { get; private set; }
        public Task? EnteredLoad { get; private set; }
        public bool HoldNextLoad { get; set; }
        public int QueueCalls { get; private set; }
        public StatementReviewApplyRequest? LastApply { get; private set; }
        public IReadOnlyList<Guid>? BulkRows { get; private set; }
        public Guid? DismissedRow { get; private set; }
        public bool UndoEntered { get; private set; }
        public Guid? AliasId { get; private set; }
        public bool AliasActive { get; private set; }

        public Task<StatementReviewQueueDto> GetQueueAsync(string? searchText = null, int limit = 100, CancellationToken ct = default)
        {
            ++QueueCalls;
            if (!HoldNextLoad) return Task.FromResult(queue);
            HoldNextLoad = false;
            EnteredLoad = _load.Task;
            LoadEntered.TrySetResult();
            return _load.Task;
        }
        private Task Enter(string route, CancellationToken ct)
        {
            Routes.Add(route);
            MutationTokens.Add(ct);
            var task = _holdMutation ? _mutation.Task : Task.CompletedTask;
            EnteredChild = task;
            Children.Add(task);
            MutationEntered.TrySetResult();
            return task;
        }
        public Task ApplyAsync(StatementReviewApplyRequest request, CancellationToken ct = default)
        { LastApply = request; return Enter("apply", ct); }
        public Task ApplySuggestedBulkAsync(IReadOnlyList<Guid> statementImportRowIds, CancellationToken ct = default)
        { BulkRows = statementImportRowIds; return Enter("bulk", ct); }
        public Task DismissAsync(Guid statementImportRowId, CancellationToken ct = default)
        { DismissedRow = statementImportRowId; return Enter("dismiss", ct); }
        public Task UndoLatestAsync(CancellationToken ct = default)
        { UndoEntered = true; return Enter("undo", ct); }
        public Task SetAliasActiveAsync(Guid aliasId, bool isActive, CancellationToken ct = default)
        { AliasId = aliasId; AliasActive = isActive; return Enter("alias", ct); }
        public void ReleaseMutation(Exception? failure = null)
        {
            _holdMutation = false;
            if (failure is null) _mutation.TrySetResult(); else _mutation.TrySetException(failure);
        }
        public void ReleaseLoad() => _load.TrySetResult(queue);
    }

    private static StatementReviewQueueDto CreateQueue()
    {
        var suggestedId = Guid.NewGuid();
        var manualId = Guid.NewGuid();
        var aliasId = Guid.NewGuid();
        var now = new DateTime(2026, 8, 2, 12, 0, 0, DateTimeKind.Utc);
        return new StatementReviewQueueDto(
            2,
            [
                new StatementReviewItemDto(
                    suggestedId,
                    Guid.NewGuid(),
                    "Main",
                    new DateOnly(2026, 8, 2),
                    TransactionType.Expense,
                    25m,
                    Currency.INR,
                    "FIT-2",
                    "UPI Fresh Market Kochi",
                    "other",
                    "Other",
                    [],
                    aliasId,
                    "Fresh Market",
                    "groceries",
                    "Groceries",
                    ["family"],
                    "Local alias 'Fresh Market' matched as a complete phrase in the statement description.",
                    false),
                new StatementReviewItemDto(
                    manualId,
                    Guid.NewGuid(),
                    "Main",
                    new DateOnly(2026, 8, 1),
                    TransactionType.Expense,
                    10m,
                    Currency.INR,
                    "FIT-1",
                    "Unknown shop",
                    "other",
                    "Other",
                    [],
                    null,
                    null,
                    null,
                    null,
                    [],
                    "No active local alias matched this statement description.",
                    false),
            ],
            [
                new StatementReviewDecisionDto(
                    Guid.NewGuid(),
                    suggestedId,
                    Guid.NewGuid(),
                    StatementReviewAction.Applied,
                    "OLD-1",
                    "Fresh Market",
                    "other",
                    [],
                    "groceries",
                    ["family"],
                    "Local alias matched.",
                    now,
                    true),
            ],
            [
                new MerchantAliasDto(
                    aliasId,
                    TransactionType.Expense,
                    "Fresh Market",
                    "groceries",
                    "Groceries",
                    ["family"],
                    true,
                    now),
            ]);
    }

    private sealed class RecordingReviewService(StatementReviewQueueDto queue) : IStatementReviewService
    {
        public StatementReviewApplyRequest? LastApply { get; private set; }
        public IReadOnlyList<Guid>? LastBulk { get; private set; }
        public Guid? DismissedRowId { get; private set; }
        public int UndoCount { get; private set; }

        public Task<StatementReviewQueueDto> GetQueueAsync(
            string? searchText = null,
            int limit = 100,
            CancellationToken ct = default)
            => Task.FromResult(queue);

        public Task ApplyAsync(StatementReviewApplyRequest request, CancellationToken ct = default)
        {
            LastApply = request;
            return Task.CompletedTask;
        }

        public Task ApplySuggestedBulkAsync(
            IReadOnlyList<Guid> statementImportRowIds,
            CancellationToken ct = default)
        {
            LastBulk = statementImportRowIds;
            return Task.CompletedTask;
        }

        public Task DismissAsync(Guid statementImportRowId, CancellationToken ct = default)
        {
            DismissedRowId = statementImportRowId;
            return Task.CompletedTask;
        }

        public Task UndoLatestAsync(CancellationToken ct = default)
        {
            UndoCount++;
            return Task.CompletedTask;
        }

        public Task SetAliasActiveAsync(Guid aliasId, bool isActive, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class StubNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => true;
        public bool CanHandleBackRequest => true;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => true;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { }
    }
}
