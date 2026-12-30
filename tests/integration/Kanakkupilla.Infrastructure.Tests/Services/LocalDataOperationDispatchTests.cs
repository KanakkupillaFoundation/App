using System.Collections.Concurrent;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LocalDataOperationDispatchTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FreeGate_SynchronousScopedWorkDoesNotBlockItsPresentationCaller(
        bool currentLifecycle, bool returnsValue)
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var threads = new ConcurrentQueue<int>();
        await using var provider = new ServiceCollection()
            .AddScoped(_ => new Probe(threads))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var runner = new ScopedDataOperationRunner(
            provider.GetRequiredService<IServiceScopeFactory>(), new LocalDataOperationCoordinator());
        var callerThread = 0;
        var caller = new Thread(() =>
        {
            callerThread = Environment.CurrentManagedThreadId;
            try
            {
                Task<int> Work(Probe probe, CancellationToken _)
                {
                    threads.Enqueue(Environment.CurrentManagedThreadId);
                    entered.TrySetResult();
                    if (!release.Wait(TimeSpan.FromSeconds(15)))
                        throw new TimeoutException("The test did not release its synchronous operation.");
                    return Task.FromResult(probe.Value);
                }

                Task operation = (currentLifecycle, returnsValue) switch
                {
                    (false, false) => runner.RunAsync<Probe>((probe, ct) => Work(probe, ct), CancellationToken.None),
                    (false, true) => runner.RunAsync<Probe, int>(Work, CancellationToken.None),
                    (true, false) => runner.RunForCurrentLifecycleAsync<Probe>((probe, ct) => Work(probe, ct), CancellationToken.None),
                    (true, true) => runner.RunForCurrentLifecycleAsync<Probe, int>(Work, CancellationToken.None),
                };
                returned.TrySetResult(operation);
            }
            catch (Exception exception)
            {
                returned.TrySetException(exception);
            }
        })
        { IsBackground = true };

        caller.Start();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var operation = await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(operation.IsCompleted);
            Assert.All(threads, thread => Assert.NotEqual(callerThread, thread));

            release.Set();
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            if (returnsValue)
                Assert.Equal(42, await Assert.IsAssignableFrom<Task<int>>(operation));
            Assert.Equal(3, threads.Count); // Construction, synchronous work and disposal.
            Assert.All(threads, thread => Assert.NotEqual(callerThread, thread));
        }
        finally
        {
            release.Set();
            Assert.True(caller.Join(TimeSpan.FromSeconds(5)));
            if (returned.Task.IsCompletedSuccessfully)
            {
                var operation = await returned.Task;
                await operation.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }

    [Fact]
    public async Task AlreadyCancelledCall_DoesNotResolveScopeAndLeavesGateAvailable()
    {
        var resolutions = 0;
        var threads = new ConcurrentQueue<int>();
        await using var provider = new ServiceCollection()
            .AddScoped(_ =>
            {
                Interlocked.Increment(ref resolutions);
                return new Probe(threads);
            }).BuildServiceProvider();
        var coordinator = new LocalDataOperationCoordinator();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunAsync<Probe>((_, _) => Task.CompletedTask, cancellation.Token));
        Assert.Equal(0, resolutions);
        Assert.Empty(threads);

        await runner.RunForCurrentLifecycleAsync<Probe, int>(
            (probe, _) => Task.FromResult(probe.Value), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, resolutions);
        Assert.Equal(2, threads.Count);
    }

    private sealed class Probe : IDisposable
    {
        private readonly ConcurrentQueue<int> _threads;

        public Probe(ConcurrentQueue<int> threads)
        {
            _threads = threads;
            _threads.Enqueue(Environment.CurrentManagedThreadId);
        }

        public int Value => 42;

        public void Dispose() => _threads.Enqueue(Environment.CurrentManagedThreadId);
    }
}
