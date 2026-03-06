using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Account list — accessible from the dashboard.
/// Shows all user accounts with current balances.
/// </summary>
public partial class AccountListViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IAccountService _accountService;

    public override string Title => "Accounts";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _totalBalanceFormatted = CurrencyFormatter.Format(0, Currency.INR);

    public ObservableCollection<AccountCardViewModel> Accounts { get; } = new();

    public AccountListViewModel(
        INavigationService navigationService,
        IAccountService accountService)
    {
        _navigationService = navigationService;
        _accountService = accountService;
    }

    public override async Task OnNavigatedToAsync()
    {
        await LoadAccountsAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadAccountsAsync();
    }

    private async Task LoadAccountsAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        try
        {
            var accounts = await _accountService.GetAllAsync();
            var totalBalance = await _accountService.GetTotalBalanceAsync();

            Accounts.Clear();
            foreach (var a in accounts)
            {
                Accounts.Add(new AccountCardViewModel
                {
                    Id = a.Id,
                    Name = a.Name,
                    AccountType = a.AccountType,
                    FormattedBalance = CurrencyFormatter.Format(a.CurrentBalance, a.Currency),
                    IconKey = a.IconKey,
                    IsArchived = a.IsArchived,
                });
            }

            TotalBalanceFormatted = CurrencyFormatter.Format(totalBalance, Currency.INR);
            IsEmpty = Accounts.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void AddAccount()
    {
        _navigationService.NavigateTo<AddEditAccountViewModel>();
    }

    [RelayCommand]
    private void EditAccount(AccountCardViewModel account)
    {
        var vm = new AddEditAccountViewModel(_navigationService, _accountService)
        {
            EditingId = account.Id,
            Name = account.Name,
            AccountType = account.AccountType,
        };
        _navigationService.NavigateTo(vm);
    }

    [RelayCommand]
    private async Task ArchiveAccountAsync(Guid id)
    {
        await _accountService.ArchiveAsync(id);
        await LoadAccountsAsync();
    }

    [RelayCommand]
    private async Task DeleteAccountAsync(Guid id)
    {
        await _accountService.DeleteAsync(id);
        await LoadAccountsAsync();
    }
}

/// <summary>
/// Account card for the accounts list.
/// </summary>
public sealed class AccountCardViewModel
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public AccountType AccountType { get; init; }
    public string AccountTypeLabel => AccountType.ToString();
    public string FormattedBalance { get; init; } = string.Empty;
    public string? IconKey { get; init; }
    public bool IsArchived { get; init; }
}
