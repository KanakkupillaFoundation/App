using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LocalNotificationActivationRouterTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColdStartActivation_WaitsForStartupPolicyAndAnyRequiredUnlock(bool pinEnabled)
    {
        var activation = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), Guid.NewGuid());
        var platform = new RecordingNotificationService(activation);
        var lockState = new AppLockState(TimeProvider.System);
        var navigation = new RecordingNavigationService(current: null);
        var router = CreateRouter(platform, lockState, navigation);
        Assert.True(lockState.IsUnlocked); // Persisted policy has not been initialized yet.

        router.Initialize();

        Assert.Null(navigation.ClearedTo);
        Assert.Same(activation, platform.PendingActivation);
        lockState.Configure(pinEnabled);
        if (pinEnabled) lockState.Lock();
        navigation.SetCurrent(new PlaceholderViewModel()); // Startup reached an initialized destination.
        if (pinEnabled)
        {
            Assert.False(router.TryRoutePending());
            Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
            Assert.Same(activation, platform.PendingActivation);
            lockState.Unlock();
            navigation.SetCurrent(new PlaceholderViewModel()); // Fresh verification completed.
        }

        Assert.True(router.TryRoutePending());
        Assert.Equal(typeof(PlanViewModel), navigation.ClearedTo);
        Assert.Null(platform.PendingActivation);
    }

    [Fact]
    public void LockedActivation_RoutesToLockWithoutConsumingDestination()
    {
        var platform = new RecordingNotificationService(
            new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), Guid.NewGuid()));
        var lockState = new RecordingLockState(isUnlocked: false);
        var navigation = new RecordingNavigationService(new PlaceholderViewModel());
        var router = CreateRouter(platform, lockState, navigation);

        router.Initialize();

        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
        Assert.NotNull(platform.PendingActivation);
    }

    [Fact]
    public void UnlockedPendingActivation_RoutesAndConsumesPlatformPayload()
    {
        var platform = new RecordingNotificationService(
            new LocalNotificationActivation("plans/subscription/abc", Guid.NewGuid(), Guid.NewGuid()));
        var lockState = new RecordingLockState(isUnlocked: true);
        var navigation = new RecordingNavigationService(new PlaceholderViewModel());
        var router = CreateRouter(platform, lockState, navigation);

        router.Initialize();

        Assert.Equal(typeof(PlanViewModel), navigation.ClearedTo);
        Assert.Null(platform.PendingActivation);
    }

    [Theory]
    [InlineData("accounts/abc", typeof(AccountListViewModel))]
    [InlineData("budgets/abc", typeof(BudgetListViewModel))]
    [InlineData("goals/abc", typeof(GoalListViewModel))]
    [InlineData("setup", typeof(SetupWizardViewModel))]
    [InlineData("alerts/abc", typeof(AlertsCenterViewModel))]
    public void Activation_RoutesToRelevantLocalScreen(string route, Type expected)
    {
        var platform = new RecordingNotificationService(
            new LocalNotificationActivation(route, Guid.NewGuid(), Guid.NewGuid()));
        var navigation = new RecordingNavigationService(new PlaceholderViewModel());
        var router = CreateRouter(
            platform,
            new RecordingLockState(isUnlocked: true),
            navigation);

        router.Initialize();

        Assert.Equal(expected, navigation.ClearedTo);
    }

    [Fact]
    public void AccountActivation_WithValidAccountId_OpensExactAccountAfterClearingHistory()
    {
        var accountId = Guid.NewGuid();
        var platform = new RecordingNotificationService(
            new LocalNotificationActivation($"accounts/{accountId:N}", Guid.NewGuid(), Guid.NewGuid()));
        var navigation = new RecordingNavigationService(new PlaceholderViewModel());
        var router = CreateRouter(
            platform,
            new RecordingLockState(isUnlocked: true),
            navigation);

        router.Initialize();

        Assert.Equal(typeof(AccountListViewModel), navigation.ClearedTo);
        Assert.Equal(typeof(AccountDetailViewModel), navigation.ConfiguredTo);
        Assert.Equal(accountId, navigation.ConfiguredAccountId);
        Assert.Null(platform.PendingActivation);
    }

    [Fact]
    public void PendingActivation_DoesNotBypassQuickStart()
    {
        var activation = new LocalNotificationActivation(
            "accounts/abc",
            Guid.NewGuid(),
            Guid.NewGuid());
        var platform = new RecordingNotificationService(activation);
        var setup = (SetupWizardViewModel)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(SetupWizardViewModel));
        var navigation = new RecordingNavigationService(setup);
        var router = CreateRouter(
            platform,
            new RecordingLockState(isUnlocked: true),
            navigation);

        router.Initialize();

        Assert.Null(navigation.ClearedTo);
        Assert.Same(activation, platform.PendingActivation);
    }

    [Fact]
    public Task BackgroundActivation_KeepsActualDispatcherTaskPendingUntilItsCallbackRuns()
        => WithUiTaskAsync(async () =>
        {
            var platform = new RecordingNotificationService(null);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                router.Initialize();

                // Keep the real UI thread occupied while the original background event
                // queues its operation. The event itself must not wait for UI dispatch.
                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(new("plans/emi/abc", Guid.NewGuid(), null)), out publisher);
                publisher.GetAwaiter().GetResult();

                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);
                Assert.Equal(1, work.ProducerInvocations);
                Assert.False(actual.IsCompleted);
                Assert.Null(navigation.ClearedTo);
                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult();
                Assert.Equal(typeof(PlanViewModel), navigation.ClearedTo);
                Assert.Null(platform.PendingActivation);
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task QueuedActivation_RetirementSuppressesNavigationButStillJoinsOriginalQueue(bool closeWork)
        => WithUiTaskAsync(async () =>
        {
            var platform = new RecordingNotificationService(null);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                router.Initialize();
                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(new("accounts/abc", Guid.NewGuid(), null)), out publisher);
                publisher.GetAwaiter().GetResult();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);
                Assert.Equal(1, work.ProducerInvocations);
                Assert.False(actual.IsCompleted);

                if (closeWork) _ = work.CloseAdmission();
                else router.Dispose();
                Assert.False(actual.IsCompleted); // Retirement does not cancel the queued operation.
                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult();

                Assert.Null(navigation.ClearedTo);
                Assert.NotNull(platform.PendingActivation);
                Assert.False(router.TryRoutePending());
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Fact]
    public Task ClosedAdmission_RefusesBeforeActivationStateOrDispatcherProducerIsInvoked()
        => WithUiAsync(() =>
        {
            var platform = new RecordingNotificationService(null);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            using var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            router.Initialize();
            work.CloseAdmission();
            Task.Run(() => platform.PublishActivation(new("plans/emi/abc", Guid.NewGuid(), null)))
                .GetAwaiter().GetResult();

            var refusal = Assert.IsAssignableFrom<Task>(work.LastActual);
            Assert.True(refusal.IsFaulted);
            Assert.Equal(0, work.ProducerInvocations);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(navigation.ClearedTo);
            Assert.NotNull(platform.PendingActivation);
            Assert.False(router.TryRoutePending());
        });

    [Fact]
    public Task DispatcherFailure_RemainsTheOriginalAdmittedTaskOutcome()
        => WithUiTaskAsync(async () =>
        {
            var originalFailure = new InvalidOperationException("Original navigation failed.");
            var platform = new RecordingNotificationService(null);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel())
            {
                NavigationFailure = originalFailure,
            };
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            HashSet<Task> verifiedFailures = [];
            try
            {
                router.Initialize();
                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(new("plans/emi/abc", Guid.NewGuid(), null)), out publisher);
                publisher.GetAwaiter().GetResult();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);
                Assert.False(actual.IsCompleted);
                Dispatcher.UIThread.RunJobs();

                Assert.Same(originalFailure, Assert.Throws<InvalidOperationException>(
                    () => actual.GetAwaiter().GetResult()));
                Assert.True(actual.IsFaulted);
                verifiedFailures.Add(actual);
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], verifiedFailures, owner: router);
            }
        });

    [Fact]
    public Task BackgroundActivation_OverlappingCurrentRouteRetainsCapturedQueuedPayload()
        => WithUiTaskAsync(async () =>
        {
            var first = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), null);
            var second = new LocalNotificationActivation("goals/abc", Guid.NewGuid(), null);
            var platform = new RecordingNotificationService(first);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                navigation.BeforeCurrentViewRead = () =>
                {
                    OriginalUiBackgroundWork.Start(() => platform.PublishActivation(second), out publisher);
                    publisher.GetAwaiter().GetResult();
                };

                // A holds its original payload before this getter publishes B from
                // a background thread. A then clears the platform's newer payload.
                router.Initialize();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);
                Assert.Equal(typeof(PlanViewModel), navigation.ClearedTo);
                Assert.False(actual.IsCompleted);
                Assert.Null(platform.PendingActivation);
                navigation.SetCurrent(new PlaceholderViewModel());

                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult();

                Assert.Equal(typeof(GoalListViewModel), navigation.ClearedTo);
                Assert.Null(platform.PendingActivation);
                Assert.False(router.TryRoutePending());
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task QueuedAccountActivation_ReentrantRetirementSuppressesRemainingEffects(
        bool closeWork, bool retireBeforeConfiguration)
        => WithUiTaskAsync(async () =>
        {
            var accountId = Guid.NewGuid();
            var platform = new RecordingNotificationService(null);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                router.Initialize();
                Action retire = () =>
                {
                    if (closeWork) _ = work.CloseAdmission();
                    else router.Dispose();
                };
                if (retireBeforeConfiguration) navigation.BeforeAccountConfiguration = retire;
                else navigation.AfterNavigateAndClear = retire;

                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(
                    new($"accounts/{accountId:N}", Guid.NewGuid(), null)), out publisher);
                publisher.GetAwaiter().GetResult();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);
                Assert.False(actual.IsCompleted);
                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult(); // Retirement still joins the original operation.

                Assert.Equal(typeof(AccountListViewModel), navigation.ClearedTo);
                if (retireBeforeConfiguration)
                {
                    Assert.Equal(typeof(AccountDetailViewModel), navigation.ConfiguredTo);
                    Assert.Equal(Guid.Empty, navigation.ConfiguredAccountId);
                }
                else
                {
                    Assert.Null(navigation.ConfiguredTo);
                    Assert.Null(navigation.ConfiguredAccountId);
                }
                Assert.False(router.TryRoutePending());
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Fact]
    public Task QueuedActivation_AlreadyConsumedDirectlySettlesWithoutRoutingAgain()
        => WithUiTaskAsync(async () =>
        {
            var activation = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), null);
            var platform = new RecordingNotificationService(null);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                router.Initialize();
                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(activation), out publisher);
                publisher.GetAwaiter().GetResult();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);
                Assert.False(actual.IsCompleted);

                Assert.True(router.TryRoutePending()); // The unlock flow can consume the exposed payload first.
                Assert.Equal(1, navigation.ClearCount);
                navigation.SetCurrent(new PlaceholderViewModel());
                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult();

                Assert.Equal(1, navigation.ClearCount);
                Assert.IsType<PlaceholderViewModel>(navigation.CurrentView);
                Assert.Null(platform.PendingActivation);
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Fact]
    public Task Activation_WithEqualValuesAndNewReferenceStillRoutesNewOccurrence()
        => WithUiTaskAsync(async () =>
        {
            var first = new LocalNotificationActivation("goals/abc", Guid.NewGuid(), null);
            var second = first with { };
            Assert.Equal(first, second);
            Assert.NotSame(first, second);
            var platform = new RecordingNotificationService(first);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                router.Initialize();
                Assert.Equal(1, navigation.ClearCount);
                navigation.SetCurrent(new PlaceholderViewModel());
                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(second), out publisher);
                publisher.GetAwaiter().GetResult();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);

                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult();

                Assert.Equal(2, navigation.ClearCount);
                Assert.Equal(typeof(GoalListViewModel), navigation.ClearedTo);
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Fact]
    public Task QueuedActivation_LockedDeferralDoesNotConsumeOriginalOccurrence()
        => WithUiTaskAsync(async () =>
        {
            var activation = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), null);
            var platform = new RecordingNotificationService(null);
            var lockState = new AppLockState(TimeProvider.System);
            lockState.Configure(isLockRequired: true);
            lockState.Lock();
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, lockState, navigation, work);
            Task? publisher = null;
            Task? original = null;
            Exception? observationFailure = null;
            try
            {
                router.Initialize();
                OriginalUiBackgroundWork.Start(() => platform.PublishActivation(activation), out publisher);
                publisher.GetAwaiter().GetResult();
                original = work.LastActual;
                var actual = Assert.IsAssignableFrom<Task>(original);

                Assert.False(router.TryRoutePending());
                Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
                Assert.Same(activation, platform.PendingActivation);
                Dispatcher.UIThread.RunJobs();
                actual.GetAwaiter().GetResult();
                Assert.Same(activation, platform.PendingActivation);

                lockState.Unlock();
                navigation.SetCurrent(new PlaceholderViewModel());
                Assert.True(router.TryRoutePending());
                Assert.Equal(typeof(PlanViewModel), navigation.ClearedTo);
                Assert.Equal(2, navigation.ClearCount);
                Assert.Null(platform.PendingActivation);
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                original ??= work.LastActual;
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, original], owner: router);
            }
        });

    [Fact]
    public Task PendingActivation_ReentrantConsumptionCannotRouteOriginalOccurrenceTwice()
        => WithUiAsync(() =>
        {
            var activation = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), null);
            var platform = new RecordingNotificationService(activation);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            using var router = CreateRouter(platform, new RecordingLockState(true), navigation);
            navigation.BeforeCurrentViewRead = () =>
            {
                Assert.True(router.TryRoutePending());
                // The outer read continues with a routable view, so only the
                // final consumed-occurrence recheck can reject the second route.
                navigation.SetCurrent(new PlaceholderViewModel());
            };

            router.Initialize();

            Assert.Equal(1, navigation.ClearCount);
            Assert.IsType<PlaceholderViewModel>(navigation.CurrentView);
            Assert.False(router.TryRoutePending());
        });

    [Fact]
    public Task PendingActivation_ReentrantBlockedOccurrenceSurvivesEarlierConsumption()
        => WithUiAsync(() =>
        {
            var first = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), null);
            var second = new LocalNotificationActivation("goals/abc", Guid.NewGuid(), null);
            var platform = new RecordingNotificationService(first);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            using var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            navigation.BeforeCurrentViewRead = () =>
            {
                navigation.SetCurrent(null); // B is admitted but has no routable view yet.
                platform.PublishActivation(second);
                navigation.SetCurrent(new PlaceholderViewModel());
            };

            router.Initialize(); // A must not clear B's distinct router-owned pending reference.
            Assert.Equal(typeof(PlanViewModel), navigation.ClearedTo);
            Assert.Equal(1, navigation.ClearCount);
            Assert.Null(platform.PendingActivation); // A cleared the platform's newer B payload.
            navigation.SetCurrent(new PlaceholderViewModel());

            Assert.True(router.TryRoutePending());
            Assert.Equal(typeof(GoalListViewModel), navigation.ClearedTo);
            Assert.Equal(2, navigation.ClearCount);
        });

    [Fact]
    public Task BackgroundActivations_MultipleCapturedOccurrencesSurviveEarlierPlatformClear()
        => WithUiTaskAsync(async () =>
        {
            var first = new LocalNotificationActivation("plans/emi/abc", Guid.NewGuid(), null);
            var second = new LocalNotificationActivation("budgets/abc", Guid.NewGuid(), null);
            var third = new LocalNotificationActivation("goals/abc", Guid.NewGuid(), null);
            var platform = new RecordingNotificationService(first);
            var navigation = new RecordingNavigationService(new PlaceholderViewModel());
            var work = new RecordingWorkLifetime();
            var router = CreateRouter(platform, new RecordingLockState(true), navigation, work);
            Task? publisher = null;
            Task? secondTask = null;
            Task? thirdTask = null;
            Exception? observationFailure = null;
            try
            {
                navigation.AfterNavigateAndClear = () => navigation.SetCurrent(new PlaceholderViewModel());
                navigation.BeforeCurrentViewRead = () =>
                {
                    OriginalUiBackgroundWork.Start(() =>
                    {
                        platform.PublishActivation(second);
                        secondTask = work.LastActual;
                        platform.PublishActivation(third);
                        thirdTask = work.LastActual;
                    }, out publisher);
                    publisher.GetAwaiter().GetResult();
                };

                router.Initialize();
                var secondActual = Assert.IsAssignableFrom<Task>(secondTask);
                var thirdActual = Assert.IsAssignableFrom<Task>(thirdTask);
                Assert.False(secondActual.IsCompleted);
                Assert.False(thirdActual.IsCompleted);
                Assert.Null(platform.PendingActivation);
                Dispatcher.UIThread.RunJobs();
                secondActual.GetAwaiter().GetResult();
                thirdActual.GetAwaiter().GetResult();

                Assert.Equal(3, navigation.ClearCount);
                Assert.Equal(typeof(GoalListViewModel), navigation.ClearedTo);
                Assert.False(router.TryRoutePending());
            }
            catch (Exception failure) { observationFailure = failure; }
            finally
            {
                try { Dispatcher.UIThread.RunJobs(); }
                catch (Exception failure)
                {
                    observationFailure = observationFailure is null ? failure
                        : new AggregateException("Original observation then dispatcher settlement failed.", observationFailure, failure);
                }
                await OriginalUiTaskSettlement.JoinAsync(observationFailure, [publisher, secondTask, thirdTask], owner: router);
            }
        });

    private static LocalNotificationActivationRouter CreateRouter(
        ILocalNotificationService notifications,
        IAppLockState lockState,
        INavigationService navigation,
        RecordingWorkLifetime? work = null)
        => new(notifications, lockState, navigation, work ?? new RecordingWorkLifetime());

    private static async Task WithUiAsync(Action verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalNotificationActivationRouterTests));
        await session.Dispatch(verify, CancellationToken.None);
    }


    private static async Task WithUiTaskAsync(Func<Task> verify)
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(LocalNotificationActivationRouterTests));
        Exception? observationFailure = null;
        Task? disposal = null;
        try
        {
            await session.Dispatch(async () => { await verify(); return true; }, CancellationToken.None);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            try { disposal = session.DisposeAsync().AsTask(); }
            catch (Exception failure)
            {
                observationFailure = observationFailure is null ? failure
                    : new AggregateException("Original dispatch then session disposal failed.", observationFailure, failure);
            }
            await OriginalUiTaskSettlement.JoinAsync(observationFailure, [disposal]);
        }
    }

    // Records the router's real producer task and refusal. It does not simulate
    // dispatcher execution or the shared lifetime's drain/disposal algorithm.
    private sealed class RecordingWorkLifetime : IAppWorkLifetime
    {
        public bool IsClosing { get; private set; }
        public CancellationToken Stopping => CancellationToken.None;
        public int ProducerInvocations { get; private set; }
        public Task? LastActual { get; private set; }

        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            if (IsClosing)
                return LastActual = Task.FromException(new OperationCanceledException("Work admission is closed."));
            ProducerInvocations++;
            return LastActual = operation(ct);
        }

        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
            => throw new NotSupportedException("This fixture records only the activation router's non-generic work seam.");
        public Task CloseAdmission() { IsClosing = true; return Task.CompletedTask; }
        public Task RequestStop() => Task.CompletedTask;
        public Task CloseAsync() => CloseAdmission();
    }

    private sealed class RecordingNotificationService(LocalNotificationActivation? activation)
        : ILocalNotificationService
    {
        public bool IsSupported => true;
        public LocalNotificationActivation? PendingActivation { get; private set; } = activation;

        public event Action<LocalNotificationActivation>? Activated;

        public void PublishActivation(LocalNotificationActivation activation)
        {
            PendingActivation = activation;
            Activated?.Invoke(activation);
        }

        public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task ReplaceScheduledAsync(IReadOnlyCollection<LocalNotificationRequest> requests, CancellationToken ct = default)
            => throw new NotSupportedException();
        public void ClearPendingActivation() => PendingActivation = null;
    }

    private sealed class RecordingLockState(bool isUnlocked) : IAppLockState
    {
        public bool IsLockRequired => !isUnlocked;
        public bool IsUnlocked => isUnlocked;
        public void Configure(bool isLockRequired) => throw new NotSupportedException();
        public void Unlock() => throw new NotSupportedException();
        public void Lock() => throw new NotSupportedException();
        public void RecordUserActivity() => throw new NotSupportedException();
        public bool LockIfInactive() => false;
    }

    private sealed class RecordingNavigationService(ViewModelBase? current) : INavigationService
    {
        public int ClearCount { get; private set; }
        public Type? ClearedTo { get; private set; }
        public Type? ConfiguredTo { get; private set; }
        public Guid? ConfiguredAccountId { get; private set; }
        public Exception? NavigationFailure { get; init; }
        private ViewModelBase? _current = current;
        public Action? BeforeCurrentViewRead { get; set; }
        public Action? AfterNavigateAndClear { get; set; }
        public Action? BeforeAccountConfiguration { get; set; }
        public ViewModelBase? CurrentView
        {
            get
            {
                var beforeRead = BeforeCurrentViewRead;
                BeforeCurrentViewRead = null;
                beforeRead?.Invoke();
                return _current;
            }
        }
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;

        public void SetCurrent(ViewModelBase? current) => _current = current;

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase => throw new NotSupportedException();
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
        {
            ConfiguredTo = typeof(TViewModel);
            if (typeof(TViewModel) != typeof(AccountDetailViewModel))
                return;

            var detail = (AccountDetailViewModel)System.Runtime.CompilerServices.RuntimeHelpers
                .GetUninitializedObject(typeof(AccountDetailViewModel));
            BeforeAccountConfiguration?.Invoke();
            configure((TViewModel)(object)detail);
            ConfiguredAccountId = detail.AccountId;
        }
        public void NavigateTo(ViewModelBase viewModel) => throw new NotSupportedException();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        {
            if (NavigationFailure is { } failure)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            ClearCount++;
            ClearedTo = typeof(TViewModel);
            _current = null;
            AfterNavigateAndClear?.Invoke();
        }

        public event Action<ViewModelBase>? CurrentViewChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? BackRequestAvailabilityChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class PlaceholderViewModel : ViewModelBase
    {
        public override string Title => "Placeholder";
    }
}
