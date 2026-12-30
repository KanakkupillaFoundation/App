using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class LegacySecureStorageMigrationTests
{
    [Fact]
    public async Task A_late_conflict_refuses_every_write_and_preserves_existing_values()
    {
        var storage = new RecordingStorage(new() { ["database-key"] = "protected-current" });
        var legacy = new Dictionary<string, string>
        {
            ["missing-first"] = "legacy-setting",
            ["database-key"] = "stale-legacy",
        };

        await Assert.ThrowsAsync<InvalidDataException>(
            () => LegacySecureStorageMigration.MigrateAsync(storage, legacy));

        Assert.Empty(storage.WrittenKeys);
        Assert.Equal("protected-current", storage.Values["database-key"]);
        Assert.False(storage.Values.ContainsKey("missing-first"));
    }

    [Fact]
    public async Task Equal_protected_values_are_retained_and_only_absent_values_are_saved()
    {
        var storage = new RecordingStorage(new() { ["database-key"] = "retained" });
        var legacy = new Dictionary<string, string>
        {
            ["database-key"] = "retained",
            ["missing-setting"] = "migrated",
        };

        await LegacySecureStorageMigration.MigrateAsync(storage, legacy);

        Assert.Equal(["missing-setting"], storage.WrittenKeys);
        Assert.Equal("retained", storage.Values["database-key"]);
        Assert.Equal("migrated", storage.Values["missing-setting"]);
    }

    [Fact]
    public async Task Preflight_storage_failure_cannot_partially_migrate()
    {
        var expected = new InvalidOperationException("protected storage unavailable");
        var storage = new RecordingStorage(new()) { FailingReadKey = "second", Failure = expected };
        var legacy = new Dictionary<string, string> { ["first"] = "one", ["second"] = "two" };

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => LegacySecureStorageMigration.MigrateAsync(storage, legacy));

        Assert.Same(expected, actual);
        Assert.Empty(storage.WrittenKeys);
        Assert.Empty(storage.Values);
    }

    [Fact]
    public async Task Retry_after_a_partial_write_does_not_replace_or_repeat_saved_entries()
    {
        var expected = new InvalidOperationException("write unavailable");
        var storage = new RecordingStorage(new()) { FailingWriteKey = "second", Failure = expected };
        var legacy = new Dictionary<string, string> { ["first"] = "one", ["second"] = "two" };

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => LegacySecureStorageMigration.MigrateAsync(storage, legacy));
        Assert.Same(expected, actual);
        Assert.Equal(["first"], storage.WrittenKeys);

        storage.FailingWriteKey = null;
        await LegacySecureStorageMigration.MigrateAsync(storage, legacy);

        Assert.Equal(["first", "second"], storage.WrittenKeys);
        Assert.Equal("one", storage.Values["first"]);
        Assert.Equal("two", storage.Values["second"]);
    }

    [Fact]
    public async Task A_value_that_appears_after_preflight_is_not_overwritten()
    {
        var storage = new RecordingStorage(new()) { ValueAppearingOnRecheck = "new-protected" };
        var legacy = new Dictionary<string, string> { ["setting"] = "legacy-value" };

        await Assert.ThrowsAsync<InvalidDataException>(
            () => LegacySecureStorageMigration.MigrateAsync(storage, legacy));

        Assert.Empty(storage.WrittenKeys);
        Assert.Equal("new-protected", storage.Values["setting"]);
    }

    [Fact]
    public async Task An_unverified_write_cannot_finish_migration()
    {
        var storage = new RecordingStorage(new()) { DropWrites = true };

        await Assert.ThrowsAsync<InvalidDataException>(() => LegacySecureStorageMigration.MigrateAsync(
            storage, new Dictionary<string, string> { ["setting"] = "legacy-value" }));

        Assert.Equal(["setting"], storage.WrittenKeys);
        Assert.Empty(storage.Values);
    }

    [Fact]
    public void Duplicate_legacy_keys_are_rejected_instead_of_choosing_the_last_value()
    {
        Assert.Throws<InvalidDataException>(() => LegacySecureStorageMigration.ReadValues(
            "{\"database-key\":\"first\",\"database-key\":\"second\"}"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"setting\":null}")]
    [InlineData("{\"setting\":123}")]
    [InlineData("{\" \":\"value\"}")]
    public void Invalid_legacy_shape_is_refused_before_protected_storage(string document)
    {
        Assert.Throws<InvalidDataException>(() => LegacySecureStorageMigration.ReadValues(document));
    }

    [Fact]
    public async Task Invalid_supplied_entries_are_all_checked_before_storage_access()
    {
        var storage = new RecordingStorage(new());
        var legacy = new Dictionary<string, string> { ["first"] = "one", ["second"] = null! };

        await Assert.ThrowsAsync<InvalidDataException>(
            () => LegacySecureStorageMigration.MigrateAsync(storage, legacy));

        Assert.Equal(0, storage.ReadCount);
        Assert.Empty(storage.WrittenKeys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Initial_missing_legacy_file_never_queries_protected_storage(bool missingParent)
    {
        var directory = CreateLegacyDirectory();
        var path = Path.Combine(directory, missingParent ? "missing/legacy.json" : "legacy.json");
        var storage = new RecordingStorage(new());
        try
        {
            if (missingParent)
            {
                var presenceFailure = Assert.Throws<ProtectedStorageUnavailableException>(
                    () => LegacySecureStorageMigration.HasExistingValues(path));
                Assert.IsType<DirectoryNotFoundException>(presenceFailure.InnerException);
                Assert.Throws<DirectoryNotFoundException>(
                    () => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));
            }
            else
            {
                Assert.False(LegacySecureStorageMigration.HasExistingValues(path));
                LegacySecureStorageMigration.UpgradeExistingFile(storage, path);
            }

            Assert.Equal(0, storage.ReadCount);
            Assert.Empty(storage.WrittenKeys);
            Assert.Empty(storage.Values);
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_in_the_parent_chain_refuses_both_legacy_entries_without_storage_access(bool deeperSuffix)
    {
        var directory = CreateLegacyDirectory();
        var blockedParent = Path.Combine(directory, "blocked-parent");
        const string sentinel = "retained parent-file bytes";
        File.WriteAllText(blockedParent, sentinel);
        var path = deeperSuffix
            ? Path.Combine(blockedParent, "uncreated", "legacy.json")
            : Path.Combine(blockedParent, "legacy.json");
        var storage = new RecordingStorage(new());
        try
        {
            var presenceFailure = Assert.Throws<ProtectedStorageUnavailableException>(
                () => LegacySecureStorageMigration.HasExistingValues(path));
            Assert.IsAssignableFrom<IOException>(presenceFailure.InnerException);
            Assert.ThrowsAny<IOException>(
                () => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));

            Assert.Equal(0, storage.ReadCount);
            Assert.Empty(storage.WrittenKeys);
            Assert.Empty(storage.Values);
            Assert.Equal(sentinel, File.ReadAllText(blockedParent));
            Assert.Equal(new[] { blockedParent }, Directory.GetFileSystemEntries(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void A_directory_at_the_legacy_document_name_refuses_before_storage_access()
    {
        var directory = CreateLegacyDirectory();
        var path = Path.Combine(directory, "legacy.json");
        Directory.CreateDirectory(path);
        var retained = Path.Combine(path, "retained.txt");
        File.WriteAllText(retained, "retained directory data");
        var storage = new RecordingStorage(new());
        try
        {
            Assert.Throws<IOException>(() => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));

            Assert.Equal(0, storage.ReadCount);
            Assert.Empty(storage.WrittenKeys);
            Assert.Equal("retained directory data", File.ReadAllText(retained));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void A_verified_file_upgrade_preserves_equal_values_and_then_deletes_the_source()
    {
        var directory = CreateLegacyDirectory();
        var path = Path.Combine(directory, "legacy.json");
        const string original = "{ \"existing\": \"retained\", \"missing\": \"migrated\" }";
        File.WriteAllText(path, original);
        var storage = new RecordingStorage(new() { ["existing"] = "retained", ["unrelated"] = "untouched" })
        {
            AfterWrite = () => Assert.Equal(original, File.ReadAllText(path)),
        };
        try
        {
            LegacySecureStorageMigration.UpgradeExistingFile(storage, path);

            Assert.Equal(["missing"], storage.WrittenKeys);
            Assert.Equal("retained", storage.Values["existing"]);
            Assert.Equal("migrated", storage.Values["missing"]);
            Assert.Equal("untouched", storage.Values["unrelated"]);
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void An_unverified_file_upgrade_retains_the_complete_source_document()
    {
        var directory = CreateLegacyDirectory();
        var path = Path.Combine(directory, "legacy.json");
        const string original = "{ \"setting\": \"legacy-value\" }";
        File.WriteAllText(path, original);
        var storage = new RecordingStorage(new()) { DropWrites = true };
        try
        {
            Assert.Throws<InvalidDataException>(() => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));

            Assert.Equal(original, File.ReadAllText(path));
            Assert.Equal(["setting"], storage.WrittenKeys);
            Assert.Empty(storage.Values);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void A_file_upgrade_preserves_the_original_provider_failure_and_source()
    {
        var directory = CreateLegacyDirectory();
        var path = Path.Combine(directory, "legacy.json");
        const string original = "{ \"setting\": \"legacy-value\" }";
        File.WriteAllText(path, original);
        var expected = new InvalidOperationException("original protected read failure");
        var storage = new RecordingStorage(new()) { FailingReadKey = "setting", Failure = expected };
        try
        {
            var actual = Assert.Throws<InvalidOperationException>(
                () => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));

            Assert.Same(expected, actual);
            Assert.Equal(original, File.ReadAllText(path));
            Assert.Empty(storage.WrittenKeys);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Source_change_after_initial_read_cannot_become_fresh_absence(bool removeSource)
    {
        var directory = CreateLegacyDirectory();
        var path = Path.Combine(directory, "legacy.json");
        const string original = "{ \"setting\": \"legacy-value\" }";
        const string changed = "{ \"setting\": \"changed-source-value\" }";
        File.WriteAllText(path, original);
        var storage = new RecordingStorage(new())
        {
            AfterWrite = () =>
            {
                if (removeSource) File.Delete(path);
                else File.WriteAllText(path, changed);
            },
        };
        try
        {
            if (removeSource)
                Assert.Throws<FileNotFoundException>(() => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));
            else
            {
                Assert.Throws<InvalidDataException>(() => LegacySecureStorageMigration.UpgradeExistingFile(storage, path));
                Assert.Equal(changed, File.ReadAllText(path));
            }
            Assert.Equal(["setting"], storage.WrittenKeys);
            Assert.Equal("legacy-value", storage.Values["setting"]);
            if (removeSource) Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string CreateLegacyDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kp-legacy-upgrade-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class RecordingStorage(Dictionary<string, string> values) : ISecureStorageService
    {
        public Dictionary<string, string> Values { get; } = values;
        public List<string> WrittenKeys { get; } = [];
        public string? FailingReadKey { get; init; }
        public string? FailingWriteKey { get; set; }
        public Exception Failure { get; init; } = new InvalidOperationException("storage unavailable");
        public string? ValueAppearingOnRecheck { get; init; }
        public bool DropWrites { get; init; }
        public Action? AfterWrite { get; init; }
        public int ReadCount { get; private set; }

        public Task<string?> GetAsync(string key)
        {
            ReadCount++;
            if (key == FailingReadKey)
                return Task.FromException<string?>(Failure);
            if (ReadCount == 2 && ValueAppearingOnRecheck is not null)
                Values[key] = ValueAppearingOnRecheck;
            return Task.FromResult(Values.GetValueOrDefault(key));
        }

        public Task SetAsync(string key, string value)
        {
            if (key == FailingWriteKey)
                return Task.FromException(Failure);
            WrittenKeys.Add(key);
            if (!DropWrites)
                Values[key] = value;
            AfterWrite?.Invoke();
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key) => Task.FromResult(Values.Remove(key));
    }
}
