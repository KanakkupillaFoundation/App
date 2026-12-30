using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class AccountDeletionViewModelTests
{
    [Theory]
    [InlineData(AccountDeletionResult.Deleted, "deleted locally")]
    [InlineData(AccountDeletionResult.Archived, "was archived instead")]
    public async Task DeleteCommand_ConfirmsAndReportsHistorySafeOutcome(
        AccountDeletionResult result,
        string expectedStatus)
    {
        await RunAccountUiAsync(async () =>
        {
            var service = new RecordingAccountService(result);
            var viewModel = new AccountListViewModel(
                new StubNavigationService(),
                service,
                new StubCurrentUserProvider());
            await viewModel.OnNavigatedToAsync();
            var account = Assert.Single(viewModel.Accounts);

            await viewModel.DeleteAccountCommand.ExecuteAsync(account);

            Assert.False(service.DeleteCalled);
            Assert.True(account.IsDeletePending);
            Assert.Contains("archived to preserve the ledger", viewModel.AccountActionStatus);

            await viewModel.DeleteAccountCommand.ExecuteAsync(account);

            Assert.True(service.DeleteCalled);
            Assert.Contains(expectedStatus, viewModel.AccountActionStatus);

        });
    }

    private sealed class RecordingAccountService(AccountDeletionResult result) : IAccountService
    {
        private readonly Guid _accountId = Guid.NewGuid();

        public bool DeleteCalled { get; private set; }

        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AccountSummaryDto>>(
            [
                new AccountSummaryDto(
                    _accountId,
                    "Main",
                    AccountType.Savings,
                    Currency.INR,
                    100m,
                    null,
                    false,
                    0),
            ]);

        public Task<AccountSummaryDto?> GetByIdAsync(
            Guid id,
            CancellationToken ct = default)
            => throw new NotSupportedException();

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

        public Task<AccountDeletionResult> DeleteAsync(
            Guid id,
            CancellationToken ct = default)
        {
            DeleteCalled = true;
            return Task.FromResult(result);
        }

        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => Task.FromResult(100m);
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

    private sealed class StubNavigationService : INavigationService
    {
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
            => throw new NotSupportedException();

        public void NavigateTo<TViewModel>(Action<TViewModel> configure)
            where TViewModel : ViewModelBase
            => throw new NotSupportedException();

        public void NavigateTo(ViewModelBase viewModel)
            => throw new NotSupportedException();

        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();
    }
    private static async Task RunAccountUiAsync(Func<Task> body)
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch<bool>(async () => { await body(); return true; }, CancellationToken.None);
    }

}
