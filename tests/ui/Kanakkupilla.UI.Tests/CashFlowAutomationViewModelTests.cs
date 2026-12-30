using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class CashFlowAutomationViewModelTests
{
    [Fact]
    public async Task Navigation_LoadsRulesSuggestionsAuditAndTransparentMetric()
    {
        var service = new RecordingAutomationService();
        var viewModel = CreateViewModel(service);

        await viewModel.OnNavigatedToAsync();

        Assert.Single(viewModel.AccountChoices);
        Assert.Single(viewModel.Rules);
        Assert.Single(viewModel.Suggestions);
        Assert.Single(viewModel.AuditHistory);
        Assert.Equal("24 min", viewModel.TimeReclaimedText);
        Assert.Contains("x 8 estimated minutes", viewModel.TimeFormulaText);
        Assert.Contains("does not move money", viewModel.Suggestions[0].Suggestion.Explanation);
    }

    [Fact]
    public async Task AddRuleCommand_ValidatesAndSubmitsConfirmationOnlyRule()
    {
        var service = new RecordingAutomationService();
        var viewModel = CreateViewModel(service);
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "2,500";
        viewModel.SelectedCategory = viewModel.CategoryChoices.Single(choice => choice.Key == "rent");
        viewModel.DayOfMonthText = "7";

        await viewModel.AddRuleCommand.ExecuteAsync(null);

        var createdRule = Assert.IsType<CashFlowRuleSetupDto>(service.CreatedRule);
        Assert.Equal(2500m, createdRule.Amount);
        Assert.Equal("rent", createdRule.Category);
        Assert.Equal(7, createdRule.DayOfMonth);
        Assert.Contains("Confirmation-only", viewModel.StatusText);

        viewModel.SelectedFrequency = viewModel.FrequencyChoices[0];
        Assert.False(viewModel.IsDayOfMonthVisible);

        viewModel.AmountText = "0";
        await viewModel.AddRuleCommand.ExecuteAsync(null);
        Assert.Equal("Enter an amount greater than zero.", viewModel.StatusText);
    }

    [Fact]
    public async Task ItemCommands_ConfirmToggleAndUndoThroughService()
    {
        var service = new RecordingAutomationService();
        var viewModel = CreateViewModel(service);
        await viewModel.OnNavigatedToAsync();

        await viewModel.Suggestions[0].ConfirmCommand.ExecuteAsync(null);
        await viewModel.Rules[0].ToggleCommand.ExecuteAsync(null);
        await viewModel.AuditHistory[0].UndoCommand.ExecuteAsync(null);

        Assert.True(service.Confirmed);
        Assert.True(service.Toggled);
        Assert.True(service.Undone);
    }

    [Theory]
    [InlineData("add", "throw")]
    [InlineData("add", "leave")]
    [InlineData("add", "reenter")]
    [InlineData("toggle", "throw")]
    [InlineData("toggle", "leave")]
    [InlineData("toggle", "reenter")]
    [InlineData("confirm", "throw")]
    [InlineData("confirm", "leave")]
    [InlineData("confirm", "reenter")]
    [InlineData("undo", "throw")]
    [InlineData("undo", "leave")]
    [InlineData("undo", "reenter")]
    public async Task ActionBusyCallback_RefusesOldVisitAndReleasesGate(string route, string callback)
    {
        var service = new CallbackAutomationService();
        var viewModel = CreateCallbackAutomationViewModel(service);
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        var armed = false;
        Task? reentry = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(viewModel.IsLoading) || !viewModel.IsLoading) return;
            armed = false;
            if (callback == "throw") throw new InvalidOperationException("automation busy callback failed");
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
            var invoke = PrepareAutomationRoute(viewModel, route);
            armed = true;
            var command = invoke();
            tasks.Add(command);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Empty(service.Routes);
            if (callback == "throw")
                Assert.Equal("automation busy callback failed", viewModel.StatusText);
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
            var retry = PrepareAutomationRoute(viewModel, route)();
            tasks.Add(retry);
            await retry.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(route, Assert.Single(service.Routes));
            AssertAutomationRouteArguments(service, route);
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
            await SettleAutomationTasksAsync(tasks, observation, failures);
            if (departureFailure is not null) AddAutomationFailure(failures, departureFailure, observation);
        }
        ThrowAutomationFailures(observation, failures);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("toggle")]
    [InlineData("confirm")]
    [InlineData("undo")]
    public async Task ActionSuccessfulCallback_OwnsTypedChildAndOriginalReload(string route)
    {
        var service = new CallbackAutomationService();
        var viewModel = CreateCallbackAutomationViewModel(service);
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
            var invoke = PrepareAutomationRoute(viewModel, route);
            viewModel.PropertyChanged += handler;
            var command = invoke();
            tasks.Add(command);
            await service.MutationEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, notifications);
            Assert.True(viewModel.IsLoading);
            Assert.False(command.IsCompleted);
            Assert.Same(route is "add" or "confirm" ? service.IdentifierTask : service.VoidTask, service.EnteredChild);
            AssertAutomationRouteArguments(service, route);
            service.ReleaseMutation();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            if (route is "add" or "confirm")
                Assert.Equal(service.IdentifierResult, await service.IdentifierTask.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(2, service.SummaryCalls);
            Assert.False(viewModel.IsLoading);
            Assert.False(string.IsNullOrEmpty(viewModel.StatusText));
            var retry = PrepareAutomationRoute(viewModel, route)();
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
            await SettleAutomationTasksAsync(tasks, observation, failures);
            if (departureFailure is not null) AddAutomationFailure(failures, departureFailure, observation);
        }
        ThrowAutomationFailures(observation, failures);
    }

    [Fact]
    public async Task EnteredGuidAction_SettlesAfterDepartureWithoutOverwritingNewLoad()
    {
        var service = new CallbackAutomationService();
        var viewModel = CreateCallbackAutomationViewModel(service);
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        try
        {
            var initial = viewModel.OnNavigatedToAsync();
            tasks.Add(initial);
            await initial.WaitAsync(TimeSpan.FromSeconds(2));
            var command = PrepareAutomationRoute(viewModel, "add")();
            tasks.Add(command);
            await service.MutationEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var departure = viewModel.OnNavigatedFromAsync();
            tasks.Add(departure);
            await departure;
            service.HoldNextLoad = true;
            var entry = viewModel.OnNavigatedToAsync();
            tasks.Add(entry);
            Assert.False(command.IsCompleted);
            service.ReleaseMutation();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            await service.LoadEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(service.Summary.Rules[0].Id, await service.IdentifierTask.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Same(service.IdentifierTask, service.EnteredChild);
            Assert.True(viewModel.IsLoading);
            Assert.False(entry.IsCompleted);
            Assert.Equal(string.Empty, viewModel.StatusText);
            Assert.Equal(string.Empty, viewModel.NoteText);
            Assert.Equal(2, service.SummaryCalls);
            AssertAutomationRouteArguments(service, "add");
            service.ReleaseLoad();
            await entry.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(viewModel.IsLoading);
            Assert.Equal(string.Empty, viewModel.StatusText);
            Assert.Single(viewModel.Rules);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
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
            await SettleAutomationTasksAsync(tasks, observation, failures);
            if (departureFailure is not null) AddAutomationFailure(failures, departureFailure, observation);
        }
        ThrowAutomationFailures(observation, failures);
    }

    private static CashFlowAutomationViewModel CreateCallbackAutomationViewModel(CallbackAutomationService service)
        => new(service, new StubAccountService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 19, 10, 0, 0, TimeSpan.Zero)));

    private static Func<Task> PrepareAutomationRoute(CashFlowAutomationViewModel viewModel, string route)
    {
        switch (route)
        {
            case "add":
                viewModel.AmountText = "2,500";
                viewModel.SelectedCategory = viewModel.CategoryChoices.Single(choice => choice.Key == "rent");
                viewModel.DayOfMonthText = "7";
                viewModel.NoteText = " home ";
                return () => viewModel.AddRuleCommand.ExecuteAsync(null);
            case "toggle": return () => viewModel.Rules[0].ToggleCommand.ExecuteAsync(null);
            case "confirm": return () => viewModel.Suggestions[0].ConfirmCommand.ExecuteAsync(null);
            case "undo": return () => viewModel.AuditHistory[0].UndoCommand.ExecuteAsync(null);
            default: throw new ArgumentOutOfRangeException(nameof(route));
        }
    }

    private static void AssertAutomationRouteArguments(CallbackAutomationService service, string route)
    {
        Assert.All(service.MutationTokens, token => Assert.Equal(default(CancellationToken), token));
        switch (route)
        {
            case "add":
                var setup = Assert.IsType<CashFlowRuleSetupDto>(service.CreatedRule);
                Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), setup.AccountId);
                Assert.Equal(2500m, setup.Amount);
                Assert.Equal(TransactionType.Expense, setup.TransactionType);
                Assert.Equal("rent", setup.Category);
                Assert.Equal(Frequency.Monthly, setup.Frequency);
                Assert.Equal(new DateOnly(2026, 7, 19), setup.StartDate);
                Assert.Equal("home", setup.Note);
                Assert.Equal(7, setup.DayOfMonth);
                Assert.Null(setup.EndDate);
                break;
            case "toggle":
                Assert.Equal(service.Summary.Rules[0].Id, service.ToggledRule);
                Assert.False(service.RuleEnabled);
                break;
            case "confirm":
                Assert.Equal(service.Summary.Suggestions[0].RuleId, service.ConfirmedRule);
                Assert.Equal(service.Summary.Suggestions[0].OccurrenceDate, service.ConfirmedDate);
                break;
            case "undo": Assert.Equal(service.Summary.AuditHistory[0].TransactionId, service.UndoneTransaction); break;
        }
    }

    private static async Task SettleAutomationTasksAsync(IEnumerable<Task> tasks, Exception? observation, List<Exception> failures)
    {
        var distinct = new List<Task>();
        foreach (var task in tasks)
            if (!distinct.Any(prior => ReferenceEquals(prior, task))) distinct.Add(task);
        foreach (var task in distinct)
        {
            try { await task; }
            catch (Exception failure) { AddAutomationFailure(failures, failure, observation); }
        }
    }

    private static void AddAutomationFailure(List<Exception> failures, Exception failure, Exception? observation)
    {
        if (!ReferenceEquals(failure, observation) && !failures.Any(prior => ReferenceEquals(prior, failure)))
            failures.Add(failure);
    }

    private static void ThrowAutomationFailures(Exception? observation, List<Exception> failures)
    {
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private sealed class CallbackAutomationService : ICashFlowAutomationService
    {
        private readonly TaskCompletionSource _voidChild = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<Guid> _identifierChild = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<CashFlowAutomationSummaryDto> _load = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _holdMutation = true;
        public CashFlowAutomationSummaryDto Summary { get; }
        public List<string> Routes { get; } = new();
        public List<Task> Children { get; } = new();
        public List<CancellationToken> MutationTokens { get; } = new();
        public TaskCompletionSource MutationEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource LoadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task VoidTask => _voidChild.Task;
        public Task<Guid> IdentifierTask => _identifierChild.Task;
        public Task<CashFlowAutomationSummaryDto> LoadTask => _load.Task;
        public Guid IdentifierResult { get; private set; }
        public Task? EnteredChild { get; private set; }
        public Task? EnteredLoad { get; private set; }
        public bool HoldNextLoad { get; set; }
        public int SummaryCalls { get; private set; }
        public CashFlowRuleSetupDto? CreatedRule { get; private set; }
        public Guid? ToggledRule { get; private set; }
        public bool RuleEnabled { get; private set; }
        public Guid? ConfirmedRule { get; private set; }
        public DateOnly? ConfirmedDate { get; private set; }
        public Guid? UndoneTransaction { get; private set; }

        public CallbackAutomationService()
        {
            var ruleId = Guid.NewGuid();
            var transactionId = Guid.NewGuid();
            Summary = new CashFlowAutomationSummaryDto(
                [new CashFlowRuleDto(ruleId, "Main", 1500m, Currency.INR, TransactionType.Expense,
                    "utilities", "Monthly on day 1", "Active account and due date",
                    "Record locally. No bank payment is initiated.", true, new DateOnly(2026, 7, 1))],
                [new CashFlowSuggestionDto(ruleId, new DateOnly(2026, 7, 1), "Main", 1500m, Currency.INR,
                    TransactionType.Expense, "utilities", "Confirm to record locally; this does not move money.")],
                [new CashFlowAuditDto(Guid.NewGuid(), "Confirmed", "Recorded after confirmation.",
                    new DateTime(2026, 7, 19, 4, 30, 0, DateTimeKind.Utc), transactionId, true)],
                new TimeReclaimedDto(3, 24, 0.4m, "3 handled event(s) x 8 estimated minutes", "Confirming adds one; undoing removes one."));
        }
        public Task<CashFlowAutomationSummaryDto> GetSummaryAsync(DateOnly throughDate, CancellationToken ct = default)
        {
            ++SummaryCalls;
            if (!HoldNextLoad) return Task.FromResult(Summary);
            HoldNextLoad = false;
            EnteredLoad = _load.Task;
            LoadEntered.TrySetResult();
            return _load.Task;
        }
        private void Retain(string route, CancellationToken ct, Task task)
        {
            Routes.Add(route);
            MutationTokens.Add(ct);
            EnteredChild = task;
            Children.Add(task);
            MutationEntered.TrySetResult();
        }
        public Task<Guid> CreateRuleAsync(CashFlowRuleSetupDto setup, CancellationToken ct = default)
        {
            CreatedRule = setup;
            IdentifierResult = Summary.Rules[0].Id;
            var task = _holdMutation ? _identifierChild.Task : Task.FromResult(IdentifierResult);
            Retain("add", ct, task);
            return task;
        }
        public Task SetRuleEnabledAsync(Guid ruleId, bool isEnabled, CancellationToken ct = default)
        {
            ToggledRule = ruleId;
            RuleEnabled = isEnabled;
            var task = _holdMutation ? _voidChild.Task : Task.CompletedTask;
            Retain("toggle", ct, task);
            return task;
        }
        public Task<Guid> ConfirmSuggestionAsync(Guid ruleId, DateOnly occurrenceDate, CancellationToken ct = default)
        {
            ConfirmedRule = ruleId;
            ConfirmedDate = occurrenceDate;
            IdentifierResult = Summary.AuditHistory[0].TransactionId!.Value;
            var task = _holdMutation ? _identifierChild.Task : Task.FromResult(IdentifierResult);
            Retain("confirm", ct, task);
            return task;
        }
        public Task UndoConfirmedOccurrenceAsync(Guid transactionId, CancellationToken ct = default)
        {
            UndoneTransaction = transactionId;
            var task = _holdMutation ? _voidChild.Task : Task.CompletedTask;
            Retain("undo", ct, task);
            return task;
        }
        public void ReleaseMutation()
        {
            _holdMutation = false;
            _voidChild.TrySetResult();
            _identifierChild.TrySetResult(IdentifierResult);
        }
        public void ReleaseLoad() => _load.TrySetResult(Summary);
    }

    private static CashFlowAutomationViewModel CreateViewModel(
        RecordingAutomationService service)
        => new(
            service,
            new StubAccountService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 19, 10, 0, 0, TimeSpan.Zero)));

    private sealed class RecordingAutomationService : ICashFlowAutomationService
    {
        private readonly Guid _ruleId = Guid.NewGuid();
        private readonly Guid _transactionId = Guid.NewGuid();

        public CashFlowRuleSetupDto? CreatedRule { get; private set; }
        public bool Confirmed { get; private set; }
        public bool Toggled { get; private set; }
        public bool Undone { get; private set; }

        public Task<CashFlowAutomationSummaryDto> GetSummaryAsync(
            DateOnly throughDate,
            CancellationToken ct = default)
        {
            var rule = new CashFlowRuleDto(
                _ruleId,
                "Main",
                1500m,
                Currency.INR,
                TransactionType.Expense,
                "utilities",
                "Monthly on day 1",
                "Active account and due date",
                "Record locally. No bank payment is initiated.",
                true,
                new DateOnly(2026, 7, 1));
            var suggestion = new CashFlowSuggestionDto(
                _ruleId,
                new DateOnly(2026, 7, 1),
                "Main",
                1500m,
                Currency.INR,
                TransactionType.Expense,
                "utilities",
                "Confirm to record locally; this does not move money.");
            var audit = new CashFlowAuditDto(
                Guid.NewGuid(),
                "Confirmed",
                "Recorded after confirmation.",
                new DateTime(2026, 7, 19, 4, 30, 0, DateTimeKind.Utc),
                _transactionId,
                true);
            return Task.FromResult(new CashFlowAutomationSummaryDto(
                [rule],
                [suggestion],
                [audit],
                new TimeReclaimedDto(
                    3,
                    24,
                    0.4m,
                    "3 handled event(s) x 8 estimated minutes",
                    "Confirming adds one; undoing removes one.")));
        }

        public Task<Guid> CreateRuleAsync(
            CashFlowRuleSetupDto setup,
            CancellationToken ct = default)
        {
            CreatedRule = setup;
            return Task.FromResult(_ruleId);
        }

        public Task SetRuleEnabledAsync(
            Guid ruleId,
            bool isEnabled,
            CancellationToken ct = default)
        {
            Toggled = true;
            return Task.CompletedTask;
        }

        public Task<Guid> ConfirmSuggestionAsync(
            Guid ruleId,
            DateOnly occurrenceDate,
            CancellationToken ct = default)
        {
            Confirmed = true;
            return Task.FromResult(_transactionId);
        }

        public Task UndoConfirmedOccurrenceAsync(
            Guid transactionId,
            CancellationToken ct = default)
        {
            Undone = true;
            return Task.CompletedTask;
        }
    }

    private sealed class StubAccountService : IAccountService
    {
        private static readonly AccountSummaryDto Account = new(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Main",
            AccountType.Savings,
            Currency.INR,
            5000m,
            null,
            false,
            0);

        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AccountSummaryDto>>([Account]);

        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<AccountSummaryDto?>(id == Account.Id ? Account : null);

        public Task<Guid> AddAsync(
            string name,
            AccountType accountType,
            decimal initialBalance,
            Currency currency = Currency.INR,
            string? iconKey = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task UpdateAsync(
            Guid id,
            string name,
            AccountType accountType,
            string? iconKey = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => Task.FromResult(Account.CurrentBalance);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
