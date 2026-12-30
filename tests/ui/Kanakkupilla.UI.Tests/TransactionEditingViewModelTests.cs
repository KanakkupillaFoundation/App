using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class TransactionEditingViewModelTests : IAsyncLifetime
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
    public async Task EditTransfer_LoadsEveryFieldAndPersistsBothAccounts()
    {
        var sourceId = Guid.NewGuid();
        var destinationId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        var transactionService = new RecordingTransactionService(new TransactionDto(
            transactionId,
            sourceId,
            "Main",
            250m,
            Currency.INR,
            TransactionType.Transfer,
            "transfer",
            "Account Transfer",
            "Reserve movement",
            new DateOnly(2026, 7, 18),
            ["reserve"],
            false,
            destinationId,
            "Reserve"));
        var accountService = new StubAccountService(
        [
            new AccountSummaryDto(
                sourceId, "Main", AccountType.Savings, Currency.INR, 1_000m, null, false, 0),
            new AccountSummaryDto(
                destinationId, "Reserve", AccountType.Savings, Currency.INR, 500m, null, false, 1),
        ]);
        var navigation = new RecordingNavigationService();
        var viewModel = new AddEditTransactionViewModel(
            navigation,
            transactionService,
            new StubTransactionCaptureService(),
            accountService,
            new FixedTimeProvider(),
            _work)
        {
            EditingId = transactionId,
        };

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.IsEditing);
        Assert.True(viewModel.IsTransfer);
        Assert.Equal(sourceId, viewModel.SelectedAccountId);
        Assert.Equal(destinationId, viewModel.SelectedTransferAccount?.Id);
        Assert.Equal("250", viewModel.AmountText);
        Assert.Equal("transfer", viewModel.Category);
        Assert.Equal("2026-07-18", viewModel.TransactionDateText);
        Assert.Equal(["reserve"], viewModel.SelectedTags);

        viewModel.CorrectionReason = "Bank statement showed the corrected transfer.";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsConfirming);
        Assert.Null(transactionService.LastUpdate);
        var expectedCategory = Assert.IsType<TransactionCategoryChoice>(viewModel.SelectedCategory).Label;
        Assert.Equal("Transfer", viewModel.ConfirmationTypeText);
        Assert.Equal("Main - Savings to Reserve - Savings", viewModel.ConfirmationAccountText);
        Assert.Equal(expectedCategory, viewModel.ConfirmationCategoryText);
        Assert.Equal($"{new DateOnly(2026, 7, 18):dd MMM yyyy}", viewModel.ConfirmationDateText);
        Assert.Equal($"INR {250m:0.00}", viewModel.ConfirmationAmountText);
        Assert.Equal($"Transfer | Main - Savings to Reserve - Savings | {expectedCategory} | {new DateOnly(2026, 7, 18):dd MMM yyyy}",
            viewModel.ConfirmationSummary);
        Assert.Equal("Review correction", viewModel.ConfirmationTitle);

        await viewModel.ConfirmSaveCommand.ExecuteAsync(null);

        var update = Assert.IsType<UpdateCall>(transactionService.LastUpdate);
        Assert.Equal(transactionId, update.TransactionId);
        Assert.Equal(sourceId, update.AccountId);
        Assert.Equal(destinationId, update.TransferToAccountId);
        Assert.Equal(TransactionType.Transfer, update.Type);
        Assert.Equal(["reserve"], update.Tags);
        Assert.Equal("Bank statement showed the corrected transfer.", update.CorrectionReason);
        Assert.True(navigation.NavigatedToDashboard);
        Assert.Equal("Correction saved locally. Do not repeat this correction.", viewModel.StatusText);
        await viewModel.OnNavigatedFromAsync();
        Assert.Empty(viewModel.StatusText);
    }

    [Fact]
    public async Task EditSplitExpense_HydratesAndPersistsExactAllocations()
    {
        var accountId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        var transactionService = new RecordingTransactionService(new TransactionDto(
            transactionId,
            accountId,
            "Main",
            1_000m,
            Currency.INR,
            TransactionType.Expense,
            "split",
            "Split transaction",
            "Household shop",
            new DateOnly(2026, 7, 18),
            [],
            false,
            SplitAllocations:
            [
                new TransactionSplitDto(Guid.NewGuid(), "food", "Food & Dining", 650m, 0),
                new TransactionSplitDto(Guid.NewGuid(), "transport", "Transport", 350m, 1),
            ]));
        var accountService = new StubAccountService(
        [
            new AccountSummaryDto(
                accountId, "Main", AccountType.Savings, Currency.INR, 1_000m, null, false, 0),
        ]);
        var viewModel = new AddEditTransactionViewModel(
            new RecordingNavigationService(),
            transactionService,
            new StubTransactionCaptureService(),
            accountService,
            new FixedTimeProvider(),
            _work)
        {
            EditingId = transactionId,
        };

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.IsSplit);
        Assert.Collection(
            viewModel.SplitAllocations,
            split => Assert.Equal(("food", "650"), (split.SelectedCategory?.Key, split.AmountText)),
            split => Assert.Equal(("transport", "350"), (split.SelectedCategory?.Key, split.AmountText)));

        viewModel.CorrectionReason = "Receipt allocation corrected";
        await viewModel.SaveCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsConfirming);
        Assert.Null(transactionService.LastUpdate);
        Assert.Equal("Expense", viewModel.ConfirmationTypeText);
        Assert.Equal("Main - Savings", viewModel.ConfirmationAccountText);
        Assert.Equal("Split expense", viewModel.ConfirmationCategoryText);
        Assert.Equal($"{new DateOnly(2026, 7, 18):dd MMM yyyy}", viewModel.ConfirmationDateText);
        Assert.Equal($"INR {1_000m:0.00}", viewModel.ConfirmationAmountText);
        Assert.Equal($"Expense | Main - Savings | Split expense | {new DateOnly(2026, 7, 18):dd MMM yyyy}",
            viewModel.ConfirmationSummary);
        await viewModel.ConfirmSaveCommand.ExecuteAsync(null);

        var update = Assert.IsType<UpdateCall>(transactionService.LastUpdate);
        Assert.Collection(
            update.Splits,
            split => Assert.Equal(("food", 650m), (split.Category, split.Amount)),
            split => Assert.Equal(("transport", 350m), (split.Category, split.Amount)));
    }

    private sealed record UpdateCall(
        Guid TransactionId,
        Guid AccountId,
        TransactionType Type,
        Guid? TransferToAccountId,
        IReadOnlyList<string> Tags,
        string CorrectionReason,
        IReadOnlyList<TransactionSplitInput> Splits);

    private sealed class RecordingTransactionService(TransactionDto transaction)
        : ITransactionService
    {
        public UpdateCall? LastUpdate { get; private set; }

        public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<TransactionDto?>(id == transaction.Id ? transaction : null);

        public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
            DateOnly from,
            DateOnly to,
            Guid? accountId = null,
            TransactionType? type = null,
            string? category = null,
            string? searchText = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TransactionDto>>([]);

        public Task<Guid> AddAsync(
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
            => throw new InvalidOperationException("The edit test must not add a transaction.");

        public Task CorrectAsync(
            Guid id,
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string correctionReason,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
        {
            LastUpdate = new UpdateCall(
                id,
                accountId,
                type,
                transferToAccountId,
                tagNames?.ToList() ?? [],
                correctionReason,
                splits ?? []);
            return Task.CompletedTask;
        }

        public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CategorySummaryDto>>([]);
    }

    private sealed class StubAccountService(IReadOnlyList<AccountSummaryDto> accounts)
        : IAccountService
    {
        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult(accounts);

        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(accounts.FirstOrDefault(account => account.Id == id));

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
            => Task.FromResult(0m);
    }

    private sealed class StubTransactionCaptureService : ITransactionCaptureService
    {
        public Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default)
            => Task.FromResult(new TransactionCaptureStateDto([], []));

        public Task RememberDefaultAsync(
            TransactionType transactionType,
            Guid accountId,
            string category,
            Guid? transferToAccountId = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<TransactionCaptureTemplateDto> SaveTemplateAsync(
            string name,
            decimal amount,
            TransactionType transactionType,
            Guid accountId,
            string category,
            Guid? transferToAccountId = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public bool NavigatedToDashboard { get; private set; }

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
        {
        }

        public void NavigateTo<TViewModel>(Action<TViewModel> configure)
            where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo(ViewModelBase viewModel)
        {
        }

        public bool TryHandleBackRequest() => false;

        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        {
            NavigatedToDashboard = typeof(TViewModel) == typeof(DashboardViewModel);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
            => new(2026, 7, 18, 12, 0, 0, TimeSpan.Zero);
    }
}
