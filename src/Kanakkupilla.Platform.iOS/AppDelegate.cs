using Avalonia;
using Avalonia.iOS;
using Foundation;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Platform.iOS.Services;
using Kanakkupilla.UI;
using Microsoft.Extensions.DependencyInjection;
using UIKit;

namespace Kanakkupilla.Platform.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        App.PlatformServiceRegistration = services =>
        {
            // Platform-specific services (registered before Infrastructure so they're available)
            var secureStorage = new IosSecureStorageService();
            services.AddSingleton<ISecureStorageService>(secureStorage);
            services.AddSingleton<IAccessibilityService, IosAccessibilityService>();

            // Get or generate the database encryption key
            var encryptionKey = EncryptionKeyProvider.GetOrCreate(secureStorage);

            // Infrastructure (composition root — only platform projects wire this)
            services.AddInfrastructure(
                DatabasePathProvider.GetDefaultDatabasePath(), encryptionKey);
        };

        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }

}
