using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class PresentationRequestOwnershipTests : IAsyncLifetime
{
    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _work.CloseAdmission();
        try { await _work.RequestStop(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await drain; }
        catch (Exception failure) { failures.Add(failure); }
        try { _work.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original fixture work retirement failed.", failures);
    }

    [Fact]
    public async Task CashflowTypeChange_DiscardsOlderExpenseCategoryHydration()
    {
        var oldExpense = Completion<CategoryPresentationCatalogDto>();
        var expenseRequests = 0;
        var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((_, args) =>
        {
            var type = (TransactionType)args![0]!;
            return type == TransactionType.Expense && ++expenseRequests == 2
                ? oldExpense.Task : Task.FromResult(Catalog(type));
        });
        var accounts = RecordingServiceProxy.Create<IAccountService>((_, _) =>
            Task.FromResult<IReadOnlyList<AccountSummaryDto>>([]));
        var automation = RecordingServiceProxy.Create<ICashFlowAutomationService>((method, _) =>
            method.Name == nameof(ICashFlowAutomationService.GetSummaryAsync)
                ? Task.FromResult(new CashFlowAutomationSummaryDto([], [], [], new(0, 0, 0m, "", "")))
                : throw new NotSupportedException(method.Name));
        var viewModel = new CashFlowAutomationViewModel(automation, accounts, new FixedTime(), categories);

        var visit = viewModel.OnNavigatedToAsync();
        viewModel.SelectedTransactionType = viewModel.TransactionTypeChoices.Single(choice => choice.Value == TransactionType.Income);
        Assert.Equal("Salary custom", viewModel.SelectedCategory?.Label);
        oldExpense.SetResult(Catalog(TransactionType.Expense));
        await visit;

        Assert.Equal(TransactionType.Income, viewModel.SelectedTransactionType?.Value);
        Assert.Equal("salary", Assert.Single(viewModel.CategoryChoices).Key);
        Assert.Equal("Salary custom", viewModel.SelectedCategory?.Label);
    }

    [Fact]
    public async Task CashflowRefreshQueuedDuringOldSummary_PublishesLatestSnapshot()
    {
        var first = Completion<CashFlowAutomationSummaryDto>();
        var reads = 0;
        var automation = RecordingServiceProxy.Create<ICashFlowAutomationService>((method, _) =>
        {
            Assert.Equal(nameof(ICashFlowAutomationService.GetSummaryAsync), method.Name);
            return ++reads == 1 ? first.Task : Task.FromResult(AutomationSummary(16));
        });
        var viewModel = new CashFlowAutomationViewModel(automation, Accounts(), new FixedTime());
        var visit = viewModel.OnNavigatedToAsync();
        var refresh = viewModel.RefreshCommand.ExecuteAsync(null);
        first.SetResult(AutomationSummary(8));
        await Task.WhenAll(visit, refresh);

        Assert.Equal(2, reads);
        Assert.Equal("16 min", viewModel.TimeReclaimedText);
        Assert.False(viewModel.IsLoading);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CashflowDepartureDuringAccountsOrSummary_CancelsAndDiscardsPrivateState(bool delayAccounts)
    {
        var accountsReady = Completion<IReadOnlyList<AccountSummaryDto>>();
        var summaryReady = Completion<CashFlowAutomationSummaryDto>();
        CancellationToken token = default;
        var accounts = RecordingServiceProxy.Create<IAccountService>((_, args) =>
        {
            if (!delayAccounts) return Task.FromResult<IReadOnlyList<AccountSummaryDto>>([Account()]);
            token = (CancellationToken)args![0]!;
            return accountsReady.Task;
        });
        var automation = RecordingServiceProxy.Create<ICashFlowAutomationService>((method, args) =>
        {
            Assert.Equal(nameof(ICashFlowAutomationService.GetSummaryAsync), method.Name);
            token = (CancellationToken)args![1]!;
            return summaryReady.Task;
        });
        var viewModel = new CashFlowAutomationViewModel(automation, accounts, new FixedTime());
        var visit = viewModel.OnNavigatedToAsync();
        await viewModel.OnNavigatedFromAsync();
        if (delayAccounts) accountsReady.SetResult([Account()]);
        else summaryReady.SetResult(AutomationSummary(24));
        await visit;

        Assert.True(token.IsCancellationRequested);
        Assert.Empty(viewModel.AccountChoices);
        Assert.Null(viewModel.SelectedAccount);
        Assert.Empty(viewModel.Rules);
        Assert.Empty(viewModel.Suggestions);
        Assert.Empty(viewModel.AuditHistory);
        Assert.Empty(viewModel.StatusText);
        Assert.Equal("0 min", viewModel.TimeReclaimedText);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task CashflowWriteAfterDeparture_CompletesCanonicalWriteWithoutRefillingEditor()
    {
        var committed = Completion<Guid>();
        var reads = 0;
        CashFlowRuleSetupDto? recorded = null;
        var automation = RecordingServiceProxy.Create<ICashFlowAutomationService>((method, args) =>
        {
            if (method.Name == nameof(ICashFlowAutomationService.GetSummaryAsync))
            {
                reads++;
                return Task.FromResult(AutomationSummary(0));
            }
            Assert.Equal(nameof(ICashFlowAutomationService.CreateRuleAsync), method.Name);
            recorded = (CashFlowRuleSetupDto)args![0]!;
            return committed.Task;
        });
        var viewModel = new CashFlowAutomationViewModel(automation, Accounts(), new FixedTime());
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "500";
        viewModel.NoteText = "Private recurring bill";
        var write = viewModel.AddRuleCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        committed.SetResult(Guid.NewGuid());
        await write;

        Assert.Equal("Private recurring bill", Assert.IsType<CashFlowRuleSetupDto>(recorded).Note);
        Assert.Equal(1, reads);
        Assert.Empty(viewModel.NoteText);
        Assert.Empty(viewModel.StatusText);
        Assert.Empty(viewModel.Rules);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task FinanceRefreshQueuedDuringOlderSnapshot_UsesLatestReadAndKeepsBusyCoherent()
    {
        var first = Completion<PlanSummaryDto>();
        var summaryCalls = 0;
        var incomeCalls = 0;
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => ++summaryCalls == 1 ? first.Task : Task.FromResult(Summary()),
            nameof(IPhaseOnePlanService.GetIncomeSourcesAsync) => Income(),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<IReadOnlyList<IncomeSourceDto>> Income()
        {
            incomeCalls++;
            return Task.FromResult<IReadOnlyList<IncomeSourceDto>>([]);
        }
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Income, null!, plan, null!, _work);
        var visit = viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.IsBusy);
        var refresh = viewModel.RefreshCommand.ExecuteAsync(null);
        first.SetResult(Summary());
        await Task.WhenAll(visit, refresh);

        Assert.Equal(2, summaryCalls);
        Assert.Equal(1, incomeCalls);
        Assert.Equal("No entries yet", Assert.Single(viewModel.Rows).Title);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task FinanceDepartureDuringSnapshot_CancelsAndDiscardsLateFinancialRows()
    {
        var first = Completion<PlanSummaryDto>();
        CancellationToken token = default;
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) =>
        {
            Assert.Equal(nameof(IPhaseOnePlanService.GetPlanSummaryAsync), method.Name);
            token = (CancellationToken)args![0]!;
            return first.Task;
        });
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Income, null!, plan, null!, _work);
        var visit = viewModel.OnNavigatedToAsync();
        await viewModel.OnNavigatedFromAsync();
        first.SetResult(Summary());
        await visit;

        Assert.True(token.IsCancellationRequested);
        Assert.Empty(viewModel.Rows);
        Assert.Empty(viewModel.Status);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task FinanceWriteInProgress_BlocksOtherMutationsAndDoesNotRefillDepartedEditor()
    {
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => Task.FromResult(
                new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed)),
            nameof(IPhaseOneSetupService.AddIncomeSourceAsync) => Write(),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Write() { writes++; return committed.Task; }
        var unexpectedPlanCalls = 0;
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
        {
            unexpectedPlanCalls++;
            throw new InvalidOperationException(method.Name);
        });
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Income, setup, plan, null!, _work)
        {
            NameText = "Salary",
            AmountText = "500",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR),
        };
        Task? write = null, body = null, envelope = null, other = null, departure = null;
        Exception? assertion = null;
        var failures = new List<Exception>();
        try
        {
            write = viewModel.AddCommand.ExecuteAsync(null);
            body = viewModel.LastOriginalUiBodyTask;
            envelope = viewModel.LastOriginalMutationTask;
            Assert.True(viewModel.IsBusy);
            other = viewModel.ArchiveCommand.ExecuteAsync(new FeatureRowViewModel(Guid.NewGuid(),
                "Other income", "", "", viewModel.EditCommand, viewModel.ArchiveCommand, viewModel.DeleteCommand));
            await other;
            departure = viewModel.OnNavigatedFromAsync();
            await departure;
            committed.SetResult();
            await write;

            Assert.Equal(1, writes);
            Assert.Equal(0, unexpectedPlanCalls);
            Assert.Empty(viewModel.NameText);
            Assert.Empty(viewModel.Rows);
            Assert.Empty(viewModel.Status);
            Assert.False(viewModel.IsBusy);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            committed.TrySetResult();
            foreach (var task in new Task?[] { committed.Task, body, envelope, write, other, departure }
                .Where(item => item is not null).Cast<Task>().Distinct())
            {
                var failure = await Record.ExceptionAsync(() => task);
                if (failure is not null && !ReferenceEquals(failure, assertion)
                    && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            }
        }
        if (assertion is not null)
        {
            if (failures.Count != 0) throw new AggregateException(new[] { assertion }.Concat(failures));
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(assertion).Throw();
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count != 0) throw new AggregateException(failures);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(12, false)]
    public async Task LoanMetadataEdit_PreservesRecordedZeroTenureOnlyForExistingZeroTenure(int recordedMonths, bool canSave)
    {
        var accountId = Guid.NewGuid();
        var loan = new LoanEmiDto(Guid.NewGuid(), "Recorded loan", 1000m, 200m, recordedMonths, 9,
            Currency.INR, true, AnnualInterestRate: 7.25m, DebitAccountId: accountId);
        LoanEmiSetupDto? saved = null;
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) =>
        {
            Task Capture() { saved = (LoanEmiSetupDto)args![1]!; return Task.CompletedTask; }
            return method.Name switch
            {
                nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => Task.FromResult(Summary()),
                nameof(IPhaseOnePlanService.GetLoanEmisAsync) => Task.FromResult<IReadOnlyList<LoanEmiDto>>([loan]),
                nameof(IPhaseOnePlanService.UpdateLoanEmiAsync) => Capture(),
                _ => throw new NotSupportedException(method.Name),
            };
        });
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
        {
            Assert.Equal(nameof(IPhaseOneSetupService.GetStatusAsync), method.Name);
            return Task.FromResult(new PhaseOneSetupStatusDto(true, true, 0, 1, 1, 0, 0, 0, SetupState.Completed));
        });
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work);
        await viewModel.OnNavigatedToAsync();
        viewModel.EditCommand.Execute(Assert.Single(viewModel.Rows));
        viewModel.NameText = "Updated metadata";
        viewModel.RemainingMonthsText = "0";
        await viewModel.AddCommand.ExecuteAsync(null);

        if (canSave)
        {
            Assert.Equal(0, Assert.IsType<LoanEmiSetupDto>(saved).RemainingMonths);
            Assert.Equal(1000m, saved!.OutstandingAmount);
            Assert.Equal(7.25m, saved.AnnualInterestRate);
        }
        else
        {
            Assert.Null(saved);
            Assert.Contains("between 1 and 1200", viewModel.Status);
        }
    }

    [Fact]
    public async Task TransactionVoidAfterDeparture_DoesNotPublishOrReloadPrivateEvidence()
    {
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var transactions = RecordingServiceProxy.Create<ITransactionService>((method, _) =>
        {
            if (method.Name == nameof(ITransactionService.GetByDateRangeAsync))
            {
                reads++;
                return Task.FromResult<IReadOnlyList<TransactionDto>>([Transaction("Main", new(2026, 9, 1))]);
            }
            Assert.Equal(nameof(ITransactionService.VoidAsync), method.Name);
            return committed.Task;
        });
        var viewModel = new TransactionListViewModel(null!, transactions, new FallbackLocalization(), new FixedTime());
        await viewModel.OnNavigatedToAsync();
        var item = Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions);
        await viewModel.VoidTransactionCommand.ExecuteAsync(item);
        item.VoidReason = "Duplicate local record";
        var write = viewModel.VoidTransactionCommand.ExecuteAsync(item);
        await viewModel.OnNavigatedFromAsync();
        committed.SetResult();
        await write;

        Assert.Equal(1, reads);
        Assert.Empty(viewModel.TransactionGroups);
        Assert.DoesNotContain(viewModel.AccountFilters, account => account.AccountId.HasValue);
        Assert.Empty(viewModel.TransactionActionStatus);
        Assert.False(viewModel.IsLoading);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransactionRequestChangedDuringRead_QueuesLatestPeriodOrSearchWithoutPublishingOldRows(bool changePeriod)
    {
        var first = Completion<IReadOnlyList<TransactionDto>>();
        var requests = new List<(DateOnly From, DateOnly To, string? Search)>();
        var transactions = RecordingServiceProxy.Create<ITransactionService>((method, args) =>
        {
            Assert.Equal(nameof(ITransactionService.GetByDateRangeAsync), method.Name);
            var request = ((DateOnly)args![0]!, (DateOnly)args[1]!, (string?)args[5]);
            requests.Add(request);
            return requests.Count == 1 ? first.Task : Task.FromResult<IReadOnlyList<TransactionDto>>(
                [Transaction("Latest", request.Item2)]);
        });
        var viewModel = new TransactionListViewModel(null!, transactions, new FallbackLocalization(), new FixedTime());
        var visit = viewModel.OnNavigatedToAsync();
        Task latest;
        if (changePeriod) latest = viewModel.PreviousPeriodCommand.ExecuteAsync(null);
        else
        {
            viewModel.SearchText = "latest";
            latest = viewModel.ApplyFiltersCommand.ExecuteAsync(null);
        }
        first.SetResult([Transaction("Obsolete", requests[0].To)]);
        await Task.WhenAll(visit, latest);

        Assert.Equal(2, requests.Count);
        Assert.Equal(viewModel.FromDate, requests[1].From);
        Assert.Equal(viewModel.ToDate, requests[1].To);
        if (!changePeriod) Assert.Equal("latest", requests[1].Search);
        Assert.Equal("Latest", Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions).AccountName);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task TransactionPeriodChangedDuringVoid_PreservesQueuedFilterInventoryRefresh()
    {
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var transactions = RecordingServiceProxy.Create<ITransactionService>((method, args) =>
        {
            if (method.Name == nameof(ITransactionService.GetByDateRangeAsync))
                return Task.FromResult<IReadOnlyList<TransactionDto>>(
                    [Transaction(++reads == 1 ? "Old account" : "Latest account", (DateOnly)args![1]!)]);
            Assert.Equal(nameof(ITransactionService.VoidAsync), method.Name);
            return committed.Task;
        });
        var viewModel = new TransactionListViewModel(null!, transactions, new FallbackLocalization(), new FixedTime());
        await viewModel.OnNavigatedToAsync();
        var item = Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions);
        await viewModel.VoidTransactionCommand.ExecuteAsync(item);
        item.VoidReason = "Duplicate local record";
        var write = viewModel.VoidTransactionCommand.ExecuteAsync(item);
        var period = viewModel.PreviousPeriodCommand.ExecuteAsync(null);
        committed.SetResult();
        await Task.WhenAll(write, period);

        Assert.Equal(2, reads);
        Assert.Equal("Latest account", Assert.Single(viewModel.AccountFilters, account => account.AccountId.HasValue).Label);
        Assert.Equal("Latest account", Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions).AccountName);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task StatementReviewUnexpectedQueueFailure_ReleasesBusyStateAndAllowsRefresh()
    {
        var reads = 0;
        var service = RecordingServiceProxy.Create<IStatementReviewService>((method, _) =>
        {
            Assert.Equal(nameof(IStatementReviewService.GetQueueAsync), method.Name);
            return ++reads == 1
                ? Task.FromException<StatementReviewQueueDto>(new IOException("Review queue unavailable"))
                : Task.FromResult(Queue());
        });
        var viewModel = new StatementReviewViewModel(null!, service);
        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.IsLoading);
        Assert.Contains("queue unavailable", viewModel.StatusText);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, reads);
        Assert.Single(viewModel.Items);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task StatementReviewUnexpectedIoFailure_ReleasesBusyStateAndAllowsExplicitRetry()
    {
        var attempts = 0;
        var service = RecordingServiceProxy.Create<IStatementReviewService>((method, _) => method.Name switch
        {
            nameof(IStatementReviewService.GetQueueAsync) => Task.FromResult(Queue()),
            nameof(IStatementReviewService.ApplyAsync) => ++attempts == 1
                ? Task.FromException(new IOException("Review storage unavailable")) : Task.CompletedTask,
            _ => throw new NotSupportedException(method.Name),
        });
        var viewModel = new StatementReviewViewModel(null!, service);
        await viewModel.OnNavigatedToAsync();
        var item = Assert.Single(viewModel.Items);
        await item.ApplyCommand.ExecuteAsync(item);
        await item.ApplyCommand.ExecuteAsync(item);

        Assert.False(viewModel.IsLoading);
        Assert.Contains("storage unavailable", viewModel.StatusText);
        Assert.False(item.IsApplyConfirmationPending);
        await item.ApplyCommand.ExecuteAsync(item);
        await item.ApplyCommand.ExecuteAsync(item);
        Assert.Equal(2, attempts);
        Assert.False(viewModel.IsLoading);
        Assert.Contains("Review applied", viewModel.StatusText);
    }

    [Fact]
    public async Task StatementReviewWriteCompletingAfterDeparture_DoesNotPublishOrReloadClearedEvidence()
    {
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queueReads = 0;
        var service = RecordingServiceProxy.Create<IStatementReviewService>((method, _) => method.Name switch
        {
            nameof(IStatementReviewService.GetQueueAsync) => Read(),
            nameof(IStatementReviewService.ApplyAsync) => committed.Task,
            _ => throw new NotSupportedException(method.Name),
        });
        Task<StatementReviewQueueDto> Read() { queueReads++; return Task.FromResult(Queue()); }
        var viewModel = new StatementReviewViewModel(null!, service);
        await viewModel.OnNavigatedToAsync();
        var item = Assert.Single(viewModel.Items);
        await item.ApplyCommand.ExecuteAsync(item);
        var write = item.ApplyCommand.ExecuteAsync(item);
        await viewModel.OnNavigatedFromAsync();
        committed.SetResult();
        await write;

        Assert.Equal(1, queueReads);
        Assert.Empty(viewModel.Items);
        Assert.Empty(viewModel.StatusText);
        Assert.False(viewModel.IsLoading);
    }

    private static TaskCompletionSource<T> Completion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static AccountSummaryDto Account() => new(Guid.NewGuid(), "Private account", AccountType.Savings,
        Currency.INR, 1000m, null, false, 0);
    private static IAccountService Accounts() => RecordingServiceProxy.Create<IAccountService>((_, _) =>
        Task.FromResult<IReadOnlyList<AccountSummaryDto>>([Account()]));
    private static CashFlowAutomationSummaryDto AutomationSummary(int minutes)
    {
        var ruleId = Guid.NewGuid();
        return new(
            [new(ruleId, "Private account", 500m, Currency.INR, TransactionType.Expense, "food",
                "Monthly", "Local conditions", "Private rule", true, new(2026, 9, 1))],
            [new(ruleId, new(2026, 9, 1), "Private account", 500m, Currency.INR,
                TransactionType.Expense, "food", "Private suggestion")],
            [new(Guid.NewGuid(), "Confirmed", "Private audit", new(2026, 9, 1), Guid.NewGuid(), true)],
            new(minutes / 8, minutes, minutes / 60m, $"{minutes / 8} handled events", "Local estimate"));
    }
    private static PlanSummaryDto Summary() => new(0m, 0m, 0m, 0, 0, 0, []);
    private static TransactionDto Transaction(string account, DateOnly date) => new(Guid.NewGuid(),
        Guid.NewGuid(), account, 100m, Currency.INR, TransactionType.Expense, "food", "Food", null, date, [], false);
    private static StatementReviewQueueDto Queue() => new(1,
        [new(Guid.NewGuid(), Guid.NewGuid(), "Main", new(2026, 9, 1), TransactionType.Expense, 100m,
            Currency.INR, "Source", "Food merchant", "other", "Other", [], null, null, "food", "Food",
            ["family"], "Local phrase match", false)], [], []);
    private static CategoryPresentationCatalogDto Catalog(TransactionType type)
    {
        var key = type == TransactionType.Income ? "salary" : "food";
        var item = new CategoryPresentationItemDto(type, key, key,
            type == TransactionType.Income ? "Salary custom" : "Food custom", "essentials", "Essentials",
            "Category.Group.Essentials", "shield", "#123456", true, SpendingNature.Unspecified, [], 0, false);
        return new(type, 1, 0, [new("essentials", "Essentials", "Category.Group.Essentials", [item])]);
    }
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
    private sealed class FallbackLocalization : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
