using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Transaction list tab — shows recent transactions grouped by date.
/// Supports date range filtering and account selection.
/// </summary>
public partial class TransactionListViewModel : ViewModelBase
{
    private const int DefaultPeriodDays = 30;

    private readonly INavigationService _navigationService;
    private readonly ITransactionService _transactionService;
    private readonly TimeProvider _timeProvider;

    public override string Title => "Transactions";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private DateOnly _fromDate;

    [ObservableProperty]
    private DateOnly _toDate;

    [ObservableProperty]
    private string _periodLabel = string.Empty;

    public ObservableCollection<TransactionGroupViewModel> TransactionGroups { get; } = new();

    public TransactionListViewModel(
        INavigationService navigationService,
        ITransactionService transactionService,
        TimeProvider timeProvider)
    {
        _navigationService = navigationService;
        _transactionService = transactionService;
        _timeProvider = timeProvider;

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        _toDate = today;
        _fromDate = today.AddDays(-DefaultPeriodDays);
        UpdatePeriodLabel();
    }

    public override async Task OnNavigatedToAsync()
    {
        UpdatePeriodLabel();
        await LoadTransactionsAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadTransactionsAsync();
    }

    private async Task LoadTransactionsAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        try
        {
            var transactions = await _transactionService.GetByDateRangeAsync(FromDate, ToDate);

            TransactionGroups.Clear();

            var grouped = transactions
                .OrderByDescending(t => t.TransactionDate)
                .GroupBy(t => t.TransactionDate);

            var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            foreach (var group in grouped)
            {
                var groupVm = new TransactionGroupViewModel(group.Key, today);
                foreach (var tx in group)
                {
                    groupVm.Transactions.Add(new TransactionItemViewModel
                    {
                        Id = tx.Id,
                        Category = tx.Category,
                        CategoryDisplayName = tx.CategoryDisplayName,
                        Note = tx.Note,
                        FormattedAmount = CurrencyFormatter.Format(tx.Amount, tx.Currency),
                        TransactionType = tx.TransactionType,
                        Tags = tx.Tags,
                    });
                }
                TransactionGroups.Add(groupVm);
            }

            IsEmpty = TransactionGroups.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void AddTransaction()
    {
        _navigationService.NavigateTo<AddEditTransactionViewModel>();
    }

    [RelayCommand]
    private async Task DeleteTransactionAsync(Guid id)
    {
        await _transactionService.DeleteAsync(id);
        await LoadTransactionsAsync();
    }

    [RelayCommand]
    private async Task PreviousPeriodAsync()
    {
        FromDate = FromDate.AddDays(-DefaultPeriodDays);
        ToDate = ToDate.AddDays(-DefaultPeriodDays);
        UpdatePeriodLabel();
        await LoadTransactionsAsync();
    }

    [RelayCommand]
    private async Task NextPeriodAsync()
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var newTo = ToDate.AddDays(DefaultPeriodDays);
        if (newTo > today) newTo = today;
        ToDate = newTo;
        FromDate = ToDate.AddDays(-DefaultPeriodDays);
        UpdatePeriodLabel();
        await LoadTransactionsAsync();
    }

    private void UpdatePeriodLabel()
    {
        PeriodLabel = $"{FromDate:dd MMM} — {ToDate:dd MMM yyyy}";
    }
}

/// <summary>
/// Groups transactions by date for sectioned display.
/// </summary>
public partial class TransactionGroupViewModel : ObservableObject
{
    public DateOnly Date { get; }
    public string DateLabel { get; }
    public ObservableCollection<TransactionItemViewModel> Transactions { get; } = new();

    public TransactionGroupViewModel(DateOnly date, DateOnly today)
    {
        Date = date;
        DateLabel = date == today ? "Today"
            : date == today.AddDays(-1) ? "Yesterday"
            : date.ToString("dd MMM yyyy");
    }
}

/// <summary>
/// Single transaction row item for the list.
/// </summary>
public sealed class TransactionItemViewModel
{
    public Guid Id { get; init; }
    public string Category { get; init; } = string.Empty;
    public string CategoryDisplayName { get; init; } = string.Empty;
    public string? Note { get; init; }
    public string FormattedAmount { get; init; } = string.Empty;
    public TransactionType TransactionType { get; init; }
    public bool IsExpense => TransactionType == TransactionType.Expense;
    public IReadOnlyList<string> Tags { get; init; } = [];
}
