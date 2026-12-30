using Kanakkupilla.Application.Interfaces;
#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Abstractions.Onboarding;
#endif

namespace Kanakkupilla.UI.Features.Onboarding;

internal static class Wave33FrameworkBridge
{
#if !INNVT_FRAMEWORK_OPENSOURCE
    public static InnvtBackupProvider ToFrameworkProvider(AppBackupProvider provider) => provider switch
    {
        AppBackupProvider.LocalOnly => InnvtBackupProvider.LocalOnly,
        AppBackupProvider.AppleICloudDrive => InnvtBackupProvider.AppleICloudDrive,
        AppBackupProvider.GoogleDrive => InnvtBackupProvider.GoogleDrive,
        AppBackupProvider.OneDrive => InnvtBackupProvider.OneDrive,
        AppBackupProvider.CustomFolder => InnvtBackupProvider.CustomFolder,
        AppBackupProvider.InnvtOneFuture => InnvtBackupProvider.InnvtOneFuture,
        _ => InnvtBackupProvider.LocalOnly,
    };

    public static AppBackupProvider FromFrameworkProvider(InnvtBackupProvider provider) => provider switch
    {
        InnvtBackupProvider.LocalOnly => AppBackupProvider.LocalOnly,
        InnvtBackupProvider.AppleICloudDrive => AppBackupProvider.AppleICloudDrive,
        InnvtBackupProvider.GoogleDrive => AppBackupProvider.GoogleDrive,
        InnvtBackupProvider.OneDrive => AppBackupProvider.OneDrive,
        InnvtBackupProvider.CustomFolder => AppBackupProvider.CustomFolder,
        InnvtBackupProvider.InnvtOneFuture => AppBackupProvider.InnvtOneFuture,
        _ => AppBackupProvider.LocalOnly,
    };

    public static InnvtBackupCadence ToFrameworkCadence(AppBackupCadence cadence) => cadence switch
    {
        AppBackupCadence.Manual => InnvtBackupCadence.Manual,
        AppBackupCadence.Daily => InnvtBackupCadence.Daily,
        AppBackupCadence.Weekly => InnvtBackupCadence.Weekly,
        _ => InnvtBackupCadence.Daily,
    };

    public static AppBackupCadence FromFrameworkCadence(InnvtBackupCadence cadence) => cadence switch
    {
        InnvtBackupCadence.Manual => AppBackupCadence.Manual,
        InnvtBackupCadence.Daily => AppBackupCadence.Daily,
        InnvtBackupCadence.Weekly => AppBackupCadence.Weekly,
        _ => AppBackupCadence.Daily,
    };

    public static IReadOnlyList<InnvtDetectedBackupLocation> ToFrameworkLocations(
        IReadOnlyList<AppBackupDestinationOption> locations)
        => locations
            .Select(item => new InnvtDetectedBackupLocation(
                ToFrameworkProvider(item.Provider),
                item.DisplayName,
                item.Subtitle,
                item.IsAvailableOnDevice,
                item.ResolvedDirectoryPath,
                item.IsComingSoon))
            .ToArray();
#endif
}
