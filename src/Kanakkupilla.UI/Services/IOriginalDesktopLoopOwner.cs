using Avalonia.Controls.ApplicationLifetimes;

namespace Kanakkupilla.UI.Services;

/// <summary>Actual original Desktop loop's managed App/closed-child receiver.</summary>
/// <remarks>No native, SQL, provider, bootstrap or final authority is supplied here.</remarks>
public interface IOriginalDesktopLoopOwner
{
    void ReceiveOriginalApplication(App sameApplication,
        IClassicDesktopStyleApplicationLifetime actualLifetime);
    void ReceiveOriginalChildrenDrain(App sameApplication, Task exactChildrenFullTask);
    void RequireOriginalLoopReturned(App sameApplication, Task exactChildrenFullTask);
}
