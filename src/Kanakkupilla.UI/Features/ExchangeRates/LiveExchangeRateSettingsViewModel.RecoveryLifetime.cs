using System.Diagnostics.CodeAnalysis;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.UI.ViewModels;

public partial class LiveExchangeRateSettingsViewModel
{
    private readonly FormRecoveryRetentionScope? _recoveryRetentionScope;
    private object? _recoveryHistoryUseIdentity;
    internal bool UsesOwnedRecovery => _recoveryRetentionScope is not null;
    internal FormRecoveryRetentionScope? OriginalRecoveryRetentionScope => _recoveryRetentionScope;
    internal FormRecoveryRetirementReceipt? LastResolvedRecoveryReceipt { get; private set; }
    internal FormRecoveryClosedSnapshotReceipt? LastClosedRecoveryInputReceipt { get; private set; }
    private T? LegacyRecoveryDiagnostic<T>(T? value) where T : class
        => UsesOwnedRecovery ? throw new InvalidOperationException("An issued original action read is required.") : value;
    private void TryRelinquishOwnedClosedInput(FormRecoverySession<FxFormRawInput> session)
    {
        if (session.TryGetOwnedInputStamp(out var stamp) && session.TryRelinquishClosedInput(this, stamp, out var receipt))
            LastClosedRecoveryInputReceipt = receipt;
    }
    internal bool TryCaptureRawRecoveryBorrow(object borrower,
        [NotNullWhen(true)] out FormRecoverySession<FxFormRawInput>? originalSession,
        [NotNullWhen(true)] out FormRecoverySession<FxFormRawInput>.SnapshotBorrow? borrow)
    {
        originalSession = null; borrow = null;
        if (!UsesOwnedRecovery || !CanUseDraft()) return false;
        var session = AcceptDraftRaw(CaptureRawRecoveryInput());
        if (!session.TryBorrowCurrentSnapshot(this, borrower, out borrow)) return false;
        originalSession = session; return true;
    }
    internal sealed record OriginalActionRead(FormRecoverySession<FxFormRawInput> OriginalSession,
        FormRecoverySession<FxFormRawInput>.SnapshotBorrow Borrow, FormRecoveryActions<FxFormRawInput>.OriginalWork Custody);
    internal Task? LastOriginalRecoveryFinalizationTask { get; private set; }
    private sealed record ProviderEntry(PublicationOwner Owner, FxFormRawInput Raw, long CredentialEditVersion);
    internal bool TryBorrowLastOriginalAction(object borrower, [NotNullWhen(true)] out OriginalActionRead? read)
    {
        read = null; var context = _currentOriginalAction;
        if (!UsesOwnedRecovery || context?.Action is not { } action || context.Custody is not { } custody ||
            !context.Session.TryBorrowCapturedSnapshot(action, this, borrower, out var borrow)) return false;
        read = new(context.Session, borrow, custody); return true;
    }
    internal bool ReturnOriginalActionRead(OriginalActionRead read, object borrower)
    {
        if (!read.OriginalSession.TryReturnSnapshotBorrow(read.Borrow, this, borrower)) return false;
        TryFinalizeOwnedProvider(read.Custody); return true;
    }
    private async Task RunOwnedProviderAsync(ProviderEntry entry,
        Func<CancellationToken, Task<LiveExchangeRateStatusDto>> action, string successText, string kind, TimeSpan budget, bool configurationChanged, bool refreshAfterEnable, bool requireManage)
    {
        var owner = entry.Owner;
        bool Current()
        {
            var canManage = !requireManage || CanManageConnection;
            var unlocked = _appLock?.IsUnlocked != false;
            return canManage && unlocked && IsCurrentPublicationOwner(owner) && entry.CredentialEditVersion == _credentialEditVersion &&
                CaptureRawRecoveryInput() == entry.Raw;
        }
        if (!Current()) return;
        if (!TryAcceptRawRecoveryInput(owner.Visit, entry.Raw, out var session) || !Current()) return;
        var observation = new OriginalActionFullTaskObserver();
        var custody = FormRecoveryActions<FxFormRawInput>.RetainOriginalActionWork(session, entry.Raw, observation);
        LastOriginalActionCustody = custody; LastOriginalFullTaskObservation = observation;
        var selected = new TaskCompletionSource<FormRecoveryActions<FxFormRawInput>.OriginalActionSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publication = new TaskCompletionSource<Exception?>();
        OriginalProviderAction? context = null; Task<LiveExchangeRateStatusDto?>? envelope = null;
        Exception? setupFailure = null; bool observerAttempted = false, constructionAttempted = false, tailStarted = false;
        Task Postlude(CancellationToken stopping)
        {
            custody.ActionPostludeEntered = true;
            return custody.ActionPostludeBodyTask = JoinOwnedProviderAsync(custody, selected.Task, observation);
        }
        try
        {
            if (!session.TryAdmitSubmission(out var admission))
            {
                custody.ReleaseNeverAdmittedPrefix();
                if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
                if (ReferenceEquals(LastOriginalFullTaskObservation, observation)) LastOriginalFullTaskObservation = null;
                return;
            }
            custody.ActionCaptureAdmission = admission;
            custody.ActionPostludeTask = _work!.RunAsync(Postlude);
            if (!custody.ActionPostludeEntered || !Current()) custody.UnusedAdmissionAwaitingSettlement = true;
            else
            {
                observerAttempted = true; observation.Start(_work);
                if (!observation.HasObserverAdmission || !Current()) custody.UnusedAdmissionAwaitingSettlement = true;
                else
                {
                    tailStarted = true;
                    var tailEntered = FormRecoveryActions<FxFormRawInput>.StartOriginalCallerTail(custody, _work!, () => TryFinalizeOwnedProvider(custody));
                    LastOriginalRecoveryFinalizationTask = custody.ActionFinalizationTask;
                    if (!tailEntered || !Current()) custody.UnusedAdmissionAwaitingSettlement = true;
                    else
                    {
                        session.BeginReceiverConstruction(admission!); constructionAttempted = true;
                        owner = owner with { Request = ++_request };
                        context = new OriginalProviderAction(kind, session) { Custody = custody, Owner = owner, FullTaskObservation = observation, ExpectedInput = entry.Raw, ReadCurrentInput = CaptureRawRecoveryInput, ExpectedCredentialEditVersion = entry.CredentialEditVersion, ReadCredentialEditVersion = () => _credentialEditVersion };
                        custody.AttachActionReceiver(context);
                        context.Action = session.CaptureSubmission(admission!, context); custody.AttachActionFrame(context.Action);
                        var facts = context.Facts = custody.ActionReturnFacts = session.PrepareReturnFacts(context.Action, 3);
                        session.RegisterOptionalReturn(facts, 0, context, FormRecoveryReturnKind.ActualTask);
                        // Refresh is issued to the session; every other primary is issued to the rate service.
                        object primaryReceiver = kind == "refresh" ? _session : _rates;
                        session.RegisterOptionalReturn(facts, 1, primaryReceiver, FormRecoveryReturnKind.ActualTask);
                        session.RegisterOptionalReturn(facts, 2, _session, FormRecoveryReturnKind.ActualTask);
                        custody.ActionReadReturnedUiValue = actual => ((Task<LiveExchangeRateStatusDto?>)actual).GetAwaiter().GetResult();
                        observation.BindOwner(error => context.Keep(error, propagateReportFailure: true));
                        session.BeginOriginalProducer(facts);
                        bool entered = false;
                        Task<LiveExchangeRateStatusDto?> Produce(CancellationToken stopping)
                        {
                            session.BeginRequiredReturn(facts, 0); entered = true;
                            var body = RunOriginalActionAsync(context, publication.Task, action, successText, budget,
                                owner.Visit, owner.Request, owner.Generation, stopping, configurationChanged, refreshAfterEnable);
                            custody.AttachActionBodyTask(body); session.RetainRequiredTask(facts, 0, body); return body;
                        }
                        envelope = _work.RunAsync(Produce);
                        context.ActualFullTask = envelope; custody.AttachActionFullTask(envelope); observation.SelectTask(envelope);
                        session.RetainActionTask(context.Action, envelope);
                        if (Current()) _currentOriginalAction = context;
                        publication.TrySetResult(null);
                        custody.ActionDecisionTask = context.Observer.Task;
                        if (!entered) context.Observer.TrySetResult();
                    }
                }
            }
        }
        catch (Exception error)
        {
            setupFailure = error; custody.RetainCaughtActionFailure(error);
            try
            {
                if (context is not null) context.Keep(error);
                else if (constructionAttempted && custody.ActionCaptureAdmission is { } admission)
                    session.RecordConstructionFailure(admission, custody, error);
                else custody.UnusedAdmissionAwaitingSettlement = true;
            }
            catch (Exception later) { custody.RetainPostludeFailure(later); }
            publication.TrySetResult(error);
            if (custody.ActionBodyTask is null) context?.Observer.TrySetResult();
        }
        finally
        {
            if (observerAttempted && envelope is null)
            {
                if (setupFailure is null) observation.SelectNoOriginalProducer();
                else observation.SelectNoTask(setupFailure);
            }
            selected.TrySetResult(new(context, envelope, setupFailure, observerAttempted));
            publication.TrySetResult(setupFailure);
            if (custody.ActionCaptureAdmission is not null || custody.ActionFrame is not null)
            {
                var caller = FormRecoveryActions<FxFormRawInput>.RetainOriginalPostludeCaller(custody, (prior, oldSession) =>
                {
                    TryRelinquishOwnedClosedInput(oldSession);
                    if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
                    if (ReferenceEquals(LastOriginalFullTaskObservation, prior)) LastOriginalFullTaskObservation = null;
                });
                if (tailStarted) FormRecoveryActions<FxFormRawInput>.SelectOriginalCallerTail(custody, caller);
                else LastOriginalRecoveryFinalizationTask = caller;
            }
        }
        // This is the bounded decision, not the provider full or final postlude caller.
        if (context is not null) await context.Observer.Task;
        if (setupFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(setupFailure).Throw();
    }
    private async Task JoinOwnedProviderAsync(FormRecoveryActions<FxFormRawInput>.OriginalWork custody,
        Task<FormRecoveryActions<FxFormRawInput>.OriginalActionSelection> selection, OriginalActionFullTaskObserver observation)
    {
        try
        {
            var joined = await FormRecoveryActions<FxFormRawInput>.JoinOriginalActionReturnsAsync(custody, selection, observation);
            if (joined.Recorded && joined.ObserverFailure is null && custody.ActionSession is { } session && custody.ActionReturnFacts is { } facts)
                session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out _);
            joined.ThrowOriginalTailFailure();
        }
        catch (Exception error) { custody.RetainPostludeFailure(error); throw; }
    }
    private void TryFinalizeOwnedProvider(FormRecoveryActions<FxFormRawInput>.OriginalWork custody)
    {
        if (!custody.ActionTailReturnsJoined || !custody.PostludeEnvelopeObserved || !custody.OriginalAndObserverReturnsJoined ||
            custody.FirstPostludeFailure is not null || custody.FirstCaughtActionFailure is not null || custody.RetirementAttemptFailure is not null) return;
        if (custody.ActionReceiver is null && custody.UnusedAdmissionAwaitingSettlement &&
            custody.ActionSession is { } unusedSession && custody.ActionCaptureAdmission is { } unused && unusedSession.ReleaseUnusedAdmission(unused))
        {
            custody.UnusedAdmissionReleased = true; TryRelinquishOwnedClosedInput(unusedSession);
            custody.ReleaseUnusedActionGraph(); custody.ReleaseCleanPostludeEdge(); return;
        }
        if (custody.ActionReceiver is not OriginalProviderAction context || (!context.ActualChildReturnObserved && !TryObserveNormalNoPrimary(custody, context)) ||
            context.FirstFailure is not null || context.Facts is not { } facts || custody.ActionFullFailure is not null ||
            custody.ActionUiFailure is not null || custody.ActionDomainFailure is not null || custody.ActionDefaultFailure is not null) return;
        try
        {
            if (!context.Session.TryPrepareResolvedRetirement(facts, this, FormRecoveryResolution.KnownReturn,
                context.ActualReturnedStatus ?? (object)context, context, null, Array.Empty<FormRecoveryFailure>(), out var prepared) ||
                prepared is null || !context.Session.ConfirmOriginalBorrowRelease(prepared, this) ||
                !context.Session.TryCommitRetirement(prepared, out var receipt) || receipt is null) return;
            TryRelinquishOwnedClosedInput(context.Session);
            custody.ReleaseResolvedActionGraph(receipt); custody.ReleaseCleanPostludeEdge();
            if (ReferenceEquals(_currentOriginalAction, context)) _currentOriginalAction = null;
            if (ReferenceEquals(LastOriginalActionCustody, custody)) LastOriginalActionCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, context.FullTaskObservation)) LastOriginalFullTaskObservation = null;
            LastResolvedRecoveryReceipt = receipt;
        }
        catch (Exception error) { custody.RetirementAttemptFailure ??= error; custody.RetainPostludeFailure(error); throw; }
    }

    private bool TryObserveNormalNoPrimary(FormRecoveryActions<FxFormRawInput>.OriginalWork custody, OriginalProviderAction context)
    {
        if (!custody.ActionTailReturnsJoined || !custody.ActionPostludeReturnsJoined || !custody.ActionUiReturnObserved ||
            context.PrimaryInvocationEntered || context.FirstFailure is not null || custody.FirstCaughtActionFailure is not null ||
            custody.FirstPostludeFailure is not null || custody.ActionFullFailure is not null || custody.ActionUiFailure is not null ||
            custody.ActionDomainFailure is not null || custody.ActionDefaultFailure is not null || context.Facts is not { } facts || context.Action is not { } action ||
            !context.Session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out var closure) || closure is null ||
            !context.Session.TryGetProvedOptionalNonEntry(facts, closure, 1, out _) ||
            !context.Session.TryGetProvedOptionalNonEntry(facts, closure, 2, out _)) return false;
        context.Session.ObserveActionReturn(action, custody.ActionUiReturnedValue); // Genuine normal UI return, not provider entry/return.
        return action.OriginalReturnObserved && ReferenceEquals(action.ActualReturnedValue, custody.ActionUiReturnedValue) &&
            action.FirstFailure is null && action.BookkeepingFailure is null && action.ArchiveFailure is null;
    }

}
