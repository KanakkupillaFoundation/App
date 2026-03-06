namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for database backup and restore.
/// Data stays on-device (DPDPA 2023 compliant — no cloud transmission).
/// </summary>
public interface IBackupService
{
    /// <summary>
    /// Creates a backup of the database to the specified stream.
    /// The backup is a raw SQLite file copy.
    /// </summary>
    Task ExportAsync(Stream destination, CancellationToken ct = default);

    /// <summary>
    /// Restores the database from the specified stream.
    /// Overwrites the current database after validation.
    /// </summary>
    Task ImportAsync(Stream source, CancellationToken ct = default);

    /// <summary>
    /// Returns the size of the current database in bytes.
    /// </summary>
    Task<long> GetDatabaseSizeAsync(CancellationToken ct = default);
}

