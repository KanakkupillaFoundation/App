using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Add or edit a financial account.
/// Supports all Indian account types (Savings, Current, Wallet, FD, RD, etc.).
/// </summary>
public partial class AddEditAccountViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IAccountService _accountService;

    public override string Title => IsEditing ? "Edit Account" : "Add Account";

    public Guid? EditingId { get; init; }
    public bool IsEditing => EditingId.HasValue;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private AccountType _accountType = AccountType.Savings;

    [ObservableProperty]
    private decimal _initialBalance;

    [ObservableProperty]
    private Currency _currency = Currency.INR;

    [ObservableProperty]
    private bool _isSaving;

    /// <summary>All available account types for selection.</summary>
    public IReadOnlyList<AccountType> AccountTypes { get; } =
        Enum.GetValues<AccountType>();

    public AddEditAccountViewModel(
        INavigationService navigationService,
        IAccountService accountService)
    {
        _navigationService = navigationService;
        _accountService = accountService;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(Name)) return;

        IsSaving = true;
        try
        {
            if (IsEditing)
            {
                await _accountService.UpdateAsync(EditingId!.Value, Name, AccountType);
            }
            else
            {
                await _accountService.AddAsync(Name, AccountType, InitialBalance, Currency);
            }

            _navigationService.NavigateAndClear<DashboardViewModel>();
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _navigationService.NavigateAndClear<DashboardViewModel>();
    }
}
