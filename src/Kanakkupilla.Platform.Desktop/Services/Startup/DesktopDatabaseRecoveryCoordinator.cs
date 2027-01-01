using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.UI.Views;
#if MACOS
using Kanakkupilla.Platform.Desktop.Services.MacOS;
#elif !WINDOWS
using Kanakkupilla.Platform.Desktop.Services.MacOS;
#endif

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

internal static class DesktopDatabaseRecoveryCoordinator
{
    public static StartupDatabaseRecoveryHandlers CreateHandlers(
        DesktopStorageNames storageNames,
        Action releaseLocksAndRelaunch)
    {
        ArgumentNullException.ThrowIfNull(storageNames);
        ArgumentNullException.ThrowIfNull(releaseLocksAndRelaunch);

        var restoreSource = DiscoverRestoreSource(storageNames);

        return new StartupDatabaseRecoveryHandlers(
            CanMigrateLegacyKeychain: OperatingSystem.IsMacOS(),
            MigrateLegacyKeychainAsync: () => Task.Run(() => MigrateOnceCoreAsync(storageNames)),
            ArchiveAndResetAsync: () => Task.Run(() => ArchiveCore(storageNames)),
            RelaunchApplication: releaseLocksAndRelaunch,
            CanRestoreFromBackup: restoreSource is not null,
            BackupSummaryPreview: restoreSource?.SummaryPreview,
            RestoreFromBackupAsync: restoreSource is null
                ? null
                : () => Task.Run(() => RestoreFromSourceCoreAsync(storageNames, restoreSource)),
            RetryAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Retrying local startup...")));
    }

    private static async Task<StartupRecoveryOutcome> MigrateOnceCoreAsync(DesktopStorageNames storageNames)
    {
#if WINDOWS
        return new StartupRecoveryOutcome(
            false,
            "Legacy macOS Keychain migration is only supported on macOS.");
#else
        if (!OperatingSystem.IsMacOS())
        {
            return new StartupRecoveryOutcome(
                false,
                "Legacy macOS Keychain migration is only supported on macOS.");
        }

        using var destination = DesktopSecureStorageFactory.CreateForDiscovery(storageNames) as IDisposable;
        var destinationStorage = destination as Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService
            ?? DesktopSecureStorageFactory.CreateForDiscovery(storageNames);
        var result = await MacOsLegacyLoginKeychainMigrator.MigrateOnceAsync(
            storageNames,
            key => ProtectedLocalDatabaseRegistration.VerifyDatabaseOpensWithKey(storageNames.DatabasePath, key),
            destinationStorage: destinationStorage)
            .ConfigureAwait(false);
        return new StartupRecoveryOutcome(result.Succeeded, result.Message);
#endif
    }

    private static StartupRecoveryOutcome ArchiveCore(DesktopStorageNames storageNames)
    {
        var result = DesktopDatabaseArchiveHelper.ArchiveExistingDatabaseFiles(
            storageNames.DatabasePath,
            TimeProvider.System.GetUtcNow(),
            out _);
        if (result.Succeeded)
        {
            new Kanakkupilla.Infrastructure.Services.OnboardingExperienceService(storageNames.DataDirectory)
                .ResetForFreshStart();
            return new StartupRecoveryOutcome(
                true,
                $"{result.Message} Onboarding state was reset so you can start fresh when you reopen Kanakkupilla.");
        }

        return new StartupRecoveryOutcome(result.Succeeded, result.Message);
    }

    private sealed record DiscoveredRestoreSource(
        bool IsVerifiedSnapshot,
        string SourcePath,
        string? ExpectedSha384,
        string SummaryPreview,
        DateTimeOffset TimestampUtc);

    private static DiscoveredRestoreSource? DiscoverRestoreSource(DesktopStorageNames storageNames)
    {
        try
        {
            var dbPath = Path.GetFullPath(storageNames.DatabasePath);
            var dbDir = Path.GetDirectoryName(dbPath) ?? storageNames.DataDirectory;
            var dbFileName = Path.GetFileName(dbPath);
            var snapshotDir = Path.Combine(dbDir, "migration-snapshots");

            var verifiedSnapshots = new List<DiscoveredRestoreSource>();
            if (Directory.Exists(snapshotDir) && !IsSymlink(snapshotDir))
            {
                foreach (var manifestPath in Directory.EnumerateFiles(
                    snapshotDir,
                    $"{dbFileName}.pre-v*.sha384.json",
                    SearchOption.TopDirectoryOnly))
                {
                    if (IsSymlink(manifestPath))
                        continue;

                    if (TryReadVerifiedSnapshot(snapshotDir, manifestPath, out var verified) && verified is not null)
                        verifiedSnapshots.Add(verified);
                }
            }

            if (verifiedSnapshots.Count > 0)
            {
                verifiedSnapshots.Sort((left, right) => right.TimestampUtc.CompareTo(left.TimestampUtc));
                return verifiedSnapshots[0];
            }

            var backupCandidates = new List<DiscoveredRestoreSource>();
            foreach (var candidateDir in EnumerateCandidateBackupDirectories(storageNames))
            {
                if (!Directory.Exists(candidateDir) || IsSymlink(candidateDir))
                    continue;

                foreach (var file in Directory.EnumerateFiles(candidateDir, "*.kpbackup", SearchOption.TopDirectoryOnly))
                {
                    if (IsSymlink(file))
                        continue;

                    var info = new FileInfo(file);
                    var modifiedUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
                    var summary = $"Encrypted backup '{info.Name}' ({modifiedUtc.ToLocalTime():MMM d, yyyy h:mm tt}). Restoring archives the blocked database and opens encrypted import.";
                    backupCandidates.Add(new DiscoveredRestoreSource(
                        IsVerifiedSnapshot: false,
                        SourcePath: file,
                        ExpectedSha384: null,
                        SummaryPreview: summary,
                        TimestampUtc: modifiedUtc));
                }
            }

            if (backupCandidates.Count > 0)
            {
                backupCandidates.Sort((left, right) => right.TimestampUtc.CompareTo(left.TimestampUtc));
                return backupCandidates[0];
            }
        }
        catch
        {
            // Startup recovery discovery must remain non-throwing so the calm recovery screen always renders.
        }

        return null;
    }

    private static bool TryReadVerifiedSnapshot(
        string snapshotDir,
        string manifestPath,
        out DiscoveredRestoreSource? source)
    {
        source = null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            var root = doc.RootElement;
            var snapshotFileName = root.TryGetProperty("snapshotFileName", out var fileEl) ? fileEl.GetString() : null;
            var expectedSha = root.TryGetProperty("plaintextSha384", out var shaEl) ? shaEl.GetString() : null;
            var appVersion = root.TryGetProperty("appVersion", out var verEl) ? verEl.GetString() : null;
            var createdRaw = root.TryGetProperty("createdUtc", out var utcEl) ? utcEl.GetString() : null;

            if (string.IsNullOrWhiteSpace(snapshotFileName)
                || string.IsNullOrWhiteSpace(expectedSha)
                || !string.Equals(snapshotFileName, Path.GetFileName(snapshotFileName), StringComparison.Ordinal))
            {
                return false;
            }

            var snapshotPath = Path.Combine(snapshotDir, snapshotFileName);
            if (!File.Exists(snapshotPath) || IsSymlink(snapshotPath))
                return false;

            var bytes = File.ReadAllBytes(snapshotPath);
            var actualSha = Convert.ToHexStringLower(SHA384.HashData(bytes));
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                return false;

            var timestamp = DateTimeOffset.TryParse(
                createdRaw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed)
                ? parsed
                : new DateTimeOffset(File.GetLastWriteTimeUtc(snapshotPath), TimeSpan.Zero);

            var versionSuffix = string.IsNullOrWhiteSpace(appVersion) ? string.Empty : $" (app v{appVersion})";
            var summary = $"Verified pre-update database snapshot from {timestamp.ToLocalTime():MMM d, yyyy h:mm tt}{versionSuffix}. Restoring archives the blocked file and reopens cleanly.";
            source = new DiscoveredRestoreSource(
                IsVerifiedSnapshot: true,
                SourcePath: snapshotPath,
                ExpectedSha384: expectedSha,
                SummaryPreview: summary,
                TimestampUtc: timestamp);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateCandidateBackupDirectories(DesktopStorageNames storageNames)
    {
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        void AddIfValid(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            var full = Path.GetFullPath(path.Trim());
            if (seen.Add(full))
            {
                // Added to ordered unique set; yielded below via array copy.
            }
        }

        try
        {
            var onboarding = new Kanakkupilla.Infrastructure.Services.OnboardingExperienceService(storageNames.DataDirectory);
            var snapshot = onboarding.GetSnapshot();
            AddIfValid(snapshot.ResolvedBackupDirectory);
            foreach (var location in snapshot.DetectedLocations)
            {
                if (!location.IsAvailableOnDevice || string.IsNullOrWhiteSpace(location.ResolvedDirectoryPath))
                    continue;

                AddIfValid(location.ResolvedDirectoryPath);
                AddIfValid(Path.Combine(location.ResolvedDirectoryPath, "Kanakkupilla", "Backups"));
                AddIfValid(Path.Combine(location.ResolvedDirectoryPath, "Innvt Backups", "Kanakkupilla"));
            }
        }
        catch
        {
            // Fall back to default local directory when onboarding snapshot is unreadable.
        }

        AddIfValid(Path.Combine(storageNames.DataDirectory, "Backups"));
        return seen.ToArray();
    }

    private static async Task<StartupRecoveryOutcome> RestoreFromSourceCoreAsync(
        DesktopStorageNames storageNames,
        DiscoveredRestoreSource source)
    {
        try
        {
            if (source.IsVerifiedSnapshot)
            {
                if (!File.Exists(source.SourcePath) || IsSymlink(source.SourcePath) || string.IsNullOrWhiteSpace(source.ExpectedSha384))
                {
                    return new StartupRecoveryOutcome(
                        false,
                        "The verified pre-update snapshot is no longer available on disk.");
                }

                var snapshotBytes = await File.ReadAllBytesAsync(source.SourcePath).ConfigureAwait(false);
                var actualSha = Convert.ToHexStringLower(SHA384.HashData(snapshotBytes));
                if (!string.Equals(actualSha, source.ExpectedSha384, StringComparison.OrdinalIgnoreCase))
                {
                    return new StartupRecoveryOutcome(
                        false,
                        "The pre-update snapshot failed SHA-384 integrity verification; no database files were altered.");
                }

                var archiveResult = DesktopDatabaseArchiveHelper.ArchiveExistingDatabaseFiles(
                    storageNames.DatabasePath,
                    TimeProvider.System.GetUtcNow(),
                    out _);
                if (!archiveResult.Succeeded)
                    return new StartupRecoveryOutcome(false, archiveResult.Message);

                var dbPath = Path.GetFullPath(storageNames.DatabasePath);
                var dbDir = Path.GetDirectoryName(dbPath)
                    ?? throw new InvalidOperationException("Database directory path unavailable.");
                if (IsSymlink(dbDir) || IsSymlink(dbPath))
                    return new StartupRecoveryOutcome(false, "Refusing symbolic link at database destination.");

                Directory.CreateDirectory(dbDir);
                var tmpPath = Path.Combine(dbDir, $".{Path.GetFileName(dbPath)}.restore.{Guid.NewGuid():N}.tmp");
                await File.WriteAllBytesAsync(tmpPath, snapshotBytes).ConfigureAwait(false);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(tmpPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

                File.Move(tmpPath, dbPath, overwrite: true);
                return new StartupRecoveryOutcome(
                    true,
                    $"Restored verified pre-update snapshot ({source.TimestampUtc.ToLocalTime():MMM d, yyyy h:mm tt}) and archived prior database files to {DesktopDatabaseArchiveHelper.ArchiveDirectoryName}. Reopening cleanly...");
            }

            if (!File.Exists(source.SourcePath) || IsSymlink(source.SourcePath))
            {
                return new StartupRecoveryOutcome(
                    false,
                    "The selected encrypted backup file is no longer available on disk.");
            }

            var backupArchive = DesktopDatabaseArchiveHelper.ArchiveExistingDatabaseFiles(
                storageNames.DatabasePath,
                TimeProvider.System.GetUtcNow(),
                out _);
            if (!backupArchive.Succeeded)
                return new StartupRecoveryOutcome(false, backupArchive.Message);

            new Kanakkupilla.Infrastructure.Services.OnboardingExperienceService(storageNames.DataDirectory)
                .ResetForFreshStart();

            return new StartupRecoveryOutcome(
                true,
                $"{backupArchive.Message} Encrypted backup '{Path.GetFileName(source.SourcePath)}' is ready to import when Kanakkupilla reopens.");
        }
        catch (Exception ex)
        {
            return new StartupRecoveryOutcome(
                false,
                $"Restore could not complete safely ({ex.GetType().Name}). Your archived data remains untouched.");
        }
    }

    private static bool IsSymlink(string path)
    {
        var fileInfo = new FileInfo(path);
        var dirInfo = new DirectoryInfo(path);
        return fileInfo.LinkTarget is not null
            || dirInfo.LinkTarget is not null
            || (OperatingSystem.IsWindows() && Path.Exists(path) && (fileInfo.Attributes & FileAttributes.ReparsePoint) != 0);
    }
}
