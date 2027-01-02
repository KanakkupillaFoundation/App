using System.Security.Cryptography;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Core.Onboarding;
#endif

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Production implementation of <see cref="IBackupDestinationMigrationService"/> backing Settings
/// backup destination switches, live immediate SQLCipher backups, 3-way conflict resolution,
/// and startup interrupted-migration recovery.
/// </summary>
internal sealed class BackupDestinationMigrationService : IBackupDestinationMigrationService
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly IServiceProvider _services;
    private readonly KanakkupillaBackupVaultConfiguration _vaultConfig;
    private readonly IOnboardingExperienceService _onboardingExperience;
    private readonly TimeProvider _timeProvider;
#if !INNVT_FRAMEWORK_OPENSOURCE
    private readonly IBackupDestinationProbe _probe;
    private readonly IBackupScheduledSyncPauseHandle? _pauseHandle;
#endif

    public BackupDestinationMigrationService(
        IServiceProvider services,
        KanakkupillaBackupVaultConfiguration vaultConfig,
        IOnboardingExperienceService onboardingExperience,
        TimeProvider timeProvider
#if !INNVT_FRAMEWORK_OPENSOURCE
        , IBackupDestinationProbe? probe = null,
        IBackupScheduledSyncPauseHandle? pauseHandle = null
#endif
        )
    {
        _services = services;
        _vaultConfig = vaultConfig;
        _onboardingExperience = onboardingExperience;
        _timeProvider = timeProvider;
#if !INNVT_FRAMEWORK_OPENSOURCE
        _probe = probe ?? FileSystemBackupDestinationProbe.Instance;
        _pauseHandle = pauseHandle;
#endif
    }

    public async Task<AppBackupSwitchOutcome> SwitchBackupDestinationAsync(
        AppBackupSwitchRequest request,
        IProgress<AppBackupMigrationProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var current = _onboardingExperience.GetSnapshot();

        if (request.TargetProvider == AppBackupProvider.InnvtOneFuture)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                "Innvt One Cloud Sync is coming soon as an optional paid service. Choose a free device, cloud sync folder, or custom folder.",
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }

        if (request.ConflictResolution == AppBackupTargetConflictResolution.Cancel)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Cancelled,
                "Backup destination switch cancelled. Your existing backup remains active and untouched.",
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence,
                RolledBackCleanly: true);
        }

        if (!_vaultConfig.HasEncryptionKey || string.IsNullOrEmpty(_vaultConfig.EncryptionKey))
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Failed,
                "Workspace encryption key is unavailable; encrypted backup migration requires an unlocked vault.",
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }

        string? sourceDir;
        try
        {
            sourceDir = _onboardingExperience.ResolveBackupDirectory(current.BackupProvider, current.BackupCustomPath);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            sourceDir = current.ResolvedBackupDirectory ?? _onboardingExperience.ResolveBackupDirectory(AppBackupProvider.LocalOnly);
        }

        string targetDir;
        try
        {
            targetDir = _onboardingExperience.ResolveBackupDirectory(request.TargetProvider, request.CustomFolderPath);
        }
        catch (ArgumentException ex)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                ex.Message,
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }
        catch (InvalidOperationException ex)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                ex.Message,
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }

#if INNVT_FRAMEWORK_OPENSOURCE
        _ = progress;
        var updated = _onboardingExperience.UpdateBackupPreference(
            request.TargetProvider,
            request.CustomFolderPath,
            request.Cadence);
        var meta = await ReadCurrentBackupMetadataAsync(ct).ConfigureAwait(false);
        return new AppBackupSwitchOutcome(
            AppBackupMigrationStatus.Succeeded,
            "Backup destination preference updated.",
            updated.BackupProvider,
            updated.ResolvedBackupDirectory,
            updated.BackupCadence,
            LastBackupUtc: meta.LastBackupUtc,
            LastBackupSizeBytes: meta.LastBackupSizeBytes);
#else
        var liveVaultCanonical = _probe.NormalizeCanonicalPath(_vaultConfig.LiveVaultDirectory);
        var sourceCanonical = _probe.NormalizeCanonicalPath(sourceDir);
        var targetCanonical = _probe.NormalizeCanonicalPath(targetDir);

        // Same directory cadence/provider metadata update (Coordinator intentionally treats same path as no-op).
        if (IsSamePath(sourceCanonical, targetCanonical))
        {
            if (request.TargetProvider != AppBackupProvider.LocalOnly
                && (IsSameOrDescendant(targetCanonical, liveVaultCanonical) || IsSameOrDescendant(liveVaultCanonical, targetCanonical)))
            {
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.InvalidNestedOrLiveVaultPath,
                    "Choose a backup folder outside your live workspace folder and separate from your current backup folder.",
                    current.BackupProvider,
                    current.ResolvedBackupDirectory,
                    current.BackupCadence);
            }

            if (request.Cadence != current.BackupCadence || request.TargetProvider != current.BackupProvider)
            {
                var updatedSame = _onboardingExperience.UpdateBackupPreference(
                    request.TargetProvider,
                    request.CustomFolderPath,
                    request.Cadence);
                var sameMeta = await ReadCurrentBackupMetadataAsync(ct).ConfigureAwait(false);
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.Succeeded,
                    "Backup schedule updated on active destination.",
                    updatedSame.BackupProvider,
                    updatedSame.ResolvedBackupDirectory,
                    updatedSame.BackupCadence,
                    LastBackupUtc: sameMeta.LastBackupUtc,
                    LastBackupSizeBytes: sameMeta.LastBackupSizeBytes,
                    AsyncCloudSyncNote: InnvtBackupDestinationMigrationCoordinator.BuildAsyncCloudSyncNote(ToFramework(updatedSame.BackupProvider)));
            }

            var currentMeta = await ReadCurrentBackupMetadataAsync(ct).ConfigureAwait(false);
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.AlreadyActive,
                "This backup destination is already active.",
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence,
                LastBackupUtc: currentMeta.LastBackupUtc,
                LastBackupSizeBytes: currentMeta.LastBackupSizeBytes,
                AsyncCloudSyncNote: InnvtBackupDestinationMigrationCoordinator.BuildAsyncCloudSyncNote(ToFramework(current.BackupProvider)));
        }

        // Enforce live SQLCipher vault isolation for non-LocalOnly destinations (e.g., CustomFolder, Cloud).
        // LocalOnly deliberately stores its fallback vault in the dedicated "Backups" child folder;
        // every other destination must remain outside the live database directory.
        if (request.TargetProvider != AppBackupProvider.LocalOnly)
        {
            if (IsSameOrDescendant(targetCanonical, liveVaultCanonical)
                || IsSameOrDescendant(liveVaultCanonical, targetCanonical))
            {
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.InvalidNestedOrLiveVaultPath,
                    "Choose a backup folder outside your live workspace folder and separate from your current backup folder.",
                    current.BackupProvider,
                    current.ResolvedBackupDirectory,
                    current.BackupCadence);
            }

            if (request.TargetProvider == AppBackupProvider.CustomFolder && !string.IsNullOrWhiteSpace(request.CustomFolderPath))
            {
                var customRoot = _probe.NormalizeCanonicalPath(request.CustomFolderPath.Trim());
                if (IsSameOrDescendant(customRoot, liveVaultCanonical))
                {
                    return new AppBackupSwitchOutcome(
                        AppBackupMigrationStatus.InvalidNestedOrLiveVaultPath,
                        "Choose a backup folder outside your live workspace folder and separate from your current backup folder.",
                        current.BackupProvider,
                        current.ResolvedBackupDirectory,
                        current.BackupCadence);
                }
            }
        }

        // When LocalOnly owns the fallback child folder under LiveVaultDirectory, pass a clean sibling sentinel
        // to the coordinator so LocalOnly <-> Cloud moves can write/remove LocalOnly artifacts cleanly while
        // still rejecting any user-chosen folder inside LiveVaultDirectory above.
        var coordinatorLiveVault = request.TargetProvider == AppBackupProvider.LocalOnly || current.BackupProvider == AppBackupProvider.LocalOnly
            ? Path.Combine(liveVaultCanonical, ".kanakkupilla-live-vault")
            : liveVaultCanonical;

        var adapter = CreateAdapter();
        var journalStore = new FileBackupMigrationJournalStore(_onboardingExperience.StateDirectory);
        using var coordinator = new InnvtBackupDestinationMigrationCoordinator(
            adapter,
            journalStore,
            _probe,
            _pauseHandle);

        var schemaVersion = await ReadDatabaseSchemaVersionAsync(ct).ConfigureAwait(false);
        var fwRequest = new InnvtBackupMigrationRequest
        {
            AppId = "kanakkupilla",
            AppVersion = _onboardingExperience.CurrentAppVersion,
            DatabaseSchemaVersion = schemaVersion,
            KeyFingerprintSha256 = _vaultConfig.KeyFingerprintSha256,
            LiveVaultDirectory = coordinatorLiveVault,
            Source = new InnvtBackupEndpoint(
                ToFramework(current.BackupProvider),
                sourceCanonical,
                ToFramework(current.BackupCadence),
                current.BackupCustomPath),
            Target = new InnvtBackupEndpoint(
                ToFramework(request.TargetProvider),
                targetCanonical,
                ToFramework(request.Cadence),
                request.TargetProvider == AppBackupProvider.CustomFolder ? request.CustomFolderPath?.Trim() : null),
            OldDisposition = request.OldDisposition == AppBackupOldDestinationDisposition.KeepOldCopy
                ? InnvtBackupOldDestinationDisposition.KeepOldCopy
                : InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
            ConflictResolution = request.ConflictResolution switch
            {
                AppBackupTargetConflictResolution.OverwriteTargetWithCurrent => InnvtBackupTargetConflictResolution.OverwriteTargetWithCurrent,
                AppBackupTargetConflictResolution.RestoreFromExistingTarget => InnvtBackupTargetConflictResolution.RestoreFromExistingTarget,
                AppBackupTargetConflictResolution.Cancel => InnvtBackupTargetConflictResolution.Cancel,
                _ => InnvtBackupTargetConflictResolution.Prompt,
            },
            CommitPreferenceAsync = (endpoint, _) =>
            {
                _onboardingExperience.UpdateBackupPreference(
                    FromFramework(endpoint.Provider),
                    endpoint.CustomPath,
                    FromFramework(endpoint.Cadence));
                return Task.CompletedTask;
            },
        };

        var progressBridge = progress is null
            ? null
            : new Progress<InnvtBackupMigrationProgress>(p => progress.Report(new AppBackupMigrationProgress(
                FromFrameworkStage(p.Stage),
                p.PercentComplete,
                p.Message,
                p.BytesProcessed,
                p.TotalBytes)));

        var result = await coordinator.MigrateAsync(fwRequest, progressBridge, ct).ConfigureAwait(false);
        var latest = _onboardingExperience.GetSnapshot();
        var latestMeta = await ReadCurrentBackupMetadataAsync(ct).ConfigureAwait(false);

        var lastUtc = result.CommittedManifest?.CreatedUtc ?? latestMeta.LastBackupUtc;
        var lastSize = result.CommittedManifest is { Files.Count: > 0 }
            ? result.CommittedManifest.Files.Sum(static f => f.SizeBytes)
            : latestMeta.LastBackupSizeBytes;

        return new AppBackupSwitchOutcome(
            FromFrameworkStatus(result.Status),
            result.Message,
            latest.BackupProvider,
            latest.ResolvedBackupDirectory,
            latest.BackupCadence,
            Conflict: result.Conflict is null ? null : FromFrameworkConflict(result.Conflict),
            LastBackupUtc: lastUtc,
            LastBackupSizeBytes: lastSize,
            AsyncCloudSyncNote: result.AsyncCloudSyncNote,
            CleanupWarning: result.CleanupWarning,
            RolledBackCleanly: result.RolledBackCleanly,
            WorkspaceRestored: result.IsSuccess && request.ConflictResolution == AppBackupTargetConflictResolution.RestoreFromExistingTarget);
#endif
    }

    public async Task<AppBackupSwitchOutcome> RunBackupNowAsync(CancellationToken ct = default)
    {
        var current = _onboardingExperience.GetSnapshot();
        if (current.BackupProvider == AppBackupProvider.InnvtOneFuture)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                "Innvt One Cloud Sync is not available yet. Choose a free device or drive folder.",
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }

        if (!_vaultConfig.HasEncryptionKey || string.IsNullOrEmpty(_vaultConfig.EncryptionKey))
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Failed,
                "Workspace encryption key is unavailable; encrypted backup requires an unlocked vault.",
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }

#if INNVT_FRAMEWORK_OPENSOURCE
        var meta = await ReadCurrentBackupMetadataAsync(ct).ConfigureAwait(false);
        return new AppBackupSwitchOutcome(
            AppBackupMigrationStatus.DestinationUnavailable,
            "Automated in-place snapshot backup requires the Sovereign Framework build.",
            current.BackupProvider,
            current.ResolvedBackupDirectory,
            current.BackupCadence,
            LastBackupUtc: meta.LastBackupUtc,
            LastBackupSizeBytes: meta.LastBackupSizeBytes);
#else
        string targetDir;
        try
        {
            targetDir = _onboardingExperience.ResolveBackupDirectory(current.BackupProvider, current.BackupCustomPath);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                ex.Message,
                current.BackupProvider,
                current.ResolvedBackupDirectory,
                current.BackupCadence);
        }

        var targetCanonical = _probe.NormalizeCanonicalPath(targetDir);
        var probeResult = await _probe.ProbeWriteAccessAsync(targetCanonical, ct).ConfigureAwait(false);
        if (!probeResult.IsReachable || !probeResult.IsWritable)
        {
            var mappedFailure = probeResult.FailureStatus == InnvtBackupMigrationStatus.Succeeded
                ? AppBackupMigrationStatus.DestinationUnavailable
                : FromFrameworkStatus(probeResult.FailureStatus);
            return new AppBackupSwitchOutcome(
                mappedFailure,
                string.IsNullOrWhiteSpace(probeResult.DiagnosticMessage)
                    ? "The active backup destination is currently unavailable or not writable."
                    : probeResult.DiagnosticMessage!,
                current.BackupProvider,
                targetCanonical,
                current.BackupCadence);
        }

        IAsyncDisposable? pauseLease = null;
        if (_pauseHandle is not null)
        {
            pauseLease = await _pauseHandle.TryAcquirePauseAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            if (pauseLease is null)
            {
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.ConcurrentOperationInProgress,
                    "Another backup operation is currently running. Wait for it to finish before backing up again.",
                    current.BackupProvider,
                    targetCanonical,
                    current.BackupCadence);
            }
        }

        var stagingDir = Path.Combine(
            targetCanonical,
            ($".innvt-migration-staging-now-{Guid.NewGuid():N}")[..32]);

        try
        {
            var adapter = CreateAdapter();
            var schemaVersion = await ReadDatabaseSchemaVersionAsync(ct).ConfigureAwait(false);
            var dummyRequest = new InnvtBackupMigrationRequest
            {
                AppId = "kanakkupilla",
                AppVersion = _onboardingExperience.CurrentAppVersion,
                DatabaseSchemaVersion = schemaVersion,
                KeyFingerprintSha256 = _vaultConfig.KeyFingerprintSha256,
                LiveVaultDirectory = _probe.NormalizeCanonicalPath(_vaultConfig.LiveVaultDirectory),
                Source = new InnvtBackupEndpoint(ToFramework(current.BackupProvider), targetCanonical, ToFramework(current.BackupCadence), current.BackupCustomPath),
                Target = new InnvtBackupEndpoint(ToFramework(current.BackupProvider), targetCanonical, ToFramework(current.BackupCadence), current.BackupCustomPath),
            };

            var estimatedBytes = await adapter.EstimateBackupSizeBytesAsync(_vaultConfig.LiveVaultDirectory, ct).ConfigureAwait(false);
            var requiredBytes = checked(estimatedBytes * 2 + 1024L * 1024L);
            if (probeResult.AvailableFreeBytes is { } free && free < requiredBytes)
            {
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.InsufficientSpace,
                    $"Not enough free space in the backup folder (requires {FormatBytes(requiredBytes)}, available {FormatBytes(free)}).",
                    current.BackupProvider,
                    targetCanonical,
                    current.BackupCadence);
            }

            Directory.CreateDirectory(stagingDir);
            await adapter.ExportConsistentBackupSnapshotAsync(_vaultConfig.LiveVaultDirectory, stagingDir, dummyRequest, ct).ConfigureAwait(false);

            var stagedPayload = Path.Combine(stagingDir, KanakkupillaBackupVaultConfiguration.SnapshotFileName);
            if (!await adapter.VerifyEncryptedBackupFileAsync(stagedPayload, _vaultConfig.KeyFingerprintSha256, ct).ConfigureAwait(false))
            {
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.VerificationFailed,
                    "Created backup snapshot failed read-only SQLCipher verification.",
                    current.BackupProvider,
                    targetCanonical,
                    current.BackupCadence);
            }

            var (sizeBytes, shaHex) = await ComputeFileSha256Async(stagedPayload, ct).ConfigureAwait(false);
            var createdUtc = _timeProvider.GetUtcNow();
            var manifest = new InnvtBackupArchiveManifest
            {
                SchemaVersion = InnvtBackupArchiveManifest.CurrentSchemaVersion,
                AppId = "kanakkupilla",
                AppVersion = _onboardingExperience.CurrentAppVersion,
                DatabaseSchemaVersion = schemaVersion,
                KeyFingerprintSha256 = _vaultConfig.KeyFingerprintSha256,
                CreatedUtc = createdUtc,
                Provider = ToFramework(current.BackupProvider),
                Cadence = ToFramework(current.BackupCadence),
                EncryptedAtRest = true,
                Files = [new InnvtBackupFileDigest(KanakkupillaBackupVaultConfiguration.SnapshotFileName, sizeBytes, shaHex)],
            };

            var stagedManifest = Path.Combine(stagingDir, InnvtBackupArchiveManifest.FileName);
            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestJsonOptions);
            await using (var fs = new FileStream(stagedManifest, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                await fs.WriteAsync(manifestBytes, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }

            var finalPayload = Path.Combine(targetCanonical, KanakkupillaBackupVaultConfiguration.SnapshotFileName);
            var finalManifest = Path.Combine(targetCanonical, InnvtBackupArchiveManifest.FileName);
            File.Move(stagedPayload, finalPayload, overwrite: true);
            File.Move(stagedManifest, finalManifest, overwrite: true);

            if (!await adapter.VerifyEncryptedBackupFileAsync(finalPayload, _vaultConfig.KeyFingerprintSha256, ct).ConfigureAwait(false))
            {
                return new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.VerificationFailed,
                    "Committed backup snapshot failed post-move read-only SQLCipher verification.",
                    current.BackupProvider,
                    targetCanonical,
                    current.BackupCadence);
            }

            var syncNote = InnvtBackupDestinationMigrationCoordinator.BuildAsyncCloudSyncNote(ToFramework(current.BackupProvider));
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Succeeded,
                "Encrypted SQLCipher backup completed and verified.",
                current.BackupProvider,
                targetCanonical,
                current.BackupCadence,
                LastBackupUtc: createdUtc,
                LastBackupSizeBytes: sizeBytes,
                AsyncCloudSyncNote: syncNote);
        }
        catch (OperationCanceledException)
        {
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Cancelled,
                "Backup operation cancelled.",
                current.BackupProvider,
                targetCanonical,
                current.BackupCadence,
                RolledBackCleanly: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            var status = ex is UnauthorizedAccessException ? AppBackupMigrationStatus.PermissionDenied : AppBackupMigrationStatus.Failed;
            return new AppBackupSwitchOutcome(
                status,
                $"Encrypted backup failed: {ex.Message}",
                current.BackupProvider,
                targetCanonical,
                current.BackupCadence);
        }
        finally
        {
            if (Directory.Exists(stagingDir))
            {
                try { Directory.Delete(stagingDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            if (pauseLease is not null)
                await pauseLease.DisposeAsync().ConfigureAwait(false);
        }
#endif
    }

    public async Task<AppBackupMetadataSummary> ReadCurrentBackupMetadataAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = _onboardingExperience.GetSnapshot();
        var dir = current.ResolvedBackupDirectory;
        if (string.IsNullOrWhiteSpace(dir))
            return new AppBackupMetadataSummary(null, null);

#if INNVT_FRAMEWORK_OPENSOURCE
        var legacyManifest = Path.Combine(dir, "innvt-backup-manifest.json");
        if (!File.Exists(legacyManifest))
            return new AppBackupMetadataSummary(null, null);
        try
        {
            using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(legacyManifest, ct).ConfigureAwait(false));
            DateTimeOffset? createdUtc = doc.RootElement.TryGetProperty("createdUtc", out var utcProp) && utcProp.TryGetDateTimeOffset(out var dt)
                ? dt
                : null;
            return new AppBackupMetadataSummary(createdUtc, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppBackupMetadataSummary(null, null);
        }
#else
        var manifestPath = Path.Combine(dir, InnvtBackupArchiveManifest.FileName);
        if (!File.Exists(manifestPath))
            return new AppBackupMetadataSummary(null, null);

        try
        {
            var bytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<InnvtBackupArchiveManifest>(bytes, ManifestJsonOptions);
            if (manifest is null || manifest.Files.Count == 0)
                return new AppBackupMetadataSummary(manifest?.CreatedUtc, null);

            var totalBytes = manifest.Files.Sum(static f => f.SizeBytes);
            return new AppBackupMetadataSummary(manifest.CreatedUtc, totalBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppBackupMetadataSummary(null, null);
        }
#endif
    }

    public async Task<int> RecoverInterruptedMigrationAsync(CancellationToken ct = default)
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        ct.ThrowIfCancellationRequested();
        return 0;
#else
        var scanDirs = new List<string>();
        var snapshot = _onboardingExperience.GetSnapshot();
        if (!string.IsNullOrWhiteSpace(snapshot.ResolvedBackupDirectory))
            scanDirs.Add(snapshot.ResolvedBackupDirectory);

        foreach (var location in snapshot.DetectedLocations)
        {
            if (location.IsAvailableOnDevice && !string.IsNullOrWhiteSpace(location.ResolvedDirectoryPath))
                scanDirs.Add(location.ResolvedDirectoryPath);
        }

        try
        {
            scanDirs.Add(_onboardingExperience.ResolveBackupDirectory(AppBackupProvider.LocalOnly));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
        }

        var journalStore = new FileBackupMigrationJournalStore(_onboardingExperience.StateDirectory);
        using var coordinator = new InnvtBackupDestinationMigrationCoordinator(
            CreateAdapter(),
            journalStore,
            _probe,
            _pauseHandle);
        var report = await coordinator.RecoverInterruptedMigrationAsync(scanDirs, ct).ConfigureAwait(false);
        return report.CleanedStagingDirectoriesCount;
#endif
    }

#if !INNVT_FRAMEWORK_OPENSOURCE
    private KanakkupillaBackupSnapshotTransferAdapter CreateAdapter()
        => new(
            _services,
            _vaultConfig,
            _timeProvider,
            _services.GetService<ILocalDataOperationCoordinator>(),
            _services.GetService<IStatementImportPreviewLifetime>());

    private async Task<int> ReadDatabaseSchemaVersionAsync(CancellationToken ct)
    {
        try
        {
            var db = _services.GetService<KanakkupillaDbContext>();
            if (db is null || !db.Database.IsRelational())
                return 0;

            var applied = await db.Database.GetAppliedMigrationsAsync(ct).ConfigureAwait(false);
            return applied.Count();
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            return 0;
        }
    }

    private static async Task<(long SizeBytes, string Sha256Hex)> ComputeFileSha256Async(string filePath, CancellationToken ct)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await fs.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            sha.AppendData(buffer.AsSpan(0, read));
            total += read;
        }

        return (total, Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant());
    }

    private static string FormatBytes(long bytes) =>
        bytes < 1024L * 1024L
            ? $"{Math.Max(1L, bytes / 1024L)} KB"
            : $"{bytes / (1024.0 * 1024.0):F1} MB";

    private static bool IsSamePath(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var normLeft = Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normRight = Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(normLeft, normRight, comparison);
    }

    private static bool IsSameOrDescendant(string candidate, string parent)
    {
        if (IsSamePath(candidate, parent))
            return true;

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var normCandidate = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return normCandidate.StartsWith(normParent, comparison);
    }

    private static AppBackupConflictSummary FromFrameworkConflict(InnvtBackupConflictInfo conflict) => new(
        conflict.TargetDirectoryPath,
        conflict.HasManifest,
        conflict.IsVerifiedIntact,
        conflict.KeyFingerprintMatches,
        conflict.TotalSizeBytes,
        conflict.ArtifactCount,
        conflict.SummaryDescription,
        conflict.Manifest?.CreatedUtc,
        conflict.Manifest?.AppVersion);

    private static AppBackupMigrationStage FromFrameworkStage(InnvtBackupMigrationStage stage) => stage switch
    {
        InnvtBackupMigrationStage.ProbingTarget => AppBackupMigrationStage.ProbingTarget,
        InnvtBackupMigrationStage.CheckingSource => AppBackupMigrationStage.CheckingSource,
        InnvtBackupMigrationStage.ExportingSnapshot => AppBackupMigrationStage.ExportingSnapshot,
        InnvtBackupMigrationStage.Staged or InnvtBackupMigrationStage.VerifyingTarget or InnvtBackupMigrationStage.Verified or InnvtBackupMigrationStage.Committed => AppBackupMigrationStage.VerifyingTarget,
        InnvtBackupMigrationStage.RestoringExistingTarget => AppBackupMigrationStage.RestoringExistingTarget,
        InnvtBackupMigrationStage.CleaningOldDestination => AppBackupMigrationStage.CleaningOldDestination,
        InnvtBackupMigrationStage.Completed => AppBackupMigrationStage.Completed,
        _ => AppBackupMigrationStage.ExportingSnapshot,
    };

    private static AppBackupMigrationStatus FromFrameworkStatus(InnvtBackupMigrationStatus status) => status switch
    {
        InnvtBackupMigrationStatus.Succeeded => AppBackupMigrationStatus.Succeeded,
        InnvtBackupMigrationStatus.CompletedWithCleanupWarning => AppBackupMigrationStatus.CompletedWithCleanupWarning,
        InnvtBackupMigrationStatus.AlreadyActive => AppBackupMigrationStatus.AlreadyActive,
        InnvtBackupMigrationStatus.TargetBackupConflict => AppBackupMigrationStatus.TargetBackupConflict,
        InnvtBackupMigrationStatus.Cancelled => AppBackupMigrationStatus.Cancelled,
        InnvtBackupMigrationStatus.DestinationUnavailable => AppBackupMigrationStatus.DestinationUnavailable,
        InnvtBackupMigrationStatus.PermissionDenied => AppBackupMigrationStatus.PermissionDenied,
        InnvtBackupMigrationStatus.ReadOnlyVolume => AppBackupMigrationStatus.ReadOnlyVolume,
        InnvtBackupMigrationStatus.VolumeDisconnected => AppBackupMigrationStatus.VolumeDisconnected,
        InnvtBackupMigrationStatus.InsufficientSpace => AppBackupMigrationStatus.InsufficientSpace,
        InnvtBackupMigrationStatus.InvalidNestedOrLiveVaultPath => AppBackupMigrationStatus.InvalidNestedOrLiveVaultPath,
        InnvtBackupMigrationStatus.SourceCloudFilesNotDownloaded => AppBackupMigrationStatus.SourceCloudFilesNotDownloaded,
        InnvtBackupMigrationStatus.KeyFingerprintMismatch => AppBackupMigrationStatus.KeyFingerprintMismatch,
        InnvtBackupMigrationStatus.VerificationFailed => AppBackupMigrationStatus.VerificationFailed,
        InnvtBackupMigrationStatus.ConcurrentOperationInProgress => AppBackupMigrationStatus.ConcurrentOperationInProgress,
        _ => AppBackupMigrationStatus.Failed,
    };

    private static InnvtBackupProvider ToFramework(AppBackupProvider provider) => provider switch
    {
        AppBackupProvider.LocalOnly => InnvtBackupProvider.LocalOnly,
        AppBackupProvider.AppleICloudDrive => InnvtBackupProvider.AppleICloudDrive,
        AppBackupProvider.GoogleDrive => InnvtBackupProvider.GoogleDrive,
        AppBackupProvider.OneDrive => InnvtBackupProvider.OneDrive,
        AppBackupProvider.CustomFolder => InnvtBackupProvider.CustomFolder,
        AppBackupProvider.InnvtOneFuture => InnvtBackupProvider.InnvtOneFuture,
        _ => InnvtBackupProvider.LocalOnly,
    };

    private static AppBackupProvider FromFramework(InnvtBackupProvider provider) => provider switch
    {
        InnvtBackupProvider.LocalOnly => AppBackupProvider.LocalOnly,
        InnvtBackupProvider.AppleICloudDrive => AppBackupProvider.AppleICloudDrive,
        InnvtBackupProvider.GoogleDrive => AppBackupProvider.GoogleDrive,
        InnvtBackupProvider.OneDrive => AppBackupProvider.OneDrive,
        InnvtBackupProvider.CustomFolder => AppBackupProvider.CustomFolder,
        InnvtBackupProvider.InnvtOneFuture => AppBackupProvider.InnvtOneFuture,
        _ => AppBackupProvider.LocalOnly,
    };

    private static InnvtBackupCadence ToFramework(AppBackupCadence cadence) => cadence switch
    {
        AppBackupCadence.Manual => InnvtBackupCadence.Manual,
        AppBackupCadence.Daily => InnvtBackupCadence.Daily,
        AppBackupCadence.Weekly => InnvtBackupCadence.Weekly,
        _ => InnvtBackupCadence.Daily,
    };

    private static AppBackupCadence FromFramework(InnvtBackupCadence cadence) => cadence switch
    {
        InnvtBackupCadence.Manual => AppBackupCadence.Manual,
        InnvtBackupCadence.Daily => AppBackupCadence.Daily,
        InnvtBackupCadence.Weekly => AppBackupCadence.Weekly,
        _ => AppBackupCadence.Daily,
    };
#endif
}
