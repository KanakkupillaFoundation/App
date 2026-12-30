using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class AccountWorkspaceViewModelTests
{
    private readonly Guid _accountId = Guid.NewGuid();

    [Fact]
    public async Task Workspace_LoadsGroupedFxCompleteSummaryAndExpandedDetail()
    {
        await RunAccountUiAsync(async () =>
        {
            var workspace = new RecordingWorkspaceService(_accountId);
            var navigation = new RecordingNavigationService();
            var viewModel = new AccountListViewModel(
                navigation,
                new StubAccountService(),
                new StubCurrentUserProvider(),
                workspace);

            await viewModel.OnNavigatedToAsync();
            await viewModel.SetExpandedWorkspaceAsync(true);

            var group = Assert.Single(viewModel.Groups);
            Assert.Equal("Cash and bank", group.DisplayName);
            Assert.Equal("₹1,000.00", viewModel.TotalBalanceFormatted);
            Assert.Equal("1 active · 1 archived", viewModel.SummaryText);
            Assert.Empty(viewModel.FxCompletenessText);
            Assert.NotNull(viewModel.SelectedAccount);
            Assert.Equal(_accountId, viewModel.SelectedAccount.AccountId);
            Assert.Equal(1, workspace.DetailRequests);
            Assert.True(Assert.Single(viewModel.Accounts).IsSelected);

        });
    }

    [Fact]
    public async Task Workspace_WhenExpandedAndEmpty_LeavesDetailUnselected()
    {
        await RunAccountUiAsync(async () =>
        {
            var workspace = new RecordingWorkspaceService(_accountId) { ReturnEmpty = true };
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                new StubAccountService(),
                new StubCurrentUserProvider(),
                workspace);

            await viewModel.OnNavigatedToAsync();
            await viewModel.SetExpandedWorkspaceAsync(true);

            Assert.True(viewModel.IsEmpty);
            Assert.True(viewModel.IsExpandedWorkspace);
            Assert.False(viewModel.HasSelectedAccount);
            Assert.Null(viewModel.SelectedAccount);
            Assert.Empty(viewModel.Accounts);
            Assert.Empty(viewModel.Groups);
            Assert.Equal(0, workspace.DetailRequests);

        });
    }

    [Fact]
    public async Task CompactDetails_NavigatesToSharedAccountDetailScreen()
    {
        await RunAccountUiAsync(async () =>
        {
            var workspace = new RecordingWorkspaceService(_accountId);
            var navigation = new RecordingNavigationService();
            var viewModel = new AccountListViewModel(
                navigation,
                new StubAccountService(),
                new StubCurrentUserProvider(),
                workspace);
            await viewModel.OnNavigatedToAsync();

            await viewModel.ViewDetailsCommand.ExecuteAsync(Assert.Single(viewModel.Accounts));

            Assert.Equal(typeof(AccountDetailViewModel), navigation.LastNavigation);
            Assert.Equal(_accountId, ((AccountDetailViewModel)navigation.ConfiguredViewModel!).AccountId);
            Assert.Equal(0, workspace.DetailRequests);

        });
    }

    [Fact]
    public async Task Detail_MapsCanonicalTrendThresholdAndStatementEvidence()
    {
        var workspace = new RecordingWorkspaceService(_accountId);
        var detail = new AccountWorkspaceDetailViewModel(
            workspace,
            new RecordingNavigationService());

        await detail.ConfigureAndLoadAsync(_accountId);

        Assert.Equal("Main bank", detail.AccountName);
        Assert.Equal("₹1,000.00", detail.CurrentBalanceText);
        Assert.Equal("₹900.00", detail.ClosingBalanceText);
        Assert.Equal("-₹100.00", detail.NetChangeText);
        Assert.True(detail.MinimumThresholdEnabled);
        Assert.Equal("500", detail.MinimumThresholdText);
        Assert.Contains("within", detail.ThresholdStateText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([1_000m, 900m], detail.TrendBalances);
        var activity = Assert.Single(detail.RecentActivity);
        Assert.Contains("Statement BANK-1", activity.Subtitle);
        Assert.Equal("-₹100.00", activity.AmountText);
    }

    [Fact]
    public async Task Detail_ShowsMissingManualRateForForeignCurrency()
    {
        var workspace = new RecordingWorkspaceService(_accountId)
        {
            ReturnForeignCurrencyWithoutRate = true,
        };
        var detail = new AccountWorkspaceDetailViewModel(
            workspace,
            new RecordingNavigationService());

        await detail.ConfigureAndLoadAsync(_accountId);

        Assert.True(detail.HasPreferredBalanceText);
        Assert.Equal("Manual exchange rate needed", detail.PreferredBalanceText);
    }

    [Fact]
    public async Task Detail_ValidatesAndPersistsExplicitThresholdValues()
    {
        var workspace = new RecordingWorkspaceService(_accountId);
        var detail = new AccountWorkspaceDetailViewModel(
            workspace,
            new RecordingNavigationService());
        await detail.ConfigureAndLoadAsync(_accountId);
        detail.MinimumThresholdEnabled = true;
        detail.MinimumThresholdText = "not a number";

        await detail.SaveThresholdsCommand.ExecuteAsync(null);

        Assert.Equal(0, workspace.SaveRequests);
        Assert.Contains("valid minimum", detail.ThresholdStatusText);

        detail.MinimumThresholdText = "250.50";
        detail.MaximumThresholdEnabled = true;
        detail.MaximumThresholdText = "2,000";
        await detail.SaveThresholdsCommand.ExecuteAsync(null);

        Assert.Equal(1, workspace.SaveRequests);
        Assert.Equal(250.50m, workspace.SavedMinimum);
        Assert.Equal(2_000m, workspace.SavedMaximum);
    }

    [Fact]
    public async Task Detail_RestoresArchivedAccountWithoutReplacingHistory()
    {
        var workspace = new RecordingWorkspaceService(_accountId) { ReturnArchived = true };
        var detail = new AccountWorkspaceDetailViewModel(
            workspace,
            new RecordingNavigationService());
        await detail.ConfigureAndLoadAsync(_accountId);

        await detail.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, workspace.RestoreRequests);
        Assert.Contains("ledger history unchanged", detail.ThresholdStatusText);
    }

    [Fact]
    public async Task QueryTruth_NotStarted_DoesNotClaimEmptyOrFailure()
    {
        await RunAccountUiAsync(() =>
        {
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                new StubAccountService(),
                new StubCurrentUserProvider(),
                new RecordingWorkspaceService(_accountId));

            Assert.Equal(AccountListQueryState.NotStarted, viewModel.QueryState);
            Assert.False(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.IsLoading);
            Assert.False(viewModel.ShowInitialLoading);
            Assert.False(viewModel.IsEmpty);
            Assert.False(viewModel.HasAccounts);
            Assert.False(viewModel.HasQueryError);
            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.CanRetryQuery);
            Assert.False(viewModel.RetryLoadCommand.CanExecute(null));
            Assert.Empty(viewModel.QueryErrorText);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task QueryTruth_Loading_KeepsNavigationAndFilterAvailableAndDisablesRetry()
    {
        await RunAccountUiAsync(async () =>
        {
            var gate = new TaskCompletionSource<AccountWorkspaceDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var navigation = new RecordingNavigationService();
            var workspace = new RecordingWorkspaceService(_accountId)
            {
                WorkspaceHandler = (_, _) => gate.Task,
            };
            var viewModel = new AccountListViewModel(
                navigation,
                new StubAccountService(),
                new StubCurrentUserProvider(),
                workspace);

            var loadTask = viewModel.OnNavigatedToAsync();

            Assert.Equal(AccountListQueryState.Loading, viewModel.QueryState);
            Assert.True(viewModel.IsLoading);
            Assert.True(viewModel.ShowInitialLoading);
            Assert.False(viewModel.IsEmpty);
            Assert.False(viewModel.CanRetryQuery);
            Assert.False(viewModel.RetryLoadCommand.CanExecute(null));
            Assert.True(viewModel.AddAccountCommand.CanExecute(null));
            viewModel.AddAccountCommand.Execute(null);
            Assert.Equal(typeof(AddEditAccountViewModel), navigation.LastNavigation);

            gate.SetResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, []));
            await loadTask;

            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);
            Assert.True(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.IsLoading);
            Assert.False(viewModel.ShowInitialLoading);
            Assert.True(viewModel.IsEmpty);

            var reloadGate = new TaskCompletionSource<AccountWorkspaceDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            workspace.WorkspaceHandler = (_, _) => reloadGate.Task;
            viewModel.ShowArchived = true;
            Assert.True(viewModel.ShowArchived);
            Assert.True(viewModel.IsLoading);
            reloadGate.SetResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, []));
            await viewModel.OnNavigatedFromAsync();
        });
    }

    [Fact]
    public async Task QueryTruth_FreshFailure_SeparatesQueryErrorFromBusinessActionStatusAndAllowsOwnedRetry()
    {
        await RunAccountUiAsync(async () =>
        {
            var calls = 0;
            var accountService = new RecordingMutationAccountService();
            var workspace = new RecordingWorkspaceService(_accountId)
            {
                WorkspaceHandler = (_, _) =>
                {
                    calls++;
                    if (calls == 1)
                        return Task.FromException<AccountWorkspaceDto>(new IOException("Workspace read unavailable"));
                    return Task.FromResult(CreateSingleAccountWorkspace());
                },
            };
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                accountService,
                new StubCurrentUserProvider(),
                workspace);

            await viewModel.OnNavigatedToAsync();

            Assert.Equal(AccountListQueryState.Failure, viewModel.QueryState);
            Assert.False(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.IsLoading);
            Assert.False(viewModel.IsEmpty);
            Assert.False(viewModel.IsStale);
            Assert.True(viewModel.HasQueryError);
            Assert.Equal("Workspace read unavailable", viewModel.QueryErrorText);
            Assert.Contains("does not mean zero balance", viewModel.QueryFeedbackDetailText, StringComparison.Ordinal);
            Assert.Empty(viewModel.AccountActionStatus);
            Assert.True(viewModel.CanRetryQuery);
            Assert.True(viewModel.RetryLoadCommand.CanExecute(null));
            Assert.Equal(0, accountService.MutationCalls);

            await viewModel.RetryLoadCommand.ExecuteAsync(null);

            Assert.Equal(2, calls);
            Assert.Equal(0, accountService.MutationCalls);
            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);
            Assert.True(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.HasQueryError);
            Assert.Empty(viewModel.QueryErrorText);
            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.IsEmpty);
            Assert.Single(viewModel.Accounts);
        });
    }

    [Fact]
    public async Task QueryTruth_RetainedRowsFailure_MarksStaleWithoutTouchingActionStatusAndRetryRecovers()
    {
        await RunAccountUiAsync(async () =>
        {
            var calls = 0;
            var accountService = new RecordingMutationAccountService();
            var workspace = new RecordingWorkspaceService(_accountId)
            {
                WorkspaceHandler = (_, _) =>
                {
                    calls++;
                    if (calls == 2)
                        return Task.FromException<AccountWorkspaceDto>(new IOException("Transient refresh failure"));
                    return Task.FromResult(CreateSingleAccountWorkspace());
                },
            };
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                accountService,
                new StubCurrentUserProvider(),
                workspace);

            await viewModel.OnNavigatedToAsync();
            var originalRow = Assert.Single(viewModel.Accounts);
            await viewModel.DeleteAccountCommand.ExecuteAsync(originalRow);
            Assert.Contains("Confirm removal", viewModel.AccountActionStatus, StringComparison.Ordinal);
            var preservedBusinessStatus = viewModel.AccountActionStatus;

            await viewModel.RefreshCommand.ExecuteAsync(null);

            Assert.Equal(AccountListQueryState.Failure, viewModel.QueryState);
            Assert.True(viewModel.HasAcceptedQuery);
            Assert.True(viewModel.IsStale);
            Assert.False(viewModel.IsEmpty);
            Assert.True(viewModel.HasQueryError);
            Assert.Equal("Transient refresh failure", viewModel.QueryErrorText);
            Assert.Contains("previously loaded accounts", viewModel.QueryFeedbackDetailText, StringComparison.Ordinal);
            Assert.Single(viewModel.Accounts);
            Assert.Equal(preservedBusinessStatus, viewModel.AccountActionStatus);
            Assert.True(viewModel.CanRetryQuery);

            await viewModel.RetryLoadCommand.ExecuteAsync(null);

            Assert.Equal(3, calls);
            Assert.Equal(0, accountService.MutationCalls);
            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);
            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.HasQueryError);
            Assert.Empty(viewModel.QueryErrorText);
            Assert.Equal(preservedBusinessStatus, viewModel.AccountActionStatus);
        });
    }

    [Fact]
    public async Task QueryTruth_RetiredPreparationAndClosedOwner_LeaveNoStaleRowsOrRetryClaim()
    {
        await RunAccountUiAsync(async () =>
        {
            var calls = 0;
            var workspace = new RecordingWorkspaceService(_accountId)
            {
                WorkspaceHandler = (_, _) =>
                {
                    calls++;
                    if (calls == 1)
                        return Task.FromResult(CreateSingleAccountWorkspace());
                    return Task.FromResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, [null!]));
                },
            };
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                new StubAccountService(),
                new StubCurrentUserProvider(),
                workspace);

            await viewModel.OnNavigatedToAsync();
            Assert.Single(viewModel.Accounts);

            await viewModel.RefreshCommand.ExecuteAsync(null);

            Assert.Empty(viewModel.Accounts);
            Assert.False(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.IsEmpty);
            Assert.False(viewModel.CanRetryQuery);
            Assert.False(viewModel.RetryLoadCommand.CanExecute(null));
            Assert.Equal(AccountListQueryState.Failure, viewModel.QueryState);
            Assert.NotEmpty(viewModel.QueryErrorText);
            Assert.Empty(viewModel.AccountActionStatus);

            await viewModel.RetryLoadCommand.ExecuteAsync(null);
            Assert.Equal(2, calls);

            await viewModel.OnNavigatedFromAsync();
            Assert.Equal(AccountListQueryState.NotStarted, viewModel.QueryState);
            Assert.Empty(viewModel.QueryErrorText);
            Assert.False(viewModel.CanRetryQuery);
        });
    }

    [Fact]
    public async Task QueryTruth_SupersededLoadFailure_DoesNotOverwriteNewerSuccessState()
    {
        await RunAccountUiAsync(async () =>
        {
            var firstRead = new TaskCompletionSource<AccountWorkspaceDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondRead = new TaskCompletionSource<AccountWorkspaceDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var workspace = new RecordingWorkspaceService(_accountId)
            {
                WorkspaceHandler = (_, _) => ++calls == 1 ? firstRead.Task : secondRead.Task,
            };
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                new StubAccountService(),
                new StubCurrentUserProvider(),
                workspace);

            var firstTask = viewModel.OnNavigatedToAsync();
            var secondTask = viewModel.RefreshCommand.ExecuteAsync(null);

            firstRead.SetException(new IOException("Superseded read failed"));
            secondRead.SetResult(CreateSingleAccountWorkspace());
            await Task.WhenAll(firstTask, secondTask);

            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);
            Assert.True(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.HasQueryError);
            Assert.Empty(viewModel.QueryErrorText);
            Assert.False(viewModel.IsStale);
            Assert.Single(viewModel.Accounts);
        });
    }

    [Fact]
    public async Task QueryTruth_LegacyPath_ObeysLoadingFailureStaleEmptyAndRetryContracts()
    {
        await RunAccountUiAsync(async () =>
        {
            var accountService = new RecordingMutationAccountService { FailOnCall = 1 };
            var viewModel = new AccountListViewModel(
                new RecordingNavigationService(),
                accountService,
                new StubCurrentUserProvider(),
                workspaceService: null);

            await viewModel.OnNavigatedToAsync();

            Assert.Equal(AccountListQueryState.Failure, viewModel.QueryState);
            Assert.False(viewModel.IsEmpty);
            Assert.False(viewModel.IsStale);
            Assert.Equal("Legacy account load failed", viewModel.QueryErrorText);
            Assert.Empty(viewModel.AccountActionStatus);
            Assert.True(viewModel.CanRetryQuery);

            await viewModel.RetryLoadCommand.ExecuteAsync(null);

            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);
            Assert.True(viewModel.HasAcceptedQuery);
            Assert.False(viewModel.HasQueryError);
            Assert.True(viewModel.IsEmpty);

            accountService.ReturnSingleRow = true;
            accountService.FailOnCall = 4;
            await viewModel.RefreshCommand.ExecuteAsync(null);
            Assert.Single(viewModel.Accounts);
            Assert.False(viewModel.IsEmpty);
            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);

            await viewModel.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(AccountListQueryState.Failure, viewModel.QueryState);
            Assert.True(viewModel.IsStale);
            Assert.False(viewModel.IsEmpty);
            Assert.Single(viewModel.Accounts);
            Assert.True(viewModel.CanRetryQuery);
            Assert.Equal(0, accountService.MutationCalls);

            await viewModel.RetryLoadCommand.ExecuteAsync(null);
            Assert.Equal(AccountListQueryState.Success, viewModel.QueryState);
            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.HasQueryError);
            Assert.Single(viewModel.Accounts);
            Assert.Equal(0, accountService.MutationCalls);
        });
    }

    private AccountWorkspaceDto CreateSingleAccountWorkspace()
        => new(
            Currency.INR,
            1_000m,
            [],
            1,
            0,
            [
                new AccountWorkspaceGroupDto(
                    AccountWorkspaceGroup.Everyday,
                    "Cash and bank",
                    1_000m,
                    [],
                    [
                        new AccountWorkspaceAccountDto(
                            _accountId,
                            "Main bank",
                            AccountType.Savings,
                            Currency.INR,
                            1_000m,
                            1_000m,
                            null,
                            false,
                            0,
                            AccountWorkspaceGroup.Everyday,
                            AccountReportRole.LiquidAsset,
                            500m,
                            2_000m,
                            AccountBalanceThresholdState.WithinRange),
                    ]),
            ]);

    private sealed class RecordingWorkspaceService(Guid accountId) : IAccountWorkspaceService
    {
        public int DetailRequests { get; private set; }
        public int SaveRequests { get; private set; }
        public int RestoreRequests { get; private set; }
        public decimal? SavedMinimum { get; private set; }
        public decimal? SavedMaximum { get; private set; }
        public bool ReturnArchived { get; set; }
        public bool ReturnForeignCurrencyWithoutRate { get; set; }
        public bool ReturnEmpty { get; set; }
        public Func<bool, CancellationToken, Task<AccountWorkspaceDto>>? WorkspaceHandler { get; set; }

        public Task<AccountWorkspaceDto> GetWorkspaceAsync(
            bool includeArchived = false,
            CancellationToken ct = default)
            => WorkspaceHandler is not null
                ? WorkspaceHandler(includeArchived, ct)
                : Task.FromResult(ReturnEmpty
                ? new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, [])
                : new AccountWorkspaceDto(
                Currency.INR,
                1_000m,
                [],
                1,
                1,
                [
                    new AccountWorkspaceGroupDto(
                        AccountWorkspaceGroup.Everyday,
                        "Cash and bank",
                        1_000m,
                        [],
                        [CreateAccount()]),
                ]));

        public Task<AccountWorkspaceDetailDto?> GetDetailAsync(
            Guid requestedAccountId,
            AccountTrendRange range = AccountTrendRange.NinetyDays,
            CancellationToken ct = default)
        {
            DetailRequests++;
            return Task.FromResult<AccountWorkspaceDetailDto?>(new AccountWorkspaceDetailDto(
                CreateAccount() with { IsArchived = ReturnArchived },
                Currency.INR,
                range,
                new DateOnly(2026, 7, 1),
                new DateOnly(2026, 8, 3),
                1_000m,
                900m,
                -100m,
                900m,
                1_000m,
                0,
                [
                    new AccountBalancePointDto(new DateOnly(2026, 7, 1), 1_000m),
                    new AccountBalancePointDto(new DateOnly(2026, 8, 3), 900m),
                ],
                [
                    new AccountActivityDto(
                        Guid.NewGuid(),
                        new DateOnly(2026, 8, 1),
                        TransactionType.Expense,
                        "food",
                        "Food & Dining",
                        "Local shop",
                        -100m,
                        Currency.INR,
                        false,
                        false,
                        false,
                        false,
                        false,
                        null,
                        null,
                        true,
                        "BANK-1"),
                ]));
        }

        public Task SaveThresholdsAsync(
            Guid requestedAccountId,
            decimal? minimumBalance,
            decimal? maximumBalance,
            CancellationToken ct = default)
        {
            SaveRequests++;
            SavedMinimum = minimumBalance;
            SavedMaximum = maximumBalance;
            return Task.CompletedTask;
        }

        public Task RestoreArchivedAsync(Guid requestedAccountId, CancellationToken ct = default)
        {
            RestoreRequests++;
            ReturnArchived = false;
            return Task.CompletedTask;
        }

        private AccountWorkspaceAccountDto CreateAccount()
            => new(
                accountId,
                "Main bank",
                AccountType.Savings,
                ReturnForeignCurrencyWithoutRate ? Currency.USD : Currency.INR,
                1_000m,
                ReturnForeignCurrencyWithoutRate ? null : 1_000m,
                null,
                false,
                0,
                AccountWorkspaceGroup.Everyday,
                AccountReportRole.LiquidAsset,
                500m,
                2_000m,
                AccountBalanceThresholdState.WithinRange);
    }

    private sealed class RecordingMutationAccountService : IAccountService
    {
        private int _getAllCalls;
        public int FailOnCall { get; set; }
        public bool ReturnSingleRow { get; set; }
        public int MutationCalls { get; private set; }

        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
        {
            _getAllCalls++;
            if (_getAllCalls == FailOnCall)
                return Task.FromException<IReadOnlyList<AccountSummaryDto>>(new IOException("Legacy account load failed"));
            IReadOnlyList<AccountSummaryDto> rows = ReturnSingleRow
                ? [new AccountSummaryDto(Guid.NewGuid(), "Legacy bank", AccountType.Savings, Currency.INR, 500m, null, false, 0)]
                : [];
            return Task.FromResult(rows);
        }

        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<AccountSummaryDto?>(null);
        public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance, Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default)
        {
            MutationCalls++;
            throw new NotSupportedException();
        }
        public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null, CancellationToken ct = default)
        {
            MutationCalls++;
            throw new NotSupportedException();
        }
        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
        {
            MutationCalls++;
            return Task.CompletedTask;
        }
        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
        {
            MutationCalls++;
            return Task.FromResult(AccountDeletionResult.Archived);
        }
        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => Task.FromResult(ReturnSingleRow ? 500m : 0m);
    }

    private sealed class StubAccountService : IAccountService
    {
        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AccountSummaryDto>>([]);
        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<AccountSummaryDto?>(null);
        public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance, Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(AccountDeletionResult.Archived);
        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => Task.FromResult(0m);
    }

    private sealed class StubCurrentUserProvider : ICurrentUserProvider
    {
        public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
            => Task.FromResult(new CurrentUserSnapshot(Guid.NewGuid(), Currency.INR, true));
        public Task<Guid?> GetUserIdAsync(CancellationToken ct = default)
            => Task.FromResult<Guid?>(Guid.NewGuid());
        public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default)
            => Task.FromResult(Currency.INR);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public Type? LastNavigation { get; private set; }
        public ViewModelBase? ConfiguredViewModel { get; private set; }

        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);

        public void NavigateTo<TViewModel>(Action<TViewModel> configure)
            where TViewModel : ViewModelBase
        {
            LastNavigation = typeof(TViewModel);
            if (typeof(TViewModel) != typeof(AccountDetailViewModel))
                return;
            var detail = new AccountDetailViewModel(
                new RecordingWorkspaceService(Guid.NewGuid()),
                this);
            configure((TViewModel)(ViewModelBase)detail);
            ConfiguredViewModel = detail;
        }

        public void NavigateTo(ViewModelBase viewModel)
        {
            LastNavigation = viewModel.GetType();
            ConfiguredViewModel = viewModel;
        }

        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);
    }
    private static async Task RunAccountUiAsync(Func<Task> body)
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch<bool>(async () => { await body(); return true; }, CancellationToken.None);
    }

}
