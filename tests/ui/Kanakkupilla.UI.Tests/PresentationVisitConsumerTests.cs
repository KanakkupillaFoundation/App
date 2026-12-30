using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Kanakkupilla.UI.Views;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.Tests;

/// <summary>Delayed boundary regressions. Execution is deferred until the final coding gate.</summary>
[Collection("Live region visual tree")]
public sealed class PresentationVisitConsumerTests : IAsyncLifetime
{
    [Fact]
    public async Task GoalOwned37_FiveNormalNoDomainDecisionsRecoverCapacityAfterExactReaderReturn()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            { calls++; throw new ApplicationException("No service invocation belongs to this normal local decision: " + method.Name); });
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(TimeProvider.System); state.Configure(false);
            var view = new AddEditGoalViewModel(null!, service, TimeProvider.System, capturedWork, formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            for (var cycle = 0; cycle < 5; cycle++)
            {
                view.Name = "original item"; view.TargetAmount = 0m; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "0";
                var reader = new object(); AddEditGoalViewModel.OriginalGoalRead? read = null;
                FormRecoveryActions<GoalFormRawInput>.OriginalWork? custody = null;
                AddEditGoalViewModel.OriginalGoalMutation? receiver = null;
                Innvt.Framework.Core.Recovery.FormRecoverySession<GoalFormRawInput>? successorSession = null;
                var retained = new List<Task?>(); Task? command = null; Exception? first = null;
                var fired = false; var returnAttempted = false;
                System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
                {
                    if (fired || e.PropertyName != nameof(view.TargetAmount)) return;
                    fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                    receiver = Assert.IsType<AddEditGoalViewModel.OriginalGoalMutation>(custody.ActionReceiver);
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                    var leave = view.OnNavigatedFromAsync(); retained.Add(leave); Assert.True(leave.IsCompletedSuccessfully);
                    var enter = view.OnNavigatedToAsync(); retained.Add(enter); Assert.True(enter.IsCompletedSuccessfully);
                    view.Name = "successor item"; view.TargetAmount = 73.25m; view.TargetAmountText = "successor raw"; view.ManualSavedAmountText = "0";
                    var nextReader = new object();
                    Assert.True(view.TryCaptureRawRecoveryBorrow(nextReader, out successorSession, out var nextBorrow));
                    Assert.NotSame(read!.OriginalSession, successorSession);
                    Assert.True(successorSession!.TryReturnSnapshotBorrow(nextBorrow!, view, nextReader));
                };
                view.PropertyChanging += changing;
                try
                {
                    command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                    Assert.True(fired); Assert.NotNull(custody); Assert.NotNull(receiver);
                    var ui = Assert.IsAssignableFrom<Task<OriginalUiActionDecision>>(custody!.ActionBodyTask);
                    retained.Add(ui); var decision = await ui;
                    Assert.Equal(OriginalUiActionDecisionKind.NormalBeforeDomain, decision.Kind);
                    Assert.Same(decision, custody.ActionUiReturnedValue);
                    Assert.True(custody.OriginalAndObserverReturnsJoined); Assert.True(custody.ActionPostludeReturnsJoined);
                    Assert.False(receiver!.DomainInvocationEntered); Assert.False(receiver.OriginalReturnObserved);
                    Assert.Null(custody.ActionDomainTask); Assert.Equal(0, calls);
                    Assert.Equal(73.25m, view.TargetAmount); Assert.Equal("successor raw", view.TargetAmountText);
                    Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn);
                    Assert.True(view.SaveCommand.CanExecute(null));
                    Assert.Equal(1, scope.ChargedCustodyFrames); Assert.Null(custody.ActionRetirementReceipt);
                    returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                    Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
                    var finalReader = new object();
                    Assert.True(view.TryCaptureRawRecoveryBorrow(finalReader, out var finalSession, out var finalBorrow));
                    Assert.Same(successorSession, finalSession);
                    Assert.True(finalSession!.TryReturnSnapshotBorrow(finalBorrow!, view, finalReader));
                    Assert.Equal(1, scope.AcknowledgedHistoryCount); Assert.False(receiver.OriginalReturnObserved);
                    Assert.Equal(73.25m, view.TargetAmount); Assert.Equal("successor raw", view.TargetAmountText);
                }
                catch (Exception error) { first = error; }
                finally
                {
                    view.PropertyChanging -= changing; retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.Add(command);
                    try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                    catch (Exception error) { first = error; }
                    if (read is not null && !returnAttempted)
                        try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                        catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                    await OriginalUiTaskSettlement.JoinAsync(first, []);
                }
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task GoalEntry48_ReentrantDraftNotificationCannotEnterOrDisableSuccessor(bool throwAfter, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            { Assert.Equal(nameof(IGoalService.AddAsync), method.Name); entered.TrySetResult(); return child.Task; });

            var navigation = new RecordingNavigation(); var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            var adapter = view.DraftRecovery; var expectedEdit = Guid.NewGuid(); var expectedText = "preconfigured successor raw";
            var failure = new IOException("old entry notification"); var fired = false;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            Task? entry = null, successorEntry = null;
            AddEditGoalViewModel.OriginalGoalMutation? original = null;
            void ConfigureSuccessor()
            {
                if (fired) return; fired = true;
                view.EditingId = expectedEdit; view.Name = "successor"; view.TargetAmount = 73.25m; view.TargetAmountText = expectedText; view.ManualSavedAmount = 2.75m; view.ManualSavedAmountText = "successor manual raw";
                view.Currency = Currency.EUR;
                successorEntry = view.OnNavigatedToAsync(); retained.Add(successorEntry);
                if (throwAfter) throw failure;
            }
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (!fired && e.PropertyName == nameof(view.DraftRecovery)) ConfigureSuccessor(); };
            try
            {
                var saving = view.SaveCommand.ExecuteAsync(null); retained.Add(saving);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); original = view.LastOriginalMutation; Assert.NotNull(original);
                view.PropertyChanged += changed;
                var oldEntryFailure = await Record.ExceptionAsync(async () =>
                { entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry.WaitAsync(TimeSpan.FromSeconds(5)); }); // Progress only; actual entry joins in finally.
                if (oldEntryFailure is not null)
                {
                    Assert.True(throwAfter);
                    if (oldEntryFailure is AggregateException aggregate)
                    {
                        Assert.NotEmpty(aggregate.InnerExceptions);
                        foreach (var error in aggregate.Flatten().InnerExceptions) Assert.Same(failure, error);
                    }
                    else Assert.Same(failure, oldEntryFailure);
                    if (entry is not null) verified.Add(entry);
                }
                Assert.True(fired); Assert.NotNull(successorEntry);
                Assert.True(successorEntry!.IsCompletedSuccessfully);
                await successorEntry!;
                Assert.Equal(expectedEdit, view.EditingId); Assert.Equal(Currency.EUR, view.Currency);
                Assert.Equal(73.25m, view.TargetAmount); Assert.Equal(expectedText, view.TargetAmountText);
                var snapshot = view.CaptureRawRecoverySnapshot(); var successorAdapter = view.DraftRecovery;
                Assert.NotSame(original!.Session, snapshot.OriginalSession); Assert.NotSame(adapter, successorAdapter);
                Assert.False(original.OriginalTask!.IsCompleted); Assert.False(child.Task.IsCompleted);
                Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null));
                if (throwAfter) Assert.Same(failure, adapter.FirstFailure);
                child.TrySetResult(Guid.NewGuid()); await saving;
                Assert.Same(snapshot, view.CurrentRawRecovery); Assert.Same(successorAdapter, view.DraftRecovery);
                Assert.Equal(expectedText, view.TargetAmountText); Assert.True(view.SaveCommand.CanExecute(null));
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; child.TrySetResult(Guid.NewGuid());

                retained.AddRange([entry, successorEntry, child.Task, original?.DomainTask, original?.OriginalTask,
                    original?.OriginalUiBodyTask, original?.FullTaskObservation?.ActualObserverTask,
                    original?.FullTaskObservation?.ActualObserverBodyTask]);
                await OriginalUiTaskSettlement.JoinAsync(first, retained, verified);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalSave49_PredomainPublicationFailurePublishesFinalEligibleButtonState(bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var calls = 0; var failure = new ApplicationException("one original pre-domain saving notice");
            var service = RecordingServiceProxy.Create<IGoalService>((_, _) => { calls++; return Task.FromResult(Guid.NewGuid()); });
            var navigation = new RecordingNavigation();
            var view = owned ? new AddEditGoalViewModel(navigation, service, new FixedTime(), _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope) : new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            var states = new List<bool>(); var thrown = false; var reader = new object();
            AddEditGoalViewModel.OriginalGoalRead? issued = null; AddEditGoalViewModel.OriginalGoalMutation? original = null;
            FormRecoveryActions<GoalFormRawInput>.OriginalWork? custody = null;
            EventHandler eligibility = (_, _) => states.Add(view.SaveCommand.CanExecute(null));
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (thrown || e.PropertyName != nameof(view.IsSaving) || !view.IsSaving) return; thrown = true;
                if (owned) { Assert.True(view.TryBorrowLastOriginalAction(reader, out issued)); custody = issued!.Custody; }
                else original = view.LastOriginalMutation;
                throw failure;
            };
            view.SaveCommand.CanExecuteChanged += eligibility; view.PropertyChanged += changed;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            try
            {
                var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                var commandFailure = await Record.ExceptionAsync(() => command);
                Assert.NotNull(commandFailure);
                if (commandFailure is AggregateException aggregate)
                {
                    Assert.NotEmpty(aggregate.InnerExceptions);
                    foreach (var error in aggregate.Flatten().InnerExceptions) Assert.Same(failure, error);
                }
                else Assert.Same(failure, commandFailure);
                verified.Add(command);
                Assert.True(thrown); Assert.Equal(0, calls); Assert.False(view.HasEnteredSubmission); Assert.False(view.IsSaving);
                if (owned) Assert.Same(failure, custody!.ActionFrame!.FirstFailure);
                else Assert.Same(failure, original!.FirstFailure);
                Assert.True(view.SaveCommand.CanExecute(null)); Assert.NotEmpty(states); Assert.True(states[^1]);
                retained.AddRange([original?.OriginalTask, original?.OriginalUiBodyTask, original?.FullTaskObservation?.ActualObserverTask,
                    original?.FullTaskObservation?.ActualObserverBodyTask, custody?.ActionFullTask, custody?.ActionBodyTask,
                    custody?.ActionPostludeTask, custody?.ActionPostludeBodyTask, custody?.ActionCallerTask,
                    custody?.ActionObserver?.ActualObserverTask, custody?.ActionObserver?.ActualObserverBodyTask]);
                foreach (var actual in retained.Where(item => item is not null).Cast<Task>().Distinct())
                {
                    var error = await Record.ExceptionAsync(() => actual);
                    if (error is null) continue;
                    if (error is AggregateException errors)
                    {
                        Assert.NotEmpty(errors.InnerExceptions);
                        foreach (var inner in errors.Flatten().InnerExceptions) Assert.Same(failure, inner);
                    }
                    else Assert.Same(failure, error);
                    verified.Add(actual);
                }
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.SaveCommand.CanExecuteChanged -= eligibility; view.PropertyChanged -= changed;
                retained.AddRange([original?.OriginalTask, original?.OriginalUiBodyTask, original?.FullTaskObservation?.ActualObserverTask,
                    original?.FullTaskObservation?.ActualObserverBodyTask, custody?.ActionFullTask, custody?.ActionBodyTask,
                    custody?.ActionPostludeTask, custody?.ActionPostludeBodyTask, custody?.ActionCallerTask,
                    custody?.ActionObserver?.ActualObserverTask, custody?.ActionObserver?.ActualObserverBodyTask]);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained, verified); }
                catch (Exception error) { first = error; }
                if (issued is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(issued, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData("navigation", false)]
    [InlineData("navigation", true)]
    [InlineData("domain", false)]
    [InlineData("domain", true)]
    public async Task GoalSave49_FinalOutcomeNotificationExposesKnownOrUnconfirmedTruth(string outcome, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new ApplicationException("original unhandled outcome notification boundary");
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; var notifications = new List<(string Text, bool Known, bool Entered, bool Busy)>();
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IGoalService.UpdateAsync) : nameof(IGoalService.AddAsync), method.Name);
                calls++; entered.TrySetResult(); return editing ? update.Task : add.Task;
            });
            var navigation = new Save49GoalNavigation(() => { if (outcome == "navigation") throw failure; }); var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            if (editing) view.EditingId = Guid.NewGuid();
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (e.PropertyName == nameof(view.StatusText))
                    notifications.Add((view.StatusText, view.HasKnownSubmissionReturn, view.HasEnteredSubmission, view.IsSaving));
            };
            view.PropertyChanged += changed;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            AddEditGoalViewModel.OriginalGoalMutation? original = null;
            try
            {
                var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); original = view.LastOriginalMutation; Assert.NotNull(original);
                if (outcome == "domain") { if (editing) update.TrySetException(failure); else add.TrySetException(failure); }
                else { add.TrySetResult(Guid.NewGuid()); update.TrySetResult(); }
                Assert.Same(failure, await Record.ExceptionAsync(() => command)); verified.Add(command);
                Assert.Same(failure, original!.FirstFailure); Assert.Equal(1, calls);
                Assert.Equal(outcome == "navigation", original.OriginalReturnObserved);
                Assert.Contains(notifications, item => item.Entered && !item.Busy && item.Known == (outcome == "navigation") &&
                    item.Text.Contains(outcome == "navigation" ? "saved" : "not confirmed", StringComparison.OrdinalIgnoreCase));
                Assert.False(view.SaveCommand.CanExecute(null));
                retained.AddRange([original.DomainTask, original.OriginalTask, original.OriginalUiBodyTask,
                    original.FullTaskObservation?.ActualObserverTask, original.FullTaskObservation?.ActualObserverBodyTask]);
                foreach (var actual in retained.Where(item => item is not null).Cast<Task>().Distinct())
                {
                    var error = await Record.ExceptionAsync(() => actual);
                    if (error is not null) { Assert.Same(failure, error); verified.Add(actual); }
                }
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; add.TrySetResult(Guid.NewGuid()); update.TrySetResult();
                retained.AddRange([add.Task, update.Task, original?.DomainTask, original?.OriginalTask, original?.OriginalUiBodyTask,
                    original?.FullTaskObservation?.ActualObserverTask, original?.FullTaskObservation?.ActualObserverBodyTask]);
                await OriginalUiTaskSettlement.JoinAsync(first, retained, verified);
            }
        });
    }

    [Fact]
    public async Task GoalOwned37_SameFamilyAcrossTransientOwnersRefusesFourthUnknownOriginal()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var failure = new InvalidOperationException("original domain outcome is unresolved");
            var domains = new List<Task>(); var retained = new List<Task?>(); var verified = new HashSet<Task>();
            var reads = new List<(AddEditGoalViewModel View, AddEditGoalViewModel.OriginalGoalRead Read, object Borrower)>();
            var calls = 0; Exception? first = null;
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            {
                Assert.Equal(nameof(IGoalService.AddAsync), method.Name); calls++;
                var actual = Task.FromException<Guid>(failure); domains.Add(actual); return actual;
            });
            try
            {
                for (var index = 0; index < 3; index++)
                {
                    var navigation = new RecordingNavigation(); var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
                    var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                    var borrower = new object(); Assert.True(view.TryBorrowLastOriginalAction(borrower, out var read));
                    var original = Assert.IsType<AddEditGoalViewModel.OriginalGoalRead>(read); reads.Add((view, original, borrower));
                    var custody = original.Custody;
                    retained.AddRange([custody.ActionFullTask, custody.ActionBodyTask, custody.ActionPostludeTask,
                        custody.ActionPostludeBodyTask, custody.ActionCallerTask, custody.ActionObserver?.ActualObserverTask,
                        custody.ActionObserver?.ActualObserverBodyTask]);
                    Assert.Same(domains[index], custody.ActionDomainTask); Assert.True(view.HasEnteredSubmission);
                    Assert.False(view.HasKnownSubmissionReturn); Assert.Null(view.LastResolvedRecoveryReceipt);
                    Assert.Equal(index + 1, scope.ChargedCustodyFrames);
                    Assert.Same(failure, await Record.ExceptionAsync(() => domains[index])); verified.Add(domains[index]);
                    var departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure;
                }
                var navigation4 = new RecordingNavigation(); var fourth = new AddEditGoalViewModel(navigation4, service, new FixedTime(), _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope);
                var view4 = fourth; view4.Name = "original"; view4.TargetAmountText = "004.50"; view4.ManualSavedAmountText = "001.25";
                var refused = fourth.SaveCommand.ExecuteAsync(null); retained.Add(refused); await refused;
                Assert.Equal(3, calls); Assert.Equal(3, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
                Assert.False(fourth.HasEnteredSubmission); Assert.Null(fourth.LastResolvedRecoveryReceipt);
            }
            catch (Exception error) { first = error; }
            finally
            {
                retained.AddRange(domains);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained, verified); }
                catch (Exception error) { first = error; }
                foreach (var (view, read, borrower) in reads)
                    try { Assert.True(view.ReturnOriginalActionRead(read, borrower)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
            Assert.Equal(3, scope.ChargedCustodyFrames); // Returning a reader is not an ACK for unknown domain effects.
        });
    }

    [Theory]
    [InlineData("draft", false)]
    [InlineData("token", false)]
    [InlineData("reset", false)]
    [InlineData("draft-throw", false)]
    public async Task GoalDeparture48_PrivacyRetiresBeforeCallbackAndCannotLeaveSuccessor(string boundary, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var domain = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            { Assert.Equal(nameof(IGoalService.AddAsync), method.Name); entered.TrySetResult(); return domain.Task; });

            var navigation = new RecordingNavigation(); var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            var oldAdapter = view.DraftRecovery;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var primary = new IOException("old draft notification cleanup");
            var fired = false; var privacyBeforeCallback = false; var expectedText = "successor exact raw";
            Task? departure = null, successorEntry = null;
            FormRecoverySnapshot<GoalFormRawInput>? successor = null;
            FormRecoveryActions<GoalFormRawInput>? successorAdapter = null;
            AddEditGoalViewModel.OriginalGoalMutation? original = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                privacyBeforeCallback = view.Name == string.Empty && view.TargetAmount == 0m && view.TargetAmountText == "0" && view.ManualSavedAmount == 0m && view.ManualSavedAmountText == "0";
                successorEntry = view.OnNavigatedToAsync(); retained.Add(successorEntry);
                view.Name = "successor"; view.TargetAmount = 73.25m; view.TargetAmountText = expectedText; view.ManualSavedAmount = 2.75m; view.ManualSavedAmountText = "successor manual raw";
                view.StatusText = "successor status";
                if (!holdSuccessor)
                { successor = view.CaptureRawRecoverySnapshot(); successorAdapter = view.DraftRecovery; }
            }
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (fired) return;
                if ((boundary is "draft" or "draft-throw") && e.PropertyName == nameof(view.DraftRecovery))
                { EnterSuccessor(); if (boundary == "draft-throw") throw primary; }
                else if (boundary == "reset" && e.PropertyName == nameof(view.Name)) EnterSuccessor();
            };
            view.PropertyChanged += changed;
            CancellationTokenRegistration cancellation = default;

            try
            {
                var saving = view.SaveCommand.ExecuteAsync(null); retained.Add(saving);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); original = view.LastOriginalMutation; Assert.NotNull(original);
                cancellation = original!.Visit.Token.Register(() => { if (boundary == "token") EnterSuccessor(); });
                var departureFailure = await Record.ExceptionAsync(async () =>
                { departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure; });
                if (departureFailure is not null)
                {
                    Assert.Equal("draft-throw", boundary);
                    if (departureFailure is AggregateException aggregate)
                    {
                        Assert.NotEmpty(aggregate.InnerExceptions);
                        foreach (var error in aggregate.Flatten().InnerExceptions) Assert.Same(primary, error);
                    }
                    else Assert.Same(primary, departureFailure);
                    if (departure is not null) verified.Add(departure);
                }
                Assert.True(fired); Assert.True(privacyBeforeCallback);
                Assert.Equal(73.25m, view.TargetAmount); Assert.Equal(expectedText, view.TargetAmountText);

                await successorEntry!;
                successor ??= view.CaptureRawRecoverySnapshot(); successorAdapter ??= view.DraftRecovery;
                Assert.Same(successor, view.CurrentRawRecovery); Assert.Same(successorAdapter, view.DraftRecovery);
                Assert.NotSame(original.Session, successor.OriginalSession);
                Assert.Equal(expectedText, successor.ImmutablePayload.ImmutableRawInput.TargetAmountText);
                if (boundary == "draft-throw") Assert.Same(primary, oldAdapter.FirstFailure);
                else Assert.Null(departureFailure);
                domain.TrySetResult(Guid.NewGuid()); await saving;
                Assert.Equal(expectedText, view.TargetAmountText); Assert.Same(successor, view.CurrentRawRecovery);
                Assert.Same(successorAdapter, view.DraftRecovery); Assert.False(view.HasEnteredSubmission);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; cancellation.Dispose(); domain.TrySetResult(Guid.NewGuid());

                retained.AddRange([domain.Task, departure, successorEntry, original?.DomainTask, original?.OriginalTask,
                    original?.OriginalUiBodyTask, original?.FullTaskObservation?.ActualObserverTask,
                    original?.FullTaskObservation?.ActualObserverBodyTask]);
                await OriginalUiTaskSettlement.JoinAsync(first, retained, verified);
            }
        });
    }

    // Sources37/48/49/50: genuine original tasks and reentrant UI schedules; UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("cache")]
    [InlineData("cache-text")]
    [InlineData("status")]
    [InlineData("saving")]
    [InlineData("final-saving")]
    [InlineData("error-status")]
    [InlineData("manual-cache")]
    [InlineData("manual-text")]
    public async Task GoalSave50_ChangingCannotCommitIntoCallbackCreatedSuccessor(string boundary)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0; var failure = new InvalidOperationException("original handled domain failure");
            var successorDomain = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            {
                Assert.Equal(nameof(IGoalService.AddAsync), method.Name); calls++;
                Task<Guid> task = boundary == "error-status" ? Task.FromException<Guid>(failure)
                    : calls == 1 ? Task.FromResult(Guid.NewGuid()) : successorDomain.Task;
                retained.Add(task); return task;
            });
            var navigation = new RecordingNavigation();
            var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            view.StatusText = "old validation";
            var expectedText = boundary == "final-saving" ? "73.25" : "successor exact raw";
            var fired = false; Task? command = null, successorSave = null;
            AddEditGoalViewModel.OriginalGoalMutation? original = null, successorOriginal = null;
            object? successorSnapshot = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                original = view.LastOriginalMutation;
                retained.Add(view.OnNavigatedFromAsync()); retained.Add(view.OnNavigatedToAsync());
                view.Name = "successor"; view.TargetAmount = 73.25m; view.TargetAmountText = expectedText; view.ManualSavedAmount = 2.75m; view.ManualSavedAmountText = "successor manual raw";
                view.StatusText = "successor status";
                if (boundary == "final-saving")
                {
                    view.ManualSavedAmountText = "2.75";
                    successorSave = view.SaveCommand.ExecuteAsync(null); retained.Add(successorSave); successorOriginal = view.LastOriginalMutation;
                }
                successorSnapshot = view.CurrentRawRecovery;
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired) return;
                var hit = boundary switch
                {
                    "cache" => e.PropertyName == nameof(view.TargetAmount),
                    "cache-text" => e.PropertyName == nameof(view.TargetAmountText),
                    "status" => e.PropertyName == nameof(view.StatusText) && !view.IsSaving,
                    "saving" => e.PropertyName == nameof(view.IsSaving) && !view.IsSaving,
                    "final-saving" => e.PropertyName == nameof(view.IsSaving) && view.IsSaving,
                    "error-status" => e.PropertyName == nameof(view.StatusText) && view.IsSaving,
                    "manual-cache" => e.PropertyName == nameof(view.ManualSavedAmount),
                    "manual-text" => e.PropertyName == nameof(view.ManualSavedAmountText),
                    _ => false,
                };
                if (hit) EnterSuccessor();
            };
            view.PropertyChanging += changing;
            try
            {
                command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.True(fired); Assert.NotNull(original);
                Assert.Equal(73.25m, view.TargetAmount); Assert.Equal(expectedText, view.TargetAmountText);
                if (boundary == "final-saving")
                {
                    Assert.True(view.IsSaving); Assert.NotNull(successorSave); Assert.False(successorSave!.IsCompleted);
                    Assert.Equal(2, calls); Assert.True(original!.OriginalReturnObserved);
                }
                else
                {
                    Assert.False(view.IsSaving); Assert.Equal("successor status", view.StatusText);
                    Assert.Equal(boundary == "error-status" ? 1 : 0, calls);
                    if (boundary == "error-status")
                    {
                        Assert.Same(failure, original!.FirstFailure); Assert.False(original.OriginalReturnObserved);
                        Assert.NotNull(original.DomainTask); Assert.Same(failure, await Record.ExceptionAsync(() => original.DomainTask!));
                        verified.Add(original.DomainTask!);
                    }
                }
                Assert.Equal(2.75m, view.ManualSavedAmount); Assert.Equal(boundary == "final-saving" ? "2.75" : "successor manual raw", view.ManualSavedAmountText);
                if (successorSnapshot is not null) Assert.Same(successorSnapshot, view.CurrentRawRecovery);
                var current = view.CaptureRawRecoverySnapshot();
                Assert.Equal(expectedText, current.ImmutablePayload.ImmutableRawInput.TargetAmountText);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; successorDomain.TrySetResult(Guid.NewGuid());
                retained.AddRange([command, successorSave, original?.DomainTask, original?.OriginalUiBodyTask,
                    original?.OriginalTask, original?.FullTaskObservation?.ActualObserverTask,
                    original?.FullTaskObservation?.ActualObserverBodyTask, successorOriginal?.DomainTask, successorOriginal?.OriginalUiBodyTask,
                    successorOriginal?.OriginalTask, successorOriginal?.FullTaskObservation?.ActualObserverTask,
                    successorOriginal?.FullTaskObservation?.ActualObserverBodyTask]);
                await OriginalUiTaskSettlement.JoinAsync(first, retained, verified);
            }
        });
    }

    [Theory]
    [InlineData("navigation", false)]
    [InlineData("navigation", true)]
    [InlineData("domain", false)]
    [InlineData("domain", true)]
    [InlineData("sync", false)]
    [InlineData("sync", true)]
    [InlineData("held", false)]
    [InlineData("held", true)]
    public async Task GoalSave49_EnteredOriginalCannotRepeatAfterHandledOutcome(string outcome, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new InvalidOperationException("original entered outcome remains owned");
            var returned = Guid.NewGuid(); var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; Task? domain = null;
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IGoalService.UpdateAsync) : nameof(IGoalService.AddAsync), method.Name);
                calls++; entered.TrySetResult();
                if (outcome == "sync") throw failure;
                domain = outcome == "domain" ? (editing ? Task.FromException(failure) : Task.FromException<Guid>(failure))
                    : editing ? update.Task : add.Task;
                return domain;
            });
            var navigation = new Save49GoalNavigation(() => { if (outcome == "navigation") throw failure; });
            var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            if (editing) view.EditingId = Guid.NewGuid();
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            AddEditGoalViewModel.OriginalGoalMutation? original = null;
            try
            {
                var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                original = view.LastOriginalMutation;
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.NotNull(original); Assert.True(view.HasEnteredSubmission); Assert.False(view.SaveCommand.CanExecute(null));
                var repeatedWhileHeld = view.SaveCommand.ExecuteAsync(null); retained.Add(repeatedWhileHeld); await repeatedWhileHeld;
                Assert.Equal(1, calls);
                add.TrySetResult(returned); update.TrySetResult(); await command;
                Assert.Equal(outcome is "navigation" or "held", view.HasKnownSubmissionReturn);
                Assert.Equal(outcome is "navigation" or "held", original!.OriginalReturnObserved);
                if (outcome is "navigation" or "domain" or "sync") Assert.Same(failure, original.FirstFailure);
                if (domain is not null)
                {
                    Assert.Same(domain, original.DomainTask);
                    if (outcome == "domain") { Assert.Same(failure, await Record.ExceptionAsync(() => domain)); verified.Add(domain); }
                }
                else Assert.Null(original.DomainTask);
                if (original.OriginalReturnObserved)
                {
                    if (editing) Assert.Null(original.ActualReturnedValue);
                    else Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
                }
                view.Name = "corrected"; view.TargetAmountText = "7.25"; view.ManualSavedAmountText = "0";
                var repeated = view.SaveCommand.ExecuteAsync(null); retained.Add(repeated); await repeated;
                Assert.Equal(1, calls); Assert.True(view.HasEnteredSubmission); Assert.False(view.SaveCommand.CanExecute(null));
            }
            catch (Exception error) { first = error; }
            finally
            {
                add.TrySetResult(returned); update.TrySetResult();
                retained.AddRange([domain, original?.OriginalTask, original?.OriginalUiBodyTask,
                    original?.FullTaskObservation?.ActualObserverTask, original?.FullTaskObservation?.ActualObserverBodyTask]);
                await OriginalUiTaskSettlement.JoinAsync(first, retained, verified);
            }
        });
    }

    [Fact]
    public async Task GoalSave49_ValidationCorrectionAndGenuineNewVisitAdmitNewOriginals()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            { Assert.Equal(nameof(IGoalService.AddAsync), method.Name); calls++; return Task.FromResult(Guid.NewGuid()); });
            var navigation = new RecordingNavigation(); var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            var retained = new List<Task?>(); Exception? first = null;
            void RetainOriginal()
            {
                var original = view.LastOriginalMutation;
                retained.AddRange([original?.OriginalTask, original?.OriginalUiBodyTask, original?.DomainTask,
                    original?.FullTaskObservation?.ActualObserverTask, original?.FullTaskObservation?.ActualObserverBodyTask]);
            }
            try
            {
                view.Name = string.Empty;
                var invalid = view.SaveCommand.ExecuteAsync(null); retained.Add(invalid); await invalid; RetainOriginal();
                Assert.Equal(0, calls); Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null));
                view.Name = "corrected"; view.TargetAmountText = "7.25"; view.ManualSavedAmountText = "0";
                var corrected = view.SaveCommand.ExecuteAsync(null); retained.Add(corrected); await corrected; RetainOriginal();
                Assert.Equal(1, calls); Assert.True(view.HasKnownSubmissionReturn);
                var departing = view.OnNavigatedFromAsync(); retained.Add(departing); await departing;
                var entering = view.OnNavigatedToAsync(); retained.Add(entering); await entering;
                Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null)); view.Name = "corrected"; view.TargetAmountText = "7.25"; view.ManualSavedAmountText = "0";
                var next = view.SaveCommand.ExecuteAsync(null); retained.Add(next); await next; RetainOriginal();
                Assert.Equal(2, calls); Assert.True(view.HasKnownSubmissionReturn);
            }
            catch (Exception error) { first = error; }
            finally { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalOwned37_ActualReturnAndIssuedReaderGateCleanRetirement(bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var returned = Guid.NewGuid(); var calls = 0;
            var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IGoalService.UpdateAsync) : nameof(IGoalService.AddAsync), method.Name);
                calls++; entered.TrySetResult(); return editing ? update.Task : add.Task;
            });
            var navigation = new RecordingNavigation(); var view = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope); view.Name = "original"; view.TargetAmountText = "004.50"; view.ManualSavedAmountText = "001.25";
            if (editing) view.EditingId = Guid.NewGuid();
            var reader = new object(); AddEditGoalViewModel.OriginalGoalRead? read = null;
            FormRecoveryActions<GoalFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.UsesOwnedRecovery); Assert.Same(scope, view.OriginalRecoveryRetentionScope);
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                custody = Assert.IsType<AddEditGoalViewModel.OriginalGoalRead>(read).Custody;
                var full = Assert.IsAssignableFrom<Task>(custody.ActionFullTask);
                var ui = Assert.IsAssignableFrom<Task>(custody.ActionBodyTask);
                var postlude = Assert.IsAssignableFrom<Task>(custody.ActionPostludeTask);
                var observer = Assert.IsType<OriginalActionFullTaskObserver>(custody.ActionObserver);
                retained.AddRange([full, ui, postlude, custody.ActionPostludeBodyTask, custody.ActionCallerTask,
                    observer.ActualObserverTask, observer.ActualObserverBodyTask]);
                Assert.Same(editing ? update.Task : add.Task, custody.ActionDomainTask);
                Assert.Same(full, observer.ActualOriginalTask); Assert.Same(full, custody.ActionFrame!.ActualFullTask);
                Assert.NotSame(full, postlude); Assert.NotSame(ui, full); Assert.NotSame(command, full);
                Assert.False(full.IsCompleted); Assert.False(postlude.IsCompleted); Assert.Equal(1, scope.ChargedCustodyFrames);
                var ignored = view.SaveCommand.ExecuteAsync(null); retained.Add(ignored); await ignored; Assert.Equal(1, calls);
                add.TrySetResult(returned); update.TrySetResult(); await command; await full; await postlude; await observer.ActualObserverTask!;
                Assert.True(custody.OriginalAndObserverReturnsJoined);
                Assert.True(view.HasEnteredSubmission); Assert.True(view.HasKnownSubmissionReturn);
                Assert.True(custody.ActionFrame.OriginalReturnObserved);
                if (editing) Assert.Null(custody.ActionFrame.ActualReturnedValue);
                else Assert.Equal(returned, Assert.IsType<Guid>(custody.ActionFrame.ActualReturnedValue));
                Assert.Null(view.LastResolvedRecoveryReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
            }
            catch (Exception error) { first = error; }
            finally
            {
                add.TrySetResult(returned); update.TrySetResult();
                retained.AddRange([add.Task, update.Task, custody?.ActionFullTask, custody?.ActionBodyTask,
                    custody?.ActionPostludeTask, custody?.ActionPostludeBodyTask, custody?.ActionCallerTask,
                    custody?.ActionObserver?.ActualObserverTask, custody?.ActionObserver?.ActualObserverBodyTask]);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
                catch (Exception error) { first = error; }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
            Assert.NotNull(view.LastResolvedRecoveryReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
            Assert.Equal(1, scope.AcknowledgedHistoryCount); Assert.True(view.HasKnownSubmissionReturn);
            var repeatedAfterRetirement = view.SaveCommand.ExecuteAsync(null); await repeatedAfterRetirement;
            Assert.Equal(1, calls); // Product outcome survives eligible graph retirement.
        });
    }

    private sealed class Save49GoalNavigation(Action navigate) : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<T>() where T : ViewModelBase => throw new NotSupportedException();
        public void NavigateTo<T>(Action<T> configure) where T : ViewModelBase => throw new NotSupportedException();
        public void NavigateTo(ViewModelBase view) => throw new NotSupportedException();
        public void NavigateAndClear<T>() where T : ViewModelBase => navigate();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
    }

    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    // Source34 regression definitions only; execution remains behind the existing coding gate.
    [Theory]
    [InlineData("snapshot-newvisit")]
    [InlineData("snapshot-samevisit")]
    [InlineData("save-newvisit")]
    [InlineData("save-samevisit")]
    [InlineData("draft-newvisit")]
    [InlineData("draft-samevisit")]
    [InlineData("snapshot-newvisit-identical")]
    [InlineData("save-newvisit-identical")]
    [InlineData("snapshot-samevisit-identical")]
    [InlineData("save-samevisit-identical")]
    public async Task FirstGoalDraftFactoryReentry_PreservesOriginalVisitAndNewerSession(string scenario)
    {
        var factory = new FreshGoalDraftFactory(); var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No refused Goal operation should enter."); });
        var navigation = new RecordingNavigation();
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateGoalFactoryEditor(service, factory, navigation, lockState); SetSubmittedGoalFactoryInput(view);
        var before = view.CaptureRawRecoveryInput();
        var oldDraft = scenario.StartsWith("draft", StringComparison.Ordinal) ? view.DraftRecovery : null;
        FormRecoverySnapshot<GoalFormRawInput>? newer = null;
        OriginalActionFullTaskObserver? observation = null;
        var retained = new List<Task?>(); Task? command = null; Exception? assertion = null;
        factory.OnCreate = () =>
        {
            observation = view.LastOriginalFullTaskObservation;
            if (scenario.Contains("newvisit", StringComparison.Ordinal))
            {
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave); Assert.True(leave.IsCompletedSuccessfully);
                var enter = view.OnNavigatedToAsync(); retained.Add(enter); Assert.True(enter.IsCompletedSuccessfully);
                SetSubmittedGoalFactoryInput(view);
            }
            if (!scenario.EndsWith("identical", StringComparison.Ordinal)) view.TargetAmountText = "invalid newer raw";
            if (scenario.Contains("newvisit-identical", StringComparison.Ordinal)) return;
            newer = view.CaptureRawRecoverySnapshot();
        };
        try
        {
            if (scenario.StartsWith("snapshot", StringComparison.Ordinal))
                Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            else if (oldDraft is not null)
            {
                command = oldDraft.ReadCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.IsType<InvalidOperationException>(oldDraft.FirstFailure);
                Assert.Null(oldDraft.LastOriginalReservation); Assert.Null(oldDraft.LastOriginalTask);
            }
            else
            {
                command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                observation ??= view.LastOriginalFullTaskObservation;
                Assert.NotNull(observation); Assert.Same(command, observation!.ActualOriginalTask);
                await observation.ActualObserverTask!;
                Assert.True(observation.OriginalAwaitSucceeded);
                Assert.Null(observation.OriginalFailure); Assert.Null(observation.ReportingFailure);
            }
            if (scenario.EndsWith("identical", StringComparison.Ordinal)) Assert.Equal(before, view.CaptureRawRecoveryInput());
            else Assert.Equal("invalid newer raw", view.TargetAmountText);
            if (scenario.Contains("newvisit-identical", StringComparison.Ordinal))
            {
                Assert.Null(newer); Assert.Null(view.CurrentRawRecovery);
                Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            }
            else
            {
                Assert.NotNull(newer); Assert.Same(newer, view.CurrentRawRecovery);
                Assert.Equal(view.CaptureRawRecoveryInput(), newer!.ImmutablePayload.ImmutableRawInput);
                Assert.Equal(2, factory.Receivers.Count); Assert.Equal(2, factory.ReturnedStores.Count);
                Assert.NotSame(factory.Receivers[0], factory.Receivers[1]);
            }
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalActionCustody);
            Assert.Null(view.LastOriginalAction); Assert.Null(view.LastOriginalDomainTask);
            Assert.Equal(0, calls); Assert.Equal(0, navigation.NavigationCount); Assert.False(view.IsSaving);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null; observation ??= view.LastOriginalFullTaskObservation;
            await OriginalUiTaskSettlement.JoinAsync(assertion, retained.Concat([command,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]));
        }
    }

    [Theory]
    [InlineData(false, "editing")]
    [InlineData(true, "editing")]
    [InlineData(false, "name")]
    [InlineData(true, "name")]
    [InlineData(false, "template-key")]
    [InlineData(true, "template-key")]
    [InlineData(false, "template-label")]
    [InlineData(true, "template-label")]
    [InlineData(false, "template-icon")]
    [InlineData(true, "template-icon")]
    [InlineData(false, "target-text")]
    [InlineData(true, "target-text")]
    [InlineData(false, "cached-target")]
    [InlineData(true, "cached-target")]
    [InlineData(false, "manual-text")]
    [InlineData(true, "manual-text")]
    [InlineData(false, "cached-manual")]
    [InlineData(true, "cached-manual")]
    [InlineData(false, "currency")]
    [InlineData(true, "currency")]
    [InlineData(false, "start")]
    [InlineData(true, "start")]
    [InlineData(false, "has-target")]
    [InlineData(true, "has-target")]
    [InlineData(false, "target-date")]
    [InlineData(true, "target-date")]
    [InlineData(false, "icon")]
    [InlineData(true, "icon")]
    [InlineData(false, "start-offset")]
    [InlineData(true, "start-offset")]
    [InlineData(false, "target-offset")]
    [InlineData(true, "target-offset")]
    public async Task FirstGoalDraftFactoryFieldDrift_RefusesEveryRawConstituent(bool save, string field)
    {
        var factory = new FreshGoalDraftFactory(); var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No drifted Goal operation should enter."); });
        var view = CreateGoalFactoryEditor(service, factory, new RecordingNavigation()); SetSubmittedGoalFactoryInput(view);
        var before = view.CaptureRawRecoveryInput(); GoalFormRawInput? afterCallback = null;
        Task? command = null; OriginalActionFullTaskObserver? observation = null; Exception? assertion = null;
        factory.OnCreate = () =>
        {
            switch (field)
            {
                case "editing": view.EditingId = Guid.NewGuid(); break;
                case "name": view.Name = "Changed goal"; break;
                case "template-key": view.SelectedTemplate = new("travel", before.TemplateDisplayName!, before.TemplateIconKey!); break;
                case "template-label": view.SelectedTemplate = new(before.TemplateKey!, "Historical template label", before.TemplateIconKey!); break;
                case "template-icon": view.SelectedTemplate = new(before.TemplateKey!, before.TemplateDisplayName!, "OpaqueTemplateIcon"); break;
                case "target-text": view.TargetAmountText = "invalid newer target"; break;
                case "cached-target": view.TargetAmount = 99m; view.TargetAmountText = before.TargetAmountText!; break;
                case "manual-text": view.ManualSavedAmountText = "invalid newer manual"; break;
                case "cached-manual": view.ManualSavedAmount = 99m; view.ManualSavedAmountText = before.ManualSavedAmountText!; break;
                case "currency": view.Currency = Currency.INR; break;
                case "start": view.StartDate = view.StartDate.AddDays(1); break;
                case "has-target": view.HasTargetDate = false; break;
                case "target-date": view.TargetDate = view.TargetDate.AddDays(1); break;
                case "icon": view.IconKey = "OpaqueEditorIcon"; break;
                case "start-offset":
                    var oldStart = view.StartDate;
                    view.StartDate = oldStart.AddDays(1); view.StartDate = oldStart.ToOffset(TimeSpan.Zero); break;
                case "target-offset":
                    var oldTarget = view.TargetDate;
                    view.TargetDate = oldTarget.AddDays(1); view.TargetDate = oldTarget.ToOffset(TimeSpan.FromHours(-6)); break;
                default: throw new InvalidOperationException("Unknown Goal raw constituent.");
            }
            if (field.StartsWith("template-", StringComparison.Ordinal))
            {
                // Keep the real prefill hook but isolate template metadata from its Name/Icon effects.
                view.Name = before.Name!; view.IconKey = before.IconKey;
            }
            afterCallback = view.CaptureRawRecoveryInput();
        };
        try
        {
            if (save)
            {
                command = view.SaveCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
                await command; Assert.NotNull(observation); Assert.Same(command, observation!.ActualOriginalTask);
                await observation.ActualObserverTask!; Assert.True(observation.OriginalAwaitSucceeded);
                Assert.Null(observation.OriginalFailure); Assert.Null(observation.ReportingFailure);
            }
            else Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.NotNull(afterCallback);
            if (field is "start-offset" or "target-offset")
            {
                Assert.Equal(before, afterCallback); // Record equality sees the same instant, not the changed civil date/offset.
                var oldDate = field == "start-offset" ? before.StartDate : before.TargetDate;
                var newDate = field == "start-offset" ? afterCallback!.StartDate : afterCallback!.TargetDate;
                Assert.Equal(oldDate.UtcDateTime.Ticks, newDate.UtcDateTime.Ticks);
                Assert.NotEqual(oldDate.Offset, newDate.Offset); Assert.NotEqual(oldDate.Date, newDate.Date);
                Assert.NotEqual(DateOnly.FromDateTime(oldDate.DateTime), DateOnly.FromDateTime(newDate.DateTime));
                Assert.False(oldDate.EqualsExact(newDate));
            }
            else Assert.NotEqual(before, afterCallback);
            Assert.Equal(afterCallback, view.CaptureRawRecoveryInput());
            Assert.True(afterCallback!.StartDate.EqualsExact(view.StartDate));
            Assert.True(afterCallback.TargetDate.EqualsExact(view.TargetDate));
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Null(view.LastOriginalActionCustody); Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, calls); Assert.False(view.IsSaving);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null; observation ??= view.LastOriginalFullTaskObservation;
            await OriginalUiTaskSettlement.JoinAsync(assertion,
                [command, observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstGoalFactoryAccepted_ExistingSessionHeldAddUpdateAndNoRepeatKeepOriginalTasks(bool editing)
    {
        var factory = new FreshGoalDraftFactory(); var add = Completion<Guid>();
        var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0; object?[]? request = null;
        var service = RecordingServiceProxy.Create<IGoalService>((method, args) =>
        {
            Assert.Equal(editing ? nameof(IGoalService.UpdateAsync) : nameof(IGoalService.AddAsync), method.Name);
            calls++; request = args; return editing ? update.Task : add.Task;
        });
        var navigation = new RecordingNavigation(); var view = CreateGoalFactoryEditor(service, factory, navigation);
        SetSubmittedGoalFactoryInput(view); view.EditingId = editing ? Guid.NewGuid() : null;
        Task? command = null, repeated = null, drain = null; Exception? assertion = null;
        AddEditGoalViewModel.OriginalGoalMutation? original = null;
        OriginalActionFullTaskObserver? observation = null; var returned = Guid.NewGuid();
        try
        {
            var first = view.CaptureRawRecoverySnapshot(); // The original constructor-default visit is valid.
            view.TargetAmountText = "20"; var edited = view.CaptureRawRecoverySnapshot();
            Assert.Same(first.OriginalSession, edited.OriginalSession);
            Assert.Equal("1,234.50", first.ImmutablePayload.ImmutableRawInput.TargetAmountText);
            Assert.Equal("20", edited.ImmutablePayload.ImmutableRawInput.TargetAmountText);
            command = view.SaveCommand.ExecuteAsync(null); original = view.LastOriginalMutation!;
            observation = view.LastOriginalFullTaskObservation;
            OriginalActionCustodyAssertions.Rooted(view.LastOriginalActionCustody, original.Action!,
                original.OriginalTask!, original.OriginalUiBodyTask!, observation!);
            Assert.Same(edited.OriginalSession, original.Action!.Captured.OriginalSession);
            Assert.Same(command, original.OriginalTask); Assert.Same(command, observation!.ActualOriginalTask);
            Assert.Same(editing ? update.Task : add.Task, original.DomainTask);
            Assert.NotSame(original.OriginalUiBodyTask, command); Assert.True(view.IsSaving);
            Assert.NotNull(request); Assert.Equal(20m, original.ParsedInput!.TargetAmount);
            Assert.Equal(2.5m, original.ParsedInput.ManualSavedAmount);
            Assert.Equal(new DateOnly(2028, 12, 31), original.ParsedInput.TargetDate);
            Assert.Equal("IconEducation", original.ParsedInput.IconKey);
            Assert.Equal(20m, request![editing ? 2 : 1]);
            Assert.Equal(new DateOnly(2028, 12, 31), request[3]);
            Assert.Equal("IconEducation", request[4]); Assert.Equal(2.5m, request[5]);
            repeated = view.SaveCommand.ExecuteAsync(null); await repeated;
            Assert.Same(original, view.LastOriginalMutation); Assert.Same(observation, view.LastOriginalFullTaskObservation);
            Assert.Equal(1, calls); Assert.Equal(0, navigation.NavigationCount);
            drain = _work.CloseAdmission(); Assert.False(drain.IsCompleted);
            Assert.False(command.IsCompleted); Assert.False(original.OriginalUiBodyTask!.IsCompleted);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            add.TrySetResult(returned); update.TrySetResult();
            await OriginalUiTaskSettlement.JoinAsync(assertion, [add.Task, update.Task, command, repeated, drain,
                original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]);
        }
        Assert.True(original!.OriginalReturnObserved); Assert.True(original.Action!.OriginalReturnObserved);
        Assert.True(observation!.OriginalAwaitSucceeded); Assert.Null(observation.OriginalFailure);
        if (editing) Assert.Null(original.ActualReturnedValue);
        else Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
        Assert.Equal(0, navigation.NavigationCount); // Closing permits original settlement, not new navigation.
    }

    [Fact]
    public async Task GoalDraftResume_PreservesHistoricalTemplateMetadataAndIndependentRawCaches()
    {
        var factory = new FreshGoalDraftFactory(); var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("Resume is not a Goal save."); });
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateGoalFactoryEditor(service, factory, new RecordingNavigation(), lockState); SetSubmittedGoalFactoryInput(view);
        var first = view.CaptureRawRecoverySnapshot(); var currentTemplate = view.SelectedTemplate!;
        var kept = first.ImmutablePayload.ImmutableRawInput with
        {
            TemplateDisplayName = "Older stored template label",
            TemplateIconKey = "OlderTemplateIcon",
            Name = "Unchanged custom raw name",
            TargetAmountText = " unfinished target ",
            CachedTargetAmount = 73m,
            ManualSavedAmountText = " unfinished manual ",
            CachedManualSavedAmount = 9m,
            IconKey = "IndependentEditorIcon"
        };
        var receiver = Assert.Single(factory.Receivers);
        receiver.Binding<GoalFormRawInput>(FormRecoveryKind.Goal).SetPayload(FormRecoveryDraftTests.Payload(kept));
        var draft = view.DraftRecovery; Task? read = null; Exception? assertion = null;
        try
        {
            read = draft.ReadCommand.ExecuteAsync(null); await read;
            Assert.True(draft.CanResume); draft.ResumeCommand.Execute(null);
            Assert.Null(draft.FirstFailure); Assert.Equal(kept, draft.ObservedPayload!.ImmutableRawInput);
            Assert.Same(currentTemplate, view.SelectedTemplate); Assert.Equal(kept.Name, view.Name);
            Assert.Equal(" unfinished target ", view.TargetAmountText); Assert.Equal(73m, view.TargetAmount);
            Assert.Equal(" unfinished manual ", view.ManualSavedAmountText); Assert.Equal(9m, view.ManualSavedAmount);
            Assert.Equal("IndependentEditorIcon", view.IconKey);
            Assert.Equal(kept with { TemplateDisplayName = currentTemplate.DisplayName, TemplateIconKey = currentTemplate.IconKey },
                view.CaptureRawRecoveryInput());
            var resumed = Assert.IsType<FormRecoverySnapshot<GoalFormRawInput>>(view.CurrentRawRecovery);
            Assert.Same(first.OriginalSession, resumed.OriginalSession);
            Assert.Equal(view.CaptureRawRecoveryInput(), resumed.ImmutablePayload.ImmutableRawInput);
            Assert.Single(factory.Receivers); Assert.Equal(1, receiver.ReadStarts); Assert.Equal(0, receiver.ChangeReserves);
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalAction); Assert.Equal(0, calls);
        }
        catch (Exception failure) { assertion = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(assertion, [read, draft.LastOriginalTask]); }
    }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("save")]
    [InlineData("draft")]
    public async Task FirstGoalFactoryException_PreservesOriginalFailureAndLaterSaveIntake(string entry)
    {
        var primary = new NotSupportedException("Synthetic original Goal factory failure");
        var factory = new FreshGoalDraftFactory { OnCreate = () => throw primary }; var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
        { Assert.Equal(nameof(IGoalService.AddAsync), method.Name); calls++; return Task.FromResult(Guid.NewGuid()); });
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateGoalFactoryEditor(service, factory, new RecordingNavigation(), lockState); SetSubmittedGoalFactoryInput(view);
        var draft = entry == "draft" ? view.DraftRecovery : null;
        Task? command = null, retry = null; OriginalActionFullTaskObserver? failedObservation = null, retryObservation = null;
        Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            if (entry == "snapshot") Assert.Same(primary, Record.Exception(() => view.CaptureRawRecoverySnapshot()));
            else if (draft is not null)
            {
                command = draft.ReadCommand.ExecuteAsync(null); await command;
                Assert.Same(primary, draft.FirstFailure); Assert.Null(draft.LastOriginalReservation); Assert.Null(draft.LastOriginalTask);
            }
            else
            {
                command = view.SaveCommand.ExecuteAsync(null); failedObservation = view.LastOriginalFullTaskObservation;
                Assert.Same(primary, await Record.ExceptionAsync(() => command)); verified.Add(command);
                Assert.Same(command, failedObservation!.ActualOriginalTask); await failedObservation.ActualObserverTask!;
                Assert.Same(primary, failedObservation.OriginalFailure); Assert.False(failedObservation.OriginalAwaitSucceeded);
                Assert.Null(failedObservation.ReportingFailure);
            }
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalActionCustody);
            Assert.False(view.IsSaving); Assert.Equal(0, calls); Assert.Single(factory.Receivers); Assert.Empty(factory.ReturnedStores);
            retry = view.SaveCommand.ExecuteAsync(null); retryObservation = view.LastOriginalFullTaskObservation;
            await retry; await retryObservation!.ActualObserverTask!;
            Assert.Equal(1, calls); Assert.True(view.LastOriginalMutation!.OriginalReturnObserved); Assert.False(view.IsSaving);
            Assert.Equal(2, factory.Receivers.Count); Assert.Single(factory.ReturnedStores);
            Assert.NotSame(factory.Receivers[0], factory.Receivers[1]);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null;
            await OriginalUiTaskSettlement.JoinAsync(assertion, [command, retry,
                failedObservation?.ActualOriginalTask, failedObservation?.ActualObserverBodyTask, failedObservation?.ActualObserverTask,
                view.LastOriginalMutation?.DomainTask, view.LastOriginalMutation?.OriginalUiBodyTask,
                retryObservation?.ActualOriginalTask, retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask], verified);
        }
    }

    [Theory]
    [InlineData("saving")]
    [InlineData("closing-snapshot")]
    [InlineData("closing-save")]
    [InlineData("closing-draft")]
    public async Task FirstGoalFactoryFinalPermission_RefusesBusyOrClosingBeforePublication(string entry)
    {
        var factory = new FreshGoalDraftFactory(); var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((method, _) =>
        { Assert.Equal(nameof(IGoalService.AddAsync), method.Name); calls++; return Task.FromResult(Guid.NewGuid()); });
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateGoalFactoryEditor(service, factory, new RecordingNavigation(), lockState); SetSubmittedGoalFactoryInput(view);
        var draft = entry == "closing-draft" ? view.DraftRecovery : null;
        Task? command = null, drain = null, retry = null; Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null, retryObservation = null;
        factory.OnCreate = () => { if (entry == "saving") view.IsSaving = true; else drain = _work.CloseAdmission(); };
        try
        {
            if (entry == "closing-snapshot") Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            else if (draft is not null)
            {
                command = draft.ReadCommand.ExecuteAsync(null); await command;
                Assert.IsType<InvalidOperationException>(draft.FirstFailure);
                Assert.Null(draft.LastOriginalReservation); Assert.Null(draft.LastOriginalTask);
            }
            else
            {
                command = view.SaveCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
                await command; await observation!.ActualObserverTask!;
                Assert.Same(command, observation.ActualOriginalTask); Assert.True(observation.OriginalAwaitSucceeded);
            }
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalActionCustody); Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, calls);
            if (entry == "saving")
            {
                Assert.NotNull(view.CurrentRawRecovery);
                view.IsSaving = false; retry = view.SaveCommand.ExecuteAsync(null);
                retryObservation = view.LastOriginalFullTaskObservation; await retry; await retryObservation!.ActualObserverTask!;
                Assert.Equal(1, calls); // A busy rejection cleared only its exact intake marker.
            }
            else Assert.Null(view.CurrentRawRecovery);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null;
            await OriginalUiTaskSettlement.JoinAsync(assertion, [command, drain, retry,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask,
                view.LastOriginalMutation?.DomainTask, view.LastOriginalMutation?.OriginalUiBodyTask,
                retryObservation?.ActualOriginalTask, retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask]);
        }
    }

    private AddEditGoalViewModel CreateGoalFactoryEditor(IGoalService service, FreshGoalDraftFactory factory,
        RecordingNavigation navigation, IAppLockState? lockState = null)
        => new(navigation, service, new FixedTime(), _work, formRecoveryStores: factory, recoveryLockState: lockState);

    private static void SetSubmittedGoalFactoryInput(AddEditGoalViewModel view)
    {
        view.SelectedTemplate = view.Templates.Single(item => item.Key == "education");
        view.Name = "Original reserve"; view.IconKey = "IconEducation";
        view.TargetAmount = 10m; view.TargetAmountText = "1,234.50";
        view.ManualSavedAmount = 3m; view.ManualSavedAmountText = "2.50";
        view.Currency = Currency.USD;
        view.StartDate = new(2026, 7, 4, 0, 0, 0, TimeSpan.FromHours(5.5));
        view.HasTargetDate = true; view.TargetDate = new(2028, 12, 31, 0, 0, 0, TimeSpan.FromHours(-4));
    }

    private sealed class FreshGoalDraftFactory : IFormRecoveryStoreFactory
    {
        internal Action? OnCreate { get; set; }
        internal List<RecoveryTestStores> Receivers { get; } = [];
        internal List<object> ReturnedStores { get; } = [];
        public IConditionalDocumentStore<FormRecoveryPayload<TInput>> Create<TInput>(
            FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class
        {
            var receiver = new RecoveryTestStores(); Receivers.Add(receiver);
            var callback = OnCreate; OnCreate = null; callback?.Invoke();
            var store = receiver.Create(slot, codec); ReturnedStores.Add(store); return store;
        }
        public string CreateRecordIdentity() => Receivers[^1].CreateRecordIdentity();
    }


    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _work.CloseAdmission();
        try { await _work.RequestStop(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await drain; }
        catch (Exception failure) { failures.Add(failure); }
        try { _work.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original fixture work retirement failed.", failures);
    }

    [Fact]
    public void Visit_InitiallyOwnsDirectConstructionAndInvalidatesPriorReadTokens()
    {
        using var visit = new PresentationVisit();
        var direct = visit.Capture();
        Assert.True(visit.IsCurrent(direct));
        visit.Leave();
        Assert.False(visit.IsCurrent(direct));
        Assert.True(direct.Token.IsCancellationRequested);
        visit.Enter();
        var next = visit.Capture();
        Assert.True(visit.IsCurrent(next));
        Assert.True(next.Version > direct.Version);
        visit.Enter();
        Assert.False(visit.IsCurrent(next));
        Assert.True(next.Token.IsCancellationRequested);
    }

    [Theory]
    [InlineData("account", false)]
    [InlineData("account", true)]
    [InlineData("budget", false)]
    [InlineData("budget", true)]
    [InlineData("goal", false)]
    [InlineData("goal", true)]
    public async Task RequestedEditorSave_AfterLockCannotNavigateOrPublishPrivateFailure(string kind, bool fail)
    {
        var committed = Completion<Guid>();
        var navigation = new RecordingNavigation();
        object?[]? requested = null;
        ViewModelBase editor;
        IAsyncRelayCommand save;
        Func<string> status;
        Func<string> draft;
        if (kind == "account")
        {
            var service = RecordingServiceProxy.Create<IAccountService>((method, args) =>
            {
                Assert.Equal(nameof(IAccountService.AddAsync), method.Name);
                requested = args;
                return committed.Task;
            });
            var account = new AddEditAccountViewModel(navigation, service, _work)
            { Name = "Private bank", InitialBalanceText = "125" };
            editor = account;
            save = account.SaveCommand;
            status = () => account.StatusText;
            draft = () => account.Name;
        }
        else if (kind == "budget")
        {
            var service = RecordingServiceProxy.Create<IBudgetService>((method, args) =>
            {
                Assert.Equal(nameof(IBudgetService.AddAsync), method.Name);
                requested = args;
                return committed.Task;
            });
            var budget = new AddEditBudgetViewModel(navigation, service, new FixedTime(), _work)
            { LimitAmountText = "125" };
            editor = budget;
            save = budget.SaveCommand;
            status = () => budget.StatusText;
            draft = () => budget.Category;
        }
        else
        {
            var service = RecordingServiceProxy.Create<IGoalService>((method, args) =>
            {
                Assert.Equal(nameof(IGoalService.AddAsync), method.Name);
                requested = args;
                return committed.Task;
            });
            var goal = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work)
            { Name = "Private reserve", TargetAmountText = "125" };
            editor = goal;
            save = goal.SaveCommand;
            status = () => goal.StatusText;
            draft = () => goal.Name;
        }

        Task? entering = null, saving = null, departure = null, body = null, envelope = null, child = null;
        Exception? assertion = null;
        var failures = new List<Exception>();
        var domainFailure = new InvalidOperationException("Private failure detail");
        var returnedId = Guid.NewGuid();
        try
        {
            entering = editor.OnNavigatedToAsync();
            await entering;
            saving = save.ExecuteAsync(null);
            if (editor is AddEditAccountViewModel account)
            {
                var original = account.LastOriginalMutation;
                body = original?.OriginalUiBodyTask;
                envelope = original?.OriginalTask;
                child = original?.DomainTask;
            }
            else if (editor is AddEditBudgetViewModel budget)
            {
                var original = budget.LastOriginalMutation;
                body = original?.OriginalUiBodyTask;
                envelope = original?.OriginalTask;
                child = original?.DomainTask;
            }
            else if (editor is AddEditGoalViewModel goal)
            {
                var original = goal.LastOriginalMutation;
                body = original?.OriginalUiBodyTask;
                envelope = original?.OriginalTask;
                child = original?.DomainTask;
            }
            else if (requested is not null) child = committed.Task;
            Assert.NotNull(requested);
            Assert.Equal(125m, kind == "account" ? requested![2] : requested![1]);
            departure = editor.OnNavigatedFromAsync();
            await departure;
            navigation.NavigateAndClear<LockViewModel>();
            if (fail) committed.SetException(domainFailure);
            else committed.SetResult(returnedId);
            await saving;

            Assert.Equal(typeof(LockViewModel), navigation.LastDestination);
            Assert.Equal(1, navigation.NavigationCount);
            Assert.Empty(status());
            Assert.Empty(draft());
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            // Release the actual entered child even when an earlier observation or departure fails.
            if (fail && requested is not null) committed.TrySetException(domainFailure);
            else committed.TrySetResult(returnedId);
            foreach (var task in new Task?[] { child, body, envelope, saving, entering, departure }
                .Where(item => item is not null).Cast<Task>().Distinct())
            {
                var failure = await Record.ExceptionAsync(() => task);
                if (failure is null || ReferenceEquals(failure, assertion)
                    || (assertion is null && ReferenceEquals(failure, domainFailure))) continue;
                if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            }
        }
        if (assertion is not null)
        {
            if (failures.Count != 0) throw new AggregateException(new[] { assertion }.Concat(failures));
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(assertion).Throw();
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count != 0) throw new AggregateException(failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturningBudgetOrGoalVisit_QueuesFreshReadAndRejectsOldSnapshot(bool goal)
    {
        var reads = 0;
        CancellationToken oldToken = default;
        var oldBudgets = Completion<IReadOnlyList<BudgetStatusDto>>();
        var oldGoals = Completion<IReadOnlyList<GoalProgressDto>>();
        ViewModelBase view;
        Func<string> visibleName;
        if (goal)
        {
            var service = RecordingServiceProxy.Create<IGoalService>((method, args) =>
            {
                Assert.Equal(nameof(IGoalService.GetAllProgressAsync), method.Name);
                if (++reads == 1) { oldToken = (CancellationToken)args![0]!; return oldGoals.Task; }
                return Task.FromResult<IReadOnlyList<GoalProgressDto>>([Goal("Newest reserve")]);
            });
            var list = new GoalListViewModel(new RecordingNavigation(), service);
            view = list;
            visibleName = () => Assert.Single(list.Goals).Name;
        }
        else
        {
            var service = RecordingServiceProxy.Create<IBudgetService>((method, args) =>
            {
                Assert.Equal(nameof(IBudgetService.GetAllStatusAsync), method.Name);
                if (++reads == 1) { oldToken = (CancellationToken)args![0]!; return oldBudgets.Task; }
                return Task.FromResult<IReadOnlyList<BudgetStatusDto>>([Budget("Newest budget")]);
            });
            var list = new BudgetListViewModel(new RecordingNavigation(), service);
            view = list;
            visibleName = () => Assert.Single(list.Budgets).CategoryDisplayName;
        }

        var oldVisit = view.OnNavigatedToAsync();
        await view.OnNavigatedFromAsync();
        var returningVisit = view.OnNavigatedToAsync();
        oldBudgets.SetResult([Budget("Old private budget")]);
        oldGoals.SetResult([Goal("Old private reserve")]);
        await Task.WhenAll(oldVisit, returningVisit);
        Assert.True(oldToken.IsCancellationRequested);
        Assert.Equal(2, reads);
        Assert.Equal(goal ? "Newest reserve" : "Newest budget", visibleName());
    }

    [Fact]
    public async Task BudgetHistory_AfterDepartureDoesNotPopulateDetachedCard()
    {
        var history = Completion<IReadOnlyList<BudgetRevisionDto>>();
        var service = RecordingServiceProxy.Create<IBudgetService>((method, _) => method.Name switch
        {
            nameof(IBudgetService.GetAllStatusAsync) => Task.FromResult<IReadOnlyList<BudgetStatusDto>>([Budget("Food")]),
            nameof(IBudgetService.GetHistoryAsync) => history.Task,
            _ => throw new NotSupportedException(method.Name),
        });
        var list = new BudgetListViewModel(new RecordingNavigation(), service);
        await list.OnNavigatedToAsync();
        var card = Assert.Single(list.Budgets);
        var pending = list.ShowHistoryCommand.ExecuteAsync(card);
        await list.OnNavigatedFromAsync();
        history.SetResult([new BudgetRevisionDto(Guid.NewGuid(), 1, BudgetRevisionKind.Created,
            "food", 125m, Currency.INR, Frequency.Monthly, new(2026, 9, 1), null, true,
            new(2026, 9, 1), new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc))]);
        await pending;
        Assert.Empty(card.HistoryItems);
        Assert.False(card.IsHistoryVisible);
        Assert.False(card.IsHistoryLoading);
        Assert.Empty(list.Budgets);
    }

    [Fact]
    public async Task AccountList_ReturningVisitQueuesFreshWorkspaceAfterOldPendingRead()
    {
        await RunAccountUiAsync(async () =>
        {
            var old = Completion<AccountWorkspaceDto>();
            var reads = 0;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountWorkspaceService.GetWorkspaceAsync), method.Name);
                return ++reads == 1 ? old.Task : Task.FromResult(Workspace("Newest bank"));
            });
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            Task? first = null;
            Task? departure = null;
            Task? next = null;
            Exception? observation = null;
            try
            {
                first = list.OnNavigatedToAsync();
                departure = list.OnNavigatedFromAsync();
                Assert.False(departure.IsCompleted);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                next = list.OnNavigatedToAsync();
                old.SetResult(Workspace("Old private bank"));
                await Task.WhenAll(first, next, departure);
                Assert.Equal(2, reads);
                Assert.Equal("Newest bank", Assert.Single(list.Accounts).Name);
                Assert.False(list.IsLoading);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                old.TrySetResult(Workspace("Released original"));
                await JoinAccountOriginalTasksAsync(observation, [first, next, departure]);
            }

        });
    }

    [Fact]
    public async Task ExpandedAccountDeparture_ClearsAndInvalidatesPendingChildDetail()
    {
        await RunAccountUiAsync(async () =>
        {
            var detailReady = Completion<AccountWorkspaceDetailDto?>();
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, _) => method.Name switch
            {
                nameof(IAccountWorkspaceService.GetWorkspaceAsync) => Task.FromResult(Workspace(account)),
                nameof(IAccountWorkspaceService.GetDetailAsync) => detailReady.Task,
                _ => throw new NotSupportedException(method.Name),
            });
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            Task? expanded = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                await list.OnNavigatedToAsync();
                expanded = list.SetExpandedWorkspaceAsync(true);
                var child = Assert.IsType<AccountWorkspaceDetailViewModel>(list.SelectedAccount);
                departure = list.OnNavigatedFromAsync();
                Assert.False(departure.IsCompleted);
                Assert.Null(list.SelectedAccount);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                Assert.Equal(Guid.Empty, child.AccountId);
                detailReady.SetResult(Detail(account));
                await Task.WhenAll(expanded, departure);
                Assert.Null(list.SelectedAccount);
                Assert.Empty(list.Accounts);
                Assert.Empty(child.CurrentBalanceText);
                Assert.Empty(child.RecentActivity);
                Assert.Equal(Guid.Empty, child.AccountId);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                detailReady.TrySetResult(Detail(account));
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [expanded, departure]);
            }

        });
    }

    [Fact]
    public async Task ThresholdSave_ForPreviousAccountDoesNotReloadNewSelection()
    {
        await RunAccountUiAsync(async () =>
        {
            var committed = Completion<bool>();
            var firstAccount = Account("First bank");
            var secondAccount = Account("Second bank");
            var reads = 0;
            Guid? savedId = null;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) =>
            {
                if (method.Name == nameof(IAccountWorkspaceService.GetDetailAsync))
                {
                    reads++;
                    return Task.FromResult<AccountWorkspaceDetailDto?>(Detail((Guid)args![0]! == firstAccount.Id ? firstAccount : secondAccount));
                }
                Assert.Equal(nameof(IAccountWorkspaceService.SaveThresholdsAsync), method.Name);
                savedId = (Guid)args![0]!;
                return committed.Task;
            });
            var child = new AccountWorkspaceDetailViewModel(workspace, new RecordingNavigation());
            await child.ConfigureAndLoadAsync(firstAccount.Id);
            child.MinimumThresholdEnabled = true;
            child.MinimumThresholdText = "50";
            Task? saving = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                saving = child.SaveThresholdsCommand.ExecuteAsync(null);
                await child.ConfigureAndLoadAsync(secondAccount.Id);
                Assert.False(saving.IsCompleted);
                committed.SetResult(true);
                await saving;
                Assert.Equal(firstAccount.Id, savedId);
                Assert.Equal(secondAccount.Id, child.AccountId);
                Assert.Equal("Second bank", child.AccountName);
                Assert.Empty(child.ThresholdStatusText);
                Assert.Equal(2, reads);
                departure = child.ClearForDepartureAsync();
                await departure;
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                committed.TrySetResult(true);
                departure ??= child.ClearForDepartureAsync();
                await JoinAccountOriginalTasksAsync(observation, [saving, departure]);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThresholdSave_UnexpectedIoFailureIsHandledOnlyByOriginalVisit(bool depart)
    {
        await RunAccountUiAsync(async () =>
        {
            var committed = Completion<bool>();
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, _) => method.Name switch
            {
                nameof(IAccountWorkspaceService.GetDetailAsync) => Task.FromResult<AccountWorkspaceDetailDto?>(Detail(account)),
                nameof(IAccountWorkspaceService.SaveThresholdsAsync) => committed.Task,
                _ => throw new NotSupportedException(method.Name),
            });
            var child = new AccountWorkspaceDetailViewModel(workspace, new RecordingNavigation());
            await child.ConfigureAndLoadAsync(account.Id);
            child.MinimumThresholdEnabled = true;
            child.MinimumThresholdText = "50";
            var saving = child.SaveThresholdsCommand.ExecuteAsync(null);
            var departure = depart ? child.ClearForDepartureAsync() : null;
            if (departure is not null) Assert.False(departure.IsCompleted);
            committed.SetException(new IOException("Local threshold storage is unavailable."));
            await saving;
            if (departure is not null) await departure;

            Assert.Equal(depart ? string.Empty : "Local threshold storage is unavailable.", child.ThresholdStatusText);
            Assert.Equal(depart ? Guid.Empty : account.Id, child.AccountId);
        });
    }

    [Fact]
    public async Task ReportsPicker_ReturningAfterLockDoesNotOpenOrExportData()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var picker = Completion<IUserFile?>();
            var file = new RecordingFile();
            var files = RecordingServiceProxy.Create<IUserFileService>((method, _) =>
            {
                Assert.Equal(nameof(IUserFileService.SaveFileAsync), method.Name);
                return picker.Task;
            });
            var exports = 0;
            var exporter = RecordingServiceProxy.Create<IPhaseOneReportExportService>((_, _) =>
            { exports++; return Task.CompletedTask; });
            var reports = new ReportsViewModel(null!, null!, exporter, files, new FixedTime());
            var saving = reports.ExportCsvCommand.ExecuteAsync(null);
            var departure = reports.OnNavigatedFromAsync();
            picker.SetResult(file);
            await saving;
            await departure;
            Assert.Equal(0, exports);
            Assert.Equal(0, file.OpenWriteCount);
            Assert.Equal(0, file.DeleteCount);
            Assert.True(file.IsDisposed);
            Assert.Empty(reports.ExportStatus);
        });
    }

    [Fact]
    public async Task AssistantResponse_AfterTabDepartureCannotOpenFeatureOrRetainPrivateHistory()
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(LocalAssistantChatHostTests));
        await session.Dispatch<bool>(async () =>
        {
            var response = Completion<LocalAssistantResultDto>();
            using var host = new LocalAssistantChatTestHost((_, _, _) => response.Task);
            host.Show();
            var view = host.Actor;
            await view.OnNavigatedToAsync();
            view.InputText = "open accounts";
            var sending = view.SendCommand.ExecuteAsync(null);
            Assert.Equal(1, host.ServiceCalls); // The stale-result case must actually enter the operation.
            await view.OnNavigatedFromAsync();
            response.SetResult(new("Private account summary", "accounts", false, false, false));
            await sending;
            Assert.Equal(0, host.OpenedFeatures);
            Assert.All(view.Messages, message => Assert.False(message.IsSensitive));
            Assert.False(view.IsStatusSensitive);
            Assert.Null(view.PendingFeatureId);
            Assert.Empty(view.InputText);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public void GoalRawInput_CopiesInvalidTextCachesTemplateAndOffsetsWithoutStartingAnAction()
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No Goal operation should enter."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work);
        vm.SelectedTemplate = vm.Templates.Single(item => item.Key == "education");
        vm.EditingId = Guid.NewGuid();
        vm.Name = "  raw reserve  ";
        vm.TargetAmount = 17.25m;
        vm.TargetAmountText = " 1,2 bad ";
        vm.ManualSavedAmount = 9m;
        vm.ManualSavedAmountText = " minus raw ";
        vm.Currency = Currency.USD;
        vm.StartDate = new(2024, 3, 9, 8, 30, 0, TimeSpan.FromHours(5.5));
        vm.TargetDate = new(2028, 7, 8, 17, 25, 0, TimeSpan.FromHours(-4));
        vm.HasTargetDate = false;
        var snapshot = vm.CaptureRawRecoverySnapshot();
        var raw = snapshot.ImmutablePayload.ImmutableRawInput;
        Assert.Equal(vm.EditingId, raw.EditingId);
        Assert.Equal("  raw reserve  ", raw.Name);
        Assert.Equal("education", raw.TemplateKey);
        Assert.Equal("Education", raw.TemplateDisplayName);
        Assert.Equal("IconEducation", raw.TemplateIconKey);
        Assert.Equal(" 1,2 bad ", raw.TargetAmountText);
        Assert.Equal(17.25m, raw.CachedTargetAmount);
        Assert.Equal(" minus raw ", raw.ManualSavedAmountText);
        Assert.Equal(9m, raw.CachedManualSavedAmount);
        Assert.Equal(vm.Currency, raw.Currency);
        Assert.Equal(vm.StartDate, raw.StartDate);
        Assert.Equal(vm.TargetDate, raw.TargetDate);
        Assert.False(raw.HasTargetDate);
        Assert.Equal(vm.IconKey, raw.IconKey);
        Assert.Null(vm.LastOriginalMutation);
        Assert.Equal(0, calls);
        vm.Name = "later change";
        Assert.Equal("  raw reserve  ", raw.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalOriginalAction_UsesCapturedInvariantCommaInputAndActualAddOrVoidReturn(bool editing)
    {
        var add = Completion<Guid>();
        var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        object?[]? requested = null;
        var service = RecordingServiceProxy.Create<IGoalService>((method, args) =>
        {
            Assert.Equal(editing ? nameof(IGoalService.UpdateAsync) : nameof(IGoalService.AddAsync), method.Name);
            requested = args;
            return editing ? update.Task : add.Task;
        });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        {
            Name = "  invariant reserve  ",
            TargetAmountText = " 1,2,3 ",
            ManualSavedAmountText = " 1,0 ",
            Currency = Currency.USD,
            IconKey = "IconEducation",
            HasTargetDate = true,
            StartDate = new(2020, 4, 12, 8, 0, 0, TimeSpan.FromHours(5.5)),
            TargetDate = new(2028, 7, 19, 17, 0, 0, TimeSpan.FromHours(-4))
        };
        if (editing) vm.EditingId = Guid.NewGuid();
        Task? command = null;
        AddEditGoalViewModel.OriginalGoalMutation? frame = null;
        Exception? observation = null;
        var returned = Guid.NewGuid();
        var priorCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            command = vm.SaveCommand.ExecuteAsync(null);
            frame = vm.LastOriginalMutation;
            Assert.NotNull(frame);
            Assert.NotNull(requested);
            Assert.Equal(" 1,2,3 ", frame.Raw.TargetAmountText);
            Assert.Equal(" 1,0 ", frame.Raw.ManualSavedAmountText);
            Assert.Equal(123m, frame.ParsedInput!.TargetAmount);
            Assert.Equal(10m, frame.ParsedInput.ManualSavedAmount);
            Assert.Equal("  invariant reserve  ", frame.ParsedInput.Name);
            Assert.Equal(new DateOnly(2020, 4, 12), frame.ParsedInput.EditorStartDate);
            Assert.Equal(new DateOnly(2028, 7, 19), frame.ParsedInput.TargetDate);
            Assert.Same(service, frame.OriginalService);
            Assert.Same(editing ? update.Task : add.Task, frame.DomainTask);
            Assert.Same(frame.OriginalTask, frame.Action!.ActualFullTask);
            Assert.NotSame(frame.DomainTask, frame.OriginalTask);
            Assert.NotSame(frame.OriginalUiBodyTask, frame.OriginalTask);
            Assert.False(frame.OriginalReturnObserved);
            Assert.False(frame.OriginalTask!.IsCompleted);
            if (editing)
            {
                Assert.Equal(vm.EditingId, requested![0]);
                Assert.Equal("  invariant reserve  ", requested[1]);
                Assert.Equal(123m, requested[2]);
                Assert.Equal(new DateOnly(2028, 7, 19), requested[3]);
                Assert.Equal("IconEducation", requested[4]);
                Assert.Equal(10m, requested[5]);
                update.SetResult();
            }
            else
            {
                Assert.Equal("  invariant reserve  ", requested![0]);
                Assert.Equal(123m, requested[1]);
                Assert.Equal(Currency.USD, requested[2]);
                Assert.Equal(new DateOnly(2028, 7, 19), requested[3]);
                Assert.Equal("IconEducation", requested[4]);
                Assert.Equal(10m, requested[5]);
                add.SetResult(returned);
            }
            await command;
            await OriginalTaskObservationAssertions.JoinAndAssertAsync(frame.OriginalTask!, frame.FullTaskObservation!);
            Assert.True(frame.OriginalReturnObserved);
            Assert.True(frame.Action.OriginalReturnObserved);
            if (editing) Assert.Null(frame.ActualReturnedValue);
            else Assert.Equal(returned, Assert.IsType<Guid>(frame.ActualReturnedValue));
            Assert.Same(frame.ActualReturnedValue, frame.Action.ActualReturnedValue);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            add.TrySetResult(returned); update.TrySetResult();
            System.Globalization.CultureInfo.CurrentCulture = priorCulture;
            await JoinGoalOriginalTasksAsync(observation, null,
                [frame?.DomainTask, frame?.OriginalUiBodyTask, frame?.OriginalTask, frame?.FullTaskObservation?.ActualObserverTask, command]);
        }
    }

    [Theory]
    [InlineData(false, false, "leave")]
    [InlineData(false, true, "leave")]
    [InlineData(true, false, "leave")]
    [InlineData(true, true, "leave")]
    [InlineData(false, false, "newvisit")]
    [InlineData(false, true, "newvisit")]
    [InlineData(true, false, "newvisit")]
    [InlineData(true, true, "newvisit")]
    [InlineData(false, false, "close")]
    [InlineData(false, true, "close")]
    [InlineData(true, false, "close")]
    [InlineData(true, true, "close")]
    public async Task GoalEnteredChild_RemainsOwnedAcrossVisitOrWorkRetirement(bool editing, bool fail, string retirement)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<GoalFormRawInput>.OriginalWork? custody = null;
        var add = Completion<Guid>();
        var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; return editing ? update.Task : add.Task; });
        var navigation = new RecordingNavigation();
        var vm = new AddEditGoalViewModel(navigation, service, new FixedTime(), _work)
        { Name = "original reserve", TargetAmountText = "125" };
        if (editing) vm.EditingId = Guid.NewGuid();
        Task? command = null, departure = null, entering = null, drain = null;
        AddEditGoalViewModel.OriginalGoalMutation? frame = null;
        Exception? observation = null;
        var expected = new InvalidOperationException("original Goal policy failure");
        var returned = Guid.NewGuid();
        try
        {
            command = vm.SaveCommand.ExecuteAsync(null);
            originalObservation = vm.LastOriginalFullTaskObservation;
            custody = vm.LastOriginalActionCustody;
            frame = vm.LastOriginalMutation;
            Assert.NotNull(frame);
            Assert.Equal(1, calls);
            Assert.Same(editing ? update.Task : add.Task, frame.DomainTask);
            custody = vm.LastOriginalActionCustody;
            Assert.False(vm.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, frame.Action!, frame.OriginalTask!, frame.OriginalUiBodyTask!, originalObservation!);
            if (retirement == "close") drain = _work.CloseAdmission();
            else
            {
                departure = vm.OnNavigatedFromAsync(); await departure;
                navigation.NavigateAndClear<LockViewModel>();
                Assert.Null(vm.CurrentRawRecovery);
                Assert.Null(vm.LastOriginalMutation);
                if (retirement == "newvisit")
                {
                    entering = vm.OnNavigatedToAsync(); await entering;
                    vm.Name = "new reserve";
                    var fresh = vm.CaptureRawRecoverySnapshot();
                    Assert.Equal("new reserve", fresh.ImmutablePayload.ImmutableRawInput.Name);
                }
            }
            Assert.True(custody!.HasOriginalCustody); Assert.False(vm.HasDraftRecoveryAdapter);
            Assert.False(frame.OriginalTask!.IsCompleted);
            if (fail)
            { if (editing) update.TrySetException(expected); else add.TrySetException(expected); }
            else
            { add.TrySetResult(returned); update.TrySetResult(); }
            await command;
            Assert.Equal(1, calls);
            Assert.True(custody!.HasOriginalCustody);
            Assert.Equal(retirement == "close" ? 0 : 1, navigation.NavigationCount);
            if (retirement == "close")
            {
                if (fail)
                    Assert.Contains("The save result is not confirmed. Review local records before taking further action.", vm.StatusText);
                else
                    Assert.Equal("Goal saved locally. Do not submit this save again.", vm.StatusText);
            }
            else
            {
                Assert.Empty(vm.StatusText);
            }
            if (fail)
            {
                Assert.Same(expected, frame.FirstFailure);
                Assert.False(frame.OriginalReturnObserved);
                Assert.False(frame.Action!.OriginalReturnObserved);
            }
            else
            {
                Assert.True(frame.OriginalReturnObserved);
                if (editing) Assert.Null(frame.ActualReturnedValue);
                else Assert.Equal(returned, Assert.IsType<Guid>(frame.ActualReturnedValue));
            }
            if (retirement == "newvisit") Assert.Equal("new reserve", vm.Name);
            if (retirement == "leave") Assert.Empty(vm.Name);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? vm.LastOriginalFullTaskObservation;
            if (fail && frame?.DomainTask is not null)
            { if (editing) update.TrySetException(expected); else add.TrySetException(expected); }
            // Settle the unused unentered gate successfully; only the actual child owns a fault.
            add.TrySetResult(returned); update.TrySetResult();
            await JoinGoalOriginalTasksAsync(observation, fail ? expected : null,
                [frame?.DomainTask, frame?.OriginalUiBodyTask, frame?.OriginalTask, command, departure, entering, drain, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask]);
        }
    }

    [Theory]
    [InlineData("", "125", "0")]
    [InlineData("reserve", " invalid ", "0")]
    [InlineData("reserve", "0", "0")]
    [InlineData("reserve", "125", " invalid ")]
    [InlineData("reserve", "125", "-1")]
    public async Task GoalInvalidSubmission_RetainsRawWithoutInventingADomainReturn(string name, string target, string manual)
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No invalid Goal operation should enter."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = name, TargetAmountText = target, ManualSavedAmountText = manual };
        await vm.SaveCommand.ExecuteAsync(null);
        var frame = Assert.IsType<AddEditGoalViewModel.OriginalGoalMutation>(vm.LastOriginalMutation);
        Assert.Equal(name, frame.Raw.Name);
        Assert.Equal(target, frame.Raw.TargetAmountText);
        Assert.Equal(manual, frame.Raw.ManualSavedAmountText);
        Assert.Null(frame.ParsedInput);
        Assert.Null(frame.DomainTask);
        Assert.False(frame.OriginalReturnObserved);
        Assert.False(frame.Action!.OriginalReturnObserved);
        Assert.NotEmpty(vm.StatusText);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GoalClosedWork_RefusesBeforeValidationRawPublicationOrDomainEntry()
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No refused Goal operation should enter."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = "", TargetAmountText = "raw invalid" };
        var notifications = 0;
        vm.PropertyChanged += (_, _) => notifications++;
        var drain = _work.CloseAdmission();
        var command = vm.SaveCommand.ExecuteAsync(null);
        var failure = await Record.ExceptionAsync(() => command);
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        await drain;
        Assert.Null(vm.LastOriginalMutation);
        Assert.Null(vm.CurrentRawRecovery);
        Assert.Equal(0, calls);
        Assert.Equal(0, notifications);
        Assert.Empty(vm.StatusText);
        Assert.False(vm.IsSaving);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalActualReturn_PrecedesThrowingFinalPresentation(bool editing)
    {
        var returned = Guid.NewGuid();
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
            editing ? Task.CompletedTask : Task.FromResult(returned));
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = "reserve", TargetAmountText = "125" };
        if (editing) vm.EditingId = Guid.NewGuid();
        var cleanup = new IOException("Original Goal presentation finalization failed.");
        vm.PropertyChanged += (_, args) =>
        { if (args.PropertyName == nameof(vm.IsSaving) && !vm.IsSaving) throw cleanup; };
        Task? command = null;
        AddEditGoalViewModel.OriginalGoalMutation? frame = null;
        Exception? observation = null;
        try
        {
            command = vm.SaveCommand.ExecuteAsync(null);
            frame = vm.LastOriginalMutation;
            var failure = await Record.ExceptionAsync(() => command);
            Assert.Same(cleanup, failure);
            Assert.NotNull(frame);
            Assert.True(frame.OriginalReturnObserved);
            Assert.True(frame.Action!.OriginalReturnObserved);
            if (editing) Assert.Null(frame.ActualReturnedValue);
            else Assert.Equal(returned, Assert.IsType<Guid>(frame.ActualReturnedValue));
            Assert.Same(cleanup, frame.FirstFailure);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            await JoinGoalOriginalTasksAsync(observation, cleanup,
                [frame?.DomainTask, frame?.OriginalUiBodyTask, frame?.OriginalTask, command]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalThrowingSetup_PreservesFailureWithoutFalseNullAndReleasesIntake(bool savingSetter)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<GoalFormRawInput>.OriginalWork? custody = null;
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; return Task.FromResult(Guid.NewGuid()); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = savingSetter ? "reserve" : "", TargetAmountText = "125" };
        var setup = new IOException("Original Goal setup callback failed.");
        var thrown = false;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!thrown && args.PropertyName == (savingSetter ? nameof(vm.IsSaving) : nameof(vm.StatusText)))
            { thrown = true; throw setup; }
        };
        vm.PropertyChanged += handler;
        Task? command = null;
        AddEditGoalViewModel.OriginalGoalMutation? frame = null;
        Exception? observation = null;
        try
        {
            command = vm.SaveCommand.ExecuteAsync(null);
            originalObservation = vm.LastOriginalFullTaskObservation;
            custody = vm.LastOriginalActionCustody; frame = vm.LastOriginalMutation;
            var failure = await Record.ExceptionAsync(() => command);
            Assert.Same(setup, failure);
            Assert.NotNull(frame);
            Assert.Null(frame.DomainTask);
            Assert.False(frame.OriginalReturnObserved);
            Assert.False(frame.Action!.OriginalReturnObserved);
            Assert.Same(setup, frame.FirstFailure);
            Assert.Equal(0, calls);
            custody = vm.LastOriginalActionCustody;
            Assert.False(vm.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, frame.Action!, frame.OriginalTask!, frame.OriginalUiBodyTask!, originalObservation!);
            Assert.Same(setup, custody!.FirstCaughtActionFailure);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? vm.LastOriginalFullTaskObservation;
            vm.PropertyChanged -= handler;
            await JoinGoalOriginalTasksAsync(observation, setup,
                [frame?.DomainTask, frame?.OriginalUiBodyTask, frame?.OriginalTask, command, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask]);
        }
        vm.Name = "next reserve";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GoalDeparture_DetachesRecoveryBeforeOriginalDraftNotificationFailure()
    {
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) => Task.FromResult(Guid.NewGuid()));
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = "private reserve" };
        var raw = vm.CaptureRawRecoverySnapshot();
        var failure = new IOException("Original Goal clear callback failed.");
        vm.PropertyChanged += (_, args) =>
        { if (args.PropertyName == nameof(vm.Name)) throw failure; };
        Task? departure = null;
        var observed = await Record.ExceptionAsync(() => departure = vm.OnNavigatedFromAsync());
        Assert.Same(failure, observed); // Original departure may throw before returning any Task.
        if (departure is not null) await departure;
        Assert.Null(vm.CurrentRawRecovery);
        Assert.Null(vm.LastOriginalMutation);
        Assert.Equal("private reserve", raw.ImmutablePayload.ImmutableRawInput.Name);
    }

    [Fact]
    public async Task GoalValidationDeparture_ReentryCannotPublishOrEnterTheOldDecision()
    {
        AddEditGoalViewModel? vm = null;
        AddEditGoalViewModel.OriginalGoalMutation? frame = null;
        Task? departure = null, command = null;
        var armed = false;
        var validations = 0;
        var calls = 0;
        var localizer = new GoalCallbackLocalizer((_, fallback) =>
        {
            if (armed)
            {
                validations++;
                frame = vm!.LastOriginalMutation;
                departure = vm.OnNavigatedFromAsync();
            }
            return fallback;
        });
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No departed Goal operation should enter."); });
        vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work, localizer)
        { Name = "", TargetAmountText = " raw invalid " };
        Exception? observation = null;
        armed = true;
        try
        {
            command = vm.SaveCommand.ExecuteAsync(null);
            await command;
            Assert.Equal(1, validations);
            Assert.NotNull(frame);
            Assert.Equal(" raw invalid ", frame.Raw.TargetAmountText);
            Assert.Null(frame.DomainTask);
            Assert.False(frame.OriginalReturnObserved);
            Assert.False(frame.Action!.OriginalReturnObserved);
            Assert.Null(vm.CurrentRawRecovery);
            Assert.Null(vm.LastOriginalMutation);
            Assert.Empty(vm.StatusText);
            Assert.Equal(0, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            armed = false;
            await JoinGoalOriginalTasksAsync(observation, null,
                [frame?.DomainTask, frame?.OriginalUiBodyTask, frame?.OriginalTask, command, departure]);
        }
    }

    [Fact]
    public async Task GoalSavingCallbackClose_DeniesTheNotYetEnteredOriginalDomainAction()
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("No closed Goal operation should enter."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = "reserve", TargetAmountText = "125" };
        Task? drain = null, command = null;
        AddEditGoalViewModel.OriginalGoalMutation? frame = null;
        Exception? observation = null;
        var callbacks = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.IsSaving) && vm.IsSaving)
            {
                callbacks++;
                frame = vm.LastOriginalMutation;
                drain = _work.CloseAdmission();
            }
        };
        try
        {
            command = vm.SaveCommand.ExecuteAsync(null);
            await command;
            Assert.Equal(1, callbacks);
            Assert.NotNull(frame);
            Assert.Null(frame.DomainTask);
            Assert.False(frame.OriginalReturnObserved);
            Assert.False(frame.Action!.OriginalReturnObserved);
            Assert.True(_work.IsClosing);
            Assert.Equal(0, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            await JoinGoalOriginalTasksAsync(observation, null,
                [frame?.DomainTask, frame?.OriginalUiBodyTask, frame?.OriginalTask, command, drain]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalTemplateNameCallback_CannotOverwriteASupersedingVisit(bool reenter)
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("Template choice does not enter Goal storage."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = "old reserve", IconKey = "IconSaving" };
        var oldRaw = vm.CaptureRawRecoverySnapshot();
        Task? departure = null, entering = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(vm.Name)) return;
            armed = false;
            departure = vm.OnNavigatedFromAsync();
            if (reenter)
            {
                entering = vm.OnNavigatedToAsync();
                vm.Name = "new reserve";
                vm.IconKey = "IconTravel";
                vm.TargetAmountText = "new raw amount";
            }
        };
        vm.PropertyChanged += callback;
        try
        {
            vm.SelectedTemplate = vm.Templates.Single(item => item.Key == "education");
            Assert.False(armed); // The real generated Name notification entered the callback.
            Assert.Null(vm.SelectedTemplate);
            Assert.Equal(reenter ? "new reserve" : string.Empty, vm.Name);
            Assert.Equal(reenter ? "IconTravel" : null, vm.IconKey);
            if (reenter)
            {
                var fresh = vm.CaptureRawRecoverySnapshot();
                Assert.NotSame(oldRaw.OriginalSession, fresh.OriginalSession);
                Assert.Equal("IconTravel", fresh.ImmutablePayload.ImmutableRawInput.IconKey);
                Assert.Equal("new raw amount", fresh.ImmutablePayload.ImmutableRawInput.TargetAmountText);
            }
            else Assert.Null(vm.CurrentRawRecovery);
            Assert.Equal(0, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            vm.PropertyChanged -= callback;
            await JoinGoalOriginalTasksAsync(observation, null, [departure, entering]);
        }
    }

    [Theory]
    [InlineData("EditingId", false)]
    [InlineData("EditingId", true)]
    [InlineData("Name", false)]
    [InlineData("Name", true)]
    public async Task GoalConfigureNotification_CannotOverwriteASupersedingVisit(string property, bool reenter)
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("Configuration does not enter Goal storage."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work)
        { Name = "before configuration" };
        var oldId = Guid.NewGuid();
        var newId = Guid.NewGuid();
        var newStart = new DateTimeOffset(2028, 3, 4, 8, 15, 0, TimeSpan.FromHours(3));
        var newTarget = new DateTimeOffset(2030, 6, 7, 17, 25, 0, TimeSpan.FromHours(-4));
        Task? departure = null, entering = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, args) =>
        {
            if (!armed || args.PropertyName != property) return;
            armed = false;
            departure = vm.OnNavigatedFromAsync();
            if (reenter)
            {
                entering = vm.OnNavigatedToAsync();
                vm.EditingId = newId;
                vm.Name = "new configured reserve";
                vm.TargetAmount = 345m;
                vm.ManualSavedAmount = 12m;
                vm.Currency = Currency.USD;
                vm.StartDate = newStart;
                vm.HasTargetDate = false;
                vm.TargetDate = newTarget;
                vm.IconKey = "IconTravel";
            }
        };
        vm.PropertyChanged += callback;
        try
        {
            vm.ConfigureForEdit(oldId, "old configured reserve", 999m, 111m, Currency.INR,
                new DateOnly(2020, 1, 2), new DateOnly(2025, 5, 6), "IconEducation");
            Assert.False(armed); // EditingId and Name are real generated notifying properties.
            Assert.Equal(reenter ? newId : (Guid?)null, vm.EditingId);
            Assert.Equal(reenter ? "new configured reserve" : string.Empty, vm.Name);
            Assert.Equal(reenter ? 345m : 0m, vm.TargetAmount);
            Assert.Equal(reenter ? 12m : 0m, vm.ManualSavedAmount);
            Assert.Equal(reenter ? "345" : "0", vm.TargetAmountText);
            Assert.Equal(reenter ? "12" : "0", vm.ManualSavedAmountText);
            Assert.Equal(reenter ? Currency.USD : Currency.INR, vm.Currency);
            Assert.False(vm.HasTargetDate);
            Assert.Equal(reenter ? "IconTravel" : null, vm.IconKey);
            if (reenter)
            {
                Assert.Equal(newStart, vm.StartDate);
                Assert.Equal(newTarget, vm.TargetDate);
                var raw = vm.CaptureRawRecoverySnapshot().ImmutablePayload.ImmutableRawInput;
                Assert.Equal(newId, raw.EditingId);
                Assert.Equal("new configured reserve", raw.Name);
                Assert.Equal(newTarget, raw.TargetDate);
            }
            else Assert.Null(vm.CurrentRawRecovery);
            Assert.Null(vm.LastOriginalMutation);
            Assert.Equal(0, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            vm.PropertyChanged -= callback;
            await JoinGoalOriginalTasksAsync(observation, null, [departure, entering]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoalConfigureBeforeNavigation_PreservesUnchangedDefaultOrInactiveEntry(bool inactive)
    {
        var calls = 0;
        var service = RecordingServiceProxy.Create<IGoalService>((_, _) =>
        { calls++; throw new InvalidOperationException("Configuration does not enter Goal storage."); });
        var vm = new AddEditGoalViewModel(new RecordingNavigation(), service, new FixedTime(), _work);
        Task? departure = null, entering = null;
        Exception? observation = null;
        var id = Guid.NewGuid();
        try
        {
            if (inactive) { departure = vm.OnNavigatedFromAsync(); await departure; }
            vm.ConfigureForEdit(id, "  configured reserve  ", 125.5m, 7.25m, Currency.USD,
                new DateOnly(2021, 4, 12), new DateOnly(2028, 7, 19), "IconEducation");
            Assert.Equal(id, vm.EditingId);
            Assert.Equal("  configured reserve  ", vm.Name);
            Assert.Equal("125.5", vm.TargetAmountText);
            Assert.Equal("7.25", vm.ManualSavedAmountText);
            Assert.Equal(Currency.USD, vm.Currency);
            Assert.Equal(new DateTime(2021, 4, 12), vm.StartDate.DateTime);
            Assert.Equal(new DateTime(2028, 7, 19), vm.TargetDate.DateTime);
            Assert.True(vm.HasTargetDate);
            Assert.Equal("IconEducation", vm.IconKey);
            if (inactive) Assert.Throws<InvalidOperationException>(() => vm.CaptureRawRecoverySnapshot());
            entering = vm.OnNavigatedToAsync(); await entering;
            var raw = vm.CaptureRawRecoverySnapshot().ImmutablePayload.ImmutableRawInput;
            Assert.Equal(id, raw.EditingId);
            Assert.Equal("  configured reserve  ", raw.Name);
            Assert.Equal(125.5m, raw.CachedTargetAmount);
            Assert.Equal(7.25m, raw.CachedManualSavedAmount);
            Assert.Equal(new DateTime(2021, 4, 12), raw.StartDate.DateTime);
            Assert.Null(vm.LastOriginalMutation);
            Assert.Equal(0, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally { await JoinGoalOriginalTasksAsync(observation, null, [departure, entering]); }
    }

    private sealed class GoalCallbackLocalizer(Func<string, string, string> callback) : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public string GetString(string key, string englishFallback) => callback(key, englishFallback);
        public void SetLanguage(AppLanguage language) { }
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
    }

    [Theory]
    [InlineData("success")]
    [InlineData("fault")]
    [InlineData("cancel")]
    public async Task AccountDeparture_BindsTheOriginalReturnedAfterSynchronousReentry(string outcome)
    {
        await RunAccountUiAsync(async () =>
        {
            var read = Completion<AccountWorkspaceDto>();
            AccountListViewModel? list = null;
            Task? departure = null;
            Task? original = null;
            Exception? observation = null;
            var calls = 0;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountWorkspaceService.GetWorkspaceAsync), method.Name);
                calls++;
                departure = list!.OnNavigatedFromAsync();
                Assert.Same(departure, list.OnNavigatedFromAsync());
                Assert.False(departure.IsCompleted);
                return read.Task;
            });
            list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            try
            {
                original = list.OnNavigatedToAsync();
                Assert.Equal(1, calls);
                Assert.NotNull(departure);
                Assert.False(original.IsCompleted);
                Assert.False(departure.IsCompleted);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                if (outcome == "fault") read.SetException(new IOException("Handled old read failure"));
                else if (outcome == "cancel") read.SetCanceled();
                else read.SetResult(Workspace("Retired private bank"));
                await original;
                await departure;
                Assert.Empty(list.Accounts);
                Assert.Empty(list.AccountActionStatus);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(Workspace("Released original"));
                await JoinAccountOriginalTasksAsync(observation, [original, departure]);
            }

        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccountDeparture_IsPublishedBeforeOriginalCancellationCallbacks(bool throwAfterReentry)
    {
        await RunAccountUiAsync(async () =>
        {
            var read = Completion<AccountWorkspaceDto>();
            var first = new IOException("Original cancellation callback");
            Task? nested = null;
            Task? original = null;
            Task? departure = null;
            Exception? terminal = null;
            Exception? observation = null;
            CancellationTokenRegistration registration = default;
            AccountListViewModel? list = null;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) =>
            {
                Assert.Equal(nameof(IAccountWorkspaceService.GetWorkspaceAsync), method.Name);
                registration = ((CancellationToken)args![1]!).Register(() =>
                {
                    nested = list!.OnNavigatedFromAsync();
                    if (throwAfterReentry) throw first;
                });
                return read.Task;
            });
            list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            try
            {
                original = list.OnNavigatedToAsync();
                departure = list.OnNavigatedFromAsync();
                Assert.Same(departure, nested);
                Assert.Same(departure, list.OnNavigatedFromAsync());
                Assert.False(departure.IsCompleted);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                Assert.False(list.IsLoading);
                read.SetResult(Workspace("Retired private bank"));
                await original;
                terminal = await Record.ExceptionAsync(() => departure);
                if (throwAfterReentry)
                    Assert.Contains(first, Assert.IsType<AggregateException>(terminal).Flatten().InnerExceptions);
                else Assert.Null(terminal);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(Workspace("Released original"));
                registration.Dispose();
                await JoinAccountOriginalTasksAsync(observation, [original, departure, nested], terminal);
            }

        });
    }

    [Theory]
    [InlineData("handled")]
    [InlineData("status")]
    [InlineData("busy")]
    public async Task AccountLoad_PreservesHandledStatusAndOriginalFirstWhenPresentationFails(string kind)
    {
        await RunAccountUiAsync(async () =>
        {
            var read = Completion<AccountWorkspaceDto>();
            var first = new IOException("Original Account read");
            var second = new InvalidOperationException("Original presentation failure");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => read.Task);
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            Task? original = null;
            Task? departure = null;
            Exception? terminal = null;
            Exception? observation = null;
            list.PropertyChanged += (_, args) =>
            {
                if ((kind == "status" && args.PropertyName == nameof(list.QueryErrorText)
                        && list.QueryErrorText == first.Message)
                    || (kind == "busy" && args.PropertyName == nameof(list.IsLoading) && !list.IsLoading))
                    throw second;
            };
            try
            {
                original = list.OnNavigatedToAsync();
                read.SetException(first);
                terminal = await Record.ExceptionAsync(() => original);
                if (kind == "handled")
                {
                    Assert.Null(terminal);
                    Assert.Equal(first.Message, list.QueryErrorText);
                    Assert.Equal(AccountListQueryState.Failure, list.QueryState);
                    Assert.Empty(list.AccountActionStatus);
                }
                else
                {
                    var errors = Assert.IsType<AggregateException>(terminal).InnerExceptions;
                    Assert.Same(first, errors[0]);
                    Assert.Same(second, errors[1]);
                }
                departure = list.OnNavigatedFromAsync();
                Assert.Empty(list.Accounts);
                Assert.Empty(list.AccountActionStatus);
                Assert.Empty(list.QueryErrorText);
                Assert.False(list.IsStale);
                Assert.False(list.CanRetryQuery);
                Assert.Same(terminal, await Record.ExceptionAsync(() => departure));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(Workspace("Released original"));
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], terminal);
            }

        });
    }

    [Fact]
    public async Task AccountSelection_ABAJoinsEveryOriginalChildRatherThanOnlyTheCurrentGuid()
    {
        await RunAccountUiAsync(async () =>
        {
            var a = Account("First bank");
            var b = Account("Second bank");
            var reads = new[] { Completion<AccountWorkspaceDetailDto?>(), Completion<AccountWorkspaceDetailDto?>(), Completion<AccountWorkspaceDetailDto?>() };
            var requested = new List<Guid>();
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) =>
            {
                if (method.Name == nameof(IAccountWorkspaceService.GetWorkspaceAsync))
                    return Task.FromResult(new AccountWorkspaceDto(Currency.INR, 250m, [], 2, 0,
                        [new(AccountWorkspaceGroup.Everyday, "Banks", 250m, [], [a, b])]));
                Assert.Equal(nameof(IAccountWorkspaceService.GetDetailAsync), method.Name);
                requested.Add((Guid)args![0]!);
                return reads[requested.Count - 1].Task;
            });
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            Task? expanded = null;
            Task? second = null;
            Task? third = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                await list.OnNavigatedToAsync();
                expanded = list.SetExpandedWorkspaceAsync(true);
                var oldA = Assert.IsType<AccountWorkspaceDetailViewModel>(list.SelectedAccount);
                second = list.ViewDetailsCommand.ExecuteAsync(list.Accounts[1]);
                var oldB = Assert.IsType<AccountWorkspaceDetailViewModel>(list.SelectedAccount);
                third = list.ViewDetailsCommand.ExecuteAsync(list.Accounts[0]);
                var newA = Assert.IsType<AccountWorkspaceDetailViewModel>(list.SelectedAccount);
                Assert.NotSame(oldA, newA);
                Assert.Equal([a.Id, b.Id, a.Id], requested);
                Assert.Equal(Guid.Empty, oldA.AccountId);
                Assert.Equal(Guid.Empty, oldB.AccountId);
                departure = list.OnNavigatedFromAsync();
                Assert.Null(list.SelectedAccount);
                Assert.Equal(Guid.Empty, newA.AccountId);
                Assert.False(departure.IsCompleted);
                reads[2].SetResult(Detail(a));
                await third;
                Assert.False(departure.IsCompleted);
                reads[1].SetResult(Detail(b));
                await second;
                Assert.False(departure.IsCompleted);
                reads[0].SetResult(Detail(a));
                await Task.WhenAll(expanded, departure);
                Assert.Empty(list.Accounts);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                foreach (var read in reads) read.TrySetResult(Detail(a));
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [expanded, second, third, departure]);
            }

        });
    }

    [Fact]
    public async Task AccountDeparture_TwoRealListenersRetainClearRefusalAndJoinOriginalRefresh()
    {
        await RunAccountUiAsync(async () =>
        {
            var read = Completion<AccountWorkspaceDto>();
            var calls = 0;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) =>
                ++calls == 1 ? Task.FromResult(Workspace("Private bank")) : read.Task);
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            Task? refresh = null;
            Task? nested = null;
            Task? departure = null;
            Exception? clearFailure = null;
            Exception? terminal = null;
            Exception? observation = null;
            var entered = false;
            System.Collections.ObjectModel.ObservableCollection<AccountCardViewModel>? observedAccounts = null;
            System.Collections.Specialized.NotifyCollectionChangedEventHandler listener = (_, args) =>
            {
                if (entered || args.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Reset) return;
                entered = true;
                nested = list.OnNavigatedFromAsync();
                try { observedAccounts!.Clear(); }
                catch (Exception failure) { clearFailure = failure; throw; }
            };
            System.Collections.Specialized.NotifyCollectionChangedEventHandler second = (_, _) => { };
            try
            {
                await list.OnNavigatedToAsync();
                refresh = list.RefreshCommand.ExecuteAsync(null);
                observedAccounts = list.Accounts;
                observedAccounts.CollectionChanged += listener;
                observedAccounts.CollectionChanged += second;
                departure = list.OnNavigatedFromAsync();
                Assert.Same(departure, nested);
                Assert.IsType<InvalidOperationException>(clearFailure);
                Assert.Empty(list.Accounts); // Current privacy state is the safe root, independent of failed nested Clear.
                Assert.NotSame(observedAccounts, list.Accounts);
                Assert.Empty(list.Groups);
                Assert.False(departure.IsCompleted);
                read.SetResult(Workspace("Retired private bank"));
                await refresh;
                terminal = await Record.ExceptionAsync(() => departure);
                Assert.Same(clearFailure, terminal); // Failure is retained; no successful-clear credit.
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                if (observedAccounts is not null)
                {
                    observedAccounts.CollectionChanged -= listener;
                    observedAccounts.CollectionChanged -= second;
                }
                read.TrySetResult(Workspace("Released original"));
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [refresh, departure, nested], terminal);
            }

        });
    }

    [Theory]
    [InlineData("archive")]
    [InlineData("lifecycle")]
    [InlineData("restore")]
    [InlineData("delete")]
    public async Task AccountEnteredMutation_IsJoinedWithoutNewCancellationOrOldReload(string action)
    {
        await RunAccountUiAsync(async () =>
        {
            var written = Completion<bool>();
            var deleted = Completion<AccountDeletionResult>();
            var account = Account("Private bank") with { IsArchived = action == "restore" };
            var calls = new List<(string Name, Guid Id)>();
            var reads = 0;
            object Record(string name, object?[]? args)
            {
                calls.Add((name, (Guid)args![0]!));
                Assert.False(((CancellationToken)args[^1]!).CanBeCanceled);
                return name == nameof(IAccountService.DeleteAsync) ? deleted.Task : written.Task;
            }
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, args) => Record(method.Name, args));
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) =>
            {
                if (method.Name == nameof(IAccountWorkspaceService.GetWorkspaceAsync))
                { reads++; return Task.FromResult(Workspace(account)); }
                return Record(method.Name, args);
            });
            var list = new AccountListViewModel(new RecordingNavigation(), accounts, null!, workspace);
            Task? original = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                await list.OnNavigatedToAsync();
                var card = Assert.Single(list.Accounts);
                if (action == "delete") await list.DeleteAccountCommand.ExecuteAsync(card);
                original = action switch
                {
                    "archive" => list.ArchiveAccountCommand.ExecuteAsync(account.Id),
                    "delete" => list.DeleteAccountCommand.ExecuteAsync(card),
                    _ => list.ChangeLifecycleCommand.ExecuteAsync(card),
                };
                Assert.Single(calls);
                Assert.Equal(account.Id, calls[0].Id);
                Assert.Equal(action == "delete" ? nameof(IAccountService.DeleteAsync)
                    : action == "restore" ? nameof(IAccountWorkspaceService.RestoreArchivedAsync)
                    : nameof(IAccountService.ArchiveAsync), calls[0].Name);
                departure = list.OnNavigatedFromAsync();
                Assert.False(original.IsCompleted);
                Assert.False(departure.IsCompleted);
                Assert.Empty(list.Accounts);
                written.SetResult(true);
                deleted.SetResult(AccountDeletionResult.Deleted);
                await Task.WhenAll(original, departure);
                Assert.Equal(1, reads);
                Assert.Empty(list.AccountActionStatus);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                written.TrySetResult(true);
                deleted.TrySetResult(AccountDeletionResult.Deleted);
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [original, departure]);
            }

        });
    }

    [Fact]
    public async Task AccountRangeCallback_IsOwnedWhileTheOriginalDetailReadIsHeld()
    {
        await RunAccountUiAsync(async () =>
        {
            var read = Completion<AccountWorkspaceDetailDto?>();
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountWorkspaceService.GetDetailAsync), method.Name);
                return read.Task;
            });
            var child = new AccountWorkspaceDetailViewModel(workspace, new RecordingNavigation());
            Task? original = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                original = child.ConfigureAndLoadAsync(account.Id);
                child.SelectedRangeChoice = child.RangeChoices[0];
                departure = child.ClearForDepartureAsync();
                Assert.Same(departure, child.ClearForDepartureAsync());
                Assert.False(departure.IsCompleted);
                Assert.Equal(Guid.Empty, child.AccountId);
                Assert.Empty(child.TrendBalances);
                read.SetResult(Detail(account));
                await Task.WhenAll(original, departure);
                Assert.Empty(child.RecentActivity);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(Detail(account));
                departure ??= child.ClearForDepartureAsync();
                await JoinAccountOriginalTasksAsync(observation, [original, departure]);
            }
        });
    }

    [Fact]
    public async Task AccountDeparture_AttemptsDetachAndClearAfterOriginalCancellationFailure()
    {
        await RunAccountUiAsync(async () =>
        {
            var read = Completion<AccountWorkspaceDto>();
            var first = new IOException("Original token callback");
            var second = new InvalidOperationException("Original detach failure");
            var removes = 0;
            Action? handler = null;
            var rates = RecordingServiceProxy.Create<ILiveExchangeRateSession>((method, args) =>
            {
                if (method.Name == "add_RatesChanged") { handler = (Action)args![0]!; return null; }
                Assert.Equal("remove_RatesChanged", method.Name);
                removes++;
                handler = null; // The fake supplier throws AFTER its actual removal.
                throw second;
            });
            CancellationTokenRegistration registration = default;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, args) =>
            {
                registration = ((CancellationToken)args![1]!).Register(() => throw first);
                return read.Task;
            });
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace, rates);
            Task? original = null;
            Task? departure = null;
            Exception? terminal = null;
            Exception? observation = null;
            try
            {
                original = list.OnNavigatedToAsync();
                Assert.NotNull(handler);
                departure = list.OnNavigatedFromAsync();
                Assert.Same(departure, list.OnNavigatedFromAsync());
                Assert.False(departure.IsCompleted);
                Assert.Equal(1, removes);
                Assert.Null(handler);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                Assert.False(list.IsLoading);
                read.SetResult(Workspace("Retired private bank"));
                await original;
                terminal = await Record.ExceptionAsync(() => departure);
                var errors = Assert.IsType<AggregateException>(terminal).InnerExceptions;
                Assert.Equal(2, errors.Count);
                Assert.Same(first, Assert.Single(Assert.IsType<AggregateException>(errors[0]).InnerExceptions));
                Assert.Same(second, errors[1]);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(Workspace("Released original"));
                registration.Dispose();
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], terminal);
            }

        });
    }

    [Fact]
    public async Task AccountSynchronousAttachFailure_RetainsFirstAndRetiresItsPartialSubscription()
    {
        await RunAccountUiAsync(async () =>
        {
            var first = new IOException("Original subscription setup");
            Action? handler = null;
            var removes = 0;
            var rates = RecordingServiceProxy.Create<ILiveExchangeRateSession>((method, args) =>
            {
                if (method.Name == "add_RatesChanged")
                {
                    handler = (Action)args![0]!;
                    throw first;
                }
                Assert.Equal("remove_RatesChanged", method.Name);
                removes++;
                handler = null;
                return null;
            });
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) =>
                throw new InvalidOperationException("Failed setup must not begin a read."));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace, rates);
            Task? original = null;
            Task? departure = null;
            Exception? terminal = null;
            Exception? observation = null;
            try
            {
                Assert.Same(first, Assert.Throws<IOException>(() => { original = list.OnNavigatedToAsync(); }));
                Assert.Null(original); // Genuine synchronous failure before a Task return, never a null replacement.
                Assert.NotNull(handler);
                departure = list.OnNavigatedFromAsync();
                Assert.Same(departure, list.OnNavigatedFromAsync());
                terminal = await Record.ExceptionAsync(() => departure);
                Assert.Same(first, terminal);
                Assert.Equal(1, removes);
                Assert.Null(handler);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], terminal);
            }

        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccountDeparture_PreservesOriginalBodyFirstBeforeLaterDetach(bool duringStatus)
    {
        await RunAccountUiAsync(async () =>
        {
            var first = new IOException("Original Account body");
            var presentation = new InvalidOperationException("Original safe-status publication");
            var cleanup = new IOException("Later original detach");
            var read = Completion<AccountWorkspaceDto>();
            Action? handler = null;
            var rates = RecordingServiceProxy.Create<ILiveExchangeRateSession>((method, args) =>
            {
                if (method.Name == "add_RatesChanged") { handler = (Action)args![0]!; return null; }
                Assert.Equal("remove_RatesChanged", method.Name);
                handler = null;
                throw cleanup;
            });
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => read.Task);
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace, rates);
            list.PropertyChanged += (_, args) =>
            {
                if (duringStatus && args.PropertyName == nameof(list.QueryErrorText)
                    && list.QueryErrorText == first.Message) throw presentation;
                if (!duringStatus && args.PropertyName == nameof(list.IsLoading) && list.IsLoading) throw first;
            };
            Task? original = null;
            Task? departure = null;
            Exception? bodyOutcome = null;
            Exception? retirementOutcome = null;
            Exception? observation = null;
            try
            {
                original = list.OnNavigatedToAsync();
                if (duringStatus) read.SetException(first);
                bodyOutcome = await Record.ExceptionAsync(() => original);
                if (duringStatus)
                {
                    var body = Assert.IsType<AggregateException>(bodyOutcome).InnerExceptions;
                    Assert.Same(first, body[0]);
                    Assert.Same(presentation, body[1]);
                }
                else Assert.Same(first, bodyOutcome);
                departure = list.OnNavigatedFromAsync();
                retirementOutcome = await Record.ExceptionAsync(() => departure);
                var ordered = Assert.IsType<AggregateException>(retirementOutcome).InnerExceptions;
                Assert.Equal(2, ordered.Count);
                Assert.Same(bodyOutcome, ordered[0]);
                Assert.Same(cleanup, ordered[1]);
                Assert.Null(handler);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                Assert.False(list.IsLoading);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(Workspace("Released original"));
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], bodyOutcome, retirementOutcome);
            }

        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccountDeparture_RetainsEveryGenuineCanceledRootAlongsideCleanupFault(bool failDetach)
    {
        await RunAccountUiAsync(async () =>
        {
            using var one = new CancellationTokenSource();
            using var two = new CancellationTokenSource();
            one.Cancel();
            two.Cancel();
            var canceled = new[] { new OperationCanceledException(one.Token), new OperationCanceledException(two.Token) };
            var cleanup = new IOException("Later detach fault");
            var calls = 0;
            var rates = RecordingServiceProxy.Create<ILiveExchangeRateSession>((method, _) =>
            {
                if (method.Name == "add_RatesChanged") return null;
                Assert.Equal("remove_RatesChanged", method.Name);
                if (failDetach) throw cleanup;
                return null;
            });
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) =>
                throw new InvalidOperationException("A canceled setup must not begin a service read."));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace, rates);
            Task? first = null;
            Task? second = null;
            Task? departure = null;
            Exception? firstOutcome = null;
            Exception? secondOutcome = null;
            Exception? retirementOutcome = null;
            Exception? observation = null;
            list.PropertyChanging += (_, args) =>
            {
                if (args.PropertyName != nameof(list.IsLoading)) return;
                var index = calls++;
                if (index == 0) second = list.RefreshCommand.ExecuteAsync(null);
                throw canceled[index];
            };
            try
            {
                first = list.OnNavigatedToAsync();
                Assert.NotNull(second);
                firstOutcome = await Record.ExceptionAsync(() => first);
                secondOutcome = await Record.ExceptionAsync(() => second);
                Assert.True(first.IsCanceled);
                Assert.True(second.IsCanceled);
                Assert.Equal(2, calls);
                departure = list.OnNavigatedFromAsync();
                retirementOutcome = await Record.ExceptionAsync(() => departure);
                Assert.Same(departure, list.OnNavigatedFromAsync());
                if (failDetach)
                {
                    Assert.True(departure.IsFaulted);
                    var outcomes = Assert.IsType<AggregateException>(retirementOutcome).InnerExceptions;
                    Assert.Equal(3, outcomes.Count);
                    Assert.Equal(one.Token, Assert.IsAssignableFrom<OperationCanceledException>(outcomes[0]).CancellationToken);
                    Assert.Equal(two.Token, Assert.IsAssignableFrom<OperationCanceledException>(outcomes[1]).CancellationToken);
                    Assert.Same(cleanup, outcomes[2]);
                }
                else
                {
                    Assert.True(departure.IsCanceled);
                    Assert.Equal(one.Token, Assert.IsAssignableFrom<OperationCanceledException>(retirementOutcome).CancellationToken);
                }
                Assert.True(first.IsCanceled);
                Assert.True(second.IsCanceled);
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                departure ??= list.OnNavigatedFromAsync();
                await JoinAccountOriginalTasksAsync(observation, [first, second, departure],
                    firstOutcome, secondOutcome, retirementOutcome);
            }

        });
    }

    private static async Task JoinAccountOriginalTasksAsync(Exception? observation,
        IEnumerable<Task?> originals, params Exception?[] expected)
    {
        var failures = new List<Exception>();
        foreach (var original in originals.Where(item => item is not null).Cast<Task>().Distinct())
        {
            var failure = await Record.ExceptionAsync(() => original);
            if (failure is null || expected.Any(item => ReferenceEquals(failure, item))
                || ReferenceEquals(failure, observation)) continue;
            if (original.IsCanceled && failure is OperationCanceledException canceled
                && expected.OfType<OperationCanceledException>().Any(item => item.CancellationToken == canceled.CancellationToken)) continue;
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        }
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original Account source-case settlement failed.", failures);
    }

    private static async Task JoinGoalOriginalTasksAsync(Exception? observation, Exception? expected,
        IEnumerable<Task?> originals)
    {
        var failures = new List<Exception>();
        foreach (var task in originals.Where(item => item is not null).Cast<Task>().Distinct())
        {
            var failure = await Record.ExceptionAsync(() => task);
            if (failure is null || ReferenceEquals(failure, observation)
                || (observation is null && ReferenceEquals(failure, expected))) continue;
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        }
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original Goal source-case settlement failed.", failures);
    }

    private static TaskCompletionSource<T> Completion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static BudgetStatusDto Budget(string name) => new(Guid.NewGuid(), "food", name,
        125m, 0m, 125m, Currency.INR, Frequency.Monthly, 0d, new(2026, 9, 1), new(2026, 9, 30));
    private static GoalProgressDto Goal(string name) => new(Guid.NewGuid(), name, 125m,
        0m, 125m, Currency.INR, 0d, null, null, true, null, false);
    private static AccountWorkspaceAccountDto Account(string name) => new(Guid.NewGuid(), name,
        AccountType.Savings, Currency.INR, 125m, 125m, null, false, 0, AccountWorkspaceGroup.Everyday,
        AccountReportRole.LiquidAsset, null, null, AccountBalanceThresholdState.Disabled);
    private static AccountWorkspaceDto Workspace(string name) => Workspace(Account(name));
    private static AccountWorkspaceDto Workspace(AccountWorkspaceAccountDto account) => new(Currency.INR,
        account.CurrentBalance, [], 1, 0, [new(AccountWorkspaceGroup.Everyday, "Cash and bank", account.CurrentBalance, [], [account])]);
    private static AccountWorkspaceDetailDto Detail(AccountWorkspaceAccountDto account) => new(account,
        Currency.INR, AccountTrendRange.NinetyDays, new(2026, 9, 1), new(2026, 9, 30),
        125m, 125m, 0m, 125m, 125m, 0, [], []);

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 30, 8, 0, 0, TimeSpan.Zero);
    }

    private sealed class RecordingFile : IUserFile
    {
        public string Name => "selected-report.csv";
        public int OpenWriteCount { get; private set; }
        public int DeleteCount { get; private set; }
        public bool IsDisposed { get; private set; }
        public Task<Stream> OpenReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default)
        { OpenWriteCount++; return Task.FromResult<Stream>(new MemoryStream()); }
        public Task DeleteAsync(CancellationToken ct = default) { DeleteCount++; return Task.CompletedTask; }
        public void Dispose() => IsDisposed = true;
    }

    private sealed class RecordingNavigation : INavigationService
    {
        public Type? LastDestination { get; private set; }
        public int NavigationCount { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<T>() where T : ViewModelBase { LastDestination = typeof(T); NavigationCount++; }
        public void NavigateTo<T>(Action<T> configure) where T : ViewModelBase => NavigateTo<T>();
        public void NavigateTo(ViewModelBase viewModel) { LastDestination = viewModel.GetType(); NavigationCount++; }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<T>() where T : ViewModelBase => NavigateTo<T>();
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AccountPublication_ChangingRetiresBeforeWorkspaceOrLegacyBackingCommit(bool legacy)
        => RunAccountUiAsync(async () =>
        {
            var account = Account("Private bank");
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) => method.Name switch
            {
                nameof(IAccountService.GetAllAsync) => Task.FromResult<IReadOnlyList<AccountSummaryDto>>(
                    [new(account.Id, account.Name, account.AccountType, account.Currency, account.CurrentBalance, null, false, 0)]),
                nameof(IAccountService.GetTotalBalanceAsync) => Task.FromResult(125m),
                _ => throw new InvalidOperationException("No mutation should enter."),
            });
            var current = RecordingServiceProxy.Create<ICurrentUserProvider>((method, _) => method.Name switch
            {
                nameof(ICurrentUserProvider.GetPreferredCurrencyAsync) => Task.FromResult(Currency.INR),
                _ => throw new InvalidOperationException("No additional user read should enter."),
            });
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace(account)));
            var list = new AccountListViewModel(new RecordingNavigation(), accounts, current, legacy ? null : workspace);
            Task? departure = null;
            var retired = false;
            list.PropertyChanging += (_, args) =>
            {
                if (retired || args.PropertyName != nameof(list.SummaryText)) return;
                retired = true;
                departure = list.OnNavigatedFromAsync();
                Assert.Empty(list.Accounts);
            };
            var (window, view) = ShowAccountView(list);
            Task? original = null;
            Exception? observation = null;
            try
            {
                original = list.OnNavigatedToAsync();
                await original;
                Assert.True(retired);
                await departure!;
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
                Assert.Empty(list.SummaryText);
                AssertCurrentAccountView(view, list);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [original, departure]);
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AccountPublication_TwoActualCollectionListenersSeeSafeCurrentViewDuringAddOrReset(bool reset)
        => RunAccountUiAsync(async () =>
        {
            var held = Completion<AccountWorkspaceDto>();
            var calls = 0;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) =>
                ++calls == 1 ? Task.FromResult(Workspace("Private bank")) : held.Task);
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var (window, view) = ShowAccountView(list);
            Task? refresh = null;
            Task? departure = null;
            Exception? expected = null;
            Exception? observation = null;
            System.Collections.ObjectModel.ObservableCollection<AccountCardViewModel>? old = null;
            var secondRan = false;
            System.Collections.Specialized.NotifyCollectionChangedEventArgs? capturedArgs = null;
            System.Collections.Specialized.NotifyCollectionChangedEventHandler first = (_, args) =>
            {
                capturedArgs = args;
                departure = list.OnNavigatedFromAsync();
                Assert.NotSame(old, list.Accounts);
                AssertCurrentAccountView(view, list);
            };
            System.Collections.Specialized.NotifyCollectionChangedEventHandler second = (_, args) =>
            {
                secondRan = true;
                Assert.Same(capturedArgs, args); // Old event arguments remain old; no revocation claim.
                AssertCurrentAccountView(view, list);
            };
            try
            {
                await list.OnNavigatedToAsync();
                refresh = list.RefreshCommand.ExecuteAsync(null);
                old = list.Accounts;
                var card = Assert.Single(old);
                old.CollectionChanged += first;
                old.CollectionChanged += second;
                if (reset) old.Clear(); else old.Add(card);
                Assert.True(secondRan);
                Assert.NotNull(departure);
                Assert.False(departure.IsCompleted);
                Assert.Empty(list.Accounts);
                if (!reset) Assert.Equal(2, old.Count); // Its nested Clear refused, while the active view is already safe.
                held.SetResult(Workspace("Retired response"));
                await refresh;
                expected = await Record.ExceptionAsync(() => departure);
                Assert.IsType<InvalidOperationException>(expected);
                AssertCurrentAccountView(view, list);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                if (old is not null) { old.CollectionChanged -= first; old.CollectionChanged -= second; }
                held.TrySetResult(Workspace("Released original"));
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [refresh, departure], expected);
            }
        });

    [Fact]
    public Task AccountPublication_ChangedNewRequestKeepsNewestArchivedIntent()
        => RunAccountUiAsync(async () =>
        {
            var filters = new List<bool>();
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, args) =>
            {
                var archived = (bool)args![0]!;
                filters.Add(archived);
                return Task.FromResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, archived ? 3 : 0, []));
            });
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var reentered = false;
            list.PropertyChanged += (_, args) =>
            {
                if (reentered || args.PropertyName != nameof(list.SummaryText) || list.SummaryText.Length == 0) return;
                reentered = true;
                list.ShowArchived = true;
            };
            var (window, view) = ShowAccountView(list);
            try
            {
                await list.OnNavigatedToAsync();
                await list.RefreshCommand.ExecuteAsync(null);
                Assert.True(reentered);
                Assert.True(filters[^1]);
                Assert.True(list.ShowArchived);
                Assert.Equal("0 active · 3 archived", list.SummaryText);
                AssertCurrentAccountView(view, list);
            }
            finally { await list.OnNavigatedFromAsync(); window.Close(); }
        });

    [Fact]
    public Task AccountPublication_PreparedChildIsRetainedBeforeSelectionChangingRetires()
        => RunAccountUiAsync(async () =>
        {
            var details = 0;
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, _) =>
            {
                if (method.Name == nameof(IAccountWorkspaceService.GetWorkspaceAsync)) return Task.FromResult(Workspace(account));
                details++;
                return Task.FromResult<AccountWorkspaceDetailDto?>(Detail(account));
            });
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            Task? departure = null;
            var retired = false;
            list.PropertyChanging += (_, args) =>
            {
                if (!retired && list.IsExpandedWorkspace && args.PropertyName == nameof(list.SelectedAccount))
                { retired = true; departure = list.OnNavigatedFromAsync(); }
            };
            var (window, view) = ShowAccountView(list);
            try
            {
                await list.OnNavigatedToAsync();
                await list.SetExpandedWorkspaceAsync(true);
                Assert.True(retired);
                await departure!;
                Assert.Equal(0, details);
                Assert.Null(list.SelectedAccount);
                AssertCurrentAccountView(view, list);
            }
            finally { await list.OnNavigatedFromAsync(); window.Close(); }
        });

    [Fact]
    public Task AccountPublication_ActualCardVisualUpdatesBeforeEarlierChangedListenerThrows()
        => RunAccountUiAsync(async () =>
        {
            var first = new IOException("Original Card publication listener");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace("Private bank")));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var (window, view) = ShowAccountView(list);
            Task? original = null;
            Task? departure = null;
            Exception? observation = null;
            var sawConfirm = false;
            AccountCardViewModel? card = null;
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (args.PropertyName != nameof(AccountCardViewModel.IsDeletePending) || !card!.IsDeletePending) return;
                window.UpdateLayout();
                sawConfirm = view.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, "Confirm"));
                Assert.True(sawConfirm);
                throw first;
            };
            try
            {
                await list.OnNavigatedToAsync();
                card = Assert.Single(list.Accounts);
                card.PropertyChanged += changed;
                original = list.DeleteAccountCommand.ExecuteAsync(card);
                Assert.Same(first, await Record.ExceptionAsync(() => original));
                Assert.True(sawConfirm);
                AssertCurrentAccountView(view, list);
                Assert.Empty(list.Accounts);
                departure = list.OnNavigatedFromAsync();
                Assert.Same(first, await Record.ExceptionAsync(() => departure));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                if (card is not null) card.PropertyChanged -= changed;
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], first);
            }
        });

    [Fact]
    public Task AccountPublication_StaleRowCannotConfirmButCurrentRowKeepsSameCardConfirmation()
        => RunAccountUiAsync(async () =>
        {
            var deletes = 0;
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.DeleteAsync), method.Name);
                deletes++;
                return Task.FromResult(AccountDeletionResult.Archived);
            });
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace(account)));
            var list = new AccountListViewModel(new RecordingNavigation(), accounts, null!, workspace);
            var (window, view) = ShowAccountView(list);
            try
            {
                await list.OnNavigatedToAsync();
                var card = Assert.Single(list.Accounts);
                var rowA = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                await rowA.DeleteCommand.ExecuteAsync(null);
                var rowB = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                Assert.NotSame(rowA, rowB);
                Assert.Same(card, rowB.Card);
                Assert.True(card.IsDeletePending);
                Assert.False(rowA.IsDeletePending); // Old row keeps its retained root's flags.
                Assert.True(rowB.IsDeletePending);
                Assert.Equal("Confirm", rowB.DeleteLabel);
                await rowA.DeleteCommand.ExecuteAsync(null);
                Assert.Equal(0, deletes);
                await rowB.DeleteCommand.ExecuteAsync(null);
                Assert.Equal(1, deletes);
                Assert.Contains("archived instead", list.AccountActionStatus);
                AssertCurrentAccountView(view, list);
            }
            finally { await list.OnNavigatedFromAsync(); window.Close(); }
        });

    [Fact]
    public Task AccountPublication_RowsKeepSharedBusyStateWithoutChangingDirectCommandPolicy()
        => RunAccountUiAsync(async () =>
        {
            var firstWrite = Completion<AccountDeletionResult>();
            var secondWrite = Completion<AccountDeletionResult>();
            var writes = 0;
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.DeleteAsync), method.Name);
                writes++;
                return writes == 1 ? firstWrite.Task : secondWrite.Task;
            });
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace(account)));
            var list = new AccountListViewModel(new RecordingNavigation(), accounts, null!, workspace);
            var (window, view) = ShowAccountView(list);
            Task? first = null;
            Task? second = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                await list.OnNavigatedToAsync();
                var card = Assert.Single(list.Accounts);
                var rowA = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                await rowA.DeleteCommand.ExecuteAsync(null); // Original confirmation, no write.
                var rowB = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                first = rowB.DeleteCommand.ExecuteAsync(null);
                Assert.Same(first, list.DeleteAccountCommand.ExecutionTask);
                Assert.Equal(1, writes);
                Assert.False(first.IsCompleted);

                list.SummaryText = "An unrelated current presentation";
                var rowC = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                Assert.NotSame(rowB, rowC);
                Assert.Same(card, rowC.Card);
                Assert.False(rowC.DeleteCommand.CanExecute(null));
                Assert.False(list.DeleteAccountCommand.CanExecute(card));
                await rowB.DeleteCommand.ExecuteAsync(null); // Old input never enters the shared command.
                Assert.Same(first, list.DeleteAccountCommand.ExecutionTask);
                Assert.Equal(1, writes);

                // Toolkit direct ExecuteAsync intentionally does not enforce CanExecute. Preserve
                // that original public caller behavior rather than inventing a write refusal.
                second = list.DeleteAccountCommand.ExecuteAsync(card);
                Assert.Equal(2, writes);
                Assert.NotSame(first, second);
                Assert.Same(second, list.DeleteAccountCommand.ExecutionTask);
                Assert.False(rowC.DeleteCommand.CanExecute(null));
                AssertCurrentAccountView(view, list);
                departure = list.OnNavigatedFromAsync();
                Assert.False(departure.IsCompleted);
                firstWrite.SetResult(AccountDeletionResult.Archived);
                await first;
                Assert.False(second.IsCompleted);
                Assert.False(list.DeleteAccountCommand.CanExecute(card));
                secondWrite.SetResult(AccountDeletionResult.Archived);
                await Task.WhenAll(second, departure);
                Assert.True(list.DeleteAccountCommand.CanExecute(card));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                firstWrite.TrySetResult(AccountDeletionResult.Archived);
                secondWrite.TrySetResult(AccountDeletionResult.Archived);
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [first, second, departure]);
            }
        });

    [Fact]
    public Task AccountPublication_SharedCommandNotificationFailureKeepsReturnedTaskAndDepartureDebt()
        => RunAccountUiAsync(async () =>
        {
            var write = Completion<AccountDeletionResult>();
            var first = new InvalidOperationException("original shared command notification");
            var writes = 0;
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.DeleteAsync), method.Name);
                writes++;
                return write.Task;
            });
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace(account)));
            var list = new AccountListViewModel(new RecordingNavigation(), accounts, null!, workspace);
            var (window, _) = ShowAccountView(list);
            EventHandler changed = (_, _) => throw first;
            Task? original = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                await list.OnNavigatedToAsync();
                var rowA = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                await rowA.DeleteCommand.ExecuteAsync(null);
                var rowB = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                list.DeleteAccountCommand.CanExecuteChanged += changed;
                var thrown = Assert.Throws<InvalidOperationException>(() => { _ = rowB.DeleteCommand.ExecuteAsync(null); });
                Assert.Same(first, thrown);
                list.DeleteAccountCommand.CanExecuteChanged -= changed;
                original = list.DeleteAccountCommand.ExecutionTask;
                Assert.NotNull(original);
                Assert.False(original.IsCompleted);
                Assert.Equal(1, writes);
                departure = list.OnNavigatedFromAsync();
                Assert.False(departure.IsCompleted);
                write.SetResult(AccountDeletionResult.Archived);
                await original;
                Assert.Same(first, await Record.ExceptionAsync(() => departure));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                list.DeleteAccountCommand.CanExecuteChanged -= changed;
                write.TrySetResult(AccountDeletionResult.Archived);
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], first);
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task AccountPublication_TerminalProducerCannotSettleDepartureBeforeOriginalCommandTail(bool useExecute, bool faultBody)
        => RunAccountUiAsync(async () =>
        {
            var body = new InvalidOperationException("original terminal body");
            var tail = new InvalidOperationException("later shared command notification");
            var account = Account("Private bank");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace(account)));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var (window, _) = ShowAccountView(list);
            AccountCardViewModel? card = null;
            Task? original = null;
            Task? departure = null;
            Exception? observation = null;
            Exception? retirement = null;
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (faultBody && args.PropertyName == nameof(AccountCardViewModel.IsDeletePending) && card!.IsDeletePending)
                    throw body;
            };
            EventHandler notified = (_, _) =>
            {
                original = list.DeleteAccountCommand.ExecutionTask;
                Assert.NotNull(original);
                Assert.True(original.IsCompleted);
                Assert.Equal(faultBody, original.IsFaulted);
                departure = list.OnNavigatedFromAsync();
                Assert.False(departure.IsCompleted); // The SAME invocation has not returned its toolkit tail.
                throw tail;
            };
            try
            {
                await list.OnNavigatedToAsync();
                card = Assert.Single(list.Accounts);
                card.PropertyChanged += changed;
                var row = Assert.Single(Assert.Single(list.Groups).PresentationAccounts);
                list.DeleteAccountCommand.CanExecuteChanged += notified;
                var thrown = Assert.Throws<InvalidOperationException>(() =>
                {
                    if (useExecute) row.DeleteCommand.Execute(null);
                    else _ = row.DeleteCommand.ExecuteAsync(null);
                });
                Assert.Same(tail, thrown);
                list.DeleteAccountCommand.CanExecuteChanged -= notified;
                Assert.Same(original, list.DeleteAccountCommand.ExecutionTask);
                Assert.NotNull(departure);
                retirement = await Record.ExceptionAsync(() => departure);
                if (faultBody)
                {
                    Assert.Same(body, await Record.ExceptionAsync(() => original!));
                    var ordered = Assert.IsType<AggregateException>(retirement).InnerExceptions;
                    Assert.Equal(2, ordered.Count);
                    Assert.Same(body, ordered[0]);
                    Assert.Same(tail, ordered[1]);
                }
                else
                {
                    await original!;
                    Assert.Same(tail, retirement);
                }
                Assert.Empty(list.Accounts);
                Assert.Empty(list.Groups);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                list.DeleteAccountCommand.CanExecuteChanged -= notified;
                if (card is not null) card.PropertyChanged -= changed;
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], body, tail, retirement);
            }
        });

    [Fact]
    public Task AccountPublication_StaleSnapshotCannotRewriteNewInputBinding()
        => RunAccountUiAsync(async () =>
        {
            var filters = new List<bool>();
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, args) =>
            {
                filters.Add((bool)args![0]!);
                return Task.FromResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, filters[^1] ? 3 : 0, []));
            });
            var navigation = new RecordingNavigation();
            var list = new AccountListViewModel(navigation, null!, null!, workspace);
            var (window, view) = ShowAccountView(list);
            try
            {
                await list.OnNavigatedToAsync();
                var old = list.Presentation;
                old.ShowArchived = true;
                await list.RefreshCommand.ExecuteAsync(null);
                var calls = filters.Count;
                old.ShowArchived = false;
                Assert.True(list.ShowArchived);
                Assert.Equal(calls, filters.Count);
                old.AddAccountCommand.Execute(null);
                Assert.Equal(0, navigation.NavigationCount);
                list.Presentation.AddAccountCommand.Execute(null);
                Assert.Equal(1, navigation.NavigationCount);
                Assert.True(view.FindControl<ToggleSwitch>("ArchivedToggle")!.IsChecked);
                var oldBindingSnapshot = list.Presentation;
                view.DataContext = null;
                view.DataContext = list; // SAME VM, genuinely new view-binding identity.
                Assert.NotSame(oldBindingSnapshot, list.Presentation);
                calls = filters.Count;
                oldBindingSnapshot.ShowArchived = false;
                oldBindingSnapshot.AddAccountCommand.Execute(null);
                Assert.True(list.ShowArchived);
                Assert.Equal(calls, filters.Count);
                Assert.Equal(1, navigation.NavigationCount);
                list.Presentation.ShowArchived = false;
                await list.RefreshCommand.ExecuteAsync(null);
                Assert.False(filters[^1]);
                Assert.False(list.ShowArchived);
                AssertCurrentAccountView(view, list);
            }
            finally { await list.OnNavigatedFromAsync(); window.Close(); }
        });

    [Fact]
    public Task AccountPublication_FailedOldViewDetachRetainsFirstAndDoesNotBindReplacement()
        => RunAccountUiAsync(async () =>
        {
            var first = new IOException("Original ItemsSource detach failure");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace("Private bank")));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var next = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var (window, view) = ShowAccountView(list);
            var groups = view.FindControl<ItemsControl>("AccountGroups")!;
            EventHandler<Avalonia.AvaloniaPropertyChangedEventArgs> failing = (_, args) =>
            { if (args.Property == ItemsControl.ItemsSourceProperty && args.NewValue is null) throw first; };
            try
            {
                await list.OnNavigatedToAsync();
                var old = list.Presentation;
                groups.PropertyChanged += failing;
                Assert.Same(first, Record.Exception(() => { view.DataContext = next; }));
                groups.PropertyChanged -= failing;
                Assert.Null(view.FindControl<Grid>("AccountPresentationRoot")!.DataContext);
                Assert.Null(groups.ItemsSource);
                Assert.Null(view.FindControl<AccountWorkspaceDetailView>("SelectedAccountDetail")!.DataContext);
                old.ShowArchived = true;
                Assert.False(list.ShowArchived);
                Assert.Empty(next.SummaryText); // No silent replacement binding/producer.
            }
            finally
            {
                groups.PropertyChanged -= failing;
                await list.OnNavigatedFromAsync();
                await next.OnNavigatedFromAsync();
                window.Close();
            }
        });

    [Fact]
    public Task AccountPublication_ApplyAndDetachFailuresStayHeldInOriginalViewBeforeReplacement()
        => RunAccountUiAsync(async () =>
        {
            var first = new IOException("Original ItemsSource apply failure");
            var cleanup = new InvalidOperationException("Original ItemsSource detach failure");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace("Private bank")));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var next = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            await list.OnNavigatedToAsync();
            var view = new AccountListView { DataContext = list };
            var groups = view.FindControl<ItemsControl>("AccountGroups")!;
            EventHandler<Avalonia.AvaloniaPropertyChangedEventArgs> failing = (_, args) =>
            {
                if (args.Property == ItemsControl.ItemsSourceProperty)
                    throw args.NewValue is null ? (Exception)cleanup : first;
            };
            groups.PropertyChanged += failing;
            var window = new Window { Content = view, Width = 700, Height = 700 };
            try
            {
                var failure = Assert.IsType<AggregateException>(Record.Exception(window.Show));
                Assert.Same(first, failure.InnerExceptions[0]);
                Assert.Same(cleanup, failure.InnerExceptions[1]);
                groups.PropertyChanged -= failing;
                view.DataContext = next;
                Assert.NotSame(next.Presentation, view.FindControl<Grid>("AccountPresentationRoot")!.DataContext);
                Assert.Null(groups.ItemsSource); // Setter committed in this concrete callback case; failure still remains debt.
                Assert.Empty(next.SummaryText);
                Assert.Empty(list.Accounts);
            }
            finally
            {
                groups.PropertyChanged -= failing;
                await list.OnNavigatedFromAsync();
                await next.OnNavigatedFromAsync();
                window.Close();
            }
        });

    [Fact]
    public Task AccountPublication_EarlierScalarChangedFailureStillClearsActualViewSources()
        => RunAccountUiAsync(async () =>
        {
            var first = new IOException("Original scalar Changed listener");
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(Workspace("Private bank")));
            var list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            // Installed before the actual view is constructed; public event listener order cannot rescue bindings.
            list.PropertyChanged += (_, args) =>
            { if (args.PropertyName == nameof(list.SummaryText) && list.SummaryText.Length != 0) throw first; };
            var (window, view) = ShowAccountView(list);
            Task? original = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                original = list.OnNavigatedToAsync();
                Assert.Same(first, await Record.ExceptionAsync(() => original));
                Assert.Empty(list.Accounts);
                Assert.Empty(list.SummaryText);
                AssertCurrentAccountView(view, list);
                departure = list.OnNavigatedFromAsync();
                Assert.Same(first, await Record.ExceptionAsync(() => departure));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                departure ??= list.OnNavigatedFromAsync();
                window.Close();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], first);
            }
        });

    [Fact]
    public Task AccountPublication_PreparationErrorIsSafeBeforeVirtualMessageFailureAndKeepsRawFirst()
        => RunAccountUiAsync(async () =>
        {
            var second = new InvalidOperationException("Original virtual Message getter failure");
            AccountListViewModel? list = null;
            AccountListView? view = null;
            var first = new AccountMessageFailure(() =>
            {
                Assert.Empty(list!.Accounts);
                AssertCurrentAccountView(view!, list);
                throw second;
            });
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((_, _) => Task.FromResult(
                new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, new AccountThrowingGroups(first))));
            list = new AccountListViewModel(new RecordingNavigation(), null!, null!, workspace);
            var shown = ShowAccountView(list);
            view = shown.View;
            Task? original = null;
            Task? departure = null;
            Exception? terminal = null;
            Exception? observation = null;
            try
            {
                original = list.OnNavigatedToAsync();
                terminal = await Record.ExceptionAsync(() => original);
                var ordered = Assert.IsType<AggregateException>(terminal).InnerExceptions;
                Assert.Same(first, ordered[0]);
                Assert.Same(second, ordered[1]);
                AssertCurrentAccountView(view, list);
                departure = list.OnNavigatedFromAsync();
                Assert.Same(terminal, await Record.ExceptionAsync(() => departure));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                departure ??= list.OnNavigatedFromAsync();
                shown.Window.Close();
                await JoinAccountOriginalTasksAsync(observation, [original, departure], terminal);
            }
        });

    private sealed class AccountMessageFailure(Func<string> message) : Exception
    {
        public override string Message => message();
    }

    private sealed class AccountThrowingGroups(Exception failure) : IReadOnlyList<AccountWorkspaceGroupDto>
    {
        public int Count => 1;
        public AccountWorkspaceGroupDto this[int index] => throw failure;
        public IEnumerator<AccountWorkspaceGroupDto> GetEnumerator() => throw failure;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static (Window Window, AccountListView View) ShowAccountView(AccountListViewModel source)
    {
        var view = new AccountListView { DataContext = source };
        var window = new Window { Content = view, Width = 700, Height = 700 };
        window.Show();
        window.UpdateLayout();
        return (window, view);
    }

    private static void AssertCurrentAccountView(AccountListView view, AccountListViewModel source)
    {
        Assert.Same(source.Presentation, view.FindControl<Grid>("AccountPresentationRoot")!.DataContext);
        Assert.Same(source.Groups, view.FindControl<ItemsControl>("AccountGroups")!.ItemsSource);
        Assert.Same(source.SelectedAccount, view.FindControl<AccountWorkspaceDetailView>("SelectedAccountDetail")!.DataContext);
        foreach (var group in source.Groups)
            Assert.Equal(group.Accounts, group.PresentationAccounts.Select(row => row.Card));
    }

    private static async Task RunAccountUiAsync(Func<Task> body)
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch<bool>(async () => { await body(); return true; }, CancellationToken.None);
    }

}
