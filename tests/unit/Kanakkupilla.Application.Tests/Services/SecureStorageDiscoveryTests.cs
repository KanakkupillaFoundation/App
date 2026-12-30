using System.Text;
using System.Text.Json;
using Kanakkupilla.Platform.Desktop.Services.MacOS;
using Kanakkupilla.Platform.Desktop.Services.Startup;
using Kanakkupilla.Platform.Desktop.Services.Windows;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class SecureStorageDiscoveryTests
{
    [Theory]
    [InlineData(SecureStorageDiscoveryResult.DiscoveryState.Existing)]
    [InlineData(SecureStorageDiscoveryResult.DiscoveryState.Absent)]
    [InlineData(SecureStorageDiscoveryResult.DiscoveryState.LegacyUpgradeRequired)]
    public void Key_discovery_uses_only_the_nonmutating_capability(
        SecureStorageDiscoveryResult.DiscoveryState state)
    {
        var result = state switch
        {
            SecureStorageDiscoveryResult.DiscoveryState.Existing => SecureStorageDiscoveryResult.Existing("existing-key"),
            SecureStorageDiscoveryResult.DiscoveryState.Absent => SecureStorageDiscoveryResult.Absent(),
            _ => SecureStorageDiscoveryResult.LegacyUpgradeRequired(),
        };
        var storage = new DiscoveryStorage(result);

        Assert.Same(result, EncryptionKeyProvider.DiscoverExisting(storage));
        Assert.Equal("db_encryption_key", storage.DiscoveredKey);
        Assert.Equal(1, storage.DiscoveryCalls);
        Assert.Equal(0, storage.OrdinaryCalls);
    }

    [Fact]
    public void Unsupported_storage_is_not_queried_through_migration_capable_GetAsync()
    {
        var storage = new OrdinaryStorage();

        Assert.Throws<ProtectedStorageUnavailableException>(
            () => EncryptionKeyProvider.DiscoverExisting(storage));
        Assert.Equal(0, storage.Calls);
    }

    [Fact]
    public void Unavailable_discovery_preserves_its_failure_and_performs_no_fallback()
    {
        var failure = new ProtectedStorageUnavailableException("unavailable", new IOException("read refused"));
        var storage = new DiscoveryStorage(SecureStorageDiscoveryResult.Absent(), failure);

        var actual = Assert.Throws<ProtectedStorageUnavailableException>(
            () => EncryptionKeyProvider.DiscoverExisting(storage));
        Assert.Same(failure, actual);
        Assert.Equal(0, storage.OrdinaryCalls);
    }

    [Fact]
    public void Existing_empty_key_refuses_without_ordinary_reads_or_replacement()
    {
        var storage = new DiscoveryStorage(SecureStorageDiscoveryResult.Existing(string.Empty));

        Assert.Throws<DatabaseKeyRecoveryRequiredException>(
            () => EncryptionKeyProvider.DiscoverExisting(storage));
        Assert.Equal(0, storage.OrdinaryCalls);
    }

    [Fact]
    public void Discovery_display_and_default_serialization_exclude_the_existing_value()
    {
        const string secret = "test-value-that-must-not-print";
        var result = SecureStorageDiscoveryResult.Existing(secret);

        Assert.Equal(secret, result.GetExistingValue());
        Assert.DoesNotContain(secret, result.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(result), StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => SecureStorageDiscoveryResult.Absent().GetExistingValue());
        Assert.Throws<InvalidOperationException>(() => SecureStorageDiscoveryResult.LegacyUpgradeRequired().GetExistingValue());
    }

    [Fact]
    public void Legacy_presence_read_leaves_the_original_document_unchanged_and_does_not_migrate()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kp-legacy-discovery-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "legacy.json");
        const string original = "{\"db_encryption_key\":\"legacy-test-value\"}";
        try
        {
            File.WriteAllText(path, original);
            var before = File.GetLastWriteTimeUtc(path);
            Assert.True(LegacySecureStorageMigration.HasExistingValues(path));
            Assert.Equal(original, File.ReadAllText(path));
            Assert.Equal(before, File.GetLastWriteTimeUtc(path));
            Assert.Single(Directory.GetFiles(directory));
            File.WriteAllText(path, "corrupt JSON");
            Assert.Throws<ProtectedStorageUnavailableException>(
                () => LegacySecureStorageMigration.HasExistingValues(path));
            Assert.Equal("corrupt JSON", File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Mac_malformed_new_keys_refuse_before_actual_gate_and_legacy_discovery(int kind)
    {
        var key = MalformedRequestedText(kind);
        await WithHeldMacProviderAsync(async storage =>
        {
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.GetAsync(key); });
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.SetAsync(key, "valid-value"); });
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.RemoveAsync(key); });
            var nullValue = Assert.Throws<ArgumentNullException>(() => { _ = storage.SetAsync(key, null!); });
            Assert.Equal("value", nullValue.ParamName);
            var discovery = storage.DiscoverExistingAsync(key);
            Assert.True(discovery.IsFaulted);
            await Assert.ThrowsAsync<EncoderFallbackException>(() => discovery);
        }, corruptLegacy: true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Mac_malformed_new_values_refuse_before_actual_gate(int kind)
    {
        var value = MalformedRequestedText(kind);
        await WithHeldMacProviderAsync(storage =>
        {
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.SetAsync("valid-key", value); });
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("\uFFFD")]
    [InlineData("\U0001F600")]
    [InlineData("caf\u00E9")]
    [InlineData("cafe\u0301")]
    public async Task Mac_valid_new_keys_reach_only_original_held_gate(string key)
    {
        await WithHeldMacProviderAsync(async storage =>
        {
            Assert.Throws<ProtectedStorageUnavailableException>(() => { _ = storage.GetAsync(key); });
            Assert.Throws<ProtectedStorageUnavailableException>(() => { _ = storage.SetAsync(key, "valid-value"); });
            Assert.Throws<ProtectedStorageUnavailableException>(() => { _ = storage.RemoveAsync(key); });
            var discovery = storage.DiscoverExistingAsync(key);
            Assert.True(discovery.IsFaulted);
            await Assert.ThrowsAsync<ProtectedStorageUnavailableException>(() => discovery);
        });
    }

    [Theory]
    [InlineData("\uFFFD")]
    [InlineData("\U0001F600")]
    [InlineData("caf\u00E9")]
    [InlineData("cafe\u0301")]
    [InlineData("")]
    public async Task Mac_valid_and_empty_new_values_reach_only_original_held_gate(string value)
    {
        await WithHeldMacProviderAsync(storage =>
        {
            Assert.Throws<ProtectedStorageUnavailableException>(() => { _ = storage.SetAsync("valid-key", value); });
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Mac_existing_argument_order_and_Task_shapes_are_retained()
    {
        await WithHeldMacProviderAsync(async storage =>
        {
            foreach (var key in new string?[] { null, "", " " })
            {
                Action[] calls =
                [
                    () => { _ = storage.GetAsync(key!); },
                    () => { _ = storage.SetAsync(key!, null!); },
                    () => { _ = storage.RemoveAsync(key!); },
                ];
                foreach (var call in calls)
                {
                    var failure = Assert.ThrowsAny<ArgumentException>(call);
                    Assert.Equal(key is null ? typeof(ArgumentNullException) : typeof(ArgumentException), failure.GetType());
                    Assert.Equal("key", failure.ParamName);
                }
                var discovery = storage.DiscoverExistingAsync(key!);
                Assert.True(discovery.IsFaulted);
                var discoveryFailure = await Assert.ThrowsAnyAsync<ArgumentException>(() => discovery);
                Assert.Equal(key is null ? typeof(ArgumentNullException) : typeof(ArgumentException), discoveryFailure.GetType());
                Assert.Equal("key", discoveryFailure.ParamName);
            }
            var nullValue = Assert.Throws<ArgumentNullException>(() => { _ = storage.SetAsync("valid-key", null!); });
            Assert.Equal("value", nullValue.ParamName);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Windows_malformed_new_keys_refuse_before_legacy_or_protected_file_read(int kind)
    {
        var key = MalformedRequestedText(kind);
        WithCorruptWindowsProvider(storage =>
        {
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.DiscoverExistingAsync(key); });
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.GetAsync(key); });
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.SetAsync(key, "valid-value"); });
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.RemoveAsync(key); });
            var nullValue = Assert.Throws<ArgumentNullException>(() => { _ = storage.SetAsync(key, null!); });
            Assert.Equal("value", nullValue.ParamName);
        });
    }

    [Theory]
    [InlineData("\uFFFD")]
    [InlineData("\U0001F600")]
    [InlineData("caf\u00E9")]
    [InlineData("cafe\u0301")]
    public void Windows_valid_new_keys_reach_only_original_corrupt_file_refusal(string key)
    {
        WithCorruptWindowsProvider(storage =>
        {
            Action[] calls =
            [
                () => { _ = storage.DiscoverExistingAsync(key); },
                () => { _ = storage.GetAsync(key); },
                () => { _ = storage.SetAsync(key, "valid-value"); },
                () => { _ = storage.RemoveAsync(key); },
            ];
            foreach (var call in calls)
            {
                var failure = Assert.Throws<ProtectedStorageUnavailableException>(call);
                Assert.IsAssignableFrom<JsonException>(failure.InnerException);
            }
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Windows_malformed_new_values_refuse_before_protected_file_read(int kind)
    {
        var value = MalformedRequestedText(kind);
        WithCorruptWindowsProvider(storage =>
        {
            Assert.Throws<EncoderFallbackException>(() => { _ = storage.SetAsync("valid-key", value); });
        });
    }

    [Theory]
    [InlineData("\uFFFD")]
    [InlineData("\U0001F600")]
    [InlineData("caf\u00E9")]
    [InlineData("cafe\u0301")]
    [InlineData("")]
    public void Windows_valid_and_empty_values_reach_only_original_corrupt_file_refusal(string value)
    {
        WithCorruptWindowsProvider(storage =>
        {
            var failure = Assert.Throws<ProtectedStorageUnavailableException>(() => { _ = storage.SetAsync("valid-key", value); });
            Assert.IsAssignableFrom<JsonException>(failure.InnerException);
        });
    }

    [Fact]
    public void Windows_existing_argument_order_and_synchronous_failure_are_retained()
    {
        WithCorruptWindowsProvider(storage =>
        {
            foreach (var key in new string?[] { null, "", " " })
            {
                Action[] calls =
                [
                    () => { _ = storage.DiscoverExistingAsync(key!); },
                    () => { _ = storage.GetAsync(key!); },
                    () => { _ = storage.SetAsync(key!, null!); },
                    () => { _ = storage.RemoveAsync(key!); },
                ];
                foreach (var call in calls)
                {
                    var failure = Assert.ThrowsAny<ArgumentException>(call);
                    Assert.Equal(key is null ? typeof(ArgumentNullException) : typeof(ArgumentException), failure.GetType());
                    Assert.Equal("key", failure.ParamName);
                }
            }
            var nullValue = Assert.Throws<ArgumentNullException>(() => { _ = storage.SetAsync("valid-key", null!); });
            Assert.Equal("value", nullValue.ParamName);
            var malformedKey = MalformedRequestedText(0);
            var priorNull = Assert.Throws<ArgumentNullException>(() => { _ = storage.SetAsync(malformedKey, null!); });
            Assert.Equal("value", priorNull.ParamName);
        });
    }

    private static string MalformedRequestedText(int kind)
    {
        char[] expected = kind switch
        {
            0 => [(char)0xD800],
            1 => [(char)0xDC00],
            2 => [(char)0xDC00, (char)0xD800],
            3 => ['a', (char)0xD800, 'b'],
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var value = new string(expected);
        Assert.Equal(expected, value.ToCharArray());
        return value;
    }

    private static async Task WithHeldMacProviderAsync(
        Func<MacOsKeychainSecureStorageService, Task> verify,
        bool corruptLegacy = false)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kp-mac-input-{Guid.NewGuid():N}");
        SemaphoreSlim? held = null;
        try
        {
            var names = corruptLegacy
                ? DesktopStorageNames.Installed(directory)
                : DesktopStorageNames.DeclaredDevelopment(Path.Combine(directory, "instance"), Path.Combine(directory, "appdata"));
            if (corruptLegacy)
            {
                Directory.CreateDirectory(names.DataDirectory);
                File.WriteAllBytes(names.LegacyStoragePath!, "corrupt JSON"u8.ToArray());
            }
            var storage = new MacOsKeychainSecureStorageService(names);
            var borrow = ((IOriginalDarwinProviderGateSource)storage).CaptureOriginalProviderGateOnce();
            Assert.Same(storage, borrow.OriginalProvider);
            var gate = borrow.OriginalGate;
            Assert.True(gate.Wait(0));
            held = gate;
            var before = corruptLegacy ? File.ReadAllBytes(names.LegacyStoragePath!) : null;
            var written = corruptLegacy ? File.GetLastWriteTimeUtc(names.LegacyStoragePath!) : default;
            await verify(storage);
            if (corruptLegacy)
            {
                Assert.Equal(before, File.ReadAllBytes(names.LegacyStoragePath!));
                Assert.Equal(written, File.GetLastWriteTimeUtc(names.LegacyStoragePath!));
                Assert.Equal(new[] { names.LegacyStoragePath! }, Directory.GetFileSystemEntries(names.DataDirectory));
            }
            else
            {
                Assert.False(Directory.Exists(directory));
            }
        }
        finally
        {
            try { held?.Release(); }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        }
    }

    private static void WithCorruptWindowsProvider(Action<WindowsDpapiSecureStorageService> verify)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kp-windows-input-{Guid.NewGuid():N}");
        try
        {
            var names = DesktopStorageNames.DeclaredDevelopment(Path.Combine(directory, "instance"), Path.Combine(directory, "appdata"));
            Directory.CreateDirectory(names.DataDirectory);
            File.WriteAllBytes(names.WindowsProtectedStoragePath, "corrupt JSON"u8.ToArray());
            var before = File.ReadAllBytes(names.WindowsProtectedStoragePath);
            var written = File.GetLastWriteTimeUtc(names.WindowsProtectedStoragePath);
            verify(new WindowsDpapiSecureStorageService(names));
            Assert.Equal(before, File.ReadAllBytes(names.WindowsProtectedStoragePath));
            Assert.Equal(written, File.GetLastWriteTimeUtc(names.WindowsProtectedStoragePath));
            Assert.Equal(new[] { names.WindowsProtectedStoragePath }, Directory.GetFileSystemEntries(names.DataDirectory));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    private sealed class DiscoveryStorage(SecureStorageDiscoveryResult result, Exception? failure = null)
        : ISecureStorageService, IExistingSecureStorageDiscovery
    {
        public int OrdinaryCalls { get; private set; }
        public int DiscoveryCalls { get; private set; }
        public string? DiscoveredKey { get; private set; }
        public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
        {
            DiscoveryCalls++;
            DiscoveredKey = key;
            return failure is null ? Task.FromResult(result) : Task.FromException<SecureStorageDiscoveryResult>(failure);
        }
        public Task<string?> GetAsync(string key) { OrdinaryCalls++; throw new InvalidOperationException("ordinary read entered"); }
        public Task SetAsync(string key, string value) { OrdinaryCalls++; throw new InvalidOperationException("write entered"); }
        public Task<bool> RemoveAsync(string key) { OrdinaryCalls++; throw new InvalidOperationException("remove entered"); }
    }

    private sealed class OrdinaryStorage : ISecureStorageService
    {
        public int Calls { get; private set; }
        public Task<string?> GetAsync(string key) { Calls++; return Task.FromResult<string?>(null); }
        public Task SetAsync(string key, string value) { Calls++; return Task.CompletedTask; }
        public Task<bool> RemoveAsync(string key) { Calls++; return Task.FromResult(false); }
    }
}
