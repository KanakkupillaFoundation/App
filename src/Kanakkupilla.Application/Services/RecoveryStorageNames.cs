namespace Kanakkupilla.Application.Services;

/// <summary>Names shared by this profile's recovery and backup paths; no I/O or admission.</summary>
public static class RecoveryStorageNames
{
    public const string SafetyBackupDirectory = "SafetyBackups";
    public const string MigrationSafetyBackupDirectory = "MigrationSafetyBackups";
    public const string PreRestoreFilePrefix = "Kanakkupilla-pre-restore-";
    public const string PreMigrationFilePrefix = "Kanakkupilla-pre-migration-";
    public const string PendingRecoveryMarkerSuffix = ".pending-recovery";
    public const string RecoveryStagePrefix = ".recovery-";
}
