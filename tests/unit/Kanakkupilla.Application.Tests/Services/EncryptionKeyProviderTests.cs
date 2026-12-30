using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class EncryptionKeyProviderTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), $"kanakkupilla-key-creation-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");

    public EncryptionKeyProviderTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Existing_key_is_returned_without_replacement()
    {
        var storage = new RecordingSecureStorage("existing-key");
        File.WriteAllBytes(DatabasePath, [1]);
        var guard = new RecordingRecoveryGuard(new InvalidOperationException("must not check key creation"));

        var result = EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, guard);

        Assert.Equal("existing-key", result);
        Assert.Null(storage.LastWrittenValue);
        Assert.Equal(0, guard.Calls);
    }

    [Fact]
    public void A_present_empty_key_is_not_overwritten_as_a_first_launch()
    {
        var storage = new RecordingSecureStorage(string.Empty);
        var guard = new RecordingRecoveryGuard(new InvalidOperationException("must not check key creation"));

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, guard));

        Assert.Null(storage.LastWrittenValue);
        Assert.Equal(0, guard.Calls);
        Assert.Equal(1, storage.Reads);
    }

    [Fact]
    public void Missing_key_is_created_as_256_random_bits_and_persisted()
    {
        var storage = new RecordingSecureStorage(null);

        var guard = new RecordingRecoveryGuard();
        var result = EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, guard);

        Assert.Equal(result, storage.LastWrittenValue);
        Assert.Equal(2, storage.Reads);
        Assert.Equal(1, storage.Sets);
        Assert.Equal(32, Convert.FromBase64String(result).Length);
        Assert.Equal(DatabasePath, guard.LastDatabasePath);
        Assert.Equal(1, guard.Calls);
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Secure_storage_read_failure_is_not_treated_as_first_launch()
    {
        var expected = new InvalidOperationException("protected data unavailable");
        var storage = new RecordingSecureStorage(null) { ReadException = expected };

        var actual = Assert.Throws<InvalidOperationException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, new RecordingRecoveryGuard()));

        Assert.Same(expected, actual);
        Assert.Null(storage.LastWrittenValue);
    }

    [Fact]
    public void Secure_storage_write_failure_is_propagated()
    {
        var expected = new InvalidOperationException("write failed");
        var storage = new RecordingSecureStorage(null) { WriteException = expected };

        var actual = Assert.Throws<InvalidOperationException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, new RecordingRecoveryGuard()));

        Assert.Same(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-wal")]
    [InlineData("-shm")]
    public void Missing_key_does_not_replace_nonempty_database_or_recovery_sidecar(string suffix)
    {
        var storage = new RecordingSecureStorage(null);
        File.WriteAllBytes(DatabasePath + suffix, [1, 2, 3]);

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, new RecordingRecoveryGuard()));

        Assert.Null(storage.LastWrittenValue);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(DatabasePath + suffix));
    }

    [Fact]
    public void Missing_key_does_not_replace_pending_protected_recovery_data()
    {
        var storage = new RecordingSecureStorage(null);
        var expected = new DatabaseKeyRecoveryRequiredException("pending protected recovery");
        var guard = new RecordingRecoveryGuard(expected);

        var actual = Assert.Throws<DatabaseKeyRecoveryRequiredException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, guard));

        Assert.Same(expected, actual);
        Assert.Equal(DatabasePath, guard.LastDatabasePath);
        Assert.Null(storage.LastWrittenValue);
    }

    [Fact]
    public void Recovery_guard_failure_is_not_treated_as_an_empty_profile()
    {
        var storage = new RecordingSecureStorage(null);
        var expected = new IOException("recovery state unavailable");

        var actual = Assert.Throws<IOException>(() => EncryptionKeyProvider.GetOrCreate(
            storage, DatabasePath, new RecordingRecoveryGuard(expected)));

        Assert.Same(expected, actual);
        Assert.Null(storage.LastWrittenValue);
    }

    [Fact]
    public void Missing_key_requires_the_explicit_absolute_database_path()
    {
        var storage = new RecordingSecureStorage(null);

        Assert.Throws<ArgumentException>(() => EncryptionKeyProvider.GetOrCreate(
            storage, "kanakkupilla.db", new RecordingRecoveryGuard()));

        Assert.Equal(0, storage.Reads);
        Assert.Null(storage.LastWrittenValue);
    }

    [Fact]
    public void Missing_key_refuses_a_directory_in_place_of_the_database()
    {
        var storage = new RecordingSecureStorage(null);
        Directory.CreateDirectory(DatabasePath);

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, new RecordingRecoveryGuard()));

        Assert.Null(storage.LastWrittenValue);
    }

    [Fact]
    public void Missing_key_refuses_a_missing_parent_directory_before_key_creation()
    {
        var storage = new RecordingSecureStorage(null);
        var guard = new RecordingRecoveryGuard(new InvalidOperationException("must not check key creation"));
        var missingParent = Path.Combine(_directory, "missing-parent");
        var databasePath = Path.Combine(missingParent, "kanakkupilla.db");
        var originalEntries = Directory.GetFileSystemEntries(_directory);

        Assert.Throws<DirectoryNotFoundException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, databasePath, guard));

        Assert.Equal(1, storage.Reads);
        Assert.Equal(0, storage.Sets);
        Assert.Equal(0, guard.Calls);
        Assert.Null(storage.LastWrittenValue);
        Assert.False(Directory.Exists(missingParent));
        Assert.Equal(originalEntries, Directory.GetFileSystemEntries(_directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_key_refuses_a_regular_file_ancestor_before_key_creation(bool deeper)
    {
        var storage = new RecordingSecureStorage(null);
        var guard = new RecordingRecoveryGuard(new InvalidOperationException("must not check key creation"));
        var blocker = Path.Combine(_directory, "blocked-parent");
        byte[] sentinel = [0x13, 0x57, 0x9B, 0xDF];
        File.WriteAllBytes(blocker, sentinel);
        var databasePath = deeper
            ? Path.Combine(blocker, "deeper", "kanakkupilla.db")
            : Path.Combine(blocker, "kanakkupilla.db");
        var originalEntries = Directory.GetFileSystemEntries(_directory);

        Assert.ThrowsAny<IOException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, databasePath, guard));

        Assert.Equal(1, storage.Reads);
        Assert.Equal(0, storage.Sets);
        Assert.Equal(0, guard.Calls);
        Assert.Null(storage.LastWrittenValue);
        Assert.Equal(sentinel, File.ReadAllBytes(blocker));
        Assert.False(Directory.Exists(blocker));
        Assert.Equal(originalEntries, Directory.GetFileSystemEntries(_directory));
    }

    [Fact]
    public void New_key_must_be_read_back_before_database_startup_can_continue()
    {
        var storage = new RecordingSecureStorage(null) { DropWrites = true };

        Assert.Throws<InvalidOperationException>(
            () => EncryptionKeyProvider.GetOrCreate(storage, DatabasePath, new RecordingRecoveryGuard()));

        Assert.NotNull(storage.LastWrittenValue);
        Assert.False(File.Exists(DatabasePath));
    }

    private sealed class RecordingRecoveryGuard(Exception? failure = null) : IDatabaseKeyCreationGuard
    {
        public int Calls { get; private set; }
        public string? LastDatabasePath { get; private set; }

        public void RequireNoProtectedRecoveryData(string databasePath)
        {
            Calls++;
            LastDatabasePath = databasePath;
            if (failure is not null)
                throw failure;
        }
    }

    private sealed class RecordingSecureStorage(string? value) : ISecureStorageService
    {
        private string? _value = value;
        public Exception? ReadException { get; init; }
        public Exception? WriteException { get; init; }
        public bool DropWrites { get; init; }
        public int Reads { get; private set; }
        public int Sets { get; private set; }
        public string? LastWrittenValue { get; private set; }

        public Task<string?> GetAsync(string key)
        {
            Reads++;
            return ReadException is null
                ? Task.FromResult(_value)
                : Task.FromException<string?>(ReadException);
        }

        public Task SetAsync(string key, string newValue)
        {
            Sets++;
            if (WriteException is not null)
                return Task.FromException(WriteException);

            LastWrittenValue = newValue;
            if (!DropWrites)
                _value = newValue;
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key)
            => Task.FromResult(false);
    }
}
