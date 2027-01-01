namespace Kanakkupilla.UI.Views;

/// <summary>Outcome of a user-initiated startup vault recovery action.</summary>
public sealed record StartupRecoveryOutcome(bool Succeeded, string Message);

/// <summary>
/// Host-supplied explicit recovery callbacks shown strictly when local database files need
/// user-initiated recovery, backup restoration, or downgrade guidance. Cold launch never invokes these automatically.
/// </summary>
public sealed record StartupDatabaseRecoveryHandlers(
    bool CanMigrateLegacyKeychain,
    Func<Task<StartupRecoveryOutcome>> MigrateLegacyKeychainAsync,
    Func<Task<StartupRecoveryOutcome>> ArchiveAndResetAsync,
    Action? RelaunchApplication = null,
    Action? QuitApplication = null,
    bool CanRestoreFromBackup = false,
    string? BackupSummaryPreview = null,
    Func<Task<StartupRecoveryOutcome>>? RestoreFromBackupAsync = null,
    Func<Task<StartupRecoveryOutcome>>? RetryAsync = null,
    string? DiagnosticSummary = null);
