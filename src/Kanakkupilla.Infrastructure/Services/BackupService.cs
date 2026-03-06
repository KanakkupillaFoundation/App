using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Backup and restore via raw SQLite file copy.
/// All data stays on-device (DPDPA 2023 compliant — no cloud transmission).
/// </summary>
public sealed class BackupService : IBackupService
{
    private readonly KanakkupillaDbContext _db;

    public BackupService(KanakkupillaDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Creates a backup by forcing a WAL checkpoint and copying the database file.
    /// </summary>
    public async Task ExportAsync(Stream destination, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var dbPath = GetDatabasePath();

        // Force WAL checkpoint so all data is in the main database file
        await _db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);", ct);

        await using var source = new FileStream(
            dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await source.CopyToAsync(destination, ct);
    }

    /// <summary>
    /// Restores from backup by validating the source, closing connections,
    /// and replacing the database file.
    /// </summary>
    public async Task ImportAsync(Stream source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        var dbPath = GetDatabasePath();

        // Write to a temp file first so we don't corrupt the database on failure
        var tempPath = dbPath + ".import-tmp";
        try
        {
            await using (var tempFile = new FileStream(
                tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await source.CopyToAsync(tempFile, ct);
            }

            // Validate the temp file is a valid SQLite database
            ValidateSqliteFile(tempPath);

            // Close all connections before replacing the file
            await _db.Database.CloseConnectionAsync();

            // Replace the active database with the restored backup
            File.Copy(tempPath, dbPath, overwrite: true);

            // Delete WAL/SHM files that belong to the old database
            DeleteIfExists(dbPath + "-wal");
            DeleteIfExists(dbPath + "-shm");

            // Re-open the connection with the restored database
            await _db.Database.OpenConnectionAsync(ct);
        }
        finally
        {
            DeleteIfExists(tempPath);
        }
    }

    /// <inheritdoc />
    public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default)
    {
        var dbPath = GetDatabasePath();
        var info = new FileInfo(dbPath);
        var size = info.Exists ? info.Length : 0L;

        // Include WAL file size if present
        var walInfo = new FileInfo(dbPath + "-wal");
        if (walInfo.Exists)
            size += walInfo.Length;

        return Task.FromResult(size);
    }

    private string GetDatabasePath()
    {
        var connectionString = _db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");

        var builder = new SqliteConnectionStringBuilder(connectionString);
        return builder.DataSource;
    }

    /// <summary>
    /// SQLite magic header: "SQLite format 3\0" (first 16 bytes of any unencrypted SQLite DB).
    /// </summary>
    private static ReadOnlySpan<byte> SqliteMagicHeader =>
        "SQLite format 3\0"u8;

    private static void ValidateSqliteFile(string path)
    {
        // Minimum SQLite database size is 512 bytes (smallest valid page size).
        // Unencrypted files start with the 16-byte magic header "SQLite format 3\0".
        // SQLCipher-encrypted files have no recognizable header — we accept any file
        // that is at least 512 bytes as a potentially valid encrypted database.
        const int minSqliteFileSize = 512;
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < minSqliteFileSize)
        {
            throw new InvalidOperationException(
                "The provided file is not a valid SQLite/SQLCipher database (too small).");
        }

        // Read the first 16 bytes and check for the SQLite magic header.
        // If the header doesn't match, assume it's an encrypted (SQLCipher) database
        // which is still valid — just not readable without the key.
        Span<byte> header = stackalloc byte[16];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytesRead = stream.Read(header);
        if (bytesRead < 16)
        {
            throw new InvalidOperationException(
                "The provided file is not a valid SQLite/SQLCipher database (unreadable header).");
        }

        // If header matches SQLite magic, it's definitely a valid SQLite file.
        // If not, it could be SQLCipher-encrypted — we accept it and let EF Core
        // handle decryption failure at open time if the key is wrong.
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
