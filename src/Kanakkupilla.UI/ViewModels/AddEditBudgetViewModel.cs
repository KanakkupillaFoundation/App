using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Add or edit a budget. Links to an expense category with a spending limit.
/// </summary>
public partial class AddEditBudgetViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IBudgetService _budgetService;

    public override string Title => IsEditing ? "Edit Budget" : "Add Budget";

    public Guid? EditingId { get; init; }
    public bool IsEditing => EditingId.HasValue;

    [ObservableProperty]
    private string _category = string.Empty;

    [ObservableProperty]
    private decimal _limitAmount;

    [ObservableProperty]
    private Frequency _frequency = Frequency.Monthly;

    [ObservableProperty]
    private DateOnly? _endDate;

    [ObservableProperty]
    private bool _isSaving;

    /// <summary>Available categories for budget assignment.</summary>
    public IReadOnlyList<string> AvailableCategories { get; } =
        CategoryThemeConfig.TransactionCategoryKeys.ToList().AsReadOnly();

    public AddEditBudgetViewModel(
        INavigationService navigationService,
        IBudgetService budgetService)
    {
        _navigationService = navigationService;
        _budgetService = budgetService;
    }

    [RelayCommand]
    private void SelectCategory(string category)
    {
        Category = category;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (LimitAmount <= 0 || string.IsNullOrEmpty(Category)) return;

        IsSaving = true;
        try
        {
            if (IsEditing)
            {
                await _budgetService.UpdateAsync(EditingId!.Value, LimitAmount, Frequency, EndDate);
            }
            else
            {
                await _budgetService.AddAsync(Category, LimitAmount, Frequency, endDate: EndDate);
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
