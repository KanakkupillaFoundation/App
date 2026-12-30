using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LiveExchangeRateSessionTests
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<Avalonia.Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DueWhileOriginalProfileSettles_OneCallbackHandsBackAfterExactCycle(bool appWork)
    {
        var c = new DueCycleCase(appWork);
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            var timer = c.Clock.LastAutomatic;
            var observer = Assert.Single(RetainedCycleObservers(c.Session));
            Assert.False(c.Initial!.IsCompleted);
            c.FireActualDueOnce(timer);
            Assert.False(c.Initial!.IsCompleted);
            Assert.False(observer.IsCompleted);
            Assert.Equal(0, c.Service.RefreshCalls);
            Assert.Equal(0, c.Service.StatusCalls);
            c.ReleaseProfile();
            await c.WaitForFollowupAsync(timer);
            Assert.True(c.Initial!.IsCompletedSuccessfully);
            Assert.False(c.NewCycleEnteredBeforeOriginalTerminal);
            Assert.Equal(1, c.Service.RefreshCalls);
            Assert.Same(c.Refresh.Task, c.Service.OriginalTasks.Last());
            c.CompleteRefresh();
            await c.CurrentCycle!.WaitAsync(TimeSpan.FromSeconds(5));
            await observer.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, c.Service.RefreshCalls);
            Assert.Equal(0, c.Service.LegacyCalls);
            Assert.True(timer.CallbackCount == 1);
        }
        catch (Exception failure) { observation = failure; }
        finally { await c.SettleAsync(observation); }
    }

    [Fact]
    public async Task TwoDistinctOneShotDueCallbacks_CoalesceIntoOneEligibleFollowup()
    {
        var c = new DueCycleCase(appWork: true);
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            var first = c.Clock.LastAutomatic;
            c.FireActualDueOnce(first);
            c.Service.Status = c.Service.Status with
            { NextUpdateUtc = c.Clock.GetUtcNow().AddSeconds(30), IsStale = false };
            c.Service.PublishConfigurationStateChanged();
            var second = c.Clock.LastAutomatic;
            Assert.NotSame(first, second);
            Assert.True(first.IsDisposed);
            c.FireActualDueOnce(second);
            Assert.False(c.Initial!.IsCompleted);
            Assert.Equal(0, c.Service.RefreshCalls);
            c.ReleaseProfile();
            await c.WaitForFollowupAsync(second);
            Assert.False(c.NewCycleEnteredBeforeOriginalTerminal);
            c.CompleteRefresh();
            await c.CurrentCycle!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, c.Service.RefreshCalls);
            Assert.Equal(1, first.CallbackCount);
            Assert.Equal(1, second.CallbackCount);
        }
        catch (Exception failure) { observation = failure; }
        finally { await c.SettleAsync(observation); }
    }

    [Theory]
    [InlineData("background")]
    [InlineData("lock")]
    [InlineData("generation")]
    [InlineData("replacement")]
    [InlineData("disabled")]
    [InlineData("disposed")]
    [InlineData("app-closing")]
    public async Task DueIntentCannotReviveRetiredOrChangedOwner(string invalidation)
    {
        var c = new DueCycleCase(appWork: true, capacity: invalidation == "replacement" ? 2 : 1);
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            var timer = c.Clock.LastAutomatic;
            var observer = Assert.Single(RetainedCycleObservers(c.Session));
            if (invalidation == "generation")
            {
                // The saved real callback still carries the ORIGINAL scheduled generation.
                c.Data.InvalidateLifecycle();
                c.FireActualDueOnce(timer);
            }
            else
            {
                c.FireActualDueOnce(timer);
                switch (invalidation)
                {
                    case "background": c.Session.OnBackgrounded(); break;
                    case "lock": c.Lock.Configure(true); c.Lock.Lock(); break;
                    case "replacement":
                        c.Service.Status = c.Service.Status with
                        { KeyValidationState = LiveExchangeRateKeyValidationState.Pending };
                        c.Session.ConfigurationChanged();
                        c.RememberCurrentCycle();
                        break;
                    case "disabled":
                        c.Service.Status = c.Service.Status with { Enabled = false };
                        c.Service.PublishConfigurationStateChanged();
                        break;
                    case "disposed": c.Session.Dispose(); break;
                    case "app-closing":
                        c.CloseAdmission = c.ActualWork!.CloseAdmission();
                        Assert.False(c.CloseAdmission!.IsCompleted);
                        break;
                }
            }
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            await observer.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, c.Service.RefreshCalls);
            Assert.Equal(1, timer.CallbackCount);
        }
        catch (Exception failure) { observation = failure; }
        finally { await c.SettleAsync(observation); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlreadyQueuedOldTimerCallback_CannotReviveNewVersionOrSerial(bool replaceVersion)
    {
        var c = new DueCycleCase(appWork: false);
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            var oldTimer = c.Clock.LastAutomatic;
            if (replaceVersion)
            {
                c.Session.ConfigurationChanged();
                c.RememberCurrentCycle();
                await c.CurrentCycle!.WaitAsync(TimeSpan.FromSeconds(5));
            }
            else c.Service.PublishConfigurationStateChanged();
            Assert.True(oldTimer.IsDisposed);
            var current = RetainedInitialCycle(c.Session);
            c.Clock.Advance(oldTimer.Due);
            c.Service.Status = c.Service.Status with { IsStale = true };
            oldTimer.FireAlreadyQueued(); // Original public timer callback already queued before Dispose.
            Assert.Same(current, RetainedInitialCycle(c.Session));
            Assert.Equal(0, c.Service.RefreshCalls);
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            foreach (var observer in RetainedCycleObservers(c.Session)) await observer;
            Assert.Equal(0, c.Service.RefreshCalls);
            Assert.Equal(1, oldTimer.CallbackCount);
        }
        catch (Exception failure) { observation = failure; }
        finally { await c.SettleAsync(observation); }
    }

    [Theory]
    [InlineData("fresh")]
    [InlineData("backoff")]
    [InlineData("unavailable")]
    public async Task SettledDueIntentRechecksCurrentCacheAndRetryPolicy(string policy)
    {
        var c = new DueCycleCase(appWork: false);
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            var timer = c.Clock.LastAutomatic;
            var observer = Assert.Single(RetainedCycleObservers(c.Session));
            c.FireActualDueOnce(timer);
            // Safe memory can change before a different thread delivers its configuration event.
            c.Service.Status = policy switch
            {
                "fresh" => c.Service.Status with
                { IsStale = false, NextUpdateUtc = c.Clock.GetUtcNow().AddHours(6) },
                "backoff" => c.Service.Status with
                { Error = LiveExchangeRateError.NetworkUnavailable, RetryAfterUtc = c.Clock.GetUtcNow().AddMinutes(10) },
                _ => c.Service.Status with
                { IsConfigurationLoaded = false, Error = LiveExchangeRateError.ConfigurationLoading },
            };
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            await observer.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, c.Service.RefreshCalls);
            Assert.Equal(0, c.Service.StatusCalls);
            if (policy == "backoff") Assert.True(c.Clock.LastAutomatic.Due >= TimeSpan.FromMinutes(30));
            if (policy == "fresh") Assert.Equal(TimeSpan.FromHours(6).Add(TimeSpan.FromSeconds(1)), c.Clock.LastAutomatic.Due);
        }
        catch (Exception failure) { observation = failure; }
        finally { await c.SettleAsync(observation); }
    }

    [Fact]
    public async Task KnownNoEntryCapacityRefusal_RearmsActualOneShotWithoutRetirementFailure()
    {
        var c = new DueCycleCase(appWork: true);
        var blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? actualBlocker = null;
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            foreach (var observer in RetainedCycleObservers(c.Session)) await observer;
            var enteredBlocker = false;
            actualBlocker = c.ActualWork!.RunAsync(_ => { enteredBlocker = true; return blocker.Task; });
            Assert.True(enteredBlocker); // This genuine capacity1 operation owns the sole slot.
            var timer = c.Clock.LastAutomatic;
            for (var pressure = 0; pressure < 3; pressure++)
            {
                c.FireActualDueOnce(timer); // Each distinct real one-shot is fired once, never polled.
                var refused = await c.Work!.NoEntryAfter(pressure).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(actualBlocker.IsCompleted);
                Assert.True(refused.IsFaulted);
                Assert.Equal(0, c.Service.RefreshCalls);
                c.KnownNoEntryTasks.Add(refused);
                var retry = c.Clock.LastAutomatic;
                Assert.NotSame(timer, retry);
                Assert.True(retry.Due >= TimeSpan.FromSeconds(30));
                Assert.InRange(RetainedAutomaticOwnerCount(c.Session), 1, 2);
                timer = retry;
            }
            blocker.TrySetResult();
            await actualBlocker;
            c.FireActualDueOnce(timer);
            await c.WaitForFollowupAsync(timer, noEntryCount: 3);
            c.CompleteRefresh();
            await c.CurrentCycle!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, c.Service.RefreshCalls);
            var retirement = c.Session.DisposeAsync().AsTask();
            c.ExtraTasks.Add(retirement);
            await retirement; // An observed no-entry capacity refusal is not entered cleanup debt.
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            blocker.TrySetResult();
            c.ExtraTasks.Add(actualBlocker);
            await c.SettleAsync(observation);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DueCallbackDuringEagerCyclePrelude_WaitsForOriginalOperands(bool invalidateGeneration)
    {
        var c = new DueCycleCase(appWork: true);
        var held = new TaskCompletionSource<CurrentUserSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            foreach (var observer in RetainedCycleObservers(c.Session)) await observer;
            var timer = c.Clock.LastAutomatic;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            c.User.Read = _ => { entered.TrySetResult(); c.UserTasks.Enqueue(held.Task); return held.Task; };
            c.Work!.BeforeNextProducer = () =>
            {
                c.FireActualDueOnce(timer);
                if (invalidateGeneration) c.Data.InvalidateLifecycle();
            };
            c.Session.OnForegrounded();
            var original = RetainedInitialCycle(c.Session);
            Assert.NotNull(original);
            c.ExtraTasks.Add(original);
            if (invalidateGeneration)
            {
                await original!.WaitAsync(TimeSpan.FromSeconds(5));
                foreach (var observer in RetainedCycleObservers(c.Session)) await observer;
                Assert.False(entered.Task.IsCompleted);
                Assert.Equal(0, c.Service.RefreshCalls);
                return;
            }
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(original!.IsCompleted);
            Assert.Equal(0, c.Service.RefreshCalls);
            c.User.Read = _ => Task.FromResult(c.User.Snapshot);
            c.Clock.Advance(TimeSpan.FromSeconds(3));
            held.TrySetResult(c.User.Snapshot);
            c.ExtraTasks.Add(held.Task);
            await c.RefreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(original.IsCompleted);
            c.RememberCurrentCycle();
            c.CompleteRefresh();
            await c.CurrentCycle!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, timer.CallbackCount);
            Assert.Equal(1, c.Service.RefreshCalls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            held.TrySetResult(c.User.Snapshot);
            c.ExtraTasks.Add(held.Task);
            await c.SettleAsync(observation);
        }
    }

    [Fact]
    public async Task UnknownPreProducerFault_RemainsOwnedInsteadOfBeingCalledCapacityRefusal()
    {
        var c = new DueCycleCase(appWork: true);
        var failure = new System.IO.IOException("Unknown public work-port failure");
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            foreach (var observer in RetainedCycleObservers(c.Session)) await observer;
            var timer = c.Clock.LastAutomatic;
            c.Work!.FailNextWithoutProducer = failure;
            c.FireActualDueOnce(timer);
            c.RememberCurrentCycle();
            Assert.Same(timer, c.Clock.LastAutomatic);
            Assert.Equal(0, c.Service.RefreshCalls);
            c.ExpectedRetirementFailure = failure;
            var retirement = c.Session.DisposeAsync().AsTask();
            c.ExtraTasks.Add(retirement);
            Assert.Same(failure, await Assert.ThrowsAsync<System.IO.IOException>(() => retirement));
        }
        catch (Exception error) { observation = error; }
        finally { await c.SettleAsync(observation); }
    }

    [Fact]
    public async Task AsyncRetirementReenteredBeforeProducerReturn_JoinsPublishedOriginalHandles()
    {
        var c = new DueCycleCase(appWork: true);
        Task? reentrant = null;
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            foreach (var observer in RetainedCycleObservers(c.Session)) await observer;
            c.Work!.BeforeNextProducer = () =>
            {
                reentrant = c.Session.DisposeAsync().AsTask();
                Assert.False(reentrant.IsCompleted); // New owner's actual Task references are not returned yet.
            };
            c.Session.OnForegrounded();
            c.RememberCurrentCycle();
            Assert.NotNull(reentrant);
            c.ExtraTasks.Add(reentrant);
            await reentrant!;
            Assert.True(c.CurrentCycle!.IsCompleted);
            Assert.Equal(0, c.Service.RefreshCalls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            c.ExtraTasks.Add(reentrant);
            await c.SettleAsync(observation);
        }
    }

    [Fact]
    public async Task PriorSynchronousRetirementFailure_RemainsTheSameAsyncOutcome()
    {
        var c = new DueCycleCase(appWork: false);
        var failure = new InvalidOperationException("Original timer retirement failure");
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            c.Clock.LastAutomatic.DisposeAction = () => throw failure;
            var actual = Assert.Throws<AggregateException>(c.Session.Dispose);
            Assert.All(actual.InnerExceptions, error => Assert.Same(failure, error));
            Assert.NotEmpty(actual.InnerExceptions);
            c.ExpectedRetirementFailure = actual;
            var later = c.Session.DisposeAsync().AsTask();
            c.ExtraTasks.Add(later);
            Assert.Same(actual, await Assert.ThrowsAsync<AggregateException>(() => later));
        }
        catch (Exception error) { observation = error; }
        finally { await c.SettleAsync(observation); }
    }

    [Fact]
    public async Task ReentrantAsyncRetirement_WaitsForOriginalRemovalSequence()
    {
        var c = new DueCycleCase(appWork: false);
        Task? reentrant = null;
        Exception? observation = null;
        try
        {
            await c.HoldOriginalAndScheduleAsync();
            c.ReleaseProfile();
            await c.Initial!.WaitAsync(TimeSpan.FromSeconds(5));
            c.Clock.LastAutomatic.DisposeAction = () =>
            {
                reentrant = c.Session.DisposeAsync().AsTask();
                Assert.False(reentrant.IsCompleted);
            };
            c.Session.Dispose();
            Assert.NotNull(reentrant);
            c.ExtraTasks.Add(reentrant);
            await reentrant!;
        }
        catch (Exception failure) { observation = failure; }
        finally { await c.SettleAsync(observation); }
    }

    [Fact]
    public async Task DistinctActualCycleAndObserverFailures_PreserveRepeatedSameExceptionOccurrences()
    {
        var c = new DueCycleCase(appWork: true, capacity: 4);
        var failure = new System.IO.IOException("Same object from two distinct original work outcomes");
        Exception? observation = null;
        try
        {
            c.Work!.FailNextEnteredCycle = failure;
            await c.HoldOriginalAndScheduleAsync();
            c.Clock.Advance(TimeSpan.FromSeconds(3));
            c.ReleaseProfile();
            Assert.Same(failure, await Assert.ThrowsAsync<System.IO.IOException>(() => c.Initial!));
            c.VerifiedOutcomeTasks.Add(c.Initial!);
            var firstObserver = Assert.Single(RetainedCycleObservers(c.Session));
            Assert.Same(failure, await Assert.ThrowsAsync<System.IO.IOException>(() => firstObserver));
            c.VerifiedOutcomeTasks.Add(firstObserver);
            c.Work!.FailNextEnteredCycle = failure;
            c.Session.OnForegrounded();
            c.RememberCurrentCycle();
            Assert.NotSame(c.Initial, c.CurrentCycle);
            Assert.Same(failure, await Assert.ThrowsAsync<System.IO.IOException>(() => c.CurrentCycle!));
            c.VerifiedOutcomeTasks.Add(c.CurrentCycle!);
            var secondObserver = Assert.Single(RetainedCycleObservers(c.Session).Where(task => !ReferenceEquals(task, firstObserver)));
            Assert.Same(failure, await Assert.ThrowsAsync<System.IO.IOException>(() => secondObserver));
            c.VerifiedOutcomeTasks.Add(secondObserver);
            c.ExpectedRetirementOccurrences = [failure, failure, failure, failure];
            var retirement = c.Session.DisposeAsync().AsTask();
            c.ExtraTasks.Add(retirement);
            var outcome = await Assert.ThrowsAsync<AggregateException>(() => retirement);
            Assert.Equal(4, outcome.InnerExceptions.Count); // Two distinct cycles plus their attributed observer outcomes.
            Assert.All(outcome.InnerExceptions, error => Assert.Same(failure, error));
            Assert.Equal(0, c.Service.RefreshCalls);
        }
        catch (Exception error) { observation = error; }
        finally { await c.SettleAsync(observation); }
    }

    private static Task[] RetainedCycleObservers(LiveExchangeRateSession session)
    {
        var type = typeof(LiveExchangeRateSession);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var sync = type.GetField("_sync", flags)!.GetValue(session)!;
        lock (sync)
        {
            var owners = (System.Collections.IEnumerable)type.GetField("_automaticCycles", flags)!.GetValue(session)!;
            return owners.Cast<object>().Select(owner => owner.GetType().GetField("Completion")!.GetValue(owner))
                .OfType<Task>().ToArray(); // Actual references only; no private callback/field mutation.
        }
    }

    private static int RetainedAutomaticOwnerCount(LiveExchangeRateSession session)
    {
        var type = typeof(LiveExchangeRateSession);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var sync = type.GetField("_sync", flags)!.GetValue(session)!;
        lock (sync)
            return ((System.Collections.ICollection)type.GetField("_automaticCycles", flags)!.GetValue(session)!).Count;
    }

    private sealed class DueCycleCase
    {
        private readonly HeadlessUnitTestSession _ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        public readonly RecordingLiveRateService Service = new();
        public readonly LiveRateCurrentUser User = new();
        public readonly LiveRateNavigation Navigation = new();
        public readonly LiveRateLocalData Data = new();
        public readonly DueClock Clock = new();
        public readonly AppLockState Lock;
        public readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime? ActualWork;
        public readonly DueWork? Work;
        public readonly LiveExchangeRateSession Session;
        public readonly TaskCompletionSource<CurrentUserSnapshot> Profile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<LiveExchangeRateStatusDto> Refresh = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource RefreshEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly System.Collections.Concurrent.ConcurrentQueue<Task> UserTasks = new();
        public readonly List<Task?> ExtraTasks = [];
        public readonly HashSet<Task> KnownNoEntryTasks = [];
        public readonly HashSet<Task> VerifiedOutcomeTasks = [];
        public Task? Initial, CurrentCycle, CloseAdmission;
        public Exception? ExpectedRetirementFailure;
        public Exception[]? ExpectedRetirementOccurrences;
        public bool NewCycleEnteredBeforeOriginalTerminal;
        private readonly TaskCompletionSource _profileEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _profileReads;
        public DueCycleCase(bool appWork, int capacity = 1)
        {
            Lock = new AppLockState(Clock);
            Lock.Configure(false);
            if (appWork)
            {
                ActualWork = new(capacity: capacity);
                Work = new DueWork(ActualWork);
            }
            Session = new LiveExchangeRateSession(Service, User, Navigation, Lock, Data, Clock, Work);
            User.Read = _ =>
            {
                var first = Interlocked.Increment(ref _profileReads) == 1;
                if (!first)
                {
                    var current = RetainedInitialCycle(Session);
                    if (Initial is not null && !ReferenceEquals(current, Initial) && !Initial.IsCompleted)
                        NewCycleEnteredBeforeOriginalTerminal = true;
                }
                Task<CurrentUserSnapshot> task = first ? Profile.Task : Task.FromResult(User.Snapshot);
                UserTasks.Enqueue(task);
                if (first) _profileEntered.TrySetResult();
                return task;
            };
            Service.Refresh = _ => { RefreshEntered.TrySetResult(); return Refresh.Task; };
        }
        public async Task HoldOriginalAndScheduleAsync()
        {
            Session.Initialize();
            Session.MarkLocalDataReady();
            Initial = RetainedInitialCycle(Session);
            Assert.NotNull(Initial);
            await _profileEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Service.Status = Service.Status with { NextUpdateUtc = Clock.GetUtcNow().AddSeconds(30), IsStale = false };
            Service.PublishConfigurationStateChanged();
            Assert.NotNull(Clock.LastAutomatic);
        }
        public void FireActualDueOnce(DueClock.Entry timer)
        {
            Assert.Equal(0, timer.CallbackCount);
            Clock.Advance(timer.Due);
            Service.Status = Service.Status with { IsStale = true };
            timer.FireActual();
            Assert.Equal(1, timer.CallbackCount);
        }
        public void ReleaseProfile() => Profile.TrySetResult(User.Snapshot);
        public void RememberCurrentCycle()
        {
            CurrentCycle = RetainedInitialCycle(Session);
            Assert.NotNull(CurrentCycle);
            ExtraTasks.Add(CurrentCycle);
        }
        public async Task WaitForFollowupAsync(DueClock.Entry previous, int noEntryCount = 0)
        {
            if (Work is not null)
            {
                var refusedReturn = Work.NoEntryAfter(noEntryCount);
                await Task.WhenAny(RefreshEntered.Task, refusedReturn).WaitAsync(TimeSpan.FromSeconds(5));
                if (!RefreshEntered.Task.IsCompleted)
                {
                    var refused = await refusedReturn;
                    KnownNoEntryTasks.Add(refused);
                    var retry = await Clock.NextAutomaticAfter(previous).WaitAsync(TimeSpan.FromSeconds(5));
                    FireActualDueOnce(retry);
                }
            }
            await RefreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            RememberCurrentCycle();
            Assert.NotSame(Initial, CurrentCycle);
            Assert.True(Initial!.IsCompleted);
        }
        public void CompleteRefresh()
        {
            Service.Status = Service.Status with
            { IsStale = false, NextUpdateUtc = Clock.GetUtcNow().AddDays(1), Error = LiveExchangeRateError.None };
            Refresh.TrySetResult(Service.Status);
        }
        public async Task SettleAsync(Exception? observation)
        {
            var failures = new List<Exception>();
            void Keep(Exception error) { if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error); }
            if (observation is not null) Keep(observation);
            Profile.TrySetResult(User.Snapshot);
            CompleteRefresh();
            Task? retirement = null, uiRetirement = null;
            try
            {
                try { retirement = Session.DisposeAsync().AsTask(); } catch (Exception error) { Keep(error); }
                var verified = new HashSet<Task>(KnownNoEntryTasks);
                verified.UnionWith(VerifiedOutcomeTasks);
                bool Expected(Exception error) => ReferenceEquals(error, ExpectedRetirementFailure)
                    || ExpectedRetirementOccurrences is { } occurrences && error is AggregateException aggregate
                        && aggregate.InnerExceptions.Count == occurrences.Length
                        && aggregate.InnerExceptions.Zip(occurrences).All(pair => ReferenceEquals(pair.First, pair.Second));
                if ((ExpectedRetirementFailure is not null || ExpectedRetirementOccurrences is not null) && retirement is not null)
                {
                    try { await retirement; }
                    catch (Exception error)
                    {
                        if (Expected(error)) verified.Add(retirement);
                        else Keep(error);
                    }
                    foreach (var task in ExtraTasks.OfType<Task>().Where(task => task.IsFaulted && !verified.Contains(task)))
                    {
                        try { await task; }
                        catch (Exception error) { if (Expected(error)) verified.Add(task); else Keep(error); }
                    }
                }
                var originals = UserTasks.Concat(Service.OriginalTasks).Concat(ExtraTasks.OfType<Task>())
                    .Concat(new Task?[] { Initial, CurrentCycle, CloseAdmission, retirement, Profile.Task, Refresh.Task }.OfType<Task>());
                try { await OriginalUiTaskSettlement.JoinAsync(null, originals, verified, work: ActualWork); }
                catch (Exception error) { Keep(error); }
            }
            finally
            {
                try { uiRetirement = _ui.DisposeAsync().AsTask(); } catch (Exception error) { Keep(error); }
                if (uiRetirement is not null) try { await uiRetirement; } catch (Exception error) { Keep(error); }
            }
            if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException("Original due-cycle fixture failed.", failures);
        }
    }

    private sealed class DueWork(Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime actual) : IAppWorkLifetime
    {
        public Action? BeforeNextProducer;
        public Exception? FailNextWithoutProducer;
        public Exception? FailNextEnteredCycle;
        private readonly object _gate = new();
        private readonly List<Task> _refusals = [];
        private readonly List<(int Count, TaskCompletionSource<Task> Returned)> _waiting = [];
        public Task<Task> NoEntryAfter(int count)
        {
            lock (_gate)
            {
                if (_refusals.Count > count) return Task.FromResult(_refusals[count]);
                var returned = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiting.Add((count, returned));
                return returned.Task;
            }
        }
        public bool IsClosing => actual.IsClosing;
        public CancellationToken Stopping => actual.Stopping;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            var before = BeforeNextProducer;
            BeforeNextProducer = null;
            before?.Invoke();
            var entered = false;
            var injected = FailNextWithoutProducer;
            FailNextWithoutProducer = null;
            var enteredFailure = FailNextEnteredCycle;
            FailNextEnteredCycle = null;
            async Task FailAfterOriginal(Task original)
            {
                await original.ConfigureAwait(false);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(enteredFailure!).Throw();
            }
            var task = injected is null
                ? actual.RunAsync(token =>
                {
                    entered = true;
                    var original = operation(token);
                    return enteredFailure is null ? original : FailAfterOriginal(original);
                }, ct)
                : Task.FromException(injected); // Real public-port returned Task; no FX producer invoked.
            if (!entered)
                lock (_gate)
                {
                    _refusals.Add(task);
                    foreach (var pending in _waiting)
                        if (_refusals.Count > pending.Count) pending.Returned.TrySetResult(_refusals[pending.Count]);
                }
            return task;
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
            => actual.RunAsync(operation, ct);
        public Task CloseAdmission() => actual.CloseAdmission();
        public Task RequestStop() => actual.RequestStop();
        public Task CloseAsync() => actual.CloseAsync();
    }

    private sealed class DueClock : TimeProvider
    {
        private readonly LiveRateTimeProvider _actual = new();
        private readonly object _gate = new();
        private readonly List<Entry> _timers = [];
        private readonly List<(Entry Prior, TaskCompletionSource<Entry> Returned)> _waiting = [];
        public override DateTimeOffset GetUtcNow() => _actual.GetUtcNow();
        public override long TimestampFrequency => _actual.TimestampFrequency;
        public override long GetTimestamp() => _actual.GetTimestamp();
        public void Advance(TimeSpan amount) => _actual.Advance(amount);
        public Entry LastAutomatic { get { lock (_gate) return _timers.Last(x => x.Due >= TimeSpan.FromSeconds(30)); } }
        public Task<Entry> NextAutomaticAfter(Entry prior)
        {
            lock (_gate)
            {
                var next = _timers.Skip(_timers.IndexOf(prior) + 1).FirstOrDefault(x => x.Due >= TimeSpan.FromSeconds(30));
                if (next is not null) return Task.FromResult(next);
                var returned = new TaskCompletionSource<Entry>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiting.Add((prior, returned));
                return returned.Task;
            }
        }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Entry timer;
            lock (_gate)
            {
                timer = new Entry(_actual, callback, state, dueTime, period);
                _timers.Add(timer);
                if (dueTime >= TimeSpan.FromSeconds(30))
                    foreach (var pending in _waiting) pending.Returned.TrySetResult(timer);
            }
            return timer;
        }
        public sealed class Entry : ITimer
        {
            private readonly LiveRateTimeProvider.ManualTimer _actual;
            public readonly TimerCallback OriginalCallback;
            public readonly object? OriginalState;
            public readonly TimeSpan Due, Period;
            public Action? DisposeAction;
            private int _callbacks;
            public int CallbackCount => Volatile.Read(ref _callbacks);
            public bool IsDisposed => _actual.IsDisposed;
            public Entry(LiveRateTimeProvider provider, TimerCallback callback, object? state, TimeSpan due, TimeSpan period)
            {
                OriginalCallback = callback;
                OriginalState = state;
                Due = due;
                Period = period;
                _actual = (LiveRateTimeProvider.ManualTimer)provider.CreateTimer(_ =>
                { Interlocked.Increment(ref _callbacks); callback(state); }, null, due, period);
            }
            public void FireActual() => _actual.Fire();
            public void FireAlreadyQueued()
            { Interlocked.Increment(ref _callbacks); OriginalCallback(OriginalState); }
            public bool Change(TimeSpan dueTime, TimeSpan period) => _actual.Change(dueTime, period);
            public void Dispose() { _actual.Dispose(); DisposeAction?.Invoke(); }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    [Theory]
    [InlineData(LiveExchangeRateKeyValidationState.Pending)]
    [InlineData(LiveExchangeRateKeyValidationState.Rejected)]
    public async Task AutomaticForegroundCycle_DoesNotValidatePendingOrRejectedKeys(
        LiveExchangeRateKeyValidationState validation)
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(stale: true, validation: validation) };
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time);
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StatusChanged += () => delivered.TrySetResult();
        session.Initialize();
        session.MarkLocalDataReady();

        await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, service.RefreshCalls);
        Assert.Null(time.LastTimer);
    }

    [Fact]
    public async Task FreshTable_SchedulesOneProviderDueTimerAndSharesAcrossNavigation()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        var navigation = new LiveRateNavigation();
        using var session = CreateSession(service, time, navigation: navigation);
        var publications = 0;
        session.RatesChanged += () => Interlocked.Increment(ref publications);
        session.Initialize();
        session.MarkLocalDataReady();
        await WaitUntilAsync(() => time.LastTimer is not null);
        await WaitUntilAsync(() => Volatile.Read(ref publications) == 1);
        Assert.Equal(0, service.RefreshCalls);
        await session.RefreshAsync();
        navigation.Show(new ProtectedRateTestView());
        session.OnForegrounded();
        await WaitUntilAsync(() => service.StatusCalls >= 2);

        // One explicit call reaches the cache service; the automatic cycle never requests HTTP.
        Assert.Equal(1, service.RefreshCalls);
        Assert.Equal(1, Volatile.Read(ref publications));
        Assert.InRange(time.LastTimer!.Due, TimeSpan.FromHours(23), TimeSpan.FromDays(1));
    }

    [Fact]
    public async Task ProtectedLockAndUnlock_RepublishesTheSameCachedTableForTheNewVisit()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var freshTable = LiveRateTestData.Status();
        var service = new RecordingLiveRateService { Status = freshTable };
        var time = new LiveRateTimeProvider();
        var appLock = new AppLockState(time);
        appLock.Configure(true);
        appLock.Unlock();
        var localData = new LiveRateLocalData();
        var navigation = new LiveRateNavigation();
        using var session = new LiveExchangeRateSession(service, new LiveRateCurrentUser(),
            navigation, appLock, localData, time);
        var lifecycle = new AppLifecycleCoordinator(appLock, navigation,
            localDataOperations: localData, liveExchangeRates: session);
        var initialTable = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var unlockedTable = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publications = new System.Collections.Concurrent.ConcurrentQueue<LiveExchangeRateStatusDto>();
        var freshPublications = 0;
        session.RatesChanged += () =>
        {
            var status = service.GetCachedStatus();
            publications.Enqueue(status);
            if (!status.IsConfigurationLoaded || !status.Enabled || status.AsOfUtc != freshTable.AsOfUtc)
                return;
            var count = Interlocked.Increment(ref freshPublications);
            if (count == 1) initialTable.TrySetResult(status);
            else if (count == 2) unlockedTable.TrySetResult(status);
        };
        session.Initialize();
        session.MarkLocalDataReady();
        Assert.Equal(freshTable, await initialTable.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        await ui.Dispatch(() =>
        {
            Dispatcher.UIThread.RunJobs();
            lifecycle.OnBackgrounded();
            Dispatcher.UIThread.RunJobs();
            Assert.False(appLock.IsUnlocked);
            Assert.True(localData.Generation > 0);
        }, CancellationToken.None);
        var publicationsAtLock = publications.Count;
        var readsAtLock = service.StatusCalls;
        var reloading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var protectedCache = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Read = ct =>
        {
            reloading.TrySetResult();
            return protectedCache.Task.WaitAsync(ct);
        };
        await ui.Dispatch(() =>
        {
            // Protected service memory is unavailable until the unlocked visit reloads its cache.
            service.Status = freshTable with
            {
                IsConfigurationLoaded = false,
                Error = LiveExchangeRateError.ConfigurationLoading,
            };
            service.PublishConfigurationStateChanged();
            lifecycle.OnForegrounded();
            session.MarkLocalDataReady();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(publicationsAtLock, publications.Count);
            Assert.Equal(readsAtLock, service.StatusCalls);
            Assert.Equal(0, service.RefreshCalls);
        }, CancellationToken.None);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.RefreshAsync());
        try
        {
            await ui.Dispatch(() =>
            {
                appLock.Unlock();
                navigation.Show(new ProtectedRateTestView());
                session.MarkLocalDataReady();
                lifecycle.OnForegrounded();
            }, CancellationToken.None);
            await reloading.Task.WaitAsync(TimeSpan.FromSeconds(5));
            service.Status = freshTable;
            protectedCache.SetResult(freshTable);
            Assert.Equal(freshTable, await unlockedTable.Task.WaitAsync(TimeSpan.FromSeconds(5)));

            await ui.Dispatch(() =>
            {
                Dispatcher.UIThread.RunJobs();
                // The same visit's repeated configuration delivery must not republish its table.
                service.PublishConfigurationStateChanged();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, Volatile.Read(ref freshPublications));
                Assert.Equal(0, service.RefreshCalls);
            }, CancellationToken.None);
        }
        finally { protectedCache.TrySetResult(freshTable); }
    }

    [Fact]
    public async Task ProviderExpiry_PublishesStaleAgeThenRefreshesAndSchedulesNextTable()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        service.Read = _ =>
        {
            service.Status = service.Status with { IsStale = time.GetUtcNow() >= service.Status.NextUpdateUtc };
            return Task.FromResult(service.Status);
        };
        var newTable = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Refresh = _ =>
        {
            service.Status = service.Status with
            {
                AsOfUtc = time.GetUtcNow(),
                LastFetchUtc = time.GetUtcNow(),
                NextUpdateUtc = time.GetUtcNow().AddDays(1),
                IsStale = false,
            };
            return Task.FromResult(service.Status);
        };
        using var session = CreateSession(service, time);
        var publications = 0;
        session.RatesChanged += () =>
        {
            if (Interlocked.Increment(ref publications) == 3) newTable.TrySetResult();
        };
        session.Initialize();
        session.MarkLocalDataReady();
        await WaitUntilAsync(() => time.LastTimer is not null);
        await WaitUntilAsync(() => Volatile.Read(ref publications) == 1);
        await Task.Delay(10); // Let the completed initial scheduling task return before firing fake time.
        time.Advance(TimeSpan.FromDays(1).Add(TimeSpan.FromSeconds(2)));
        service.Status = service.Status with { IsStale = time.GetUtcNow() >= service.Status.NextUpdateUtc };
        time.LastTimer!.Fire();

        await newTable.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, service.RefreshCalls);
        Assert.Equal(3, Volatile.Read(ref publications)); // Initial, aged cache, new provider table.
    }

    [Fact]
    public async Task BackgroundWithoutPin_CancelsInFlightProviderBeforeSensitiveDraftEvent()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(stale: true) };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestToken = default;
        service.Refresh = async ct =>
        {
            requestToken = ct;
            entered.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
            catch (OperationCanceledException) { canceled.TrySetResult(); throw; }
            return service.Status;
        };
        using var session = CreateSession(service, new LiveRateTimeProvider());
        var draftsClearedAfterCancellation = false;
        session.SensitiveDraftsInvalidated += () => draftsClearedAfterCancellation = requestToken.IsCancellationRequested;
        session.Initialize();
        session.MarkLocalDataReady();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        session.OnBackgrounded();
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitUntilAsync(() => draftsClearedAfterCancellation);

        Assert.True(draftsClearedAfterCancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.RefreshAsync());
    }

    [Fact]
    public async Task ReplacedProfile_DisposesLateProviderPresentation()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(stale: true) };
        var user = new LiveRateCurrentUser();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateProfileRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalId = user.Snapshot.UserId;
        user.Read = _ =>
        {
            if (user.Snapshot.UserId != originalId) lateProfileRead.TrySetResult();
            return Task.FromResult(user.Snapshot);
        };
        service.Refresh = _ => { entered.TrySetResult(); return completion.Task; };
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time, user: user);
        var publications = 0;
        session.RatesChanged += () => Interlocked.Increment(ref publications);
        session.Initialize();
        session.MarkLocalDataReady();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitUntilAsync(() => Volatile.Read(ref publications) == 1);
        user.Snapshot = user.Snapshot with { UserId = Guid.NewGuid() };

        completion.SetResult(service.Status with { AsOfUtc = LiveRateTestData.Now });
        await lateProfileRead.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, Volatile.Read(ref publications)); // Only the initial stale cache belongs to the original profile.
        Assert.DoesNotContain(time.Timers, timer => timer.Due >= TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task ConfigurationChange_DoesNotFetchSavedReplacementAndUnchangedErrorsDoNotReloadValuations()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time);
        var valuationChanges = 0;
        var statusChanges = 0;
        session.RatesChanged += () => Interlocked.Increment(ref valuationChanges);
        session.StatusChanged += () => Interlocked.Increment(ref statusChanges);
        session.Initialize();
        session.MarkLocalDataReady();
        await WaitUntilAsync(() => time.Timers.Any(timer => timer.Due >= TimeSpan.FromSeconds(30)));
        service.Status = service.Status with
        {
            KeyValidationState = LiveExchangeRateKeyValidationState.Pending,
            Error = LiveExchangeRateError.InvalidKey,
        };

        session.ConfigurationChanged();
        await WaitUntilAsync(() => Volatile.Read(ref statusChanges) == 2);

        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(1, Volatile.Read(ref valuationChanges));
        Assert.True(time.Timers.Last(timer => timer.Due >= TimeSpan.FromSeconds(30)).IsDisposed);
    }

    [Fact]
    public async Task ProtectedCompletion_PublishesDuringAnOutstandingReadWithoutStartingAnotherRequest()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var unknown = LiveRateTestData.Status() with
        {
            IsConfigurationLoaded = false,
            Error = LiveExchangeRateError.ConfigurationLoading,
        };
        var service = new RecordingLiveRateService { Status = unknown };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Read = _ => { entered.TrySetResult(); return completion.Task; };
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publications = 0;
        session.StatusChanged += () =>
        {
            Interlocked.Increment(ref publications);
            published.TrySetResult();
        };
        session.Initialize();
        session.MarkLocalDataReady();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            service.Status = LiveRateTestData.Status(validation: LiveExchangeRateKeyValidationState.Pending);

            service.PublishConfigurationStateChanged();
            await published.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(1, service.StatusCalls);
            Assert.Equal(0, service.RefreshCalls);
            Assert.DoesNotContain(time.Timers, timer => timer.Due >= TimeSpan.FromSeconds(30));
            Assert.Equal(1, Volatile.Read(ref publications));
        }
        finally { completion.TrySetResult(unknown); }
    }

    [Fact]
    public async Task QueuedPublicationsAndTimerScheduling_UseTheNewestCompletedConfiguration()
    {
        var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var unknown = LiveRateTestData.Status() with
        {
            IsConfigurationLoaded = false,
            Error = LiveExchangeRateError.ConfigurationLoading,
        };
        var service = new RecordingLiveRateService { Status = unknown };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Read = _ => { entered.TrySetResult(); return completion.Task; };
        var time = new LiveRateTimeProvider();
        LiveExchangeRateSession? session = null;
        Task? firstPublisher = null, secondPublisher = null, initialCycle = null, disposal = null;
        var settledInDispatcher = false;
        var failures = new List<Exception>();
        void Keep(Exception failure)
        {
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        }
        void Attempt(Action action) { try { action(); } catch (Exception failure) { Keep(failure); } }
        void Join(Task? task)
        {
            if (task is not null) Attempt(() => task.GetAwaiter().GetResult());
        }
        var publications = 0;
        var earlier = LiveRateTestData.Status() with { NextUpdateUtc = LiveRateTestData.Now.AddMinutes(10) };
        var latest = earlier with { NextUpdateUtc = LiveRateTestData.Now.AddHours(6) };
        try
        {
            var currentSession = CreateSession(service, time);
            session = currentSession;
            currentSession.StatusChanged += () => Interlocked.Increment(ref publications);
            currentSession.Initialize();
            currentSession.MarkLocalDataReady();
            initialCycle = RetainedInitialCycle(currentSession);
            Assert.NotNull(initialCycle);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await ui.Dispatch(() =>
            {
                var dispatcher = Dispatcher.UIThread;
                try
                {
                    Assert.NotNull(Avalonia.Application.Current);
                    Assert.True(dispatcher.CheckAccess());

                    // Retain each original before observing its bounded wait; entry is independently off-UI.
                    service.Status = earlier;
                    OriginalUiBackgroundWork.Start(service.PublishConfigurationStateChanged, out firstPublisher);
                    firstPublisher.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    service.Status = latest;
                    OriginalUiBackgroundWork.Start(service.PublishConfigurationStateChanged, out secondPublisher);
                    secondPublisher.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    Assert.Equal(0, Volatile.Read(ref publications));

                    dispatcher.RunJobs();

                    Assert.Equal(1, Volatile.Read(ref publications));
                    Assert.Equal(1, service.StatusCalls);
                    Assert.Equal(0, service.RefreshCalls);
                    var automaticTimers = time.Timers.Where(timer => timer.Due >= TimeSpan.FromSeconds(30)).ToArray();
                    Assert.Equal(2, automaticTimers.Length);
                    Assert.True(automaticTimers[0].IsDisposed);
                    Assert.Equal(TimeSpan.FromHours(6).Add(TimeSpan.FromSeconds(1)), automaticTimers[1].Due);
                }
                catch (Exception failure) { Keep(failure); }
                finally
                {
                    // Release the SAME held read before joining its original cycle, while the UI scope lives.
                    settledInDispatcher = true;
                    completion.TrySetResult(earlier);
                    Join(firstPublisher);
                    Join(secondPublisher);
                    Join(initialCycle);
                    Attempt(() => dispatcher.RunJobs());
                    Attempt(currentSession.Dispose);
                }
            }, CancellationToken.None);
        }
        catch (Exception failure) { Keep(failure); }
        finally
        {
            completion.TrySetResult(earlier);
            if (!settledInDispatcher)
            {
                Join(firstPublisher);
                Join(secondPublisher);
                Join(initialCycle);
                if (session is not null) Attempt(session.Dispose);
            }
            try { disposal = ui.DisposeAsync().AsTask(); }
            catch (Exception failure) { Keep(failure); }
            if (disposal is not null)
            {
                try { await disposal; }
                catch (Exception failure) { Keep(failure); }
            }
        }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original queued live-rate fixture settlement failed.", failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateDisableOrLifecycleInvalidation_RemovesThePreviousValuationAndDueTimer(bool unknown)
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time);
        var statusChanges = 0;
        var valuationChanges = 0;
        session.StatusChanged += () => Interlocked.Increment(ref statusChanges);
        session.RatesChanged += () => Interlocked.Increment(ref valuationChanges);
        session.Initialize();
        session.MarkLocalDataReady();
        await WaitUntilAsync(() => time.LastTimer is not null && Volatile.Read(ref statusChanges) == 1);
        var originalTimer = time.LastTimer!;
        var reads = service.StatusCalls;
        service.Status = unknown
            ? service.Status with { IsConfigurationLoaded = false, Error = LiveExchangeRateError.ConfigurationLoading }
            : service.Status with { Enabled = false };

        service.PublishConfigurationStateChanged();
        await WaitUntilAsync(() => Volatile.Read(ref statusChanges) == 2);

        Assert.Equal(2, Volatile.Read(ref valuationChanges));
        Assert.Equal(reads, service.StatusCalls);
        Assert.Equal(0, service.RefreshCalls);
        Assert.True(originalTimer.IsDisposed);
        Assert.Single(time.Timers);
    }

    [Fact]
    public async Task PassiveTransientRetry_IsAtLeastThirtyMinutes()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService
        {
            Status = LiveRateTestData.Status(stale: true, error: LiveExchangeRateError.NetworkUnavailable)
                with
            { RetryAfterUtc = LiveRateTestData.Now.AddMinutes(5) },
        };
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time);
        session.Initialize();
        session.MarkLocalDataReady();
        await WaitUntilAsync(() => time.LastTimer is not null);

        Assert.True(time.LastTimer!.Due >= TimeSpan.FromMinutes(30));
    }

    [Fact]
    public async Task PreSetup_CannotStartProviderWork()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(stale: true) };
        var user = new LiveRateCurrentUser { Snapshot = new(null, Kanakkupilla.Domain.Enums.Currency.INR, false) };
        var time = new LiveRateTimeProvider();
        using var session = CreateSession(service, time, user: user);
        session.Initialize();
        session.MarkLocalDataReady();
        await session.RefreshAsync();

        Assert.Equal(0, service.RefreshCalls);
        Assert.Null(time.LastTimer);
    }

    [Fact]
    public async Task LockedProfile_CannotStartProviderWork()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(stale: true) };
        var time = new LiveRateTimeProvider();
        var appLock = new AppLockState(time);
        appLock.Configure(true);
        using var session = new LiveExchangeRateSession(service, new LiveRateCurrentUser(),
            new LiveRateNavigation(), appLock, new LiveRateLocalData(), time);
        session.Initialize();
        session.MarkLocalDataReady();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.RefreshAsync());
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, service.StatusCalls);
        Assert.Null(time.LastTimer);
    }

    [Fact]
    public async Task ThrowingOptionalSession_CannotPreventBackgroundProtection()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var time = new LiveRateTimeProvider();
        var appLock = new AppLockState(time);
        appLock.Configure(true);
        appLock.Unlock();
        var localData = new LiveRateLocalData();
        var navigation = new LiveRateNavigation();
        var optionalProvider = RecordingServiceProxy.Create<ILiveExchangeRateSession>((_, _) =>
            throw new InvalidOperationException("Synthetic optional-session callback failure"));
        var lifecycle = new AppLifecycleCoordinator(appLock, navigation,
            localDataOperations: localData, liveExchangeRates: optionalProvider);

        lifecycle.OnBackgrounded();
        await WaitUntilAsync(() => navigation.CurrentView is Kanakkupilla.UI.ViewModels.LockViewModel);

        Assert.False(appLock.IsUnlocked);
        Assert.True(localData.Generation > 0);
    }

    [Fact]
    public async Task ThrowingProviderCancellationCallback_CannotPreventCoreBackgroundLock()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(stale: true) };
        var time = new LiveRateTimeProvider();
        var appLock = new AppLockState(time);
        appLock.Configure(true);
        appLock.Unlock();
        var localData = new LiveRateLocalData();
        var navigation = new LiveRateNavigation();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Refresh = async ct =>
        {
            using var registration = ct.Register(() => throw new InvalidOperationException("Synthetic callback failure"));
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return service.Status;
        };
        using var session = new LiveExchangeRateSession(service, new LiveRateCurrentUser(),
            navigation, appLock, localData, time);
        session.Initialize();
        session.MarkLocalDataReady();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var lifecycle = new AppLifecycleCoordinator(appLock, navigation,
            localDataOperations: localData, liveExchangeRates: session);

        lifecycle.OnBackgrounded();
        await WaitUntilAsync(() => navigation.CurrentView is Kanakkupilla.UI.ViewModels.LockViewModel);

        Assert.False(appLock.IsUnlocked);
        Assert.True(localData.Generation > 0);
    }

    private static LiveExchangeRateSession CreateSession(
        RecordingLiveRateService service,
        LiveRateTimeProvider time,
        LiveRateCurrentUser? user = null,
        LiveRateNavigation? navigation = null)
    {
        var appLock = new AppLockState(time);
        appLock.Configure(false);
        return new LiveExchangeRateSession(service, user ?? new LiveRateCurrentUser(),
            navigation ?? new LiveRateNavigation(), appLock, new LiveRateLocalData(), time);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The bounded fake lifecycle event did not complete.");
            await Task.Delay(1);
        }
    }

    private sealed class ProtectedRateTestView : Kanakkupilla.UI.ViewModels.ViewModelBase
    {
        public override string Title => "Another protected local view";
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OriginalSessionExpiredSetupDoesNotEnterLaterProviderRefresh(bool holdProfile)
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        var user = new LiveRateCurrentUser();
        var session = CreateSession(service, time, user);
        var profile = new TaskCompletionSource<CurrentUserSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? initial = null;
        Task<LiveExchangeRateStatusDto>? actual = null;
        var beforeStatus = 0;
        Exception? observation = null;
        try
        {
            session.Initialize();
            session.MarkLocalDataReady();
            initial = RetainedInitialCycle(session);
            await WaitUntilAsync(() => time.LastTimer is not null);
            if (initial is not null) await initial;
            if (holdProfile) user.Read = _ => { entered.TrySetResult(); return profile.Task; };
            else service.Read = _ => { entered.TrySetResult(); return status.Task; };
            beforeStatus = service.StatusCalls;
            actual = session.BeginRefreshAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            time.Advance(TimeSpan.FromSeconds(3));
            if (!holdProfile) time.FireObservationTimers();
            Assert.False(actual.IsCompleted); // The entered original still owns settlement.
            Assert.Equal(0, service.RefreshCalls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            profile.TrySetResult(user.Snapshot);
            status.TrySetResult(service.Status);
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { initial, actual }, owner: session);
        }
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(beforeStatus + (holdProfile ? 0 : 1), service.StatusCalls);
    }

    [Fact]
    public async Task OriginalSessionKeepsEnteredHttpAndCannotPublishAfterForegroundInvalidation()
    {
        await using var ui = HeadlessUnitTestSession.StartNew(typeof(LiveExchangeRateSessionTests));
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        var session = CreateSession(service, time);
        var release = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publications = 0;
        var atDeparture = 0;
        Task? initial = null;
        Task<LiveExchangeRateStatusDto>? actual = null;
        Exception? observation = null;
        var verified = new HashSet<Task>();
        try
        {
            session.Initialize();
            session.MarkLocalDataReady();
            initial = RetainedInitialCycle(session);
            await WaitUntilAsync(() => time.LastTimer is not null);
            if (initial is not null) await initial;
            service.Refresh = _ => { entered.TrySetResult(); return release.Task; };
            session.RatesChanged += () => publications++;
            actual = session.BeginRefreshAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            session.OnBackgrounded();
            await ui.Dispatch(() => Dispatcher.UIThread.RunJobs(), CancellationToken.None);
            atDeparture = publications;
            Assert.False(actual.IsCompleted);
            Assert.Same(release.Task, service.OriginalTasks.Last());
            Assert.Equal(1, service.RefreshCalls);
            Assert.Equal(0, service.LegacyCalls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(service.Status);
            if (observation is null && actual is not null)
            {
                try { await actual; }
                catch (OperationCanceledException) { verified.Add(actual); }
                catch (Exception unexpected) { observation = unexpected; }
            }
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { initial, actual }, verified, owner: session);
        }
        await ui.Dispatch(() => Dispatcher.UIThread.RunJobs(), CancellationToken.None);
        Assert.Equal(atDeparture, publications);
    }

    // Observe the SAME existing cycle; never substitute a completion proxy or create work.
    private static Task? RetainedInitialCycle(LiveExchangeRateSession session)
        => (Task?)typeof(LiveExchangeRateSession)
            .GetField("_cycle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(session);


}
