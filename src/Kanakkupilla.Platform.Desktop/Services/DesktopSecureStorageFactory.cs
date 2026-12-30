using System.Text.Json;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
#if MACOS
using Kanakkupilla.Platform.Desktop.Services.MacOS;
#elif WINDOWS
using Kanakkupilla.Platform.Desktop.Services.Windows;
#else
using Kanakkupilla.Platform.Desktop.Services.MacOS;
using Kanakkupilla.Platform.Desktop.Services.Windows;
#endif

namespace Kanakkupilla.Platform.Desktop.Services;

internal static class DesktopSecureStorageFactory
{
    public static ISecureStorageService Create()
        => Create(DesktopStorageNames.Installed(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));

    public static ISecureStorageService Create(DesktopStorageNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var storage = CreateForDiscovery(names);
        CompleteLegacyUpgrade(storage, names);
        return storage;
    }

    /// <summary>Constructs the native provider without directory creation or legacy migration.</summary>
    public static ISecureStorageService CreateForDiscovery(DesktopStorageNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
            return new InnvtDesktopSecureStorageAdapter(names);

        throw new PlatformNotSupportedException(
            "Kanakkupilla desktop secure storage supports only macOS, Windows, and Linux.");
    }

    /// <summary>Called only after the original full protected baseline admits upgrade mutations.</summary>
    public static void CompleteLegacyUpgrade(ISecureStorageService storage, DesktopStorageNames names)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(names);
        if (storage is InnvtDesktopSecureStorageAdapter adapter)
        {
            adapter.UpgradePriorVaultEntries();
        }
        if (names.LegacyStoragePath is { } legacyPath)
        {
            try { LegacySecureStorageMigration.UpgradeExistingFile(storage, legacyPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                throw new ProtectedStorageUnavailableException(
                    "Legacy storage could not finish its protected-storage upgrade. Keep the local files and reopen the app.",
                    ex);
            }
        }
    }
}
