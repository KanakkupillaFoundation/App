using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class OriginalAsyncCompositionLifetimeTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public Task Existing_brand_loading_view_has_no_protected_view_model()
        => WithUiAsync(() =>
        {
            var view = Assert.IsType<OnboardingView>(InvokeStatic("CreatePreCompositionLoadingView"));
            Assert.Null(view.DataContext);
            Assert.False(view.IsEnabled);
            Assert.True(view.FindControl<StackPanel>("LoadingFeedback")!.IsVisible);
            Assert.NotNull(view.FindControl<TextBlock>("PreparingStatus"));
            var wording = Assert.IsType<ResourceInclude>(Assert.Single(view.Resources.MergedDictionaries));
            Assert.Equal(new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"), wording.Source);
            Assert.True(view.TryFindResource("Onboarding.Preparing", out var preparing));
            Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(preparing)));
            Assert.True(view.TryFindResource("App.Name", out var brand));
            Assert.Equal("Kanakkupilla", Assert.IsType<string>(brand));
            return Task.CompletedTask;
        });

    [Fact]
    public Task Closing_during_original_baseline_joins_its_exact_task_and_denies_key_and_graph_entry()
        => WithUiAsync(async () =>
        {
            var app = new App();
            var lease = new RecordingLease();
            var baseline = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<IProcessProfileLease>? originalProducer = null;
            var protectedEntries = 0;
            Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>> registration =
                (services, retain, verify) =>
                {
                    retain(lease);
                    originalProducer = ProduceAsync();
                    entered.TrySetResult();
                    return originalProducer; // Return the actual producer; no discarded Task/completion proxy.
                    async Task<IProcessProfileLease> ProduceAsync()
                    {
                        await baseline.Task;
                        verify();
                        protectedEntries++;
                        return lease;
                    }
                };
            Invoke(app, "BeginOriginalComposition", new ServiceCollection(), registration);
            var originalObserver = Field(app, "_compositionObservation") as Task;
            Task? originalClose = null;
            Exception? assertionFailure = null;
            Exception? producerFailure = null;
            var cleanupFailures = new List<Exception>();
            try
            {
                await entered.Task;
                Invoke(app, "BeginDesktopClose");
                originalClose = Field(app, "_desktopClose") as Task;
                var close = Assert.IsAssignableFrom<Task>(originalClose);
                Assert.False(close.IsCompleted);
                Assert.Equal(0, lease.Releases);
                Assert.Equal(0, protectedEntries);
            }
            catch (Exception failure) { assertionFailure = failure; }
            finally
            {
                originalClose ??= TryClose(app, cleanupFailures); // Deny key/graph even after a failed observation.
                baseline.TrySetResult();
                try { await originalProducer!; }
                catch (Exception failure) { producerFailure = failure; }
                await JoinAppAsync(originalObserver, originalClose, cleanupFailures);
            }
            RethrowObservationFailure(assertionFailure, producerFailure, cleanupFailures);
            Assert.Same(originalProducer, Field(app, "_platformRegistrationTask"));
            Assert.IsType<OperationCanceledException>(producerFailure);
            Assert.Same(producerFailure, Field(app, "_startupFailure"));
            Assert.Equal(0, protectedEntries);
            Assert.Null(Field(app, "_provider"));
            Assert.Equal(1, lease.Releases);
        });

    [Fact]
    public Task Closing_while_original_callback_is_on_stack_joins_its_published_invocation_before_lease_release()
        => WithUiAsync(async () =>
        {
            var app = new App();
            var lease = new RecordingLease();
            var primary = new IOException("Original callback producer failed.");
            var returned = new TaskCompletionSource<IProcessProfileLease>(TaskCreationOptions.RunContinuationsAsynchronously);
            var callbackEntered = new TaskCompletionSource<Task?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var closeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var allowCallbackReturn = new ManualResetEventSlim(false);
            Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>> registration =
                (_, retain, _) =>
                {
                    retain(lease);
                    callbackEntered.TrySetResult(Field(app, "_registrationInvocationTask") as Task);
                    Dispatcher.UIThread.Post(() =>
                    {
                        try { Invoke(app, "BeginDesktopClose"); closeEntered.TrySetResult(); }
                        catch (Exception failure) { closeEntered.TrySetException(failure); }
                    });
                    allowCallbackReturn.Wait(); // Test-only worker gate; callback has returned no Task yet.
                    return returned.Task;
                };
            Invoke(app, "BeginOriginalComposition", new ServiceCollection(), registration);
            var originalObserver = Field(app, "_compositionObservation") as Task;
            Task? originalClose = null;
            Exception? assertionFailure = null;
            Exception? producerFailure = null;
            var cleanupFailures = new List<Exception>();
            try
            {
                var originalInvocation = await callbackEntered.Task;
                await closeEntered.Task;
                originalClose = Field(app, "_desktopClose") as Task;
                Assert.NotNull(originalInvocation);
                Assert.Same(originalInvocation, Field(app, "_registrationInvocationTask"));
                Assert.False(originalInvocation!.IsCompleted);
                Assert.Null(Field(app, "_platformRegistrationTask"));
                Assert.False(Assert.IsAssignableFrom<Task>(Field(app, "_desktopClose")).IsCompleted);
                Assert.Equal(0, lease.Releases);
            }
            catch (Exception failure) { assertionFailure = failure; }
            finally
            {
                originalClose ??= TryClose(app, cleanupFailures);
                allowCallbackReturn.Set();
                returned.TrySetException(primary);
                try { await returned.Task; }
                catch (Exception failure) { producerFailure = failure; }
                await JoinAppAsync(originalObserver, originalClose, cleanupFailures);
            }
            RethrowObservationFailure(assertionFailure, producerFailure, cleanupFailures);
            Assert.Same(primary, producerFailure);
            Assert.Same(returned.Task, Field(app, "_platformRegistrationTask"));
            Assert.Same(primary, Field(app, "_startupFailure"));
            Assert.Equal(1, lease.Releases);
            Assert.Null(Field(app, "_provider"));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Original_baseline_failure_and_failed_retirement_keep_exact_error_and_lease(bool releaseFails)
        => WithUiAsync(async () =>
        {
            var app = new App();
            var primary = new IOException("Original baseline failed.");
            var secondary = new IOException("Original release failed.");
            var lease = new RecordingLease { Failure = releaseFails ? secondary : null };
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var originalTask = new TaskCompletionSource<IProcessProfileLease>(TaskCreationOptions.RunContinuationsAsynchronously);
            Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>> registration =
                (_, retain, _) => { retain(lease); entered.TrySetResult(); return originalTask.Task; };
            Invoke(app, "BeginOriginalComposition", new ServiceCollection(), registration);
            var originalObserver = Field(app, "_compositionObservation") as Task;
            Task? originalClose = null;
            Exception? assertionFailure = null;
            Exception? producerFailure = null;
            var cleanupFailures = new List<Exception>();
            try
            {
                await entered.Task;
                Assert.Equal(0, lease.Releases);
            }
            catch (Exception failure) { assertionFailure = failure; }
            finally
            {
                originalClose ??= TryClose(app, cleanupFailures);
                originalTask.TrySetException(primary);
                try { await originalTask.Task; }
                catch (Exception failure) { producerFailure = failure; }
                await JoinAppAsync(originalObserver, originalClose, cleanupFailures);
            }
            RethrowObservationFailure(assertionFailure, producerFailure, cleanupFailures);
            Assert.Same(primary, producerFailure);
            Assert.Same(originalTask.Task, Field(app, "_platformRegistrationTask"));
            Assert.Null(Field(app, "_provider"));
            Assert.Equal(1, lease.Releases);
            if (releaseFails)
            {
                var result = Assert.IsType<AggregateException>(Field(app, "_startupFailure"));
                Assert.Equal(new Exception[] { primary, secondary }, result.InnerExceptions);
                Assert.Same(lease, Field(app, "_profileLease"));
            }
            else
            {
                Assert.Same(primary, Field(app, "_startupFailure"));
                Assert.Null(Field(app, "_profileLease"));
            }
            Invoke(app, "BeginDesktopClose");
            await Assert.IsAssignableFrom<Task>(Field(app, "_desktopClose"));
            Assert.Equal(1, lease.Releases); // Joined original retirement, no disposal retry.
        });

    [Fact]
    public Task The_original_application_cannot_start_a_second_registration_producer()
        => WithUiAsync(async () =>
        {
            var app = new App();
            var original = new TaskCompletionSource<IProcessProfileLease>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var refusal = new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);
            var calls = 0;
            Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>> registration =
                (_, _, _) => { calls++; entered.TrySetResult(); return original.Task; };
            Invoke(app, "BeginOriginalComposition", new ServiceCollection(), registration);
            var originalObserver = Field(app, "_compositionObservation") as Task;
            Task? originalClose = null;
            Exception? assertionFailure = null;
            Exception? producerFailure = null;
            var cleanupFailures = new List<Exception>();
            try
            {
                await entered.Task;
                Assert.Throws<InvalidOperationException>(() => Invoke(app, "BeginOriginalComposition", new ServiceCollection(), registration));
                Assert.Equal(1, calls);
            }
            catch (Exception failure) { assertionFailure = failure; }
            finally
            {
                originalClose ??= TryClose(app, cleanupFailures);
                original.TrySetException(refusal);
                try { await original.Task; }
                catch (Exception failure) { producerFailure = failure; }
                await JoinAppAsync(originalObserver, originalClose, cleanupFailures);
            }
            RethrowObservationFailure(assertionFailure, producerFailure, cleanupFailures);
            Assert.Same(refusal, producerFailure);
        });

    private static Task? TryClose(App app, List<Exception> failures)
    {
        try { Invoke(app, "BeginDesktopClose"); }
        catch (Exception failure) { failures.Add(failure); }
        return Field(app, "_desktopClose") as Task;
    }

    private static async Task JoinAppAsync(Task? originalObserver, Task? originalClose, List<Exception> failures)
    {
        // These same original references were retained before observations or at first close.
        // The actual App observer transitively joins composition/invocation/returned producer.
        foreach (var actual in new[] { originalObserver, originalClose })
        {
            if (actual is null)
            {
                failures.Add(new InvalidOperationException("Original test retirement owner unavailable."));
                continue;
            }
            try { await actual; }
            catch (Exception failure) { failures.Add(failure); }
        }
    }

    private static void RethrowObservationFailure(Exception? assertionFailure,
        Exception? producerFailure, IReadOnlyList<Exception> cleanupFailures)
    {
        if (assertionFailure is null && cleanupFailures.Count == 0) return;
        var failures = new List<Exception>();
        if (assertionFailure is not null) failures.Add(assertionFailure);
        if (producerFailure is not null) failures.Add(producerFailure);
        failures.AddRange(cleanupFailures);
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Test observation, original producer or cleanup failed.", failures);
    }

    private static object? Field(object target, string name)
        => typeof(App).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private static object? Invoke(object target, string name, params object?[] arguments)
    {
        try { return typeof(App).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, arguments); }
        catch (TargetInvocationException failure) when (failure.InnerException is not null)
        { ExceptionDispatchInfo.Capture(failure.InnerException).Throw(); throw; }
    }
    private static object? InvokeStatic(string name)
        => typeof(App).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    private static async Task WithUiAsync(Func<Task> verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(OriginalAsyncCompositionLifetimeTests));
        await session.Dispatch<bool>(async () => { await verify(); return true; }, CancellationToken.None);
    }
    private sealed class RecordingLease : IProcessProfileLease
    {
        public int Releases { get; private set; }
        public Exception? Failure { get; init; }
        public void Dispose() { Releases++; if (Failure is not null) throw Failure; }
    }
}
