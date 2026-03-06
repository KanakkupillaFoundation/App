using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Budget list tab — shows active budgets with usage progress bars.
/// </summary>
public partial class BudgetListViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IBudgetService _budgetService;

    public override string Title => "Budgets";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    public ObservableCollection<BudgetCardViewModel> Budgets { get; } = new();

    public BudgetListViewModel(
        INavigationService navigationService,
        IBudgetService budgetService)
    {
        _navigationService = navigationService;
        _budgetService = budgetService;
    }

    public override async Task OnNavigatedToAsync()
    {
        await LoadBudgetsAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadBudgetsAsync();
    }

    private async Task LoadBudgetsAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        try
        {
            var budgets = await _budgetService.GetAllStatusAsync();

            Budgets.Clear();
            foreach (var b in budgets)
            {
                Budgets.Add(new BudgetCardViewModel
                {
                    Id = b.Id,
                    CategoryDisplayName = b.CategoryDisplayName,
                    FormattedLimit = CurrencyFormatter.Format(b.LimitAmount, b.Currency),
                    FormattedSpent = CurrencyFormatter.Format(b.SpentAmount, b.Currency),
                    FormattedRemaining = CurrencyFormatter.Format(b.RemainingAmount, b.Currency),
                    UsagePercentage = b.UsagePercentage,
                    FrequencyLabel = b.Frequency.ToString(),
                });
            }

            IsEmpty = Budgets.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void AddBudget()
    {
        _navigationService.NavigateTo<AddEditBudgetViewModel>();
    }

    [RelayCommand]
    private async Task DeleteBudgetAsync(Guid id)
    {
        await _budgetService.DeleteAsync(id);
        await LoadBudgetsAsync();
    }
}

/// <summary>
/// Budget card for the budget list — shows category, limit, spent, and progress.
/// </summary>
public sealed class BudgetCardViewModel
{
    public Guid Id { get; init; }
    public string CategoryDisplayName { get; init; } = string.Empty;
    public string FormattedLimit { get; init; } = string.Empty;
    public string FormattedSpent { get; init; } = string.Empty;
    public string FormattedRemaining { get; init; } = string.Empty;
    public double UsagePercentage { get; init; }
    public bool IsOverBudget => UsagePercentage > 1.0;
    public bool IsNearLimit => UsagePercentage is > 0.8 and <= 1.0;
    public string FrequencyLabel { get; init; } = string.Empty;
}
