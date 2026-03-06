using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Goals list tab — shows active savings goals with progress indicators.
/// </summary>
public partial class GoalListViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IGoalService _goalService;

    public override string Title => "Goals";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    public ObservableCollection<GoalCardViewModel> Goals { get; } = new();

    public GoalListViewModel(
        INavigationService navigationService,
        IGoalService goalService)
    {
        _navigationService = navigationService;
        _goalService = goalService;
    }

    public override async Task OnNavigatedToAsync()
    {
        await LoadGoalsAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadGoalsAsync();
    }

    private async Task LoadGoalsAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        try
        {
            var goals = await _goalService.GetAllProgressAsync();

            Goals.Clear();
            foreach (var g in goals)
            {
                Goals.Add(new GoalCardViewModel
                {
                    Id = g.Id,
                    Name = g.Name,
                    FormattedTarget = CurrencyFormatter.Format(g.TargetAmount, g.Currency),
                    FormattedSaved = CurrencyFormatter.Format(g.SavedAmount, g.Currency),
                    FormattedRemaining = CurrencyFormatter.Format(g.RemainingAmount, g.Currency),
                    CompletionPercentage = g.CompletionPercentage,
                    TargetDateLabel = g.TargetDate?.ToString("dd MMM yyyy"),
                    IsOnTrack = g.IsOnTrack,
                    IsCompleted = g.IsCompleted,
                    IconKey = g.IconKey,
                });
            }

            IsEmpty = Goals.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void AddGoal()
    {
        _navigationService.NavigateTo<AddEditGoalViewModel>();
    }

    [RelayCommand]
    private async Task ArchiveGoalAsync(Guid id)
    {
        await _goalService.ArchiveAsync(id);
        await LoadGoalsAsync();
    }

    [RelayCommand]
    private async Task DeleteGoalAsync(Guid id)
    {
        await _goalService.DeleteAsync(id);
        await LoadGoalsAsync();
    }
}

/// <summary>
/// Goal card for the goals list — shows name, target, saved, and progress.
/// </summary>
public sealed class GoalCardViewModel
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string FormattedTarget { get; init; } = string.Empty;
    public string FormattedSaved { get; init; } = string.Empty;
    public string FormattedRemaining { get; init; } = string.Empty;
    public double CompletionPercentage { get; init; }
    public string? TargetDateLabel { get; init; }
    public bool IsOnTrack { get; init; }
    public bool IsCompleted { get; init; }
    public string? IconKey { get; init; }
}
