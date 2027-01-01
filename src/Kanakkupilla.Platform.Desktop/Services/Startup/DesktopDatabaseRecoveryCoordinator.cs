using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.UI.Views;
#if MACOS
using Kanakkupilla.Platform.Desktop.Services.MacOS;
#elif !WINDOWS
using Kanakkupilla.Platform.Desktop.Services.MacOS;
#endif

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

internal static class DesktopDatabaseRecoveryCoordinator
{
    public static StartupDatabaseRecoveryHandlers CreateHandlers(
        DesktopStorageNames storageNames,
        Action releaseLocksAndRelaunch)
    {
        ArgumentNullException.ThrowIfNull(storageNames);
        ArgumentNullException.ThrowIfNull(releaseLocksAndRelaunch);

        return new StartupDatabaseRecoveryHandlers(
            CanMigrateLegacyKeychain: OperatingSystem.IsMacOS(),
            MigrateLegacyKeychainAsync: () => Task.Run(() => MigrateOnceCoreAsync(storageNames)),
            ArchiveAndResetAsync: () => Task.Run(() => ArchiveCore(storageNames)),
            RelaunchApplication: releaseLocksAndRelaunch);
    }

    private static async Task<StartupRecoveryOutcome> MigrateOnceCoreAsync(DesktopStorageNames storageNames)
    {
#if WINDOWS
        return new StartupRecoveryOutcome(
            false,
            "Legacy macOS Keychain migration is only supported on macOS.");
#else
        if (!OperatingSystem.IsMacOS())
        {
            return new StartupRecoveryOutcome(
                false,
                "Legacy macOS Keychain migration is only supported on macOS.");
        }

        using var destination = DesktopSecureStorageFactory.CreateForDiscovery(storageNames) as IDisposable;
        var destinationStorage = destination as Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService
            ?? DesktopSecureStorageFactory.CreateForDiscovery(storageNames);
        var result = await MacOsLegacyLoginKeychainMigrator.MigrateOnceAsync(
            storageNames,
            key => ProtectedLocalDatabaseRegistration.VerifyDatabaseOpensWithKey(storageNames.DatabasePath, key),
            destinationStorage: destinationStorage)
            .ConfigureAwait(false);
        return new StartupRecoveryOutcome(result.Succeeded, result.Message);
#endif
    }

    private static StartupRecoveryOutcome ArchiveCore(DesktopStorageNames storageNames)
    {
        var result = DesktopDatabaseArchiveHelper.ArchiveExistingDatabaseFiles(
            storageNames.DatabasePath,
            TimeProvider.System.GetUtcNow(),
            out _);
        if (result.Succeeded)
        {
            new Kanakkupilla.Infrastructure.Services.OnboardingExperienceService(storageNames.DataDirectory)
                .ResetForFreshStart();
            return new StartupRecoveryOutcome(
                true,
                $"{result.Message} Onboarding state was reset so you can start fresh when you reopen Kanakkupilla.");
        }

        return new StartupRecoveryOutcome(result.Succeeded, result.Message);
    }
}
