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

    public static AppBackupOldDestinationDisposition FromFrameworkOldDisposition(InnvtBackupOldDestinationDisposition disposition)
        => disposition == InnvtBackupOldDestinationDisposition.KeepOldCopy
            ? AppBackupOldDestinationDisposition.KeepOldCopy
            : AppBackupOldDestinationDisposition.RemoveAfterVerifiedCommit;

    public static AppBackupTargetConflictResolution FromFrameworkConflictResolution(InnvtBackupTargetConflictResolution resolution) => resolution switch
    {
        InnvtBackupTargetConflictResolution.OverwriteTargetWithCurrent => AppBackupTargetConflictResolution.OverwriteTargetWithCurrent,
        InnvtBackupTargetConflictResolution.RestoreFromExistingTarget => AppBackupTargetConflictResolution.RestoreFromExistingTarget,
        InnvtBackupTargetConflictResolution.Cancel => AppBackupTargetConflictResolution.Cancel,
        _ => AppBackupTargetConflictResolution.Prompt,
    };

    public static InnvtBackupConflictInfo ToFrameworkConflict(AppBackupConflictSummary conflict) => new(
        conflict.TargetDirectoryPath,
        conflict.HasManifest,
        null,
        conflict.IsVerifiedIntact,
        conflict.KeyFingerprintMatches,
        conflict.TotalSizeBytes,
        conflict.FileCount,
        conflict.SummaryText);

    public static InnvtBackupMigrationResult ToFrameworkMigrationResult(AppBackupSwitchOutcome outcome) => new()
    {
        Status = outcome.Status switch
        {
            AppBackupMigrationStatus.Succeeded => InnvtBackupMigrationStatus.Succeeded,
            AppBackupMigrationStatus.CompletedWithCleanupWarning => InnvtBackupMigrationStatus.CompletedWithCleanupWarning,
            AppBackupMigrationStatus.AlreadyActive => InnvtBackupMigrationStatus.AlreadyActive,
            AppBackupMigrationStatus.TargetBackupConflict => InnvtBackupMigrationStatus.TargetBackupConflict,
            AppBackupMigrationStatus.Cancelled => InnvtBackupMigrationStatus.Cancelled,
            AppBackupMigrationStatus.DestinationUnavailable => InnvtBackupMigrationStatus.DestinationUnavailable,
            AppBackupMigrationStatus.PermissionDenied => InnvtBackupMigrationStatus.PermissionDenied,
            AppBackupMigrationStatus.ReadOnlyVolume => InnvtBackupMigrationStatus.ReadOnlyVolume,
            AppBackupMigrationStatus.VolumeDisconnected => InnvtBackupMigrationStatus.VolumeDisconnected,
            AppBackupMigrationStatus.InsufficientSpace => InnvtBackupMigrationStatus.InsufficientSpace,
            AppBackupMigrationStatus.InvalidNestedOrLiveVaultPath => InnvtBackupMigrationStatus.InvalidNestedOrLiveVaultPath,
            AppBackupMigrationStatus.SourceCloudFilesNotDownloaded => InnvtBackupMigrationStatus.SourceCloudFilesNotDownloaded,
            AppBackupMigrationStatus.KeyFingerprintMismatch => InnvtBackupMigrationStatus.KeyFingerprintMismatch,
            AppBackupMigrationStatus.VerificationFailed => InnvtBackupMigrationStatus.VerificationFailed,
            AppBackupMigrationStatus.ConcurrentOperationInProgress => InnvtBackupMigrationStatus.ConcurrentOperationInProgress,
            _ => InnvtBackupMigrationStatus.Failed,
        },
        Message = outcome.Message,
        ActiveEndpoint = string.IsNullOrWhiteSpace(outcome.ActiveDirectoryPath)
            ? null
            : new InnvtBackupEndpoint(
                ToFrameworkProvider(outcome.ActiveProvider),
                outcome.ActiveDirectoryPath,
                ToFrameworkCadence(outcome.ActiveCadence)),
        Conflict = outcome.Conflict is null ? null : ToFrameworkConflict(outcome.Conflict),
        AsyncCloudSyncNote = outcome.AsyncCloudSyncNote,
        CleanupWarning = outcome.CleanupWarning,
        RolledBackCleanly = outcome.RolledBackCleanly,
    };
#endif
}
