using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Platform.Desktop.Services;

public sealed class DesktopAccessibilityService : IAccessibilityService
{
    public double FontScale => 1.0;

    public event Action<double>? FontScaleChanged
    {
        add { }
        remove { }
    }
}
