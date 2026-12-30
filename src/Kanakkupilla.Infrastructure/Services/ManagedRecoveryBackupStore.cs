using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Infrastructure.Services;

internal static class ManagedRecoveryBackupStore
{
    public static void Erase(string databasePath)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        var failures = new List<Exception>();
        // Staged restore files use the active device key; failed cleanup must not
        // leave a recoverable app-owned copy after an explicit erase.
        foreach (var purpose in new[] { "export", "import-portable", "import-staged" })
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(parent,
                    $".{Path.GetFileName(databasePath)}.{purpose}-*.tmp*", SearchOption.TopDirectoryOnly))
                {
                    try { File.Delete(path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex); }
        }
        foreach (var (directoryName, prefix) in new[]
        {
            (RecoveryStorageNames.SafetyBackupDirectory, RecoveryStorageNames.PreRestoreFilePrefix),
            (RecoveryStorageNames.MigrationSafetyBackupDirectory, RecoveryStorageNames.PreMigrationFilePrefix),
        })
        {
            var directory = new DirectoryInfo(Path.Combine(parent, directoryName));
            try
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(directory.FullName); }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { continue; }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("A managed recovery directory is a link and could not be erased safely.");
                foreach (var file in directory.EnumerateFiles(prefix + "*", SearchOption.TopDirectoryOnly))
                {
                    try { file.Delete(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex); }
                }
                if (!directory.EnumerateFileSystemInfos().Any())
                    directory.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex); }
        }
        if (failures.Count != 0)
            throw new BackupException(BackupFailureReason.LocalCleanupFailed,
                "Active local data was erased, but some app-managed recovery copies remain. Retry local-data deletion to complete cleanup. External exports were retained.",
                new AggregateException(failures));
    }
}
