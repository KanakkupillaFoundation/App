using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

/// <summary>Temporarily removes an owned document workflow from the visible UI during authentication.</summary>
public interface IAuthenticationNavigation
{
    IAuthenticationNavigationSuspension SuspendForAuthentication();
}

public interface IAuthenticationNavigationSuspension : IDisposable
{
    ViewModelBase AuthenticationView { get; }
    bool TryResume();
}
