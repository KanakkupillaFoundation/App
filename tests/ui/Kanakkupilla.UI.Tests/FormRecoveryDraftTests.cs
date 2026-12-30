using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Persistence;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class FormRecoveryDraftTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_observer_start_throw_joins_its_actual_known_body_before_rejecting(bool callerFirst)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            Assert.NotNull(SynchronizationContext.Current); // Actual UI context owns the queued selection continuation.
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var stores = new RecoveryTestStores(); var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var view = new AddEditAccountViewModel(null!, null!, work, stores, Unlocked(), recoveryRetentionScope: scope)
            { Name = "original observer construction prefix", InitialBalanceText = "invalid" };
            var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
            Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, reader));
            var observer = new OriginalActionFullTaskObserver();
            var custody = FormRecoveryActions<AccountFormRawInput>.RetainOriginalActionWork(session, view.CaptureRawRecoveryInput(), observer);
            Assert.True(session.TryAdmitSubmission(out var admission)); custody.ActionCaptureAdmission = admission;
            custody.UnusedAdmissionAwaitingSettlement = true; var charge = scope.ChargedCustodyFrames;
            var start = new IOException("actual observer receiver before-Task throw");
            var caller = new ApplicationException("original caller FIRST");
            var receiver = new OriginalPostludePrefixThrowWork(work, start);
            Task? joining = null; Exception? first = null;
            try
            {
                observer.Start(receiver); Assert.Same(start, observer.ObserverStartFailure); custody.RetainCaughtActionFailure(start);
                Assert.False(observer.HasObserverAdmission); Assert.Null(observer.ActualObserverTask); Assert.Null(observer.ActualOriginalTask);
                Assert.Same(receiver.ActualBody, observer.ActualObserverBodyTask); Assert.NotNull(receiver.ActualEnvelope);
                Assert.False(observer.ActualObserverBodyTask!.IsCompleted);
                joining = callerFirst ? observer.JoinOutsideAppWorkAsync(caller) : observer.RejectAdmissionAsync();
                Assert.False(joining.IsCompleted); // No UI yield occurred; genuine known body still owns its queued return.
                var error = await Record.ExceptionAsync(() => joining);
                if (callerFirst)
                {
                    var aggregate = Assert.IsType<AggregateException>(error);
                    Assert.Collection(aggregate.InnerExceptions, value => Assert.Same(caller, value), value => Assert.Same(start, value));
                }
                else Assert.Same(start, error);
                Assert.True(observer.ActualObserverBodyTask.IsCompletedSuccessfully);
                Assert.False(observer.OriginalAwaitCompleted); Assert.Null(observer.BeforeOriginalTaskFailure);
                Assert.Null(custody.ActionRetirementReceipt); Assert.Null(custody.UnusedAdmissionReleased);
                Assert.Equal(charge, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
            }
            catch (Exception error) { first = error; }
            finally
            {
                var retained = new List<Task?> { joining, observer.ActualObserverTask, observer.ActualObserverBodyTask, receiver.ActualBody, receiver.ActualEnvelope };
                try { retained.Add(view.OnNavigatedFromAsync()); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { await NextThreeOriginalTasks.JoinAsync(first, retained, caller, start); }
                catch (Exception error) { first = error; }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("reject")]
    [InlineData("join")]
    [InlineData("caller")]
    public async Task Original_observer_faulted_envelope_still_joins_actual_body_and_reporting_tail(string route)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var stores = new RecoveryTestStores(); var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var view = new AddEditAccountViewModel(null!, null!, work, stores, Unlocked(), recoveryRetentionScope: scope)
            { Name = "real charged original observer prefix", InitialBalanceText = "invalid raw" };
            var borrower = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(borrower, out var session, out var borrow));
            Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, borrower));
            var observer = new OriginalActionFullTaskObserver();
            var custody = FormRecoveryActions<AccountFormRawInput>.RetainOriginalActionWork(session, view.CaptureRawRecoveryInput(), observer);
            Assert.True(session.TryAdmitSubmission(out var admission)); custody.ActionCaptureAdmission = admission;
            custody.UnusedAdmissionAwaitingSettlement = true; var originalCharge = scope.ChargedCustodyFrames;
            var callerFailure = new IOException("original caller boundary"); var envelopeFailure = new ApplicationException("literal returned observer envelope");
            var originalFailure = new InvalidOperationException("actual original producer failure"); var reportingFailure = new NotSupportedException("distinct actual observer reporting failure");
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var originalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? originalBody = null;
            async Task OriginalBody() { originalEntered.TrySetResult(); await release.Task; throw originalFailure; }
            var actualOriginal = work.RunAsync(_ => originalBody = OriginalBody());
            custody.AttachActionFullTask(actualOriginal); custody.AttachActionBodyTask(originalBody!);
            var receiver = new NextThreeObserverFaultedEnvelopeWork(work, envelopeFailure);
            Task? postlude = null, postludeBody = null; Exception? first = null; var retained = new List<Task?>();
            try
            {
                observer.Start(receiver); Assert.True(observer.HasObserverAdmission);
                observer.BindOwner(error => { Assert.Same(originalFailure, error); custody.RetainCaughtActionFailure(error); throw reportingFailure; });
                observer.SelectTask(actualOriginal); await originalEntered.Task;
                postlude = work.RunAsync(_ =>
                {
                    custody.ActionPostludeEntered = true;
                    postludeBody = route == "reject" ? observer.RejectAdmissionAsync()
                        : observer.JoinOutsideAppWorkAsync(route == "caller" ? callerFailure : null);
                    custody.ActionPostludeBodyTask = postludeBody; return postludeBody;
                });
                custody.ActionPostludeTask = postlude;
                Assert.Same(receiver.ReturnedEnvelope, observer.ActualObserverTask);
                Assert.Same(receiver.ActualBody, observer.ActualObserverBodyTask);
                Assert.NotSame(observer.ActualObserverTask, observer.ActualObserverBodyTask);
                Assert.Same(envelopeFailure, observer.ObserverEnvelopeFailure);
                Assert.False(actualOriginal.IsCompleted); Assert.False(observer.ActualObserverBodyTask!.IsCompleted);
                Assert.False(receiver.UnderlyingEnvelope!.IsCompleted); Assert.False(postlude.IsCompleted); Assert.False(postludeBody!.IsCompleted);
                Assert.False(custody.OriginalAndObserverReturnsJoined); Assert.Null(custody.ActionRetirementReceipt);
                Assert.Null(custody.UnusedAdmissionReleased); Assert.Equal(originalCharge, scope.ChargedCustodyFrames);
                release.TrySetResult();
                var error = Assert.IsType<AggregateException>(await Record.ExceptionAsync(() => postlude));
                if (route == "caller")
                    Assert.Collection(error.InnerExceptions, value => Assert.Same(callerFailure, value),
                        value => Assert.Same(envelopeFailure, value), value => Assert.Same(reportingFailure, value));
                else Assert.Collection(error.InnerExceptions, value => Assert.Same(envelopeFailure, value), value => Assert.Same(reportingFailure, value));
                Assert.Same(originalFailure, observer.OriginalFailure); Assert.Same(reportingFailure, observer.ReportingFailure);
                Assert.Same(reportingFailure, observer.ObserverBodyFailure); Assert.Same(originalFailure, custody.FirstCaughtActionFailure);
                if (route == "reject") Assert.Same(envelopeFailure, observer.ObserverAdmissionFailure);
                Assert.Null(custody.ActionRetirementReceipt); Assert.Null(custody.UnusedAdmissionReleased);
                Assert.Equal(originalCharge, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
            }
            catch (Exception error) { first = error; }
            finally
            {
                release.TrySetResult(); retained.AddRange([actualOriginal, originalBody, receiver.ReturnedEnvelope,
                    receiver.UnderlyingEnvelope, receiver.ActualBody, observer.ActualObserverTask, observer.ActualObserverBodyTask, postlude, postludeBody]);
                try { retained.Add(view.OnNavigatedFromAsync()); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { await NextThreeOriginalTasks.JoinAsync(first, retained, callerFailure, envelopeFailure, originalFailure, reportingFailure); }
                catch (Exception error) { first = error; }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_postlude_prefix_throw_joins_known_body_without_inventing_full_return(bool bodyFails)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var stores = new RecoveryTestStores(); var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var view = new AddEditAccountViewModel(null!, null!, work, stores, Unlocked(), recoveryRetentionScope: scope)
            { Name = "original held prefix", InitialBalanceText = "unparsed raw" };
            var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
            Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, reader));
            var original = FormRecoveryActions<AccountFormRawInput>.RetainOriginalActionWork(
                session, view.CaptureRawRecoveryInput(), new OriginalActionFullTaskObserver());
            Assert.True(session.TryAdmitSubmission(out var admission)); Assert.NotNull(admission);
            original.ActionCaptureAdmission = admission; original.UnusedAdmissionAwaitingSettlement = true;
            var chargedBefore = scope.ChargedCustodyFrames;
            var beforeTask = new IOException("original RunAsync threw after invoking postlude producer");
            var bodyFailure = new ApplicationException("original held postlude body failure");
            var receiver = new OriginalPostludePrefixThrowWork(work, beforeTask);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Body()
            { entered.TrySetResult(); await release.Task; if (bodyFails) throw bodyFailure; }
            Task Produce(CancellationToken stopping)
            {
                original.ActionPostludeEntered = true;
                return original.ActionPostludeBodyTask = Body();
            }
            var releasedAliases = false; Task? caller = null; var retained = new List<Task?>();
            var verified = new HashSet<Task>(); Exception? first = null;
            try
            {
                Assert.Same(beforeTask, Assert.Throws<IOException>(() => { original.ActionPostludeTask = receiver.RunAsync(Produce); }));
                original.RetainCaughtActionFailure(beforeTask);
                caller = FormRecoveryActions<AccountFormRawInput>.RetainOriginalPostludeCaller(original,
                    (_, _) => releasedAliases = true); retained.Add(caller);
                await entered.Task; // The actual producer entered and returned its genuine held body.
                await Task.Yield(); // Dispatch the already-queued actual caller; no original settlement credit.
                Assert.NotNull(receiver.ActualBody); Assert.Same(receiver.ActualBody, original.ActionPostludeBodyTask);
                Assert.NotNull(receiver.ActualEnvelope); Assert.False(receiver.ActualEnvelope!.IsCompleted);
                Assert.False(receiver.ActualBody!.IsCompleted); Assert.False(caller.IsCompleted);
                Assert.Null(original.ActionPostludeTask); Assert.False(original.PostludeEnvelopeObserved);
                Assert.Null(original.UnusedAdmissionReleased); Assert.False(releasedAliases);
                release.TrySetResult();
                var failure = await Record.ExceptionAsync(() => caller);
                if (bodyFails)
                {
                    var aggregate = Assert.IsType<AggregateException>(failure);
                    Assert.Collection(aggregate.InnerExceptions, error => Assert.Same(beforeTask, error), error => Assert.Same(bodyFailure, error));
                }
                else Assert.Same(beforeTask, failure);
                verified.Add(caller);
                var actualBodyFailure = await Record.ExceptionAsync(() => receiver.ActualBody!);
                var actualEnvelopeFailure = await Record.ExceptionAsync(() => receiver.ActualEnvelope!);
                if (bodyFails)
                {
                    Assert.Same(bodyFailure, actualBodyFailure); Assert.Same(bodyFailure, actualEnvelopeFailure);
                    verified.Add(receiver.ActualBody!); verified.Add(receiver.ActualEnvelope!);
                }
                else { Assert.Null(actualBodyFailure); Assert.Null(actualEnvelopeFailure); }
                Assert.Same(beforeTask, original.FirstCaughtActionFailure);
                Assert.False(original.PostludeEnvelopeObserved); Assert.Null(original.UnusedAdmissionReleased); Assert.False(releasedAliases);
                Assert.Equal(chargedBefore, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
                Assert.Null(original.ActionRetirementReceipt); Assert.Same(caller, original.ActionCallerTask);
            }
            catch (Exception error) { first = error; }
            finally
            {
                release.TrySetResult(); retained.AddRange([caller, receiver.ActualBody, receiver.ActualEnvelope]);
                try { retained.Add(view.OnNavigatedFromAsync()); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, retained, verified, work: work);
            }
        });
    }

    // New owned editor adapters use the same real conditional producers; source only, UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("Account", "held")]
    [InlineData("Account", "depart")]
    [InlineData("Account", "keep")]
    [InlineData("Account", "history-refuse")]
    [InlineData("Budget", "held")]
    [InlineData("Budget", "depart")]
    [InlineData("Budget", "keep")]
    [InlineData("Budget", "history-refuse")]
    [InlineData("Goal", "held")]
    [InlineData("Goal", "depart")]
    [InlineData("Goal", "keep")]
    [InlineData("Goal", "history-refuse")]
    public async Task Owned_three_editor_drafts_keep_original_close_and_conditional_authority(string editor, string scenario)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new RecoveryTestStores();
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var scope = new FormRecoveryRetentionScope(3, 1, stores); Exception? first = null;
            try
            {
                switch (editor)
                {
                    case "Account":
                        {
                            var view = new AddEditAccountViewModel(null!, null!, work, stores, Unlocked(), recoveryRetentionScope: scope)
                            { Name = "current account", InitialBalanceText = "current unfinished" };
                            var raw = view.CaptureRawRecoveryInput();
                            await ObserveOwnedEditorDraftAsync(view, FormRecoveryKind.Account, stores, scope, work, raw,
                                raw with { InitialBalanceText = "kept invalid ..", CachedInitialBalance = 83m },
                                borrower => { Assert.True(view.TryCaptureRawRecoveryBorrow(borrower, out var session, out var borrow)); return (session!, borrow!); },
                                () => view.DraftRecovery, view.OnNavigatedFromAsync, () => view.InitialBalanceText, scenario);
                            break;
                        }
                    case "Budget":
                        {
                            var view = new AddEditBudgetViewModel(null!, null!, TimeProvider.System, work,
                                formRecoveryStores: stores, recoveryLockState: Unlocked(), recoveryRetentionScope: scope)
                            { LimitAmountText = "current unfinished" };
                            var raw = view.CaptureRawRecoveryInput();
                            await ObserveOwnedEditorDraftAsync(view, FormRecoveryKind.Budget, stores, scope, work, raw,
                                raw with { LimitAmountText = "kept invalid ..", CachedLimitAmount = 83m },
                                borrower => { Assert.True(view.TryCaptureRawRecoveryBorrow(borrower, out var session, out var borrow)); return (session!, borrow!); },
                                () => view.DraftRecovery, view.OnNavigatedFromAsync, () => view.LimitAmountText, scenario);
                            break;
                        }
                    case "Goal":
                        {
                            var view = new AddEditGoalViewModel(null!, null!, TimeProvider.System, work,
                                formRecoveryStores: stores, recoveryLockState: Unlocked(), recoveryRetentionScope: scope)
                            { Name = "current goal", TargetAmountText = "current unfinished" };
                            var raw = view.CaptureRawRecoveryInput();
                            await ObserveOwnedEditorDraftAsync(view, FormRecoveryKind.Goal, stores, scope, work, raw,
                                raw with { TargetAmountText = "kept invalid ..", CachedTargetAmount = 83m },
                                borrower => { Assert.True(view.TryCaptureRawRecoveryBorrow(borrower, out var session, out var borrow)); return (session!, borrow!); },
                                () => view.DraftRecovery, view.OnNavigatedFromAsync, () => view.TargetAmountText, scenario);
                            break;
                        }
                    default: throw new ArgumentOutOfRangeException(nameof(editor));
                }
            }
            catch (Exception error) { first = error; }
            finally { await OriginalUiTaskSettlement.JoinAsync(first, [], work: work); }
        });
    }

    private static async Task ObserveOwnedEditorDraftAsync<T>(object owner, FormRecoveryKind kind,
        RecoveryTestStores stores, FormRecoveryRetentionScope scope,
        Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime work, T current, T kept,
        Func<object, (FormRecoverySession<T> Session, FormRecoverySession<T>.SnapshotBorrow Borrow)> capture,
        Func<FormRecoveryActions<T>> getCommands, Func<Task> depart, Func<string> currentText, string scenario) where T : class
    {
        var reader = new object(); var (session, borrow) = capture(reader);
        Assert.True(session.TryReturnSnapshotBorrow(borrow, owner, reader));
        var binding = stores.Binding<T>(kind);
        var payload = scenario == "history-refuse"
            ? new FormRecoveryPayload<T>(kept, 1, 1, [new(kept, 1, 1, FormSubmissionDescription.FailedUnknown)])
            : new FormRecoveryPayload<T>(kept, 1, 0, []);
        binding.SetPayload(payload);
        var close = new TaskCompletionSource<DocumentCloseDisposition>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = scenario is "held" or "depart";
        binding.CloseBody = () => { closing.TrySetResult(); return hold ? close.Task : Task.FromResult(DocumentCloseDisposition.OriginalManagedSequenceReturned); };
        IObservedDocumentState<FormRecoveryPayload<T>>? expected = null;
        binding.ReadBody = () => { var actual = binding.Observe(); expected = actual.Observation; return Task.FromResult(actual); };
        DocumentChangeRequest<FormRecoveryPayload<T>>? changed = null;
        binding.ChangeBody = request => { changed = request; return Task.FromResult(binding.PublishReplacement(request)); };
        var commands = getCommands(); var retained = new List<Task?>(); Exception? first = null;
        FormRecoveryActions<T>.OriginalWork? original = null;
        try
        {
            var read = commands.ReadCommand.ExecuteAsync(null); retained.Add(read);
            await closing.Task.WaitAsync(TimeSpan.FromSeconds(5));
            original = Assert.IsType<FormRecoveryActions<T>.OriginalWork>(commands.LastOwnedDraftOriginals);
            var store = Assert.IsAssignableFrom<Task>(original.Task);
            var ui = Assert.IsAssignableFrom<Task>(original.ReservationUiFullTask);
            var postlude = Assert.IsAssignableFrom<Task>(original.ActionPostludeTask);
            var observer = Assert.IsType<OriginalActionFullTaskObserver>(original.ReservationObserver);
            retained.AddRange([store, ui, original.ReservationUiBodyTask, postlude, original.ActionPostludeBodyTask,
                original.ActionCallerTask, observer.ActualObserverTask, observer.ActualObserverBodyTask]);
            Assert.NotSame(store, ui); Assert.NotSame(ui, postlude); Assert.Same(ui, observer.ActualOriginalTask);
            if (hold)
            {
                Assert.False(store.IsCompleted); Assert.False(ui.IsCompleted); Assert.False(postlude.IsCompleted);
                Assert.False(read.IsCompleted); Assert.Equal(1, scope.ChargedCustodyFrames);
                if (scenario == "depart")
                {
                    var departure = depart(); retained.Add(departure); await departure;
                    Assert.True(commands.HasDetachedOriginalCustody);
                    var drain = work.CloseAdmission(); retained.Add(drain); Assert.False(drain.IsCompleted);
                }
                close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
            }
            await read; await store; await ui; await observer.ActualObserverTask!; await postlude;
            Assert.True(original.ReservationOriginalReturnsJoined); Assert.Equal(1, binding.ReadStarts); Assert.Equal(1, binding.CloseCalls);
            Assert.Equal(0, binding.ChangeReserves);
            if (scenario != "depart") Assert.Equal("current unfinished", currentText());
            if (scenario is "keep" or "history-refuse")
            {
                var keep = commands.KeepCommand.ExecuteAsync(null); retained.Add(keep); await keep;
                if (scenario == "history-refuse")
                {
                    Assert.Equal(0, binding.ChangeReserves); Assert.Equal(0, binding.ChangeStarts);
                    Assert.Same(payload, binding.Observe().Observation!.Record.ImmutablePayload);
                    Assert.Contains("earlier action details", commands.Status, StringComparison.Ordinal);
                    Assert.Equal(0, scope.AcknowledgedHistoryCount);
                }
                else
                {
                    Assert.NotNull(changed); Assert.Same(expected, changed!.Expected);
                    Assert.Same(binding, changed.Expected.OriginalIssuer); Assert.Same(binding.OriginalGeneration, changed.Expected.OriginalGeneration);
                    Assert.Equal(current, changed.ImmutablePayload!.ImmutableRawInput); Assert.Empty(changed.ImmutablePayload.Submissions);
                    Assert.Equal(1, binding.ChangeReserves); Assert.Equal(1, binding.ChangeStarts); Assert.Equal(1, binding.ChangeCloseCalls);
                    Assert.Same(changed.ImmutablePayload, binding.Observe().Observation!.Record.ImmutablePayload);
                    Assert.Contains("Draft kept", commands.Status, StringComparison.Ordinal);
                }
            }
        }
        catch (Exception error) { first = error; }
        finally
        {
            close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
            if (commands.LastOwnedDraftOriginals is { } latest && !ReferenceEquals(latest, original))
                retained.AddRange([latest.Task, latest.ReservationUiFullTask, latest.ReservationUiBodyTask,
                    latest.ActionPostludeTask, latest.ActionPostludeBodyTask, latest.ActionCallerTask,
                    latest.ReservationObserver?.ActualObserverTask, latest.ReservationObserver?.ActualObserverBodyTask]);
            try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
            catch (Exception error) { first = error; }
            try { commands.Detach(); }
            catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
            await OriginalUiTaskSettlement.JoinAsync(first, []);
        }
    }

    // SAME Transaction .37 owned opt-in source cases. All existing legacy cases below stay literal. UNCOMPILED_UNRUN.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Owned_transaction_draft_real_close_retains_ui_observer_postlude_and_departure(bool depart)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new RecoveryTestStores();
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var view = new AddEditTransactionViewModel(null!, null!, null!, null!, TimeProvider.System, work,
                formRecoveryStores: stores, recoveryLockState: Unlocked(), recoveryRetentionScope: scope);
            view.AmountText = "current unfinished";
            var raw = view.CaptureRawRecoveryInput() with { AmountText = "kept raw for review", Note = "exact\r\nnote" };
            var currentReader = new object();
            Assert.True(view.TryCaptureRawRecoveryBorrow(currentReader, out var session, out var borrowed));
            Assert.NotNull(session); Assert.NotNull(borrowed);
            Assert.True(session.TryReturnSnapshotBorrow(borrowed, view, currentReader));
            var binding = stores.Binding<TransactionFormRawInput>(FormRecoveryKind.Transaction);
            binding.SetPayload(new(raw, 1, 0, [])); // No invented imported action authority or history truncation.
            var close = new TaskCompletionSource<DocumentCloseDisposition>(TaskCreationOptions.RunContinuationsAsynchronously);
            var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            binding.CloseBody = () => { closing.TrySetResult(); return close.Task; };
            var commands = view.DraftRecovery;
            var retained = new List<Task?>(); Exception? first = null;
            FormRecoveryActions<TransactionFormRawInput>.OriginalWork? originals = null;
            Task? command = null, store = null, ui = null, postlude = null, drain = null;
            try
            {
                command = commands.ReadCommand.ExecuteAsync(null); retained.Add(command);
                await closing.Task.WaitAsync(TimeSpan.FromSeconds(5)); // Progress only; genuine Tasks below establish settlement.
                originals = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(commands.LastOwnedDraftOriginals);
                store = Assert.IsAssignableFrom<Task>(originals.Task);
                ui = Assert.IsAssignableFrom<Task>(originals.ReservationUiFullTask);
                postlude = Assert.IsAssignableFrom<Task>(originals.ActionPostludeTask);
                var observer = Assert.IsType<OriginalActionFullTaskObserver>(originals.ReservationObserver);
                retained.AddRange([store, ui, originals.ReservationUiBodyTask, postlude, originals.ActionPostludeBodyTask,
                    originals.ActionCallerTask, observer.ActualObserverTask, observer.ActualObserverBodyTask]);
                Assert.NotSame(store, ui); Assert.NotSame(ui, postlude); Assert.Same(ui, observer.ActualOriginalTask);
                Assert.False(store.IsCompleted); Assert.False(ui.IsCompleted); Assert.False(postlude.IsCompleted);
                Assert.False(command.IsCompleted); Assert.False(observer.ActualObserverTask!.IsCompleted);
                Assert.True(commands.IsBusy); Assert.Equal(1, scope.ChargedCustodyFrames);
                var ignored = commands.KeepCommand.ExecuteAsync(null); retained.Add(ignored); await ignored;
                Assert.Equal(1, binding.ReadStarts); Assert.Equal(0, binding.ChangeReserves);
                Assert.Equal("current unfinished", view.AmountText); Assert.False(commands.CanResume);
                Assert.Throws<InvalidOperationException>(() => commands.LastOriginalReservation);
                Assert.Throws<InvalidOperationException>(() => { _ = commands.LastOriginalTask; });
                Assert.Throws<InvalidOperationException>(() => commands.ObservedPayload);
                if (depart)
                {
                    var departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure;
                    Assert.True(commands.HasDetachedOriginalCustody);
                    drain = work.CloseAdmission(); retained.Add(drain); Assert.False(drain.IsCompleted);
                }
                close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
                await command; await store; await ui; await postlude; await observer.ActualObserverTask;
                if (drain is not null) await drain;
                Assert.True(originals.ReservationOriginalReturnsJoined);
                Assert.Equal(1, binding.ReadStarts); Assert.Equal(1, binding.CloseCalls); Assert.Equal(0, binding.ChangeReserves);
                Assert.False(commands.IsBusy);
                if (depart) Assert.False(commands.CanResume);
                else
                {
                    Assert.Equal("current unfinished", view.AmountText); // Reading only offers; it never applies raw.
                    Assert.True(commands.CanResume); Assert.Equal(1, scope.ChargedCustodyFrames);
                    Assert.Null(originals.ReservationRetirementReceipt); // The live Resume/conditional reader is still real use.
                }
            }
            catch (Exception error) { first = error; }
            finally
            {
                close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
                retained.AddRange([command, store, ui, postlude, drain, close.Task]);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
                catch (Exception error) { first = error; }
                try { commands.Detach(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
            Assert.NotNull(commands.LastClosedOwnedInputReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
            Assert.False(commands.HasDetachedOriginalCustody);
        });
    }

    [Fact]
    public async Task Owned_transaction_draft_full_family_refuses_before_store_and_preserves_issued_readers()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new RecoveryTestStores();
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var view = new AddEditTransactionViewModel(null!, null!, null!, null!, TimeProvider.System, work,
                formRecoveryStores: stores, recoveryLockState: Unlocked(), recoveryRetentionScope: scope);
            var readers = new List<(object Reader, FormRecoverySession<TransactionFormRawInput> Session,
                FormRecoverySession<TransactionFormRawInput>.SnapshotBorrow Borrow)>();
            var retained = new List<Task?>(); Exception? first = null;
            var commands = view.DraftRecovery;
            try
            {
                for (var i = 0; i < 3; i++)
                {
                    view.AmountText = "raw " + i; var reader = new object();
                    Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
                    Assert.NotNull(session); Assert.NotNull(borrow); readers.Add((reader, session, borrow));
                    Assert.Equal("raw " + i, borrow.Snapshot.ImmutablePayload.ImmutableRawInput.AmountText);
                }
                Assert.Equal(3, scope.ChargedCustodyFrames);
                var command = commands.ReadCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.True(command.IsCompletedSuccessfully);
                Assert.Null(commands.LastOwnedDraftOriginals); // Genuine C refusal precedes store, helper and observer entry.
                Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves);
                Assert.Equal(3, scope.ChargedCustodyFrames); Assert.False(commands.CanResume);
                Assert.Contains("no new action was started", commands.Status, StringComparison.Ordinal);
                Assert.Equal("raw 2", view.AmountText);
            }
            catch (Exception error) { first = error; }
            finally
            {
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
                catch (Exception error) { first = error; }
                foreach (var item in readers)
                    try { Assert.True(item.Session.TryReturnSnapshotBorrow(item.Borrow, view, item.Reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { commands.Detach(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
            Assert.Equal(0, scope.ChargedCustodyFrames);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Owned_transaction_H1_second_read_resume_keeps_outer_derived_use_through_reentrant_departure(bool nestedResume)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new RecoveryTestStores();
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var transactionCalls = 0; var captureCalls = 0;
            var transactions = RecordingServiceProxy.Create<ITransactionService>((_, _) =>
            { transactionCalls++; throw new InvalidOperationException("Raw draft review must not invoke transaction work."); });
            var capture = RecordingServiceProxy.Create<ITransactionCaptureService>((_, _) =>
            { captureCalls++; throw new InvalidOperationException("Raw draft review must not invoke capture preferences or templates."); });
            var view = new AddEditTransactionViewModel(null!, transactions, capture, null!, TimeProvider.System, work,
                formRecoveryStores: stores, recoveryLockState: Unlocked(), recoveryRetentionScope: scope);
            view.AmountText = "current unfinished";
            var raw = view.CaptureRawRecoveryInput() with
            {
                AmountText = "  kept invalid 1.. ",
                CachedAmount = 83m,
                Note = "exact\r\nkept note",
                IsSaving = true,
                IsRecordSaved = true,
                IsConfirming = true
            };
            var reader = new object();
            Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrowed));
            Assert.NotNull(session); Assert.NotNull(borrowed);
            Assert.True(session.TryReturnSnapshotBorrow(borrowed, view, reader));
            var binding = stores.Binding<TransactionFormRawInput>(FormRecoveryKind.Transaction);
            var keptPayload = new FormRecoveryPayload<TransactionFormRawInput>(raw, 7, 3,
                [new(raw with { AmountText = "earlier descriptive raw", CachedAmount = 41m }, 4, 1, FormSubmissionDescription.Returned),
                 new(raw, 5, 2, FormSubmissionDescription.FailedUnknown)]);
            binding.SetPayload(keptPayload); // TWO imported labels; neither is a local action ACK.
            var commands = view.DraftRecovery;
            var retained = new List<Task?>(); Exception? first = null;
            var notified = false; var nestedCalled = false; Task? departure = null;
            var projectedText = string.Empty; decimal projectedAmount = 0m; string? projectedNote = null;
            System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
            {
                if (notified || args.PropertyName != string.Empty) return;
                notified = true;
                projectedText = view.AmountText; projectedAmount = view.Amount; projectedNote = view.Note;
                Assert.False(view.IsSaving); Assert.False(view.IsRecordSaved); Assert.False(view.IsConfirming);
                if (nestedResume)
                {
                    nestedCalled = true; commands.ResumeCommand.Execute(null);
                    Assert.Equal(1, scope.ChargedCustodyFrames); // Inner use may end, but cannot release the outer read.
                }
                departure = view.OnNavigatedFromAsync(); retained.Add(departure);
                Assert.Equal(1, scope.ChargedCustodyFrames);
                Assert.Null(commands.LastClosedOwnedInputReceipt); // Outer project/final notices still use the issued payload.
                Assert.False(commands.CanResume);
            };
            try
            {
                var firstRead = commands.ReadCommand.ExecuteAsync(null); retained.Add(firstRead); await firstRead;
                var previous = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(commands.LastOwnedDraftOriginals);
                retained.AddRange([previous.Task, previous.ReservationUiFullTask, previous.ReservationUiBodyTask,
                    previous.ReservationObserver?.ActualObserverTask, previous.ReservationObserver?.ActualObserverBodyTask,
                    previous.ActionPostludeTask, previous.ActionPostludeBodyTask, previous.ActionCallerTask]);
                Assert.Equal(1, binding.ReadStarts); Assert.True(commands.CanResume);
                await OriginalUiTaskSettlement.JoinAsync(null, retained); retained.Clear();

                var secondRead = commands.ReadCommand.ExecuteAsync(null); retained.Add(secondRead); await secondRead;
                var current = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(commands.LastOwnedDraftOriginals);
                Assert.NotSame(previous, current);
                retained.AddRange([current.Task, current.ReservationUiFullTask, current.ReservationUiBodyTask,
                    current.ReservationObserver?.ActualObserverTask, current.ReservationObserver?.ActualObserverBodyTask,
                    current.ActionPostludeTask, current.ActionPostludeBodyTask, current.ActionCallerTask]);
                Assert.Equal(2, binding.ReadStarts); Assert.Equal(2, binding.CloseCalls);
                Assert.NotNull(previous.ReservationRetirementReceipt);
                Assert.True(current.ReservationOriginalReturnsJoined); Assert.True(commands.CanResume);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.Equal("current unfinished", view.AmountText);
                await OriginalUiTaskSettlement.JoinAsync(null, retained); retained.Clear();

                commands.ResumeCommand.Execute(null); // Raw-only first Resume cannot acknowledge the two old descriptors.
                Assert.Equal(raw.AmountText, view.AmountText); Assert.Equal(raw.CachedAmount, view.Amount); Assert.Equal(raw.Note, view.Note);
                var keep = commands.KeepCommand.ExecuteAsync(null); retained.Add(keep); await keep;
                Assert.Same(current, commands.LastOwnedDraftOriginals); Assert.Equal(0, binding.ChangeReserves);
                Assert.Same(keptPayload, binding.Observe().Observation!.Record.ImmutablePayload);
                Assert.Equal(2, keptPayload.Submissions.Count);
                Assert.Equal(FormSubmissionDescription.Returned, keptPayload.Submissions[0].Description);
                Assert.Equal(FormSubmissionDescription.FailedUnknown, keptPayload.Submissions[1].Description);
                Assert.Contains("was not replaced", commands.Status, StringComparison.Ordinal);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
                Assert.Equal(raw.AmountText, view.AmountText); // Refusal leaves the current raw edit available.
                await OriginalUiTaskSettlement.JoinAsync(null, retained); retained.Clear();
                var thirdRead = commands.ReadCommand.ExecuteAsync(null); retained.Add(thirdRead); await thirdRead;
                var latest = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(commands.LastOwnedDraftOriginals);
                retained.AddRange([latest.Task, latest.ReservationUiFullTask, latest.ReservationUiBodyTask,
                    latest.ReservationObserver?.ActualObserverTask, latest.ReservationObserver?.ActualObserverBodyTask,
                    latest.ActionPostludeTask, latest.ActionPostludeBodyTask, latest.ActionCallerTask]);
                Assert.Equal(3, binding.ReadStarts); Assert.Equal(3, binding.CloseCalls);
                Assert.NotNull(current.ReservationRetirementReceipt); Assert.True(commands.CanResume);
                Assert.Same(keptPayload, binding.Observe().Observation!.Record.ImmutablePayload);
                Assert.Equal(1, scope.ChargedCustodyFrames);
                await OriginalUiTaskSettlement.JoinAsync(null, retained); retained.Clear();

                view.PropertyChanged += handler;
                commands.ResumeCommand.Execute(null); // Same latest owned read; no Apply/Save/template/default command.
                Assert.True(notified); Assert.Equal(nestedResume, nestedCalled);
                Assert.Equal(raw.AmountText, projectedText); Assert.Equal(raw.CachedAmount, projectedAmount);
                Assert.Equal(raw.Note, projectedNote); Assert.Null(view.LastOriginalActionCustody);
                if (departure is not null) await departure;
                Assert.Null(commands.FirstFailure); Assert.NotNull(commands.LastClosedOwnedInputReceipt);
                Assert.Equal(0, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
                Assert.Equal(0, transactionCalls); Assert.Equal(0, captureCalls); Assert.Equal(0, binding.ChangeReserves);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= handler;
                retained.Add(departure);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
                catch (Exception error) { first = error; }
                try { commands.Detach(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Fact]
    public async Task Owned_transaction_zero_history_keep_uses_actual_expected_change_body_and_close()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new RecoveryTestStores();
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var scope = new FormRecoveryRetentionScope(3, 1, stores);
            var view = new AddEditTransactionViewModel(null!, null!, null!, null!, TimeProvider.System, work,
                formRecoveryStores: stores, recoveryLockState: Unlocked(), recoveryRetentionScope: scope);
            view.AmountText = "raw edit to keep";
            var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
            Assert.NotNull(session); Assert.NotNull(borrow); Assert.True(session.TryReturnSnapshotBorrow(borrow, view, reader));
            var binding = stores.Binding<TransactionFormRawInput>(FormRecoveryKind.Transaction);
            binding.SetPayload(new(view.CaptureRawRecoveryInput() with { AmountText = "earlier raw" }, 1, 0, []));
            IObservedDocumentState<FormRecoveryPayload<TransactionFormRawInput>>? expected = null;
            binding.ReadBody = () => { var actual = binding.Observe(); expected = actual.Observation; return Task.FromResult(actual); };
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bodyRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closeRelease = new TaskCompletionSource<DocumentCloseDisposition>(TaskCreationOptions.RunContinuationsAsynchronously);
            DocumentChangeRequest<FormRecoveryPayload<TransactionFormRawInput>>? capturedRequest = null;
            Task<DocumentChangeOutcome<FormRecoveryPayload<TransactionFormRawInput>>>? producerBody = null;
            async Task<DocumentChangeOutcome<FormRecoveryPayload<TransactionFormRawInput>>> Change(DocumentChangeRequest<FormRecoveryPayload<TransactionFormRawInput>> request)
            { capturedRequest = request; entered.TrySetResult(); await bodyRelease.Task; return binding.PublishReplacement(request); }
            binding.ChangeBody = request => { var actual = Change(request); producerBody = actual; return actual; };
            binding.CloseBody = () =>
            {
                if (binding.ChangeStarts == 0) return Task.FromResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
                closing.TrySetResult(); return closeRelease.Task;
            };
            var commands = view.DraftRecovery; var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var read = commands.ReadCommand.ExecuteAsync(null); retained.Add(read); await read;
                var observed = Assert.IsAssignableFrom<IObservedDocumentState<FormRecoveryPayload<TransactionFormRawInput>>>(expected);
                Assert.True(commands.CanResume); Assert.Equal(1, scope.ChargedCustodyFrames);
                var keep = commands.KeepCommand.ExecuteAsync(null); retained.Add(keep);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); // Entry signal, never settlement evidence.
                var originals = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(commands.LastOwnedDraftOriginals);
                var full = Assert.IsAssignableFrom<Task<DocumentChangeOutcome<FormRecoveryPayload<TransactionFormRawInput>>>>(originals.Task);
                var ui = Assert.IsAssignableFrom<Task>(originals.ReservationUiFullTask);
                var postlude = Assert.IsAssignableFrom<Task>(originals.ActionPostludeTask);
                var observer = Assert.IsType<OriginalActionFullTaskObserver>(originals.ReservationObserver);
                retained.AddRange([full, ui, originals.ReservationUiBodyTask, postlude, originals.ActionPostludeBodyTask,
                    originals.ActionCallerTask, producerBody, observer.ActualObserverTask, observer.ActualObserverBodyTask]);
                var request = Assert.IsType<DocumentChangeRequest<FormRecoveryPayload<TransactionFormRawInput>>>(capturedRequest);
                Assert.Same(observed, request.Expected); Assert.Same(binding, request.Expected.OriginalIssuer);
                Assert.Same(binding.OriginalGeneration, request.Expected.OriginalGeneration);
                var payload = Assert.IsType<FormRecoveryPayload<TransactionFormRawInput>>(request.ImmutablePayload);
                Assert.Equal(DocumentChangeKind.Replace, request.Kind); Assert.Empty(payload.Submissions);
                Assert.Equal("raw edit to keep", payload.ImmutableRawInput.AmountText);
                Assert.Equal(1, binding.ChangeReserves); Assert.Equal(1, binding.ChangeStarts);
                Assert.False(full.IsCompleted); Assert.False(keep.IsCompleted); Assert.NotSame(producerBody, full);
                Assert.Same(ui, observer.ActualOriginalTask); Assert.Equal(2, scope.ChargedCustodyFrames);
                bodyRelease.TrySetResult(); await closing.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(1, binding.ChangeCloseCalls); Assert.True(producerBody!.IsCompletedSuccessfully);
                Assert.False(full.IsCompleted); Assert.False(ui.IsCompleted); Assert.False(postlude.IsCompleted); Assert.False(keep.IsCompleted);
                closeRelease.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
                await keep; var outcome = await full; await ui; await observer.ActualObserverTask!; await postlude;
                Assert.Equal(DocumentChangeDisposition.ReplacedVerified, outcome.Disposition);
                Assert.Same(observed, outcome.MatchedOriginal);
                var published = Assert.IsAssignableFrom<IObservedDocumentState<FormRecoveryPayload<TransactionFormRawInput>>>(outcome.PublishedAndVerified);
                Assert.Same(payload, published.Record.ImmutablePayload);
                Assert.Equal<long?>(observed.Record.Revision!.Value + 1, published.Record.Revision);
                Assert.Same(payload, binding.Observe().Observation!.Record.ImmutablePayload);
                Assert.True(originals.ReservationOriginalReturnsJoined); Assert.Contains("Draft kept", commands.Status, StringComparison.Ordinal);
                Assert.Equal(0, scope.AcknowledgedHistoryCount); Assert.False(commands.CanResume);
            }
            catch (Exception error) { first = error; }
            finally
            {
                bodyRelease.TrySetResult(); closeRelease.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
                retained.Add(producerBody);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
                catch (Exception error) { first = error; }
                try { commands.Detach(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
            Assert.Equal(0, scope.ChargedCustodyFrames); Assert.NotNull(commands.LastClosedOwnedInputReceipt);
        });
    }

    [Fact]
    public async Task Actual_editor_codecs_cover_five_empty_slots_and_all_seven_finance_contexts()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var account = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: Unlocked());
            var budget = new AddEditBudgetViewModel(null!, null!, TimeProvider.System, work, formRecoveryStores: stores, recoveryLockState: Unlocked());
            var goal = new AddEditGoalViewModel(null!, null!, TimeProvider.System, work, formRecoveryStores: stores, recoveryLockState: Unlocked());
            var transaction = new AddEditTransactionViewModel(null!, null!, null!, null!, TimeProvider.System, work,
                formRecoveryStores: stores, recoveryLockState: Unlocked());
            var fx = new LiveExchangeRateSettingsViewModel(null!, null!, appLock: Unlocked(), formRecoveryStores: stores);
            CheckCodec(stores, account.CaptureRawRecoverySnapshot(), FormRecoveryKind.Account);
            CheckCodec(stores, budget.CaptureRawRecoverySnapshot(), FormRecoveryKind.Budget);
            CheckCodec(stores, goal.CaptureRawRecoverySnapshot(), FormRecoveryKind.Goal);
            CheckCodec(stores, transaction.CaptureRawRecoverySnapshot(), FormRecoveryKind.Transaction);
            CheckCodec(stores, fx.CaptureRawRecoverySnapshot(), FormRecoveryKind.Fx);
            foreach (var feature in FinanceContexts)
            {
                var finance = new FinanceFeatureViewModel(feature, null!, null!, null!, work, formRecoveryStores: stores, recoveryLockState: Unlocked());
                CheckCodec(stores, finance.CaptureRawRecoverySnapshot(), FormRecoveryKind.Finance, feature);
            }
            // Gateway's real fixture independently supplies the sixth empty-context slot.
            Assert.Equal(12, stores.Slots.Count);
            Assert.Equal(0, stores.ReadStarts);
            Assert.Equal(0, stores.ChangeReserves);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Goal_codec_roundtrips_invalid_whitespace_opaque_metadata_and_descriptive_history()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = new AddEditGoalViewModel(null!, null!, TimeProvider.System, work, formRecoveryStores: stores, recoveryLockState: Unlocked());
            view.CaptureRawRecoverySnapshot();
            var codec = stores.Codec<GoalFormRawInput>(FormRecoveryKind.Goal);
            var raw = view.CaptureRawRecoveryInput() with
            {
                Name = " \t unfinished λ \r\n",
                TargetAmountText = " 1..2 + ",
                CachedTargetAmount = 47.25m,
                ManualSavedAmountText = "\t--",
                CachedManualSavedAmount = 9m,
                TemplateKey = "opaque/future:κ",
                TemplateDisplayName = "  Old label\n",
                TemplateIconKey = "private:opaque",
                IconKey = "unrecognised icon"
            };
            var payload = Payload(raw);
            var bytes = codec.Encode(payload);
            var restored = codec.Decode(bytes);
            Assert.Equal(raw, restored.ImmutableRawInput);
            Assert.Equal(raw, Assert.Single(restored.Submissions).ImmutableInput);
            Assert.Equal(FormSubmissionDescription.FailedUnknown, restored.Submissions[0].Description);
            Assert.Equal(bytes, codec.Encode(restored));
            // Accepted format is canonical, complete and unambiguous, not tolerant import.
            var json = Encoding.UTF8.GetString(bytes);
            Assert.Throws<JsonException>(() => codec.Decode(Encoding.UTF8.GetBytes(json.Insert(1, "\"unrecognised\":0,"))));
            Assert.Throws<JsonException>(() => codec.Decode(Encoding.UTF8.GetBytes(json + " ")));
            Assert.Throws<JsonException>(() => codec.Decode(Encoding.UTF8.GetBytes(json.Replace("\"historicalInputVersion\":7",
                "\"historicalInputVersion\":7,\"historicalInputVersion\":7", StringComparison.Ordinal))));
            Assert.Equal(0, stores.ReadStarts);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Transaction_codec_keeps_all_collection_text_and_independent_cached_values()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = Transaction(work, stores);
            view.CaptureRawRecoverySnapshot();
            var raw = view.CaptureRawRecoveryInput() with
            {
                AmountText = " \t1/ + ",
                CachedAmount = 31.75m,
                TransactionDateText = " 31/unknown ",
                Note = "\r\nopaque λ",
                CalculatorContext = " 1+",
                TemplateName = "unregistered template",
                SelectedTags = ImmutableArray.Create("  tag  ", "λ", ""),
                SplitAllocations = ImmutableArray.Create(new TransactionSplitRawInput(0, null, " 2.. ", 17m))
            };
            var codec = stores.Codec<TransactionFormRawInput>(FormRecoveryKind.Transaction);
            var restored = codec.Decode(codec.Encode(Payload(raw))).ImmutableRawInput;
            Assert.Equal(raw.AmountText, restored.AmountText);
            Assert.Equal(raw.CachedAmount, restored.CachedAmount);
            Assert.Equal(raw.TransactionDateText, restored.TransactionDateText);
            Assert.Equal(raw.Note, restored.Note);
            Assert.Equal(raw.CalculatorContext, restored.CalculatorContext);
            Assert.Equal(raw.TemplateName, restored.TemplateName);
            Assert.Equal(raw.SelectedTags.ToArray(), restored.SelectedTags.ToArray());
            Assert.Equal(raw.SplitAllocations.ToArray(), restored.SplitAllocations.ToArray());
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Complete_envelope_limit_refuses_without_truncating_or_changing_current_editor_input()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: Unlocked());
            view.CaptureRawRecoverySnapshot();
            var oversized = new string('x', FormRecoveryLimits.MaximumEnvelopeBytes);
            view.Name = oversized;
            var raw = view.CaptureRawRecoveryInput();
            Assert.Throws<JsonException>(() => stores.Codec<AccountFormRawInput>(FormRecoveryKind.Account).Encode(Payload(raw)));
            Assert.Same(oversized, view.Name); Assert.Equal(oversized.Length, view.CaptureRawRecoveryInput().Name!.Length);
            Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Finance_unavailable_row_refuses_whole_resume_without_creating_a_domain_row_or_losing_the_kept_payload()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = new FinanceFeatureViewModel(FeatureIds.Emis, null!, null!, null!, work, formRecoveryStores: stores, recoveryLockState: Unlocked());
            var row = new FeatureRowViewModel("old row", "old metadata", "invalid amount", Guid.NewGuid())
            { LoanPrepaymentAmountText = " 1.. + ", LoanPrepaymentNoteText = "\tunfinished λ" };
            view.Rows.Add(row);
            var unavailable = view.CaptureRawRecoveryInput();
            view.Rows.Clear(); view.NameText = "current";
            view.CaptureRawRecoverySnapshot();
            var codec = stores.Codec<FinanceFormRawInput>(FormRecoveryKind.Finance, FeatureIds.Emis);
            var before = codec.Encode(Payload(view.CaptureRawRecoveryInput()));
            stores.Binding<FinanceFormRawInput>(FormRecoveryKind.Finance, FeatureIds.Emis).SetPayload(Payload(unavailable));
            var commands = view.DraftRecovery;
            await commands.ReadCommand.ExecuteAsync(null);
            commands.ResumeCommand.Execute(null);
            Assert.Empty(view.Rows); Assert.Equal("current", view.NameText);
            Assert.Equal(before, codec.Encode(Payload(view.CaptureRawRecoveryInput())));
            var retained = Assert.Single(commands.ObservedPayload!.ImmutableRawInput.Rows);
            Assert.Equal(row.Id, retained.Id); Assert.Equal(" 1.. + ", retained.LoanPrepaymentAmountText);
            Assert.Equal("\tunfinished λ", retained.LoanPrepaymentNoteText);
            Assert.Equal(0, stores.ChangeReserves); Assert.Null(view.LastOriginalMutationAction);
            Assert.Contains("unavailable", commands.Status);
        }
        finally { await work.CloseAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Finance_resume_uses_recovered_destination_source_choices_and_preserves_explicit_null_source(bool noSource)
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = new FinanceFeatureViewModel(FeatureIds.RecurringSavings, null!, null!, null!, work,
                formRecoveryStores: stores, recoveryLockState: Unlocked());
            var first = new AccountChoice(Guid.NewGuid(), "first loaded INR account", 71m, Currency.INR);
            var second = new AccountChoice(Guid.NewGuid(), "second loaded INR account", 83m, Currency.INR);
            var foreignCurrency = new AccountChoice(Guid.NewGuid(), "loaded USD account", 97m, Currency.USD);
            view.AccountChoices.Add(first); view.AccountChoices.Add(second); view.AccountChoices.Add(foreignCurrency);
            view.SelectedAccount = first; view.SelectedSourceAccount = second;
            Assert.DoesNotContain(view.SourceAccountChoices, account => account.Id == first.Id);
            view.CaptureRawRecoverySnapshot();
            var captured = view.CaptureRawRecoveryInput();
            var kept = new FinanceFormRawInput(captured.Main with
            {
                NameText = "  resumed unfinished saving  ",
                SelectedAccountId = second.Id,
                SelectedAccountCurrency = second.Currency,
                SelectedSourceAccountId = noSource ? null : first.Id
            }, captured.Rows);
            stores.Binding<FinanceFormRawInput>(FormRecoveryKind.Finance, FeatureIds.RecurringSavings).SetPayload(Payload(kept));
            var commands = view.DraftRecovery;
            await commands.ReadCommand.ExecuteAsync(null);
            Assert.Same(first, view.SelectedAccount); Assert.Same(second, view.SelectedSourceAccount);
            commands.ResumeCommand.Execute(null);
            Assert.Same(second, view.SelectedAccount);
            if (noSource) Assert.Null(view.SelectedSourceAccount); else Assert.Same(first, view.SelectedSourceAccount);
            Assert.Same(first, Assert.Single(view.SourceAccountChoices));
            Assert.DoesNotContain(view.SourceAccountChoices, account => account.Id == second.Id || account.Id == foreignCurrency.Id);
            Assert.Equal("  resumed unfinished saving  ", view.NameText);
            Assert.False(view.IsEditing); Assert.Null(view.LastOriginalMutationAction);
            Assert.Equal(0, stores.ChangeReserves);
            Assert.Contains("Nothing was applied", commands.Status);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Fx_resume_keeps_newly_typed_live_secret_and_current_privacy_marker_untouched()
    {
        var stores = new RecoveryTestStores();
        var view = new LiveExchangeRateSettingsViewModel(null!, null!, appLock: Unlocked(), formRecoveryStores: stores);
        view.CaptureRawRecoverySnapshot();
        stores.Binding<FxFormRawInput>(FormRecoveryKind.Fx).SetPayload(Payload(new FxFormRawInput(true, true, true)));
        var commands = view.DraftRecovery;
        await commands.ReadCommand.ExecuteAsync(null);
        view.ApiKeyDraft = "newly typed private key";
        commands.ResumeCommand.Execute(null);
        Assert.True(view.IsLiveEnabled);
        Assert.Equal("newly typed private key", view.ApiKeyDraft);
        Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
        Assert.Null(view.CurrentOriginalAction); Assert.Equal(0, stores.ChangeReserves);
        var bytes = stores.Codec<FxFormRawInput>(FormRecoveryKind.Fx).Encode(Payload(view.CaptureRawRecoveryInput()));
        Assert.DoesNotContain("private key", Encoding.UTF8.GetString(bytes));
        await view.OnNavigatedFromAsync();
    }

    [Fact]
    public async Task Lock_after_read_refuses_memory_resume_without_requesting_another_storage_operation()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var state = new AppLockState(TimeProvider.System); state.Configure(true); state.Unlock();
        try
        {
            var view = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: state) { Name = "current" };
            view.CaptureRawRecoverySnapshot();
            stores.Binding<AccountFormRawInput>(FormRecoveryKind.Account)
                .SetPayload(Payload(view.CaptureRawRecoveryInput() with { Name = "stored" }));
            var commands = view.DraftRecovery;
            await commands.ReadCommand.ExecuteAsync(null);
            state.Lock();
            commands.ResumeCommand.Execute(null);
            Assert.Equal("current", view.Name);
            Assert.Equal(1, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves);
            Assert.NotNull(commands.ObservedPayload);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Explicit_resume_projects_raw_only_and_never_replays_historical_submission_or_saved_flags()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = Transaction(work, stores);
            view.AmountText = "current unfinished";
            view.CaptureRawRecoverySnapshot();
            var raw = view.CaptureRawRecoveryInput() with
            { AmountText = " kept invalid 1.. ", CachedAmount = 83m, IsSaving = true, IsRecordSaved = true, IsConfirming = true };
            stores.Binding<TransactionFormRawInput>(FormRecoveryKind.Transaction).SetPayload(Payload(raw));
            var commands = view.DraftRecovery;
            await commands.ReadCommand.ExecuteAsync(null);
            Assert.Equal("current unfinished", view.AmountText); // Read merely offers the draft.
            Assert.Null(view.LastOriginalAction);
            commands.ResumeCommand.Execute(null);
            Assert.Equal(raw.AmountText, view.AmountText);
            Assert.Equal(83m, view.Amount);
            Assert.False(view.IsSaving); Assert.False(view.IsRecordSaved); Assert.False(view.IsConfirming);
            Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, stores.ChangeReserves);
            Assert.Equal(FormSubmissionDescription.FailedUnknown, Assert.Single(commands.ObservedPayload!.Submissions).Description);
            Assert.Contains("Nothing was applied", commands.Status);
        }
        finally { await work.CloseAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mismatching_edit_identity_or_missing_reference_refuses_resume_without_partial_mutation(bool missingReference)
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        try
        {
            var view = Transaction(work, stores);
            view.AmountText = "  current invalid "; view.Note = "current note";
            view.CaptureRawRecoverySnapshot();
            var before = view.CaptureRawRecoveryInput();
            var id = Guid.NewGuid();
            var raw = missingReference
                ? before with
                {
                    AmountText = "stored",
                    SelectedAccountId = id,
                    SelectedAccount = new TransactionAccountRawInput(id, "historical unavailable", 99m, Currency.INR)
                }
                : before with { AmountText = "stored", EditingId = id };
            stores.Binding<TransactionFormRawInput>(FormRecoveryKind.Transaction).SetPayload(Payload(raw));
            var commands = view.DraftRecovery;
            await commands.ReadCommand.ExecuteAsync(null);
            commands.ResumeCommand.Execute(null);
            var codec = stores.Codec<TransactionFormRawInput>(FormRecoveryKind.Transaction);
            Assert.Equal(codec.Encode(Payload(before)), codec.Encode(Payload(view.CaptureRawRecoveryInput())));
            Assert.Same(raw, commands.ObservedPayload!.ImmutableRawInput);
            Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, stores.ChangeReserves);
            Assert.Contains("unavailable", commands.Status);
        }
        finally { await work.CloseAsync(); }
    }

    [Fact]
    public async Task Edits_during_read_and_original_close_make_completion_noncurrent_without_overwriting_new_input()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var body = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var close = new TaskCompletionSource<DocumentCloseDisposition>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? command = null;
        try
        {
            var view = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: Unlocked()) { Name = "original" };
            var snapshot = view.CaptureRawRecoverySnapshot();
            var binding = stores.Binding<AccountFormRawInput>(FormRecoveryKind.Account);
            binding.SetPayload(Payload(snapshot.ImmutablePayload.ImmutableRawInput with { Name = "stored" }));
            binding.ReadBody = async () => { await body.Task; return binding.Observe(); };
            binding.CloseBody = () => { closing.TrySetResult(); return close.Task; };
            var commands = view.DraftRecovery;
            command = commands.ReadCommand.ExecuteAsync(null);
            var original = commands.LastOriginalTask;
            var frame = Assert.IsType<FormRecoverySession<AccountFormRawInput>.Reservation<DocumentReadOutcome<FormRecoveryPayload<AccountFormRawInput>>>>(commands.LastOriginalReservation);
            Assert.Same(original, frame.ActualFullTask);
            Assert.Same(original, frame.OriginalOperation!.StartAsync());
            body.TrySetResult(); await closing.Task;
            Assert.False(original!.IsCompleted); Assert.False(command.IsCompleted);
            view.Name = "new edit while original close is held";
            close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
            await command;
            commands.ResumeCommand.Execute(null);
            Assert.Equal("new edit while original close is held", view.Name);
            Assert.Equal(1, binding.ReadStarts); Assert.Equal(1, binding.CloseCalls);
            Assert.Same(original, commands.LastOriginalTask);
            Assert.Same(frame, commands.LastOriginalReservation);
            Assert.NotSame(snapshot, view.CurrentRawRecovery);
            Assert.False(commands.CanResume);
        }
        finally
        {
            body.TrySetResult(); close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
            if (command is not null) await command;
            await work.CloseAsync();
        }
    }


    // SOURCE ONLY: the actual common document owner may fault after a separately
    // returned clean managed close. This is not a Sqlite/native failure claim.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Failed_or_child_cancelled_read_with_clean_close_retains_detached_original_custody(
        bool detachBeforeFailure, bool cancelBody)
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var body = new TaskCompletionSource<DocumentReadOutcome<FormRecoveryPayload<AccountFormRawInput>>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var originalFailure = new InvalidOperationException("The original managed read failed.");
        Task? command = null;
        try
        {
            var view = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: Unlocked());
            view.CaptureRawRecoverySnapshot();
            var binding = stores.Binding<AccountFormRawInput>(FormRecoveryKind.Account);
            binding.ReadBody = () => body.Task;
            var commands = view.DraftRecovery;
            command = commands.ReadCommand.ExecuteAsync(null);
            var original = Assert.IsAssignableFrom<Task>(commands.LastOriginalTask);
            var frame = Assert.IsType<FormRecoverySession<AccountFormRawInput>.Reservation<DocumentReadOutcome<FormRecoveryPayload<AccountFormRawInput>>>>(
                commands.LastOriginalReservation);
            Assert.Same(original, frame.ActualFullTask);
            Assert.Same(original, frame.OriginalOperation!.StartAsync());
            Assert.False(original.IsCompleted);
            if (detachBeforeFailure)
            {
                await view.OnNavigatedFromAsync();
                Assert.True(commands.HasDetachedOriginalCustody);
            }
            if (cancelBody)
            {
                cancellation.Cancel();
                Assert.True(body.TrySetCanceled(cancellation.Token));
            }
            else Assert.True(body.TrySetException(originalFailure));
            await command;

            // The common owner wraps the failed/cancelled child in a FAULTED
            // encompassing operation; do not invent a Cancelled outer Task.
            Assert.True(original.IsFaulted);
            Assert.False(original.IsCanceled);
            var evidence = frame.OriginalOperation!.Evidence;
            Assert.Equal(DocumentCloseDisposition.OriginalManagedSequenceReturned, evidence.CloseDisposition);
            Assert.Contains(evidence.Failures, failure => failure.Kind == DocumentFailureKind.Producer);
            Assert.DoesNotContain(evidence.Failures, failure => failure.Kind == DocumentFailureKind.Cleanup);
            if (cancelBody)
                Assert.Same(body.Task, Assert.IsType<TaskCanceledException>(evidence.FirstFailure).Task);
            else Assert.Same(originalFailure, evidence.FirstFailure);
            Assert.Same(evidence, Assert.IsType<DocumentOperationFailureException>(commands.FirstFailure).Evidence);
            if (!detachBeforeFailure)
            {
                Assert.False(commands.HasDetachedOriginalCustody);
                await view.OnNavigatedFromAsync();
            }
            Assert.True(commands.HasDetachedOriginalCustody);
            Assert.Same(original, commands.LastOriginalTask);
            Assert.Same(frame, commands.LastOriginalReservation);
            Assert.Null(view.CurrentRawRecovery);
            Assert.False(commands.CanResume);
            Assert.Equal(1, binding.ReadStarts);
            Assert.Equal(1, binding.CloseCalls);
        }
        finally
        {
            body.TrySetCanceled(); // Settle the genuinely owned child on every assertion/setup failure.
            try { if (command is not null) await command; }
            finally { await work.CloseAsync(); }
            // No test reset/ACK: the unresolved failed memory graph remains intentionally retained.
        }
    }

    [Fact]
    public async Task Inspect_version_exhaustion_after_successful_read_and_clean_close_retains_that_work()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        FormRecoveryActions<AccountFormRawInput>? commands = null;
        Task? firstCommand = null, secondCommand = null;
        try
        {
            var view = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: Unlocked());
            var raw = view.CaptureRawRecoveryInput();
            var store = stores.Create(new FormRecoverySlot(FormRecoveryKind.Account, string.Empty), FormRecoveryCodecs.Account);
            var session = new FormRecoverySession<AccountFormRawInput>(view, raw, store, maximumVersion: 1);
            commands = new FormRecoveryActions<AccountFormRawInput>(
                () => raw, incoming => { session.AcceptInput(incoming); return session; }, () => session,
                () => true, _ => false, _ => throw new InvalidOperationException("Read must not project a draft."),
                FormRecoveryCodecs.Account.EncodeRaw, () => Guid.NewGuid().ToString("N"));
            var binding = stores.Binding<AccountFormRawInput>(FormRecoveryKind.Account);
            firstCommand = commands.ReadCommand.ExecuteAsync(null);
            await firstCommand;
            Assert.Null(commands.FirstFailure);
            Assert.Contains("No active kept draft", commands.Status); // First actual observation advanced0 to1.
            Assert.True(commands.LastOriginalTask!.IsCompletedSuccessfully);

            secondCommand = commands.ReadCommand.ExecuteAsync(null);
            await secondCommand;
            var original = Assert.IsAssignableFrom<Task>(commands.LastOriginalTask);
            var frame = Assert.IsType<FormRecoverySession<AccountFormRawInput>.Reservation<DocumentReadOutcome<FormRecoveryPayload<AccountFormRawInput>>>>(
                commands.LastOriginalReservation);
            Assert.Same(original, frame.ActualFullTask);
            Assert.True(original.IsCompletedSuccessfully);
            var evidence = frame.OriginalOperation!.Evidence;
            Assert.Null(evidence.FirstFailure);
            Assert.Empty(evidence.Failures);
            Assert.Equal(DocumentCloseDisposition.OriginalManagedSequenceReturned, evidence.CloseDisposition);
            var failure = Assert.IsType<FormRecoverySession<AccountFormRawInput>.ReservationFailureException>(commands.FirstFailure);
            Assert.Same(frame, failure.OriginalFrame);
            var rawFailure = Assert.IsType<InvalidOperationException>(failure.LatestError);
            Assert.Contains("version is exhausted", rawFailure.Message);
            Assert.Same(rawFailure, frame.FirstFailure);
            Assert.False(commands.HasDetachedOriginalCustody);
            commands.Detach();
            Assert.True(commands.HasDetachedOriginalCustody);
            Assert.Same(original, commands.LastOriginalTask);
            Assert.Same(frame, commands.LastOriginalReservation);
            Assert.False(commands.CanResume);
            Assert.Equal(2, binding.ReadStarts);
            Assert.Equal(2, binding.CloseCalls);
        }
        finally
        {
            try
            {
                try { if (firstCommand is not null) await firstCommand; }
                finally { if (secondCommand is not null) await secondCommand; }
            }
            finally
            {
                try { commands?.Detach(); }
                finally { await work.CloseAsync(); }
            }
        }
    }

    [Fact]
    public async Task Detach_retains_same_original_task_and_session_until_held_close_returns_without_publishing()
    {
        var stores = new RecoveryTestStores();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var close = new TaskCompletionSource<DocumentCloseDisposition>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? command = null;
        try
        {
            var view = new AddEditAccountViewModel(null!, null!, work, stores, recoveryLockState: Unlocked());
            var snapshot = view.CaptureRawRecoverySnapshot();
            var binding = stores.Binding<AccountFormRawInput>(FormRecoveryKind.Account);
            binding.CloseBody = () => { closing.TrySetResult(); return close.Task; };
            var commands = view.DraftRecovery;
            command = commands.ReadCommand.ExecuteAsync(null); await closing.Task;
            var original = commands.LastOriginalTask;
            var frame = Assert.IsType<FormRecoverySession<AccountFormRawInput>.Reservation<DocumentReadOutcome<FormRecoveryPayload<AccountFormRawInput>>>>(commands.LastOriginalReservation);
            await view.OnNavigatedFromAsync();
            Assert.Null(view.CurrentRawRecovery);
            Assert.True(commands.HasDetachedOriginalCustody);
            Assert.False(original!.IsCompleted); Assert.False(command.IsCompleted);
            Assert.Same(snapshot.OriginalSession, frame.Snapshot.OriginalSession);
            close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned); await command;
            Assert.False(commands.HasDetachedOriginalCustody); // Normal returned result remains unchanged.
            Assert.Same(original, commands.LastOriginalTask); Assert.Same(frame, commands.LastOriginalReservation);
            Assert.Null(commands.ObservedPayload); Assert.False(commands.CanResume);
            Assert.Equal(1, binding.CloseCalls);
        }
        finally
        {
            close.TrySetResult(DocumentCloseDisposition.OriginalManagedSequenceReturned);
            if (command is not null) await command;
            await work.CloseAsync();
        }
    }

    private static AddEditTransactionViewModel Transaction(IAppWorkLifetime work, RecoveryTestStores stores)
        => new(null!, null!, null!, null!, TimeProvider.System, work, formRecoveryStores: stores, recoveryLockState: Unlocked());

    private static IAppLockState Unlocked()
    {
        var state = new AppLockState(TimeProvider.System);
        state.Configure(false);
        return state;
    }

    internal static readonly string[] FinanceContexts = [FeatureIds.Income, FeatureIds.Emis, FeatureIds.Subscriptions,
        FeatureIds.RecurringExpenses, FeatureIds.RecurringInvestments, FeatureIds.RecurringSavings, FeatureIds.AccountFunding];

    internal static FormRecoveryPayload<T> Payload<T>(T raw) where T : class
        => new(raw, 7, 3, [new(raw, 4, 2, FormSubmissionDescription.FailedUnknown)]);

    private static void CheckCodec<T>(RecoveryTestStores stores, FormRecoverySnapshot<T> snapshot,
        FormRecoveryKind kind, string context = "") where T : class
    {
        var codec = stores.Codec<T>(kind, context);
        Assert.Equal(kind, codec.Kind); Assert.Equal(context, codec.Context); Assert.Equal(1, codec.FormatVersion);
        var bytes = codec.Encode(snapshot.ImmutablePayload);
        Assert.Equal(bytes, codec.Encode(codec.Decode(bytes)));
    }
}

/// <summary>Managed synthetic UI double. It supplies no database/native admission.</summary>
internal sealed class RecoveryTestStores : IFormRecoveryStoreFactory
{
    private readonly Dictionary<FormRecoverySlot, object> _codecs = [];
    private readonly Dictionary<FormRecoverySlot, object> _bindings = [];
    public IReadOnlyCollection<FormRecoverySlot> Slots => _codecs.Keys;
    public int ReadStarts => _bindings.Values.Cast<IReadCount>().Sum(value => value.ReadStarts);
    public int ChangeReserves => _bindings.Values.Cast<IReadCount>().Sum(value => value.ChangeReserves);
    public string CreateRecordIdentity() => Guid.NewGuid().ToString("N");

    public IConditionalDocumentStore<FormRecoveryPayload<T>> Create<T>(FormRecoverySlot slot, IFormRecoveryPayloadCodec<T> codec) where T : class
    {
        Assert.Equal(slot.Kind, codec.Kind); Assert.Equal(slot.Context, codec.Context);
        _codecs.Add(slot, codec);
        var binding = new ReadBinding<T>(); _bindings.Add(slot, binding);
        return new OwnedConditionalDocumentStore<FormRecoveryPayload<T>>(binding);
    }

    internal IFormRecoveryPayloadCodec<T> Codec<T>(FormRecoveryKind kind, string context = "") where T : class
        => Assert.IsAssignableFrom<IFormRecoveryPayloadCodec<T>>(_codecs[new(kind, context)]);
    internal ReadBinding<T> Binding<T>(FormRecoveryKind kind, string context = "") where T : class
        => Assert.IsType<ReadBinding<T>>(_bindings[new(kind, context)]);

    private interface IReadCount { int ReadStarts { get; } int ChangeReserves { get; } }
    internal sealed class ReadBinding<T> : IOriginalConditionalDocumentBinding<FormRecoveryPayload<T>>, IReadCount where T : class
    {
        private DocumentRecord<FormRecoveryPayload<T>> _record = new(VersionedDocumentState.Absent, null, null, null);
        public object OriginalGeneration { get; } = new();
        public int ReadStarts { get; private set; }
        public int ChangeReserves { get; private set; }
        public int CloseCalls { get; private set; }
        internal Func<Task<DocumentReadOutcome<FormRecoveryPayload<T>>>>? ReadBody;
        internal Func<Task<DocumentCloseDisposition>>? CloseBody;
        internal Func<DocumentChangeRequest<FormRecoveryPayload<T>>, Task<DocumentChangeOutcome<FormRecoveryPayload<T>>>>? ChangeBody;
        internal int ChangeStarts { get; private set; }
        internal int ChangeCloseCalls { get; private set; }
        internal void SetPayload(FormRecoveryPayload<T> payload) => _record = new(VersionedDocumentState.Active, "synthetic-record", 1, payload);
        internal DocumentReadOutcome<FormRecoveryPayload<T>> Observe() => new(DocumentReadDisposition.Observed, new Observation(this, _record), null);
        public DocumentRefusal? RefuseBeforeProducer(object generation, IObservedDocumentState<FormRecoveryPayload<T>>? expected) => null;
        public FormRecoveryPayload<T> CaptureImmutablePayload(FormRecoveryPayload<T> raw) => raw; // Test inputs are immutable records/copies.
        public IOriginalDocumentProducer<DocumentReadOutcome<FormRecoveryPayload<T>>> ReserveOriginalRead(object generation) => new ReadProducer(this);
        public IOriginalDocumentProducer<DocumentChangeOutcome<FormRecoveryPayload<T>>> ReserveOriginalChange(object generation,
            DocumentChangeRequest<FormRecoveryPayload<T>> request)
        {
            ChangeReserves++;
            if (ChangeBody is null) throw new InvalidOperationException("Resume must not publish or retire a document.");
            return new ChangeProducer(this, request);
        }
        internal DocumentChangeOutcome<FormRecoveryPayload<T>> PublishReplacement(DocumentChangeRequest<FormRecoveryPayload<T>> request)
        {
            if (request.Kind != DocumentChangeKind.Replace || !ReferenceEquals(request.Expected.OriginalIssuer, this) ||
                !ReferenceEquals(request.Expected.OriginalGeneration, OriginalGeneration) ||
                !ReferenceEquals(request.Expected.Record, _record))
                throw new InvalidOperationException("Synthetic replacement requires this exact original observation.");
            var matched = request.Expected;
            _record = new(VersionedDocumentState.Active, request.RecordIdentity,
                checked((_record.Revision ?? 0) + 1), request.ImmutablePayload);
            return new(DocumentChangeDisposition.ReplacedVerified, matched, new Observation(this, _record), null);
        }
        private sealed class ChangeProducer(ReadBinding<T> owner, DocumentChangeRequest<FormRecoveryPayload<T>> request)
            : IOriginalDocumentProducer<DocumentChangeOutcome<FormRecoveryPayload<T>>>
        {
            public Task<DocumentChangeOutcome<FormRecoveryPayload<T>>> StartAsync(
                IDocumentOperationRecorder<DocumentChangeOutcome<FormRecoveryPayload<T>>> recorder, CancellationToken ct)
            { owner.ChangeStarts++; return owner.ChangeBody!(request); }
            public Task<DocumentCloseDisposition> CloseOnceAsync()
            { owner.ChangeCloseCalls++; return owner.CloseBody?.Invoke() ?? Task.FromResult(DocumentCloseDisposition.OriginalManagedSequenceReturned); }
        }
        private sealed record Observation(ReadBinding<T> Owner, DocumentRecord<FormRecoveryPayload<T>> Record) : IObservedDocumentState<FormRecoveryPayload<T>>
        { public object OriginalIssuer => Owner; public object OriginalGeneration => Owner.OriginalGeneration; }
        private sealed class ReadProducer(ReadBinding<T> owner) : IOriginalDocumentProducer<DocumentReadOutcome<FormRecoveryPayload<T>>>
        {
            public Task<DocumentReadOutcome<FormRecoveryPayload<T>>> StartAsync(IDocumentOperationRecorder<DocumentReadOutcome<FormRecoveryPayload<T>>> recorder, CancellationToken ct)
            { owner.ReadStarts++; return owner.ReadBody?.Invoke() ?? Task.FromResult(owner.Observe()); }
            public Task<DocumentCloseDisposition> CloseOnceAsync()
            { owner.CloseCalls++; return owner.CloseBody?.Invoke() ?? Task.FromResult(DocumentCloseDisposition.OriginalManagedSequenceReturned); }
        }
    }
}

// Same outer factory identity across transient owners; each actual Create keeps its own
// real binding/generation. Existing RecoveryTestStores duplicate-slot behavior is unchanged.
internal sealed class OwnedEditorTestStores : IFormRecoveryStoreFactory
{
    internal List<RecoveryTestStores> Receivers { get; } = [];
    internal List<object> ReturnedStores { get; } = [];
    public IConditionalDocumentStore<FormRecoveryPayload<T>> Create<T>(FormRecoverySlot slot,
        IFormRecoveryPayloadCodec<T> codec) where T : class
    {
        var original = new RecoveryTestStores(); Receivers.Add(original);
        var returned = original.Create(slot, codec); ReturnedStores.Add(returned); return returned;
    }
    public string CreateRecordIdentity() => Guid.NewGuid().ToString("N");
}

// A real AppWork receiver invokes the genuine producer, then the interface call
// throws before its Task return. The test retains both actual underlying handles.
internal sealed class OriginalPostludePrefixThrowWork(IAppWorkLifetime original, Exception beforeTask) : IAppWorkLifetime
{
    internal Task? ActualBody { get; private set; }
    internal Task? ActualEnvelope { get; private set; }
    public bool IsClosing => original.IsClosing;
    public CancellationToken Stopping => original.Stopping;
    public Task RunAsync(Func<CancellationToken, Task> producer, CancellationToken ct = default)
    {
        ActualEnvelope = original.RunAsync(token =>
        { var actual = producer(token); ActualBody = actual; return actual; }, ct);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(beforeTask).Throw();
        throw new InvalidOperationException("Unreachable original prefix.");
    }
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> producer, CancellationToken ct = default)
        => original.RunAsync(producer, ct);
    public Task CloseAdmission() => original.CloseAdmission();
    public Task RequestStop() => original.RequestStop();
    public Task CloseAsync() => original.CloseAsync();
}

// Transparent actual-receiver observation for source37/51/52/53 only; no replacement Tasks.
internal sealed class NextThreeWorkCapture(IAppWorkLifetime original) : IAppWorkLifetime
{
    internal List<Task> Returned { get; } = [];
    internal List<Task> Bodies { get; } = [];
    internal Action<int, Task>? AfterReturn;
    public bool IsClosing => original.IsClosing;
    public CancellationToken Stopping => original.Stopping;
    public Task RunAsync(Func<CancellationToken, Task> producer, CancellationToken ct = default)
    {
        var actual = original.RunAsync(token => { var body = producer(token); Bodies.Add(body); return body; }, ct);
        Returned.Add(actual); AfterReturn?.Invoke(Returned.Count, actual); return actual;
    }
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> producer, CancellationToken ct = default)
    {
        var actual = original.RunAsync<T>(token => { var body = producer(token); Bodies.Add(body); return body; }, ct);
        Returned.Add(actual); AfterReturn?.Invoke(Returned.Count, actual); return actual;
    }
    public Task CloseAdmission() => original.CloseAdmission();
    public Task RequestStop() => original.RequestStop();
    public Task CloseAsync() => original.CloseAsync();
}

internal static class NextThreeOriginalTasks
{
    internal static Task?[] Handles<T>(FormRecoveryActions<T>.OriginalWork? original) where T : class
        => original is null ? [] : [original.ActionFullTask, original.ActionBodyTask, original.ActionDomainTask,
            original.ActionDefaultTask, original.ActionPostludeTask, original.ActionPostludeBodyTask,
            original.ActionCallerTask, original.ActionDecisionTask, original.ActionTailTask, original.ActionTailBodyTask,
            original.ActionFinalizationTask, original.ActionObserver?.ActualOriginalTask,
            original.ActionObserver?.ActualObserverBodyTask, original.ActionObserver?.ActualObserverTask,
            .. original.ActionAdditionalReturns.Select(operand => operand.Actual)];

    internal static void AssertRawLeaves(Exception actual, params Exception[] expected)
    {
        if (actual is AggregateException aggregate)
        {
            Assert.NotEmpty(aggregate.InnerExceptions);
            foreach (var child in aggregate.InnerExceptions) AssertRawLeaves(child, expected);
        }
        else Assert.Contains(expected, candidate => ReferenceEquals(candidate, actual));
    }

    internal static async Task JoinAsync(Exception? assertion, IEnumerable<Task?> tasks, params Exception[] known)
    {
        var actuals = tasks.Where(task => task is not null).Cast<Task>().Distinct().ToArray();
        var verified = new HashSet<Task>(); Exception? first = assertion;
        foreach (var actual in actuals)
        {
            var failure = await Record.ExceptionAsync(() => actual);
            if (failure is null) continue;
            try { AssertRawLeaves(failure, known); verified.Add(actual); }
            catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(first, actuals, verified);
    }
}

// The borrowed interface returns its own literal faulted envelope after the genuine
// AppWork receiver entered the real observer body. Both returned handles stay visible.
internal sealed class NextThreeObserverFaultedEnvelopeWork(IAppWorkLifetime original, Exception failure) : IAppWorkLifetime
{
    internal Task ReturnedEnvelope { get; } = Task.FromException(failure);
    internal Task? ActualBody { get; private set; }
    internal Task? UnderlyingEnvelope { get; private set; }
    public bool IsClosing => original.IsClosing;
    public CancellationToken Stopping => original.Stopping;
    public Task RunAsync(Func<CancellationToken, Task> producer, CancellationToken ct = default)
    {
        UnderlyingEnvelope = original.RunAsync(token => { var body = producer(token); ActualBody = body; return body; }, ct);
        return ReturnedEnvelope;
    }
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> producer, CancellationToken ct = default)
        => original.RunAsync(producer, ct);
    public Task CloseAdmission() => original.CloseAdmission();
    public Task RequestStop() => original.RequestStop();
    public Task CloseAsync() => original.CloseAsync();
}

internal sealed class NextThreeProjectionLocalization : ILocalizationService
{
    internal Func<string, string, string>? Read;
    public AppLanguage CurrentLanguage { get; private set; } = AppLanguage.English;
    public event Action<AppLanguage>? LanguageChanged;
    public string GetString(string key, string englishFallback) => Read?.Invoke(key, englishFallback) ?? englishFallback;
    public void SetLanguage(AppLanguage language) { CurrentLanguage = language; LanguageChanged?.Invoke(language); }
}

// These cases use the real conditional binding, returned close and owned UI graph.
// A history record remains refused; this supplies no imported-history authority.
internal static class NextThreeOwnedDraft
{
    internal static async Task ObserveAsync<T>(FormRecoveryActions<T> commands, RecoveryTestStores.ReadBinding<T> binding,
        T stored, Func<string> currentText, Action<T> verifyKept, string scenario,
        Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope scope) where T : class
    {
        var before = currentText();
        var payload = scenario == "history-refuse"
            ? new Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<T>(stored, 1, 1,
                [new(stored, 1, 1, Innvt.Framework.Abstractions.Recovery.FormSubmissionDescription.FailedUnknown)])
            : new Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<T>(stored, 1, 0, []);
        binding.SetPayload(payload);
        var close = new TaskCompletionSource<Innvt.Framework.Abstractions.Persistence.DocumentCloseDisposition>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        binding.CloseBody = () =>
        {
            entered.TrySetResult(); return scenario == "held" ? close.Task
            : Task.FromResult(Innvt.Framework.Abstractions.Persistence.DocumentCloseDisposition.OriginalManagedSequenceReturned);
        };
        Innvt.Framework.Abstractions.Persistence.IObservedDocumentState<Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<T>>? expected = null;
        binding.ReadBody = () => { var value = binding.Observe(); expected = value.Observation; return Task.FromResult(value); };
        Innvt.Framework.Abstractions.Persistence.DocumentChangeRequest<Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<T>>? change = null;
        binding.ChangeBody = request => { change = request; return Task.FromResult(binding.PublishReplacement(request)); };
        FormRecoveryActions<T>.OriginalWork? original = null; var retained = new List<Task?>(); Exception? first = null;
        try
        {
            var read = commands.ReadCommand.ExecuteAsync(null); retained.Add(read); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            original = Assert.IsType<FormRecoveryActions<T>.OriginalWork>(commands.LastOwnedDraftOriginals);
            retained.AddRange([original.Task, original.ReservationUiFullTask, original.ReservationUiBodyTask,
                original.ActionPostludeTask, original.ActionPostludeBodyTask, original.ActionCallerTask,
                original.ReservationObserver?.ActualObserverTask, original.ReservationObserver?.ActualObserverBodyTask]);
            Assert.NotSame(original.Task, original.ReservationUiFullTask);
            Assert.Same(original.ReservationUiFullTask, original.ReservationObserver!.ActualOriginalTask);
            if (scenario == "held")
            {
                Assert.False(read.IsCompleted); Assert.False(original.Task!.IsCompleted);
                Assert.False(original.ReservationUiFullTask!.IsCompleted); Assert.False(original.ActionPostludeTask!.IsCompleted);
                Assert.Equal(1, scope.ChargedCustodyFrames);
            }
            close.TrySetResult(Innvt.Framework.Abstractions.Persistence.DocumentCloseDisposition.OriginalManagedSequenceReturned);
            await read; await original.ReservationUiFullTask!; await original.ActionPostludeTask!;
            Assert.True(original.ReservationOriginalReturnsJoined); Assert.Equal(before, currentText());
            Assert.Equal(1, binding.ReadStarts); Assert.Equal(1, binding.CloseCalls); Assert.Equal(0, binding.ChangeReserves);
            if (scenario != "held")
            {
                var keep = commands.KeepCommand.ExecuteAsync(null); retained.Add(keep); await keep;
                if (scenario == "history-refuse")
                {
                    Assert.Null(change); Assert.Equal(0, binding.ChangeStarts); Assert.Equal(0, scope.AcknowledgedHistoryCount);
                    Assert.Same(payload, binding.Observe().Observation!.Record.ImmutablePayload);
                    Assert.Contains("earlier action details", commands.Status, StringComparison.Ordinal);
                }
                else
                {
                    Assert.NotNull(change); Assert.Same(expected, change!.Expected);
                    Assert.Same(binding, change.Expected.OriginalIssuer); Assert.Same(binding.OriginalGeneration, change.Expected.OriginalGeneration);
                    verifyKept(change.ImmutablePayload!.ImmutableRawInput); Assert.Empty(change.ImmutablePayload.Submissions);
                    Assert.Equal(1, binding.ChangeStarts); Assert.Equal(1, binding.ChangeCloseCalls);
                    Assert.Contains("Draft kept", commands.Status, StringComparison.Ordinal);
                }
                Assert.Equal(before, currentText());
            }
        }
        catch (Exception error) { first = error; }
        finally
        {
            close.TrySetResult(Innvt.Framework.Abstractions.Persistence.DocumentCloseDisposition.OriginalManagedSequenceReturned);
            if (commands.LastOwnedDraftOriginals is { } latest)
                retained.AddRange([latest.Task, latest.ReservationUiFullTask, latest.ReservationUiBodyTask,
                    latest.ActionPostludeTask, latest.ActionPostludeBodyTask, latest.ActionCallerTask,
                    latest.ReservationObserver?.ActualObserverTask, latest.ReservationObserver?.ActualObserverBodyTask]);
            try { await NextThreeOriginalTasks.JoinAsync(first, retained); } catch (Exception error) { first = error; }
            try { commands.Detach(); } catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
            await OriginalUiTaskSettlement.JoinAsync(first, []);
        }
    }
}
