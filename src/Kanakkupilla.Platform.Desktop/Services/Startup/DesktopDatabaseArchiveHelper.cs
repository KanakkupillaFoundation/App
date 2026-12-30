using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

internal sealed record DesktopRecoveryResult(bool Succeeded, string Message);

/// <summary>
/// Non-destructive archival helper delegating quarantine moves and SHA-256 receipts to Framework
/// <see cref="ProfileArchiveCoordinator"/> under <c>ArchivedProfiles</c> without deleting user data.
/// </summary>
internal static class DesktopDatabaseArchiveHelper
{
    public const string ArchiveDirectoryName = "ArchivedProfiles";

    public static DesktopRecoveryResult ArchiveExistingDatabaseFiles(
        string databasePath,
        DateTimeOffset utcNow,
        out string? archiveFolderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (!Path.IsPathFullyQualified(databasePath))
            throw new ArgumentException("Supply the absolute database path.", nameof(databasePath));

        archiveFolderPath = null;
        var fullDbPath = Path.GetFullPath(databasePath);
        var profileDir = Path.GetDirectoryName(fullDbPath)
            ?? throw new InvalidOperationException("Database directory path unavailable.");

        EnsureTargetIsNotSymlink(profileDir);

        var dbFileName = Path.GetFileName(fullDbPath);
        var targetLeaves = new HashSet<string>(StringComparer.Ordinal)
        {
            dbFileName,
            dbFileName + "-wal",
            dbFileName + "-shm",
        };

        var hasBlockingFiles = false;
        foreach (var leaf in targetLeaves)
        {
            var candidate = Path.Combine(profileDir, leaf);
            EnsureTargetIsNotSymlink(candidate);
            if (File.Exists(candidate))
                hasBlockingFiles = true;
        }

        var archivesRoot = Path.Combine(profileDir, ArchiveDirectoryName);
        EnsureTargetIsNotSymlink(archivesRoot);

        if (!hasBlockingFiles)
        {
            return new DesktopRecoveryResult(
                true,
                "No blocking database files remain. Ready to start a fresh local profile.");
        }

        // Preserve safety backups, prior archives, and any non-blocking profile entries untouched.
        var excluded = new HashSet<string>(StringComparer.Ordinal)
        {
            ArchiveDirectoryName,
        };
        foreach (var entryPath in Directory.EnumerateFileSystemEntries(profileDir))
        {
            var leaf = Path.GetFileName(entryPath);
            if (!targetLeaves.Contains(leaf))
                excluded.Add(leaf);
        }

        var archived = ProfileArchiveCoordinator.ArchiveProfile(
            profileDir,
            archiveParentDirectory: archivesRoot,
            excludedLeafNames: excluded,
            timestampUtc: utcNow);

        archiveFolderPath = archived.ArchiveDirectoryPath;
        if (!archived.Succeeded)
        {
            return new DesktopRecoveryResult(
                false,
                archived.ErrorMessage ?? "Existing database files could not be safely archived.");
        }

        return new DesktopRecoveryResult(
            true,
            $"Existing database files were moved safely to {ArchiveDirectoryName}/{Path.GetFileName(archived.ArchiveDirectoryPath)}. Reopening cleanly...");
    }

    private static void EnsureTargetIsNotSymlink(string path)
    {
        var fileInfo = new FileInfo(path);
        var directoryInfo = new DirectoryInfo(path);
        if (fileInfo.LinkTarget is not null
            || directoryInfo.LinkTarget is not null
            || (OperatingSystem.IsWindows() && Path.Exists(path) && (fileInfo.Attributes & FileAttributes.ReparsePoint) != 0))
        {
            throw new IOException($"Refusing symbolic link or reparse point at '{path}'.");
        }
    }
}
