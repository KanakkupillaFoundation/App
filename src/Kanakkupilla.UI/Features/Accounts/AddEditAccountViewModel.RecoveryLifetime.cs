using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class AddEditAccountViewModel
{
    private readonly FormRecoveryRetentionScope? _recoveryRetentionScope;
    private object? _recoveryHistoryUseIdentity;
    private long _enteredSubmissionOrdinal = -1, _knownReturnOrdinal = -1, _unknownSubmissionOrdinal = -1;
    internal bool UsesOwnedRecovery => _recoveryRetentionScope is not null;
    internal FormRecoveryRetentionScope? OriginalRecoveryRetentionScope => _recoveryRetentionScope;
    internal FormRecoveryRetirementReceipt? LastResolvedRecoveryReceipt { get; private set; }
    internal FormRecoveryClosedSnapshotReceipt? LastClosedRecoveryInputReceipt { get; private set; }
    internal bool HasEnteredSubmission => _isActive && _enteredSubmissionOrdinal == _visitOrdinal;
    internal bool HasKnownSubmissionReturn => _isActive && _knownReturnOrdinal == _visitOrdinal;
    private string OriginalSubmissionOutcomeText => !HasEnteredSubmission ? string.Empty :
        HasKnownSubmissionReturn ? "Account saved locally. Do not submit this save again." :
        _unknownSubmissionOrdinal == _visitOrdinal ? "The save result is not confirmed. Review local records before taking further action." :
        "The original save is still in progress. Do not submit it again.";

    private void BeginOriginalDomain(OriginalAccountMutation context)
    {
        if (context.ReturnFacts is { } facts) context.Session.BeginRequiredReturn(facts, 1);
        context.DomainInvocationEntered = true;
        _enteredSubmissionOrdinal = context.VisitOrdinal; // Immediately before genuine invocation; no callbacks below this mark.
    }
    private static void RetainOriginalDomain(OriginalAccountMutation context, Task actual)
    {
        context.DomainTask = actual;
        if (context.Custody is { } custody) custody.ActionDomainTask = actual;
        if (context.ReturnFacts is { } facts) context.Session.RetainRequiredTask(facts, 1, actual);
    }
    private void MarkOriginalUnknown(OriginalAccountMutation context)
    {
        if (context.DomainInvocationEntered && !context.OriginalReturnObserved && context.VisitOrdinal == _visitOrdinal)
            _unknownSubmissionOrdinal = context.VisitOrdinal;
    }
    private void TryRelinquishOwnedClosedInput(FormRecoverySession<AccountFormRawInput> session)
    {
        if (session.TryGetOwnedInputStamp(out var stamp) && session.TryRelinquishClosedInput(this, stamp, out var receipt))
            LastClosedRecoveryInputReceipt = receipt;
    }
    private T? LegacyRecoveryDiagnostic<T>(T? value) where T : class
        => UsesOwnedRecovery ? throw new InvalidOperationException("An issued original action read is required.") : value;

    internal bool TryCaptureRawRecoveryBorrow(object borrower,
        [NotNullWhen(true)] out FormRecoverySession<AccountFormRawInput>? originalSession,
        [NotNullWhen(true)] out FormRecoverySession<AccountFormRawInput>.SnapshotBorrow? borrow)
    {
        originalSession = null; borrow = null;
        if (!UsesOwnedRecovery || !_isActive) return false;
        var session = AcceptRawRecoveryInput(CaptureRawRecoveryInput());
        if (!session.TryBorrowCurrentSnapshot(this, borrower, out borrow)) return false;
        originalSession = session; return true;
    }
    internal sealed record OriginalAccountRead(FormRecoverySession<AccountFormRawInput> OriginalSession,
        FormRecoverySession<AccountFormRawInput>.SnapshotBorrow Borrow, FormRecoveryActions<AccountFormRawInput>.OriginalWork Custody);
    internal bool TryBorrowLastOriginalAction(object borrower, [NotNullWhen(true)] out OriginalAccountRead? read)
    {
        read = null; var context = CurrentMutation;
        if (!UsesOwnedRecovery || context?.Action is not { } action || context.Custody is not { } custody ||
            !context.Session.TryBorrowCapturedSnapshot(action, this, borrower, out var borrow)) return false;
        read = new(context.Session, borrow, custody); return true;
    }
    internal bool ReturnOriginalActionRead(OriginalAccountRead read, object borrower)
    {
        if (!read.OriginalSession.TryReturnSnapshotBorrow(read.Borrow, this, borrower)) return false;
        TryRetireResolvedAccount(read.Custody); return true;
    }

    private Task RunOwnedSaveCommand()
    {
        var visit = _visit.Capture(); var ordinal = _visitOrdinal;
        if (_work.IsClosing || !_isActive || !_visit.IsCurrent(visit) || IsSaving || HasEnteredSubmission || _saveIntake is not null)
            return Task.CompletedTask;
        var intake = new object(); _saveIntake = intake;
        var raw = CaptureRawRecoveryInput();
        FormRecoverySession<AccountFormRawInput>? session;
        try
        {
            if (!TryAcceptRawRecoveryInput(visit, ordinal, raw, out session))
            { if (ReferenceEquals(_saveIntake, intake)) _saveIntake = null; return Task.CompletedTask; }
        }
        catch { if (ReferenceEquals(_saveIntake, intake)) _saveIntake = null; throw; }
        var observation = new OriginalActionFullTaskObserver();
        var custody = FormRecoveryActions<AccountFormRawInput>.RetainOriginalActionWork(session, raw, observation);
        LastOriginalAccountCustody = custody; LastOriginalFullTaskObservation = observation;
        var selected = new TaskCompletionSource<FormRecoveryActions<AccountFormRawInput>.OriginalActionSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publication = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        OriginalAccountMutation? context = null; Task? envelope = null;
        var observerAttempted = false; var constructionAttempted = false; var uiEntered = false;
        bool Current() => ordinal == _visitOrdinal && _isActive && _visit.IsCurrent(visit) &&
            !_work.IsClosing && ReferenceEquals(_saveIntake, intake) && !HasEnteredSubmission;
        Task Postlude(CancellationToken stopping)
        {
            custody.ActionPostludeEntered = true;
            return custody.ActionPostludeBodyTask = RunOwnedAccountPostludeAsync(custody, selected.Task, observation);
        }
        try
        {
            if (!session.TryAdmitSubmission(out var admission))
            {
                custody.ReleaseNeverAdmittedPrefix();
                if (ReferenceEquals(LastOriginalAccountCustody, custody)) LastOriginalAccountCustody = null;
                if (ReferenceEquals(LastOriginalFullTaskObservation, observation)) LastOriginalFullTaskObservation = null;
                if (Current()) StatusText = "Some earlier changes are unresolved. Your draft is still available; no new action was started.";
                return Task.CompletedTask;
            }
            custody.ActionCaptureAdmission = admission;
            custody.ActionPostludeTask = _work.RunAsync(Postlude);
            if (!custody.ActionPostludeEntered)
            {
                custody.UnusedAdmissionAwaitingSettlement = true; if (observerAttempted)
                    observation.SelectNoOriginalProducer(); return Caller();
            }
            if (!Current())
            {
                custody.UnusedAdmissionAwaitingSettlement = true; if (observerAttempted)
                    observation.SelectNoOriginalProducer(); return Caller();
            }
            observerAttempted = true; observation.Start(_work);
            if (!observation.HasObserverAdmission)
            {
                custody.UnusedAdmissionAwaitingSettlement = true; if (observerAttempted)
                    observation.SelectNoOriginalProducer(); return Caller();
            }
            if (!Current())
            {
                custody.UnusedAdmissionAwaitingSettlement = true;
                observation.SelectNoOriginalProducer();
                return Caller();
            }
            var culture = CultureInfo.ReadOnly((CultureInfo)CultureInfo.CurrentCulture.Clone());
            SubmittedAccountRequest? parsed = null;
            var validation = string.Empty;
            if (string.IsNullOrWhiteSpace(raw.Name)) validation = "Enter an account name.";
            else if (!decimal.TryParse(raw.InitialBalanceText, NumberStyles.Number, culture, out var balance) &&
                !decimal.TryParse(raw.InitialBalanceText, NumberStyles.Number, CultureInfo.InvariantCulture, out balance))
                validation = "Enter a valid opening balance.";
            else parsed = new(raw.EditingId, raw.Name!, raw.AccountType, balance, raw.Currency);
            if (!Current())
            {
                custody.UnusedAdmissionAwaitingSettlement = true; if (observerAttempted)
                    observation.SelectNoOriginalProducer(); return Caller();
            }
            StatusText = validation;
            if (!Current() || !string.IsNullOrEmpty(validation))
            {
                custody.UnusedAdmissionAwaitingSettlement = true; if (observerAttempted)
                    observation.SelectNoOriginalProducer(); return Caller();
            }
            session.BeginReceiverConstruction(admission!); constructionAttempted = true;
            context = new(session, raw, _accountService, visit, ordinal, culture)
            { ParsedInput = parsed, Custody = custody, FullTaskObservation = observation };
            custody.AttachActionReceiver(context); _originalMutations.Add(context);
            context.Action = session.CaptureSubmission(admission!, context); custody.AttachActionFrame(context.Action);
            var facts = context.ReturnFacts = custody.ActionReturnFacts = session.PrepareReturnFacts(context.Action, 2);
            session.RegisterOptionalReturn(facts, 0, context, FormRecoveryReturnKind.ActualTask);
            session.RegisterOptionalReturn(facts, 1, context.OriginalService, FormRecoveryReturnKind.ActualTask);
            observation.BindOwner(error => context.Keep(error, propagateReportFailure: true));
            session.BeginOriginalProducer(facts);
            async Task<OriginalUiActionDecision> Body()
            {
                try { return await RunOriginalSaveAsync(context, publication.Task); }
                finally
                {
                    if (ReferenceEquals(_saveIntake, intake))
                    {
                        _saveIntake = null;
                        if (_isActive && ordinal == _visitOrdinal && _visit.IsCurrent(visit))
                        {
                            try { SaveCommand.NotifyCanExecuteChanged(); }
                            catch (Exception cleanup)
                            { context.Keep(cleanup); context.MustThrow = true; context.ThrowFailures(); }
                        }
                    }
                }
            }
            Task Produce(CancellationToken stopping)
            {
                session.BeginRequiredReturn(facts, 0); uiEntered = true;
                var body = Body(); context.OriginalUiBodyTask = body;
                custody.AttachActionBodyTask(body); session.RetainRequiredTask(facts, 0, body); return body;
            }
            envelope = _work.RunAsync(Produce); context.OriginalTask = envelope;
            observation.SelectTask(envelope); custody.AttachActionFullTask(envelope);
            session.RetainActionTask(context.Action, envelope);
            publication.TrySetResult(null);
        }
        catch (Exception error)
        {
            custody.RetainCaughtActionFailure(error);
            try
            {
                if (context is not null) { context.Keep(error); context.MustThrow = true; }
                else if (constructionAttempted && custody.ActionCaptureAdmission is { } admission)
                    session.RecordConstructionFailure(admission, custody, error);
                else custody.UnusedAdmissionAwaitingSettlement = true;
            }
            catch (Exception later) { custody.RetainPostludeFailure(later); }
            if (envelope is null && observerAttempted) observation.SelectNoTask(error);
            publication.TrySetResult(error);
            selected.TrySetResult(new(context, envelope, error, observerAttempted));
        }
        finally
        {
            selected.TrySetResult(new(context, envelope, null, observerAttempted));
            publication.TrySetResult(null);
            if (!uiEntered && ReferenceEquals(_saveIntake, intake)) _saveIntake = null;
        }
        return Caller();

        Task Caller() => FormRecoveryActions<AccountFormRawInput>.RetainOriginalPostludeCaller(custody, (prior, originalSession) =>
        {
            TryRelinquishOwnedClosedInput(originalSession);
            if (ReferenceEquals(LastOriginalAccountCustody, custody)) LastOriginalAccountCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, prior)) LastOriginalFullTaskObservation = null;
        }, () => TryRetireResolvedAccount(custody));
    }

    private async Task RunOwnedAccountPostludeAsync(FormRecoveryActions<AccountFormRawInput>.OriginalWork custody,
        Task<FormRecoveryActions<AccountFormRawInput>.OriginalActionSelection> selected, OriginalActionFullTaskObserver observation)
    {
        try
        {
            var joined = await FormRecoveryActions<AccountFormRawInput>.JoinOriginalActionReturnsAsync(custody, selected, observation);
            if (joined.Recorded && joined.ObserverFailure is null && custody.ActionReceiver is OriginalAccountMutation context &&
                context.ReturnFacts is { } facts && context.Session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out _))
                TryRetireResolvedAccount(custody);
            joined.ThrowOriginalTailFailure();
        }
        catch (Exception error) { custody.RetainPostludeFailure(error); throw; }
    }
    private void TryRetireResolvedAccount(FormRecoveryActions<AccountFormRawInput>.OriginalWork custody)
    {
        if (!custody.OriginalAndObserverReturnsJoined || custody.FirstPostludeFailure is not null ||
            custody.RetirementAttemptFailure is not null || custody.ActionRetirementReceipt is not null ||
            custody.ActionReceiver is not OriginalAccountMutation context || !(context.OriginalReturnObserved || TryObserveNoDomainDecision(custody, context)) || context.FirstFailure is not null ||
            context.ReturnFacts is not { } facts || custody.FirstCaughtActionFailure is not null ||
            custody.ActionFullFailure is not null || custody.ActionUiFailure is not null || custody.ActionDomainFailure is not null) return;
        try
        {
            if (!context.Session.TryPrepareResolvedRetirement(facts, this, FormRecoveryResolution.KnownReturn,
                context.OriginalReturnObserved ? context.ActualReturnedValue ?? (object)context : custody.ActionUiReturnedValue!, context, null, Array.Empty<FormRecoveryFailure>(), out var prepared) ||
                prepared is null || !context.Session.ConfirmOriginalBorrowRelease(prepared, this) ||
                !context.Session.TryCommitRetirement(prepared, out var receipt) || receipt is null) return;
            if (!context.DomainInvocationEntered) TryRelinquishOwnedClosedInput(context.Session);
            var originalObserver = context.FullTaskObservation;
            custody.ReleaseResolvedActionGraph(receipt); custody.ReleaseCleanPostludeEdge(); _originalMutations.Remove(context);
            if (ReferenceEquals(LastOriginalAccountCustody, custody)) LastOriginalAccountCustody = null;
            if (ReferenceEquals(LastOriginalFullTaskObservation, originalObserver)) LastOriginalFullTaskObservation = null;
            if (context.VisitOrdinal == _visitOrdinal) LastResolvedRecoveryReceipt = receipt;
        }
        catch (Exception error) { custody.RetirementAttemptFailure ??= error; custody.RetainPostludeFailure(error); throw; }
    }
    private bool TryObserveNoDomainDecision(FormRecoveryActions<AccountFormRawInput>.OriginalWork custody, OriginalAccountMutation context)
    {
        if (!custody.ActionPostludeReturnsJoined || context.DomainInvocationEntered || context.FirstFailure is not null ||
            custody.FirstCaughtActionFailure is not null || custody.FirstPostludeFailure is not null ||
            custody.ActionFullFailure is not null || custody.ActionUiFailure is not null || custody.ActionDomainFailure is not null ||
            custody.ActionUiReturnedValue is not OriginalUiActionDecision { Kind: OriginalUiActionDecisionKind.NormalBeforeDomain } decision ||
            context.ReturnFacts is not { } facts || context.Action is not { } action ||
            !context.Session.TrySealOptionalAdmissionAfterFullReturn(facts, this, out var closure) || closure is null ||
            !context.Session.TryGetProvedOptionalNonEntry(facts, closure, 1, out _)) return false;
        context.Session.ObserveActionReturn(action, decision); // Actual local UI return, never a financial return.
        return action.OriginalReturnObserved && ReferenceEquals(action.ActualReturnedValue, decision) &&
            action.FirstFailure is null && action.BookkeepingFailure is null && action.ArchiveFailure is null;
    }

}
