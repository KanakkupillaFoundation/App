using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

public interface INavigationService
{
    ViewModelBase? CurrentView { get; }
    bool CanGoBack { get; }
    bool CanHandleBackRequest { get; }
    void NavigateTo<TViewModel>() where TViewModel : ViewModelBase;

    /// <summary>
    /// Resolves <typeparamref name="TViewModel"/> from DI, applies the configuration callback,
    /// then navigates to it. Use this to set properties (e.g. EditingId) before navigation.
    /// </summary>
    void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase;

    void NavigateTo(ViewModelBase viewModel);
    bool TryHandleBackRequest();
    bool TryGoBack();
    void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase;
    event Action<ViewModelBase>? CurrentViewChanged;
    event Action<bool>? BackRequestAvailabilityChanged;
}
