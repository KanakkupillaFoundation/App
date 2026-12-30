namespace Kanakkupilla.UI.Views;

/// <summary>Outcome of a user-initiated startup vault recovery action.</summary>
public sealed record StartupRecoveryOutcome(bool Succeeded, string Message);

/// <summary>
/// Host-supplied explicit recovery callbacks shown strictly when local database files exist
/// without an available key in active custody. Cold launch never invokes these automatically.
/// </summary>
public sealed record StartupDatabaseRecoveryHandlers(
    bool CanMigrateLegacyKeychain,
    Func<Task<StartupRecoveryOutcome>> MigrateLegacyKeychainAsync,
    Func<Task<StartupRecoveryOutcome>> ArchiveAndResetAsync,
    Action? RelaunchApplication = null,
    Action? QuitApplication = null);
