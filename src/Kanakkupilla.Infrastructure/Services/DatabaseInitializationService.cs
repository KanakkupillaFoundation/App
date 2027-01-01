using System.Data;
using System.Reflection;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
#if INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Contracts.Storage;
#else
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Recovery;
#endif

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Handles database schema creation and reference-data loading.
/// Encapsulates direct EF Core access so the UI layer never touches Infrastructure directly.
/// </summary>
public sealed class DatabaseInitializationService : IDatabaseInitializationService
{
    private const int RetainedMigrationBackupCount = 3;
    private readonly KanakkupillaDbContext _db;
    private readonly IDailyTipService _tipService;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, string, DatabaseFileRecovery> _beginRecovery;
    private readonly DatabaseReplacementGeneration? _replacements;
    private readonly DatabaseRequestConnection? _request;
    private readonly bool _hasCustomRecoveryFactory;

    public DatabaseInitializationService(
        KanakkupillaDbContext db,
        IDailyTipService tipService,
        TimeProvider timeProvider,
        DatabaseReplacementGeneration? replacements = null,
        DatabaseRequestConnection? request = null)
        : this(db, tipService, timeProvider, DatabaseFileRecovery.Begin, replacements, request, hasCustomRecoveryFactory: false)
    {
    }

    internal DatabaseInitializationService(
        KanakkupillaDbContext db,
        IDailyTipService tipService,
        TimeProvider timeProvider,
        Func<string, string, DatabaseFileRecovery> beginRecovery,
        DatabaseReplacementGeneration? replacements = null,
        DatabaseRequestConnection? request = null)
        : this(db, tipService, timeProvider, beginRecovery, replacements, request, hasCustomRecoveryFactory: true)
    {
    }

    private DatabaseInitializationService(
        KanakkupillaDbContext db,
        IDailyTipService tipService,
        TimeProvider timeProvider,
        Func<string, string, DatabaseFileRecovery> beginRecovery,
        DatabaseReplacementGeneration? replacements,
        DatabaseRequestConnection? request,
        bool hasCustomRecoveryFactory)
    {
        _db = db;
        _tipService = tipService;
        _timeProvider = timeProvider;
        _beginRecovery = beginRecovery;
        _replacements = replacements;
        _request = request;
        _hasCustomRecoveryFactory = hasCustomRecoveryFactory;
    }

    public async Task InitializeSchemaAsync(CancellationToken ct = default)
    {
        // Protected startup was explicitly entered by its original invocation owner, not an
        // ordinary ready request or a replacement-created profile/generation after a wait.
        try
        {
            _request?.VerifyOriginalStartupMutation();
            await InitializeOriginalSchemaAsync(ct);
            if (_request is not null)
                await _request.CompleteOriginalStartupAsync(ct);
        }
        catch
        {
            _request?.RefuseOriginalStartup();
            throw;
        }
    }

    private async Task InitializeOriginalSchemaAsync(CancellationToken ct)
    {
        if (_request?.HasOriginalContinuingStartup == true)
        {
            // The genuine original owner has already returned the selected ordinary
            // or migration bootstrap. Ended cold readers are not consulted here.
            // Keep interrupted recovery, validation and cleanup in its real SQL scope.
            if (!_db.Database.IsRelational())
                throw new InvalidOperationException("The original continuing startup requires its real SQL store.");
            await ReconcileInterruptedRecoveryAsync();
            var current = await ReadSchemaStateAsync(ct);
            if (!current.IsCurrent)
                throw new InvalidOperationException(
                    "The selected original bootstrap must return the current schema before continuing startup.");
            await ValidateMigratedDatabaseAsync(ct);
            CleanupValidatedStages();
            return;
        }

        if (_db.Database.IsRelational())
        {
            await ReconcileInterruptedRecoveryAsync();
            var schemaState = await ReadSchemaStateAsync(ct);
            if (schemaState.IsCurrent)
            {
                await ValidateMigratedDatabaseAsync(ct);
                CleanupValidatedStages();
                return;
            }

            if (schemaState.AppliedMigrations.Count == 0)
            {
                _request?.VerifyOriginalStartupMutation();
                _replacements?.InvalidateBeforeReplacement();
                await _db.Database.MigrateAsync(ct);
                await ValidateMigratedDatabaseAsync(ct);
                CleanupValidatedStages();
            }
            else
                await MigrateWithSafetyBackupAsync(schemaState.AppliedMigrations, ct);
        }
        else
        {
            await _db.Database.EnsureCreatedAsync(ct);
        }
    }

    public Task SynchronizeReferenceDataAsync(Stream manifestStream, CancellationToken ct = default)
        => _tipService.SynchronizeApprovedContentAsync(manifestStream, ct);

    private async Task<SchemaState> ReadSchemaStateAsync(CancellationToken ct)
    {
        var knownMigrations = _db.GetService<IMigrationsAssembly>()
            .Migrations.Keys
            .ToHashSet(StringComparer.Ordinal);
        var appliedMigrations = await ReadAppliedMigrationIdsAsync(ct);

        DatabaseMigrationHistory.RequireCompatible(
            knownMigrations, appliedMigrations, await HasApplicationTablesAsync(ct));

        return new SchemaState(
            knownMigrations.SetEquals(appliedMigrations),
            appliedMigrations);
    }

    private async Task MigrateWithSafetyBackupAsync(
        IReadOnlySet<string> appliedMigrations,
        CancellationToken ct)
    {
        var dbPath = GetDatabasePath();
        _request?.VerifyOriginalStartupMutation();
        _replacements?.InvalidateBeforeReplacement();

        if (_hasCustomRecoveryFactory)
        {
            await MigrateWithCustomRecoveryFactoryAsync(dbPath, appliedMigrations, ct);
            return;
        }

        var targetSchemaVersion = Math.Max(
            appliedMigrations.Count + 1,
            _db.GetService<IMigrationsAssembly>().Migrations.Count);
        var currentAppVersion = ResolveCurrentAppVersion();
        var connection = _db.Database.GetDbConnection();

        await CheckpointAndCloseAsync(ct);

#if INNVT_FRAMEWORK_OPENSOURCE
        var options = new InnvtContractDatabaseMigrationOptions
        {
            ApplicationId = "kanakkupilla",
            CurrentAppVersion = currentAppVersion,
            DatabaseFilePath = dbPath,
            MaxRetainedSnapshots = RetainedMigrationBackupCount,
            DeleteTemporarySnapshotAfterVerifiedSuccess = true,
            RequireIntegrityCheckBeforeAndAfter = true,
            LegacyBaselineVersionProbeAsync = (_, _) => ValueTask.FromResult(appliedMigrations.Count),
            PrepareDatabaseFileReplacementAsync = async _ =>
            {
                await _db.Database.CloseConnectionAsync().ConfigureAwait(false);
                SqliteConnection.ClearAllPools();
                _request?.VerifyOriginalStartupMutation();
                _replacements?.InvalidateBeforeReplacement();
            },
        };

        var report = await InnvtContractDatabaseMigrationSnapshotGuard.ExecuteProtectedUpgradeAsync(
            connection,
            options,
            targetSchemaVersion,
            async (_, token) =>
            {
                _request?.VerifyOriginalStartupMutation();
                _replacements?.InvalidateBeforeReplacement();
                await _db.Database.MigrateAsync(token).ConfigureAwait(false);
                await ValidateMigratedDatabaseAsync(token).ConfigureAwait(false);
                await CheckpointAndCloseAsync(CancellationToken.None).ConfigureAwait(false);
                return targetSchemaVersion;
            },
            ct).ConfigureAwait(false);

        await HandleSnapshotGuardOutcomeAsync(
            dbPath,
            appliedMigrations,
            report.Outcome == InnvtContractMigrationOutcome.Migrated,
            report.Outcome == InnvtContractMigrationOutcome.RestoredPreMigrationSnapshotAfterFailure,
            report.Outcome == InnvtContractMigrationOutcome.DowngradeDetected,
            report.PreMigrationSnapshotPath,
            report.PreMigrationSnapshotSha384,
            report.DiagnosticMessage,
            ct);
#else
        var options = new InnvtDatabaseMigrationOptions
        {
            ApplicationId = "kanakkupilla",
            CurrentAppVersion = currentAppVersion,
            DatabaseFilePath = dbPath,
            MaxRetainedSnapshots = RetainedMigrationBackupCount,
            DeleteTemporarySnapshotAfterVerifiedSuccess = true,
            RequireIntegrityCheckBeforeAndAfter = true,
            LegacyBaselineVersionProbeAsync = (_, _) => ValueTask.FromResult(appliedMigrations.Count),
            PrepareDatabaseFileReplacementAsync = async _ =>
            {
                await _db.Database.CloseConnectionAsync().ConfigureAwait(false);
                SqliteConnection.ClearAllPools();
                _request?.VerifyOriginalStartupMutation();
                _replacements?.InvalidateBeforeReplacement();
            },
        };

        var report = await InnvtDatabaseMigrationSnapshotGuard.ExecuteProtectedUpgradeAsync(
            connection,
            options,
            targetSchemaVersion,
            async (_, token) =>
            {
                _request?.VerifyOriginalStartupMutation();
                _replacements?.InvalidateBeforeReplacement();
                await _db.Database.MigrateAsync(token).ConfigureAwait(false);
                await ValidateMigratedDatabaseAsync(token).ConfigureAwait(false);
                await CheckpointAndCloseAsync(CancellationToken.None).ConfigureAwait(false);
                return targetSchemaVersion;
            },
            ct).ConfigureAwait(false);

        await HandleSnapshotGuardOutcomeAsync(
            dbPath,
            appliedMigrations,
            report.Outcome == InnvtMigrationOutcome.Migrated,
            report.Outcome == InnvtMigrationOutcome.RestoredPreMigrationSnapshotAfterFailure,
            report.Outcome == InnvtMigrationOutcome.DowngradeDetected,
            report.PreMigrationSnapshotPath,
            report.PreMigrationSnapshotSha384,
            report.DiagnosticMessage,
            ct);
#endif
    }

    private async Task HandleSnapshotGuardOutcomeAsync(
        string dbPath,
        IReadOnlySet<string> appliedMigrations,
        bool migrated,
        bool restoredAfterFailure,
        bool downgradeDetected,
        string? snapshotPath,
        string? snapshotSha384,
        string? diagnosticMessage,
        CancellationToken ct)
    {
        if (downgradeDetected)
        {
            throw new DatabaseMigrationRecoveryRequiredException(
                DatabaseMigrationRecoveryKind.DowngradeRequired,
                diagnosticMessage ?? "The local database was created by a newer or incompatible app version. Update the app before opening this data.",
                snapshotPath,
                snapshotSha384);
        }

        if (restoredAfterFailure)
        {
            _db.ChangeTracker.Clear();
            await _db.Database.CloseConnectionAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            throw new DatabaseMigrationRecoveryRequiredException(
                DatabaseMigrationRecoveryKind.MigrationFailedRestored,
                "Database migration failed; the original encrypted database was restored.",
                snapshotPath,
                snapshotSha384);
        }

        if (!migrated)
        {
            throw new InvalidOperationException(
                diagnosticMessage ?? "Database migration could not complete safely.");
        }

        if (!string.IsNullOrWhiteSpace(snapshotPath) && File.Exists(snapshotPath))
        {
            var safetyPath = CreateMigrationSafetyPath(dbPath, appliedMigrations);
            var safetyDir = Path.GetDirectoryName(safetyPath)!;
            Directory.CreateDirectory(safetyDir);
            var tempSafetyPath = safetyPath + ".tmp";
            var bytes = await File.ReadAllBytesAsync(snapshotPath, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(tempSafetyPath, bytes, ct).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tempSafetyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tempSafetyPath, safetyPath, overwrite: true);

            foreach (var stale in Directory.EnumerateFiles(
                         safetyDir,
                         $"{RecoveryStorageNames.PreMigrationFilePrefix}*.db",
                         SearchOption.TopDirectoryOnly)
                     .Select(path => new FileInfo(path))
                     .OrderByDescending(info => info.CreationTimeUtc)
                     .ThenByDescending(info => info.Name, StringComparer.Ordinal)
                     .Skip(RetainedMigrationBackupCount))
            {
                if (File.Exists(stale.FullName))
                    stale.Delete();
            }
        }
    }

    private async Task MigrateWithCustomRecoveryFactoryAsync(
        string dbPath,
        IReadOnlySet<string> appliedMigrations,
        CancellationToken ct)
    {
        await CheckpointAndCloseAsync(ct);

        var safetyPath = CreateMigrationSafetyPath(dbPath, appliedMigrations);
        _request?.VerifyOriginalStartupMutation();
        var recovery = _beginRecovery(dbPath, safetyPath);

        try
        {
            _request?.VerifyOriginalStartupMutation();
            await _db.Database.MigrateAsync(ct);
            await ValidateMigratedDatabaseAsync(ct);
            await CheckpointAndCloseAsync(CancellationToken.None);
            DatabaseFileRecovery.FlushActiveDatabase(dbPath);
            recovery.Complete();
            recovery.PruneCompletedOriginals(RetainedMigrationBackupCount);
        }
        catch (Exception migrationException)
        {
            try
            {
                await RestoreMigrationSafetyBackupAsync(recovery);
            }
            catch (Exception recoveryException)
            {
                throw new InvalidOperationException(
                    "Database migration failed and automatic recovery could not finish. "
                    + "Keep the local recovery files and retry startup with the existing key and a valid original backup.",
                    new AggregateException(migrationException, recoveryException));
            }
            if (migrationException is OperationCanceledException)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(migrationException).Throw();
            throw new DatabaseMigrationRecoveryRequiredException(
                DatabaseMigrationRecoveryKind.MigrationFailedRestored,
                "Database migration failed; the original encrypted database was restored.",
                preMigrationSnapshotPath: safetyPath,
                innerException: migrationException);
        }
    }

    private static string ResolveCurrentAppVersion()
    {
        var entry = Assembly.GetEntryAssembly();
        if (entry is not null && entry.GetName().Name?.StartsWith("Kanakkupilla", StringComparison.OrdinalIgnoreCase) == true)
        {
            var entryVersion = AppVersionReader.Get();
            if (!string.IsNullOrWhiteSpace(entryVersion) && !string.Equals(entryVersion, "unknown", StringComparison.Ordinal))
                return entryVersion;
        }

        var infraInfo = typeof(DatabaseInitializationService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infraInfo))
            return infraInfo.Split('+', 2)[0];

        return "0.2.2";
    }

    private async Task ValidateMigratedDatabaseAsync(CancellationToken ct)
    {
        _request?.VerifyOriginalStartupMutation();
        await LocalDataRepresentationReconciler.ReconcileAsync(_db, ct);
        await ValidateSqliteIntegrityAsync(ct);
        await DatabaseInvariantValidator.ValidateAsync(_db, ct);
    }

    private async Task ValidateSqliteIntegrityAsync(CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
            await connection.OpenAsync(ct);

        try
        {
            await using (var integrityCommand = connection.CreateCommand())
            {
                integrityCommand.CommandText = "PRAGMA integrity_check;";
                var result = Convert.ToString(
                    await integrityCommand.ExecuteScalarAsync(ct),
                    System.Globalization.CultureInfo.InvariantCulture);
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Migrated database integrity validation failed.");
            }

            await using var foreignKeyCommand = connection.CreateCommand();
            foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
            await using var reader = await foreignKeyCommand.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
                throw new InvalidOperationException("Migrated database relationship validation failed.");
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    private async Task RestoreMigrationSafetyBackupAsync(DatabaseFileRecovery recovery)
    {
        await _db.Database.CloseConnectionAsync();
        SqliteConnection.ClearAllPools();
        _request?.VerifyOriginalStartupMutation();
        _replacements?.InvalidateBeforeReplacement();
        recovery.RestoreOriginal();
        await _db.Database.OpenConnectionAsync(CancellationToken.None);
        await ValidateSqliteIntegrityAsync(CancellationToken.None);
        await ReadSchemaStateAsync(CancellationToken.None);
        await CheckpointAndCloseAsync(CancellationToken.None);
        DatabaseFileRecovery.FlushActiveDatabase(GetDatabasePath());
        recovery.Complete();
        recovery.PruneCompletedOriginals(RetainedMigrationBackupCount);
        _db.ChangeTracker.Clear();
    }

    private async Task ReconcileInterruptedRecoveryAsync()
    {
        var dbPath = GetDatabasePath();
        if (!DatabaseFileRecovery.HasPendingBoundary(dbPath))
            return;
        // No SQLite connection is opened until the pending original is promoted.
        await _db.Database.CloseConnectionAsync();
        SqliteConnection.ClearAllPools();
        _request?.VerifyOriginalStartupMutation();
        _replacements?.InvalidateBeforeReplacement();
        var recovery = DatabaseFileRecovery.Resume(dbPath);
        if (recovery is null)
            return;
        await _db.Database.OpenConnectionAsync(CancellationToken.None);
        await ValidateSqliteIntegrityAsync(CancellationToken.None);
        await ReadSchemaStateAsync(CancellationToken.None);
        await CheckpointAndCloseAsync(CancellationToken.None);
        DatabaseFileRecovery.FlushActiveDatabase(dbPath);
        recovery.Complete();
        recovery.PruneCompletedOriginals(RetainedMigrationBackupCount);
        _db.ChangeTracker.Clear();
    }

    private async Task CheckpointAndCloseAsync(CancellationToken ct)
    {
        await SqliteWalCheckpoint.RequireCompleteAsync(_db.Database.GetDbConnection(), ct);
        await _db.Database.CloseConnectionAsync();
        SqliteConnection.ClearAllPools();
    }

    private void CleanupValidatedStages()
    {
        _request?.VerifyOriginalStartupMutation();
        try { DatabaseFileRecovery.CleanupUnreferencedStages(GetDatabasePath()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Existing data has validated; optional stage cleanup can be retried on the next startup.
        }
    }

    private string CreateMigrationSafetyPath(
        string dbPath,
        IReadOnlySet<string> appliedMigrations)
    {
        var directory = Path.Combine(
            Path.GetDirectoryName(dbPath)!,
            RecoveryStorageNames.MigrationSafetyBackupDirectory);
        var sourceSchema = appliedMigrations.Order(StringComparer.Ordinal).Last();
        var timestamp = _timeProvider.GetUtcNow().ToString("yyyyMMdd-HHmmss-fffffff");
        return Path.Combine(
            directory,
            $"{RecoveryStorageNames.PreMigrationFilePrefix}{sourceSchema}-{timestamp}-{Guid.NewGuid():N}.db");
    }

    private string GetDatabasePath()
    {
        var connectionString = _db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");
        return Path.GetFullPath(new SqliteConnectionStringBuilder(connectionString).DataSource);
    }

    private async Task<HashSet<string>> ReadAppliedMigrationIdsAsync(CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;

        try
        {
            if (shouldClose)
                await connection.OpenAsync(ct);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory;";

            var result = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                DatabaseMigrationHistory.AddAppliedMigration(result, reader.GetString(0));

            return result;
        }
        catch (SqliteException ex) when (
            ex.SqliteErrorCode == 1
            && ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase))
        {
            // A new database has no migration-history table yet.
            return new HashSet<string>(StringComparer.Ordinal);
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    private async Task<bool> HasApplicationTablesAsync(CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
            await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' "
                + "AND name NOT GLOB 'sqlite_*' AND name NOT IN ('__EFMigrationsHistory', '__EFMigrationsLock'));";
            return Convert.ToInt64(await command.ExecuteScalarAsync(ct)) != 0;
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    private sealed record SchemaState(
        bool IsCurrent,
        IReadOnlySet<string> AppliedMigrations);
}
