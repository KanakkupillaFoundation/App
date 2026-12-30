using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.Domain.Enums;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.Tests;

internal static class OriginalTaskObservationAssertions
{
    internal static void AssertBinding(Task original, OriginalActionFullTaskObserver observation)
    {
        Assert.Same(original, observation.ActualOriginalTask);
        Assert.NotSame(original, observation.ActualObserverTask);
        Assert.NotSame(original, observation.ActualObserverBodyTask);
        Assert.True(observation.HasObserverAdmission);
    }
    internal static async Task JoinAndAssertAsync(Task original, OriginalActionFullTaskObserver observation)
    {
        AssertBinding(original, observation);
        await observation.ActualObserverTask!;
        Assert.True(observation.OriginalAwaitCompleted);
        Assert.Equal(original.IsCompletedSuccessfully, observation.OriginalAwaitSucceeded);
        Assert.Null(observation.ReportingFailure);
    }
}

public sealed class OriginalActionFullTaskObserverTests
{
    [Fact]
    public async Task OuterTailFault_IsReportedBeforeSameAppShutdownDisposesProvider()
    {
        using var work = new AppWorkLifetime();
        var bodyReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("synthetic real outer tail");
        var host = new object();
        var session = new FormRecoverySession<object>(host, new object());
        var action = session.CaptureSubmission(host);
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(work);
        observation.BindOwner(error => session.RecordActionFailure(action, host, error));
        Task original = work.RunAsync(async _ =>
        {
            session.ObserveActionReturn(action, null);
            bodyReturned.TrySetResult();
            await releaseTail.Task;
            throw failure;
        });
        session.RetainActionTask(action, original);
        observation.SelectTask(original);
        var disposed = false;
        var shutdown = new AppShutdownCoordinator(work, [], () => Task.CompletedTask,
            () => { Assert.Same(failure, action.FirstFailure); disposed = true; return Task.CompletedTask; });
        Task? close = null;
        try
        {
            await bodyReturned.Task;
            close = shutdown.CloseAsync();
            Assert.False(close.IsCompleted); Assert.False(disposed);
            Assert.False(observation.OriginalAwaitCompleted);
            releaseTail.TrySetResult();
            Assert.Same(failure, await Record.ExceptionAsync(() => original));
            await observation.ActualObserverTask!;
            await close;
            Assert.Same(failure, observation.OriginalFailure);
            Assert.Same(failure, action.FirstFailure);
            Assert.True(disposed);
        }
        finally
        {
            releaseTail.TrySetResult();
            _ = await Record.ExceptionAsync(() => original);
            await observation.ActualObserverTask!;
            if (close is not null) await close;
            else { await work.RequestStopAfterCloseAsync(); }
        }
    }

    [Fact]
    public async Task HandledDomainFailure_WithSuccessfulFullTaskIsNotFakeFaultOrAck()
    {
        using var work = new AppWorkLifetime();
        var host = new object();
        var session = new FormRecoverySession<object>(host, new object());
        var action = session.CaptureSubmission(host);
        var failure = new IOException("synthetic handled financial failure");
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(work);
        var calls = 0;
        observation.BindOwner(_ => calls++);
        var original = work.RunAsync(_ =>
        {
            session.RecordActionFailure(action, host, failure);
            return Task.CompletedTask;
        });
        session.RetainActionTask(action, original);
        observation.SelectTask(original);
        try
        {
            await original; await observation.ActualObserverTask!;
            Assert.True(observation.OriginalAwaitSucceeded); Assert.Null(observation.OriginalFailure);
            Assert.Same(failure, action.FirstFailure); Assert.False(action.OriginalReturnObserved); Assert.Equal(0, calls);
        }
        finally { await work.RequestStopAfterCloseAsync(); }
    }

    [Fact]
    public async Task ReportingFailure_RemainsOnIndependentEnvelopeWithoutChangingOriginalFailure()
    {
        using var work = new AppWorkLifetime();
        var originalFailure = new IOException("synthetic original failure");
        var reportFailure = new InvalidOperationException("synthetic reporting failure");
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(work);
        observation.BindOwner(_ => throw reportFailure);
        var original = work.RunAsync(_ => Task.FromException(originalFailure));
        observation.SelectTask(original);
        try
        {
            Assert.Same(originalFailure, await Record.ExceptionAsync(() => original));
            Assert.Same(reportFailure, await Record.ExceptionAsync(() => observation.ActualObserverTask!));
            Assert.Same(originalFailure, observation.OriginalFailure);
            Assert.Same(reportFailure, observation.ReportingFailure);
            await work.CloseAdmission(); // Settlement includes the actual reporting failure, not successful outcome.
        }
        finally { await work.RequestStopAfterCloseAsync(); }
    }

    [Fact]
    public async Task OneSlot_ObserverEnteredButOriginalRefused_DrainStillSettlesWithNoProducerEntry()
    {
        using var work = new AppWorkLifetime(capacity: 1);
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(work);
        var entered = false;
        var original = work.RunAsync(_ => { entered = true; return Task.CompletedTask; });
        observation.SelectTask(original);
        try
        {
            var refusal = await Record.ExceptionAsync(() => original);
            await observation.ActualObserverTask!;
            Assert.NotNull(refusal); Assert.Same(refusal, observation.OriginalFailure);
            Assert.False(entered); Assert.True(observation.ObserverEntered);
            Assert.Null(observation.BeforeOriginalTaskFailure);
        }
        finally { await work.RequestStopAfterCloseAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstAdmissionRefusal_IsExactRefusalAndNoOriginalTaskOrNoTaskFailure(bool closed)
    {
        using var work = new AppWorkLifetime(capacity: 1);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? occupied = closed ? null : work.RunAsync(_ => release.Task);
        if (closed) await work.CloseAdmission();
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(work);
        try
        {
            var failure = await Record.ExceptionAsync(() => observation.RejectAdmissionAsync());
            Assert.Same(failure, observation.ObserverAdmissionFailure);
            Assert.Null(observation.ActualOriginalTask); Assert.Null(observation.BeforeOriginalTaskFailure);
            Assert.False(observation.ObserverEntered);
        }
        finally { release.TrySetResult(); if (occupied is not null) await occupied; await work.RequestStopAfterCloseAsync(); }
    }

    [Fact]
    public async Task GenuineSynchronousNoTaskEntryFailure_ResolvesAlreadyAdmittedObserver()
    {
        using var actual = new AppWorkLifetime();
        var failure = new IOException("synthetic second call throws before Task");
        var work = new ThrowSecondEntry(actual, failure);
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(work);
        Task? original = null;
        Exception? actualBeforeTaskFailure = null;
        try
        {
            try
            {
                original = work.RunAsync(_ => throw new InvalidOperationException("must not enter"));
                observation.SelectTask(original); // Preserve any unexpected actual return before assertions.
            }
            catch (Exception caught)
            {
                actualBeforeTaskFailure = caught;
                observation.SelectNoTask(caught);
                Assert.Same(failure, caught);
            }
            await observation.ActualObserverTask!;
            Assert.Null(original); Assert.Null(observation.ActualOriginalTask);
            Assert.Same(failure, observation.BeforeOriginalTaskFailure);
            Assert.False(observation.OriginalAwaitCompleted);
        }
        finally
        {
            if (original is not null)
            {
                observation.SelectTask(original);
                _ = await Record.ExceptionAsync(() => original);
            }
            else if (actualBeforeTaskFailure is not null) observation.SelectNoTask(actualBeforeTaskFailure);
            await observation.ActualObserverTask!;
            await actual.RequestStopAfterCloseAsync();
        }
    }

    [Fact]
    public async Task NullWork_OutsideCallerJoinWaitsForRealOriginalAndObserver()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observation = new OriginalActionFullTaskObserver();
        observation.Start(null);
        async Task Original() { await release.Task; }
        var original = Original();
        observation.SelectTask(original);
        var outsideJoin = observation.JoinOutsideAppWorkAsync(null);
        try
        {
            Assert.False(outsideJoin.IsCompleted); Assert.False(observation.OriginalAwaitCompleted);
            release.TrySetResult(); await outsideJoin;
            Assert.True(observation.OriginalAwaitSucceeded);
            OriginalTaskObservationAssertions.AssertBinding(original, observation);
        }
        finally { release.TrySetResult(); await original; await observation.ActualObserverTask!; await outsideJoin; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealAccountKeeper_ReportAttemptFailureIsPropagatedButOlderDuplicateIsNot(bool olderReport)
    {
        using var work = new AppWorkLifetime();
        using var visit = new PresentationVisit();
        visit.Enter();
        var host = new object();
        var raw = new AccountFormRawInput(null, "Original", AccountType.Savings,
            AccountType.Savings, "Savings", "0", 0m, Currency.INR);
        var session = new FormRecoverySession<AccountFormRawInput>(host, raw, maximumVersion: 2);
        var service = RecordingServiceProxy.Create<IAccountService>((_, _) => throw new InvalidOperationException("No financial service may enter."));
        var context = new AddEditAccountViewModel.OriginalAccountMutation(session, raw, service, visit.Capture(), 1);
        context.Action = session.CaptureSubmission(context); // Actual public version1.
        var observation = new OriginalActionFullTaskObserver();
        context.FullTaskObservation = observation;
        observation.Start(work);
        observation.BindOwner(error => context.Keep(error, propagateReportFailure: true));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalFailure = new IOException("synthetic genuine original body failure");
        Task original = work.RunAsync(async _ => { await release.Task; throw originalFailure; });
        context.OriginalTask = original;
        Exception? priorBookkeeping = null;
        var priorCount = 0;
        try
        {
            session.RetainActionTask(context.Action, original); // Actual public version2.
            if (olderReport)
            {
                context.Keep(originalFailure); // Real earlier report fails; old callers retain without rethrow.
                priorBookkeeping = context.Action.BookkeepingFailure;
                priorCount = context.Failures.Count;
                Assert.True(context.MustThrow); Assert.NotNull(priorBookkeeping);
            }
            observation.SelectTask(original);
            release.TrySetResult();
            Assert.Same(originalFailure, await Record.ExceptionAsync(() => original));
            var reportFailure = await Record.ExceptionAsync(() => observation.ActualObserverTask!);
            Assert.Same(originalFailure, observation.OriginalFailure);
            Assert.Same(originalFailure, context.FirstFailure);
            Assert.Same(originalFailure, context.Action.FirstFailure);
            if (olderReport)
            {
                Assert.Null(reportFailure); Assert.Null(observation.ReportingFailure);
                Assert.Same(priorBookkeeping, context.Action.BookkeepingFailure);
                Assert.Equal(priorCount, context.Failures.Count); // Duplicate keeper path performs no new report.
                Assert.True(context.MustThrow); // Older held report was not relabelled as observer failure.
            }
            else
            {
                var actualReport = Assert.IsType<FormRecoverySession<AccountFormRawInput>.ReservationFailureException>(reportFailure);
                Assert.Same(actualReport, observation.ReportingFailure);
                Assert.Contains(context.Failures, error => ReferenceEquals(error, actualReport));
                Assert.Same(originalFailure, actualReport.InnerException);
                Assert.Same(context.Action.BookkeepingFailure, actualReport.LatestError);
                Assert.NotSame(originalFailure, actualReport);
                Assert.True(context.MustThrow);
            }
        }
        finally
        {
            observation.SelectTask(original); // Same actual Task, even if setup/assertion failed before first selection.
            release.TrySetResult();
            _ = await Record.ExceptionAsync(() => original);
            _ = await Record.ExceptionAsync(() => observation.ActualObserverTask!);
            await work.RequestStopAfterCloseAsync();
        }
    }

    private sealed class ThrowSecondEntry(AppWorkLifetime actual, Exception failure) : IAppWorkLifetime
    {
        private int calls;
        public bool IsClosing => actual.IsClosing;
        public CancellationToken Stopping => actual.Stopping;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            if (++calls == 2) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return actual.RunAsync(operation, ct);
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            if (++calls == 2) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return actual.RunAsync(operation, ct);
        }
        public Task CloseAdmission() => actual.CloseAdmission();
        public Task RequestStop() => actual.RequestStop();
        public Task CloseAsync() => actual.CloseAsync();
    }
}

internal static class OriginalObserverFixtureClose
{
    internal static async Task RequestStopAfterCloseAsync(this AppWorkLifetime work)
    {
        var drain = work.CloseAdmission();
        await work.RequestStop();
        await drain;
    }
}
