using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Add or edit a transaction. Supports expense, income, and transfer types.
/// Category selection uses CategoryThemeConfig keys.
/// </summary>
public partial class AddEditTransactionViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly ITransactionService _transactionService;
    private readonly IAccountService _accountService;
    private readonly TimeProvider _timeProvider;

    public override string Title => IsEditing ? "Edit Transaction" : "Add Transaction";

    /// <summary>Non-null when editing an existing transaction.</summary>
    public Guid? EditingId { get; init; }
    public bool IsEditing => EditingId.HasValue;

    [ObservableProperty]
    private decimal _amount;

    [ObservableProperty]
    private TransactionType _transactionType = TransactionType.Expense;

    [ObservableProperty]
    private string _category = string.Empty;

    [ObservableProperty]
    private DateOnly _transactionDate;

    [ObservableProperty]
    private string? _note;

    [ObservableProperty]
    private string _tagInput = string.Empty;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private Guid? _selectedAccountId;

    public ObservableCollection<string> SelectedTags { get; } = new();
    public ObservableCollection<AccountSummaryDto> Accounts { get; } = new();

    /// <summary>All transaction categories from CategoryThemeConfig.</summary>
    public IReadOnlyList<string> AvailableCategories { get; } =
        CategoryThemeConfig.TransactionCategoryKeys.ToList().AsReadOnly();

    public AddEditTransactionViewModel(
        INavigationService navigationService,
        ITransactionService transactionService,
        IAccountService accountService,
        TimeProvider timeProvider)
    {
        _navigationService = navigationService;
        _transactionService = transactionService;
        _accountService = accountService;
        _timeProvider = timeProvider;
        _transactionDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
    }

    public override async Task OnNavigatedToAsync()
    {
        var accounts = await _accountService.GetAllAsync();
        Accounts.Clear();
        foreach (var a in accounts.Where(a => !a.IsArchived))
            Accounts.Add(a);

        SelectedAccountId ??= Accounts.FirstOrDefault()?.Id;
    }

    [RelayCommand]
    private void SelectType(TransactionType type)
    {
        TransactionType = type;
        Category = string.Empty;
    }

    [RelayCommand]
    private void SelectCategory(string category)
    {
        Category = category;
    }

    [RelayCommand]
    private void AddTag()
    {
        var tag = TagInput.Trim();
        if (!string.IsNullOrEmpty(tag) && !SelectedTags.Contains(tag))
        {
            SelectedTags.Add(tag);
            TagInput = string.Empty;
        }
    }

    [RelayCommand]
    private void RemoveTag(string tag)
    {
        SelectedTags.Remove(tag);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (Amount <= 0 || string.IsNullOrEmpty(Category) || SelectedAccountId is null) return;

        IsSaving = true;
        try
        {
            if (IsEditing)
            {
                await _transactionService.UpdateAsync(
                    EditingId!.Value, Amount, TransactionType,
                    Category, TransactionDate, Note, SelectedTags);
            }
            else
            {
                await _transactionService.AddAsync(
                    SelectedAccountId.Value, Amount, TransactionType,
                    Category, TransactionDate, Note, tagNames: SelectedTags);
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
