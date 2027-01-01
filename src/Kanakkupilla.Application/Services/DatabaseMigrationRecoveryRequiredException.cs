namespace Kanakkupilla.Application.Services;

/// <summary>Structured startup-recovery cause classified during database initialization or migration.</summary>
public enum DatabaseMigrationRecoveryKind
{
    DowngradeRequired = 0,
    MigrationFailedRestored = 1,
}

/// <summary>
/// Typed startup failure indicating that either the local database requires a newer app version
/// (downgrade protection) or a failed migration was automatically restored from its pre-update snapshot.
/// Inherits <see cref="InvalidOperationException"/> to preserve existing exception contracts.
/// </summary>
public sealed class DatabaseMigrationRecoveryRequiredException : InvalidOperationException
{
    public DatabaseMigrationRecoveryRequiredException(
        DatabaseMigrationRecoveryKind kind,
        string message,
        string? preMigrationSnapshotPath = null,
        string? preMigrationSnapshotSha384 = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        PreMigrationSnapshotPath = preMigrationSnapshotPath;
        PreMigrationSnapshotSha384 = preMigrationSnapshotSha384;
    }

    public DatabaseMigrationRecoveryKind Kind { get; }
    public string? PreMigrationSnapshotPath { get; }
    public string? PreMigrationSnapshotSha384 { get; }
}
