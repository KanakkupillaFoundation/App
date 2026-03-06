using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

public interface INavigationService
{
    ViewModelBase? CurrentView { get; }
    void NavigateTo<TViewModel>() where TViewModel : ViewModelBase;
    void NavigateTo(ViewModelBase viewModel);
    void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase;
    event Action<ViewModelBase>? CurrentViewChanged;
}
