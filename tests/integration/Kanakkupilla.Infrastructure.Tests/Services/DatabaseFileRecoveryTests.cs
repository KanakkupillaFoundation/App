using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class DatabaseFileRecoveryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"kanakkupilla-recovery-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");
    private string OriginalPath => Path.Combine(_directory, "MigrationSafetyBackups", "Kanakkupilla-pre-migration-test.db");
    private static readonly byte[] Original = "opaque original database bytes"u8.ToArray();
    private static readonly byte[] Candidate = "opaque replacement database bytes"u8.ToArray();

    public DatabaseFileRecoveryTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(DatabasePath, Original);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void ColdInspection_AbsentMarkerDoesNotCreateManagedBackupDirectories()
    {
        Assert.Null(DatabaseFileRecovery.InspectColdExistingMarker(DatabasePath));

        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
        Assert.False(Directory.Exists(Path.Combine(_directory, "MigrationSafetyBackups")));
        Assert.False(Directory.Exists(Path.Combine(_directory, "SafetyBackups")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColdInspection_PreservesPendingOrCompletedMarkerAndAllOriginalBytes(bool completed)
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        if (completed) operation.CommitValidatedClosedDatabase();
        File.WriteAllBytes(DatabasePath, Candidate);
        var wal = "unchanged wal"u8.ToArray();
        var shm = "unchanged shm"u8.ToArray();
        File.WriteAllBytes(DatabasePath + "-wal", wal);
        File.WriteAllBytes(DatabasePath + "-shm", shm);
        var markerPath = DatabaseFileRecovery.GetMarkerPath(DatabasePath);
        var marker = File.ReadAllBytes(markerPath);

        var observation = Assert.IsType<DatabaseFileRecovery.ColdExistingRecoveryMarker>(
            DatabaseFileRecovery.InspectColdExistingMarker(DatabasePath));

        Assert.Equal(completed, observation.Completed);
        Assert.Equal(Path.GetRelativePath(_directory, OriginalPath), observation.RelativeOriginalPath);
        Assert.Equal(Original.LongLength, observation.OriginalLength);
        var copiedHash = observation.CopyOriginalSha256();
        copiedHash[0] ^= 0xff;
        Assert.Equal(SHA256.HashData(Original), observation.CopyOriginalSha256());
        Assert.Equal(Candidate, File.ReadAllBytes(DatabasePath));
        Assert.Equal(wal, File.ReadAllBytes(DatabasePath + "-wal"));
        Assert.Equal(shm, File.ReadAllBytes(DatabasePath + "-shm"));
        Assert.Equal(marker, File.ReadAllBytes(markerPath));
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
    }

    [Fact]
    public void ColdInspection_MissingRecordedBackupDirectoryRefusesWithoutRecreatingIt()
    {
        _ = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var markerPath = DatabaseFileRecovery.GetMarkerPath(DatabasePath);
        var marker = File.ReadAllBytes(markerPath);
        var originalDirectory = Path.GetDirectoryName(OriginalPath)!;
        Directory.Delete(originalDirectory, recursive: true);

        Assert.ThrowsAny<IOException>(() => DatabaseFileRecovery.InspectColdExistingMarker(DatabasePath));

        Assert.False(Directory.Exists(originalDirectory));
        Assert.Equal(marker, File.ReadAllBytes(markerPath));
        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void ColdInspection_ChangedRecordedOriginalRefusesWithoutRepairOrCleanup()
    {
        _ = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var changed = (byte[])Original.Clone();
        changed[0] ^= 0x20;
        File.WriteAllBytes(OriginalPath, changed);
        var markerPath = DatabaseFileRecovery.GetMarkerPath(DatabasePath);
        var marker = File.ReadAllBytes(markerPath);

        Assert.Throws<InvalidOperationException>(() => DatabaseFileRecovery.InspectColdExistingMarker(DatabasePath));

        Assert.Equal(changed, File.ReadAllBytes(OriginalPath));
        Assert.Equal(marker, File.ReadAllBytes(markerPath));
        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedBoundary_RestoresOriginalBeforeOpeningDatabase(bool afterPromotion)
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        if (afterPromotion)
        {
            var candidatePath = Path.Combine(_directory, "validated-candidate.db");
            File.WriteAllBytes(candidatePath, Candidate);
            operation.PromoteCandidate(candidatePath);
        }
        else
            File.WriteAllBytes(DatabasePath, "interrupted migration bytes"u8.ToArray());
        File.WriteAllBytes(DatabasePath + "-wal", "old wal"u8.ToArray());
        File.WriteAllBytes(DatabasePath + "-shm", "old shm"u8.ToArray());

        var resumed = Assert.IsType<DatabaseFileRecovery>(DatabaseFileRecovery.Resume(DatabasePath));

        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
        Assert.False(File.Exists(DatabasePath + "-wal"));
        Assert.False(File.Exists(DatabasePath + "-shm"));
        Assert.True(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
        resumed.Complete();
        Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Fact]
    public void DurableCompletedMarker_DoesNotUndoLaterAdmittedWrites()
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var candidatePath = Path.Combine(_directory, "validated-candidate.db");
        File.WriteAllBytes(candidatePath, Candidate);
        operation.PromoteCandidate(candidatePath);
        DatabaseFileRecovery.FlushActiveDatabase(DatabasePath);
        // Simulate termination after the genuine completed record is persisted, before optional marker cleanup.
        operation.CommitValidatedClosedDatabase();
        var laterWrites = "replacement plus later admitted entries"u8.ToArray();
        File.WriteAllBytes(DatabasePath, laterWrites);

        Assert.Null(DatabaseFileRecovery.Resume(DatabasePath));

        Assert.Equal(laterWrites, File.ReadAllBytes(DatabasePath));
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
        Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Fact]
    public void MissingCandidate_DoesNotOverwriteActiveDatabaseOrEraseOriginal()
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);

        Assert.Throws<FileNotFoundException>(() => operation.PromoteCandidate(Path.Combine(_directory, "missing.db")));

        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
        Assert.True(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedOriginal_FailsBeforeReplacingActiveBytes(bool sameLength)
    {
        _ = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        if (sameLength)
        {
            var changed = File.ReadAllBytes(OriginalPath);
            changed[0] ^= 0x20;
            File.WriteAllBytes(OriginalPath, changed);
        }
        else
            File.AppendAllText(OriginalPath, "changed");
        File.WriteAllBytes(DatabasePath, Candidate);

        Assert.Throws<InvalidOperationException>(() => DatabaseFileRecovery.Resume(DatabasePath));

        Assert.Equal(Candidate, File.ReadAllBytes(DatabasePath));
        Assert.True(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedOrOversizedMarker_RefusesBeforeChangingActiveData(bool oversized)
    {
        _ = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var marker = DatabaseFileRecovery.GetMarkerPath(DatabasePath);
        if (oversized)
            File.WriteAllBytes(marker, new byte[8193]);
        else
        {
            var malformed = File.ReadAllBytes(marker);
            malformed[0] ^= 0x20;
            File.WriteAllBytes(marker, malformed);
        }
        File.WriteAllBytes(DatabasePath, Candidate);

        Assert.Throws<InvalidOperationException>(() => DatabaseFileRecovery.Resume(DatabasePath));

        Assert.Equal(Candidate, File.ReadAllBytes(DatabasePath));
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
    }

    [Fact]
    public void LinkedOriginal_IsNeverFollowedDuringRecovery()
    {
        _ = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var external = Path.Combine(_directory, "other-profile.db");
        File.Move(OriginalPath, external);
        File.CreateSymbolicLink(OriginalPath, external);
        File.WriteAllBytes(DatabasePath, Candidate);

        Assert.Throws<IOException>(() => DatabaseFileRecovery.Resume(DatabasePath));

        Assert.Equal(Candidate, File.ReadAllBytes(DatabasePath));
        Assert.Equal(Original, File.ReadAllBytes(external));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecoveryFifo_IsRefusedWithoutWaitingForAnotherProcess(bool atMarker)
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            return;
        _ = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var fifo = atMarker ? DatabaseFileRecovery.GetMarkerPath(DatabasePath) : OriginalPath;
        File.Delete(fifo);
        Assert.Equal(0, MakeFifo(fifo, 0x180)); // owner read/write

        Assert.Throws<IOException>(() => DatabaseFileRecovery.Resume(DatabasePath));

        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
        if (atMarker)
            Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
    }

    [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    private static extern int MakeFifo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);

    [Fact]
    public void OriginalOutsideManagedDirectory_IsRefusedBeforeSnapshotOrMarker()
    {
        Assert.Throws<InvalidOperationException>(() => DatabaseFileRecovery.Begin(DatabasePath, Path.Combine(_directory, "outside.db")));

        Assert.Equal(Original, File.ReadAllBytes(DatabasePath));
        Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Fact]
    public void MissingKeyGuard_RecognizesRecoveryMaterialWithoutActiveDatabase()
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        operation.Complete();
        File.Delete(DatabasePath);

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(() => DatabaseFileRecovery.RequireNoProtectedRecoveryData(DatabasePath));

        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("-wal", false)]
    [InlineData("-shm", false)]
    [InlineData("", true)]
    public void MissingKeyGuard_RecognizesDeviceEncryptedImportStageAndOrphanedSidecars(string suffix, bool empty)
    {
        File.Delete(DatabasePath);
        var path = Path.Combine(_directory, $".kanakkupilla.db.import-staged-{Guid.NewGuid():N}.tmp{suffix}");
        var original = empty ? Array.Empty<byte>() : Candidate;
        File.WriteAllBytes(path, original);
        var storage = new MissingKeyStorage();

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(() => EncryptionKeyProvider.GetOrCreate(
            storage, DatabasePath, new ProtectedDatabaseKeyCreationGuard()));

        Assert.Equal(0, storage.Writes);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void MissingKeyGuard_RefusesLinkedImportStageWithoutReadingItsTarget()
    {
        File.Delete(DatabasePath);
        var target = Path.Combine(_directory, "other-profile.db");
        File.WriteAllBytes(target, Original);
        var stage = Path.Combine(_directory, $".kanakkupilla.db.import-staged-{Guid.NewGuid():N}.tmp");
        File.CreateSymbolicLink(stage, target);
        var storage = new MissingKeyStorage();

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(() => EncryptionKeyProvider.GetOrCreate(
            storage, DatabasePath, new ProtectedDatabaseKeyCreationGuard()));

        Assert.Equal(0, storage.Writes);
        Assert.NotNull(new FileInfo(stage).LinkTarget);
        Assert.Equal(Original, File.ReadAllBytes(target));
    }

    private sealed class MissingKeyStorage : ISecureStorageService
    {
        public int Writes { get; private set; }
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public Task SetAsync(string key, string value) { Writes++; return Task.CompletedTask; }
        public Task<bool> RemoveAsync(string key) => Task.FromResult(false);
    }

    [Fact]
    public void Retention_MissingPendingMarkerDoesNotAuthorizePruning()
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var directory = Path.GetDirectoryName(OriginalPath)!;
        for (var i = 0; i < 5; i++)
            File.WriteAllBytes(Path.Combine(directory, $"Kanakkupilla-pre-migration-old-{i}.db"), Original);
        File.Delete(DatabaseFileRecovery.GetMarkerPath(DatabasePath));

        operation.PruneCompletedOriginals(3);

        Assert.Equal(6, Directory.EnumerateFiles(directory, "*.db").Count());
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
    }

    [Fact]
    public void Retention_PreservesPendingOriginalThenKeepsThreeCompletedSnapshots()
    {
        var operation = DatabaseFileRecovery.Begin(DatabasePath, OriginalPath);
        var directory = Path.GetDirectoryName(OriginalPath)!;
        for (var i = 0; i < 5; i++)
            File.WriteAllBytes(Path.Combine(directory, $"Kanakkupilla-pre-migration-old-{i}.db"), Original);

        operation.PruneCompletedOriginals(3);
        Assert.Equal(6, Directory.EnumerateFiles(directory, "*.db").Count());
        operation.Complete();
        operation.PruneCompletedOriginals(3);

        Assert.Equal(3, Directory.EnumerateFiles(directory, "*.db").Count());
        Assert.Equal(Original, File.ReadAllBytes(OriginalPath));
    }
}
