namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Controls whether verified migration removes backup artifacts in the previous folder or keeps them intact.
/// </summary>
public enum AppBackupOldDestinationDisposition
{
    RemoveAfterVerifiedCommit = 0,
    KeepOldCopy = 1,
}

/// <summary>
/// User-selected action when the target folder already contains backup artifacts.
/// </summary>
public enum AppBackupTargetConflictResolution
{
    Prompt = 0,
    OverwriteTargetWithCurrent = 1,
    RestoreFromExistingTarget = 2,
    Cancel = 3,
}

/// <summary>
/// Outcome status reported by live backup destination switches and immediate backup runs.
/// </summary>
public enum AppBackupMigrationStatus
{
    Succeeded = 0,
    CompletedWithCleanupWarning = 1,
    AlreadyActive = 2,
    TargetBackupConflict = 3,
    Cancelled = 4,
    DestinationUnavailable = 5,
    PermissionDenied = 6,
    ReadOnlyVolume = 7,
    VolumeDisconnected = 8,
    InsufficientSpace = 9,
    InvalidNestedOrLiveVaultPath = 10,
    SourceCloudFilesNotDownloaded = 11,
    KeyFingerprintMismatch = 12,
    VerificationFailed = 13,
    ConcurrentOperationInProgress = 14,
    Failed = 15,
}

/// <summary>
/// Fine-grained migration stages displayed inside the Settings migration progress sheet.
/// </summary>
public enum AppBackupMigrationStage
{
    ProbingTarget = 0,
    CheckingSource = 1,
    ExportingSnapshot = 2,
    VerifyingTarget = 3,
    RestoringExistingTarget = 4,
    CleaningOldDestination = 5,
    Completed = 6,
}

/// <summary>
/// Progress payload emitted during verified backup destination switches and immediate snapshots.
/// </summary>
public sealed record AppBackupMigrationProgress(
    AppBackupMigrationStage Stage,
    double PercentComplete,
    string StatusText,
    long BytesProcessed = 0,
    long TotalBytes = 0);

/// <summary>
/// Inspection summary surfaced in the 3-way conflict resolution dialog when existing files exist at target.
/// </summary>
public sealed record AppBackupConflictSummary(
    string TargetDirectoryPath,
    bool HasManifest,
    bool IsVerifiedIntact,
    bool KeyFingerprintMatches,
    long TotalSizeBytes,
    int FileCount,
    string SummaryText,
    DateTimeOffset? ManifestCreatedUtc = null,
    string? ManifestAppVersion = null);

/// <summary>
/// Request payload to switch encrypted backup destinations safely from Settings.
/// </summary>
public sealed record AppBackupSwitchRequest(
    AppBackupProvider TargetProvider,
    string? CustomFolderPath,
    AppBackupCadence Cadence,
    AppBackupOldDestinationDisposition OldDisposition = AppBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
    AppBackupTargetConflictResolution ConflictResolution = AppBackupTargetConflictResolution.Prompt);

/// <summary>
/// Result returned after executing a backup destination switch or immediate encrypted backup.
/// </summary>
public sealed record AppBackupSwitchOutcome(
    AppBackupMigrationStatus Status,
    string Message,
    AppBackupProvider ActiveProvider,
    string? ActiveDirectoryPath,
    AppBackupCadence ActiveCadence,
    AppBackupConflictSummary? Conflict = null,
    DateTimeOffset? LastBackupUtc = null,
    long? LastBackupSizeBytes = null,
    string? AsyncCloudSyncNote = null,
    string? CleanupWarning = null,
    bool RolledBackCleanly = false,
    bool WorkspaceRestored = false)
{
    public bool IsSuccess => Status is
        AppBackupMigrationStatus.Succeeded or
        AppBackupMigrationStatus.CompletedWithCleanupWarning or
        AppBackupMigrationStatus.AlreadyActive;
}

/// <summary>
/// Non-secret metadata summarizing the latest committed encrypted backup archive.
/// </summary>
public sealed record AppBackupMetadataSummary(
    DateTimeOffset? LastBackupUtc,
    long? LastBackupSizeBytes);

/// <summary>
/// Orchestrates transactional encrypted SQLCipher backup destination switches, immediate
/// backup snapshots, and interrupted-migration cleanup across Local, cloud sync, and custom folders.
/// </summary>
public interface IBackupDestinationMigrationService
{
    Task<AppBackupSwitchOutcome> SwitchBackupDestinationAsync(
        AppBackupSwitchRequest request,
        IProgress<AppBackupMigrationProgress>? progress = null,
        CancellationToken ct = default);

    Task<AppBackupSwitchOutcome> RunBackupNowAsync(CancellationToken ct = default);

    Task<AppBackupMetadataSummary> ReadCurrentBackupMetadataAsync(CancellationToken ct = default);

    Task<int> RecoverInterruptedMigrationAsync(CancellationToken ct = default);
}
