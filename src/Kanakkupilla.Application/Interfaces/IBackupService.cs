namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Creates and restores portable, authenticated backups of the local database.
/// </summary>
public interface IBackupService
{
    /// <summary>
    /// Writes a versioned encrypted backup to a user-controlled destination.
    /// </summary>
    Task<BackupMetadata> ExportAsync(
        Stream destination,
        string recoveryPassword,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the non-secret metadata from a backup without restoring it.
    /// </summary>
    Task<BackupMetadata> ReadMetadataAsync(Stream source, CancellationToken ct = default);

    /// <summary>
    /// Authenticates and restores a backup after staging, migration, and validation.
    /// </summary>
    Task<BackupMetadata> ImportAsync(
        Stream source,
        string recoveryPassword,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the size of the current database in bytes.
    /// </summary>
    Task<long> GetDatabaseSizeAsync(CancellationToken ct = default);

    /// <summary>
    /// Deletes all local user-owned data while preserving schema and resetting bundled-tip history.
    /// </summary>
    Task DeleteLocalDataAsync(CancellationToken ct = default);
}

public sealed record BackupMetadata(
    int FormatVersion,
    DateTimeOffset CreatedAtUtc,
    string AppVersion,
    string DatabaseSchemaVersion,
    long DatabaseSize);

public enum BackupFailureReason
{
    InvalidFormat,
    UnsupportedVersion,
    AuthenticationFailed,
    CorruptData,
    IncompatibleSchema,
    InsufficientStorage,
    LocalCleanupFailed,
    // Optional provider cleanup failed before any financial database mutation.
    ProviderSettingsCleanupFailed,
}

public sealed class BackupException : Exception
{
    public BackupException(BackupFailureReason reason, string message)
        : base(message)
    {
        Reason = reason;
    }

    public BackupException(BackupFailureReason reason, string message, Exception innerException)
        : base(message, innerException)
    {
        Reason = reason;
    }

    public BackupFailureReason Reason { get; }
}
