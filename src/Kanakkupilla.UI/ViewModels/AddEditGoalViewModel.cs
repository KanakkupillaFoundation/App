using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Add or edit a savings goal with target amount and optional deadline.
/// </summary>
public partial class AddEditGoalViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IGoalService _goalService;

    public override string Title => IsEditing ? "Edit Goal" : "Add Goal";

    public Guid? EditingId { get; init; }
    public bool IsEditing => EditingId.HasValue;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private decimal _targetAmount;

    [ObservableProperty]
    private Currency _currency = Currency.INR;

    [ObservableProperty]
    private DateOnly? _targetDate;

    [ObservableProperty]
    private string? _iconKey;

    [ObservableProperty]
    private bool _isSaving;

    public AddEditGoalViewModel(
        INavigationService navigationService,
        IGoalService goalService)
    {
        _navigationService = navigationService;
        _goalService = goalService;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (TargetAmount <= 0 || string.IsNullOrEmpty(Name)) return;

        IsSaving = true;
        try
        {
            if (IsEditing)
            {
                await _goalService.UpdateAsync(
                    EditingId!.Value, Name, TargetAmount, TargetDate, IconKey);
            }
            else
            {
                await _goalService.AddAsync(
                    Name, TargetAmount, Currency, TargetDate, IconKey);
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
