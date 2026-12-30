namespace Kanakkupilla.UI.Services;

/// <summary>
/// Gives the active screen first refusal for a platform or keyboard back request.
/// </summary>
public interface IBackNavigationHandler
{
    bool CanHandleBackRequest { get; }

    bool HandleBackRequested();

    event Action? BackNavigationStateChanged;
}
