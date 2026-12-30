using System.Diagnostics.CodeAnalysis;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.UI.ViewModels;

public partial class FinanceFeatureViewModel
{
    private readonly FormRecoveryRetentionScope? _recoveryRetentionScope;
    private object? _recoveryHistoryUseIdentity;
    internal bool UsesOwnedRecovery => _recoveryRetentionScope is not null;
    internal FormRecoveryRetentionScope? OriginalRecoveryRetentionScope => _recoveryRetentionScope;
    internal FormRecoveryRetirementReceipt? LastResolvedRecoveryReceipt { get; private set; }
    internal FormRecoveryClosedSnapshotReceipt? LastClosedRecoveryInputReceipt { get; private set; }
    private T? LegacyRecoveryDiagnostic<T>(T? value) where T : class
        => UsesOwnedRecovery ? throw new InvalidOperationException("An issued original action read is required.") : value;
    private void TryRelinquishOwnedClosedInput(FormRecoverySession<FinanceFormRawInput> session)
    {
        if (session.TryGetOwnedInputStamp(out var stamp) && session.TryRelinquishClosedInput(this, stamp, out var receipt))
            LastClosedRecoveryInputReceipt = receipt;
    }
    internal bool TryCaptureRawRecoveryBorrow(object borrower,
        [NotNullWhen(true)] out FormRecoverySession<FinanceFormRawInput>? originalSession,
        [NotNullWhen(true)] out FormRecoverySession<FinanceFormRawInput>.SnapshotBorrow? borrow)
    {
        originalSession = null; borrow = null;
        if (!UsesOwnedRecovery || !CanUseDraft()) return false;
        var session = AcceptDraftRaw(CaptureRawRecoveryInput());
        if (!session.TryBorrowCurrentSnapshot(this, borrower, out borrow)) return false;
        originalSession = session; return true;
    }
    internal sealed record OriginalActionRead(FormRecoverySession<FinanceFormRawInput> OriginalSession,
        FormRecoverySession<FinanceFormRawInput>.SnapshotBorrow Borrow, FormRecoveryActions<FinanceFormRawInput>.OriginalWork Custody);
    private sealed class FormIntent { internal bool Entered, Returned, Touched; }
    private FormIntent _formIntent = new();
    private bool _hasEnteredFinanceVisit;
    private sealed record FinanceEntry(PublicationOwner Owner, FinanceFormRawInput Raw, CancellationToken Cancellation, FormIntent Intent, bool IsFormSubmission, object Receiver);
    internal bool HasEnteredSubmission => _isActive && _formIntent.Entered;
    internal bool HasKnownSubmissionReturn => _isActive && _formIntent.Returned;
    private string OriginalSubmissionOutcomeText => !HasEnteredSubmission ? string.Empty
        : HasKnownSubmissionReturn ? "This submission returned normally. Start a fresh form before submitting again."
        : _isBusy ? "This submission is still in progress. Do not submit it again."
        : "This submission's outcome is unconfirmed. Review the recorded data before starting a fresh form.";

    private void NotifyOriginalSubmissionStatus(MutationContext context)
    {
        if (!context.Entry.IsFormSubmission || !IsCurrentPublicationOwner(context.Publication)) return;
        try { OnPropertyChanged(nameof(Status)); }
        catch (Exception error) { RetainMutationCleanupFailure(context, error); }
    }
    private bool IsCurrentFinanceEntry(FinanceEntry entry)
        => IsCurrentPublicationOwner(entry.Owner) && ReferenceEquals(entry.Intent, _formIntent) &&
            (!entry.IsFormSubmission || !entry.Intent.Entered) && entry.Cancellation == _visitCancellation.Token &&
            !entry.Cancellation.IsCancellationRequested && SameVisibleFinanceInput(entry.Raw, CaptureRawRecoveryInput());
    private bool IsCurrentMutation(MutationContext context)
        => IsCurrentPublicationOwner(context.Publication) &&
            (!context.Entry.IsFormSubmission || ReferenceEquals(context.Entry.Intent, _formIntent)) &&
            (!context.Entry.IsFormSubmission || context.ResetStaged || context.EnteredMutationTask is not null || SameVisibleFinanceInput(context.RawInput, CaptureRawRecoveryInput()));
    private static OriginalUiActionDecision FinanceDecision(MutationContext context)
        => new(context.DomainInvocationEntered
            ? context.DomainReturnObserved ? OriginalUiActionDecisionKind.DomainReturned : OriginalUiActionDecisionKind.HeldOrUnresolved
            : OriginalUiActionDecisionKind.NormalBeforeDomain);
    private void BeginFinanceDomain(MutationContext context, object receiver)
    {
        if (!IsCurrentMutation(context) || !ReferenceEquals(context.DomainReceiver, receiver))
            throw new InvalidOperationException("The original financial action is no longer admitted.");
        if (context.ReturnFacts is { } facts) context.RecoverySession!.BeginRequiredReturn(facts, 1);
        context.DomainInvocationEntered = true;
        if (context.Entry.IsFormSubmission) context.Entry.Intent.Entered = true;
    }
    private async Task InvokeOriginalDomainAsync(MutationContext context, object receiver, Func<Task> producer)
    {
        BeginFinanceDomain(context, receiver);
        try
        {
            var actual = producer(); RetainFinanceDomain(context, actual);
            NotifyOriginalSubmissionStatus(context); // Actual Task already retained; no callback precedes the service call.
            await actual;
            ObserveFinanceDomain(context, null);
            if (context.HadCleanupFailure) ThrowFinanceTail(context);
        }
        catch (Exception error) { RetainMutationFailure(context, error); throw; }
    }
    private async Task<T> InvokeOriginalDomainAsync<T>(MutationContext context, object receiver, Func<Task<T>> producer)
    {
        BeginFinanceDomain(context, receiver);
        try
        {
            var actual = producer(); RetainFinanceDomain(context, actual);
            NotifyOriginalSubmissionStatus(context); // Continue the exact await even if its notification fails.
            var returned = await actual;
            ObserveFinanceDomain(context, returned);
            if (context.HadCleanupFailure) ThrowFinanceTail(context);
            return returned;
        }
        catch (Exception error) { RetainMutationFailure(context, error); throw; }
    }
    private static void RetainFinanceDomain(MutationContext context, Task actual)
    {
        context.EnteredDomainTask = actual;
        if (context.Custody is { } custody) custody.ActionDomainTask = actual;
        if (context.ReturnFacts is { } facts) context.RecoverySession!.RetainRequiredTask(facts, 1, actual);
    }
    private static void ObserveFinanceDomain(MutationContext context, object? actual)
    {
        context.DomainReturnedValue = actual; context.DomainReturnObserved = true;
        if (context.Entry.IsFormSubmission) context.Entry.Intent.Returned = true;
        if (context.Custody is { } custody) custody.ActionDomainReturnedValue = actual;
        context.RecoverySession!.ObserveActionReturn(context.RecoveryAction!, actual);
        var action = context.RecoveryAction!;
        if (!action.OriginalReturnObserved || !ReferenceEquals(action.ActualReturnedValue, actual) || action.FirstFailure is not null ||
            action.BookkeepingFailure is not null || action.ArchiveFailure is not null)
        {
            context.BookkeepingFailure = action.FirstFailure ?? action.BookkeepingFailure ?? action.ArchiveFailure ??
                new InvalidOperationException("The original financial return bookkeeping remains held.");
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(context.BookkeepingFailure).Throw();
        }
    }
    private async Task<PhaseOneSetupStatusDto> ReadOriginalSetupAsync(MutationContext context)
    {
        if (context.ReturnFacts is { } facts) context.RecoverySession!.BeginRequiredReturn(facts, 4);
        var actual = _setup.GetStatusAsync(context.Cancellation);
        if (context.ReturnFacts is not null) context.Custody!.ActionAdditionalReturns[1].Actual = actual;
        if (context.ReturnFacts is { } declared) context.RecoverySession!.RetainRequiredTask(declared, 4, actual);
        var returned = await actual;
        if (context.ReturnFacts is not null) context.Custody!.ActionAdditionalReturns[1].Value = returned;
        return returned;
    }

    private bool CanSubmitFinance => _isActive && !IsBusy && _operationGate.CurrentCount != 0 && !HasEnteredSubmission;
    internal bool TryBorrowLastOriginalAction(object borrower, [NotNullWhen(true)] out OriginalActionRead? read)
    {
        read = null; var custody = _originalMutations.LastOrDefault()?.Custody;
        if (!UsesOwnedRecovery || custody?.ActionReceiver is not MutationContext context || context.RecoveryAction is not { } action ||
            !context.RecoverySession!.TryBorrowCapturedSnapshot(action, this, borrower, out var borrow)) return false;
        read = new(context.RecoverySession, borrow, custody); return true;
    }
    internal bool ReturnOriginalActionRead(OriginalActionRead read, object borrower)
    {
        if (!read.OriginalSession.TryReturnSnapshotBorrow(read.Borrow, this, borrower)) return false;
        TryCompleteFinanceOriginal(read.Custody); return true;
    }
    private Task RunOwnedMutationAsync(FinanceEntry original, Func<MutationContext, Task<OriginalUiActionDecision>> mutation)
    {
        var observation = new OriginalActionFullTaskObserver();
        var selected = new TaskCompletionSource<FormRecoveryActions<FinanceFormRawInput>.OriginalActionSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publication = new TaskCompletionSource();
        if (!IsCurrentFinanceEntry(original) || IsBusy || !_operationGate.Wait(0)) return Task.CompletedTask;
        FormRecoverySession<FinanceFormRawInput>? session;
        try
        {
            if (!TryAcceptRawRecoveryInput(original.Owner.Visit, original.Cancellation, original.Raw, out session) || !IsCurrentFinanceEntry(original))
            { _operationGate.Release(); return Task.CompletedTask; }
        }
        catch { _operationGate.Release(); throw; }
        FormRecoveryActions<FinanceFormRawInput>.OriginalWork custody;
        try { custody = FormRecoveryActions<FinanceFormRawInput>.RetainOriginalActionWork(session, original.Raw, observation); }
        catch { _operationGate.Release(); throw; }
        LastOriginalActionCustody = custody; LastOriginalFullTaskObservation = observation;
        MutationContext? context = null; Task? envelope = null;
        bool observerAttempted = false, constructionAttempted = false, entered = false, gateReleased = false;
        Exception? setupFailure = null;
        void ReleaseUnenteredGate()
        {
            if (entered || gateReleased) return;
            gateReleased = true; _operationGate.Release();
        }
        Task Postlude(CancellationToken stopping)
        {
            custody.ActionPostludeEntered = true;
            return custody.ActionPostludeBodyTask = JoinOwnedFinanceAsync(custody, selected.Task, observation);
        }
        try
        {
            if (!session.TryAdmitSubmission(out var admission))
            {
                ReleaseUnenteredGate(); custody.ReleaseNeverAdmittedPrefix();
                if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
                if (ReferenceEquals(LastOriginalFullTaskObservation, observation)) LastOriginalFullTaskObservation = null;
                return Task.CompletedTask;
            }
            custody.ActionCaptureAdmission = admission;
            custody.ActionPostludeTask = _work.RunAsync(Postlude);
            if (!custody.ActionPostludeEntered || !IsCurrentFinanceEntry(original)) custody.UnusedAdmissionAwaitingSettlement = true;
            else
            {
                observerAttempted = true; observation.Start(_work);
                if (!observation.HasObserverAdmission || !IsCurrentFinanceEntry(original)) custody.UnusedAdmissionAwaitingSettlement = true;
                else
                {
                    session.BeginReceiverConstruction(admission!); constructionAttempted = true;
                    context = new MutationContext(original.Owner.Visit, original.Cancellation, original.Raw)
                    { Entry = original, Publication = original.Owner, DomainReceiver = original.Receiver, RecoverySession = session, Custody = custody, FullTaskObservation = observation };
                    custody.AttachActionReceiver(context); _originalMutations.Add(context);
                    context.RecoveryAction = session.CaptureSubmission(admission!, context); custody.AttachActionFrame(context.RecoveryAction);
                    var facts = context.ReturnFacts = custody.ActionReturnFacts = session.PrepareReturnFacts(context.RecoveryAction, 6);
                    session.RegisterOptionalReturn(facts, 0, context, FormRecoveryReturnKind.ActualTask);
                    session.RegisterOptionalReturn(facts, 1, original.Receiver, FormRecoveryReturnKind.ActualTask);
                    session.RegisterOptionalReturn(facts, 2, _localNotificationCoordinator ?? (object)this, FormRecoveryReturnKind.ActualTask);
                    custody.ActionAdditionalReturns = [new(3, mutation), new(4, _setup), new(5, this)];
                    foreach (var operand in custody.ActionAdditionalReturns)
                        session.RegisterOptionalReturn(facts, operand.Index, operand.Receiver, FormRecoveryReturnKind.ActualTask);
                    observation.BindOwner(error => RetainMutationFailure(context, error, propagateReportFailure: true));
                    session.BeginOriginalProducer(facts);
                    Task Produce(CancellationToken stopping)
                    {
                        session.BeginRequiredReturn(facts, 0); entered = true;
                        var body = RunOriginalMutationAsync(context, mutation, publication.Task);
                        context.OriginalUiBodyTask = body; custody.AttachActionBodyTask(body); session.RetainRequiredTask(facts, 0, body); return body;
                    }
                    envelope = _work.RunAsync(Produce); context.OriginalTask = envelope;
                    observation.SelectTask(envelope); custody.AttachActionFullTask(envelope); session.RetainActionTask(context.RecoveryAction, envelope);
                    if (entered && IsCurrentMutation(context)) PublishOriginal(context.Publication, () => IsBusy = true);
                    publication.TrySetResult();
                }
            }
        }
        catch (Exception error)
        {
            setupFailure = error; custody.RetainCaughtActionFailure(error);
            try
            {
                if (context is not null) { context.PublicationFailure = error; RetainMutationFailure(context, error); }
                else if (constructionAttempted && custody.ActionCaptureAdmission is { } admission)
                    session.RecordConstructionFailure(admission, custody, error);
                else custody.UnusedAdmissionAwaitingSettlement = true;
            }
            catch (Exception later) { custody.RetainPostludeFailure(later); }
            publication.TrySetException(error);
        }
        finally
        {
            if (observerAttempted && envelope is null)
            { if (setupFailure is null) observation.SelectNoOriginalProducer(); else observation.SelectNoTask(setupFailure); }
            selected.TrySetResult(new(context, envelope, setupFailure, observerAttempted));
            publication.TrySetResult();
            ReleaseUnenteredGate();
        }
        return FormRecoveryActions<FinanceFormRawInput>.RetainOriginalPostludeCaller(custody, (prior, oldSession) =>
        {
            TryRelinquishOwnedClosedInput(oldSession);
            if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, prior)) LastOriginalFullTaskObservation = null;
        }, () => TryCompleteFinanceOriginal(custody));
    }
    private async Task JoinOwnedFinanceAsync(FormRecoveryActions<FinanceFormRawInput>.OriginalWork custody,
        Task<FormRecoveryActions<FinanceFormRawInput>.OriginalActionSelection> selection, OriginalActionFullTaskObserver observation)
    {
        try
        {
            var joined = await FormRecoveryActions<FinanceFormRawInput>.JoinOriginalActionReturnsAsync(custody, selection, observation);
            if (joined.Recorded && joined.ObserverFailure is null && custody.ActionSession is { } session && custody.ActionReturnFacts is { } facts &&
                session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out _)) { }
            joined.ThrowOriginalTailFailure();
        }
        catch (Exception error) { custody.RetainPostludeFailure(error); throw; }
    }
    private void TryCompleteFinanceOriginal(FormRecoveryActions<FinanceFormRawInput>.OriginalWork custody)
    {
        if (!custody.ActionPostludeReturnsJoined || !custody.OriginalAndObserverReturnsJoined || custody.FirstCaughtActionFailure is not null || custody.FirstPostludeFailure is not null ||
            custody.RetirementAttemptFailure is not null || custody.ActionReceiver is not MutationContext context || context.OriginalFailure is not null ||
            context.PublicationFailure is not null || context.BookkeepingFailure is not null || context.HadCleanupFailure || context.ReturnFacts is not { } facts ||
            custody.ActionFullFailure is not null || custody.ActionUiFailure is not null || custody.ActionDomainFailure is not null || custody.ActionDefaultFailure is not null ||
            custody.ActionAdditionalReturns.Any(operand => operand.Failure is not null)) return;
        var decision = context.CoreDecision;
        if (decision is null && !TryObservePreCoreUiReturn(custody, context, out decision)) return;
        if (decision is null) return;
        if (!context.DomainReturnObserved && (context.DomainInvocationEntered || decision.Kind != OriginalUiActionDecisionKind.NormalBeforeDomain)) return;
        FormIntent? automaticallyPublished = null;
        // All actual original and helper returns are consumed. A held reader/common ACK
        // never becomes a new UI eligibility gate; later fallible finalization is guarded.
        // New UI intent is based on genuine original task success, never a held reader or common ACK gate.
        if (context.ResetStaged && !context.AutomaticIntentAttempted && IsCurrentMutation(context) &&
            (!context.Entry.Intent.Entered || context.Entry.IsFormSubmission && context.Entry.Intent.Returned))
        {
            context.AutomaticIntentAttempted = true;
            var old = _formIntent; var next = new FormIntent(); _formIntent = next; automaticallyPublished = next;
            try
            {
                AddCommand.NotifyCanExecuteChanged();
                var nextOwner = context.Publication with { Intent = next };
                if (!next.Touched && IsCurrentPublicationOwner(nextOwner)) OnPropertyChanged(nameof(Status));
            }
            catch (Exception error)
            {
                if (ReferenceEquals(_formIntent, next) && !next.Touched && context.Visit == _navigationVersion) _formIntent = old;
                RetainMutationCleanupFailure(context, error); custody.RetainPostludeFailure(error); throw;
            }
        }
        try
        {
            var outcome = context.DomainReturnObserved ? context.DomainReturnedValue ?? (object)context : decision;
            if (!context.RecoverySession!.TryPrepareResolvedRetirement(facts, this, FormRecoveryResolution.KnownReturn,
                outcome, context, null, Array.Empty<FormRecoveryFailure>(), out var prepared) || prepared is null ||
                !context.RecoverySession.ConfirmOriginalBorrowRelease(prepared, this) ||
                !context.RecoverySession.TryCommitRetirement(prepared, out var receipt) || receipt is null) return;
            TryRelinquishOwnedClosedInput(context.RecoverySession);
            custody.ReleaseResolvedActionGraph(receipt); custody.ReleaseCleanPostludeEdge(); _originalMutations.Remove(context);
            if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, context.FullTaskObservation)) LastOriginalFullTaskObservation = null;
            LastResolvedRecoveryReceipt = receipt;
        }
        catch (Exception error)
        {
            if (automaticallyPublished is not null && ReferenceEquals(_formIntent, automaticallyPublished) && !automaticallyPublished.Touched &&
                context.Visit == _navigationVersion) _formIntent = context.Entry.Intent;
            custody.RetirementAttemptFailure ??= error; custody.RetainPostludeFailure(error); throw;
        }
    }

    private bool TryObservePreCoreUiReturn(FormRecoveryActions<FinanceFormRawInput>.OriginalWork custody, MutationContext context,
        [NotNullWhen(true)] out OriginalUiActionDecision? decision)
    {
        decision = null;
        if (!custody.ActionPostludeReturnsJoined || !custody.ActionUiReturnObserved || context.DomainInvocationEntered ||
            context.EnteredMutationTask is not null || context.CoreDecision is not null || context.OriginalFailure is not null ||
            context.PublicationFailure is not null || context.BookkeepingFailure is not null || context.HadCleanupFailure ||
            custody.FirstCaughtActionFailure is not null || custody.FirstPostludeFailure is not null ||
            custody.ActionUiReturnedValue is not OriginalUiActionDecision { Kind: OriginalUiActionDecisionKind.NormalBeforeDomain } actual ||
            context.ReturnFacts is not { } facts || context.RecoveryAction is not { } action ||
            !context.RecoverySession!.TrySealOptionalAdmissionAfterFullReturn(facts, this, out var closure) || closure is null) return false;
        for (var index = 1; index < 6; index++)
            if (!context.RecoverySession.TryGetProvedOptionalNonEntry(facts, closure, index, out _)) return false;
        context.RecoverySession.ObserveActionReturn(action, actual); // The actual UI return; no Core Task/value is fabricated.
        if (!action.OriginalReturnObserved || !ReferenceEquals(action.ActualReturnedValue, actual) ||
            action.FirstFailure is not null || action.BookkeepingFailure is not null || action.ArchiveFailure is not null) return false;
        decision = actual; return true;
    }

}
