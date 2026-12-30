using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class OptionalGatewayConnectionServiceTests
{

    [Fact]
    public async Task OriginalCheckDeadlineSetupFailureRetiresEnteredCheckAndKeepsOriginalFailure()
    {
        var fixture = new GatewayFixture();
        fixture.Storage.Values[GatewayFixture.StorageKey] = GatewayConfigurationSerializer.Serialize(new GatewayConfiguration
        { BaseAddress = GatewayFixture.Address, AccessToken = GatewayFixture.Token, ConsentEnabled = true });
        var work = new OriginalOperationWork();
        var failure = new InvalidOperationException("original check deadline setup");
        var time = new OriginalOperationSwitchableTimeProvider(fixture.Time, failure);
        var service = new OptionalGatewayConnectionService(fixture.Storage, fixture.Client, time, fixture.Coordinator, work);
        var producers = new List<Task>();
        Exception? observationFailure = null;
        Exception? expectedProducerFailure = null;
        try
        {
            var load = service.BeginLoadConfigurationAsync(); producers.Add(load);
            Assert.True((await load).IsConfigurationLoaded);
            time.FailTimerSetup = true;
            service.StateChanged += (_, _) => throw new InvalidOperationException("optional observer");
            var check = service.BeginCheckCapabilitiesAsync(); producers.Add(check);
            expectedProducerFailure = await Record.ExceptionAsync(() => check);
            Assert.Same(failure, expectedProducerFailure);
            Assert.Equal(0, fixture.Client.Calls);
            Assert.Null(service.GetCachedStatus().CheckedAtUtc);
            Assert.Empty(service.GetCachedStatus().Capabilities);
            time.FailTimerSetup = false;
            var retry = service.BeginCheckCapabilitiesAsync(); producers.Add(retry);
            Assert.Equal(GatewayConnectionState.Connected, (await retry).ConnectionState);
            Assert.Equal(1, fixture.Client.Calls);
        }
        catch (Exception observed) { observationFailure = observed; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => { }, observationFailure, expectedProducerFailure);
        }
    }

    private sealed class OriginalOperationSwitchableTimeProvider(TimeProvider original, Exception failure) : TimeProvider
    {
        public bool FailTimerSetup { get; set; }
        public override DateTimeOffset GetUtcNow() => original.GetUtcNow();
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => FailTimerSetup ? throw failure : original.CreateTimer(callback, state, dueTime, period);
    }


    [Theory]
    [InlineData("load")]
    [InlineData("save")]
    [InlineData("disable")]
    [InlineData("check")]
    public async Task OriginalInvocationJoinsEnteredLoadAfterSetupBudgetWithoutLateWriteOrHttp(string operation)
    {
        var fixture = new GatewayFixture();
        fixture.Storage.Values[GatewayFixture.StorageKey] = GatewayConfigurationSerializer.Serialize(new GatewayConfiguration
        { BaseAddress = GatewayFixture.Address, AccessToken = GatewayFixture.Token, ConsentEnabled = true });
        var work = new OriginalOperationWork();
        var service = new OptionalGatewayConnectionService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var entered = GatewayFixture.Signal();
        using var release = new ManualResetEventSlim();
        fixture.Storage.BeforeRead = () => { entered.TrySetResult(); release.Wait(); };
        Task<GatewayConnectionStatusDto>? producer = null;
        Exception? observationFailure = null;
        try
        {
            IOptionalGatewayOriginalOperations original = service;
            producer = operation switch
            {
                "load" => original.BeginLoadConfigurationAsync(),
                "save" => original.BeginSaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, false),
                "disable" => original.BeginDisableAsync(),
                _ => original.BeginCheckCapabilitiesAsync(),
            };
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, producer));
            var observer = producer.WaitAsync(TimeSpan.FromSeconds(1), fixture.Time);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAsync<TimeoutException>(() => observer);
            Assert.False(producer.IsCompleted);
            Assert.Equal(0, fixture.Storage.Writes); Assert.Equal(0, fixture.Client.Calls);
            release.Set();
            var outcome = await producer;
            if (operation is "save" or "disable")
                Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, outcome.Error);
            Assert.Equal(0, fixture.Storage.Writes); Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(0, fixture.Client.Calls);
            Assert.True(GatewayConfigurationSerializer.Deserialize(fixture.Storage.Values[GatewayFixture.StorageKey]).ConsentEnabled);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producer is null ? [] : [producer], release.Set, observationFailure);
        }
    }

    [Theory]
    [InlineData("save")]
    [InlineData("disable")]
    [InlineData("forget")]
    public async Task OriginalInvocationIncludesActualNativeWriteNotificationAndFinalization(string operation)
    {
        var fixture = new GatewayFixture();
        var work = new OriginalOperationWork();
        var service = new OptionalGatewayConnectionService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal();
        var notified = false;
        using var observerCancellation = new CancellationTokenSource();
        Task<GatewayConnectionStatusDto>? producer = null;
        Exception? observationFailure = null;
        try
        {
            await service.SaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, true);
            var writes = fixture.Storage.Writes;
            fixture.Storage.BeforeWrite = () => { entered.TrySetResult(); return release.Task; };
            fixture.Storage.BeforeRemove = () => { entered.TrySetResult(); return release.Task; };
            service.StateChanged += (_, _) => { notified = true; throw new InvalidOperationException("optional observer"); };
            IOptionalGatewayOriginalOperations original = service;
            producer = operation switch
            {
                "save" => original.BeginSaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, false),
                "disable" => original.BeginDisableAsync(),
                _ => original.BeginForgetAsync(),
            };
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, producer));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var observer = producer.WaitAsync(observerCancellation.Token);
            observerCancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observer);
            Assert.False(producer.IsCompleted); Assert.False(notified);
            release.TrySetResult();
            var actual = await producer;
            Assert.True(notified); Assert.True(actual.IsConfigurationLoaded);
            Assert.False(actual.ConsentEnabled); Assert.Equal(0, fixture.Client.Calls);
            if (operation == "forget")
            { Assert.False(actual.HasConfiguration); Assert.Empty(fixture.Storage.Values); Assert.Equal(writes, fixture.Storage.Writes); }
            else
            {
                Assert.Equal(writes + 1, fixture.Storage.Writes);
                var stored = GatewayConfigurationSerializer.Deserialize(fixture.Storage.Values[GatewayFixture.StorageKey]);
                Assert.Equal(GatewayFixture.Token, stored.AccessToken); Assert.False(stored.ConsentEnabled);
            }
            Assert.DoesNotContain(GatewayFixture.Token, actual.ToString());
            Assert.DoesNotContain(GatewayFixture.Address, actual.ToString());
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producer is null ? [] : [producer], () => release.TrySetResult(), observationFailure);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalChecksJoinSameHttpChildWithoutUsingCallerObserverAsProducer(bool invalidate)
    {
        var fixture = new GatewayFixture();
        var work = new OriginalOperationWork();
        var service = new OptionalGatewayConnectionService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var entered = GatewayFixture.Signal();
        var response = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        fixture.Client.Check = (_, _, _) => { entered.TrySetResult(); return response.Task; };
        using var observerCancellation = new CancellationTokenSource();
        var producers = new List<Task>();
        Exception? observationFailure = null;
        var success = new GatewayCapabilitiesResultDto([], GatewayConnectionError.None);
        try
        {
            await service.SaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, true);
            var first = service.BeginCheckCapabilitiesAsync(); producers.Add(first);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var second = service.BeginCheckCapabilitiesAsync(); producers.Add(second);
            var observer = second.WaitAsync(observerCancellation.Token);
            observerCancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observer);
            Assert.False(first.IsCompleted); Assert.False(second.IsCompleted); Assert.Equal(1, fixture.Client.Calls);
            if (invalidate) service.CancelPendingCheck();
            response.TrySetResult(success);
            var outcomes = await Task.WhenAll(first, second);
            Assert.All(outcomes, status =>
            {
                Assert.Equal(!invalidate, status.CheckedAtUtc is not null);
                Assert.Empty(status.Capabilities);
            });
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, first));
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, second));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => response.TrySetResult(success), observationFailure);
        }
    }

    [Theory]
    [InlineData("closing")]
    [InlineData("capacity")]
    [InlineData("cancelled")]
    [InlineData("setup")]
    public async Task OriginalInvocationNoChildRefusalKeepsFailureAndSpendsNoNativeOrHttp(string refusal)
    {
        var fixture = new GatewayFixture();
        var work = new OriginalOperationWork(refusal == "capacity" ? 1 : AppWorkLifetime.DefaultCapacity);
        var setupFailure = new InvalidOperationException("original timer setup");
        var time = refusal == "setup" ? (TimeProvider)new OriginalOperationSetupTimeProvider(setupFailure) : fixture.Time;
        var service = new OptionalGatewayConnectionService(fixture.Storage, fixture.Client, time, fixture.Coordinator, work);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Task? producer = null;
        Exception? observationFailure = null;
        Exception? expectedProducerFailure = null;
        try
        {
            if (refusal == "closing") _ = work.CloseAdmission();
            if (refusal == "cancelled")
                Assert.ThrowsAny<OperationCanceledException>(() => { _ = service.BeginForgetAsync(cancelled.Token); });
            else
            {
                producer = service.BeginForgetAsync();
                expectedProducerFailure = await Record.ExceptionAsync(() => producer);
                Assert.NotNull(expectedProducerFailure);
                if (refusal == "setup") Assert.Same(setupFailure, expectedProducerFailure);
                else if (refusal == "capacity") Assert.IsType<InvalidOperationException>(expectedProducerFailure);
                else Assert.IsAssignableFrom<OperationCanceledException>(expectedProducerFailure);
                Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, producer));
            }
            Assert.Equal(0, fixture.Storage.Reads); Assert.Equal(0, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Storage.Removals); Assert.Equal(0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producer is null ? [] : [producer], () => { },
                observationFailure, expectedProducerFailure);
        }
    }

    [Fact]
    public async Task OriginalSafeDtoDistinguishesInvalidNotConfiguredDisabledNoOpAndUnknownNativeFailure()
    {
        var fixture = new GatewayFixture();
        var work = new OriginalOperationWork();
        var service = new OptionalGatewayConnectionService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var producers = new List<Task>();
        Exception? observationFailure = null;
        async Task<GatewayConnectionStatusDto> Join(Task<GatewayConnectionStatusDto> task)
        { producers.Add(task); return await task; }
        try
        {
            var invalid = await Join(service.BeginSaveConfigurationAsync("http://invalid.test", GatewayFixture.Token, true));
            Assert.Equal(GatewayConnectionError.InvalidConfiguration, invalid.Error); Assert.Equal(0, fixture.Storage.Reads);
            Assert.Equal(GatewayConnectionError.NotConfigured, (await Join(service.BeginCheckCapabilitiesAsync())).Error);
            await Join(service.BeginSaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, false));
            Assert.Equal(GatewayConnectionError.Disabled, (await Join(service.BeginCheckCapabilitiesAsync())).Error);
            var writes = fixture.Storage.Writes;
            await Join(service.BeginSaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, false));
            await Join(service.BeginDisableAsync());
            Assert.Equal(writes, fixture.Storage.Writes); Assert.Equal(0, fixture.Client.Calls);
            fixture.Storage.WriteFailure = new IOException("synthetic private error");
            var failed = await Join(service.BeginForgetAsync());
            Assert.False(failed.IsConfigurationLoaded);
            Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, failed.Error);
            Assert.DoesNotContain(GatewayFixture.Token, failed.ToString());
        }
        catch (Exception failure) { observationFailure = failure; }
        finally { await SettleOriginalOperationCaseAsync(work, producers, () => { }, observationFailure); }
    }


    private sealed class OriginalOperationWork : IAppWorkLifetime, IDisposable
    {
        private readonly AppWorkLifetime _original;
        private readonly object _sync = new();
        private readonly List<Task> _accepted = [];
        public OriginalOperationWork(int capacity = AppWorkLifetime.DefaultCapacity)
            => _original = new AppWorkLifetime(capacity: capacity);
        public bool IsClosing => _original.IsClosing;
        public CancellationToken Stopping => _original.Stopping;
        public Task[] Snapshot() { lock (_sync) return _accepted.ToArray(); }
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            var task = _original.RunAsync(operation, ct);
            lock (_sync) _accepted.Add(task);
            return task;
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            var task = _original.RunAsync(operation, ct);
            lock (_sync) _accepted.Add(task);
            return task;
        }
        public Task CloseAdmission() => _original.CloseAdmission();
        public Task RequestStop() => _original.RequestStop();
        public Task CloseAsync() => _original.CloseAsync();
        public void Dispose() => _original.Dispose();
    }

    private static async Task SettleOriginalOperationCaseAsync(
        OriginalOperationWork work, IEnumerable<Task> producers, Action release,
        Exception? observationFailure, Exception? expectedProducerFailure = null)
    {
        var failures = new List<Exception>();
        if (observationFailure is not null) failures.Add(observationFailure);
        void Retain(Exception failure)
        {
            // An expected refusal is success only when its assertions succeeded.
            bool Contains(Exception? root, Exception candidate)
                => ReferenceEquals(root, candidate)
                    || root is AggregateException aggregate
                    && aggregate.Flatten().InnerExceptions.Any(item => ReferenceEquals(item, candidate));
            if (observationFailure is null && Contains(expectedProducerFailure, failure)) return;
            if (!failures.Any(item => Contains(item, failure))) failures.Add(failure);
        }
        try { release(); } catch (Exception failure) { Retain(failure); }
        var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
        foreach (var producer in producers.Concat(work.Snapshot()))
            if (joined.Add(producer))
                try { await producer.ConfigureAwait(false); } catch (Exception failure) { Retain(failure); }
        try { await work.CloseAdmission().ConfigureAwait(false); } catch (Exception failure) { Retain(failure); }
        try { await work.RequestStop().ConfigureAwait(false); } catch (Exception failure) { Retain(failure); }
        try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private sealed class OriginalOperationSetupTimeProvider(Exception failure) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => throw failure;
    }

    [Fact]
    public async Task CompositionAndCachedStatusNeverLoadProtectedConfigurationOrStartHttp()
    {
        var storage = new GatewayTestStorage();
        var client = new GatewayTestClient();
        await using var provider = new ServiceCollection().AddSingleton<ISecureStorageService>(storage)
            .AddInfrastructure("unused-gateway-composition.db").AddSingleton<IGatewayCapabilitiesClient>(client).BuildServiceProvider();
        var service = provider.GetRequiredService<IOptionalGatewayConnectionService>();
        var status = service.GetCachedStatus();
        Assert.False(status.IsConfigurationLoaded);
        Assert.Equal(GatewayConfigurationKnowledge.Unknown, status.ConfigurationKnowledge);
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Equal(0, storage.Removals);
        Assert.Equal(0, client.Calls);
        var local = provider.GetRequiredService<IPlatformLocalModelCapabilities>().GetCapability();
        Assert.Equal(GatewayCapabilityState.Unsupported, local.State);
        Assert.Equal(GatewayCapabilityExecutionLocation.PlatformManagedLocal, local.ExecutionLocation);
    }

    [Fact]
    public async Task ExplicitSaveLoadAndDisableSpendNoRequestAndSavedConsentDoesNotAutoCheck()
    {
        var fixture = new GatewayFixture();
        var saved = await fixture.ConfigureAsync();
        Assert.True(saved.IsConfigurationLoaded);
        Assert.Equal(GatewayConnectionState.ReadyToCheck, saved.ConnectionState);
        Assert.Equal(0, fixture.Client.Calls);
        Assert.Equal(1, fixture.Storage.Reads);
        Assert.Equal(1, fixture.Storage.Writes);
        Assert.Single(fixture.Storage.Values);
        Assert.DoesNotContain(GatewayFixture.Token, saved.ToString());
        Assert.DoesNotContain(GatewayFixture.Address, saved.ToString());

        var restarted = fixture.Restart();
        Assert.False(restarted.GetCachedStatus().IsConfigurationLoaded);
        Assert.Equal(1, fixture.Storage.Reads);
        var loaded = await restarted.LoadConfigurationAsync();
        Assert.True(loaded.ConsentEnabled);
        Assert.Equal(0, fixture.Client.Calls);
        var disabled = await restarted.DisableAsync();
        Assert.Equal(GatewayConnectionState.Disabled, disabled.ConnectionState);
        Assert.True(disabled.HasAccessToken);
        Assert.True(disabled.HasConfiguration);
        Assert.Equal(0, fixture.Client.Calls);
        var checkedStatus = await restarted.CheckCapabilitiesAsync();
        Assert.Equal(GatewayConnectionError.Disabled, checkedStatus.Error);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task InvalidSaveNeverReadsOrOverwritesUnknownProtectedState()
    {
        var fixture = new GatewayFixture();
        fixture.Storage.Values[GatewayFixture.StorageKey] = "existing unknown protected value";
        var invalid = await fixture.Service.SaveConfigurationAsync("http://example.invalid", GatewayFixture.Token, true);
        Assert.Equal(GatewayConnectionError.InvalidConfiguration, invalid.Error);
        Assert.False(invalid.IsConfigurationLoaded);
        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Client.Calls);
        Assert.Equal("existing unknown protected value", fixture.Storage.Values[GatewayFixture.StorageKey]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Version\":2,\"BaseAddress\":null,\"AccessToken\":null,\"ConsentEnabled\":false}")]
    [InlineData("{\"Version\":1,\"BaseAddress\":\"http://example.invalid/\",\"AccessToken\":null,\"ConsentEnabled\":false}")]
    public async Task CorruptProtectedConfigurationCannotBeSilentlyReplaced(string stored)
    {
        var fixture = new GatewayFixture();
        fixture.Storage.Values[GatewayFixture.StorageKey] = stored;
        var result = await fixture.ConfigureAsync();
        Assert.False(result.IsConfigurationLoaded);
        Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, result.Error);
        Assert.Equal(stored, fixture.Storage.Values[GatewayFixture.StorageKey]);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CurrentCompleteSerializerOutputRoundTripsWithoutChangingConfiguration(bool configured, bool consent)
    {
        var original = configured ? new GatewayConfiguration
        {
            BaseAddress = GatewayFixture.Address,
            AccessToken = GatewayFixture.Token,
            ConsentEnabled = consent,
        } : new GatewayConfiguration();
        var serialized = GatewayConfigurationSerializer.Serialize(original);
        var restored = GatewayConfigurationSerializer.Deserialize(serialized);
        Assert.Equal(original, restored);
        Assert.Equal(serialized, GatewayConfigurationSerializer.Serialize(restored));
    }

    [Theory]
    [InlineData("Version", "2")]
    [InlineData("BaseAddress", "\"http://example.invalid/\"")]
    [InlineData("AccessToken", "\"invalid\"")]
    [InlineData("ConsentEnabled", "false")]
    [InlineData(@"Vers\u0069on", "2")]
    public void DuplicateRecognizedPropertyCannotBeHiddenByLaterValidCompleteOutput(string encodedName, string firstValue)
    {
        var stored = DuplicateBeforeValidCompleteOutput(encodedName, firstValue);
        var failure = Assert.Throws<System.Text.Json.JsonException>(
            () => GatewayConfigurationSerializer.Deserialize(stored));
        Assert.DoesNotContain(stored, failure.Message);
        Assert.DoesNotContain(GatewayFixture.Token, failure.Message);
        Assert.DoesNotContain(GatewayFixture.Address, failure.Message);
    }

    [Theory]
    [InlineData("Version", "2")]
    [InlineData("BaseAddress", "\"http://example.invalid/\"")]
    [InlineData("AccessToken", "\"invalid\"")]
    [InlineData("ConsentEnabled", "false")]
    [InlineData(@"Vers\u0069on", "2")]
    public async Task DuplicateProtectedEntryRefusesLoadSaveAndCheckWithoutReplacingStoredBytes(string encodedName, string firstValue)
    {
        var fixture = new GatewayFixture();
        var stored = DuplicateBeforeValidCompleteOutput(encodedName, firstValue);
        fixture.Storage.Values[GatewayFixture.StorageKey] = stored;

        var loaded = await fixture.Service.LoadConfigurationAsync();
        var cached = fixture.Service.GetCachedStatus();
        var saved = await fixture.ConfigureAsync();
        var checkedStatus = await fixture.Service.CheckCapabilitiesAsync();
        foreach (var result in new[] { loaded, cached, saved, checkedStatus })
        {
            Assert.False(result.IsConfigurationLoaded);
            Assert.Equal(GatewayConfigurationKnowledge.ProtectedStorageUnavailable, result.ConfigurationKnowledge);
            Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, result.Error);
            Assert.False(result.HasAccessToken);
            Assert.False(result.ConsentEnabled);
            Assert.DoesNotContain(stored, result.ToString());
            Assert.DoesNotContain(GatewayFixture.Token, result.ToString());
            Assert.DoesNotContain(GatewayFixture.Address, result.ToString());
        }
        Assert.True(fixture.Storage.Reads > 0);
        Assert.Equal(stored, fixture.Storage.Values[GatewayFixture.StorageKey]);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    private static string DuplicateBeforeValidCompleteOutput(string encodedName, string firstValue)
    {
        var serialized = GatewayConfigurationSerializer.Serialize(new GatewayConfiguration
        {
            BaseAddress = GatewayFixture.Address,
            AccessToken = GatewayFixture.Token,
            ConsentEnabled = true,
        });
        return "{\"" + encodedName + "\":" + firstValue + "," + serialized[1..];
    }

    [Fact]
    public async Task SharedNativeReadHasBoundedCallerWaitAndKeepsGateUntilRealCompletion()
    {
        var fixture = new GatewayFixture();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal();
        fixture.Storage.BeforeRead = () => { entered.TrySetResult(); release.Task.GetAwaiter().GetResult(); };
        var first = fixture.Service.LoadConfigurationAsync();
        var second = fixture.Service.LoadConfigurationAsync();
        var settled = GatewayFixture.Signal();
        fixture.Service.StateChanged += (_, _) =>
        {
            if (fixture.Service.GetCachedStatus().IsConfigurationLoaded) settled.TrySetResult();
        };
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Time.Advance(TimeSpan.FromSeconds(2));
            Assert.False((await first.WaitAsync(TimeSpan.FromSeconds(5))).IsConfigurationLoaded);
            Assert.False((await second.WaitAsync(TimeSpan.FromSeconds(5))).IsConfigurationLoaded);
            Assert.Equal(1, fixture.Storage.Reads);
            // The exact shared finance gate remains available while the synchronous native call is held.
            await using var localLease = await fixture.Coordinator.EnterAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            var forget = fixture.Service.ForgetAsync();
            fixture.Time.Advance(TimeSpan.FromSeconds(2));
            var timedOut = await forget.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, timedOut.Error);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(0, fixture.Client.Calls);
        }
        finally { release.TrySetResult(); }
        await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, fixture.Storage.Removals); // Queued expired mutation never entered native storage.
    }

    [Fact]
    public async Task NativeWriteTimeoutReportsUnknownButLateCompletionPublishesActualState()
    {
        var fixture = new GatewayFixture();
        await fixture.Service.LoadConfigurationAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal();
        var settled = GatewayFixture.Signal();
        fixture.Storage.BeforeWrite = () => { entered.TrySetResult(); return release.Task; };
        fixture.Service.StateChanged += (_, _) =>
        {
            if (fixture.Service.GetCachedStatus() is { IsConfigurationLoaded: true, HasAccessToken: true }) settled.TrySetResult();
        };
        var save = fixture.ConfigureAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Time.Advance(TimeSpan.FromSeconds(2));
            var timeout = await save.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(timeout.IsConfigurationLoaded);
            Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, timeout.Error);
            var queuedClear = fixture.Service.ForgetAsync();
            fixture.Time.Advance(TimeSpan.FromSeconds(2));
            Assert.Equal(GatewayConnectionError.SecureStorageUnavailable,
                (await queuedClear.WaitAsync(TimeSpan.FromSeconds(5))).Error);
            Assert.Equal(0, fixture.Storage.Removals);
        }
        finally { release.TrySetResult(); }
        await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stored = GatewayConfigurationSerializer.Deserialize(fixture.Storage.Values[GatewayFixture.StorageKey]);
        Assert.Equal(GatewayFixture.Token, stored.AccessToken);
        Assert.DoesNotContain(GatewayFixture.Token, stored.ToString());
        Assert.DoesNotContain(GatewayFixture.Address, stored.ToString());
        Assert.Equal(0, fixture.Storage.Removals);
    }

    [Fact]
    public async Task SuccessfulEnteredWriteAfterLifecycleChangeNeverPublishesLoadedOldGeneration()
    {
        var fixture = new GatewayFixture();
        await fixture.Service.LoadConfigurationAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal();
        fixture.Storage.BeforeWrite = () => { entered.TrySetResult(); return release.Task; };
        var save = fixture.ConfigureAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Coordinator.InvalidateLifecycle();
        }
        finally { release.TrySetResult(); }
        var returned = await save.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(returned.IsConfigurationLoaded);
        Assert.False(fixture.Service.GetCachedStatus().IsConfigurationLoaded);
        Assert.Single(fixture.Storage.Values); // Entered atomic persistence genuinely completed.
        var current = await fixture.Service.LoadConfigurationAsync();
        Assert.True(current.IsConfigurationLoaded);
        Assert.True(current.HasAccessToken);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task CancellingOneCallerKeepsSharedCheckAliveForAnother()
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        CancellationToken workerToken = default;
        fixture.Client.Check = (_, _, ct) => { workerToken = ct; entered.TrySetResult(); return release.Task; };
        using var caller = new CancellationTokenSource();
        var first = fixture.Service.CheckCapabilitiesAsync(caller.Token);
        var second = fixture.Service.CheckCapabilitiesAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.False(workerToken.IsCancellationRequested);
            Assert.Equal(1, fixture.Client.Calls);
        }
        finally { release.TrySetResult(new([], GatewayConnectionError.None)); }
        var success = await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GatewayConnectionState.Connected, success.ConnectionState);
        Assert.Equal(fixture.Time.GetUtcNow(), success.CheckedAtUtc);
        Assert.Empty(success.Capabilities);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("generation")]
    [InlineData("recipient")]
    [InlineData("consent")]
    public async Task InvalidatedIgnoringClientKeepsOnePhysicalAdmissionUntilActualSettlement(string invalidation)
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        var recipient = GatewayFixture.Address;
        fixture.Client.Check = (address, _, _) =>
        {
            Assert.Equal(recipient, address);
            entered.TrySetResult();
            return release.Task; // Intentionally ignores cancellation while actual transport remains entered.
        };
        var first = fixture.Service.CheckCapabilitiesAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (invalidation == "generation") fixture.Coordinator.InvalidateLifecycle();
            else if (invalidation == "recipient")
            {
                recipient = "https://next.example.invalid/prefix/";
                await fixture.Service.SaveConfigurationAsync(recipient, GatewayFixture.Token, true);
            }
            else if (invalidation == "consent")
            {
                await fixture.Service.DisableAsync();
                await fixture.ConfigureAsync();
            }
            for (var attempt = 0; attempt < 3; ++attempt)
            {
                fixture.Service.CancelPendingCheck();
                var pending = await fixture.Service.CheckCapabilitiesAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(GatewayConnectionError.GatewayUnavailable, pending.Error);
                Assert.Equal(GatewayConnectionState.Failed, pending.ConnectionState);
                Assert.Null(pending.CheckedAtUtc);
                Assert.Empty(pending.Capabilities);
                Assert.Equal(1, fixture.Client.Calls);
                Assert.DoesNotContain(GatewayFixture.Token, pending.ToString());
            }
            await using var financeLease = await fixture.Coordinator.EnterAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, fixture.Client.Calls);
        }
        finally
        {
            release.TrySetResult(new([new("obsolete.feature", GatewayCapabilityState.Available,
                GatewayCapabilityExecutionLocation.ServerLocal)], GatewayConnectionError.None));
        }
        var obsolete = await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(GatewayConnectionState.Connected, obsolete.ConnectionState);
        Assert.Null(obsolete.CheckedAtUtc);
        Assert.Empty(obsolete.Capabilities);
        fixture.Client.Check = (address, _, _) =>
        {
            Assert.Equal(recipient, address);
            return Task.FromResult(new GatewayCapabilitiesResultDto([], GatewayConnectionError.None));
        };
        var current = await fixture.Service.CheckCapabilitiesAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, fixture.Client.Calls);
        Assert.Equal(GatewayConnectionState.Connected, current.ConnectionState);
        Assert.Empty(current.Capabilities);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForgetOrGenerationChangeRejectsLateSuccessfulHttp(bool forget)
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        fixture.Client.Check = (_, _, _) => { entered.TrySetResult(); return release.Task; };
        var check = fixture.Service.CheckCapabilitiesAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (forget) await fixture.Service.ForgetAsync();
            else fixture.Coordinator.InvalidateLifecycle();
        }
        finally
        {
            release.TrySetResult(new([new("late.feature", GatewayCapabilityState.Available,
                GatewayCapabilityExecutionLocation.ServerLocal)], GatewayConnectionError.None));
        }
        var returned = await check.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(GatewayConnectionState.Connected, returned.ConnectionState);
        Assert.Null(returned.CheckedAtUtc);
        Assert.Empty(returned.Capabilities);
        if (forget) Assert.Empty(fixture.Storage.Values);
        else Assert.False(returned.IsConfigurationLoaded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedCancellationAndTimeoutCannotPublishLateOrInventSuccessfulCapability(bool ownerCancels)
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var entered = GatewayFixture.Signal();
        var release = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        fixture.Client.Check = (_, _, _) => { entered.TrySetResult(); return release.Task; };
        var check = fixture.Service.CheckCapabilitiesAsync();
        var settled = GatewayFixture.Signal();
        fixture.Service.StateChanged += (_, _) => { if (release.Task.IsCompleted) settled.TrySetResult(); };
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Time.Advance(TimeSpan.FromSeconds(15));
            Assert.Equal(GatewayConnectionError.TimedOut, (await check.WaitAsync(TimeSpan.FromSeconds(5))).Error);
            if (ownerCancels) fixture.Service.CancelPendingCheck();
        }
        finally { release.TrySetResult(new([], GatewayConnectionError.None)); }
        await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(GatewayConnectionState.Connected, fixture.Service.GetCachedStatus().ConnectionState);
        Assert.Null(fixture.Service.GetCachedStatus().CheckedAtUtc);
        if (!ownerCancels) Assert.Equal(GatewayConnectionError.TimedOut, fixture.Service.GetCachedStatus().Error);
        Assert.Equal(1, fixture.Client.Calls);
    }

    [Fact]
    public async Task StorageFailureAndHttpExceptionProjectOnlyTypedSafeErrors()
    {
        var fixture = new GatewayFixture();
        fixture.Storage.ReadFailure = new IOException(GatewayFixture.Address + GatewayFixture.Token);
        var unknown = await fixture.Service.LoadConfigurationAsync();
        Assert.False(unknown.IsConfigurationLoaded);
        Assert.DoesNotContain(GatewayFixture.Token, unknown.ToString());
        Assert.DoesNotContain(GatewayFixture.Address, unknown.ToString());
        fixture.Storage.ReadFailure = null;
        await fixture.ConfigureAsync();
        fixture.Client.Check = (_, _, _) => throw new IOException(GatewayFixture.Address + GatewayFixture.Token);
        var failed = await fixture.Service.CheckCapabilitiesAsync();
        Assert.Equal(GatewayConnectionError.NetworkUnavailable, failed.Error);
        Assert.DoesNotContain(GatewayFixture.Token, failed.ToString());
        Assert.DoesNotContain(GatewayFixture.Address, failed.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnteredNativeSetOrRemoveCancellationMakesPersistedKnowledgeUnknown(bool remove)
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        fixture.Storage.WriteFailure = new OperationCanceledException(GatewayFixture.Token + GatewayFixture.Address);
        var failed = await (remove ? fixture.Service.ForgetAsync() : fixture.Service.DisableAsync());
        Assert.False(failed.IsConfigurationLoaded);
        Assert.Equal(GatewayConfigurationKnowledge.ProtectedStorageUnavailable, failed.ConfigurationKnowledge);
        Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, failed.Error);
        Assert.False(failed.HasConfiguration);
        Assert.False(failed.HasAccessToken);
        Assert.False(failed.ConsentEnabled);
        Assert.DoesNotContain(GatewayFixture.Token, failed.ToString());
        Assert.DoesNotContain(GatewayFixture.Address, failed.ToString());
        Assert.Equal(1, fixture.Storage.Reads); // A native failure cannot silently retry or invent missing state.
        Assert.Equal(remove ? 1 : 2, fixture.Storage.Writes);
        Assert.Equal(remove ? 1 : 0, fixture.Storage.Removals);
        Assert.Single(fixture.Storage.Values);
        Assert.Equal(0, fixture.Client.Calls);

        fixture.Storage.WriteFailure = null;
        var qualified = await fixture.Service.LoadConfigurationAsync();
        Assert.True(qualified.IsConfigurationLoaded);
        Assert.True(qualified.ConsentEnabled); // This fixture retained its prior value; only an explicit read requalifies it.
        Assert.Equal(2, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task ExplicitForgetCanRemoveCorruptConfigurationWithoutAReadAndObserversCannotBlockSettlement()
    {
        var fixture = new GatewayFixture();
        fixture.Storage.Values[GatewayFixture.StorageKey] = "corrupt old protected configuration";
        fixture.Service.StateChanged += (_, _) => throw new InvalidOperationException("Synthetic observer failure.");
        var forgotten = await fixture.Service.ForgetAsync();
        Assert.True(forgotten.IsConfigurationLoaded);
        Assert.False(forgotten.HasConfiguration);
        Assert.False(forgotten.HasAccessToken);
        Assert.False(forgotten.ConsentEnabled);
        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(1, fixture.Storage.Removals);
        Assert.Empty(fixture.Storage.Values);
        Assert.Equal(0, fixture.Client.Calls);
    }
}
