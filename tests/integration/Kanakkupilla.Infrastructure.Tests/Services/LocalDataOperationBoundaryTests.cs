using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LocalDataOperationBoundaryTests
{
    [Fact]
    public async Task SuppliedPreDiCoordinator_IsTheRegisteredRunnerLifecycleAndGate()
    {
        var original = new LocalDataOperationCoordinator();
        var resolutions = 0;
        var services = new ServiceCollection().AddInfrastructure("unused-original-coordinator.db",
            originalDataOperations: original);
        services.AddScoped(_ => { resolutions++; return new Probe([]); });
        var provider = services.BuildServiceProvider();
        var actualGate = await original.EnterAsync();
        Task? actualQueued = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            Assert.Same(original, provider.GetRequiredService<ILocalDataOperationCoordinator>());
            var runner = provider.GetRequiredService<ScopedDataOperationRunner>();
            Assert.Equal(original.Generation, runner.Generation);
            actualQueued = runner.RunForCurrentLifecycleAsync<Probe>((_, _) => Task.CompletedTask, CancellationToken.None);
            Assert.False(actualQueued.IsCompleted); // The supplied original permit is genuinely held.
            original.InvalidateLifecycle();
            await actualGate.DisposeAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => actualQueued);
            verifiedFailures.Add(actualQueued);
            Assert.Equal(0, resolutions);
            Assert.Equal(original.Generation, runner.Generation);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await actualGate.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [actualQueued], verifiedFailures);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public void OrdinaryRegistration_RetainsOneDefaultCoordinatorPerProvider()
    {
        using var first = new ServiceCollection().AddInfrastructure("unused-default-first.db").BuildServiceProvider();
        using var second = new ServiceCollection().AddInfrastructure("unused-default-second.db").BuildServiceProvider();
        var actual = first.GetRequiredService<ILocalDataOperationCoordinator>();
        Assert.IsType<LocalDataOperationCoordinator>(actual);
        Assert.Same(actual, first.GetRequiredService<ILocalDataOperationCoordinator>());
        Assert.NotSame(actual, second.GetRequiredService<ILocalDataOperationCoordinator>());
    }

    [Fact]
    public void SuppliedCoordinator_RefusesConflictingRegistrationBeforeAnyServiceChange()
    {
        var services = new ServiceCollection();
        var original = new LocalDataOperationCoordinator();
        services.AddSingleton<ILocalDataOperationCoordinator>(original);
        var originalDescriptors = services.ToArray();
        Assert.Throws<InvalidOperationException>(() => services.AddInfrastructure("unused-refused-coordinator.db",
            originalDataOperations: new LocalDataOperationCoordinator()));
        Assert.Equal(originalDescriptors, services.ToArray());
        Assert.Same(original, Assert.Single(services).ImplementationInstance);
    }

    [Fact]
    public void CapturedRegistration_RejectsReplacementCoordinatorBeforeNativeOrOtherCapturedGetters()
    {
        var services = new ServiceCollection();
        var expectedOriginal = new LocalDataOperationCoordinator();
        var wrongCapture = new WrongCoordinatorCapture(new LocalDataOperationCoordinator());
        Assert.Throws<InvalidOperationException>(() => services.AddCapturedContinuingLocalDatabase(
            "unused-captured-refusal.db", wrongCapture, expectedOriginal, () => { }));
        Assert.Empty(services);
        Assert.Equal(0, wrongCapture.OtherGettersEntered);
    }

    // Negative-only existing port: no native/SQL/provider owner can be returned by this fixture.
    private sealed class WrongCoordinatorCapture(ILocalDataOperationCoordinator wrong) : IOriginalCapturedDatabaseStartup
    {
        public int OtherGettersEntered { get; private set; }
        private T Unexpected<T>() { OtherGettersEntered++; throw new NotSupportedException("No native fixture grant."); }
        public ILocalDataOperationCoordinator OriginalDataOperations => wrong;
        public IOriginalLocalInstanceCapture OriginalInstance => Unexpected<IOriginalLocalInstanceCapture>();
        public IOriginalColdStartupCapture OriginalCold => Unexpected<IOriginalColdStartupCapture>();
        public Task<IOriginalBaselineCapture> OriginalCaptureTask => Unexpected<Task<IOriginalBaselineCapture>>();
        public IOriginalBaselineCapture HistoricalCapture => Unexpected<IOriginalBaselineCapture>();
        public ISecureStorageService OriginalStorage => Unexpected<ISecureStorageService>();
        public IOriginalProtectedConfigurationWork OriginalConfigurationWork => Unexpected<IOriginalProtectedConfigurationWork>();
        public IProcessProfileLease OriginalLease => Unexpected<IProcessProfileLease>();
        public IProtectedDatabaseCurrentAccess OriginalCurrentAccess => Unexpected<IProtectedDatabaseCurrentAccess>();
        public IOriginalContinuingDatabaseAuthority OriginalAuthority => Unexpected<IOriginalContinuingDatabaseAuthority>();
        public object OriginalContinuationOperation => Unexpected<object>();
        public Task OriginalContinuationFullTask => Unexpected<Task>();
        public OriginalDatabaseBootstrapReturnKind BootstrapReturnKind => Unexpected<OriginalDatabaseBootstrapReturnKind>();
        public OriginalCapturedDatabaseKeyMode KeyMode => Unexpected<OriginalCapturedDatabaseKeyMode>();
        public string? ActualExistingReadOnlyOwnerKey => Unexpected<string?>();
    }

    [Fact]
    public async Task ConcurrentCalls_HaveSeparateDisposedScopesAndNeverOverlap()
    {
        var disposed = new List<Guid>();
        var services = new ServiceCollection();
        services.AddScoped(_ => new Probe(disposed));
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), new LocalDataOperationCoordinator());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Guid>? first = null;
        Task<Guid>? second = null;
        Exception? observationFailure = null;
        try
        {
            first = runner.RunAsync<Probe, Guid>(async (probe, _) =>
            {
                entered.SetResult();
                await release.Task;
                return probe.Id;
            }, CancellationToken.None);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            second = runner.RunAsync<Probe, Guid>((probe, _) =>
            {
                secondEntered.SetResult();
                return Task.FromResult(probe.Id);
            }, CancellationToken.None);
            Assert.False(secondEntered.Task.IsCompleted);
            release.SetResult();
            var ids = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotEqual(ids[0], ids[1]);
            Assert.Equal(ids.Order(), disposed.Order());
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            release.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [first, second]);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task CancelledQueuedOperation_DoesNotReleaseAnotherOwnersGate()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var provider = new ServiceCollection().AddScoped<Probe>(_ => new Probe([])).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var lease = await coordinator.EnterAsync();
        var cancellation = new CancellationTokenSource();
        Task? queued = null;
        Task? following = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            queued = runner.RunAsync<Probe>((_, _) => Task.CompletedTask, cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            verifiedFailures.Add(queued);
            following = runner.RunAsync<Probe>((_, _) => Task.CompletedTask, CancellationToken.None);
            Assert.False(following.IsCompleted);
            await lease.DisposeAsync();
            await following.WaitAsync(TimeSpan.FromSeconds(5));
            await lease.DisposeAsync(); // An accidental duplicate dispose cannot increase gate capacity.
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await lease.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [queued, following], verifiedFailures);
            try { cancellation.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task InvalidatedQueuedProfileMutation_DoesNotResolveOrWriteTheReplacementProfile()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var resolutions = 0;
        var writes = 0;
        var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new Probe([]);
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var lease = await coordinator.EnterAsync();
        Task? queued = null;
        Task? current = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            queued = runner.RunForCurrentLifecycleAsync<Probe>((_, _) =>
            {
                writes++;
                return Task.CompletedTask;
            }, CancellationToken.None);

            coordinator.InvalidateLifecycle();
            await lease.DisposeAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            verifiedFailures.Add(queued);
            Assert.Equal(0, resolutions);
            Assert.Equal(0, writes);
            current = runner.RunForCurrentLifecycleAsync<Probe>((_, _) =>
            {
                writes++;
                return Task.CompletedTask;
            }, CancellationToken.None);
            await current;
            Assert.Equal(1, resolutions);
            Assert.Equal(1, writes);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await lease.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [queued, current], verifiedFailures);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task CurrentQueuedProfileMutation_WritesWhenItsOriginalLifecycleStillOwnsTheGate()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var provider = new ServiceCollection().AddScoped(_ => new Probe([])).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var lease = await coordinator.EnterAsync();
        var writes = 0;
        Task? queued = null;
        Exception? observationFailure = null;
        try
        {
            queued = runner.RunForCurrentLifecycleAsync<Probe>((_, _) =>
            {
                writes++;
                return Task.CompletedTask;
            }, CancellationToken.None);
            Assert.False(queued.IsCompleted);
            await lease.DisposeAsync();
            await queued.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, writes);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await lease.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [queued]);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryQueuedOperation_RefusesChangedLifecycleBeforeScopeResolution(bool returnsValue)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var resolutions = 0;
        var writes = 0;
        var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new Probe([]);
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var gate = await coordinator.EnterAsync();
        Task? queued = null;
        Task? current = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            queued = returnsValue
                ? runner.RunAsync<Probe, int>((_, _) =>
                {
                    writes++;
                    return Task.FromResult(42);
                }, CancellationToken.None)
                : runner.RunAsync<Probe>((_, _) =>
                {
                    writes++;
                    return Task.CompletedTask;
                }, CancellationToken.None);

            coordinator.InvalidateLifecycle(); // Lock and committed replacement use this same boundary.
            await gate.DisposeAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            verifiedFailures.Add(queued);
            Assert.Equal(0, resolutions);
            Assert.Equal(0, writes);
            current = runner.RunAsync<Probe>((_, _) => Task.CompletedTask, CancellationToken.None);
            await current;
            Assert.Equal(1, resolutions);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await gate.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [queued, current], verifiedFailures);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GenerationCapture_PrecedesEagerWorkAdmission(bool currentLifecycle, bool returnsValue)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var resolutions = 0;
        await using var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new Probe([]);
        }).BuildServiceProvider();
        // The fake still invokes eagerly, but changes the lifecycle inside admission.
        // Capturing from the producer would incorrectly adopt this later generation.
        var work = new InterposingWork(coordinator.InvalidateLifecycle);
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator, work);
        Task operation = (currentLifecycle, returnsValue) switch
        {
            (false, false) => runner.RunAsync<Probe>((_, _) => Task.CompletedTask, CancellationToken.None),
            (false, true) => runner.RunAsync<Probe, int>((_, _) => Task.FromResult(42), CancellationToken.None),
            (true, false) => runner.RunForCurrentLifecycleAsync<Probe>((_, _) => Task.CompletedTask, CancellationToken.None),
            (true, true) => runner.RunForCurrentLifecycleAsync<Probe, int>((_, _) => Task.FromResult(42), CancellationToken.None),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, resolutions);
    }

    [Fact]
    public async Task SuppliedPreludeGeneration_IsNotReplacedAtRunnerInvocation()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var earlierGeneration = coordinator.Generation;
        coordinator.InvalidateLifecycle();
        var resolutions = 0;
        await using var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new Probe([]);
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunForCurrentLifecycleAsync<Probe, int>((_, _) => Task.FromResult(42),
                CancellationToken.None, earlierGeneration));
        Assert.Equal(0, resolutions);
    }

    [Fact]
    public async Task EnteredProfileMutation_FinishesItsAtomicWriteAfterLifecycleInvalidation()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var disposed = new List<Guid>();
        var provider = new ServiceCollection().AddScoped(_ => new Probe(disposed)).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        Task? operation = null;
        Exception? observationFailure = null;
        try
        {
            operation = runner.RunForCurrentLifecycleAsync<Probe>(async (_, _) =>
            {
                entered.SetResult();
                await release.Task;
                writes++;
            }, CancellationToken.None);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            coordinator.InvalidateLifecycle();
            release.SetResult();
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, writes);
            Assert.Single(disposed);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            release.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [operation]);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task NestedMutation_RollsBackTogetherWithoutLeakingIntoNextOperation()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>().UseSqlite(connection).Options;
        await using (var initial = new KanakkupillaDbContext(options))
            await initial.Database.MigrateAsync();
        var services = new ServiceCollection();
        services.AddScoped(_ => new KanakkupillaDbContext(options));
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped(provider => new NestedMutation(
            provider.GetRequiredService<KanakkupillaDbContext>(), provider.GetRequiredService<IUnitOfWork>()));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), new LocalDataOperationCoordinator());
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync<NestedMutation>((service, ct) => service.WriteThenFailAsync(ct), CancellationToken.None));
        Assert.Equal("Injected nested failure.", failure.Message);
        var remaining = await runner.RunAsync<KanakkupillaDbContext, int>(
            (db, ct) => db.Tags.CountAsync(ct), CancellationToken.None);
        Assert.Equal(0, remaining);
        await runner.RunAsync<KanakkupillaDbContext>(async (db, ct) =>
        {
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Name = "next-operation" });
            await db.SaveChangesAsync(ct);
        }, CancellationToken.None);
        Assert.Equal(1, await runner.RunAsync<KanakkupillaDbContext, int>((db, ct) => db.Tags.CountAsync(ct), CancellationToken.None));
    }

    private sealed class Probe(List<Guid> disposed) : IDisposable
    {
        public Guid Id { get; } = Guid.NewGuid();
        public void Dispose() => disposed.Add(Id);
    }

    private sealed class InterposingWork(Action beforeInvocation) : IAppWorkLifetime
    {
        public bool IsClosing => false;
        public CancellationToken Stopping => CancellationToken.None;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            beforeInvocation();
            return operation(ct);
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            beforeInvocation();
            return operation(ct);
        }
        public Task CloseAdmission() => Task.CompletedTask;
        public Task RequestStop() => Task.CompletedTask;
        public Task CloseAsync() => Task.CompletedTask;
    }

    private sealed class NestedMutation(KanakkupillaDbContext db, IUnitOfWork unitOfWork)
    {
        public Task WriteThenFailAsync(CancellationToken ct)
            => unitOfWork.ExecuteAsync(async outerCt =>
            {
                db.Tags.Add(new Tag { Id = Guid.NewGuid(), Name = "outer" });
                await db.SaveChangesAsync(outerCt);
                await unitOfWork.ExecuteAsync(async innerCt =>
                {
                    db.Tags.Add(new Tag { Id = Guid.NewGuid(), Name = "inner" });
                    await db.SaveChangesAsync(innerCt);
                    throw new InvalidOperationException("Injected nested failure.");
                }, outerCt);
            }, ct);
    }
    private static void AddFixtureFailure(List<Exception> failures, Exception failure)
    {
        if (!failures.Any(previous => ReferenceEquals(previous, failure))) failures.Add(failure);
    }

    private static async Task JoinFixtureTasksAsync(
        Exception? observationFailure, List<Exception> failures, IEnumerable<Task?> originals,
        ISet<Task>? verifiedFailures = null)
    {
        foreach (var original in originals.Where(task => task is not null).Cast<Task>().Distinct())
        {
            try { await original; }
            catch (Exception failure)
            {
                if (ReferenceEquals(failure, observationFailure)) continue;
                if (observationFailure is not null || verifiedFailures?.Contains(original) != true)
                    AddFixtureFailure(failures, failure);
            }
        }
    }

    private static void ThrowFixtureFailures(Exception? observationFailure, List<Exception> failures)
    {
        if (observationFailure is not null)
        {
            failures.RemoveAll(failure => ReferenceEquals(failure, observationFailure));
            failures.Insert(0, observationFailure);
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException("Original fixture observation and settlement failed.", failures);
    }

}
