using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

public static class NavigationServiceExtensions
{
    public static void GoBackOrNavigateAndClear<TViewModel>(this INavigationService navigation)
        where TViewModel : ViewModelBase
    {
        ArgumentNullException.ThrowIfNull(navigation);

        if (!navigation.TryGoBack())
            navigation.NavigateAndClear<TViewModel>();
    }
}
