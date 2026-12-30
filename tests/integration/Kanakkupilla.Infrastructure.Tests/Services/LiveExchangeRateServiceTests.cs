using System.Collections.Concurrent;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.ExchangeRates;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LiveExchangeRateServiceTests
{
    private const string FirstKey = "first-test-provider-key";
    private const string SecondKey = "replacement-test-provider-key";
    private const string StorageKey = "exchange_rate_api_configuration_v1";
    private static readonly DateTimeOffset InitialTime = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);


    [Fact]
    public async Task OriginalSetupFailurePrecedesLaterChildFailureWithoutRevealingProjectedStorageError()
    {
        var fixture = new Fixture();
        var work = new OriginalOperationWork();
        var primary = new InvalidOperationException("original wait setup");
        var secondary = new InvalidOperationException("original child clock");
        var time = new OriginalOperationLateFailureTimeProvider(primary, secondary);
        var service = new LiveExchangeRateService(fixture.Storage, fixture.Client, time, fixture.Coordinator, work);
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        fixture.Storage.BeforeGet = () => { entered.TrySetResult(); release.Wait(); };
        fixture.Storage.FailReads = true;
        Task<LiveExchangeRateStatusDto>? producer = null;
        Exception? observationFailure = null;
        Exception? expectedProducerFailure = null;
        try
        {
            producer = service.BeginGetStatusAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(producer.IsCompleted);
            time.FailChildClock = true;
            release.Set();
            expectedProducerFailure = await Record.ExceptionAsync(() => producer);
            var aggregate = Assert.IsType<AggregateException>(expectedProducerFailure);
            Assert.Equal(2, aggregate.InnerExceptions.Count);
            Assert.Same(primary, aggregate.InnerExceptions[0]);
            Assert.Same(secondary, aggregate.InnerExceptions[1]);
            Assert.DoesNotContain(FirstKey, aggregate.ToString());
            Assert.Equal(0, fixture.Storage.Writes); Assert.Equal(0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producer is null ? [] : [producer], release.Set,
                observationFailure, expectedProducerFailure);
        }
    }

    private sealed class OriginalOperationLateFailureTimeProvider(Exception primary, Exception secondary) : TimeProvider
    {
        public bool FailChildClock { get; set; }
        public override DateTimeOffset GetUtcNow() => FailChildClock ? throw secondary : InitialTime;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => throw primary;
    }


    [Theory]
    [InlineData("status")]
    [InlineData("replace")]
    [InlineData("enabled")]
    [InlineData("remove")]
    [InlineData("refresh")]
    public async Task OriginalInvocationJoinsEnteredLoadAfterSetupBudgetWithoutRevivingLaterEffects(string operation)
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
        var work = new OriginalOperationWork();
        var service = new LiveExchangeRateService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        fixture.Storage.BeforeGet = () => { entered.TrySetResult(); release.Wait(); };
        Task<LiveExchangeRateStatusDto>? producer = null;
        Exception? observationFailure = null;
        try
        {
            ILiveExchangeRateOriginalOperations original = service;
            producer = operation switch
            {
                "status" => original.BeginGetStatusAsync(),
                "replace" => original.BeginReplaceApiKeyAsync(SecondKey),
                "enabled" => original.BeginSetEnabledAsync(false),
                "remove" => original.BeginRemoveApiKeyAsync(),
                _ => original.BeginRefreshAsync(),
            };
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, producer));
            var observer = producer.WaitAsync(TimeSpan.FromSeconds(1), fixture.Time);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAsync<TimeoutException>(() => observer);
            Assert.False(producer.IsCompleted);
            Assert.Equal(0, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Client.Calls);
            release.Set();
            var outcome = await producer;
            if (operation is "replace" or "enabled" or "remove")
                Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, outcome.Error);
            Assert.Equal(1, fixture.Storage.Reads);
            Assert.Equal(0, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(0, fixture.Client.Calls);
            Assert.Equal(FirstKey, ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).ApiKey);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producer is null ? [] : [producer], release.Set, observationFailure);
        }
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("enabled")]
    [InlineData("remove")]
    [InlineData("clear")]
    [InlineData("refresh")]
    public async Task OriginalInvocationIncludesNativeReturnNotificationAndFinalizationAfterObserverCancellation(string operation)
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
        var work = new OriginalOperationWork();
        var service = new LiveExchangeRateService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var entered = Signal();
        var notified = false;
        using var release = new ManualResetEventSlim();
        using var observerCancellation = new CancellationTokenSource();
        Task<LiveExchangeRateStatusDto>? producer = null;
        Exception? observationFailure = null;
        try
        {
            await service.GetStatusAsync();
            fixture.Storage.BeforeSet = (_, _) => { entered.TrySetResult(); release.Wait(); return Task.CompletedTask; };
            fixture.Storage.BeforeRemove = () => { entered.TrySetResult(); release.Wait(); };
            service.ConfigurationStateChanged += (_, _) => { notified = true; throw new InvalidOperationException("optional observer"); };
            ILiveExchangeRateOriginalOperations original = service;
            producer = operation switch
            {
                "replace" => original.BeginReplaceApiKeyAsync(SecondKey),
                "enabled" => original.BeginSetEnabledAsync(false),
                "remove" => original.BeginRemoveApiKeyAsync(),
                "clear" => original.BeginClearLocalConfigurationAsync(),
                _ => original.BeginRefreshAsync(),
            };
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, producer));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var observer = producer.WaitAsync(observerCancellation.Token);
            observerCancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observer);
            Assert.False(producer.IsCompleted);
            Assert.False(notified);
            release.Set();
            var actual = await producer;
            Assert.True(notified);
            Assert.False(actual.IsRefreshing);
            Assert.True(actual.IsConfigurationLoaded);
            Assert.Equal(operation == "clear" ? 1 : 0, fixture.Storage.Removals);
            Assert.Equal(operation == "clear" ? 0 : 1, fixture.Storage.Writes);
            if (operation == "clear") Assert.False(fixture.Storage.Values.ContainsKey(StorageKey));
            else
            {
                var persisted = ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]);
                Assert.Equal(operation == "replace" ? SecondKey : operation == "remove" ? null : FirstKey, persisted.ApiKey);
                Assert.Equal(operation is "replace" or "refresh", persisted.Enabled);
                if (operation == "refresh") Assert.Equal(InitialTime.AddHours(-2), persisted.Snapshot!.AsOfUtc);
            }
            Assert.DoesNotContain(FirstKey, actual.ToString());
            Assert.DoesNotContain(SecondKey, actual.ToString());
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producer is null ? [] : [producer], release.Set, observationFailure);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalRefreshBorrowersJoinOneActualHttpChildAndKeepInvalidationPolicy(bool invalidate)
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
        var work = new OriginalOperationWork();
        var service = new LiveExchangeRateService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var entered = Signal();
        var response = Signal<ExchangeRateApiResultDto>();
        fixture.Client.Fetch = (_, _, _) => { entered.TrySetResult(); return response.Task; };
        using var observerCancellation = new CancellationTokenSource();
        var producers = new List<Task>();
        Exception? observationFailure = null;
        try
        {
            await service.GetStatusAsync();
            var first = service.BeginRefreshAsync(); producers.Add(first);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var second = service.BeginRefreshAsync(); producers.Add(second);
            var observer = second.WaitAsync(observerCancellation.Token);
            observerCancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observer);
            Assert.False(first.IsCompleted); Assert.False(second.IsCompleted);
            Assert.Equal(1, fixture.Client.Calls);
            if (invalidate) fixture.Coordinator.InvalidateLifecycle();
            response.TrySetResult(Success(InitialTime));
            var outcomes = await Task.WhenAll(first, second);
            Assert.Equal(invalidate ? 0 : 1, fixture.Storage.Writes);
            Assert.All(outcomes, status => Assert.Equal(!invalidate, status.IsConfigurationLoaded));
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, first));
            Assert.Contains(work.Snapshot(), task => ReferenceEquals(task, second));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers,
                () => response.TrySetResult(Success(InitialTime)), observationFailure);
        }
    }

    [Theory]
    [InlineData("closing")]
    [InlineData("capacity")]
    [InlineData("cancelled")]
    [InlineData("setup")]
    public async Task OriginalInvocationNoChildRefusalRetainsItsOriginalFailure(string refusal)
    {
        var fixture = new Fixture();
        var work = new OriginalOperationWork(refusal == "capacity" ? 1 : AppWorkLifetime.DefaultCapacity);
        var setupFailure = new InvalidOperationException("original timer setup");
        var time = refusal == "setup" ? (TimeProvider)new OriginalOperationSetupTimeProvider(setupFailure) : fixture.Time;
        var service = new LiveExchangeRateService(fixture.Storage, fixture.Client, time, fixture.Coordinator, work);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Task? producer = null;
        Exception? observationFailure = null;
        Exception? expectedProducerFailure = null;
        try
        {
            if (refusal == "closing") _ = work.CloseAdmission();
            if (refusal == "cancelled")
                Assert.ThrowsAny<OperationCanceledException>(() => { _ = service.BeginClearLocalConfigurationAsync(cancelled.Token); });
            else
            {
                producer = service.BeginClearLocalConfigurationAsync();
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
    public async Task OriginalSafeDtoStillDistinguishesInvalidNoOpDisabledNotConfiguredAndNativeFailure()
    {
        var fixture = new Fixture();
        var work = new OriginalOperationWork();
        var service = new LiveExchangeRateService(fixture.Storage, fixture.Client, fixture.Time, fixture.Coordinator, work);
        var producers = new List<Task>();
        Exception? observationFailure = null;
        async Task<LiveExchangeRateStatusDto> Join(Task<LiveExchangeRateStatusDto> task)
        { producers.Add(task); return await task; }
        try
        {
            Assert.Equal(LiveExchangeRateError.InvalidKey, (await Join(service.BeginReplaceApiKeyAsync("invalid"))).Error);
            Assert.Equal(LiveExchangeRateError.Disabled, (await Join(service.BeginRefreshAsync())).Error);
            await Join(service.BeginSetEnabledAsync(true));
            Assert.Equal(LiveExchangeRateError.NotConfigured, (await Join(service.BeginRefreshAsync())).Error);
            await Join(service.BeginReplaceApiKeyAsync(FirstKey));
            var writes = fixture.Storage.Writes;
            await Join(service.BeginReplaceApiKeyAsync(FirstKey));
            await Join(service.BeginSetEnabledAsync(true));
            Assert.Equal(writes, fixture.Storage.Writes); Assert.Equal(0, fixture.Client.Calls);
            fixture.Storage.FailWrites = true;
            var failed = await Join(service.BeginClearLocalConfigurationAsync());
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, failed.Error);
            Assert.DoesNotContain(FirstKey, failed.ToString());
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
        while (true)
        {
            var found = false;
            foreach (var producer in producers)
                if (joined.Add(producer))
                {
                    found = true;
                    try { await producer.ConfigureAwait(false); } catch (Exception failure) { Retain(failure); }
                }
            foreach (var producer in work.Snapshot())
                if (joined.Add(producer))
                {
                    found = true;
                    try { await producer.ConfigureAwait(false); } catch (Exception failure) { Retain(failure); }
                }
            if (!found) break;
        }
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
    public void CachedStatus_UnknownConfigurationNeverStartsProtectedStorageOrHttp()
    {
        var fixture = new Fixture();

        var status = fixture.Service.GetCachedStatus();

        Assert.False(status.IsConfigurationLoaded);
        Assert.False(status.CanUseForCurrentValuation);
        Assert.Equal(LiveExchangeRateError.ConfigurationLoading, status.Error);
        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task SynchronouslyBlockedProtectedRead_SharesOneWorkerAndBoundsOnlyCallerWaits()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        Exception? expectedProducerFailure = null;
        using var release = new ManualResetEventSlim();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            fixture.Seed(Snapshot(InitialTime));
            var entered = Signal();
            var invocationReturned = Signal();
            var completed = Signal();
            fixture.Storage.BeforeGet = () => { entered.TrySetResult(); release.Wait(); };
            fixture.Service.ConfigurationStateChanged += (_, _) => throw new InvalidOperationException("Synthetic optional observer.");
            fixture.Service.ConfigurationStateChanged += (_, _) =>
            {
                if (fixture.Service.GetCachedStatus().IsConfigurationLoaded) completed.TrySetResult();
            };
            // The probe distinguishes returning an incomplete Task from blocking inside GetAsync.
            var first = Retain(Task.Run(async () =>
            {
                var pending = Retain(fixture.Service.GetStatusAsync());
                invocationReturned.TrySetResult();
                return await pending;
            }));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await invocationReturned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancellation = new CancellationTokenSource();
            var cancelled = Retain(fixture.Service.GetStatusAsync(cancellation.Token));
            var joined = Enumerable.Range(0, 8).Select(_ => Retain(fixture.Service.GetStatusAsync())).ToArray();
            var replacement = Retain(fixture.Service.ReplaceApiKeyAsync(SecondKey));
            var disable = Retain(fixture.Service.SetEnabledAsync(false));
            var refresh = Retain(fixture.Service.RefreshAsync());
            var clear = Retain(fixture.Service.ClearLocalConfigurationAsync());
            cancellation.Cancel();
            expectedProducerFailure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            var statuses = await Task.WhenAll(joined.Append(first)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.All(statuses, status =>
            {
                Assert.False(status.IsConfigurationLoaded);
                Assert.False(status.CanUseForCurrentValuation);
                Assert.Equal(LiveExchangeRateError.ConfigurationLoading, status.Error);
            });
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, (await replacement).Error);
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, (await disable).Error);
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, (await clear).Error);
            Assert.False((await refresh).IsConfigurationLoaded);
            Assert.Equal(1, fixture.Storage.Reads);
            Assert.Equal(0, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(0, fixture.Client.Calls);
            Assert.False(completed.Task.IsCompleted);
            release.Set();
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            var recovered = fixture.Service.GetCachedStatus();
            Assert.True(recovered.IsConfigurationLoaded);
            Assert.True(recovered.Enabled);
            Assert.True(recovered.CanUseForCurrentValuation);
            Assert.Equal(LiveExchangeRateError.None, recovered.Error);
            Assert.Equal(FirstKey, ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).ApiKey);
            Assert.Equal(1, fixture.Storage.Reads);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, release.Set, observationFailure, expectedProducerFailure);
        }
    }

    [Fact]
    public async Task LifecycleChangeDuringProtectedRead_RejectsLateStateAndAllowsCurrentGenerationReload()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        using var release = new ManualResetEventSlim();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            fixture.Seed(Snapshot(InitialTime));
            var entered = Signal();
            var returned = Signal();
            var completed = Signal();
            fixture.Storage.BeforeGet = () => { entered.TrySetResult(); release.Wait(); };
            fixture.Service.ConfigurationStateChanged += (_, _) => completed.TrySetResult();
            var first = Retain(Task.Run(async () =>
            {
                var pending = Retain(fixture.Service.GetStatusAsync());
                returned.TrySetResult();
                return await pending;
            }));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Coordinator.InvalidateLifecycle();
            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.False((await first.WaitAsync(TimeSpan.FromSeconds(5))).IsConfigurationLoaded);
            release.Set();
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());
            var rejected = fixture.Service.GetCachedStatus();
            Assert.False(rejected.IsConfigurationLoaded);
            Assert.False(rejected.CanUseForCurrentValuation);
            Assert.Equal(LiveExchangeRateError.ConfigurationLoading, rejected.Error);
            Assert.Null(rejected.RetryAfterUtc);
            Assert.Equal(1, fixture.Storage.Reads);

            fixture.Storage.BeforeGet = null;
            var recovered = await Retain(fixture.Service.GetStatusAsync());

            Assert.True(recovered.IsConfigurationLoaded);
            Assert.True(recovered.HasApiKey);
            Assert.Equal(2, fixture.Storage.Reads);
            Assert.Equal(0, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, release.Set, observationFailure);
        }
    }

    [Fact]
    public async Task ProtectedReadFailure_UsesRetryBudgetWithoutInventingAnAbsentConfiguration()
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime));
        fixture.Storage.FailReads = true;

        var failed = await fixture.Service.GetStatusAsync();
        fixture.Storage.FailReads = false;
        var stillUnavailable = await fixture.Service.GetStatusAsync();

        Assert.False(failed.IsConfigurationLoaded);
        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, failed.Error);
        Assert.Equal(InitialTime.AddMinutes(5), failed.RetryAfterUtc);
        Assert.False(stillUnavailable.IsConfigurationLoaded);
        Assert.Equal(1, fixture.Storage.Reads);
        fixture.Time.Advance(TimeSpan.FromMinutes(5));
        var recovered = await fixture.Service.GetStatusAsync();
        Assert.True(recovered.IsConfigurationLoaded);
        Assert.True(recovered.HasApiKey);
        Assert.Equal(2, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task LoadedConfiguration_IsImmediatelyUnqualifiedWhenTheLocalLifecycleChanges()
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime));
        Assert.True((await fixture.Service.GetStatusAsync()).CanUseForCurrentValuation);

        fixture.Coordinator.InvalidateLifecycle();
        var unknown = fixture.Service.GetCachedStatus();

        Assert.False(unknown.IsConfigurationLoaded);
        Assert.False(unknown.CanUseForCurrentValuation);
        Assert.Equal(LiveExchangeRateError.ConfigurationLoading, unknown.Error);
        Assert.Equal(1, fixture.Storage.Reads);
        Assert.True((await fixture.Service.GetStatusAsync()).CanUseForCurrentValuation);
        Assert.Equal(2, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearConfiguration_QualifiesActualEraseWhetherTheItemExistsOrIsAlreadyAbsent(bool exists)
    {
        var fixture = new Fixture();
        if (exists) fixture.Seed(Snapshot(InitialTime));

        var cleared = await fixture.Service.ClearLocalConfigurationAsync();

        Assert.True(cleared.IsConfigurationLoaded);
        Assert.Equal(LiveExchangeRateError.None, cleared.Error);
        Assert.False(cleared.Enabled);
        Assert.False(cleared.HasApiKey);
        Assert.False(cleared.HasCachedRates);
        Assert.False(fixture.Storage.Values.ContainsKey(StorageKey));
        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(1, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Theory]
    [InlineData("disable", false)]
    [InlineData("clear", false)]
    [InlineData("refresh", false)]
    [InlineData("disable", true)]
    [InlineData("clear", true)]
    [InlineData("refresh", true)]
    public async Task EnteredProtectedWorkFromOldGeneration_RequiresReloadOfActualPersistedTruth(
        string operation, bool fail)
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        using var release = new ManualResetEventSlim();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
            await Retain(fixture.Service.GetStatusAsync());
            var entered = Signal();
            var returned = Signal();
            var settled = Signal();
            void BlockNativeWork()
            {
                entered.TrySetResult();
                release.Wait();
                if (fail) throw new IOException("Synthetic protected operation failure.");
            }
            fixture.Storage.BeforeSet = (_, _) => { BlockNativeWork(); return Task.CompletedTask; };
            fixture.Storage.BeforeRemove = BlockNativeWork;
            fixture.Service.ConfigurationStateChanged += (_, _) =>
            {
                if (!fixture.Service.GetCachedStatus().IsConfigurationLoaded) settled.TrySetResult();
            };
            var request = Retain(Task.Run(async () =>
            {
                var pending = operation switch
                {
                    "disable" => Retain(fixture.Service.SetEnabledAsync(false)),
                    "clear" => Retain(fixture.Service.ClearLocalConfigurationAsync()),
                    _ => Retain(fixture.Service.RefreshAsync()),
                };
                returned.TrySetResult();
                return await pending;
            }));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Coordinator.InvalidateLifecycle();
            release.Set();
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await request.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());
            Assert.False(fixture.Service.GetCachedStatus().IsConfigurationLoaded);
            Assert.Equal(!fail && operation != "clear" ? 1 : 0, fixture.Storage.Writes);
            Assert.Equal(!fail && operation == "clear" ? 1 : 0, fixture.Storage.Removals);
            fixture.Storage.BeforeSet = null;
            fixture.Storage.BeforeRemove = null;

            var reloaded = await Retain(fixture.Service.GetStatusAsync());

            Assert.True(reloaded.IsConfigurationLoaded);
            Assert.Equal(fail || operation == "refresh", reloaded.Enabled);
            Assert.Equal(fail || operation != "clear", reloaded.HasApiKey);
            Assert.Equal(fail || operation != "clear", reloaded.HasCachedRates);
            Assert.Equal(2, fixture.Storage.Reads);
            Assert.Equal(operation == "refresh" ? 1 : 0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, release.Set, observationFailure);
        }
    }

    [Fact]
    public async Task EnteredNativeWrite_OutlivesCallerButKeepsItsGateAndPublishesActualCompletion()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        using var release = new ManualResetEventSlim();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            fixture.Seed(Snapshot(InitialTime));
            await Retain(fixture.Service.GetStatusAsync());
            var entered = Signal();
            var returned = Signal();
            var committed = Signal();
            fixture.Storage.BeforeSet = (_, _) => { entered.TrySetResult(); release.Wait(); return Task.CompletedTask; };
            fixture.Service.ConfigurationStateChanged += (_, _) =>
            {
                if (!fixture.Service.GetCachedStatus().Enabled) committed.TrySetResult();
            };
            var disable = Retain(Task.Run(async () =>
            {
                var pending = Retain(fixture.Service.SetEnabledAsync(false));
                returned.TrySetResult();
                return await pending;
            }));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            var timedOut = await disable.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, timedOut.Error);
            Assert.True(timedOut.Enabled);
            Assert.True(timedOut.IsConfigurationLoaded);

            var queuedClear = Retain(fixture.Service.ClearLocalConfigurationAsync());
            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable,
                (await queuedClear.WaitAsync(TimeSpan.FromSeconds(5))).Error);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(0, fixture.Storage.Writes);
            Assert.False(committed.Task.IsCompleted);
            release.Set();
            await committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await disable.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            var actual = fixture.Service.GetCachedStatus();
            Assert.True(actual.IsConfigurationLoaded);
            Assert.False(actual.Enabled);
            Assert.True(actual.HasApiKey);
            Assert.Equal(1, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.False(ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).Enabled);
            Assert.Equal(0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, release.Set, observationFailure);
        }
    }

    [Fact]
    public async Task BlockedRefreshPersistence_BoundsJoinedCallersAndPublishesOnlyTheActualLateTable()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        using var release = new ManualResetEventSlim();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            var previous = Snapshot(InitialTime.AddDays(-2));
            fixture.Seed(previous);
            await Retain(fixture.Service.GetStatusAsync());
            var entered = Signal();
            var returned = Signal();
            var committed = Signal();
            fixture.Storage.BeforeSet = (_, _) => { entered.TrySetResult(); release.Wait(); return Task.CompletedTask; };
            fixture.Service.ConfigurationStateChanged += (_, _) =>
            {
                var status = fixture.Service.GetCachedStatus();
                if (status.AsOfUtc == InitialTime.AddHours(-2) && !status.IsRefreshing) committed.TrySetResult();
            };
            var first = Retain(Task.Run(async () =>
            {
                var pending = Retain(fixture.Service.RefreshAsync());
                returned.TrySetResult();
                return await pending;
            }));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var joined = Enumerable.Range(0, 4).Select(_ => Retain(fixture.Service.RefreshAsync())).ToArray();
            fixture.Time.Advance(TimeSpan.FromSeconds(18));
            var statuses = await Task.WhenAll(joined.Append(first)).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.All(statuses, status =>
            {
                Assert.Equal(LiveExchangeRateError.TimedOut, status.Error);
                Assert.True(status.IsRefreshing);
                Assert.True(status.CanUseForCurrentValuation);
                Assert.Equal(previous.AsOfUtc, status.AsOfUtc);
                Assert.Equal(previous.Quotes.ToArray(), status.Quotes.ToArray());
            });
            var queuedClear = Retain(fixture.Service.ClearLocalConfigurationAsync());
            fixture.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable,
                (await queuedClear.WaitAsync(TimeSpan.FromSeconds(5))).Error);
            Assert.Equal(1, fixture.Client.Calls);
            Assert.Equal(0, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.False(committed.Task.IsCompleted);
            Assert.Equal(previous.AsOfUtc,
                ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).Snapshot!.AsOfUtc);
            release.Set();
            await committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            var actual = fixture.Service.GetCachedStatus();
            Assert.True(actual.IsConfigurationLoaded);
            Assert.Equal(LiveExchangeRateError.None, actual.Error);
            Assert.False(actual.IsRefreshing);
            Assert.Equal(InitialTime.AddHours(-2), actual.AsOfUtc);
            Assert.Equal(1, fixture.Storage.Writes);
            Assert.Equal(0, fixture.Storage.Removals);
            Assert.Equal(1, fixture.Client.Calls);
            Assert.Equal(actual.AsOfUtc,
                ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).Snapshot!.AsOfUtc);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, release.Set, observationFailure);
        }
    }

    [Fact]
    public async Task DefaultAndCredentialConfiguration_NeverStartHttpOrExposeTheKey()
    {
        var fixture = new Fixture();
        var initial = await fixture.Service.GetStatusAsync();
        Assert.False(initial.Enabled);
        Assert.False(initial.HasApiKey);
        Assert.False(initial.HasCachedRates);
        Assert.Equal(LiveExchangeRateKeyValidationState.NotConfigured, initial.KeyValidationState);
        Assert.Equal(LiveExchangeRateError.Disabled, (await fixture.Service.RefreshAsync()).Error);

        var stored = await fixture.Service.ReplaceApiKeyAsync("  " + FirstKey + "  ");
        Assert.True(stored.HasApiKey);
        Assert.False(stored.Enabled);
        Assert.Equal(LiveExchangeRateKeyValidationState.Pending, stored.KeyValidationState);
        Assert.DoesNotContain(FirstKey, stored.ToString());
        await fixture.Service.ReplaceApiKeyAsync(FirstKey);
        Assert.Equal(1, fixture.Storage.Writes);
        await fixture.Service.SetEnabledAsync(true);
        Assert.Equal(0, fixture.Client.Calls);
        var persisted = ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]);
        Assert.Equal(1, persisted.Version);
        Assert.Equal(FirstKey, persisted.ApiKey);
        Assert.True(persisted.Enabled);
        Assert.Equal(LiveExchangeRateKeyValidationState.Pending, persisted.Validation);
    }

    [Fact]
    public async Task EnabledWithoutAKey_ReturnsConfigurationErrorWithoutHttp()
    {
        var fixture = new Fixture();
        await fixture.Service.SetEnabledAsync(true);

        var result = await fixture.Service.RefreshAsync();

        Assert.Equal(LiveExchangeRateError.NotConfigured, result.Error);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task ConcurrentRefreshes_ShareOneRequestAndDoNotHoldTheLocalDataGate()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        var response = Signal<ExchangeRateApiResultDto>();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            var entered = Signal();
            fixture.Client.Fetch = (_, key, _) =>
            {
                Assert.Equal(FirstKey, key);
                entered.TrySetResult();
                return response.Task;
            };
            var configured = fixture.ConfigureAsync(); producers.Enqueue(configured);
            await configured;
            await using var localDataLease = await fixture.Coordinator.EnterAsync();
            var first = Retain(fixture.Service.RefreshAsync());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var joined = Enumerable.Range(0, 12).Select(_ => Retain(fixture.Service.RefreshAsync())).ToArray();

            var whilePending = await Retain(fixture.Service.GetStatusAsync()).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(whilePending.IsRefreshing);
            Assert.Equal(1, fixture.Client.Calls);
            response.TrySetResult(Success(fixture.Time.GetUtcNow()));
            var results = await Task.WhenAll(joined.Append(first)).WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            Assert.All(results, result =>
            {
                Assert.Equal(LiveExchangeRateError.None, result.Error);
                Assert.Equal(LiveExchangeRateKeyValidationState.Validated, result.KeyValidationState);
                Assert.True(result.CanUseForCurrentValuation);
                Assert.False(result.IsRefreshing);
            });
            Assert.Equal(1, fixture.Client.Calls);
            var restarted = fixture.Restart();
            var persisted = await Retain(restarted.GetStatusAsync());
            Assert.Equal(results[0].Quotes.ToArray(), persisted.Quotes.ToArray());
            Assert.Equal(results[0].AsOfUtc, persisted.AsOfUtc);
            Assert.Equal(LiveExchangeRateKeyValidationState.Validated, persisted.KeyValidationState);
            Assert.Equal(1, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => response.TrySetResult(Success(InitialTime)), observationFailure);
        }
    }

    [Fact]
    public async Task ValidatedFreshTable_IsReusedUntilTheProvidersNextUpdate()
    {
        var fixture = new Fixture();
        await fixture.ConfigureAsync();
        var first = await fixture.Service.RefreshAsync();
        var writes = fixture.Storage.Writes;
        fixture.Time.Advance(TimeSpan.FromHours(20));
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => fixture.Service.RefreshAsync()));
        Assert.Equal(1, fixture.Client.Calls);
        Assert.Equal(writes, fixture.Storage.Writes);

        fixture.Time.Set(first.NextUpdateUtc!.Value);
        var due = await fixture.Service.RefreshAsync();

        Assert.Equal(2, fixture.Client.Calls);
        Assert.False(due.IsStale);
        Assert.Equal(fixture.Time.GetUtcNow().AddHours(-2), due.AsOfUtc);
        Assert.Equal(fixture.Time.GetUtcNow(), due.LastFetchUtc);
    }

    [Theory]
    [InlineData(LiveExchangeRateError.NetworkUnavailable, 5)]
    [InlineData(LiveExchangeRateError.QuotaReached, 1440)]
    [InlineData(LiveExchangeRateError.InvalidKey, 1440)]
    [InlineData(LiveExchangeRateError.InactiveAccount, 1440)]
    [InlineData(LiveExchangeRateError.MalformedRequest, 1440)]
    [InlineData(LiveExchangeRateError.UnsupportedCurrency, 1440)]
    public async Task FailedRefresh_RetainsDatedLastGoodTableAndBoundsRepeatCalls(LiveExchangeRateError error, int backoffMinutes)
    {
        var fixture = new Fixture();
        var snapshot = Snapshot(InitialTime.AddDays(-2));
        fixture.Seed(snapshot);
        fixture.Client.Fetch = (_, _, _) => Task.FromResult(new ExchangeRateApiResultDto(null, error));

        var result = await fixture.Service.RefreshAsync();

        Assert.Equal(error, result.Error);
        Assert.True(result.IsStale);
        Assert.True(result.CanUseForCurrentValuation);
        Assert.Equal(snapshot.AsOfUtc, result.AsOfUtc);
        Assert.Equal(snapshot.FetchedAtUtc, result.LastFetchUtc);
        Assert.Equal(snapshot.Quotes.ToArray(), result.Quotes.ToArray());
        Assert.Equal(InitialTime.AddMinutes(backoffMinutes), result.RetryAfterUtc);
        Assert.Equal(error is LiveExchangeRateError.InvalidKey or LiveExchangeRateError.InactiveAccount
            ? LiveExchangeRateKeyValidationState.Rejected : LiveExchangeRateKeyValidationState.Validated,
            result.KeyValidationState);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => fixture.Service.RefreshAsync()));
        Assert.Equal(1, fixture.Client.Calls);
        fixture.Time.Advance(TimeSpan.FromMinutes(backoffMinutes));
        await fixture.Service.RefreshAsync();
        Assert.Equal(2, fixture.Client.Calls);
    }

    [Fact]
    public async Task RepeatedTransientFailures_PersistExponentialBackoffWithASixHourCapAndResetOnSuccess()
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
        fixture.Client.Fetch = (_, _, _) => Task.FromResult(new ExchangeRateApiResultDto(null, LiveExchangeRateError.TimedOut));
        var service = fixture.Service;
        for (var failure = 0; failure < 9; failure++)
        {
            var before = fixture.Time.GetUtcNow();
            var failed = await service.RefreshAsync();
            Assert.Equal(failure + 1, fixture.Client.Calls);
            Assert.Equal(before.AddMinutes(Math.Min(5 * (1 << Math.Min(failure, 7)), 360)), failed.RetryAfterUtc);
            var saved = ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]);
            Assert.Equal(failure + 1, saved.ConsecutiveFailures);
            await service.RefreshAsync();
            Assert.Equal(failure + 1, fixture.Client.Calls);
            fixture.Time.Set(failed.RetryAfterUtc!.Value);
            service = fixture.Restart(); // A process restart cannot bypass the retry budget.
        }

        fixture.Client.Fetch = (_, _, _) => Task.FromResult(Success(fixture.Time.GetUtcNow()));
        var recovered = await service.RefreshAsync();
        Assert.Equal(LiveExchangeRateError.None, recovered.Error);
        Assert.Null(recovered.RetryAfterUtc);
        Assert.Equal(0, ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).ConsecutiveFailures);
    }

    [Fact]
    public async Task RepeatingTheSameEnabledStateOrKey_CannotResetTheQuotaRetryBudget()
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
        fixture.Client.Fetch = (_, _, _) => Task.FromResult(new ExchangeRateApiResultDto(null, LiveExchangeRateError.QuotaReached));
        var failed = await fixture.Service.RefreshAsync();
        var writes = fixture.Storage.Writes;

        var enabled = await fixture.Service.SetEnabledAsync(true);
        var sameKey = await fixture.Service.ReplaceApiKeyAsync(FirstKey);
        await fixture.Service.RefreshAsync();

        Assert.Equal(failed.RetryAfterUtc, enabled.RetryAfterUtc);
        Assert.Equal(failed.RetryAfterUtc, sameKey.RetryAfterUtc);
        Assert.Equal(writes, fixture.Storage.Writes);
        Assert.Equal(1, fixture.Client.Calls);
        Assert.Equal(1, ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).ConsecutiveFailures);

        await fixture.Service.SetEnabledAsync(false);
        var reenabled = await fixture.Service.SetEnabledAsync(true);
        Assert.Null(reenabled.RetryAfterUtc);
        Assert.Equal(0, ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).ConsecutiveFailures);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestConfigurationIntent_IsAppliedEvenWhenItMatchesStateBeforeAPendingWrite(bool changeKey)
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        var release = Signal();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            var configured = fixture.ConfigureAsync(); producers.Enqueue(configured);
            await configured;
            var entered = Signal();
            var pendingWrites = 0;
            fixture.Storage.BeforeSet = async (_, _) =>
            {
                if (Interlocked.Increment(ref pendingWrites) != 1) return;
                entered.SetResult();
                await release.Task;
            };
            var first = changeKey ? Retain(fixture.Service.ReplaceApiKeyAsync(SecondKey)) : Retain(fixture.Service.SetEnabledAsync(false));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var latest = changeKey ? Retain(fixture.Service.ReplaceApiKeyAsync(FirstKey)) : Retain(fixture.Service.SetEnabledAsync(true));

            release.TrySetResult();
            await Task.WhenAll(first, latest).WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            var saved = ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]);
            Assert.Equal(FirstKey, saved.ApiKey);
            Assert.True(saved.Enabled);
            Assert.Equal(2, pendingWrites);
            Assert.Equal(0, fixture.Client.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => release.TrySetResult(), observationFailure);
        }
    }

    [Fact]
    public async Task ReplacingAKey_RetainsPublicCacheButRequiresTheNewKeysOwnValidation()
    {
        var fixture = new Fixture();
        var snapshot = Snapshot(InitialTime);
        fixture.Seed(snapshot);
        Assert.False((await fixture.Service.RefreshAsync()).IsStale);
        Assert.Equal(0, fixture.Client.Calls);

        var replacement = await fixture.Service.ReplaceApiKeyAsync(SecondKey);

        Assert.Equal(LiveExchangeRateKeyValidationState.Pending, replacement.KeyValidationState);
        Assert.Equal(snapshot.Quotes.ToArray(), replacement.Quotes.ToArray());
        Assert.Equal(0, fixture.Client.Calls);
        fixture.Client.Fetch = (_, key, _) =>
        {
            Assert.Equal(SecondKey, key);
            return Task.FromResult(new ExchangeRateApiResultDto(null, LiveExchangeRateError.InvalidKey));
        };
        var rejected = await fixture.Service.RefreshAsync();
        Assert.Equal(1, fixture.Client.Calls);
        Assert.Equal(LiveExchangeRateKeyValidationState.Rejected, rejected.KeyValidationState);
        Assert.Equal(LiveExchangeRateError.InvalidKey, rejected.Error);
        Assert.Equal(snapshot.AsOfUtc, rejected.AsOfUtc);
        Assert.Equal(snapshot.Quotes.ToArray(), rejected.Quotes.ToArray());
        Assert.DoesNotContain(SecondKey, rejected.ToString());
    }

    [Fact]
    public async Task ReplacingAKeyDuringHttp_CancelsAndDoesNotJoinTheOldKeysRequest()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        var firstResponse = Signal<ExchangeRateApiResultDto>();
        var secondResponse = Signal<ExchangeRateApiResultDto>();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            var firstEntered = Signal();
            var secondEntered = Signal();
            CancellationToken firstToken = default;
            fixture.Client.Fetch = (call, key, ct) =>
            {
                if (call == 1)
                {
                    Assert.Equal(FirstKey, key);
                    firstToken = ct;
                    firstEntered.SetResult();
                    return firstResponse.Task; // Deliberately ignores cancellation to exercise stale-result rejection.
                }
                Assert.Equal(SecondKey, key);
                secondEntered.SetResult();
                return secondResponse.Task;
            };
            var configured = fixture.ConfigureAsync(); producers.Enqueue(configured);
            await configured;
            var oldRequest = Retain(fixture.Service.RefreshAsync());
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await Retain(fixture.Service.ReplaceApiKeyAsync(SecondKey));
            Assert.True(firstToken.IsCancellationRequested);
            var currentRequest = Retain(fixture.Service.RefreshAsync());
            await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            firstResponse.TrySetResult(Success(InitialTime.AddDays(-1)));
            var oldResult = await oldRequest.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(oldResult.IsRefreshing);
            Assert.False(oldResult.HasCachedRates);
            secondResponse.TrySetResult(Success(InitialTime));
            var current = await currentRequest.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            Assert.Equal(2, fixture.Client.Calls);
            Assert.False(current.IsRefreshing);
            Assert.Equal(LiveExchangeRateKeyValidationState.Validated, current.KeyValidationState);
            Assert.Equal(InitialTime.AddHours(-2), current.AsOfUtc);
            Assert.Equal(SecondKey, ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).ApiKey);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => { firstResponse.TrySetResult(Success(InitialTime.AddDays(-1))); secondResponse.TrySetResult(Success(InitialTime)); }, observationFailure);
        }
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("remove-key")]
    [InlineData("clear")]
    public async Task ConfigurationMutation_InvalidatesInFlightHttpBeforeItCanRecreateState(string mutation)
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        var response = Signal<ExchangeRateApiResultDto>();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            var oldSnapshot = Snapshot(InitialTime.AddDays(-2));
            fixture.Seed(oldSnapshot);
            var entered = Signal();
            CancellationToken requestToken = default;
            fixture.Client.Fetch = (_, _, ct) =>
            {
                requestToken = ct;
                entered.SetResult();
                return response.Task;
            };
            var request = Retain(fixture.Service.RefreshAsync());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var changed = mutation switch
            {
                "disable" => await Retain(fixture.Service.SetEnabledAsync(false)),
                "remove-key" => await Retain(fixture.Service.RemoveApiKeyAsync()),
                _ => await Retain(fixture.Service.ClearLocalConfigurationAsync()),
            };
            Assert.True(requestToken.IsCancellationRequested);
            var writes = fixture.Storage.Writes;
            response.TrySetResult(Success(InitialTime));
            await request.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());
            var result = await Retain(fixture.Restart().GetStatusAsync());

            Assert.False(changed.Enabled);
            Assert.False(result.Enabled);
            Assert.False(result.CanUseForCurrentValuation);
            Assert.Equal(writes, fixture.Storage.Writes);
            Assert.Equal(mutation == "disable", result.HasApiKey);
            Assert.Equal(mutation != "clear", result.HasCachedRates);
            if (mutation != "clear") Assert.Equal(oldSnapshot.AsOfUtc, result.AsOfUtc);
            if (mutation == "clear") Assert.False(fixture.Storage.Values.ContainsKey(StorageKey));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => response.TrySetResult(Success(InitialTime)), observationFailure);
        }
    }

    [Fact]
    public async Task LifecycleGenerationChange_RejectsALateResponseBeforeProtectedStorageWrite()
    {
        var work = new OriginalOperationWork();
        var fixture = new Fixture(work);
        var producers = new ConcurrentQueue<Task>();
        Exception? observationFailure = null;
        var response = Signal<ExchangeRateApiResultDto>();
        Task<LiveExchangeRateStatusDto> Retain(Task<LiveExchangeRateStatusDto> task)
        { producers.Enqueue(task); return task; }
        try
        {
            var configured = fixture.ConfigureAsync(); producers.Enqueue(configured);
            await configured;
            var entered = Signal();
            fixture.Client.Fetch = (_, _, _) => { entered.SetResult(); return response.Task; };
            var request = Retain(fixture.Service.RefreshAsync());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var writes = fixture.Storage.Writes;

            fixture.Coordinator.InvalidateLifecycle();
            response.TrySetResult(Success(InitialTime));
            var result = await request.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.WhenAll(work.Snapshot());

            Assert.False(result.HasCachedRates);
            Assert.False(result.IsRefreshing);
            Assert.False(result.IsConfigurationLoaded);
            Assert.Equal(LiveExchangeRateError.ConfigurationLoading, result.Error);
            Assert.Equal(LiveExchangeRateKeyValidationState.Pending,
                ExchangeRateApiConfigurationSerializer.Deserialize(fixture.Storage.Values[StorageKey]).Validation);
            Assert.Equal(writes, fixture.Storage.Writes);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            await SettleOriginalOperationCaseAsync(work, producers, () => response.TrySetResult(Success(InitialTime)), observationFailure);
        }
    }

    [Theory]
    [InlineData("incomplete")]
    [InlineData("duplicate")]
    [InlineData("regressed")]
    [InlineData("future")]
    [InlineData("expired")]
    [InlineData("tiny-quote")]
    [InlineData("oversized-quote")]
    [InlineData("loading-error")]
    public async Task UnusableClientSnapshot_PreservesThePreviousCompleteCache(string kind)
    {
        var fixture = new Fixture();
        var previous = Snapshot(InitialTime.AddDays(-2));
        fixture.Seed(previous);
        var next = Snapshot(InitialTime);
        next = kind switch
        {
            "incomplete" => next with { Quotes = [new(Currency.USD, 80m)] },
            "duplicate" => next with { Quotes = [new(Currency.USD, 80m), new(Currency.USD, 80m), new(Currency.GBP, 90m), new(Currency.AED, 20m), new(Currency.SGD, 60m)] },
            "regressed" => Snapshot(InitialTime.AddDays(-3)) with { NextUpdateUtc = InitialTime.AddHours(2) },
            "future" => next with { AsOfUtc = InitialTime.AddMinutes(6) },
            "tiny-quote" => next with { Quotes = next.Quotes.SetItem(0, new(Currency.USD, 0.0000001m)) },
            "oversized-quote" => next with { Quotes = next.Quotes.SetItem(0, new(Currency.USD, 1_000_001m)) },
            _ => next with { NextUpdateUtc = InitialTime },
        };
        fixture.Client.Fetch = (_, _, _) => Task.FromResult(new ExchangeRateApiResultDto(next,
            kind == "loading-error" ? LiveExchangeRateError.ConfigurationLoading : LiveExchangeRateError.None));

        var result = await fixture.Service.RefreshAsync();

        Assert.Equal(LiveExchangeRateError.InvalidResponse, result.Error);
        Assert.Equal(previous.Quotes.ToArray(), result.Quotes.ToArray());
        Assert.Equal(previous.AsOfUtc, result.AsOfUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnreadableOrCorruptProtectedConfiguration_IsNotSilentlyOverwritten(bool inaccessible)
    {
        var fixture = new Fixture();
        fixture.Storage.Values[StorageKey] = "not-json-private-data";
        fixture.Storage.FailReads = inaccessible;

        var status = await fixture.Service.GetStatusAsync();
        var saved = await fixture.Service.ReplaceApiKeyAsync(SecondKey);

        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, status.Error);
        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, saved.Error);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Client.Calls);
        Assert.Equal("not-json-private-data", fixture.Storage.Values[StorageKey]);
        fixture.Storage.FailReads = false;
        var cleared = await fixture.Service.ClearLocalConfigurationAsync();
        Assert.Equal(LiveExchangeRateError.None, cleared.Error);
        Assert.False(cleared.HasApiKey);
        Assert.False(fixture.Storage.Values.ContainsKey(StorageKey));
    }

    [Fact]
    public async Task FailedProtectedWrite_LeavesLastGoodStateAndReturnsASafeTypedError()
    {
        var fixture = new Fixture();
        var snapshot = Snapshot(InitialTime.AddDays(-2));
        fixture.Seed(snapshot);
        fixture.Storage.FailWrites = true;

        var result = await fixture.Service.RefreshAsync();

        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, result.Error);
        Assert.Equal(snapshot.Quotes.ToArray(), result.Quotes.ToArray());
        Assert.Equal(snapshot.AsOfUtc, result.AsOfUtc);
        Assert.Equal(InitialTime.AddMinutes(5), result.RetryAfterUtc);
        Assert.DoesNotContain(FirstKey, result.ToString());
        var failedClear = await fixture.Service.ClearLocalConfigurationAsync();
        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, failedClear.Error);
        Assert.True(failedClear.HasApiKey);
        Assert.True(fixture.Storage.Values.ContainsKey(StorageKey));
    }

    [Fact]
    public async Task CancelledConfigurationMutation_DoesNotReadOrWriteProtectedStorage()
    {
        var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.GetStatusAsync(cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.ReplaceApiKeyAsync(FirstKey, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.SetEnabledAsync(true, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.ClearLocalConfigurationAsync(cancellation.Token));

        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public void ProtectedEnvelope_RoundTripsFullPrecisionAndRejectsUnknownVersionAndInvalidState()
    {
        var configuration = new ExchangeRateApiConfiguration
        {
            Enabled = true,
            ApiKey = FirstKey,
            Snapshot = Snapshot(InitialTime),
            Validation = LiveExchangeRateKeyValidationState.Validated,
        };
        var serialized = ExchangeRateApiConfigurationSerializer.Serialize(configuration);
        var decoded = ExchangeRateApiConfigurationSerializer.Deserialize(serialized);
        Assert.Equal(configuration.ApiKey, decoded.ApiKey);
        Assert.DoesNotContain(FirstKey, configuration.ToString());
        Assert.DoesNotContain(FirstKey, decoded.ToString());
        Assert.Equal(configuration.Snapshot!.Quotes.ToArray(), decoded.Snapshot!.Quotes.ToArray());
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(serialized.Replace("\"version\":1", "\"version\":2")));
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            serialized.Replace($"\"validation\":{(int)LiveExchangeRateKeyValidationState.Validated}", "\"validation\":0")));
        var noKeyEnvelope = ExchangeRateApiConfigurationSerializer.Serialize(new ExchangeRateApiConfiguration());
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            noKeyEnvelope.Replace($"\"validation\":{(int)LiveExchangeRateKeyValidationState.NotConfigured}",
                $"\"validation\":{(int)LiveExchangeRateKeyValidationState.Validated}")));
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            serialized.Replace($"\"apiKey\":\"{FirstKey}\"", "\"apiKey\":\" key \"")));
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            serialized.Replace("\"consecutiveFailures\":0", "\"consecutiveFailures\":-1")));
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            serialized.Replace("\"consecutiveFailures\":0", "\"consecutiveFailures\":17")));
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            serialized.Replace("\"lastError\":0", $"\"lastError\":{(int)LiveExchangeRateError.ConfigurationLoading}")));
        Assert.Throws<System.Text.Json.JsonException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(
            serialized.Replace("\"consecutiveFailures\":0", "\"consecutiveFailures\":2147483648")));
        Assert.Throws<InvalidDataException>(() => ExchangeRateApiConfigurationSerializer.Deserialize(new string(' ', 16 * 1024 + 1)));
    }

    [Fact]
    public void CompleteEmptyProtectedEnvelope_PreservesExplicitNullAndDefaultState()
    {
        var original = new ExchangeRateApiConfiguration();
        var serialized = ExchangeRateApiConfigurationSerializer.Serialize(original);

        Assert.Equal(original, ExchangeRateApiConfigurationSerializer.Deserialize(serialized));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("enabled")]
    [InlineData("apiKey")]
    [InlineData("snapshot")]
    [InlineData("validation")]
    [InlineData("lastError")]
    [InlineData("retryAfterUtc")]
    [InlineData("consecutiveFailures")]
    public void ProtectedEnvelope_MissingOriginalFieldCannotBecomeDefaultConfiguration(string field)
    {
        var serialized = ExchangeRateApiConfigurationSerializer.Serialize(new ExchangeRateApiConfiguration());
        var representation = System.Text.Json.Nodes.JsonNode.Parse(serialized)!.AsObject();
        Assert.True(representation.Remove(field));

        Assert.Throws<InvalidDataException>(() =>
            ExchangeRateApiConfigurationSerializer.Deserialize(representation.ToJsonString()));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("missing-consent")]
    [InlineData("unknown-field")]
    [InlineData("duplicate-consent")]
    public async Task AmbiguousProtectedEnvelope_IsPreservedWithoutConfigurationOrHttpEffects(string kind)
    {
        var fixture = new Fixture();
        var complete = ExchangeRateApiConfigurationSerializer.Serialize(new ExchangeRateApiConfiguration());
        var stored = kind switch
        {
            "empty" => "{}",
            "missing-consent" => complete.Replace("\"enabled\":false,", ""),
            "unknown-field" => complete.Insert(1, "\"futureCredential\":\"preserved-test-value\","),
            _ => complete.Insert(1, "\"enabled\":false,"),
        };
        Assert.NotEqual(complete, stored);
        fixture.Storage.Values[StorageKey] = stored;

        var status = await fixture.Service.GetStatusAsync();
        var saved = await fixture.Service.ReplaceApiKeyAsync(SecondKey);

        Assert.False(status.IsConfigurationLoaded);
        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, status.Error);
        Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, saved.Error);
        Assert.Equal(stored, fixture.Storage.Values[StorageKey]);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Theory]
    [InlineData("snapshot", "asOfUtc", false)]
    [InlineData("snapshot", "nextUpdateUtc", false)]
    [InlineData("snapshot", "fetchedAtUtc", false)]
    [InlineData("snapshot", "quotes", false)]
    [InlineData("quote", "currency", false)]
    [InlineData("quote", "rateToInr", false)]
    [InlineData("snapshot", "asOfUtc", true)]
    [InlineData("quote", "rateToInr", true)]
    [InlineData("snapshot", "futureSnapshotField", false)]
    [InlineData("quote", "futureQuoteField", false)]
    public async Task AmbiguousNestedProtectedEnvelope_PreservesOriginalWithoutCacheMutationOrHttp(
        string level, string member, bool escapedName)
    {
        var fixture = new Fixture();
        fixture.Seed(Snapshot(InitialTime.AddDays(-2)));
        var complete = fixture.Storage.Values[StorageKey];
        using var representation = System.Text.Json.JsonDocument.Parse(complete);
        var snapshot = representation.RootElement.GetProperty("snapshot");
        var target = level == "snapshot" ? snapshot : snapshot.GetProperty("quotes")[0];
        var originalObject = target.GetRawText();
        var name = escapedName ? $"\\u{(int)member[0]:x4}{member[1..]}" : member;
        var earlierValue = member switch
        {
            "asOfUtc" or "nextUpdateUtc" or "fetchedAtUtc" => "\"1970-01-01T00:00:00+00:00\"",
            "quotes" => "[]",
            "currency" or "rateToInr" => "0",
            _ => "\"preserved-test-value\"",
        };
        // A duplicate's final original value remains valid; only its representation is ambiguous.
        var changedObject = originalObject.Insert(1, $"\"{name}\":{earlierValue},");
        var offset = complete.IndexOf(originalObject, StringComparison.Ordinal);
        Assert.True(offset >= 0);
        var stored = complete[..offset] + changedObject + complete[(offset + originalObject.Length)..];
        Assert.NotEqual(complete, stored);
        fixture.Storage.Values[StorageKey] = stored;

        var statusTask = fixture.Service.BeginGetStatusAsync();
        var status = await statusTask;
        var replacementTask = fixture.Service.BeginReplaceApiKeyAsync(SecondKey);
        var replacement = await replacementTask;
        var refreshTask = fixture.Service.BeginRefreshAsync();
        var refresh = await refreshTask;

        foreach (var result in new[] { status, replacement, refresh, fixture.Service.GetCachedStatus() })
        {
            Assert.False(result.IsConfigurationLoaded);
            Assert.False(result.HasCachedRates);
            Assert.False(result.CanUseForCurrentValuation);
            Assert.Empty(result.Quotes);
            Assert.Null(result.AsOfUtc);
            Assert.Equal(LiveExchangeRateError.SecureStorageUnavailable, result.Error);
        }
        Assert.Equal(stored, fixture.Storage.Values[StorageKey]);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static ExchangeRateApiResultDto Success(DateTimeOffset now) => new(Snapshot(now), LiveExchangeRateError.None);
    private static LiveExchangeRateSnapshotDto Snapshot(DateTimeOffset now) => new(
        now.AddHours(-2), now.AddHours(22), now,
        [new(Currency.USD, 81.00000073710000670761m), new(Currency.EUR, 95m), new(Currency.GBP, 110m), new(Currency.AED, 23m), new(Currency.SGD, 65m)]);

    private sealed class Fixture
    {
        public MemorySecureStorage Storage { get; } = new();
        public ManualTimeProvider Time { get; } = new();
        public LocalDataOperationCoordinator Coordinator { get; } = new();
        public FakeClient Client { get; }
        public LiveExchangeRateService Service { get; }

        private readonly OriginalOperationWork? _work;

        public Fixture(OriginalOperationWork? work = null)
        {
            _work = work;
            Client = new FakeClient { Fetch = (_, _, _) => Task.FromResult(Success(Time.GetUtcNow())) };
            Service = Restart();
        }

        public LiveExchangeRateService Restart() => new(Storage, Client, Time, Coordinator, _work);

        public async Task ConfigureAsync()
        {
            await Service.ReplaceApiKeyAsync(FirstKey);
            await Service.SetEnabledAsync(true);
        }

        public void Seed(LiveExchangeRateSnapshotDto snapshot)
            => Storage.Values[StorageKey] = ExchangeRateApiConfigurationSerializer.Serialize(new ExchangeRateApiConfiguration
            {
                Enabled = true,
                ApiKey = FirstKey,
                Snapshot = snapshot,
                Validation = LiveExchangeRateKeyValidationState.Validated,
            });
    }

    private sealed class FakeClient : IExchangeRateApiClient
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public required Func<int, string, CancellationToken, Task<ExchangeRateApiResultDto>> Fetch { get; set; }
        public Task<ExchangeRateApiResultDto> FetchLatestAsync(string apiKey, CancellationToken ct = default)
            => Fetch(Interlocked.Increment(ref _calls), apiKey, ct);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = InitialTime;
        public override DateTimeOffset GetUtcNow() { lock (_sync) return _now; }
        public void Advance(TimeSpan value) => Set(GetUtcNow() + value);
        public void Set(DateTimeOffset value)
        {
            ManualTimer[] due;
            lock (_sync)
            {
                _now = value;
                due = _timers.Where(timer => !timer.IsDisposed && timer.Due <= value).ToArray();
            }
            foreach (var timer in due) timer.Fire();
        }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, dueTime);
            lock (_sync) _timers.Add(timer);
            return timer;
        }

        private sealed class ManualTimer(
            ManualTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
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

    private sealed class MemorySecureStorage : ISecureStorageService
    {
        private int _reads;
        private int _writes;
        private int _removals;
        public ConcurrentDictionary<string, string> Values { get; } = new();
        public bool FailReads { get; set; }
        public bool FailWrites { get; set; }
        public Action? BeforeGet { get; set; }
        public Action? BeforeRemove { get; set; }
        public Func<string, string, Task>? BeforeSet { get; set; }
        public int Reads => Volatile.Read(ref _reads);
        public int Writes => Volatile.Read(ref _writes);
        public int Removals => Volatile.Read(ref _removals);

        public Task<string?> GetAsync(string key)
        {
            Interlocked.Increment(ref _reads);
            BeforeGet?.Invoke();
            if (FailReads) throw new IOException("Unavailable private storage: " + FirstKey);
            return Task.FromResult(Values.TryGetValue(key, out var value) ? value : null);
        }

        public async Task SetAsync(string key, string value)
        {
            if (FailWrites) throw new IOException("Unavailable private storage: " + FirstKey);
            if (BeforeSet is not null) await BeforeSet(key, value);
            Interlocked.Increment(ref _writes);
            Values[key] = value;
        }

        public Task<bool> RemoveAsync(string key)
        {
            if (FailWrites) throw new IOException("Unavailable private storage: " + FirstKey);
            BeforeRemove?.Invoke();
            Interlocked.Increment(ref _removals);
            return Task.FromResult(Values.TryRemove(key, out _));
        }
    }
}
