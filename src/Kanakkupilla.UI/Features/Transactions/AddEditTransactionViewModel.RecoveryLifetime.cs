using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class AddEditTransactionViewModel
{
    internal FormRecoveryClosedSnapshotReceipt? LastClosedRecoveryInputReceipt { get; private set; }
    private void TryRelinquishOwnedClosedInput(FormRecoverySession<TransactionFormRawInput> originalSession)
    {
        if (originalSession.TryGetOwnedInputStamp(out var stamp) &&
            originalSession.TryRelinquishClosedInput(this, stamp, out var receipt))
            LastClosedRecoveryInputReceipt = receipt;
        // Captured action and issued-reader snapshots remain their own charged/retained roots.
    }

    private Task RunOwnedSubmittedCommand(SubmittedCommandEntry entry, bool isTemplate,
        SubmittedTemplateDeletionInput? deletion = null)
    {
        var owner = entry.Owner; var navigation = entry.Navigation; var originalRequest = entry.Request; var raw = entry.Raw;
        if (_work.IsClosing || !IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null) || IsSaving ||
            (!isTemplate && deletion is null && (IsRecordSaved || HasEnteredFinancialMutation)))
            return Task.CompletedTask;
        if (!isTemplate && deletion is null && !PreparedReviewStillMatches()) return Task.CompletedTask;
        if (!TryAcceptRawRecoveryInput(owner, navigation, raw, out var session)) return Task.CompletedTask;
        if (!IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null)) return Task.CompletedTask;
        SubmittedTransactionInput? input = null;
        if (deletion is null)
        {
            var error = TryParseSubmittedInput(raw, isTemplate, out input);
            if (!IsCurrentSubmittedEntry(entry, !isTemplate)) return Task.CompletedTask;
            StatusText = error;
            if (!IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null)) return Task.CompletedTask;
            if (!string.IsNullOrWhiteSpace(error))
            {
                if (!isTemplate) ClearInvalidConfirmation(owner, navigation, originalRequest);
                return Task.CompletedTask;
            }
        }
        if (!IsCurrentPresentationVisit(owner) || navigation != _navigationVersion || originalRequest != _saveRequestVersion ||
            (!isTemplate && deletion is null && HasEnteredFinancialMutation)) return Task.CompletedTask;
        // Allocate the selection/observer holders before acquiring the command gate.
        var observation = new OriginalActionFullTaskObserver();
        var selected = new TaskCompletionSource<FormRecoveryActions<TransactionFormRawInput>.OriginalActionSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_saveGate.Wait(0)) return Task.CompletedTask;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork custody;
        try { custody = FormRecoveryActions<TransactionFormRawInput>.RetainOriginalActionWork(session, raw, observation); }
        catch { _saveGate.Release(); throw; }
        FormRecoverySession<TransactionFormRawInput>.CaptureAdmission? admission;
        bool admitted;
        try
        {
            // The product root owns the exact session even if a common admission fails
            // after charging/rooting its own partial prefix but before returning its ticket.
            admitted = session.TryAdmitSubmission(out admission);
        }
        catch (Exception failure)
        {
            custody.RetainCaughtActionFailure(failure);
            LastOriginalActionCustody = custody; LastOriginalFullTaskObservation = observation;
            try { _saveGate.Release(); }
            catch (Exception later) { custody.RetainPostludeFailure(later); throw new AggregateException(failure, later); }
            throw;
        }
        if (!admitted)
        {
            _saveGate.Release();
            custody.ReleaseNeverAdmittedPrefix();
            if (IsCurrentPresentationVisit(owner))
                StatusText = "Some earlier changes are unresolved. Your draft is still available; no new action was started.";
            return Task.CompletedTask;
        }
        custody.ActionCaptureAdmission = admission;
        LastOriginalActionCustody = custody;
        LastOriginalFullTaskObservation = observation;
        TransactionMutationContext? context = null;
        Task? envelope = null;
        var observerAttempted = false;
        var constructionAttempted = false;
        var gateReleaseAttempted = false;
        void ReleaseUnenteredGate()
        {
            if (gateReleaseAttempted || context?.UiProducerEntered == true) return;
            gateReleaseAttempted = true;
            if (context is not null) context.GateReleaseAttempted = true;
            try { _saveGate.Release(); }
            catch (Exception failure) { custody.RetainPostludeFailure(failure); throw; }
        }
        void ReturnUnusedAdmission()
        {
            if (!constructionAttempted) custody.UnusedAdmissionAwaitingSettlement = true;
            // Capacity remains charged through real helper/observer/refusal error tails.
        }
        Task ProducePostlude(CancellationToken stopping)
        {
            custody.ActionPostludeEntered = true;
            // Stop does not replace the joins of the exact original operands.
            var original = RunOwnedTransactionPostludeAsync(custody, selected.Task, observation);
            custody.ActionPostludeBodyTask = original;
            return original;
        }
        try
        {
            custody.ActionPostludeTask = _work.RunAsync(ProducePostlude);
            if (!custody.ActionPostludeEntered)
            {
                ReturnUnusedAdmission();
                ReleaseUnenteredGate();
                selected.TrySetResult(new(null, null, null, false));
                publication.TrySetResult();
                return RetainOwnedCaller(custody);
            }
            if (!IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null))
            {
                ReturnUnusedAdmission(); ReleaseUnenteredGate();
                selected.TrySetResult(new(null, null, null, false)); publication.TrySetResult();
                return RetainOwnedCaller(custody);
            }
            observerAttempted = true;
            observation.Start(_work);
            if (!observation.HasObserverAdmission)
            {
                ReturnUnusedAdmission();
                ReleaseUnenteredGate();
                selected.TrySetResult(new(null, null, null, true));
                publication.TrySetResult();
                return RetainOwnedCaller(custody);
            }

            if (!IsCurrentSubmittedEntry(entry, !isTemplate && deletion is null))
            {
                ReturnUnusedAdmission(); ReleaseUnenteredGate();
                observation.SelectNoOriginalProducer();
                selected.TrySetResult(new(null, null, null, true)); publication.TrySetResult();
                return RetainOwnedCaller(custody);
            }
            if (!isTemplate && deletion is null && !PreparedReviewStillMatches())
            {
                ReturnUnusedAdmission(); ReleaseUnenteredGate(); observation.SelectNoOriginalProducer();
                selected.TrySetResult(new(null, null, null, true)); publication.TrySetResult();
                return RetainOwnedCaller(custody);
            }
            session.BeginReceiverConstruction(admission!);
            constructionAttempted = true;
            context = new(owner, ++_saveRequestVersion, raw, input, isTemplate, session, deletion)
            {
                Custody = custody,
                FullTaskObservation = observation,
                RecoveryEpochIdentity = _recoveryEpochIdentity,
                OriginalPreview = entry.Preview,
                DomainReceiver = isTemplate || deletion is not null ? _captureService : _transactionService,
            };
            custody.AttachActionReceiver(context);
            _originalMutations.Add(context);
            context.Action = session.CaptureSubmission(admission!, context);
            custody.AttachActionFrame(context.Action);
            var facts = session.PrepareReturnFacts(context.Action, 3);
            context.ReturnFacts = custody.ActionReturnFacts = facts;
            // UI entry is optional because the actual AppWork may refuse before Produce.
            // The complete original roster exists before the original producer invocation.
            session.RegisterOptionalReturn(facts, 0, context, FormRecoveryReturnKind.ActualTask);
            session.RegisterOptionalReturn(facts, 1, context.DomainReceiver!, FormRecoveryReturnKind.ActualTask);
            session.RegisterOptionalReturn(facts, 2, _captureService, FormRecoveryReturnKind.ActualTask);
            observation.BindOwner(error => RetainTransactionFailure(context, error, propagateReportFailure: true));
            session.BeginOriginalProducer(facts);
            var originalContext = context;
            Task ProduceOriginal(CancellationToken stopping)
            {
                if (originalContext.UiAdmissionClosed) return Task.CompletedTask;
                session.BeginRequiredReturn(facts, 0);
                originalContext.UiProducerEntered = true;
                var ui = RunOriginalSubmittedMutationAsync(originalContext, publication.Task);
                originalContext.OriginalUiBodyTask = ui;
                custody.AttachActionBodyTask(ui);
                session.RetainRequiredTask(facts, 0, ui);
                return ui;
            }
            envelope = _work.RunAsync(ProduceOriginal);
            context.OriginalTask = envelope;
            observation.SelectTask(envelope); // The exact returned Task precedes fallible common bookkeeping.
            custody.AttachActionFullTask(envelope);
            session.RetainActionTask(context.Action, envelope);
            if (!context.UiProducerEntered)
            {
                context.UiAdmissionClosed = true;
                ReleaseUnenteredGate();
                publication.TrySetResult();
            }
            else
            {
                if (!IsCurrentSave(context.Owner, context.Request))
                    throw new OperationCanceledException("The original transaction editor visit ended.", owner.Token);
                IsSaving = true;
                if (!IsCurrentSave(context.Owner, context.Request))
                    throw new OperationCanceledException("The original transaction editor visit ended.", owner.Token);
                publication.TrySetResult();
            }
            selected.TrySetResult(new(context, envelope, null, true));
        }
        catch (Exception failure)
        {
            custody.RetainCaughtActionFailure(failure);
            try
            {
                if (context is not null)
                {
                    context.UiAdmissionClosed = true;
                    context.PublicationFailure = failure;
                    RetainTransactionFailure(context, failure);
                }
                else if (constructionAttempted)
                    session.RecordConstructionFailure(admission!, custody, failure);
                else ReturnUnusedAdmission();
            }
            catch (Exception later) { custody.RetainPostludeFailure(later); }
            finally
            {
                // Every admitted observer/postlude receives its selection even when
                // original reporting or admission cleanup itself fails.
                try
                {
                    if (envelope is not null) observation.SelectTask(envelope);
                    else if (observerAttempted) observation.SelectNoTask(failure);
                }
                catch (Exception later) { custody.RetainPostludeFailure(later); }
                if (context?.UiProducerEntered == true) publication.TrySetException(failure);
                else
                {
                    publication.TrySetResult();
                    try { ReleaseUnenteredGate(); }
                    catch (Exception later) { custody.RetainPostludeFailure(later); }
                }
                selected.TrySetResult(new(context, envelope, failure, observerAttempted));
            }
        }
        return RetainOwnedCaller(custody);
    }

    private Task RetainOwnedCaller(FormRecoveryActions<TransactionFormRawInput>.OriginalWork custody)
        => FormRecoveryActions<TransactionFormRawInput>.RetainOriginalPostludeCaller(custody, (originalObserver, originalSession) =>
        {
            TryRelinquishOwnedClosedInput(originalSession);
            if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, originalObserver)) LastOriginalFullTaskObservation = null;
        }, () => TryRetireResolvedTransaction(custody));

    private async Task RunOwnedTransactionPostludeAsync(
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork custody,
        Task<FormRecoveryActions<TransactionFormRawInput>.OriginalActionSelection> selectionTask,
        OriginalActionFullTaskObserver observation)
    {
        try
        {
            var joined = await FormRecoveryActions<TransactionFormRawInput>.JoinOriginalActionReturnsAsync(
                custody, selectionTask, observation);
            if (joined.Selection.Receiver is TransactionMutationContext context && context.ReturnFacts is { } facts)
            {
                ProjectFinancialOutcome(context);
                if (joined.Recorded && joined.ObserverFailure is null &&
                    context.Session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out _))
                    TryRetireResolvedTransaction(custody);
            }
            joined.ThrowOriginalTailFailure();
        }
        catch (Exception error) { custody.RetainPostludeFailure(error); throw; }
    }

    private void ProjectFinancialOutcome(TransactionMutationContext context)
    {
        if (!context.FinancialInvocationEntered || context.IsTemplate || context.Deletion is not null ||
            !ReferenceEquals(context.RecoveryEpochIdentity, _recoveryEpochIdentity) || !IsCurrentFinancialMutation(context)) return;
        var prior = CurrentProjectedFinancialOutcome;
        var returned = prior?.Returned == true || context.DomainReturnObserved;
        _projectedFinancialOutcome = new(context.RecoveryEpochIdentity!, true, returned,
            prior?.Added == true || context.DomainReturnObserved && !context.Input!.EditingId.HasValue,
            prior?.Corrected == true || context.DomainReturnObserved && context.Input!.EditingId.HasValue,
            prior?.DefaultsFailed == true || context.DefaultFailureObserved,
            prior?.Unknown == true || !context.DomainReturnObserved && context.OriginalFailure is not null,
            !returned && (prior?.Pending == true || context.OriginalFailure is null));
    }

    private void TryRetireResolvedTransaction(FormRecoveryActions<TransactionFormRawInput>.OriginalWork custody)
    {
        if (!custody.OriginalAndObserverReturnsJoined || custody.FirstPostludeFailure is not null ||
            custody.RetirementAttemptFailure is not null || custody.ActionRetirementReceipt is not null ||
            custody.ActionReceiver is not TransactionMutationContext context || context.ReturnFacts is not { } facts ||
            context.Action is not { } action || !(context.DomainReturnObserved || TryObserveNoDomainDecision(custody, context)) || context.OriginalFailure is not null ||
            context.PublicationFailure is not null || context.BookkeepingFailure is not null || context.HadCleanupFailure ||
            context.DefaultFailureObserved || custody.ActionFullFailure is not null || custody.ActionUiFailure is not null ||
            custody.ActionDomainFailure is not null || custody.ActionDefaultFailure is not null) return;
        try
        {
            ProjectFinancialOutcome(context); // Same-visit values only; never retains a token/raw/Task graph.
            if (!context.Session.TryPrepareResolvedRetirement(facts, this, FormRecoveryResolution.KnownReturn,
                context.DomainReturnObserved ? context.DomainReturnedValue ?? (object)context : custody.ActionUiReturnedValue!, context, null, Array.Empty<FormRecoveryFailure>(), out var prepared) ||
                prepared is null || !context.Session.ConfirmOriginalBorrowRelease(prepared, this) ||
                !context.Session.TryCommitRetirement(prepared, out var receipt) || receipt is null) return;
            if (!context.DomainInvocationEntered) TryRelinquishOwnedClosedInput(context.Session);
            custody.ReleaseResolvedActionGraph(receipt);
            custody.ReleaseCleanPostludeEdge(); // Also handles a captured read returned after the postlude.
            _originalMutations.Remove(context);
            if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, context.FullTaskObservation)) LastOriginalFullTaskObservation = null;
            if (ReferenceEquals(context.RecoveryEpochIdentity, _recoveryEpochIdentity)) LastResolvedRecoveryReceipt = receipt;
        }
        catch (Exception failure)
        {
            custody.RetirementAttemptFailure ??= failure;
            custody.RetainPostludeFailure(failure);
            throw;
        }
    }

    private static void BeginOwnedDomainReturn(TransactionMutationContext context)
    {
        if (context.ReturnFacts is { } facts) context.Session.BeginRequiredReturn(facts, 1);
        context.DomainInvocationEntered = true;
    }

    private T? LegacyRecoveryDiagnostic<T>(T? value) where T : class
    {
        if (UsesOwnedRecovery) throw new InvalidOperationException("An issued original action read is required.");
        return value;
    }

    private static void RetainOwnedDomainTask(TransactionMutationContext context, Task actual)
    {
        if (context.Custody is { } custody) custody.ActionDomainTask = actual;
        if (context.ReturnFacts is { } facts) context.Session.RetainRequiredTask(facts, 1, actual);
    }

    private bool TryObserveNoDomainDecision(FormRecoveryActions<TransactionFormRawInput>.OriginalWork custody, TransactionMutationContext context)
    {
        if (!custody.ActionPostludeReturnsJoined || context.DomainInvocationEntered || context.OriginalFailure is not null ||
            context.PublicationFailure is not null || context.BookkeepingFailure is not null || context.HadCleanupFailure ||
            custody.FirstCaughtActionFailure is not null || custody.FirstPostludeFailure is not null ||
            custody.ActionFullFailure is not null || custody.ActionUiFailure is not null || custody.ActionDomainFailure is not null || custody.ActionDefaultFailure is not null ||
            custody.ActionUiReturnedValue is not OriginalUiActionDecision { Kind: OriginalUiActionDecisionKind.NormalBeforeDomain } decision ||
            context.ReturnFacts is not { } facts || context.Action is not { } action ||
            !context.Session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out var closure) || closure is null ||
            !context.Session.TryGetProvedOptionalNonEntry(facts, closure, 1, out _) ||
            !context.Session.TryGetProvedOptionalNonEntry(facts, closure, 2, out _)) return false;
        context.Session.ObserveActionReturn(action, decision);
        return action.OriginalReturnObserved && ReferenceEquals(action.ActualReturnedValue, decision) &&
            action.FirstFailure is null && action.BookkeepingFailure is null && action.ArchiveFailure is null;
    }

}
