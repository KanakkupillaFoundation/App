using System.Collections.Concurrent;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

internal sealed class GatewayFixture
{
    public const string Address = "https://gateway.example.invalid/private/";
    public const string Token = "synthetic-gateway-access-token-123456789";
    public const string StorageKey = "optional_gateway_configuration_v1";
    public GatewayTestStorage Storage { get; } = new();
    public GatewayTestTimeProvider Time { get; } = new();
    public LocalDataOperationCoordinator Coordinator { get; } = new();
    public GatewayTestClient Client { get; } = new();
    public OptionalGatewayConnectionService Service { get; }

    public GatewayFixture() => Service = Restart();
    public OptionalGatewayConnectionService Restart() => new(Storage, Client, Time, Coordinator);
    public Task<GatewayConnectionStatusDto> ConfigureAsync(bool consent = true)
        => Service.SaveConfigurationAsync(Address, Token, consent);
    public static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal sealed class GatewayTestStorage : ISecureStorageService
{
    private int _reads;
    private int _writes;
    private int _removals;
    public ConcurrentDictionary<string, string> Values { get; } = new();
    public int Reads => Volatile.Read(ref _reads);
    public int Writes => Volatile.Read(ref _writes);
    public int Removals => Volatile.Read(ref _removals);
    public Action? BeforeRead { get; set; }
    public Func<Task>? BeforeWrite { get; set; }
    public Func<Task>? BeforeRemove { get; set; }
    public Exception? ReadFailure { get; set; }
    public Exception? WriteFailure { get; set; }

    public Task<string?> GetAsync(string key)
    {
        Interlocked.Increment(ref _reads);
        BeforeRead?.Invoke();
        if (ReadFailure is not null) throw ReadFailure;
        return Task.FromResult(Values.TryGetValue(key, out var value) ? value : null);
    }

    public async Task SetAsync(string key, string value)
    {
        Interlocked.Increment(ref _writes);
        if (BeforeWrite is not null) await BeforeWrite();
        if (WriteFailure is not null) throw WriteFailure;
        Values[key] = value;
    }

    public async Task<bool> RemoveAsync(string key)
    {
        Interlocked.Increment(ref _removals);
        if (BeforeRemove is not null) await BeforeRemove();
        if (WriteFailure is not null) throw WriteFailure;
        return Values.TryRemove(key, out _);
    }
}

internal sealed class GatewayTestClient : IGatewayCapabilitiesClient
{
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public Func<string, string, CancellationToken, Task<GatewayCapabilitiesResultDto>> Check { get; set; }
        = (_, _, _) => Task.FromResult(new GatewayCapabilitiesResultDto([], GatewayConnectionError.None));

    public Task<GatewayCapabilitiesResultDto> CheckAsync(string baseAddress, string accessToken, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);
        return Check(baseAddress, accessToken, ct);
    }
}

internal sealed class GatewayTestTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 10, 3, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() { lock (_sync) return _now; }

    public void Advance(TimeSpan value)
    {
        ManualTimer[] due;
        lock (_sync)
        {
            _now += value;
            due = _timers.Where(timer => !timer.IsDisposed && timer.Due <= _now).ToArray();
        }
        foreach (var timer in due) timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state, dueTime);
        lock (_sync) _timers.Add(timer);
        return timer;
    }

    private sealed class ManualTimer(GatewayTestTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
    {
        public DateTimeOffset Due { get; private set; } = dueTime == Timeout.InfiniteTimeSpan
            ? DateTimeOffset.MaxValue : owner.GetUtcNow() + dueTime;
        public bool IsDisposed { get; private set; }
        public void Fire()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            callback(state);
        }
        public bool Change(TimeSpan due, TimeSpan period)
        {
            if (IsDisposed) return false;
            Due = due == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner.GetUtcNow() + due;
            return true;
        }
        public void Dispose() => IsDisposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
