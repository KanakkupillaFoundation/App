using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.Infrastructure.Tests.Services;

// Pure managed regressions. These cases are source-authored and UNRUN.
public sealed class AppWorkRetirementTests
{
    [Fact]
    public async Task ReentrantCloseInProducerPreludeWaitsForActualReturnedTask()
    {
        Exception? observationFailure = null;
        List<Exception> laterObservations = [];
        var work = new AppWorkLifetime();
        var producer = Signal<int>();
        Task? close = null;
        Task<int>? result = null;
        try
        {
            result = work.RunAsync<int>(_ =>
            {
                close = work.CloseAsync();
                try { Assert.False(close.IsCompleted); } catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); throw; } // The reserved prelude has not returned its Task yet.
                return producer.Task;
            });
            Assert.False(close!.IsCompleted);
            producer.SetResult(37);
            Assert.Equal(37, await result);
            await close;
            Assert.Same(close, work.CloseAsync());
        }
        catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); }
        finally
        {
            List<Exception> settlementFailures = [.. laterObservations];
            producer.TrySetResult(37);
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [result, close]);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task CapacityAndTerminalRefusalNeverInvokeProducer()
    {
        var work = new AppWorkLifetime(capacity: 1);
        var producer = Signal<int>();
        Task<int>? running = null;
        Task? closing = null;
        Exception? observationFailure = null;
        try
        {
            running = work.RunAsync(_ => producer.Task);
            var calls = 0;
            await Assert.ThrowsAsync<InvalidOperationException>(() => work.RunAsync(_ =>
            {
                calls++;
                return Task.FromResult(0);
            }));
            Assert.Equal(0, calls);
            closing = work.CloseAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.RunAsync(_ =>
            {
                calls++;
                return Task.FromResult(0);
            }));
            Assert.False(closing.IsCompleted);
            producer.SetResult(19);
            Assert.Equal(19, await running);
            await closing;
            work.Dispose();
            work.Dispose();
            Assert.True(work.Stopping.IsCancellationRequested);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.RunAsync(_ =>
            {
                calls++;
                return Task.CompletedTask;
            }));
            Assert.Equal(0, calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            producer.TrySetResult(19);
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [running, closing]);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task CancellationRequestDoesNotJoinAProducerWhichStillOwnsCleanup()
    {
        var work = new AppWorkLifetime();
        var cancelled = Signal();
        var finish = Signal();
        Task? actual = null;
        Task? closing = null;
        Exception? observationFailure = null;
        try
        {
            actual = work.RunAsync(async token =>
            {
                using var observation = token.Register(() => cancelled.TrySetResult());
                await finish.Task; // Models an entered operation with no caller-token contract.
            });
            closing = work.CloseAsync();
            await cancelled.Task;
            Assert.False(actual.IsCompleted);
            Assert.False(closing.IsCompleted);
            finish.SetResult();
            await actual;
            await closing;
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            finish.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [actual, closing]);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task FaultedProducerKeepsItsOriginalOutcomeWhileCloseMeansSettlement()
    {
        var work = new AppWorkLifetime();
        var producer = Signal<int>();
        var expected = new InvalidDataException("Synthetic producer failure");
        Task<int>? result = null;
        Task? closing = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            result = work.RunAsync(_ => producer.Task);
            closing = work.CloseAsync();
            producer.SetException(expected);
            Assert.Same(expected, await Assert.ThrowsAsync<InvalidDataException>(() => result));
            verifiedFailures.Add(result);
            await closing;
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            producer.TrySetException(expected);
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [result, closing], verifiedFailures);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task ScopedRunnerRetainsAsyncScopeDisposalAndCoordinatorLease()
    {
        var work = new AppWorkLifetime();
        var scopeDisposal = new ScopeSignals();
        var provider = new ServiceCollection()
            .AddScoped(_ => new ScopedProbe(scopeDisposal)).BuildServiceProvider();
        var coordinator = new LocalDataOperationCoordinator();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator, work);
        Task<int>? operation = null;
        Task? closing = null;
        IAsyncDisposable? next = null;
        Exception? observationFailure = null;
        try
        {
            operation = runner.RunAsync<ScopedProbe, int>((_, _) => Task.FromResult(73), CancellationToken.None);
            await scopeDisposal.Entered.Task;
            closing = work.CloseAsync();
            Assert.False(operation.IsCompleted);
            Assert.False(closing.IsCompleted);
            scopeDisposal.Release.SetResult();
            Assert.Equal(73, await operation);
            await closing;
            next = await coordinator.EnterAsync(); // Lease finalized before terminal drain.
            Assert.Equal(1, scopeDisposal.Disposals);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            scopeDisposal.Release.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [operation, closing]);
            if (next is not null)
                try { await next.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task ClosingQueuedRunnerDoesNotResolveScopeOrInvokeOperation()
    {
        var work = new AppWorkLifetime();
        var resolutions = 0;
        var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new object();
        }).BuildServiceProvider();
        var coordinator = new LocalDataOperationCoordinator();
        var occupied = await coordinator.EnterAsync();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator, work);
        var invocations = 0;
        Task? queued = null;
        Task? closing = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            queued = runner.RunAsync<object>((_, _) => { invocations++; return Task.CompletedTask; }, CancellationToken.None);
            closing = work.CloseAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            verifiedFailures.Add(queued);
            await closing;
            Assert.Equal(0, resolutions);
            Assert.Equal(0, invocations);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await occupied.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [queued, closing], verifiedFailures);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task RootRetiresUiThenJoinsDepartureAndWorkThenDisposesProviderOnce()
    {
        Exception? observationFailure = null;
        List<Exception> laterObservations = [];
        var work = new AppWorkLifetime();
        var producer = Signal();
        Task? active = null;
        var departure = Signal();
        var disposal = Signal();
        var disposalEntered = Signal();
        var events = new List<string>();
        var leaseReleased = false;
        var stopObservation = work.Stopping.Register(() => events.Add("cancel"));
        AppShutdownCoordinator? shutdown = null;
        Task? nestedClose = null;
        Task? closing = null;
        try
        {
            active = work.RunAsync(_ => producer.Task);
            shutdown = new AppShutdownCoordinator(work,
            [
                () => { try { Assert.True(work.IsClosing); Assert.False(work.Stopping.IsCancellationRequested); } catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); throw; } events.Add("timer"); nestedClose = shutdown!.CloseAsync(); },
                () => events.Add("subscriptions"),
            ], () => { try { Assert.False(work.Stopping.IsCancellationRequested); } catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); throw; } events.Add("departure"); return departure.Task; }, () =>
            {
                events.Add("provider");
                disposalEntered.SetResult();
                return disposal.Task;
            }, () => { leaseReleased = true; events.Add("lease"); });
            closing = shutdown.CloseAsync();
            Assert.Same(closing, nestedClose);
            Assert.Equal(["timer", "subscriptions", "departure", "cancel"], events);
            departure.SetResult();
            Assert.False(closing.IsCompleted);
            Assert.DoesNotContain("provider", events);
            producer.SetResult();
            await active;
            await disposalEntered.Task;
            Assert.True(shutdown.IsQuiescent);
            Assert.False(leaseReleased);
            Assert.False(closing.IsCompleted);
            Assert.Same(closing, shutdown.CloseAsync());
            disposal.SetResult();
            await closing;
            Assert.True(leaseReleased);
            Assert.Equal(["timer", "subscriptions", "departure", "cancel", "provider", "lease"], events);
        }
        catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); }
        finally
        {
            producer.TrySetResult();
            departure.TrySetResult();
            disposal.TrySetResult();
            List<Exception> settlementFailures = [.. laterObservations];
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [active, nestedClose, closing]);
            try { stopObservation.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task RootAttemptsUiSiblingsAndObservesSingleProviderDisposalFailure()
    {
        var work = new AppWorkLifetime();
        var uiFailure = new InvalidOperationException("Synthetic UI retirement failure");
        var providerFailure = new InvalidDataException("Synthetic provider disposal failure");
        var laterRetired = false;
        var disposals = 0;
        var leaseReleased = false;
        var shutdown = new AppShutdownCoordinator(work,
            [() => throw uiFailure, () => laterRetired = true], () => Task.CompletedTask, () =>
            {
                disposals++;
                return Task.FromException(providerFailure);
            }, () => leaseReleased = true);
        var closing = shutdown.CloseAsync();
        var failure = await Assert.ThrowsAsync<AggregateException>(() => closing);
        Assert.True(laterRetired);
        Assert.True(shutdown.IsQuiescent);
        Assert.Equal([uiFailure, providerFailure], failure.InnerExceptions);
        Assert.False(leaseReleased);
        Assert.Equal(1, disposals);
        Assert.Same(closing, shutdown.CloseAsync());
        Assert.Equal(1, disposals);
    }

    [Fact]
    public async Task NavigationRetirementCannotResolveOrPublishAReplacementDuringClose()
    {
        var work = new AppWorkLifetime();
        var resolutions = 0;
        var provider = new ServiceCollection().AddTransient(services =>
        {
            resolutions++;
            return new RecordingView();
        }).BuildServiceProvider();
        var navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);
        var root = new RecordingView();
        navigation.NavigateTo(root);
        var publications = 0;
        navigation.CurrentViewChanged += _ => publications++;
        Task? drain = null;
        Task? retirement = null;
        Exception? observationFailure = null;
        try
        {
            drain = work.CloseAsync();
            retirement = navigation.RetireAsync();
            navigation.NavigateTo<RecordingView>(_ => throw new InvalidOperationException("Must not configure"));
            navigation.NavigateAndClear<RecordingView>();
            Assert.False(navigation.TryGoBack());
            await Task.WhenAll(drain, retirement);
            Assert.Null(navigation.CurrentView);
            Assert.Equal(0, resolutions);
            Assert.Equal(0, publications);
            Assert.Equal(1, root.Departures);
            Assert.Same(retirement, navigation.RetireAsync());
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [drain, retirement]);
            try { var cleanupRetirement = work.CloseAsync(); await cleanupRetirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public Task ReportCommandKeepsOwnedStreamAndFileUntilItsAsyncFinallyEnds()
        => RunOnSingleThreadAsync(async () =>
    {
        var work = new AppWorkLifetime();
        var stream = new GatedDisposeStream();
        var file = new RecordingFile(stream);
        var picker = new RecordingPicker(file);
        var exporter = new RecordingExporter();
        var view = new ReportsViewModel(null!, null!, exporter, picker, TimeProvider.System, work: work);
        Task? command = null;
        Task? drain = null;
        Task? departure = null;
        Exception? observationFailure = null;
        try
        {
            command = view.ExportPdfCommand.ExecuteAsync(null);
            await stream.DisposeEntered.Task;
            Assert.Equal(1, exporter.Calls);
            drain = work.CloseAsync();
            departure = view.OnNavigatedFromAsync();
            Assert.False(departure.IsCompleted);
            Assert.False(drain.IsCompleted);
            Assert.False(file.Disposed);
            stream.DisposeRelease.SetResult();
            await command;
            await departure;
            await drain;
            Assert.True(file.Disposed);
            Assert.Equal(1, stream.DisposeCalls);
            Assert.Equal(string.Empty, view.ExportStatus); // Retired UI is not republished by late completion.
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            stream.DisposeRelease.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [command, departure, drain]);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { file.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    });

    [Fact]
    public async Task ReportRefusalDoesNotEnterPickerOrOpenAHandle()
    {
        var work = new AppWorkLifetime();
        await work.CloseAsync();
        var file = new RecordingFile(new GatedDisposeStream());
        var picker = new RecordingPicker(file);
        var view = new ReportsViewModel(null!, null!, null!, picker, TimeProvider.System, work: work);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => view.ExportPdfCommand.ExecuteAsync(null));
        Assert.Equal(0, picker.Calls);
        Assert.Equal(0, file.Opens);
    }

    [Fact]
    public async Task ReentrantConstructorCloseKeepsUnpublishedDepartureInsideTheOriginalEnvelope()
    {
        Exception? observationFailure = null;
        List<Exception> laterObservations = [];
        var work = new AppWorkLifetime();
        var candidate = new PendingDepartureView();
        Task? drain = null;
        Task? retirement = null;
        NavigationService? navigation = null;
        var provider = new ServiceCollection().AddTransient(services =>
        {
            drain = work.CloseAsync();
            retirement = navigation!.RetireAsync();
            try { Assert.False(drain.IsCompleted); } catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); throw; }
            return candidate;
        }).BuildServiceProvider();
        navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);

        try
        {
            navigation.NavigateTo<PendingDepartureView>(); // Must return without waiting on async retirement.
            Assert.False(drain!.IsCompleted);
            Assert.Null(navigation.CurrentView);
            Assert.Equal(0, candidate.Arrivals);
            Assert.Equal(1, candidate.Departures);
            candidate.Release.SetResult();
            await drain.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); }
        finally
        {
            List<Exception> settlementFailures = [.. laterObservations];
            candidate.Release.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [retirement, drain]);
            try { var cleanupRetirement = work.CloseAsync(); await cleanupRetirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task ReentrantConfigurationCloseCannotPublishOrActivateTheResolvedCandidate()
    {
        var work = new AppWorkLifetime();
        var candidate = new PendingDepartureView();
        var provider = new ServiceCollection().AddTransient(services => candidate).BuildServiceProvider();
        var navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);
        Task? drain = null;
        var publications = 0;
        navigation.CurrentViewChanged += _ => publications++;
        Task? retirement = null;
        Exception? observationFailure = null;
        try
        {
            navigation.NavigateTo<PendingDepartureView>(resolved =>
            {
                drain = work.CloseAsync();
                retirement = navigation.RetireAsync();
            });
            Assert.False(drain!.IsCompleted);
            Assert.Equal(0, publications);
            Assert.Equal(0, candidate.Arrivals);
            Assert.Equal(1, candidate.Departures);
            candidate.Release.SetResult();
            await drain.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            candidate.Release.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [retirement, drain]);
            try { var cleanupRetirement = work.CloseAsync(); await cleanupRetirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task ReentrantConstructorNavigationPreservesTheNewVisitAndRetiresOnlyUnpublishedCandidate()
    {
        var work = new AppWorkLifetime();
        var candidate = new PendingDepartureView();
        var successor = new RecordingView();
        NavigationService? navigation = null;
        var provider = new ServiceCollection().AddTransient(services =>
        {
            navigation!.NavigateTo(successor);
            return candidate;
        }).BuildServiceProvider();
        navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);
        var configurations = 0;
        Task? drain = null;
        Task? retirement = null;
        Exception? observationFailure = null;
        try
        {
            navigation.NavigateTo<PendingDepartureView>(resolved => configurations++);
            Assert.Same(successor, navigation.CurrentView);
            Assert.Equal(0, configurations);
            Assert.Equal(0, candidate.Arrivals);
            Assert.Equal(1, candidate.Departures);
            drain = work.CloseAsync();
            Assert.False(drain.IsCompleted);
            candidate.Release.SetResult();
            retirement = navigation.RetireAsync();
            await Task.WhenAll(drain, retirement).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            candidate.Release.TrySetResult();
            try { retirement ??= navigation.RetireAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [drain, retirement]);
            try { var cleanupRetirement = work.CloseAsync(); await cleanupRetirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task SynchronousResolutionFailureIsBoundBeforeItsOriginalExceptionIsRethrown()
    {
        var work = new AppWorkLifetime();
        var expected = new InvalidOperationException("Synthetic constructor failure");
        await using var provider = new ServiceCollection().AddTransient<PendingDepartureView>(_ => throw expected)
            .BuildServiceProvider();
        var navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);
        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => navigation.NavigateTo<PendingDepartureView>()));
        Assert.Null(navigation.CurrentView);
        await work.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task SynchronousProducerFaultReturnsItsRealFaultedEnvelopeWithoutLeakingAReservation()
    {
        var work = new AppWorkLifetime();
        var expected = new InvalidDataException("Synthetic producer prelude failure");
        var actual = work.RunAsync<int>(_ => throw expected);
        Assert.Same(expected, await Assert.ThrowsAsync<InvalidDataException>(() => actual));
        await work.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task FeatureConstructorCloseCannotPublishAnActiveTabAfterTheShellRetires()
    {
        Exception? observationFailure = null;
        List<Exception> laterObservations = [];
        var work = new AppWorkLifetime();
        DashboardViewModel? shell = null;
        Task? drain = null;
        Task? departure = null;
        var provider = new ServiceCollection().AddTransient<ReportsViewModel>(services =>
        {
            drain = work.CloseAsync();
            departure = shell!.OnNavigatedFromAsync();
            try { Assert.False(drain.IsCompleted); } catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); throw; }
            return new ReportsViewModel(null!, null!, null!, null!, TimeProvider.System, work: work);
        }).BuildServiceProvider();
        shell = new DashboardViewModel(provider, null!, work);

        try
        {
            shell.OpenFeature(FeatureIds.Reports);
            await drain!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(shell.ActiveTab);
            Assert.Equal(FeatureIds.Reports, shell.SelectedFeatureId);
            // The selected label may change before retirement; no resolved candidate becomes active.
        }
        catch (Exception failure) { CaptureFixtureObservation(ref observationFailure, laterObservations, failure); }
        finally
        {
            List<Exception> settlementFailures = [.. laterObservations];
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [drain, departure]);
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task RootJoinsAConcurrentCancellationCallbackSequenceBeforeProviderDisposal()
    {
        var work = new AppWorkLifetime();
        var entered = Signal();
        var release = new ManualResetEventSlim();
        var registration = work.Stopping.Register(() => { entered.TrySetResult(); release.Wait(); });
        Task? firstClose = null;
        Task? closing = null;
        Exception? observationFailure = null;
        try
        {
            firstClose = Task.Run(() => work.CloseAsync());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var disposals = 0;
            var retired = false;
            var shutdown = new AppShutdownCoordinator(work, [() => retired = true],
                () => Task.CompletedTask, () => { disposals++; return Task.CompletedTask; });
            closing = shutdown.CloseAsync();
            Assert.True(retired);
            Assert.False(closing.IsCompleted);
            Assert.Equal(0, disposals);
            release.Set();
            await Task.WhenAll(firstClose, closing).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, disposals);
            work.Dispose();
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { release.Set(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [firstClose, closing]);
            try { registration.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { release.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    [Fact]
    public async Task Reentrant_and_concurrent_stop_callers_share_the_original_callback_failure()
    {
        var work = new AppWorkLifetime();
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        var expected = new InvalidDataException("Synthetic cancellation callback failure");
        Task? reentrant = null;
        using var registration = work.Stopping.Register(() =>
        {
            reentrant = work.RequestStop();
            entered.SetResult();
            release.Wait();
            throw expected;
        });
        var drain = work.CloseAdmission();
        var firstInvocation = Task.Run(() => work.RequestStop());
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var concurrent = work.RequestStop();
            Assert.Same(reentrant, concurrent);
            Assert.False(concurrent.IsCompleted);
            Assert.True(drain.IsCompletedSuccessfully); // Drain is not a successful stop result.
            release.Set();
            var original = await Assert.ThrowsAsync<AggregateException>(() => concurrent);
            Assert.Same(expected, Assert.Single(original.InnerExceptions));
            Assert.Same(original, await Assert.ThrowsAsync<AggregateException>(() => reentrant!));
            Assert.Same(concurrent, work.RequestStop());
            await Assert.ThrowsAsync<AggregateException>(() => firstInvocation);
        }
        finally
        {
            release.Set();
            try { await firstInvocation; }
            catch (AggregateException) { }
            work.Dispose();
        }
    }

    [Fact]
    public async Task Stop_failure_still_joins_real_work_and_retains_profile_ownership()
    {
        var work = new AppWorkLifetime();
        var expected = new InvalidDataException("Synthetic cancellation callback failure");
        var registration = work.Stopping.Register(() => throw expected);
        var producer = Signal();
        Task? active = null;
        Task? closing = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            active = work.RunAsync(_ => producer.Task);
            var providerDisposed = false;
            var leaseReleased = false;
            var shutdown = new AppShutdownCoordinator(work, [], () => Task.CompletedTask,
                () => { providerDisposed = true; return Task.CompletedTask; },
                () => leaseReleased = true);

            closing = shutdown.CloseAsync();
            Assert.False(closing.IsCompleted);
            Assert.False(providerDisposed);
            Assert.False(leaseReleased);
            producer.SetResult();
            await active;
            var failure = await Assert.ThrowsAsync<AggregateException>(() => closing);
            Assert.Same(expected, Assert.Single(failure.Flatten().InnerExceptions));
            verifiedFailures.Add(closing);
            Assert.True(shutdown.IsQuiescent);
            Assert.True(providerDisposed);
            Assert.False(leaseReleased);
            work.Dispose();
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            producer.TrySetResult();
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [active, closing], verifiedFailures);
            try { registration.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { var retirement = work.CloseAsync(); await retirement; } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            try { work.Dispose(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowFixtureFailures(observationFailure, settlementFailures);
        }
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class ScopeSignals
    {
        public TaskCompletionSource Entered { get; } = Signal();
        public TaskCompletionSource Release { get; } = Signal();
        public int Disposals;
    }

    private sealed class ScopedProbe(ScopeSignals signals) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            signals.Disposals++;
            signals.Entered.SetResult();
            await signals.Release.Task;
        }
    }

    private sealed class PendingDepartureView : ViewModelBase
    {
        public TaskCompletionSource Release { get; } = Signal();
        public int Arrivals { get; private set; }
        public int Departures { get; private set; }
        public override Task OnNavigatedToAsync() { Arrivals++; return Task.CompletedTask; }
        public override Task OnNavigatedFromAsync() { Departures++; return Release.Task; }
    }

    private sealed class RecordingView : ViewModelBase
    {
        public int Departures { get; private set; }
        public override Task OnNavigatedFromAsync() { Departures++; return Task.CompletedTask; }
    }

    private sealed class GatedDisposeStream : MemoryStream
    {
        public TaskCompletionSource DisposeEntered { get; } = Signal();
        public TaskCompletionSource DisposeRelease { get; } = Signal();
        public int DisposeCalls { get; private set; }
        public override async ValueTask DisposeAsync()
        {
            DisposeCalls++;
            DisposeEntered.SetResult();
            await DisposeRelease.Task;
            await base.DisposeAsync();
        }
    }

    private sealed class RecordingFile(GatedDisposeStream stream) : IUserFile
    {
        public string Name => "synthetic-report.pdf";
        public int Opens { get; private set; }
        public bool Disposed { get; private set; }
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default) { Opens++; return Task.FromResult<Stream>(stream); }
        public Task<Stream> OpenReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Dispose() => Disposed = true;
    }

    private sealed class RecordingPicker(IUserFile file) : IUserFileService
    {
        public int Calls { get; private set; }
        public Task<IUserFile?> SaveFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
        { Calls++; return Task.FromResult<IUserFile?>(file); }
        public Task<IUserFile?> OpenFileAsync(UserFilePickerRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class RecordingExporter : IPhaseOneReportExportService
    {
        public int Calls { get; private set; }
        public Task ExportSummaryPdfAsync(Stream destination, CancellationToken ct = default) { Calls++; return Task.CompletedTask; }
        public Task ExportSummaryCsvAsync(Stream destination, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ExportSummaryXlsxAsync(Stream destination, CancellationToken ct = default) => throw new NotSupportedException();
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

    private static void CaptureFixtureObservation(
        ref Exception? first, List<Exception> later, Exception failure)
    {
        if (first is null) first = failure;
        else if (!ReferenceEquals(first, failure)) AddFixtureFailure(later, failure);
    }

    private static Task RunOnSingleThreadAsync(Func<Task> body)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var context = new SingleThreadSynchronizationContext();
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                var running = body();
                running.ContinueWith(
                    task =>
                    {
                        if (task.IsFaulted)
                            completion.TrySetException(task.Exception!.InnerExceptions);
                        else if (task.IsCanceled)
                            completion.TrySetCanceled();
                        else
                            completion.TrySetResult();
                        context.Complete();
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                context.RunOnCurrentThread();
            }
            catch (Exception failure)
            {
                completion.TrySetException(failure);
                context.Complete();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        })
        {
            IsBackground = true,
        };
        thread.Start();
        return completion.Task;
    }

    private sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        public void RunOnCurrentThread()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                callback(state);
        }

        public void Complete()
        {
            try { _queue.CompleteAdding(); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            Complete();
            _queue.Dispose();
        }
    }
}
