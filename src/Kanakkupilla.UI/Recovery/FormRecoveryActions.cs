using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Recovery;

namespace Kanakkupilla.UI.Recovery;

/// <summary>Presentation only; the panel cannot admit, settle or replay storage/domain work.</summary>
public interface IFormRecoveryPresentation
{
    IAsyncRelayCommand ReadCommand { get; }
    IAsyncRelayCommand KeepCommand { get; }
    IAsyncRelayCommand DiscardCommand { get; }
    IRelayCommand ResumeCommand { get; }
    bool IsBusy { get; }
    bool CanResume { get; }
    string Status { get; }
    FormRecoveryBannerProjection BannerProjection { get; }
}

/// <summary>Buttons for the existing original session; no queue, retry, timer or domain action.</summary>
public sealed partial class FormRecoveryActions<TInput> : ObservableObject, IFormRecoveryPresentation where TInput : class
{
    private static readonly object DetachedGate = new();
    private static readonly HashSet<object> DetachedOriginals = new(ReferenceEqualityComparer.Instance);
    private readonly Func<TInput> _capture;
    private readonly Func<TInput, FormRecoverySession<TInput>> _accept;
    private readonly Func<FormRecoverySession<TInput>?> _current;
    private readonly Func<bool> _available;
    private readonly Func<TInput, bool> _canProject;
    private readonly Action<TInput> _project;
    private readonly Func<TInput, byte[]> _encodeRaw;
    private readonly Func<string> _newIdentity;
    private readonly List<object> _retained = [];
    private readonly List<OriginalWork> _originalWork = [];
    private FormRecoverySession<TInput>.Reservation<DocumentReadOutcome<FormRecoveryPayload<TInput>>>? _read;
    private DocumentRecord<FormRecoveryPayload<TInput>>? _record;
    private bool _busy, _detached;
    private FormRecoveryCompletion _lastCompletion = FormRecoveryCompletion.CurrentObservation;
    private string _status = "Check for a kept draft before keeping, resuming or discarding. Kept drafts are separate from saved records.";

    public FormRecoveryActions(Func<TInput> capture,
        Func<TInput, FormRecoverySession<TInput>> accept,
        Func<FormRecoverySession<TInput>?> current, Func<bool> available,
        Func<TInput, bool> canProject, Action<TInput> project, Func<TInput, byte[]> encodeRaw,
        Func<string> newIdentity)
    {
        _capture = capture; _accept = accept; _current = current; _available = available;
        _canProject = canProject; _project = project; _encodeRaw = encodeRaw;
        _newIdentity = newIdentity;
        ReadCommand = new AsyncRelayCommand(ReadAsync);
        KeepCommand = new AsyncRelayCommand(KeepAsync);
        DiscardCommand = new AsyncRelayCommand(DiscardAsync);
        ResumeCommand = new RelayCommand(Resume);
    }

    public IAsyncRelayCommand ReadCommand { get; }
    public IAsyncRelayCommand KeepCommand { get; }
    public IAsyncRelayCommand DiscardCommand { get; }
    public IRelayCommand ResumeCommand { get; }
    public bool IsBusy => _busy;
    public string Status => _status;
    public bool CanResume => !_busy && !_detached && _read is not null && _record?.State == VersionedDocumentState.Active;
    public FormRecoveryBannerProjection BannerProjection => FormRecoveryPresentationMapper.Project(
        hasSavedBaseline: _record?.State == VersionedDocumentState.Active,
        completion: _lastCompletion,
        hasUnresolvedUnknown: FirstFailure is not null || _lastCompletion is FormRecoveryCompletion.HeldUnknown or FormRecoveryCompletion.HeldFailure,
        isWorking: _busy,
        keepEditingSelected: CanResume);
    private object? _lastOriginalReservation;
    private Task? _lastOriginalTask;
    public object? LastOriginalReservation
    {
        get => _ownedHost is null ? _lastOriginalReservation :
            throw new InvalidOperationException("Owned reservation diagnostics require an original reader.");
        private set => _lastOriginalReservation = value;
    }
    public Task? LastOriginalTask
    {
        get => _ownedHost is null ? _lastOriginalTask :
            throw new InvalidOperationException("Owned task diagnostics require an original reader.");
        private set => _lastOriginalTask = value;
    }
    public Exception? FirstFailure { get; private set; }
    // Read-only correspondence with the actual retaining root; no release or reset.
    internal bool HasDetachedOriginalCustody
    { get { lock (DetachedGate) return DetachedOriginals.Contains(this); } }

    // The same existing root owns received original action references without a presentation adapter.
    internal static OriginalWork RetainOriginalActionWork(FormRecoverySession<TInput> session,
        TInput raw, OriginalActionFullTaskObserver observer, Task? fullTask = null, Task? bodyTask = null)
    {
        var work = new OriginalWork(session, raw, observer, fullTask, bodyTask);
        lock (DetachedGate) DetachedOriginals.Add(work);
        return work;
    }
    internal static OriginalWork RetainAccountOriginalWork(FormRecoverySession<TInput> session,
        TInput raw, Task fullTask, Task uiBodyTask, OriginalActionFullTaskObserver observer)
        => RetainOriginalActionWork(session, raw, observer, fullTask, uiBodyTask);
    public FormRecoveryPayload<TInput>? ObservedPayload => _ownedHost is null ? _record?.ImmutablePayload :
        throw new InvalidOperationException("Owned observations remain under their issued original reader.");
    internal void RecordPresentationFailure(Exception error) => RetainFailure(error);

    /// <summary>Ends presentation only. Entered original tasks and failures remain retained.</summary>
    public void Detach()
    {
        _detached = true;
        PreserveDetachedOwner();
        _current()?.CloseInput();
        if (_ownedHost is not null) DetachOwnedDrafts();
    }

    private bool Available => !_detached && _available();

    private FormRecoverySession<TInput> Synchronize()
    {
        if (!Available) throw new InvalidOperationException("This editor visit is no longer current.");
        var raw = _capture();
        if (!Available) throw new InvalidOperationException("This editor visit is no longer current.");
        var session = _current();
        if (_ownedHost is not null) return SynchronizeOwned(session, raw);
        if (session is null) return _accept(raw);
        var before = _encodeRaw(session.Current.ImmutablePayload.ImmutableRawInput);
        var now = _encodeRaw(raw);
        if (!Available || !ReferenceEquals(session, _current()))
            throw new InvalidOperationException("This editor visit is no longer current.");
        if (!before.AsSpan().SequenceEqual(now)) _accept(raw);
        return session;
    }

    private async Task ReadAsync()
    {
        if (_ownedHost is not null) { await ReadOwnedAsync(); return; }
        await ExecuteAsync(async session =>
        {
            var frame = session.ReserveRead();
            _read = frame; // Retain the genuine frame before original Start.
            var completion = await RunAsync(session, frame);
            if (completion is not null) _lastCompletion = completion.Disposition;
            if (completion?.Disposition == FormRecoveryCompletion.CurrentObservation)
            {
                _record = completion.ObservedRecord;
                _status = _record?.State == VersionedDocumentState.Active
                    ? "A kept draft is available. Review it before saving: a prior action may already have been applied."
                    : "No active kept draft. Keeping stores this form only; it does not save a financial record or credentials.";
            }
            else Describe(completion?.Disposition);
        });
    }

    private async Task KeepAsync()
    {
        if (_ownedHost is not null) { await KeepOwnedAsync(); return; }
        await ExecuteAsync(async session =>
        {
            if (_record is null) { _status = "Check for a kept draft first."; return; }
            var identity = _record.State == VersionedDocumentState.Active
                ? _record.RecordIdentity! : _newIdentity();
            var frame = session.ReserveKeep(identity);
            var completion = await RunAsync(session, frame);
            if (completion is not null) _lastCompletion = completion.Disposition;
            if (completion?.Disposition == FormRecoveryCompletion.CurrentCheckpoint)
            {
                _record = completion.ObservedRecord;
                _read = null; // Resume requires a new current Read, never an old accepted frame.
                _status = "Draft kept. Later edits and financial actions are separate; credentials and PINs are not included.";
            }
            else Describe(completion?.Disposition);
        });
    }

    private async Task DiscardAsync()
    {
        if (_ownedHost is not null) { await DiscardOwnedAsync(); return; }
        await ExecuteAsync(async session =>
        {
            if (_record is null || _record.State == VersionedDocumentState.Absent)
            { _status = "There is no observed draft to discard. Check for a kept draft first."; return; }
            var completion = await RunAsync(session, session.ReserveDiscard());
            if (completion is not null) _lastCompletion = completion.Disposition;
            if (completion?.Disposition == FormRecoveryCompletion.CurrentRetirement)
            {
                _record = completion.ObservedRecord; _read = null;
                _status = "Kept draft discarded. Your current form and saved records were not changed.";
            }
            else Describe(completion?.Disposition);
        });
    }

    private async Task ExecuteAsync(Func<FormRecoverySession<TInput>, Task> operation)
    {
        if (_busy || _detached) return;
        _busy = true;
        try
        {
            var session = Synchronize();
            Publish();
            if (!Available || !ReferenceEquals(session, _current())) return;
            await operation(session);
        }
        catch (Exception error)
        {
            RetainFailure(error);
            if (error is FormRecoverySession<TInput>.ReservationFailureException reservation)
                LastOriginalReservation = reservation.OriginalFrame;
            _status = "The draft operation was not confirmed. Your form and the original operation remain available for review.";
        }
        finally
        {
            _busy = false;
            PreserveDetachedOwner();
            Publish();
        }
    }

    private async Task<FormRecoverySession<TInput>.Completion<TResult>?> RunAsync<TResult>(
        FormRecoverySession<TInput> session, FormRecoverySession<TInput>.Reservation<TResult> frame) where TResult : class
    {
        LastOriginalReservation = frame; _retained.Add(frame);
        var operation = frame.OriginalOperation;
        if (operation is null) return session.Inspect(frame);
        var work = new OriginalWork(() => operation.Evidence);
        _originalWork.Add(work); // Registered before Start can enter or lose its returned task.
        Task<TResult> original;
        try { work.StartEntered = true; original = operation.StartAsync(); }
        catch (Exception error)
        {
            RetainFailure(error, work);
            try { session.RecordReservationFailure(frame, operation, error); }
            catch (Exception setupFailure) { RetainFailure(setupFailure, work); }
            throw;
        }
        work.Task = original;
        LastOriginalTask = original; // Keep the exact task even if later bookkeeping fails.
        Exception? bookkeeping = null;
        try { session.RetainStartTask(frame, original); _retained.Add(original); }
        catch (Exception error) { bookkeeping = error; RetainFailure(error, work); }
        try { await original; }
        catch (Exception error)
        {
            RetainFailure(error, work);
            try { session.RecordReservationFailure(frame, operation, error); }
            catch (Exception failure) { RetainFailure(failure, work); }
            throw;
        }
        try
        {
            if (bookkeeping is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bookkeeping).Throw();
            if (!Available || !ReferenceEquals(session, _current())) return null;
            Synchronize(); // Every raw field/row is checked, including edits during the original await.
            if (!Available || !ReferenceEquals(session, _current())) return null;
            return session.Inspect(frame);
        }
        catch (Exception error)
        {
            // Retain THIS work's actual error before the outside caller reports or reenters.
            work.FirstFailure ??= error;
            throw;
        }
    }

    private void Resume()
    {
        OwnedDraftCommand? originalReader = null;
        try { ResumeOriginal(ref originalReader); }
        finally
        {
            // The inner consumer and its actual finally have returned before retrying.
            if (originalReader is not null) TryRetireOwnedDraft(originalReader);
        }
    }

    private void ResumeOriginal(ref OwnedDraftCommand? originalReader)
    {
        if (_busy || _detached) return;
        var enteredReader = false;
        try
        {
            var session = Synchronize();
            var frame = _read;
            if (frame is null) { _status = "Check for a kept draft first."; return; }
            if (_ownedHost is not null)
            {
                originalReader = _ownedRecordCommand is { Borrow: not null } anchor && ReferenceEquals(anchor.Frame, frame)
                    ? anchor : throw new InvalidOperationException("The original draft read is no longer held.");
                BeginOwnedDerivedUse(originalReader); enteredReader = true;
            }
            var completion = originalReader is null ? session.Inspect(frame) :
                session.InspectOwned(frame, originalReader.Borrow!);
            var payload = completion.ObservedRecord?.ImmutablePayload;
            if (completion.Disposition != FormRecoveryCompletion.CurrentObservation || payload is null)
            { Describe(completion.Disposition); return; }
            if (!_canProject(payload.ImmutableRawInput))
            { _status = "Open the matching record and form choices before resuming. If they are unavailable, the complete kept draft remains unchanged."; return; }
            if (!Available || !ReferenceEquals(session, _current()) || !session.Resume(frame))
            { _status = "This draft cannot resume in this visit. Keep your edits; after original actions settle, reopen the same editor and check again."; return; }
            _project(payload.ImmutableRawInput); // Raw projection only; never Apply, Reset or provider work.
            if (!Available || !ReferenceEquals(session, _current())) return;
            Synchronize(); // Projected busy/confirmation/current-choice facts are new input, not historical authority.
            _status = "Draft resumed for review. Nothing was applied. Credentials must be entered again; saving does not discard this kept draft.";
        }
        catch (Exception error)
        {
            if (originalReader is null) RetainFailure(error);
            else RecordOwnedDerivedFailure(originalReader, error);
            _status = "The draft could not be fully resumed. The kept draft was not changed.";
        }
        finally
        {
            try { Publish(originalReader); }
            finally { if (enteredReader) EndOwnedDerivedUse(originalReader!); }
        }
    }

    private void Describe(FormRecoveryCompletion? disposition)
    {
        if (disposition is { } actual) _lastCompletion = actual;
        _status = disposition switch
        {
            FormRecoveryCompletion.Changed => "Another writer changed the kept draft. Check again before replacing or discarding it.",
            FormRecoveryCompletion.NonCurrent => "The completed draft operation belongs to earlier input. Your later edits are not confirmed as kept.",
            FormRecoveryCompletion.Refused => "Protected draft storage is unavailable or unsupported. Your form remains in memory; no save is confirmed.",
            _ => "The draft operation is not confirmed. Do not treat it as saved or retry an unknown operation."
        };
    }

    private void RetainFailure(Exception error, OriginalWork? work = null)
    {
        if (work is not null) work.FirstFailure ??= error; // Before supplemental reporting/reentry.
        FirstFailure ??= error;
        _retained.Add(error);
        PreserveDetachedOwner();
    }

    private void PreserveDetachedOwner()
    {
        if (!_detached && _ownedHost is null) return;
        var needsCustody = _originalWork.Any(work => work.NeedsCustody());
        lock (DetachedGate)
        {
            // Terminal admission accounting is not custody of a held original graph.
            if (needsCustody) DetachedOriginals.Add(this);
            else DetachedOriginals.Remove(this);
        }
    }

    internal sealed class OriginalWork
    {
        private Func<DocumentOperationEvidence>? evidence;
        internal OriginalWork() { }
        internal object? ReservationOwner;
        internal Task? ReservationUiFullTask, ReservationUiBodyTask;
        internal OriginalActionFullTaskObserver? ReservationObserver;
        internal bool ReservationOriginalReturnsJoined;
        internal FormRecoveryRetirementReceipt? ReservationRetirementReceipt;
        internal OriginalWork(Func<DocumentOperationEvidence> evidence) => this.evidence = evidence;
        internal OriginalWork(FormRecoverySession<TInput> session, TInput raw,
            OriginalActionFullTaskObserver observer, Task? fullTask, Task? bodyTask)
        {
            ActionSession = session; ActionRaw = raw; ActionObserver = observer;
            ActionFullTask = fullTask; ActionBodyTask = bodyTask;
        }
        internal FormRecoverySession<TInput>? ActionSession { get; private set; }
        internal TInput? ActionRaw { get; private set; }
        internal Task? ActionFullTask { get; private set; }
        internal Task? ActionBodyTask { get; private set; }
        internal OriginalActionFullTaskObserver? ActionObserver { get; private set; }
        internal object? ActionReceiver { get; private set; }
        internal FormRecoverySession<TInput>.OriginalAction? ActionFrame { get; private set; }
        // A caught work-level aggregate is not relabeled as its receiver's domain FIRST.
        internal Exception? FirstCaughtActionFailure { get; private set; }
        internal Task? ActionPostludeTask;
        internal Task? ActionPostludeBodyTask;
        internal Task? ActionCallerTask;
        internal Task? ActionDomainTask, ActionDefaultTask;
        internal object? ActionDomainReturnedValue, ActionUiReturnedValue;
        internal Func<Task, object?>? ActionReadReturnedUiValue;
        internal bool ActionUiReturnObserved;
        internal object? ActionDefaultReturnedValue;
        internal OriginalTaskReturn[] ActionAdditionalReturns = [];
        internal Task? ActionDecisionTask, ActionTailTask, ActionTailBodyTask, ActionFinalizationTask;
        internal bool ActionTailEntered, ActionTailReturnsJoined, DeferCallerGraphRelease;
        internal Exception? ActionTailBeforeTaskFailure, ActionTailFailure, ActionTailBodyFailure;
        internal TaskCompletionSource<Task>? ActionTailCallerSelection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<Task?>? ActionTailEnvelopeSelection = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool ActionPostludeEntered;
        internal bool OriginalAndObserverReturnsJoined, ActionPostludeReturnsJoined;
        internal Exception? FirstPostludeFailure;
        internal readonly List<Exception> PostludeFailures = [];
        internal FormRecoveryRetirementReceipt? ActionRetirementReceipt;
        internal FormRecoverySession<TInput>.ReturnFacts? ActionReturnFacts;
        internal FormRecoverySession<TInput>.CaptureAdmission? ActionCaptureAdmission;
        internal bool? UnusedAdmissionReleased;
        internal bool UnusedAdmissionAwaitingSettlement;
        internal bool PostludeEnvelopeObserved;
        internal Exception? ActionFullFailure, ActionUiFailure, ActionDomainFailure, ActionDefaultFailure;
        internal Exception? RetirementAttemptFailure;
        internal void RetainPostludeFailure(Exception failure)
        {
            FirstPostludeFailure ??= failure;
            PostludeFailures.Add(failure);
        }
        internal void ReleaseResolvedActionGraph(FormRecoveryRetirementReceipt actualReceipt)
        {
            // Called only after this SAME common frame's TryCommitRetirement returned it.
            ActionRetirementReceipt = actualReceipt;
            ActionSession = null; ActionRaw = null; ActionFrame = null; ActionReceiver = null;
            ActionFullTask = null; ActionBodyTask = null; ActionObserver = null;
            ActionDomainTask = null; ActionDefaultTask = null; ActionDomainReturnedValue = null; ActionUiReturnedValue = null; ActionReadReturnedUiValue = null;
            ActionDefaultReturnedValue = null; ActionAdditionalReturns = [];
            ActionReturnFacts = null; ActionCaptureAdmission = null;
        }
        internal void ReleaseNeverAdmittedPrefix()
        {
            if (ActionCaptureAdmission is not null || ActionFrame is not null ||
                ActionFullTask is not null || ActionPostludeTask is not null ||
                FirstCaughtActionFailure is not null || FirstPostludeFailure is not null)
                throw new InvalidOperationException("The original unadmitted prefix is not clear.");
            ActionSession = null; ActionRaw = null; ActionObserver = null;
            lock (DetachedGate) DetachedOriginals.Remove(this);
        }
        internal void ReleaseUnusedActionGraph()
        {
            if (UnusedAdmissionReleased != true || !PostludeEnvelopeObserved ||
                !OriginalAndObserverReturnsJoined || FirstCaughtActionFailure is not null ||
                FirstPostludeFailure is not null || ActionReceiver is not null)
                throw new InvalidOperationException("The original unused prefix is not resolved.");
            ActionSession = null; ActionRaw = null; ActionObserver = null; ActionCaptureAdmission = null;
        }
        internal void ReleaseCleanPostludeEdge()
        {
            if (!PostludeEnvelopeObserved || FirstPostludeFailure is not null ||
                RetirementAttemptFailure is not null ||
                ActionRetirementReceipt is null && UnusedAdmissionReleased != true) return;
            ActionPostludeTask = null; ActionPostludeBodyTask = null; ActionCallerTask = null;
            if (ActionTailReturnsJoined)
            {
                ActionTailTask = null; ActionTailBodyTask = null; ActionDecisionTask = null;
                ActionTailCallerSelection = null; ActionTailEnvelopeSelection = null;
            }
            lock (DetachedGate) DetachedOriginals.Remove(this);
            // The actual returned caller Task still owns its final source postlude. No
            // physical/GC or whole-caller-Task completion is asserted by removing this edge.
        }
        internal bool HasOriginalCustody
        { get { lock (DetachedGate) return DetachedOriginals.Contains(this); } }
        internal void AttachActionReceiver(object receiver)
        {
            ArgumentNullException.ThrowIfNull(receiver);
            if (ActionReceiver is not null && !ReferenceEquals(ActionReceiver, receiver))
                throw new InvalidOperationException("The original action receiver cannot change.");
            ActionReceiver = receiver;
        }
        internal void AttachActionFrame(FormRecoverySession<TInput>.OriginalAction action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (ActionFrame is not null && !ReferenceEquals(ActionFrame, action))
                throw new InvalidOperationException("The original action frame cannot change.");
            ActionFrame = action;
        }
        internal void AttachActionFullTask(Task actual)
        {
            ArgumentNullException.ThrowIfNull(actual);
            if (ActionFullTask is not null && !ReferenceEquals(ActionFullTask, actual))
                throw new InvalidOperationException("The original full Task cannot change.");
            ActionFullTask = actual;
        }
        internal void AttachActionBodyTask(Task actual)
        {
            ArgumentNullException.ThrowIfNull(actual);
            if (ActionBodyTask is not null && !ReferenceEquals(ActionBodyTask, actual))
                throw new InvalidOperationException("The original body Task cannot change.");
            ActionBodyTask = actual;
        }
        internal void RetainCaughtActionFailure(Exception error) => FirstCaughtActionFailure ??= error;

        // Thin Account compatibility aliases over this one original action state.
        internal FormRecoverySession<TInput>? AccountSession => ActionSession;
        internal TInput? AccountRaw => ActionRaw;
        internal Task? AccountFullTask => ActionFullTask;
        internal Task? AccountUiBodyTask => ActionBodyTask;
        internal OriginalActionFullTaskObserver? AccountObserver => ActionObserver;
        internal object? AccountReceiver => ActionReceiver;
        internal FormRecoverySession<TInput>.OriginalAction? AccountAction => ActionFrame;
        internal Exception? FirstCaughtAccountFailure => FirstCaughtActionFailure;
        internal void AttachAccountReceiver(object receiver)
        {
            if (AccountReceiver is not null && !ReferenceEquals(AccountReceiver, receiver))
                throw new InvalidOperationException("The original Account receiver cannot change.");
            ActionReceiver = receiver;
        }
        internal void AttachAccountAction(FormRecoverySession<TInput>.OriginalAction action)
        {
            if (AccountAction is not null && !ReferenceEquals(AccountAction, action))
                throw new InvalidOperationException("The original Account action cannot change.");
            ActionFrame = action;
        }
        internal void RetainCaughtAccountFailure(Exception error) => RetainCaughtActionFailure(error);
        internal bool StartEntered;
        internal Task? Task;
        internal Exception? FirstFailure; // Exact unresolved receiver/bookkeeping error for this work only.
        internal bool NeedsCustody()
        {
            if (ReservationRetirementReceipt is not null)
                return !PostludeEnvelopeObserved || FirstPostludeFailure is not null || FirstFailure is not null;
            if (AccountSession is not null || evidence is null) return true; // No Account retirement/ACK here.
            if (!StartEntered) return false;
            try
            {
                if (FirstFailure is not null || Task?.IsFaulted == true || Task?.IsCanceled == true) return true;
                var actual = evidence();
                // Returned managed close does not acknowledge a failed original or its raw evidence.
                if (actual.FirstFailure is not null || actual.Failures.Count != 0) return true;
                if (actual.CloseDisposition == DocumentCloseDisposition.MemoryOnlyNotEntered &&
                    actual.Phases.All(phase => phase.State == DocumentPhaseState.NotEntered)) return false;
                if (Task is null || !Task.IsCompleted) return true;
                return actual.CloseDisposition != DocumentCloseDisposition.OriginalManagedSequenceReturned ||
                    actual.Failures.Any(failure => failure.Kind == DocumentFailureKind.Cleanup);
            }
            catch { return true; } // The actual original getter/close remains unproved.
        }
    }

    private void Publish(OwnedDraftCommand? originalReader = null)
    {
        if (_detached) return;
        try { OnPropertyChanged(string.Empty); }
        catch (Exception error)
        {
            if (originalReader is null) RetainFailure(error);
            else RecordOwnedDerivedFailure(originalReader, error);
        }
    }
}


/// <summary>Thin K owner binding: existing AppWork owns both actual outer Tasks.</summary>
/// <remarks>No producer, timeout, ACK or retirement is inferred from an await.</remarks>
internal sealed class OriginalActionFullTaskObserver
{
    private readonly TaskCompletionSource<Selection> _selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<Exception>? _ownerFailure;
    private bool _selected;
    internal bool ObserverEntered { get; private set; }
    internal Task? ActualObserverTask { get; private set; }
    internal Task? ActualObserverBodyTask { get; private set; }
    internal Task? ActualOriginalTask { get; private set; }
    internal Exception? ObserverStartFailure { get; private set; }
    internal Exception? ObserverAdmissionFailure { get; private set; }
    internal Exception? ObserverEnvelopeFailure { get; private set; }
    internal Exception? ObserverBodyFailure { get; private set; }
    internal Exception? BeforeOriginalTaskFailure { get; private set; }
    internal Exception? OriginalFailure { get; private set; }
    internal Exception? ReportingFailure { get; private set; }
    internal bool OriginalAwaitCompleted { get; private set; }
    internal bool OriginalAwaitSucceeded { get; private set; }
    internal bool HasObserverAdmission => ObserverEntered && ObserverStartFailure is null;

    internal void Start(Kanakkupilla.Application.Interfaces.IAppWorkLifetime? work)
    {
        if (ActualObserverTask is not null || ActualObserverBodyTask is not null || ObserverStartFailure is not null)
            throw new InvalidOperationException("The original observer was already started.");
        Task Produce(CancellationToken stopping)
        {
            // Stop never substitutes for joining the selected original and reporting tail.
            ActualObserverBodyTask = ObserveAsync();
            return ActualObserverBodyTask;
        }
        try { ActualObserverTask = work is null ? Produce(CancellationToken.None) : work.RunAsync(Produce); }
        catch (Exception failure)
        {
            ObserverStartFailure = failure;
            // Observer setup failed before an original attempt; do not label it an original no-Task failure.
            _selected = true;
            _selection.TrySetResult(new(null, null));
        }
    }

    internal void BindOwner(Action<Exception> sameOriginalFailureKeeper)
    {
        ArgumentNullException.ThrowIfNull(sameOriginalFailureKeeper);
        if (_ownerFailure is not null || OriginalAwaitCompleted)
            throw new InvalidOperationException("The original observer owner cannot change.");
        _ownerFailure = sameOriginalFailureKeeper;
    }

    internal void SelectTask(Task actualOriginal)
    {
        ArgumentNullException.ThrowIfNull(actualOriginal);
        if (_selected)
        {
            if (ReferenceEquals(ActualOriginalTask, actualOriginal)) return;
            throw new InvalidOperationException("The encompassing original Task cannot change.");
        }
        ActualOriginalTask = actualOriginal;
        _selected = true;
        _selection.TrySetResult(new(actualOriginal, null));
    }

    internal void SelectNoTask(Exception actualBeforeTaskFailure)
    {
        ArgumentNullException.ThrowIfNull(actualBeforeTaskFailure);
        if (_selected) return; // A later caller failure never replaces a genuinely returned original Task.
        BeforeOriginalTaskFailure = actualBeforeTaskFailure;
        _selected = true;
        _selection.TrySetResult(new(null, actualBeforeTaskFailure));
    }

    // The caller has source-proved that no original producer was attempted.
    // This selects no Task and no invented error; it is not original settlement or ACK.
    internal void SelectNoOriginalProducer()
    {
        if (_selected) return;
        _selected = true;
        _selection.TrySetResult(new(null, null));
    }

    internal async Task RejectAdmissionAsync()
    {
        await JoinObserverOperandsAsync();
        if (ObserverEnvelopeFailure is { } envelope) ObserverAdmissionFailure = envelope;
        ThrowObserverFailures(null, requireRefusal: true);
    }

    internal async Task JoinOutsideAppWorkAsync(Exception? callerFailure)
    {
        await JoinObserverOperandsAsync();
        ThrowObserverFailures(callerFailure, requireRefusal: false);
    }

    private async Task JoinObserverOperandsAsync()
    {
        // A borrowed receiver can return a faulted envelope while the real body still
        // owns its original/reporting callback. Consume both, never substitute one.
        if (ActualObserverTask is { } envelope)
            try { await envelope; }
            catch (Exception failure) { ObserverEnvelopeFailure ??= failure; }
        if (ActualObserverBodyTask is { } body)
            try { await body; }
            catch (Exception failure) { ObserverBodyFailure ??= failure; }
    }

    private void ThrowObserverFailures(Exception? callerFailure, bool requireRefusal)
    {
        var ordered = new List<Exception>();
        foreach (var error in new[] { callerFailure, ObserverStartFailure, ObserverEnvelopeFailure, ObserverBodyFailure })
            if (error is not null && !ordered.Any(prior => ReferenceEquals(prior, error))) ordered.Add(error);
        if (ordered.Count == 0 && requireRefusal)
            ordered.Add(new InvalidOperationException("The app lifetime did not enter its eager observer producer."));
        if (ordered.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ordered[0]).Throw();
        if (ordered.Count > 1) throw new AggregateException(ordered);
    }

    private async Task ObserveAsync()
    {
        ObserverEntered = true;
        var selected = await _selection.Task;
        if (selected.Actual is null)
        {
            BeforeOriginalTaskFailure = selected.BeforeTaskFailure;
            return; // Genuine no-Task entry failure is not successful original settlement.
        }
        Exception? actualFailure = null;
        try { await selected.Actual; }
        catch (Exception failure) { actualFailure = failure; }
        OriginalFailure = actualFailure;
        OriginalAwaitSucceeded = actualFailure is null;
        OriginalAwaitCompleted = true;
        if (actualFailure is null) return; // Not business success and never ObserveActionReturn/ACK.
        try { _ownerFailure?.Invoke(actualFailure); }
        catch (Exception failure)
        {
            ReportingFailure = failure;
            throw; // SAME AppWork observer envelope owns this real reporting failure/tail.
        }
    }

    private readonly record struct Selection(Task? Actual, Exception? BeforeTaskFailure);
}
