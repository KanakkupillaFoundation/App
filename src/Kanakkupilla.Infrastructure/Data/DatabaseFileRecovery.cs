using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Services;
using Microsoft.Win32.SafeHandles;

namespace Kanakkupilla.Infrastructure.Data;

/// <summary>
/// A write-ahead recovery boundary for one exclusively leased database profile.
/// Callers settle SQLite connections before promotion and before completing the boundary.
/// </summary>
internal sealed class DatabaseFileRecovery
{
    private static readonly byte[] Magic = "KNKPRCV1"u8.ToArray();
    private const int MaximumMarkerBytes = 8192;
    private const int MaximumRelativePathBytes = 4096;
    private readonly string _databasePath;
    private readonly RecoveryRecord _original;
    private bool _completedDurably;

    private DatabaseFileRecovery(string databasePath, RecoveryRecord original)
    {
        _databasePath = databasePath;
        _original = original;
    }

    internal static string GetMarkerPath(string databasePath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!,
            $".{Path.GetFileName(databasePath)}{RecoveryStorageNames.PendingRecoveryMarkerSuffix}");

    internal static bool HasPendingBoundary(string databasePath)
        => ExistsWithoutFollowingLink(GetMarkerPath(databasePath));

    internal static void RequireNoUncommittedBoundary(string databasePath)
    {
        if (HasPendingBoundary(databasePath) && !ReadMarker(Path.GetFullPath(databasePath)).Completed)
            throw new InvalidOperationException("Interrupted recovery must finish before local data can be erased.");
    }

    internal static void CleanupUnreferencedStages(string databasePath)
    {
        if (HasPendingBoundary(databasePath) && !ReadMarker(Path.GetFullPath(databasePath)).Completed)
            return;
        var parent = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        RequireOrdinary(parent, directory: true);
        var fileName = Path.GetFileName(databasePath);
        foreach (var pattern in new[] { $".{fileName}{RecoveryStorageNames.PendingRecoveryMarkerSuffix}-*.tmp", $".{fileName}{RecoveryStorageNames.RecoveryStagePrefix}*.tmp" })
            foreach (var stage in Directory.EnumerateFiles(parent, pattern, SearchOption.TopDirectoryOnly))
                DeleteOrdinaryIfPresent(stage);
        SyncDirectory(parent);
    }

    internal static void RequireNoProtectedRecoveryData(string databasePath)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        if (!ExistsWithoutFollowingLink(parent))
            return;
        RequireOrdinary(parent, directory: true);
        var fileName = Path.GetFileName(databasePath);
        if (HasPendingBoundary(databasePath)
            || Directory.EnumerateFileSystemEntries(parent, $".{fileName}{RecoveryStorageNames.PendingRecoveryMarkerSuffix}-*.tmp").Any()
            || Directory.EnumerateFileSystemEntries(parent, $".{fileName}{RecoveryStorageNames.RecoveryStagePrefix}*.tmp").Any()
            || new[] { "", "-wal", "-shm" }.Any(suffix =>
                Directory.EnumerateFileSystemEntries(parent, $".{fileName}.import-staged-*.tmp{suffix}").Any()))
            throw new DatabaseKeyRecoveryRequiredException("Protected database recovery material requires the existing encryption key.");

        foreach (var (name, pattern) in new[]
        {
            (RecoveryStorageNames.MigrationSafetyBackupDirectory, RecoveryStorageNames.PreMigrationFilePrefix + "*"),
            (RecoveryStorageNames.SafetyBackupDirectory, RecoveryStorageNames.PreRestoreFilePrefix + "*"),
        })
        {
            var directory = Path.Combine(parent, name);
            if (!ExistsWithoutFollowingLink(directory))
                continue;
            RequireOrdinary(directory, directory: true);
            if (Directory.EnumerateFileSystemEntries(directory, pattern).Any())
                throw new DatabaseKeyRecoveryRequiredException("Protected encrypted recovery originals require the existing encryption key.");
        }
    }

    /// <summary>
    /// Inspects the existing marker and its recorded original without recovery, repair, directory creation,
    /// or cleanup. The original native entry/instance and all-writer admission must already be held.
    /// A null marker observation is not proof that the configured profile has no prior data or stages.
    /// </summary>
    internal static ColdExistingRecoveryMarker? InspectColdExistingMarker(string databasePath)
    {
        databasePath = Path.GetFullPath(databasePath);
        if (!HasPendingBoundary(databasePath))
            return null;
        var record = ReadMarker(databasePath, createOriginalDirectory: false);
        var originalPath = Path.Combine(Path.GetDirectoryName(databasePath)!, record.RelativePath);
        using var original = OpenOrdinaryFile(originalPath, FileAccess.Read);
        if (original.Length != record.Length
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(original), record.Sha256))
            throw new InvalidOperationException("The encrypted recovery original changed; local files were retained.");
        return new ColdExistingRecoveryMarker(record.RelativePath, record.Length, record.Sha256, record.Completed);
    }

    internal sealed class ColdExistingRecoveryMarker
    {
        private readonly byte[] _originalSha256;
        internal string RelativeOriginalPath { get; }
        internal long OriginalLength { get; }
        internal bool Completed { get; }

        internal ColdExistingRecoveryMarker(string relativeOriginalPath, long originalLength, byte[] originalSha256, bool completed)
        {
            RelativeOriginalPath = relativeOriginalPath;
            OriginalLength = originalLength;
            _originalSha256 = (byte[])originalSha256.Clone();
            Completed = completed;
        }

        internal byte[] CopyOriginalSha256() => (byte[])_originalSha256.Clone();
        public override string ToString() => $"ColdExistingRecoveryMarker {{ Completed = {Completed} }}";
    }

    internal static DatabaseFileRecovery Begin(string databasePath, string safetyPath)
    {
        databasePath = Path.GetFullPath(databasePath);
        if (HasPendingBoundary(databasePath))
            throw new InvalidOperationException("An interrupted database recovery must finish before another update.");
        var relative = ValidateOriginalPath(databasePath, safetyPath);
        var snapshotStage = safetyPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            CopyFlushed(databasePath, snapshotStage);
            MoveFlushed(snapshotStage, safetyPath, overwrite: false);
        }
        finally
        {
            TryDeleteOwnedStage(snapshotStage);
        }
        using var original = OpenOrdinaryFile(safetyPath, FileAccess.Read);
        if (original.Length == 0)
            throw new InvalidOperationException("A recovery original must contain the existing database.");
        var record = new RecoveryRecord(relative, original.Length, SHA256.HashData(original), Completed: false);
        var boundary = new DatabaseFileRecovery(databasePath, record);
        boundary.WriteMarker(record, overwrite: false);
        return boundary;
    }

    /// <summary>Restores a pending original before the first SQLite open; the caller validates and completes it.</summary>
    internal static DatabaseFileRecovery? Resume(string databasePath)
    {
        databasePath = Path.GetFullPath(databasePath);
        if (!HasPendingBoundary(databasePath))
            return null;
        var record = ReadMarker(databasePath);
        var boundary = new DatabaseFileRecovery(databasePath, record);
        if (record.Completed)
        {
            RequireOrdinary(databasePath, directory: false);
            boundary.TryRemoveCompletedMarker();
            boundary.TryCleanupStages();
            return null;
        }
        boundary.RestoreOriginal();
        return boundary;
    }

    internal void PromoteCandidate(string candidatePath)
    {
        RequireMatchingMarker();
        PromoteClosedDatabase(candidatePath);
    }

    internal void RestoreOriginal()
    {
        RequireMatchingMarker();
        var originalPath = Path.Combine(Path.GetDirectoryName(_databasePath)!, _original.RelativePath);
        using (var original = OpenOrdinaryFile(originalPath, FileAccess.Read))
        {
            if (original.Length != _original.Length
                || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(original), _original.Sha256))
                throw new InvalidOperationException("The encrypted recovery original changed; the active database was retained.");
        }
        // Also covers a failed completion barrier: re-establish pending intent before changing the main file.
        _completedDurably = false;
        WriteMarker(_original with { Completed = false }, overwrite: true);
        PromoteClosedDatabase(originalPath, _original);
    }

    internal void Complete()
    {
        CommitValidatedClosedDatabase();
        TryRemoveCompletedMarker();
        TryCleanupStages();
    }

    internal void CommitValidatedClosedDatabase()
    {
        RequireMatchingMarker();
        // The whole record is replaced atomically. A resurrected completed marker cannot roll back admitted writes.
        WriteMarker(_original with { Completed = true }, overwrite: true);
        _completedDurably = true;
    }

    internal void PruneCompletedOriginals(int retainedCount)
    {
        if (retainedCount < 1)
            throw new ArgumentOutOfRangeException(nameof(retainedCount));
        if (!_completedDurably)
            return;
        try
        {
            // Any unresolved/invalid boundary conservatively suppresses retention cleanup.
            if (HasPendingBoundary(_databasePath) && !ReadMarker(_databasePath).Completed)
                return;
            var current = Path.Combine(Path.GetDirectoryName(_databasePath)!, _original.RelativePath);
            var directory = Path.GetDirectoryName(current)!;
            RequireOrdinary(directory, directory: true);
            var prefix = Path.GetFileName(directory) == RecoveryStorageNames.MigrationSafetyBackupDirectory
                ? RecoveryStorageNames.PreMigrationFilePrefix + "*.db" : RecoveryStorageNames.PreRestoreFilePrefix + "*.db";
            var otherOriginals = new DirectoryInfo(directory).EnumerateFiles(prefix)
                .Where(file => file.FullName != current)
                .OrderByDescending(file => file.CreationTimeUtc).ToArray();
            foreach (var old in otherOriginals.Skip(retainedCount - 1))
            {
                try { DeleteOrdinaryIfPresent(old.FullName); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            SyncDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A completed update remains committed when optional retention cleanup fails.
        }
    }

    private void TryRemoveCompletedMarker()
    {
        try
        {
            File.Delete(GetMarkerPath(_databasePath));
            SyncDirectory(Path.GetDirectoryName(_databasePath)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Completion is already durable. A retained completed marker is harmless on the next startup.
        }
    }

    private void TryCleanupStages()
    {
        try { CleanupUnreferencedStages(_databasePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only unreferenced stages are eligible. Failure is retried after a later validated startup.
        }
    }

    internal static void FlushActiveDatabase(string databasePath)
    {
        using var active = OpenOrdinaryFile(databasePath, FileAccess.ReadWrite);
        FlushFile(active);
        SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
    }

    private void PromoteClosedDatabase(string sourcePath, RecoveryRecord? expected = null)
    {
        var parent = Path.GetDirectoryName(_databasePath)!;
        var stage = Path.Combine(parent, $".{Path.GetFileName(_databasePath)}{RecoveryStorageNames.RecoveryStagePrefix}{Guid.NewGuid():N}.tmp");
        try
        {
            CopyFlushed(sourcePath, stage);
            if (expected is not null)
            {
                using var copied = OpenOrdinaryFile(stage, FileAccess.Read);
                if (copied.Length != expected.Length
                    || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(copied), expected.Sha256))
                    throw new InvalidOperationException("The staged recovery original changed; no replacement was attempted.");
            }
            // SQLite is closed and the profile lease is held. Pending intent survives interruption between these steps.
            DeleteOrdinaryIfPresent(_databasePath + "-wal");
            DeleteOrdinaryIfPresent(_databasePath + "-shm");
            if (ExistsWithoutFollowingLink(_databasePath))
                RequireOrdinary(_databasePath, directory: false);
            MoveFlushed(stage, _databasePath, overwrite: true);
        }
        finally
        {
            TryDeleteOwnedStage(stage);
        }
    }

    private void RequireMatchingMarker()
    {
        var record = ReadMarker(_databasePath);
        if (record.RelativePath != _original.RelativePath || record.Length != _original.Length
            || !CryptographicOperations.FixedTimeEquals(record.Sha256, _original.Sha256))
            throw new InvalidOperationException("The database recovery boundary changed; no replacement was attempted.");
    }

    private void WriteMarker(RecoveryRecord record, bool overwrite)
    {
        var marker = GetMarkerPath(_databasePath);
        var stage = Path.Combine(Path.GetDirectoryName(marker)!,
            $".{Path.GetFileName(_databasePath)}{RecoveryStorageNames.PendingRecoveryMarkerSuffix}-{Guid.NewGuid():N}.tmp");
        var relative = Encoding.UTF8.GetBytes(record.RelativePath);
        if (relative.Length == 0 || relative.Length > MaximumRelativePathBytes)
            throw new InvalidOperationException("The database recovery path is invalid.");
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
                writer.Write(Magic);
                writer.Write(record.Completed);
                writer.Write(relative.Length);
                writer.Write(relative);
                writer.Write(record.Length);
                writer.Write(record.Sha256);
                writer.Flush();
                FlushFile(output);
            }
            if (ExistsWithoutFollowingLink(marker))
                RequireOrdinary(marker, directory: false);
            MoveFlushed(stage, marker, overwrite);
        }
        finally
        {
            TryDeleteOwnedStage(stage);
        }
    }

    private static RecoveryRecord ReadMarker(string databasePath, bool createOriginalDirectory = true)
    {
        using var input = OpenOrdinaryFile(GetMarkerPath(databasePath), FileAccess.Read);
        if (input.Length < Magic.Length + 1 + sizeof(int) + sizeof(long) + 32 || input.Length > MaximumMarkerBytes)
            throw new InvalidOperationException("The database recovery marker is invalid; local files were retained.");
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(Magic.Length).SequenceEqual(Magic))
            throw new InvalidOperationException("The database recovery marker version is unsupported.");
        var completedByte = reader.ReadByte();
        if (completedByte > 1)
            throw new InvalidOperationException("The database recovery marker state is invalid.");
        var length = reader.ReadInt32();
        if (length <= 0 || length > MaximumRelativePathBytes || input.Length - input.Position != length + sizeof(long) + 32)
            throw new InvalidOperationException("The database recovery marker length is invalid.");
        var relative = new UTF8Encoding(false, true).GetString(reader.ReadBytes(length));
        var originalPath = Path.Combine(Path.GetDirectoryName(databasePath)!, relative);
        if (ValidateOriginalPath(databasePath, originalPath, createOriginalDirectory) != relative)
            throw new InvalidOperationException("The database recovery marker path is invalid.");
        var originalLength = reader.ReadInt64();
        if (originalLength <= 0)
            throw new InvalidOperationException("The database recovery original length is invalid.");
        var hash = reader.ReadBytes(32);
        if (hash.Length != 32 || input.Position != input.Length)
            throw new InvalidOperationException("The database recovery marker hash is incomplete.");
        return new RecoveryRecord(relative, originalLength, hash, completedByte == 1);
    }

    private static string ValidateOriginalPath(string databasePath, string safetyPath, bool createOriginalDirectory = true)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        RequireOrdinary(parent, directory: true);
        var full = Path.GetFullPath(safetyPath);
        var relative = Path.GetRelativePath(parent, full);
        var directoryName = Path.GetDirectoryName(relative);
        var fileName = Path.GetFileName(relative);
        var allowed = directoryName == RecoveryStorageNames.MigrationSafetyBackupDirectory && fileName.StartsWith(RecoveryStorageNames.PreMigrationFilePrefix, StringComparison.Ordinal)
            || directoryName == RecoveryStorageNames.SafetyBackupDirectory && fileName.StartsWith(RecoveryStorageNames.PreRestoreFilePrefix, StringComparison.Ordinal);
        if (!allowed || !fileName.EndsWith(".db", StringComparison.Ordinal) || Path.IsPathFullyQualified(relative))
            throw new InvalidOperationException("The recovery original must be in this profile's managed backup directory.");
        if (createOriginalDirectory)
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        RequireOrdinary(Path.GetDirectoryName(full)!, directory: true);
        return relative;
    }

    private static void CopyFlushed(string sourcePath, string destinationPath)
    {
        using var source = OpenOrdinaryFile(sourcePath, FileAccess.Read);
        using var destination = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        source.CopyTo(destination);
        FlushFile(destination);
        SyncDirectory(Path.GetDirectoryName(destinationPath)!);
    }

    private static FileStream OpenOrdinaryFile(string path, FileAccess access)
    {
        RequireOrdinary(path, directory: false);
        SafeFileHandle handle;
        if (OperatingSystem.IsWindows())
        {
            handle = Native.CreateFile(path, access == FileAccess.Read ? 0x80000000u : 0xC0000000u,
                1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero); // OPEN_REPARSE_POINT: never follow a substituted link.
            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw NativeFailure("Open database recovery file");
            }
            if (!Native.GetFileInformation(handle, 9, out var info, 8) || (info.Attributes & 0x410) != 0)
            {
                handle.Dispose();
                throw new IOException("The database recovery file is not an ordinary file.");
            }
        }
        else
        {
            var flags = UnixOpenFlags(directory: false) | (access == FileAccess.Read ? 0 : 2);
            var fd = OperatingSystem.IsIOS()
                ? Native.InternalOpen(path, flags)
                : Native.Open(path, flags);
            if (fd < 0)
                throw NativeFailure("Open database recovery file without following links");
            handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
            try { RequireUnixFileType(fd, directory: false); }
            catch { handle.Dispose(); throw; }
        }
        try { return new FileStream(handle, access); }
        catch { handle.Dispose(); throw; }
    }

    private static bool IsApple => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst();

    private static int UnixOpenFlags(bool directory)
    {
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64)
            || (!IsApple && !OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
            || (OperatingSystem.IsMacCatalyst() && RuntimeInformation.ProcessArchitecture == Architecture.X64))
            throw new PlatformNotSupportedException("Database recovery requires a supported native file-status ABI.");
        // NONBLOCK prevents a substituted FIFO from waiting for a peer before its opened inode is checked.
        var flags = IsApple ? 0x100 | 0x4 : 0x20000 | 0x800; // NOFOLLOW | NONBLOCK
        return flags | (directory ? (IsApple ? 0x100000 : 0x10000) : 0); // DIRECTORY
    }

    private static void RequireUnixFileType(int fd, bool directory)
    {
        uint mode;
        int result;
        if (IsApple)
        {
            Native.DarwinFileStatus status;
            result = OperatingSystem.IsIOS() ? Native.InternalFileStatus(fd, out status)
                : OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64
                    ? Native.DarwinInode64FileStatus(fd, out status)
                    : Native.DarwinFileStatusRead(fd, out status);
            mode = status.Mode;
        }
        else if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            result = Native.LinuxX64FileStatusRead(fd, out var status);
            mode = status.Mode;
        }
        else
        {
            result = Native.LinuxArm64FileStatusRead(fd, out var status);
            mode = status.Mode;
        }
        if (result != 0)
            throw NativeFailure("Inspect opened database recovery inode");
        if ((mode & 0xF000) != (directory ? 0x4000u : 0x8000u)) // S_IFMT, S_IFDIR, S_IFREG
            throw new IOException("The opened database recovery inode has an unexpected file type.");
    }

    private static void FlushFile(FileStream stream)
    {
        stream.Flush(flushToDisk: true);
        if (IsApple)
        {
            var fd = stream.SafeFileHandle.DangerousGetHandle().ToInt32();
            var result = OperatingSystem.IsIOS() ? Native.InternalFullSync(fd, 51) : Native.FullSync(fd, 51);
            if (result != 0)
                throw NativeFailure("Flush database recovery file to permanent storage");
        }
    }

    private static void MoveFlushed(string source, string destination, bool overwrite)
    {
        if (Path.GetDirectoryName(source) != Path.GetDirectoryName(destination))
            throw new InvalidOperationException("A recovery promotion must remain in the same directory.");
        if (OperatingSystem.IsWindows())
        {
            if (!Native.MoveFile(source, destination, 8u | (overwrite ? 1u : 0u)))
                throw NativeFailure("Atomically promote database recovery file");
        }
        else
            File.Move(source, destination, overwrite);
        SyncDirectory(Path.GetDirectoryName(destination)!);
        if (IsApple)
        {
            // The directory fsync submits the rename; this later drive barrier orders that namespace change
            // before a completed marker can admit new writes. A pre-rename file barrier is insufficient.
            using var promoted = OpenOrdinaryFile(destination, FileAccess.ReadWrite);
            FlushFile(promoted);
        }
    }

    private static void SyncDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
            return; // Windows promotions use MOVEFILE_WRITE_THROUGH; no unsupported directory FlushFileBuffers claim.
        RequireOrdinary(path, directory: true);
        var flags = UnixOpenFlags(directory: true);
        var fd = OperatingSystem.IsIOS() ? Native.InternalOpen(path, flags) : Native.Open(path, flags);
        if (fd < 0)
            throw NativeFailure("Open recovery directory");
        Exception? failure = null;
        try
        {
            RequireUnixFileType(fd, directory: true);
            if ((OperatingSystem.IsIOS() ? Native.InternalSync(fd) : Native.Sync(fd)) != 0)
                throw NativeFailure("Flush recovery directory");
        }
        catch (Exception ex) { failure = ex; throw; }
        finally
        {
            if ((OperatingSystem.IsIOS() ? Native.InternalClose(fd) : Native.Close(fd)) != 0)
            {
                var closeFailure = NativeFailure("Close recovery directory");
                if (failure is null) throw closeFailure;
                failure.Data["RecoveryDirectoryCloseFailure"] = closeFailure;
            }
        }
    }

    private static IOException NativeFailure(string operation)
        => new(operation + " failed.", new Win32Exception(Marshal.GetLastPInvokeError()));

    private static bool ExistsWithoutFollowingLink(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    private static void RequireOrdinary(string path, bool directory)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0
            || ((attributes & FileAttributes.Directory) != 0) != directory)
            throw new IOException("A database recovery path is linked or has an unexpected file type.");
    }

    private static void DeleteOrdinaryIfPresent(string path)
    {
        if (!ExistsWithoutFollowingLink(path)) return;
        RequireOrdinary(path, directory: false);
        File.Delete(path);
    }

    private static void TryDeleteOwnedStage(string path)
    {
        try { DeleteOrdinaryIfPresent(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The recovery original and marker remain authoritative; a failed stage cleanup never masks their failure.
        }
    }

    private sealed record RecoveryRecord(string RelativePath, long Length, byte[] Sha256, bool Completed);

    private static class Native
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        internal static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
        [DllImport("__Internal", EntryPoint = "open", SetLastError = true)]
        internal static extern int InternalOpen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
        // Full native buffer sizes; only the mode field is consumed. Darwin x64 selects the INODE64 ABI explicitly.
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        internal struct DarwinFileStatus { [FieldOffset(4)] internal ushort Mode; }
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        internal struct LinuxX64FileStatus { [FieldOffset(24)] internal uint Mode; }
        [StructLayout(LayoutKind.Explicit, Size = 128)]
        internal struct LinuxArm64FileStatus { [FieldOffset(16)] internal uint Mode; }
        [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
        internal static extern int DarwinFileStatusRead(int fd, out DarwinFileStatus status);
        [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
        internal static extern int DarwinInode64FileStatus(int fd, out DarwinFileStatus status);
        [DllImport("__Internal", EntryPoint = "fstat", SetLastError = true)]
        internal static extern int InternalFileStatus(int fd, out DarwinFileStatus status);
        [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
        internal static extern int LinuxX64FileStatusRead(int fd, out LinuxX64FileStatus status);
        [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
        internal static extern int LinuxArm64FileStatusRead(int fd, out LinuxArm64FileStatus status);
        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)] internal static extern int Sync(int fd);
        [DllImport("__Internal", EntryPoint = "fsync", SetLastError = true)] internal static extern int InternalSync(int fd);
        [DllImport("libc", EntryPoint = "close", SetLastError = true)] internal static extern int Close(int fd);
        [DllImport("__Internal", EntryPoint = "close", SetLastError = true)] internal static extern int InternalClose(int fd);
        [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)] internal static extern int FullSync(int fd, int command);
        [DllImport("__Internal", EntryPoint = "fcntl", SetLastError = true)] internal static extern int InternalFullSync(int fd, int command);
        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool MoveFile(string source, string destination, uint flags);
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetFileInformation(SafeFileHandle file, int kind, out AttributeTagInfo info, uint size);
        [StructLayout(LayoutKind.Sequential)] internal struct AttributeTagInfo { internal uint Attributes; internal uint ReparseTag; }
    }
}
