using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.UI.Recovery;

public sealed partial class FormRecoveryActions<TInput> where TInput : class
{
    // Direct original operands only. The existing common session owns admission and ACK.
    internal sealed record OriginalActionSelection(object? Receiver, Task? OriginalEnvelope,
        Exception? BeforeTaskFailure, bool ObserverAttempted);

    internal sealed record OriginalActionReturns(OriginalActionSelection Selection,
        bool Recorded, Exception? FullFailure, Exception? ObserverFailure)
    {
        internal void ThrowOriginalTailFailure()
        {
            var first = Selection.BeforeTaskFailure ?? FullFailure ?? ObserverFailure;
            if (first is null) return;
            if (ObserverFailure is not null && !ReferenceEquals(first, ObserverFailure))
                throw new AggregateException(first, ObserverFailure);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
    }

    // Every consumer supplies the exact selected action. No drain, caller or self join.
    internal static async Task<OriginalActionReturns> JoinOriginalActionReturnsAsync(
        OriginalWork custody, Task<OriginalActionSelection> selectionTask,
        OriginalActionFullTaskObserver observation)
    {
        var selection = await selectionTask;
        Exception? fullFailure = null, observerFailure = null;
        if (selection.OriginalEnvelope is { } full)
            try { await full; }
            catch (Exception error) { custody.ActionFullFailure = fullFailure = error; }
        if (selection.ObserverAttempted)
        {
            try
            {
                if (!observation.HasObserverAdmission) await observation.RejectAdmissionAsync();
                else await observation.JoinOutsideAppWorkAsync(null);
            }
            catch (Exception error)
            {
                observerFailure = error;
                if (observation.HasObserverAdmission) observation.SelectNoTask(error);
                custody.RetainPostludeFailure(error);
            }
        }
        if (custody.ActionBodyTask is { } ui)
            try
            {
                if (ui is Task<OriginalUiActionDecision> decided) custody.ActionUiReturnedValue = await decided;
                else
                {
                    await ui;
                    if (custody.ActionReadReturnedUiValue is { } readActualValue)
                        custody.ActionUiReturnedValue = readActualValue(ui); // Source-bound typed Task return, not another Task.
                }
                custody.ActionUiReturnObserved = true;
            }
            catch (Exception error) { custody.ActionUiFailure = error; }
        if (custody.ActionDomainTask is { } domain)
            try { await domain; } catch (Exception error) { custody.ActionDomainFailure = error; }
        if (custody.ActionDefaultTask is { } defaults)
            try { await defaults; } catch (Exception error) { custody.ActionDefaultFailure = error; }
        foreach (var operand in custody.ActionAdditionalReturns)
        {
            if (operand.Actual is not { } task) continue;
            try { await task; } catch (Exception error) { operand.Failure = error; }
        }
        custody.OriginalAndObserverReturnsJoined = true; // AFTER every genuine required operand.
        var recorded = false;
        if (custody.ActionSession is { } session && custody.ActionReturnFacts is { } facts &&
            selection.OriginalEnvelope is { } original)
        {
            recorded = session.ObserveFullReturn(facts, original, fullFailure);
            if (custody.ActionBodyTask is not null)
                recorded &= session.ObserveRequiredReturn(facts, 0, custody.ActionUiReturnedValue, custody.ActionUiFailure);
            if (custody.ActionDomainTask is not null)
                recorded &= session.ObserveRequiredReturn(facts, 1, custody.ActionDomainReturnedValue, custody.ActionDomainFailure);
            if (custody.ActionDefaultTask is not null)
                recorded &= session.ObserveRequiredReturn(facts, 2, custody.ActionDefaultReturnedValue, custody.ActionDefaultFailure);
            foreach (var operand in custody.ActionAdditionalReturns)
                if (operand.Actual is not null)
                    recorded &= session.ObserveRequiredReturn(facts, operand.Index, operand.Value, operand.Failure);
        }
        return new(selection, recorded, fullFailure, observerFailure);
    }

    internal static Task RetainOriginalPostludeCaller(OriginalWork custody,
        Action<OriginalActionFullTaskObserver?, FormRecoverySession<TInput>> releaseUnusedAliases,
        Action? afterOriginalPostludeReturn = null)
    {
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task ConsumeAsync()
        {
            await published.Task;
            var actual = custody.ActionPostludeTask;
            try
            {
                Exception? envelopeFailure = null;
                if (actual is not null)
                    try { await actual; }
                    catch (Exception error) { envelopeFailure = error; custody.RetainPostludeFailure(error); }
                else
                {
                    var beforeTask = custody.FirstCaughtActionFailure ?? custody.FirstPostludeFailure ??
                        new InvalidOperationException("No original postlude Task returned.");
                    Exception? bodyFailure = null;
                    // A receiver can invoke the producer and then throw before returning
                    // its envelope. Join the captured real body without relabeling it.
                    if (custody.ActionPostludeBodyTask is { } body)
                        try { await body; }
                        catch (Exception error) { bodyFailure = error; custody.RetainPostludeFailure(error); }
                    if (bodyFailure is not null && !ReferenceEquals(beforeTask, bodyFailure))
                        throw new AggregateException(beforeTask, bodyFailure);
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(beforeTask).Throw();
                }
                // The callback is outside the actual helper envelope and any known body.
                Exception? knownBodyFailure = null;
                if (custody.ActionPostludeBodyTask is { } knownBody)
                    try { await knownBody; }
                    catch (Exception error) { knownBodyFailure = error; custody.RetainPostludeFailure(error); }
                custody.PostludeEnvelopeObserved = true;
                if (envelopeFailure is not null)
                {
                    if (knownBodyFailure is not null && !ReferenceEquals(envelopeFailure, knownBodyFailure))
                        throw new AggregateException(envelopeFailure, knownBodyFailure);
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(envelopeFailure).Throw();
                }
                if (knownBodyFailure is not null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(knownBodyFailure).Throw();
                custody.ActionPostludeReturnsJoined = true;
                afterOriginalPostludeReturn?.Invoke();
                if (!custody.DeferCallerGraphRelease && custody.UnusedAdmissionAwaitingSettlement && custody.OriginalAndObserverReturnsJoined &&
                    custody.FirstCaughtActionFailure is null && custody.FirstPostludeFailure is null &&
                    custody.ActionReceiver is null && custody.ActionSession is { } session &&
                    custody.ActionCaptureAdmission is { } admission && session.ReleaseUnusedAdmission(admission))
                {
                    custody.UnusedAdmissionReleased = true;
                    var originalObserver = custody.ActionObserver;
                    releaseUnusedAliases(originalObserver, session); // Exact old closed-input/product aliases only.
                    custody.ReleaseUnusedActionGraph();
                }
                if (!custody.DeferCallerGraphRelease) custody.ReleaseCleanPostludeEdge();
            }
            catch (Exception error)
            {
                if (actual is not null) custody.PostludeEnvelopeObserved = true;
                custody.RetainPostludeFailure(error);
                throw;
            }
        }
        var caller = ConsumeAsync(); custody.ActionCallerTask = caller;
        published.SetResult(); return caller;
    }
    // Fixed source operands, not an admission or outcome owner. Products register the
    // exact slot/receiver before entry and retain its literal returned Task/value.
    internal sealed class OriginalTaskReturn(int index, object receiver)
    {
        internal readonly int Index = index;
        internal readonly object Receiver = receiver;
        internal Task? Actual;
        internal object? Value;
        internal Exception? Failure;
    }

    // Optional providers return their existing bounded decision to the UI. A separate
    // admitted tail consumes the real caller; neither it nor this outside consumer is
    // a provider return/ACK. All operands are retained before the publication gates open.
    internal static bool StartOriginalCallerTail(OriginalWork custody, IAppWorkLifetime work,
        Action finalizeOriginal)
    {
        custody.DeferCallerGraphRelease = true;
        async Task Tail()
        {
            var caller = await custody.ActionTailCallerSelection!.Task;
            try { await caller; }
            catch (Exception error) { custody.RetainPostludeFailure(error); throw; }
        }
        async Task ConsumeTail()
        {
            var envelope = await custody.ActionTailEnvelopeSelection!.Task;
            try
            {
                if (envelope is not null)
                    try { await envelope; }
                    catch (Exception error) { custody.ActionTailFailure = error; custody.RetainPostludeFailure(error); }
                if (custody.ActionTailBodyTask is { } body)
                    try { await body; }
                    catch (Exception error) { custody.ActionTailBodyFailure = error; custody.RetainPostludeFailure(error); }
                if (custody.ActionTailBeforeTaskFailure is { } before)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(before).Throw();
                if (custody.ActionTailFailure is { } full)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(full).Throw();
                if (custody.ActionTailBodyFailure is { } child)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(child).Throw();
                if (envelope is null || !custody.ActionTailEntered)
                    throw new InvalidOperationException("No actual original caller-tail envelope returned.");
                custody.ActionTailReturnsJoined = true;
                finalizeOriginal(); // Same common receipt remains the sole graph-release authority.
            }
            catch (Exception error) { custody.RetainPostludeFailure(error); throw; }
        }
        custody.ActionFinalizationTask = ConsumeTail();
        try
        {
            custody.ActionTailTask = work.RunAsync(_ =>
            {
                custody.ActionTailEntered = true;
                return custody.ActionTailBodyTask = Tail();
            });
            return custody.ActionTailEntered;
        }
        catch (Exception error)
        {
            custody.ActionTailBeforeTaskFailure = error;
            custody.RetainPostludeFailure(error);
            return false;
        }
        finally { custody.ActionTailEnvelopeSelection!.TrySetResult(custody.ActionTailTask); }
    }

    internal static void SelectOriginalCallerTail(OriginalWork custody, Task actualCaller)
        => custody.ActionTailCallerSelection?.TrySetResult(actualCaller);

}
