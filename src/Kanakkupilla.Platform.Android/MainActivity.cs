using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using Avalonia;
using Avalonia.Android;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Platform.Android.Services;
using Kanakkupilla.UI;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Platform.Android;

[Activity(
    Label = "Kanakkupilla",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        App.PlatformServiceRegistration = services =>
        {
            // Platform-specific services (registered before Infrastructure so they're available)
            var secureStorage = new AndroidSecureStorageService();
            services.AddSingleton<ISecureStorageService>(secureStorage);
            services.AddSingleton<IAccessibilityService, AndroidAccessibilityService>();

            // Get or generate the database encryption key
            var encryptionKey = EncryptionKeyProvider.GetOrCreate(secureStorage);

            // Infrastructure (composition root — only platform projects wire this)
            services.AddInfrastructure(
                DatabasePathProvider.GetDefaultDatabasePath(), encryptionKey);
        };

        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }

    protected override void OnResume()
    {
        base.OnResume();

        // Check if user changed system font size while app was in background
        if (App.Services?.GetService<IAccessibilityService>() is AndroidAccessibilityService a11y)
        {
            a11y.CheckForChanges();
        }
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Reinforce edge-to-edge after Avalonia initializes
        // (Avalonia may reset WindowCompat settings during its init)
        if (Window != null)
        {
            WindowCompat.SetDecorFitsSystemWindows(Window, false);

            // Deprecated on API 35+, but required for edge-to-edge on API 24–34.
            // Android 15 (API 35) enforces edge-to-edge automatically.
#pragma warning disable CA1422
            Window.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
            Window.SetNavigationBarColor(global::Android.Graphics.Color.Transparent);
#pragma warning restore CA1422

            // Contrast enforcement is disabled via XML theme attributes
            // (android:enforceStatusBarContrast and android:enforceNavigationBarContrast)
        }
    }

}
