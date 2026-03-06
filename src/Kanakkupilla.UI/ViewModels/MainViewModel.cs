using CommunityToolkit.Mvvm.ComponentModel;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;

    [ObservableProperty]
    private ViewModelBase? _currentPage;

    public override string Title => "Kanakkupilla";

    public MainViewModel(INavigationService navigationService)
    {
        _navigationService = navigationService;
        _navigationService.CurrentViewChanged += OnCurrentViewChanged;
    }

    private void OnCurrentViewChanged(ViewModelBase newView)
    {
        CurrentPage = newView;
    }

    /// <summary>
    /// Defensive cleanup — MainViewModel is the root and never navigated away from,
    /// but correct lifecycle management prevents leaks if architecture evolves.
    /// </summary>
    public override Task OnNavigatedFromAsync()
    {
        _navigationService.CurrentViewChanged -= OnCurrentViewChanged;
        return Task.CompletedTask;
    }
}
