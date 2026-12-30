using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Audit;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class AuditKeyNamespaceTests
{
    [Theory]
    [InlineData("db_encryption_key", SecureStorageDiscoveryResult.DiscoveryState.Existing)]
    [InlineData("db_encryption_key", SecureStorageDiscoveryResult.DiscoveryState.Absent)]
    [InlineData("db_encryption_key", SecureStorageDiscoveryResult.DiscoveryState.LegacyUpgradeRequired)]
    [InlineData("exchange_rate_api_configuration_v1", SecureStorageDiscoveryResult.DiscoveryState.Existing)]
    [InlineData("exchange_rate_api_configuration_v1", SecureStorageDiscoveryResult.DiscoveryState.Absent)]
    [InlineData("exchange_rate_api_configuration_v1", SecureStorageDiscoveryResult.DiscoveryState.LegacyUpgradeRequired)]
    [InlineData("optional_gateway_configuration_v1", SecureStorageDiscoveryResult.DiscoveryState.Existing)]
    [InlineData("optional_gateway_configuration_v1", SecureStorageDiscoveryResult.DiscoveryState.Absent)]
    [InlineData("optional_gateway_configuration_v1", SecureStorageDiscoveryResult.DiscoveryState.LegacyUpgradeRequired)]
    public async Task Discovery_forwards_the_original_prefixed_request_task_and_result(
        string key, SecureStorageDiscoveryResult.DiscoveryState state)
    {
        var result = state switch
        {
            SecureStorageDiscoveryResult.DiscoveryState.Existing => SecureStorageDiscoveryResult.Existing("test-only-existing-value"),
            SecureStorageDiscoveryResult.DiscoveryState.Absent => SecureStorageDiscoveryResult.Absent(),
            _ => SecureStorageDiscoveryResult.LegacyUpgradeRequired(),
        };
        var task = Task.FromResult(result);
        var original = new DiscoveryStorage(task);
        var adapter = new AuditKeyNamespace(original);

        var actual = adapter.DiscoverExistingAsync(key);

        Assert.Same(task, actual);
        Assert.Same(result, await actual);
        Assert.Equal(new[] { "audit.20261004.native-recovery/" + key }, original.DiscoveryKeys);
        Assert.Empty(original.OrdinaryCalls);
    }

    [Fact]
    public async Task Discovery_preserves_existing_empty_value_for_the_original_consumer_to_validate()
    {
        var result = SecureStorageDiscoveryResult.Existing(string.Empty);
        var task = Task.FromResult(result);
        var original = new DiscoveryStorage(task);
        var actual = new AuditKeyNamespace(original).DiscoverExistingAsync("db_encryption_key");

        Assert.Same(task, actual);
        Assert.Same(result, await actual);
        Assert.Equal(string.Empty, (await actual).GetExistingValue());
        Assert.Empty(original.OrdinaryCalls);
    }

    [Fact]
    public async Task Discovery_preserves_original_faulted_task_and_exact_failure_without_fallback()
    {
        var failure = new IOException("Original discovery failure.");
        var task = Task.FromException<SecureStorageDiscoveryResult>(failure);
        var original = new DiscoveryStorage(task);
        var actual = new AuditKeyNamespace(original).DiscoverExistingAsync("db_encryption_key");

        Assert.Same(task, actual);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => actual));
        Assert.Equal(new[] { "audit.20261004.native-recovery/db_encryption_key" }, original.DiscoveryKeys);
        Assert.Empty(original.OrdinaryCalls);
    }

    [Fact]
    public void Discovery_preserves_original_synchronous_failure_without_fallback()
    {
        var failure = new IOException("Original synchronous discovery failure.");
        var original = new DiscoveryStorage(Task.FromResult(SecureStorageDiscoveryResult.Absent()), failure);

        Assert.Same(failure, Assert.Throws<IOException>(() =>
        {
            _ = new AuditKeyNamespace(original).DiscoverExistingAsync("exchange_rate_api_configuration_v1");
        }));
        Assert.Equal(new[] { "audit.20261004.native-recovery/exchange_rate_api_configuration_v1" },
            original.DiscoveryKeys);
        Assert.Empty(original.OrdinaryCalls);
    }

    [Fact]
    public void Unsupported_discovery_refuses_without_ordinary_reads_or_writes()
    {
        var original = new OrdinaryStorage();
        var adapter = new AuditKeyNamespace(original);

        var failure = Assert.Throws<ProtectedStorageUnavailableException>(() =>
        {
            _ = adapter.DiscoverExistingAsync("db_encryption_key");
        });

        Assert.IsType<NotSupportedException>(failure.InnerException);
        Assert.Empty(original.OrdinaryCalls);
    }

    [Theory]
    [InlineData("db_encryption_key", null)]
    [InlineData("exchange_rate_api_configuration_v1", "")]
    [InlineData("optional_gateway_configuration_v1", "test-only-existing-value")]
    public async Task Ordinary_methods_keep_the_original_prefix_tasks_values_and_outcomes(string key, string? value)
    {
        var original = new OrdinaryStorage { GetTask = Task.FromResult(value) };
        var adapter = new AuditKeyNamespace(original);
        const string writeValue = "test-only-written-value";

        var get = adapter.GetAsync(key);
        var set = adapter.SetAsync(key, writeValue);
        var remove = adapter.RemoveAsync(key);

        Assert.Same(original.GetTask, get);
        Assert.Same(original.SetTask, set);
        Assert.Same(original.RemoveTask, remove);
        Assert.Equal(value, await get);
        await set;
        Assert.False(await remove);
        var prefixed = "audit.20261004.native-recovery/" + key;
        Assert.Equal(new (string, string, string?)[]
        {
            ("get", prefixed, null),
            ("set", prefixed, writeValue),
            ("remove", prefixed, null),
        }, original.OrdinaryCalls);
    }

    private class OrdinaryStorage : ISecureStorageService
    {
        public List<(string Method, string Key, string? Value)> OrdinaryCalls { get; } = [];
        public Task<string?> GetTask { get; init; } = Task.FromResult<string?>(null);
        public Task SetTask { get; } = Task.CompletedTask;
        public Task<bool> RemoveTask { get; } = Task.FromResult(false);
        public Task<string?> GetAsync(string key)
        {
            OrdinaryCalls.Add(("get", key, null));
            return GetTask;
        }
        public Task SetAsync(string key, string value)
        {
            OrdinaryCalls.Add(("set", key, value));
            return SetTask;
        }
        public Task<bool> RemoveAsync(string key)
        {
            OrdinaryCalls.Add(("remove", key, null));
            return RemoveTask;
        }
    }

    private sealed class DiscoveryStorage(Task<SecureStorageDiscoveryResult> task, Exception? failure = null)
        : OrdinaryStorage, IExistingSecureStorageDiscovery
    {
        public List<string> DiscoveryKeys { get; } = [];
        public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
        {
            DiscoveryKeys.Add(key);
            if (failure is not null) throw failure;
            return task;
        }
    }
}
