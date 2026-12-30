using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
#if MACOS
using Kanakkupilla.Platform.Apple;
#elif WINDOWS
using Kanakkupilla.Platform.Desktop.Services.Windows;
#endif

namespace Kanakkupilla.Platform.Desktop.Services;

internal static class DesktopLocalNotificationFactory
{
    public static ILocalNotificationService Create(IAppWorkLifetime work)
    {
#if MACOS
        return new AppleLocalNotificationService(work);
#elif WINDOWS
        return new WindowsLocalNotificationService();
#else
        return new UnavailableLocalNotificationService();
#endif
    }
}
