#if !INNVT_FRAMEWORK_OPENSOURCE
using System.Data;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Innvt.Framework.Abstractions.Onboarding;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Kanakkupilla SQLCipher implementation of <see cref="IBackupSnapshotTransferAdapter"/>.
/// Exports consistent encrypted SQLCipher snapshots normalized to <c>journal_mode=DELETE</c>
/// with zero WAL/SHM sidecar files, verifies integrity in read-only mode, and atomically restores
/// verified snapshots via <see cref="DatabaseFileRecovery"/>.
/// </summary>
internal sealed class KanakkupillaBackupSnapshotTransferAdapter : IBackupSnapshotTransferAdapter
{
    private const int RetainedSafetyBackupCount = 3;
    private static readonly byte[] PlaintextSqliteMagic = "SQLite format 3\0"u8.ToArray();

    private readonly IServiceProvider _services;
    private readonly KanakkupillaBackupVaultConfiguration _config;
    private readonly TimeProvider _timeProvider;
    private readonly ILocalDataOperationCoordinator? _coordinator;
    private readonly IStatementImportPreviewLifetime? _previews;

    public KanakkupillaBackupSnapshotTransferAdapter(
        IServiceProvider services,
        KanakkupillaBackupVaultConfiguration config,
        TimeProvider timeProvider,
        ILocalDataOperationCoordinator? coordinator = null,
        IStatementImportPreviewLifetime? previews = null)
    {
        _services = services;
        _config = config;
        _timeProvider = timeProvider;
        _coordinator = coordinator;
        _previews = previews;
    }

    public Task<long> EstimateBackupSizeBytesAsync(string liveVaultDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var total = 0L;
        foreach (var path in new[] { _config.DatabasePath, _config.DatabasePath + "-wal", _config.DatabasePath + "-shm" })
        {
            if (File.Exists(path))
                total += new FileInfo(path).Length;
        }

        return Task.FromResult(Math.Max(64L, total));
    }

    public async Task ExportConsistentBackupSnapshotAsync(
        string liveVaultDirectory,
        string stagingDirectory,
        InnvtBackupMigrationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_config.HasEncryptionKey || string.IsNullOrEmpty(_config.EncryptionKey))
            throw new InvalidDataException("The active workspace encryption key is required to export an encrypted backup snapshot.");

        Directory.CreateDirectory(stagingDirectory);
        var stagedPath = Path.GetFullPath(Path.Combine(stagingDirectory, KanakkupillaBackupVaultConfiguration.SnapshotFileName));
        DeleteDatabaseAndSidecars(stagedPath);

        SqlCipherRuntime.EnsureInitialized();
        var db = _services.GetRequiredService<KanakkupillaDbContext>();
        var dbRequest = _services.GetService<DatabaseRequestConnection>();

        if (!db.Database.IsRelational())
            throw new NotSupportedException("Encrypted SQLCipher snapshot export requires a SQLite/SQLCipher database.");

        dbRequest?.RevalidateAtEffect();
        var sourceConnection = (SqliteConnection)db.Database.GetDbConnection();
        var openedHere = sourceConnection.State != ConnectionState.Open;
        var failures = new List<Exception>();

        try
        {
            if (openedHere)
                await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            await ExportNormalizedSnapshotCoreAsync(
                db,
                dbRequest,
                sourceConnection,
                stagedPath,
                _config.EncryptionKey,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }
        finally
        {
            if (openedHere)
            {
                try { await db.Database.CloseConnectionAsync().ConfigureAwait(false); }
                catch (Exception failure) { failures.Add(failure); }
            }
        }

        ThrowRetainedFailures(failures, "Encrypted backup snapshot export and cleanup produced multiple failures.");
    }

    public async Task<bool> VerifyEncryptedBackupFileAsync(
        string backupFilePath,
        string expectedKeyFingerprintSha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_config.HasEncryptionKey || string.IsNullOrEmpty(_config.EncryptionKey))
            return false;
        if (string.IsNullOrWhiteSpace(backupFilePath) || string.IsNullOrWhiteSpace(expectedKeyFingerprintSha256))
            return false;
        if (!string.Equals(expectedKeyFingerprintSha256.Trim(), _config.KeyFingerprintSha256, StringComparison.OrdinalIgnoreCase))
            return false;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(backupFilePath);
            if (!File.Exists(fullPath))
                return false;
            var attributes = File.GetAttributes(fullPath);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                return false;
            if (new FileInfo(fullPath).Length <= PlaintextSqliteMagic.Length)
                return false;
            if (File.Exists(fullPath + "-wal") || File.Exists(fullPath + "-shm"))
                return false;

            var header = new byte[PlaintextSqliteMagic.Length];
            await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var read = await fs.ReadAsync(header, cancellationToken).ConfigureAwait(false);
            if (read < PlaintextSqliteMagic.Length || header.AsSpan().SequenceEqual(PlaintextSqliteMagic))
                return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }

        SqlCipherRuntime.EnsureInitialized();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            Password = _config.EncryptionKey,
        };

        var conn = new SqliteConnection(builder.ToString());
        try
        {
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using (var cipherCmd = conn.CreateCommand())
            {
                cipherCmd.CommandText = "PRAGMA cipher_version;";
                var cipherVer = Convert.ToString(await cipherCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(cipherVer))
                    return false;
            }

            await using (var modeCmd = conn.CreateCommand())
            {
                modeCmd.CommandText = "PRAGMA journal_mode;";
                var journalMode = Convert.ToString(await modeCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (!string.Equals(journalMode, "delete", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            await ValidateIntegrityAndForeignKeysAsync(conn, cancellationToken).ConfigureAwait(false);

            var db = _services.GetService<KanakkupillaDbContext>();
            if (db is not null)
            {
                var knownMigrations = db.Database.GetMigrations().ToArray();
                if (knownMigrations.Length > 0)
                {
                    var applied = await ReadAppliedMigrationsAsync(conn, cancellationToken).ConfigureAwait(false);
                    if (applied.Count == 0)
                        return false;
                    DatabaseMigrationHistory.RequireCompatible(
                        knownMigrations,
                        applied,
                        hasApplicationTables: true,
                        requireHistory: true);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or DatabaseMigrationRecoveryRequiredException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearPool(conn);
        }
    }

    public async Task RestoreVerifiedBackupAsync(
        string sourceDirectory,
        string liveVaultDirectory,
        InnvtBackupArchiveManifest manifest,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(manifest);
        if (!_config.HasEncryptionKey || string.IsNullOrEmpty(_config.EncryptionKey))
            throw new InvalidDataException("The active workspace encryption key is required to restore an encrypted backup.");

        if (!string.Equals(manifest.KeyFingerprintSha256?.Trim(), _config.KeyFingerprintSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup archive encryption key fingerprint does not match this workspace.");

        var fullSourceDir = Path.GetFullPath(sourceDirectory);
        var sourceDirPrefix = fullSourceDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var primaryFile = manifest.Files.FirstOrDefault(f =>
            f.RelativePath.EndsWith(".enc", StringComparison.OrdinalIgnoreCase)) ?? manifest.Files.FirstOrDefault();
        if (primaryFile is null)
            throw new InvalidDataException("The backup archive manifest lists no database snapshot.");

        var payloadPath = Path.GetFullPath(Path.Combine(fullSourceDir, primaryFile.RelativePath));
        if (!payloadPath.StartsWith(sourceDirPrefix, StringComparison.Ordinal))
            throw new InvalidDataException("The backup archive manifest points outside its archive directory.");

        if (!await VerifyEncryptedBackupFileAsync(payloadPath, _config.KeyFingerprintSha256, cancellationToken).ConfigureAwait(false))
            throw new InvalidDataException("The selected backup archive failed read-only SQLCipher verification.");

        var db = _services.GetRequiredService<KanakkupillaDbContext>();
        var dbRequest = _services.GetService<DatabaseRequestConnection>();
        var replacements = _services.GetService<DatabaseReplacementGeneration>();

        if (!db.Database.IsRelational())
            throw new NotSupportedException("Restoring an encrypted SQLCipher snapshot requires a SQLite/SQLCipher database.");

        var liveDbPath = _config.DatabasePath;
        var liveDir = Path.GetDirectoryName(liveDbPath)!;
        Directory.CreateDirectory(liveDir);
        var stagedRestorePath = Path.Combine(liveDir, $".{Path.GetFileName(liveDbPath)}.migration-restore-{Guid.NewGuid():N}.tmp");

        try
        {
            await CopyFileFlushedAsync(payloadPath, stagedRestorePath, cancellationToken).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(stagedRestorePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            await MigrateAndValidateStagedRestoreAsync(stagedRestorePath, _config.EncryptionKey, cancellationToken).ConfigureAwait(false);

            BeginOwnedRecoveryMutation(dbRequest, replacements);
            await SqliteWalCheckpoint.RequireCompleteAsync(db.Database.GetDbConnection(), CancellationToken.None).ConfigureAwait(false);
            db.ChangeTracker.Clear();
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();

            var safetyDir = Path.Combine(liveDir, RecoveryStorageNames.SafetyBackupDirectory);
            var timestamp = _timeProvider.GetUtcNow().ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
            var safetyPath = Path.Combine(safetyDir, $"{RecoveryStorageNames.PreRestoreFilePrefix}{timestamp}-{Guid.NewGuid():N}.db");

            dbRequest?.VerifyOwnedRecoveryMutation();
            var recovery = DatabaseFileRecovery.Begin(liveDbPath, safetyPath);
            try
            {
                dbRequest?.VerifyOwnedRecoveryMutation();
                recovery.PromoteCandidate(stagedRestorePath);
                dbRequest?.VerifyOwnedRecoveryMutation();
                await db.Database.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                dbRequest?.VerifyOwnedRecoveryMutation();
                await ValidateIntegrityAndForeignKeysAsync((SqliteConnection)db.Database.GetDbConnection(), CancellationToken.None).ConfigureAwait(false);
                dbRequest?.VerifyOwnedRecoveryMutation();
                await DatabaseInvariantValidator.ValidateAsync(db, CancellationToken.None).ConfigureAwait(false);
                dbRequest?.VerifyOwnedRecoveryMutation();
                await SqliteWalCheckpoint.RequireCompleteAsync(db.Database.GetDbConnection(), CancellationToken.None).ConfigureAwait(false);
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
                SqliteConnection.ClearAllPools();
                dbRequest?.VerifyOwnedRecoveryMutation();
                DatabaseFileRecovery.FlushActiveDatabase(liveDbPath);
                recovery.Complete();
                recovery.PruneCompletedOriginals(RetainedSafetyBackupCount);
                db.ChangeTracker.Clear();
                dbRequest?.CompleteOwnedRecoveryMutation();
            }
            catch (Exception restoreException)
            {
                try
                {
                    await db.Database.CloseConnectionAsync().ConfigureAwait(false);
                    SqliteConnection.ClearAllPools();
                    dbRequest?.VerifyOwnedRecoveryMutation();
                    recovery.RestoreOriginal();
                    dbRequest?.VerifyOwnedRecoveryMutation();
                    await db.Database.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                    dbRequest?.VerifyOwnedRecoveryMutation();
                    await ValidateIntegrityAndForeignKeysAsync((SqliteConnection)db.Database.GetDbConnection(), CancellationToken.None).ConfigureAwait(false);
                    dbRequest?.VerifyOwnedRecoveryMutation();
                    await SqliteWalCheckpoint.RequireCompleteAsync(db.Database.GetDbConnection(), CancellationToken.None).ConfigureAwait(false);
                    await db.Database.CloseConnectionAsync().ConfigureAwait(false);
                    SqliteConnection.ClearAllPools();
                    dbRequest?.VerifyOwnedRecoveryMutation();
                    DatabaseFileRecovery.FlushActiveDatabase(liveDbPath);
                    recovery.Complete();
                    recovery.PruneCompletedOriginals(RetainedSafetyBackupCount);
                    db.ChangeTracker.Clear();
                    dbRequest?.CompleteOwnedRecoveryMutation();
                }
                catch (Exception rollbackException)
                {
                    throw new AggregateException(
                        "Restore failed and automatic rollback encountered errors.",
                        restoreException,
                        rollbackException);
                }

                throw new InvalidDataException("Restore validation failed; the original database was recovered safely.", restoreException);
            }

            _coordinator?.InvalidateLifecycle();
            _previews?.Invalidate();
        }
        finally
        {
            DeleteDatabaseAndSidecars(stagedRestorePath);
        }
    }

    private async Task ExportNormalizedSnapshotCoreAsync(
        KanakkupillaDbContext db,
        DatabaseRequestConnection? dbRequest,
        SqliteConnection source,
        string stagedPath,
        string encryptionKey,
        CancellationToken ct)
    {
        const string alias = "kp_snapshot_copy";
        var handle = source.Handle ?? throw new InvalidOperationException("The source SQLite handle is unavailable.");
        SqliteTransaction? transaction = null;
        IDbContextTransaction? contextTransaction = null;
        var attached = false;
        var committed = false;
        var failures = new List<Exception>();

        void RequireSameSource(bool verifyRequest)
        {
            if (source.State != ConnectionState.Open || !ReferenceEquals(source.Handle, handle)
                || !ReferenceEquals(db.Database.GetDbConnection(), source))
                throw new InvalidOperationException("The source database connection changed during snapshot export.");
            if (verifyRequest)
                dbRequest?.RevalidateAtEffect();
            if (source.State != ConnectionState.Open || !ReferenceEquals(source.Handle, handle))
                throw new InvalidOperationException("The source database connection retired during snapshot export.");
        }

        async Task<object?> ExecuteAsync(
            string sql,
            CancellationToken token,
            bool recordsAttachment = false,
            params (string Name, object Value)[] parameters)
        {
            SqliteCommand? command = null;
            object? value = null;
            var first = failures.Count;
            try
            {
                command = source.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                foreach (var (name, val) in parameters)
                    command.Parameters.AddWithValue(name, val);
                value = await command.ExecuteScalarAsync(token).ConfigureAwait(false);
                if (recordsAttachment)
                    attached = true;
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }
            finally
            {
                if (command is not null)
                {
                    try { await command.DisposeAsync().ConfigureAwait(false); }
                    catch (Exception failure) { failures.Add(failure); }
                }
            }

            if (failures.Count != first)
                ExceptionDispatchInfo.Capture(failures[first]).Throw();
            return value;
        }

        try
        {
            RequireSameSource(verifyRequest: true);
            if (db.Database.CurrentTransaction is not null || SQLitePCL.raw.sqlite3_get_autocommit(handle) == 0)
                throw new InvalidOperationException("Encrypted snapshot export requires an idle transaction boundary.");
            if (Convert.ToInt64(await ExecuteAsync(
                    "SELECT count(*) FROM pragma_database_list WHERE name = $alias;",
                    ct,
                    false,
                    ("$alias", alias)).ConfigureAwait(false), CultureInfo.InvariantCulture) != 0)
                throw new InvalidOperationException("The snapshot attachment alias is already in use.");

            var autoVacuum = Convert.ToInt32(await ExecuteAsync("PRAGMA main.auto_vacuum;", ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            if (autoVacuum is < 0 or > 2)
                autoVacuum = 0;

            var sourceOptions = new SqliteConnectionStringBuilder(source.ConnectionString);
            var target = sourceOptions.Mode == SqliteOpenMode.Memory
                || sourceOptions.DataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                ? new Uri(stagedPath).AbsoluteUri + "?mode=rwc&cache=private"
                : stagedPath;

            RequireSameSource(verifyRequest: true);
            await ExecuteAsync(
                "ATTACH DATABASE $path AS kp_snapshot_copy KEY $key;",
                ct,
                true,
                ("$path", target),
                ("$key", encryptionKey)).ConfigureAwait(false);

            RequireSameSource(verifyRequest: true);
            await ExecuteAsync($"PRAGMA {alias}.auto_vacuum = {autoVacuum.ToString(CultureInfo.InvariantCulture)};", ct).ConfigureAwait(false);
            contextTransaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            transaction = (SqliteTransaction)contextTransaction.GetDbTransaction();

            var userVersion = Convert.ToInt32(await ExecuteAsync("PRAGMA main.user_version;", ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            RequireSameSource(verifyRequest: true);
            await ExecuteAsync("SELECT sqlcipher_export($alias, 'main');", ct, false, ("$alias", alias)).ConfigureAwait(false);
            await ExecuteAsync($"PRAGMA {alias}.user_version = {userVersion.ToString(CultureInfo.InvariantCulture)};", ct).ConfigureAwait(false);
            RequireSameSource(verifyRequest: true);
            await contextTransaction.CommitAsync(ct).ConfigureAwait(false);
            committed = true;
        }
        catch (Exception failure)
        {
            if (!failures.Any(item => ReferenceEquals(item, failure)))
                failures.Add(failure);
            if (!committed && transaction is not null)
            {
                try
                {
                    if (contextTransaction is not null)
                        await contextTransaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    else
                        await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    failures.Add(cleanup);
                }
            }
        }
        finally
        {
            try
            {
                if (contextTransaction is not null)
                    await contextTransaction.DisposeAsync().ConfigureAwait(false);
                else if (transaction is not null)
                    await transaction.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                failures.Add(cleanup);
            }

            transaction = null;
            if (attached)
            {
                try
                {
                    RequireSameSource(verifyRequest: false);
                    await ExecuteAsync("DETACH DATABASE kp_snapshot_copy;", CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    if (!failures.Any(item => ReferenceEquals(item, cleanup)))
                        failures.Add(cleanup);
                }
            }
        }

        ThrowRetainedFailures(failures, "SQLCipher snapshot export failed.");

        await NormalizeAndVerifyStagedSnapshotAsync(stagedPath, encryptionKey, ct).ConfigureAwait(false);
    }

    private static async Task NormalizeAndVerifyStagedSnapshotAsync(
        string stagedPath,
        string encryptionKey,
        CancellationToken ct)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = stagedPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            Password = encryptionKey,
        };

        var conn = new SqliteConnection(builder.ToString());
        try
        {
            await conn.OpenAsync(ct).ConfigureAwait(false);

            await using (var journalCmd = conn.CreateCommand())
            {
                journalCmd.CommandText = "PRAGMA journal_mode = DELETE;";
                var mode = Convert.ToString(await journalCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (!string.Equals(mode, "delete", StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"Staged backup snapshot journal_mode remained '{mode}' instead of DELETE.");
            }

            await ValidateIntegrityAndForeignKeysAsync(conn, ct).ConfigureAwait(false);
        }
        finally
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearPool(conn);
        }

        foreach (var sidecar in new[] { stagedPath + "-wal", stagedPath + "-shm", stagedPath + "-journal" })
        {
            if (File.Exists(sidecar))
                File.Delete(sidecar);
        }

        if (File.Exists(stagedPath + "-wal") || File.Exists(stagedPath + "-shm"))
            throw new IOException("Encrypted backup snapshot left unexpected WAL/SHM sidecar files after DELETE normalization.");

        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(stagedPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private async Task MigrateAndValidateStagedRestoreAsync(
        string stagedPath,
        string encryptionKey,
        CancellationToken ct)
    {
        SqlCipherRuntime.EnsureInitialized();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = stagedPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            Password = encryptionKey,
        };

        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseApplicationModel()
            .UseSqlite(builder.ToString())
            .Options;

        await using (var stagedDb = new KanakkupillaDbContext(options))
        {
            var conn = (SqliteConnection)stagedDb.Database.GetDbConnection();
            await conn.OpenAsync(ct).ConfigureAwait(false);
            var applied = await ReadAppliedMigrationsAsync(conn, ct).ConfigureAwait(false);
            var known = stagedDb.Database.GetMigrations().ToArray();
            if (known.Length > 0)
            {
                if (applied.Count == 0)
                    throw new InvalidDataException("The backup database has no migration history and cannot be restored safely.");
                DatabaseMigrationHistory.RequireCompatible(known, applied, hasApplicationTables: true, requireHistory: true);
            }

            await stagedDb.Database.CloseConnectionAsync().ConfigureAwait(false);
            await stagedDb.Database.MigrateAsync(ct).ConfigureAwait(false);
            await LocalDataRepresentationReconciler.ReconcileAsync(stagedDb, ct).ConfigureAwait(false);
            await DatabaseInvariantValidator.ValidateAsync(stagedDb, ct).ConfigureAwait(false);
            await SqliteWalCheckpoint.RequireCompleteAsync(stagedDb.Database.GetDbConnection(), ct).ConfigureAwait(false);
            await stagedDb.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        var checkConn = new SqliteConnection(builder.ToString());
        try
        {
            await checkConn.OpenAsync(ct).ConfigureAwait(false);
            await ValidateIntegrityAndForeignKeysAsync(checkConn, ct).ConfigureAwait(false);
        }
        finally
        {
            await checkConn.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearPool(checkConn);
        }
    }

    private static async Task ValidateIntegrityAndForeignKeysAsync(SqliteConnection connection, CancellationToken ct)
    {
        await using (var integrityCommand = connection.CreateCommand())
        {
            integrityCommand.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(await integrityCommand.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The SQLCipher backup snapshot failed PRAGMA integrity_check validation.");
        }

        await using var foreignKeyCommand = connection.CreateCommand();
        foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
        await using var reader = await foreignKeyCommand.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (await reader.ReadAsync(ct).ConfigureAwait(false))
            throw new InvalidDataException("The SQLCipher backup snapshot failed foreign-key relationship validation.");
    }

    private static async Task<HashSet<string>> ReadAppliedMigrationsAsync(SqliteConnection connection, CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory;";
            var result = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                DatabaseMigrationHistory.AddAppliedMigration(result, reader.GetString(0));
            }

            return result;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }
    }

    private static void BeginOwnedRecoveryMutation(
        DatabaseRequestConnection? dbRequest,
        DatabaseReplacementGeneration? replacements)
    {
        if (dbRequest is not null)
            dbRequest.BeginOwnedRecoveryMutation();
        else
            replacements?.InvalidateBeforeReplacement();
    }

    private static async Task CopyFileFlushedAsync(string sourcePath, string destPath, CancellationToken ct)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        await using var dest = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough);
        await source.CopyToAsync(dest, ct).ConfigureAwait(false);
        await dest.FlushAsync(ct).ConfigureAwait(false);
        dest.Flush(flushToDisk: true);
    }

    private static void DeleteDatabaseAndSidecars(string path)
    {
        foreach (var candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(candidate))
                File.Delete(candidate);
        }
    }

    private static void ThrowRetainedFailures(List<Exception> failures, string message)
    {
        if (failures.Count == 1)
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException(message, failures);
    }
}
#endif
