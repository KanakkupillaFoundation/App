using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Home dashboard ViewModel showing financial overview:
/// total balance, month income/expense, budget health, recent transactions, daily tip.
/// </summary>
public partial class HomeViewModel : ViewModelBase
{
    private readonly IAccountService _accountService;
    private readonly ITransactionService _transactionService;
    private readonly IBudgetService _budgetService;
    private readonly IDailyTipService _dailyTipService;
    private readonly INavigationService _navigationService;
    private readonly TimeProvider _timeProvider;

    private const int RecentTransactionCount = 5;
    private const int RecentTransactionDays = 30;

    // Budget health thresholds — extracted for clarity and future configurability.
    private const double BudgetThresholdOnTrack = 0.5;
    private const double BudgetThresholdWatch = 0.8;
    private const double BudgetThresholdNearLimit = 1.0;

    public override string Title => "Home";

    // ── Balance card ──────────────────────────────────────────────
    [ObservableProperty]
    private string _totalBalanceFormatted = CurrencyFormatter.Format(0, Currency.INR);

    // ── Month income / expense summary ────────────────────────────
    [ObservableProperty]
    private string _monthIncomeFormatted = CurrencyFormatter.Format(0, Currency.INR);

    [ObservableProperty]
    private string _monthExpenseFormatted = CurrencyFormatter.Format(0, Currency.INR);

    // ── Budget health ────────────────────────────────────────────
    [ObservableProperty]
    private double _budgetHealthPercentage;

    [ObservableProperty]
    private string _budgetHealthLabel = Res("Dashboard.NoBudgets", "No budgets");

    [ObservableProperty]
    private bool _hasBudgets;

    // ── Daily tip ────────────────────────────────────────────────
    [ObservableProperty]
    private DailyTipDto? _todaysTip;

    [ObservableProperty]
    private bool _hasTip;

    // ── Recent transactions ──────────────────────────────────────
    public ObservableCollection<TransactionDto> RecentTransactions { get; } = new();

    [ObservableProperty]
    private bool _hasRecentTransactions;

    // ── Loading state ────────────────────────────────────────────
    [ObservableProperty]
    private bool _isLoading;

    public HomeViewModel(
        IAccountService accountService,
        ITransactionService transactionService,
        IBudgetService budgetService,
        IDailyTipService dailyTipService,
        INavigationService navigationService,
        TimeProvider timeProvider)
    {
        _accountService = accountService;
        _transactionService = transactionService;
        _budgetService = budgetService;
        _dailyTipService = dailyTipService;
        _navigationService = navigationService;
        _timeProvider = timeProvider;
    }

    public override async Task OnNavigatedToAsync()
    {
        await LoadDashboardAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadDashboardAsync();
    }

    [RelayCommand]
    private void ViewAllTransactions()
    {
        _navigationService.NavigateTo<TransactionListViewModel>();
    }

    [RelayCommand]
    private void AddTransaction()
    {
        _navigationService.NavigateTo<AddEditTransactionViewModel>();
    }

    private async Task LoadDashboardAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        try
        {
            await Task.WhenAll(
                LoadBalanceAsync(),
                LoadMonthSummaryAsync(),
                LoadRecentTransactionsAsync(),
                LoadBudgetHealthAsync(),
                LoadDailyTipAsync());
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadBalanceAsync()
    {
        var total = await _accountService.GetTotalBalanceAsync();
        TotalBalanceFormatted = CurrencyFormatter.Format(total, Currency.INR);
    }

    private async Task LoadMonthSummaryAsync()
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        var transactions = await _transactionService.GetByDateRangeAsync(monthStart, monthEnd);

        decimal income = 0, expense = 0;
        foreach (var tx in transactions)
        {
            if (tx.TransactionType == TransactionType.Income)
                income += tx.Amount;
            else if (tx.TransactionType == TransactionType.Expense)
                expense += tx.Amount;
        }

        MonthIncomeFormatted = CurrencyFormatter.Format(income, Currency.INR);
        MonthExpenseFormatted = CurrencyFormatter.Format(expense, Currency.INR);
    }

    private async Task LoadBudgetHealthAsync()
    {
        var budgets = await _budgetService.GetAllStatusAsync();
        HasBudgets = budgets.Count > 0;

        if (!HasBudgets)
        {
            BudgetHealthPercentage = 0;
            BudgetHealthLabel = Res("Dashboard.NoBudgets", "No budgets");
            return;
        }

        decimal totalLimit = 0, totalSpent = 0;
        foreach (var b in budgets)
        {
            totalLimit += b.LimitAmount;
            totalSpent += b.SpentAmount;
        }

        var pct = totalLimit > 0 ? (double)(totalSpent / totalLimit) : 0;
        BudgetHealthPercentage = Math.Clamp(pct, 0, 1);
        BudgetHealthLabel = pct switch
        {
            <= BudgetThresholdOnTrack => Res("Dashboard.BudgetOnTrack", "On track"),
            <= BudgetThresholdWatch => Res("Dashboard.BudgetWatch", "Watch spending"),
            <= BudgetThresholdNearLimit => Res("Dashboard.BudgetNearLimit", "Near limit"),
            _ => Res("Dashboard.BudgetOver", "Over budget"),
        };
    }

    private async Task LoadRecentTransactionsAsync()
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var thirtyDaysAgo = today.AddDays(-RecentTransactionDays);

        var transactions = await _transactionService.GetByDateRangeAsync(thirtyDaysAgo, today);

        RecentTransactions.Clear();
        var count = 0;
        foreach (var tx in transactions.OrderByDescending(t => t.TransactionDate))
        {
            if (count >= RecentTransactionCount) break;
            RecentTransactions.Add(tx);
            count++;
        }

        HasRecentTransactions = RecentTransactions.Count > 0;
    }

    private async Task LoadDailyTipAsync()
    {
        var tips = await _dailyTipService.GetTodaysTipsAsync();
        TodaysTip = tips.Count > 0 ? tips[0] : null;
        HasTip = TodaysTip is not null;
    }

    /// <summary>
    /// Reads a localized string from the current AXAML resource dictionary.
    /// Returns <paramref name="fallback"/> if the key is not found.
    /// </summary>
    private static string Res(string key, string fallback)
    {
        if (Avalonia.Application.Current?.TryFindResource(key, out var value) == true
            && value is string s)
        {
            return s;
        }
        return fallback;
    }
}
