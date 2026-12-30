using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.Recovery;

public sealed partial class FormRecoveryActions<TInput> where TInput : class
{
    private object? _ownedHost;
    private Kanakkupilla.Application.Interfaces.IAppWorkLifetime? _ownedWorkLifetime;
    private FormRecoverySession<TInput>? _ownedSynchronizedSession;
    private FormRecoverySession<TInput>.OwnedInputStamp? _ownedSynchronizedStamp;
    private byte[]? _ownedSynchronizedRaw;
    private readonly List<OwnedDraftCommand> _ownedDraftCommands = [];
    private OwnedDraftCommand? _ownedRecordCommand;
    private bool _ownedReservationHeld;
    internal void EnrollOwnedHistory(object originalHost,
        Kanakkupilla.Application.Interfaces.IAppWorkLifetime originalWorkLifetime)
    {
        ArgumentNullException.ThrowIfNull(originalHost);
        ArgumentNullException.ThrowIfNull(originalWorkLifetime);
        if (_ownedHost is not null || _busy || _read is not null || _originalWork.Count != 0)
            throw new InvalidOperationException("Enroll the original adapter before command entry.");
        _ownedHost = originalHost; _ownedWorkLifetime = originalWorkLifetime;
    }
    internal OriginalWork? LastOwnedDraftOriginals { get; private set; }
    internal FormRecoveryClosedSnapshotReceipt? LastClosedOwnedInputReceipt { get; private set; }
    private void DetachOwnedDrafts()
    {
        // Old presentation aliases end here; pending original tails do not.
        if (_ownedRecordCommand is { } anchor) anchor.IsRecordAnchor = false;
        _ownedRecordCommand = null; _record = null; _read = null;
        _ownedSynchronizedRaw = null; _ownedSynchronizedSession = null; _ownedSynchronizedStamp = null;
        foreach (var command in _ownedDraftCommands.ToArray().Reverse())
            try { TryRetireOwnedDraft(command); }
            catch (Exception error) { RetainFailure(error, command.Originals); }
        PreserveDetachedOwner();
    }

    private FormRecoverySession<TInput> SynchronizeOwned(FormRecoverySession<TInput>? session, TInput raw)
    {
        var now = _encodeRaw(raw);
        if (session is null)
        {
            session = _accept(raw);
            if (!session.TryGetOwnedInputStamp(out var firstStamp))
                throw new InvalidOperationException("The original owned input is unavailable.");
            _ownedSynchronizedSession = session; _ownedSynchronizedStamp = firstStamp;
            _ownedSynchronizedRaw = now;
            return session;
        }
        if (!session.TryGetOwnedInputStamp(out var stamp))
            throw new InvalidOperationException("The original owned input is unavailable.");
        if (!ReferenceEquals(session, _ownedSynchronizedSession) ||
            !ReferenceEquals(stamp, _ownedSynchronizedStamp) ||
            _ownedSynchronizedRaw is null || !_ownedSynchronizedRaw.AsSpan().SequenceEqual(now))
        {
            if (!Available || !ReferenceEquals(session, _current()))
                throw new InvalidOperationException("This editor visit is no longer current.");
            session = _accept(raw);
            if (!session.TryGetOwnedInputStamp(out stamp))
                throw new InvalidOperationException("The original owned input is unavailable.");
            _ownedSynchronizedSession = session; _ownedSynchronizedStamp = stamp;
            _ownedSynchronizedRaw = now;
        }
        return session;
    }

    private async Task ReadOwnedAsync()
    {
        await RunOwnedDraftAsync<DocumentReadOutcome<FormRecoveryPayload<TInput>>>(session => session.TryReserveRead(out var frame) ? frame : null,
            (frame, completion) =>
            {
                _lastCompletion = completion.Disposition;
                if (completion.Disposition == FormRecoveryCompletion.CurrentObservation)
                {
                    _read = frame; _record = completion.ObservedRecord;
                    _status = _record?.State == VersionedDocumentState.Active
                        ? "A kept draft is available. Review it before saving: a prior action may already have been applied."
                        : "No active kept draft. Keeping stores this form only; it does not save a financial record or credentials.";
                }
                else Describe(completion.Disposition);
            });
    }

    private async Task KeepOwnedAsync()
    {
        if (_busy || _detached) return;
        if (!TryPrepareOwnedKeep(out var expectedAnchor, out var expectedRecord, out var existingIdentity)) return;
        await RunOwnedDraftAsync<DocumentChangeOutcome<FormRecoveryPayload<TInput>>>(session =>
            {
                if (!Available || !ReferenceEquals(expectedAnchor, _ownedRecordCommand) ||
                    !ReferenceEquals(expectedRecord, _record) || !ReferenceEquals(session, expectedAnchor.Session)) return null;
                var identity = existingIdentity ?? _newIdentity();
                if (!Available || !ReferenceEquals(expectedAnchor, _ownedRecordCommand) ||
                    !ReferenceEquals(expectedRecord, _record) || !ReferenceEquals(session, expectedAnchor.Session)) return null;
                return session.TryReserveKeep(identity, out var frame) ? frame : null;
            }, (_, completion) =>
            {
                _lastCompletion = completion.Disposition;
                if (completion.Disposition == FormRecoveryCompletion.CurrentCheckpoint)
                {
                    _record = completion.ObservedRecord; _read = null;
                    _status = "Draft kept. Later edits and financial actions are separate; credentials and PINs are not included.";
                }
                else Describe(completion.Disposition);
            });
    }

    private bool TryPrepareOwnedKeep(
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out OwnedDraftCommand? originalAnchor,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DocumentRecord<FormRecoveryPayload<TInput>>? originalRecord,
        out string? existingIdentity)
    {
        originalAnchor = _ownedRecordCommand; originalRecord = _record; existingIdentity = null;
        if (originalAnchor is null || originalRecord is null)
        { _status = "Check for a kept draft first."; Publish(); return false; }
        try { return ReadOwnedKeepInput(originalAnchor, originalRecord, out existingIdentity); }
        finally { TryRetireOwnedDraft(originalAnchor); } // Inner derived use/finally has returned.
    }

    private bool ReadOwnedKeepInput(OwnedDraftCommand anchor, DocumentRecord<FormRecoveryPayload<TInput>> record,
        out string? existingIdentity)
    {
        existingIdentity = null;
        var enteredReader = false;
        try
        {
            BeginOwnedDerivedUse(anchor); enteredReader = true;
            var payload = record.ImmutablePayload;
            var count = payload?.Submissions.Count ?? 0;
            var active = record.State == VersionedDocumentState.Active;
            var identity = active ? record.RecordIdentity : null;
            if (!Available || !ReferenceEquals(anchor, _ownedRecordCommand) || !ReferenceEquals(record, _record) ||
                !ReferenceEquals(anchor.Session, _current())) return false;
            if (count != 0)
            {
                _status = "The kept draft contains earlier action details, so it was not replaced. Your current edits are still available.";
                Publish(anchor); return false; // No Reserve, overwrite, H promotion or anchor retirement.
            }
            existingIdentity = identity;
            return true;
        }
        catch (Exception error)
        {
            RecordOwnedDerivedFailure(anchor, error);
            _status = "The draft operation was not confirmed. Your form and the original operation remain available for review.";
            Publish(anchor); return false;
        }
        finally { if (enteredReader) EndOwnedDerivedUse(anchor); }
    }

    private async Task DiscardOwnedAsync()
    {
        if (_busy || _detached) return;
        if (_record is null || _record.State == VersionedDocumentState.Absent)
        { _status = "There is no observed draft to discard. Check for a kept draft first."; Publish(); return; }
        await RunOwnedDraftAsync<DocumentChangeOutcome<FormRecoveryPayload<TInput>>>(session =>
            {
                if (_record is null || _record.State == VersionedDocumentState.Absent)
                { _status = "There is no observed draft to discard. Check for a kept draft first."; return null; }
                return session.TryReserveDiscard(out var frame) ? frame : null;
            }, (_, completion) =>
            {
                _lastCompletion = completion.Disposition;
                if (completion.Disposition == FormRecoveryCompletion.CurrentRetirement)
                {
                    _record = completion.ObservedRecord; _read = null;
                    _status = "Kept draft discarded. Your current form and saved records were not changed.";
                }
                else Describe(completion.Disposition);
            });
    }

    // One holder for the existing command's actual source operands. The common session
    // remains the sole admission/return/retirement owner; this adds no capacity or ACK engine.
    private sealed class OwnedDraftCommand
    {
        internal readonly OriginalWork Originals = new();
        internal readonly OriginalActionFullTaskObserver Observer = new();
        internal readonly TaskCompletionSource Selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Publication = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal FormRecoverySession<TInput>? Session;
        internal FormRecoverySession<TInput>.CustodyFrame? Frame;
        internal FormRecoverySession<TInput>.ReturnFacts? Facts;
        internal FormRecoverySession<TInput>.SnapshotBorrow? Borrow;
        internal object? ReturnedValue;
        internal Exception? SetupFailure, StoreFailure, UiFailure, EnvelopeFailure, ObserverFailure;
        internal bool ObserverAttempted, UiEntered, Joined, IsRecordAnchor, Retired;
        internal bool ReserveAttempted, NoReservationAdmitted, PureBeforeReserveFailure;
        internal int DerivedUses;
    }

    private static void BeginOwnedDerivedUse(OwnedDraftCommand command)
    {
        if (command.Borrow is null || command.Retired)
            throw new InvalidOperationException("The original draft reader is not active.");
        command.DerivedUses = checked(command.DerivedUses + 1);
    }

    private static void EndOwnedDerivedUse(OwnedDraftCommand command)
    {
        if (command.DerivedUses <= 0) throw new InvalidOperationException("The original reader interval is not active.");
        command.DerivedUses--;
    }

    private void RecordOwnedDerivedFailure(OwnedDraftCommand command, Exception originalError)
    {
        command.Originals.FirstFailure ??= originalError;
        FirstFailure ??= originalError;
        if (command.Borrow is { } borrow && command.Session is { } session)
        {
            try { session.RecordSnapshotBorrowFailure(borrow, command, originalError); }
            catch (Exception later) { RetainFailure(later, command.Originals); }
        }
        RetainFailure(originalError, command.Originals);
    }

    private Task RunOwnedDraftAsync<TResult>(
        Func<FormRecoverySession<TInput>, FormRecoverySession<TInput>.Reservation<TResult>?> reserve,
        Action<FormRecoverySession<TInput>.Reservation<TResult>, FormRecoverySession<TInput>.Completion<TResult>> apply)
        where TResult : class
    {
        if (_busy || _detached || _ownedReservationHeld || !Available) return Task.CompletedTask;
        var command = new OwnedDraftCommand();
        _originalWork.Add(command.Originals);
        command.Originals.ReservationObserver = command.Observer;
        _ownedDraftCommands.Add(command); // Retain the prefix before any external admission/reservation.
        LastOwnedDraftOriginals = command.Originals;
        lock (DetachedGate) DetachedOriginals.Add(this);
        _busy = true;
        Task Postlude(CancellationToken stopping)
        {
            command.Originals.ActionPostludeEntered = true;
            return command.Originals.ActionPostludeBodyTask = JoinOwnedDraftAsync(command);
        }
        try
        {
            // Capture/charge the real reservation before any AppWork refusal can leave
            // a store prefix without common custody. Start is still strictly below all
            // independent helper/observer admissions and the complete fixed return roster.
            var session = Synchronize(); command.Session = session;
            command.ReserveAttempted = true; // A throwing common Reserve may already own a charged partial.
            var frame = reserve(session); command.Frame = frame;
            if (frame is null)
            {
                command.NoReservationAdmitted = true; // Exact received Try-reservation refusal, not a counter inference.
                _ownedDraftCommands.Remove(command); _originalWork.Remove(command.Originals);
                if (ReferenceEquals(LastOwnedDraftOriginals, command.Originals)) LastOwnedDraftOriginals = null;
                command.Session = null; _busy = false;
                _status = "Some earlier changes are unresolved. Your draft is still available; no new action was started.";
                Publish(); PreserveDetachedOwner();
                return Task.CompletedTask; // No frame, Start, helper, observer or original Task entered.
            }
            command.Originals.ActionPostludeTask = _ownedWorkLifetime!.RunAsync(Postlude);
            if (!command.Originals.ActionPostludeEntered) return RetainOwnedDraftCaller(command);
            command.ObserverAttempted = true;
            command.Observer.Start(_ownedWorkLifetime);
            if (!command.Observer.HasObserverAdmission) return RetainOwnedDraftCaller(command);
            command.Originals.ReservationOwner = command;
            LastOriginalReservation = frame;
            var facts = command.Facts = session.PrepareReturnFacts(frame, 2);
            session.RegisterOptionalReturn(facts, 0, command, FormRecoveryReturnKind.ActualTask);
            session.RegisterOptionalReturn(facts, 1, frame.OriginalOperation ?? (object)frame, FormRecoveryReturnKind.ActualTask);
            if (!session.TryBorrowCapturedSnapshot(frame, _ownedHost!, command, out var borrow))
                throw new InvalidOperationException("The original draft reader could not be enrolled.");
            command.Borrow = borrow;
            session.BeginOriginalProducer(facts);
            Task Produce(CancellationToken stopping)
            {
                session.BeginRequiredReturn(facts, 0); command.UiEntered = true;
                var body = RunOwnedDraftBodyAsync(command, frame, apply);
                command.Originals.ReservationUiBodyTask = body;
                session.RetainRequiredTask(facts, 0, body);
                return body;
            }
            command.Observer.BindOwner(error => RetainFailure(error, command.Originals));
            command.Originals.ReservationUiFullTask = _ownedWorkLifetime.RunAsync(Produce);
            command.Observer.SelectTask(command.Originals.ReservationUiFullTask);
            command.Publication.TrySetResult();
        }
        catch (Exception error)
        {
            command.SetupFailure ??= error;
            command.PureBeforeReserveFailure = !command.ReserveAttempted;
            if (command.ReserveAttempted && !command.NoReservationAdmitted)
            {
                _ownedReservationHeld = true;
                command.Originals.ReservationOwner = command;
                if (error is FormRecoverySession<TInput>.ReservationFailureException reservation)
                {
                    if (command.Frame is null)
                    {
                        command.Frame = reservation.OriginalFrame as FormRecoverySession<TInput>.CustodyFrame;
                        LastOriginalReservation = reservation.OriginalFrame; // Exact returned partial before reporting.
                    }
                    else LastOriginalReservation = command.Frame; // A later callback cannot replace the original receiver.
                }
            }
            try { RetainFailure(error, command.Originals); }
            finally { command.Observer.SelectNoTask(error); }
        }
        finally
        {
            command.Selection.TrySetResult(); command.Publication.TrySetResult();
        }
        return RetainOwnedDraftCaller(command);
    }

    private async Task RunOwnedDraftBodyAsync<TResult>(OwnedDraftCommand command,
        FormRecoverySession<TInput>.Reservation<TResult> frame,
        Action<FormRecoverySession<TInput>.Reservation<TResult>, FormRecoverySession<TInput>.Completion<TResult>> apply)
        where TResult : class
    {
        var session = command.Session!;
        var enteredReader = false;
        try
        {
            BeginOwnedDerivedUse(command); enteredReader = true;
            await command.Publication.Task;
            Publish(command);
            if (!Available || !ReferenceEquals(session, _current())) return;
            var operation = frame.OriginalOperation;
            if (operation is null) return; // Captured refusal remains held; no fabricated full Task.
            session.BeginRequiredReturn(command.Facts!, 1);
            command.Originals.StartEntered = true;
            Task<TResult> original;
            try { original = operation.StartAsync(); }
            catch (Exception error)
            {
                command.StoreFailure = error; RetainFailure(error, command.Originals);
                try { session.RecordReservationFailure(frame, operation, error); }
                catch (Exception later) { RetainFailure(later, command.Originals); }
                throw;
            }
            command.Originals.Task = original; LastOriginalTask = original;
            session.RetainStartTask(frame, original);
            session.RetainRequiredTask(command.Facts!, 1, original);
            try { command.ReturnedValue = await original; }
            catch (Exception error)
            {
                command.StoreFailure = error; RetainFailure(error, command.Originals);
                try { session.RecordReservationFailure(frame, operation, error); }
                catch (Exception later) { RetainFailure(later, command.Originals); }
                throw;
            }
            if (!Available || !ReferenceEquals(session, _current())) return;
            Synchronize();
            if (!Available || !ReferenceEquals(session, _current())) return;
            var completion = session.InspectOwned(frame, command.Borrow!);
            if (completion.Disposition is FormRecoveryCompletion.CurrentObservation or
                FormRecoveryCompletion.CurrentCheckpoint or FormRecoveryCompletion.CurrentRetirement)
            {
                if (_ownedRecordCommand is { } previous) previous.IsRecordAnchor = false;
                command.IsRecordAnchor = true; _ownedRecordCommand = command;
            }
            apply(frame, completion);
        }
        catch (Exception error)
        {
            command.UiFailure ??= error; _ownedReservationHeld = true;
            RecordOwnedDerivedFailure(command, error);
            _status = "The draft operation was not confirmed. Your form and the original operation remain available for review.";
        }
        finally
        {
            try
            {
                _busy = false;
                // All completion/payload aliases remain borrowed through the last notifying return.
                Publish(command); PreserveDetachedOwner();
            }
            finally { if (enteredReader) EndOwnedDerivedUse(command); }
        }
    }

    private async Task JoinOwnedDraftAsync(OwnedDraftCommand command)
    {
        try
        {
            await command.Selection.Task;
            var originals = command.Originals;
            if (originals.ReservationUiFullTask is { } full)
            {
                try { await full; }
                catch (Exception error) { command.EnvelopeFailure = error; RetainFailure(error, originals); }
            }
            if (command.ObserverAttempted)
            {
                try
                {
                    if (!command.Observer.HasObserverAdmission) await command.Observer.RejectAdmissionAsync();
                    else await command.Observer.JoinOutsideAppWorkAsync(null);
                }
                catch (Exception error)
                {
                    command.ObserverFailure = error; command.Observer.SelectNoTask(error);
                    RetainFailure(error, originals);
                }
            }
            if (originals.ReservationUiBodyTask is { } ui)
                try { await ui; } catch (Exception error) { command.UiFailure ??= error; RetainFailure(error, originals); }
            if (originals.Task is { } store)
                try { await store; } catch (Exception error) { command.StoreFailure ??= error; RetainFailure(error, originals); }
            command.Joined = true;
            originals.ReservationOriginalReturnsJoined = true;
            if (command.Facts is { } facts && originals.Task is { } actual && command.Session is { } session)
            {
                var observed = session.ObserveFullReturn(facts, actual, command.StoreFailure);
                if (originals.ReservationUiBodyTask is not null)
                    observed &= session.ObserveRequiredReturn(facts, 0, null, command.UiFailure);
                if (originals.StartEntered)
                    observed &= session.ObserveRequiredReturn(facts, 1, command.ReturnedValue, command.StoreFailure);
                if (observed) session.TrySealOptionalAdmissionAfterFullReturn(facts, _ownedHost!, out _);
            }
            // Latest obsolete conditional observations release their predecessors first.
            foreach (var prior in _ownedDraftCommands.ToArray().Reverse()) TryRetireOwnedDraft(prior);
            var first = command.SetupFailure ?? command.EnvelopeFailure ?? command.ObserverFailure;
            if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
        catch (Exception error) { command.Originals.RetainPostludeFailure(error); throw; }
        finally
        {
            if (!command.UiEntered) { _busy = false; Publish(); }
            PreserveDetachedOwner();
        }
    }

    private Task RetainOwnedDraftCaller(OwnedDraftCommand command)
    {
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task ConsumeAsync()
        {
            await published.Task;
            try
            {
                if (command.Originals.ActionPostludeTask is not { } postlude)
                    throw command.SetupFailure ?? new InvalidOperationException("No original draft postlude Task returned.");
                await postlude;
                command.Originals.PostludeEnvelopeObserved = true;
                ReleaseSettledOwnedDraftEdge(command);
                PreserveDetachedOwner();
            }
            catch (Exception error) { command.Originals.RetainPostludeFailure(error); throw; }
            finally
            {
                if (command.PureBeforeReserveFailure || command.NoReservationAdmitted)
                    ReleasePureDraftPrefix(command);
                if (!command.Originals.ActionPostludeEntered)
                { _busy = false; Publish(); PreserveDetachedOwner(); }
            }
        }
        var caller = ConsumeAsync(); command.Originals.ActionCallerTask = caller;
        published.SetResult(); return caller;
    }

    private void ReleasePureDraftPrefix(OwnedDraftCommand command)
    {
        // This phase split is source-bound: Synchronize/Create/EncodeRaw are managed,
        // memory-only and did not enter Reserve, a producer, helper or observer. A
        // reserve-attempt unknown is never released merely for lacking a returned frame.
        if ((!command.PureBeforeReserveFailure && !command.NoReservationAdmitted) ||
            command.Frame is not null || command.Facts is not null || command.Borrow is not null ||
            command.ObserverAttempted || command.Originals.ActionPostludeTask is not null) return;
        command.Session = null; command.Originals.ReservationOwner = null;
        command.Originals.ReservationObserver = null; command.Originals.ActionCallerTask = null;
        if (ReferenceEquals(LastOwnedDraftOriginals, command.Originals)) LastOwnedDraftOriginals = null;
        _ownedDraftCommands.Remove(command); _originalWork.Remove(command.Originals);
        // Exact raw error remains in existing FirstFailure/_retained and the real caller Task.
        PreserveDetachedOwner();
    }

    private void TryRetireOwnedDraft(OwnedDraftCommand command)
    {
        if (!command.Joined || command.DerivedUses != 0 || command.Retired || command.IsRecordAnchor || command.Session is not { } session ||
            command.Frame is not { } frame || command.Facts is not { } facts || command.ReturnedValue is null ||
            command.SetupFailure is not null || command.StoreFailure is not null || command.UiFailure is not null ||
            command.EnvelopeFailure is not null || command.ObserverFailure is not null ||
            command.Originals.FirstFailure is not null || command.Originals.FirstPostludeFailure is not null) return;
        try
        {
            if (command.Borrow is { } borrow)
            {
                if (!session.TryReturnSnapshotBorrow(borrow, _ownedHost!, command)) return;
                command.Borrow = null;
            }
            // Never relinquish the live Resume/conditional-operation anchor to make capacity.
            if (!session.ReleaseObservationDependency(frame, _ownedHost!) ||
                !session.TryPrepareResolvedRetirement(facts, _ownedHost!, FormRecoveryResolution.KnownReturn,
                    command.ReturnedValue, command, null, Array.Empty<FormRecoveryFailure>(), out var prepared) ||
                prepared is null || !session.ConfirmOriginalBorrowRelease(prepared, _ownedHost!) ||
                !session.TryCommitRetirement(prepared, out var receipt) || receipt is null) return;
            command.Retired = true; command.Originals.ReservationRetirementReceipt = receipt;
            if (_detached && session.TryGetOwnedInputStamp(out var stamp) &&
                session.TryRelinquishClosedInput(_ownedHost!, stamp, out var closed))
                LastClosedOwnedInputReceipt = closed;
            command.Originals.ReservationOwner = null;
            command.Session = null; command.Frame = null; command.Facts = null; command.ReturnedValue = null;
            if (ReferenceEquals(_lastOriginalTask, command.Originals.Task)) LastOriginalTask = null;
            command.Originals.Task = null; command.Originals.ReservationUiBodyTask = null;
            command.Originals.ReservationUiFullTask = null;
            if (ReferenceEquals(_lastOriginalReservation, frame)) LastOriginalReservation = null;
            if (ReferenceEquals(LastOwnedDraftOriginals, command.Originals)) LastOwnedDraftOriginals = null;
            _ownedDraftCommands.Remove(command);
            ReleaseSettledOwnedDraftEdge(command);
        }
        catch (Exception failure)
        {
            command.Originals.RetirementAttemptFailure ??= failure;
            RetainFailure(failure, command.Originals); // Exact late retirement failure, not a store/domain outcome.
            throw;
        }
    }

    private void ReleaseSettledOwnedDraftEdge(OwnedDraftCommand command)
    {
        if (!command.Retired || !command.Originals.PostludeEnvelopeObserved ||
            command.Originals.FirstFailure is not null || command.Originals.RetirementAttemptFailure is not null ||
            command.Originals.FirstPostludeFailure is not null) return;
        command.Originals.ActionPostludeTask = null; command.Originals.ActionPostludeBodyTask = null;
        command.Originals.ActionCallerTask = null; command.Originals.ReservationObserver = null;
        _originalWork.Remove(command.Originals);
        PreserveDetachedOwner();
    }

}
