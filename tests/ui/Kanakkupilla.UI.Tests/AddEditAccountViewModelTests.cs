using System.Globalization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Recovery;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class AddEditAccountViewModelTests : IAsyncLifetime
{
    [Fact]
    public async Task AccountOwned37_FiveNormalNoDomainDecisionsRecoverCapacityAfterExactReaderReturn()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            { calls++; throw new ApplicationException("No service invocation belongs to this normal local decision: " + method.Name); });
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(TimeProvider.System); state.Configure(false);
            var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, capturedWork, stores, state, recoveryRetentionScope: scope);
            for (var cycle = 0; cycle < 5; cycle++)
            {
                view.Name = "original item"; view.InitialBalance = 0m; view.InitialBalanceText = "004.50";
                var reader = new object(); AddEditAccountViewModel.OriginalAccountRead? read = null;
                FormRecoveryActions<AccountFormRawInput>.OriginalWork? custody = null;
                AddEditAccountViewModel.OriginalAccountMutation? receiver = null;
                Innvt.Framework.Core.Recovery.FormRecoverySession<AccountFormRawInput>? successorSession = null;
                var retained = new List<Task?>(); Task? command = null; Exception? first = null;
                var fired = false; var returnAttempted = false;
                System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
                {
                    if (fired || e.PropertyName != nameof(view.InitialBalance)) return;
                    fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                    receiver = Assert.IsType<AddEditAccountViewModel.OriginalAccountMutation>(custody.ActionReceiver);
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                    var leave = view.OnNavigatedFromAsync(); retained.Add(leave); Assert.True(leave.IsCompletedSuccessfully);
                    var enter = view.OnNavigatedToAsync(); retained.Add(enter); Assert.True(enter.IsCompletedSuccessfully);
                    view.Name = "successor item"; view.InitialBalance = 73.25m; view.InitialBalanceText = "successor raw";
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
                    Assert.Equal(73.25m, view.InitialBalance); Assert.Equal("successor raw", view.InitialBalanceText);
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
                    Assert.Equal(73.25m, view.InitialBalance); Assert.Equal("successor raw", view.InitialBalanceText);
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
    public async Task AccountEntry48_ReentrantDraftNotificationCannotEnterOrDisableSuccessor(bool throwAfter, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            { Assert.Equal(nameof(IAccountService.AddAsync), method.Name); entered.TrySetResult(); return child.Task; });

            var navigation = new RecordingNavigationService(); var view = new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
            var adapter = view.DraftRecovery; var expectedEdit = Guid.NewGuid(); var expectedText = "preconfigured successor raw";
            var failure = new IOException("old entry notification"); var fired = false;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            Task? entry = null, successorEntry = null;
            AddEditAccountViewModel.OriginalAccountMutation? original = null;
            void ConfigureSuccessor()
            {
                if (fired) return; fired = true;
                view.EditingId = expectedEdit; view.Name = "successor"; view.InitialBalance = 73.25m; view.InitialBalanceText = expectedText;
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
                Assert.Equal(73.25m, view.InitialBalance); Assert.Equal(expectedText, view.InitialBalanceText);
                var snapshot = view.CaptureRawRecoverySnapshot(); var successorAdapter = view.DraftRecovery;
                Assert.NotSame(original!.Session, snapshot.OriginalSession); Assert.NotSame(adapter, successorAdapter);
                Assert.False(original.OriginalTask!.IsCompleted); Assert.False(child.Task.IsCompleted);
                Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null));
                if (throwAfter) Assert.Same(failure, adapter.FirstFailure);
                child.TrySetResult(Guid.NewGuid()); await saving;
                Assert.Same(snapshot, view.CurrentRawRecovery); Assert.Same(successorAdapter, view.DraftRecovery);
                Assert.Equal(expectedText, view.InitialBalanceText); Assert.True(view.SaveCommand.CanExecute(null));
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
    public async Task AccountSave49_PredomainPublicationFailurePublishesFinalEligibleButtonState(bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var calls = 0; var failure = new ApplicationException("one original pre-domain saving notice");
            var service = RecordingServiceProxy.Create<IAccountService>((_, _) => { calls++; return Task.FromResult(Guid.NewGuid()); });
            var navigation = new RecordingNavigationService();
            var view = owned ? new AddEditAccountViewModel(navigation, service, _work, stores, unlocked, recoveryRetentionScope: scope) : new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
            var states = new List<bool>(); var thrown = false; var reader = new object();
            AddEditAccountViewModel.OriginalAccountRead? issued = null; AddEditAccountViewModel.OriginalAccountMutation? original = null;
            FormRecoveryActions<AccountFormRawInput>.OriginalWork? custody = null;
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
    public async Task AccountSave49_FinalOutcomeNotificationExposesKnownOrUnconfirmedTruth(string outcome, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new ApplicationException("original unhandled outcome notification boundary");
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; var notifications = new List<(string Text, bool Known, bool Entered, bool Busy)>();
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IAccountService.UpdateAsync) : nameof(IAccountService.AddAsync), method.Name);
                calls++; entered.TrySetResult(); return editing ? update.Task : add.Task;
            });
            var navigation = new RecordingNavigationService { Navigate = () => { if (outcome == "navigation") throw failure; } }; var view = new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
            if (editing) view.EditingId = Guid.NewGuid();
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (e.PropertyName == nameof(view.StatusText))
                    notifications.Add((view.StatusText, view.HasKnownSubmissionReturn, view.HasEnteredSubmission, view.IsSaving));
            };
            view.PropertyChanged += changed;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            AddEditAccountViewModel.OriginalAccountMutation? original = null;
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
    public async Task AccountOwned37_SameFamilyAcrossTransientOwnersRefusesFourthUnknownOriginal()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var failure = new InvalidOperationException("original domain outcome is unresolved");
            var domains = new List<Task>(); var retained = new List<Task?>(); var verified = new HashSet<Task>();
            var reads = new List<(AddEditAccountViewModel View, AddEditAccountViewModel.OriginalAccountRead Read, object Borrower)>();
            var calls = 0; Exception? first = null;
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.AddAsync), method.Name); calls++;
                var actual = Task.FromException<Guid>(failure); domains.Add(actual); return actual;
            });
            try
            {
                for (var index = 0; index < 3; index++)
                {
                    var navigation = new RecordingNavigationService(); var view = new AddEditAccountViewModel(navigation, service, _work, stores, unlocked, recoveryRetentionScope: scope); view.Name = "original"; view.InitialBalanceText = "004.50";
                    var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                    var borrower = new object(); Assert.True(view.TryBorrowLastOriginalAction(borrower, out var read));
                    var original = Assert.IsType<AddEditAccountViewModel.OriginalAccountRead>(read); reads.Add((view, original, borrower));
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
                var navigation4 = new RecordingNavigationService(); var fourth = new AddEditAccountViewModel(navigation4, service, _work, stores, unlocked, recoveryRetentionScope: scope);
                var view4 = fourth; view4.Name = "original"; view4.InitialBalanceText = "004.50";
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
    public async Task AccountDeparture48_PrivacyRetiresBeforeCallbackAndCannotLeaveSuccessor(string boundary, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var domain = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            { Assert.Equal(nameof(IAccountService.AddAsync), method.Name); entered.TrySetResult(); return domain.Task; });

            var navigation = new RecordingNavigationService(); var view = new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
            var oldAdapter = view.DraftRecovery;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var primary = new IOException("old draft notification cleanup");
            var fired = false; var privacyBeforeCallback = false; var expectedText = "successor exact raw";
            Task? departure = null, successorEntry = null;
            FormRecoverySnapshot<AccountFormRawInput>? successor = null;
            FormRecoveryActions<AccountFormRawInput>? successorAdapter = null;
            AddEditAccountViewModel.OriginalAccountMutation? original = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                privacyBeforeCallback = view.Name == string.Empty && view.InitialBalance == 0m && view.InitialBalanceText == "0";
                successorEntry = view.OnNavigatedToAsync(); retained.Add(successorEntry);
                view.Name = "successor"; view.InitialBalance = 73.25m; view.InitialBalanceText = expectedText;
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
                Assert.Equal(73.25m, view.InitialBalance); Assert.Equal(expectedText, view.InitialBalanceText);

                await successorEntry!;
                successor ??= view.CaptureRawRecoverySnapshot(); successorAdapter ??= view.DraftRecovery;
                Assert.Same(successor, view.CurrentRawRecovery); Assert.Same(successorAdapter, view.DraftRecovery);
                Assert.NotSame(original.Session, successor.OriginalSession);
                Assert.Equal(expectedText, successor.ImmutablePayload.ImmutableRawInput.InitialBalanceText);
                if (boundary == "draft-throw") Assert.Same(primary, oldAdapter.FirstFailure);
                else Assert.Null(departureFailure);
                domain.TrySetResult(Guid.NewGuid()); await saving;
                Assert.Equal(expectedText, view.InitialBalanceText); Assert.Same(successor, view.CurrentRawRecovery);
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
    public async Task AccountSave50_ChangingCannotCommitIntoCallbackCreatedSuccessor(string boundary)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0; var failure = new InvalidOperationException("original handled domain failure");
            var successorDomain = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.AddAsync), method.Name); calls++;
                Task<Guid> task = boundary == "error-status" ? Task.FromException<Guid>(failure)
                    : calls == 1 ? Task.FromResult(Guid.NewGuid()) : successorDomain.Task;
                retained.Add(task); return task;
            });
            var navigation = new RecordingNavigationService();
            var view = new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
            view.StatusText = "old validation";
            var expectedText = boundary == "final-saving" ? "73.25" : "successor exact raw";
            var fired = false; Task? command = null, successorSave = null;
            AddEditAccountViewModel.OriginalAccountMutation? original = null, successorOriginal = null;
            object? successorSnapshot = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                original = view.LastOriginalMutation;
                retained.Add(view.OnNavigatedFromAsync()); retained.Add(view.OnNavigatedToAsync());
                view.Name = "successor"; view.InitialBalance = 73.25m; view.InitialBalanceText = expectedText;
                view.StatusText = "successor status";
                if (boundary == "final-saving")
                {

                    successorSave = view.SaveCommand.ExecuteAsync(null); retained.Add(successorSave); successorOriginal = view.LastOriginalMutation;
                }
                successorSnapshot = view.CurrentRawRecovery;
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired) return;
                var hit = boundary switch
                {
                    "cache" => e.PropertyName == nameof(view.InitialBalance),
                    "cache-text" => e.PropertyName == nameof(view.InitialBalanceText),
                    "status" => e.PropertyName == nameof(view.StatusText) && !view.IsSaving,
                    "saving" => e.PropertyName == nameof(view.IsSaving) && !view.IsSaving,
                    "final-saving" => e.PropertyName == nameof(view.IsSaving) && view.IsSaving,
                    "error-status" => e.PropertyName == nameof(view.StatusText) && view.IsSaving,
                    _ => false,
                };
                if (hit) EnterSuccessor();
            };
            view.PropertyChanging += changing;
            try
            {
                command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.True(fired); Assert.NotNull(original);
                Assert.Equal(73.25m, view.InitialBalance); Assert.Equal(expectedText, view.InitialBalanceText);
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

                if (successorSnapshot is not null) Assert.Same(successorSnapshot, view.CurrentRawRecovery);
                var current = view.CaptureRawRecoverySnapshot();
                Assert.Equal(expectedText, current.ImmutablePayload.ImmutableRawInput.InitialBalanceText);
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
    public async Task AccountSave49_EnteredOriginalCannotRepeatAfterHandledOutcome(string outcome, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new InvalidOperationException("original entered outcome remains owned");
            var returned = Guid.NewGuid(); var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; Task? domain = null;
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IAccountService.UpdateAsync) : nameof(IAccountService.AddAsync), method.Name);
                calls++; entered.TrySetResult();
                if (outcome == "sync") throw failure;
                domain = outcome == "domain" ? (editing ? Task.FromException(failure) : Task.FromException<Guid>(failure))
                    : editing ? update.Task : add.Task;
                return domain;
            });
            var navigation = new RecordingNavigationService { Navigate = () => { if (outcome == "navigation") throw failure; } };
            var view = new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
            if (editing) view.EditingId = Guid.NewGuid();
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            AddEditAccountViewModel.OriginalAccountMutation? original = null;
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
                view.Name = "corrected"; view.InitialBalanceText = "7.25";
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
    public async Task AccountSave49_ValidationCorrectionAndGenuineNewVisitAdmitNewOriginals()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            { Assert.Equal(nameof(IAccountService.AddAsync), method.Name); calls++; return Task.FromResult(Guid.NewGuid()); });
            var navigation = new RecordingNavigationService(); var view = new AddEditAccountViewModel(navigation, service, _work); view.Name = "original"; view.InitialBalanceText = "004.50";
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
                view.Name = "corrected"; view.InitialBalanceText = "7.25";
                var corrected = view.SaveCommand.ExecuteAsync(null); retained.Add(corrected); await corrected; RetainOriginal();
                Assert.Equal(1, calls); Assert.True(view.HasKnownSubmissionReturn);
                var departing = view.OnNavigatedFromAsync(); retained.Add(departing); await departing;
                var entering = view.OnNavigatedToAsync(); retained.Add(entering); await entering;
                Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null)); view.Name = "corrected"; view.InitialBalanceText = "7.25";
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
    public async Task AccountOwned37_ActualReturnAndIssuedReaderGateCleanRetirement(bool editing)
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
            var service = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IAccountService.UpdateAsync) : nameof(IAccountService.AddAsync), method.Name);
                calls++; entered.TrySetResult(); return editing ? update.Task : add.Task;
            });
            var navigation = new RecordingNavigationService(); var view = new AddEditAccountViewModel(navigation, service, _work, stores, unlocked, recoveryRetentionScope: scope); view.Name = "original"; view.InitialBalanceText = "004.50";
            if (editing) view.EditingId = Guid.NewGuid();
            var reader = new object(); AddEditAccountViewModel.OriginalAccountRead? read = null;
            FormRecoveryActions<AccountFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.UsesOwnedRecovery); Assert.Same(scope, view.OriginalRecoveryRetentionScope);
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                custody = Assert.IsType<AddEditAccountViewModel.OriginalAccountRead>(read).Custody;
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

    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    // Source32 regression cases: source authored here; execution waits for the final coding gate.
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
    public async Task FirstAccountDraftFactoryReentry_PreservesTheNewerSession(string scenario)
    {
        var factory = new FreshAccountDraftFactory();
        var service = new RecordingAccountService();
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(true); lockState.Unlock();
        var view = new AddEditAccountViewModel(navigation, service, _work, factory, lockState)
        { Name = "Original account", InitialBalanceText = "10" };
        var oldDraft = scenario.StartsWith("draft", StringComparison.Ordinal) ? view.DraftRecovery : null;
        FormRecoverySnapshot<AccountFormRawInput>? newer = null;
        OriginalActionFullTaskObserver? observation = null;
        var retained = new List<Task?>();
        Task? command = null;
        Exception? assertion = null;
        factory.OnCreate = () =>
        {
            observation = view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask);
            retained.Add(observation?.ActualObserverBodyTask);
            retained.Add(observation?.ActualObserverTask);
            if (scenario.Contains("newvisit", StringComparison.Ordinal))
            {
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
                Assert.True(leave.IsCompletedSuccessfully);
                var enter = view.OnNavigatedToAsync(); retained.Add(enter);
                Assert.True(enter.IsCompletedSuccessfully);
            }
            var identical = scenario.EndsWith("identical", StringComparison.Ordinal);
            view.Name = identical ? "Original account" : "Newer account";
            view.InitialBalanceText = identical ? "10" : "invalid newer raw";
            if (scenario.Contains("newvisit-identical", StringComparison.Ordinal))
                return; // Same raw and null session after navigation isolate the captured visit guard.
            newer = view.CaptureRawRecoverySnapshot();
        };
        try
        {
            if (scenario.StartsWith("snapshot", StringComparison.Ordinal))
                Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            else if (oldDraft is not null)
            {
                command = oldDraft.ReadCommand.ExecuteAsync(null); retained.Add(command);
                await command;
                Assert.IsType<InvalidOperationException>(oldDraft.FirstFailure);
                Assert.Null(oldDraft.LastOriginalReservation); Assert.Null(oldDraft.LastOriginalTask);
            }
            else
            {
                command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                await command;
                Assert.NotNull(observation);
                Assert.NotNull(observation!.ActualOriginalTask);
                Assert.Same(command, observation.ActualOriginalTask);
                await observation.ActualOriginalTask!;
                await observation.ActualObserverTask!;
                Assert.True(observation.OriginalAwaitSucceeded);
                Assert.Null(observation.OriginalFailure); Assert.Null(observation.ReportingFailure);
            }
            var expectedName = scenario.EndsWith("identical", StringComparison.Ordinal) ? "Original account" : "Newer account";
            var expectedText = scenario.EndsWith("identical", StringComparison.Ordinal) ? "10" : "invalid newer raw";
            Assert.Equal(expectedName, view.Name); Assert.Equal(expectedText, view.InitialBalanceText);
            if (scenario.Contains("newvisit-identical", StringComparison.Ordinal))
            {
                Assert.Null(newer); Assert.Null(view.CurrentRawRecovery);
                Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            }
            else
            {
                Assert.NotNull(newer); Assert.Same(newer, view.CurrentRawRecovery);
                Assert.Equal(expectedName, newer!.ImmutablePayload.ImmutableRawInput.Name);
                Assert.Equal(2, factory.Receivers.Count); Assert.Equal(2, factory.ReturnedStores.Count);
                Assert.NotSame(factory.Receivers[0], factory.Receivers[1]);
            }
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalAccountCustody);
            Assert.Null(view.LastOriginalAction); Assert.Null(view.LastOriginalDomainTask);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls); Assert.False(navigation.Navigated);
            Assert.False(view.IsSaving);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            factory.OnCreate = null;
            await JoinOriginalAccountTasksAsync(assertion, retained.Concat([command,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]));
        }
    }

    [Theory]
    [InlineData(false, "editing")]
    [InlineData(true, "editing")]
    [InlineData(false, "name")]
    [InlineData(true, "name")]
    [InlineData(false, "type")]
    [InlineData(true, "type")]
    [InlineData(false, "selection")]
    [InlineData(true, "selection")]
    [InlineData(false, "label")]
    [InlineData(true, "label")]
    [InlineData(false, "no-selection")]
    [InlineData(true, "no-selection")]
    [InlineData(false, "text")]
    [InlineData(true, "text")]
    [InlineData(false, "cached-balance")]
    [InlineData(true, "cached-balance")]
    [InlineData(false, "currency")]
    [InlineData(true, "currency")]
    public async Task FirstAccountDraftFactoryFieldDrift_RefusesOldInput(bool save, string field)
    {
        var factory = new FreshAccountDraftFactory();
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work, factory)
        { Name = "Original account", InitialBalance = 10m, InitialBalanceText = "10.00" };
        AccountFormRawInput? afterCallback = null;
        Task? command = null;
        OriginalActionFullTaskObserver? observation = null;
        Exception? assertion = null;
        factory.OnCreate = () =>
        {
            switch (field)
            {
                case "editing": view.EditingId = Guid.NewGuid(); break;
                case "name": view.Name = "Changed account"; break;
                case "type": view.AccountType = AccountType.Current; break;
                case "selection": view.SelectedAccountTypeChoice = new(AccountType.Cash, "Cash"); break;
                case "label": view.SelectedAccountTypeChoice = new(view.AccountType, "Historical label"); break;
                case "no-selection": view.SelectedAccountTypeChoice = null; break;
                case "text": view.InitialBalanceText = "invalid new text"; break;
                case "cached-balance":
                    var originalText = view.InitialBalanceText;
                    view.InitialBalance = 99m; view.InitialBalanceText = originalText; break;
                case "currency": view.Currency = Currency.USD; break;
                default: throw new InvalidOperationException("Unknown raw constituent.");
            }
            afterCallback = view.CaptureRawRecoveryInput();
        };
        try
        {
            if (save)
            {
                command = view.SaveCommand.ExecuteAsync(null);
                observation = view.LastOriginalFullTaskObservation;
                await command;
                Assert.NotNull(observation); Assert.NotNull(observation!.ActualOriginalTask);
                Assert.Same(command, observation.ActualOriginalTask);
                await observation.ActualOriginalTask!; await observation.ActualObserverTask!;
                Assert.True(observation.OriginalAwaitSucceeded);
                Assert.Null(observation.OriginalFailure); Assert.Null(observation.ReportingFailure);
            }
            else Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.NotNull(afterCallback); Assert.Equal(afterCallback, view.CaptureRawRecoveryInput());
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Null(view.LastOriginalAccountCustody); Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls); Assert.False(view.IsSaving);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            factory.OnCreate = null;
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinOriginalAccountTasksAsync(assertion,
                [command, observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]);
        }
    }

    [Fact]
    public async Task FirstAccountDraftAccepted_ExistingSessionEditsAndSaveKeepOriginalIdentity()
    {
        var factory = new FreshAccountDraftFactory();
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work, factory)
        { Name = "First account", InitialBalanceText = "10" };
        Task? command = null;
        OriginalActionFullTaskObserver? observation = null;
        Exception? assertion = null;
        try
        {
            var first = view.CaptureRawRecoverySnapshot(); // Constructor-default visit remains valid.
            view.Name = "Edited account"; view.InitialBalanceText = "20";
            var edited = view.CaptureRawRecoverySnapshot();
            Assert.Same(first.OriginalSession, edited.OriginalSession);
            Assert.Equal("First account", first.ImmutablePayload.ImmutableRawInput.Name);
            Assert.Equal("Edited account", edited.ImmutablePayload.ImmutableRawInput.Name);
            command = view.SaveCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
            await command; await observation!.ActualObserverTask!;
            var original = Assert.IsType<AddEditAccountViewModel.OriginalAccountMutation>(view.LastOriginalMutation);
            Assert.Same(edited.OriginalSession, original.Action!.Captured.OriginalSession);
            Assert.Same(original.OriginalTask, observation.ActualOriginalTask);
            Assert.Same(original.OriginalTask, original.Action.ActualFullTask);
            Assert.True(original.OriginalReturnObserved); Assert.Null(observation.OriginalFailure);
            Assert.Equal(1, service.AddCalls); Assert.Equal(20m, service.AddedBalance);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinOriginalAccountTasksAsync(assertion, [command, view.LastOriginalMutationTask,
                view.LastOriginalDomainTask, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask]);
        }
    }

    private sealed class FreshAccountDraftFactory : IFormRecoveryStoreFactory
    {
        internal Action? OnCreate { get; set; }
        internal List<RecoveryTestStores> Receivers { get; } = [];
        internal List<object> ReturnedStores { get; } = [];
        public IConditionalDocumentStore<FormRecoveryPayload<TInput>> Create<TInput>(
            FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class
        {
            var receiver = new RecoveryTestStores(); Receivers.Add(receiver);
            var callback = OnCreate; OnCreate = null; callback?.Invoke();
            var store = receiver.Create(slot, codec); ReturnedStores.Add(store);
            return store;
        }
        public string CreateRecordIdentity() => Receivers[^1].CreateRecordIdentity();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppShutdown_WaitsForSameAccountEnvelopeAndOriginalTypedChild(bool editing)
    {
        var service = new RecordingAccountService();
        var navigation = new RecordingNavigationService();
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = Guid.NewGuid();
        service.Add = () => add.Task; service.Update = () => update.Task;
        var view = new AddEditAccountViewModel(navigation, service, _work)
        { Name = "Original", InitialBalanceText = "4" };
        if (editing) view.EditingId = Guid.NewGuid();
        var disposed = 0;
        var shutdown = new Kanakkupilla.UI.Services.AppShutdownCoordinator(_work, [],
            view.OnNavigatedFromAsync, () => { disposed++; return Task.CompletedTask; });
        Task? command = null, close = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            Assert.Same(editing ? update.Task : add.Task, original.DomainTask);
            Assert.NotSame(original.OriginalUiBodyTask, original.OriginalTask);
            Assert.Same(original.OriginalTask, original.Action!.ActualFullTask);
            close = shutdown.CloseAsync();
            Assert.False(close.IsCompleted); Assert.False(original.OriginalTask!.IsCompleted);
            Assert.False(original.OriginalUiBodyTask!.IsCompleted);
            Assert.Equal(0, disposed);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            add.TrySetResult(returned); update.TrySetResult();
            await JoinOriginalAccountTasksAsync(assertion,
                [original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask, original?.FullTaskObservation?.ActualObserverTask, command, close]);
        }
        await OriginalTaskObservationAssertions.JoinAndAssertAsync(original!.OriginalTask!, original.FullTaskObservation!);
        Assert.Equal(1, disposed); Assert.True(shutdown.IsQuiescent);
        Assert.True(original!.OriginalReturnObserved); Assert.True(original.Action!.OriginalReturnObserved);
        if (editing) Assert.Null(original.ActualReturnedValue);
        else Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
        Assert.False(navigation.Navigated); // Closing does not revoke settlement of the already-entered child.
    }

    [Fact]
    public async Task ClosedAccountWork_RefusesBeforeIntakeRawOrDomainEntry()
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "Original", InitialBalanceText = "4" };
        var drain = _work.CloseAdmission();
        Task? command = null;
        Exception? assertion = null;
        var expected = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            Assert.IsAssignableFrom<OperationCanceledException>(await Record.ExceptionAsync(() => command));
            expected.Add(command);
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls); Assert.False(view.IsSaving);
        }
        catch (Exception error) { assertion = error; }
        finally { await JoinOriginalAccountTasksAsync(assertion, [command, drain], expected); }
    }

    [Fact]
    public async Task AccountPublicationClose_IsAlreadyAdmittedButDoesNotEnterDomainAfterClosing()
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "Original", InitialBalanceText = "4" };
        Task? drain = null, command = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, args) =>
        {
            if (args.PropertyName != nameof(AddEditAccountViewModel.IsSaving) || !view.IsSaving) return;
            original = view.LastOriginalMutation!;
            Assert.NotSame(original.OriginalUiBodyTask, original.OriginalTask);
            Assert.Same(original.OriginalTask, original.Action!.ActualFullTask);
            drain = _work.CloseAdmission();
            Assert.False(drain.IsCompleted);
        };
        view.PropertyChanged += callback;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            await command;
            Assert.NotNull(original); Assert.Null(original!.DomainTask);
            Assert.False(original.OriginalReturnObserved); Assert.False(original.Action!.OriginalReturnObserved);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalAccountTasksAsync(assertion,
                [original?.OriginalUiBodyTask, original?.OriginalTask, command, drain]);
        }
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
    public async Task Save_WhenProfileIsMissing_ShowsErrorWithoutNavigating()
    {
        var navigation = new RecordingNavigationService();
        var service = new RecordingAccountService(
            new InvalidOperationException("No user profile found. Complete onboarding first."));
        var viewModel = new AddEditAccountViewModel(navigation, service, _work)
        {
            Name = "Phone Savings",
            InitialBalanceText = "1000",
        };

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(
            "The save result is not confirmed. Review local records before taking further action." +
            Environment.NewLine +
            "No user profile found. Complete onboarding first.",
            viewModel.StatusText);
        Assert.False(viewModel.IsSaving);
        Assert.False(navigation.Navigated);
    }

    [Fact]
    public async Task Save_ParsesOpeningBalanceUsingCurrentCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var navigation = new RecordingNavigationService();
            var service = new RecordingAccountService();
            var viewModel = new AddEditAccountViewModel(navigation, service, _work)
            {
                Name = "Local Savings",
                InitialBalanceText = "1.234,50",
            };

            await viewModel.SaveCommand.ExecuteAsync(null);

            Assert.Equal(1234.50m, service.AddedBalance);
            Assert.True(navigation.Navigated);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public async Task RawRecoveryKeepsInvalidInputAndCachedMetadataWithoutSaving()
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "  ", InitialBalance = 17m, InitialBalanceText = " invalid , text ", EditingId = Guid.NewGuid() };
        view.SelectedAccountTypeChoice = null;
        var raw = view.CaptureRawRecoverySnapshot().ImmutablePayload.ImmutableRawInput;
        view.Name = "later";
        view.InitialBalanceText = "23";
        Assert.Equal("  ", raw.Name);
        Assert.Equal(" invalid , text ", raw.InitialBalanceText);
        Assert.Equal(17m, raw.CachedInitialBalance);
        Assert.Null(raw.SelectedAccountType);
        Assert.DoesNotContain("invalid", raw.ToString());
        view.Name = raw.Name!;
        view.InitialBalanceText = raw.InitialBalanceText!;
        await view.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Enter an account name.", view.StatusText);
        Assert.Equal(0, service.AddCalls + service.UpdateCalls);
        var original = view.LastOriginalMutation!;
        Assert.Equal(raw, original.Raw);
        Assert.Same(original.OriginalTask, original.Action!.ActualFullTask);
        Assert.False(original.OriginalReturnObserved);
        await view.OnNavigatedFromAsync();
        Assert.Null(view.CurrentRawRecovery);
        Assert.Null(view.LastOriginalMutationTask);
        Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
        Assert.Equal("  ", original.Raw.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalSaveRetainsSubmittedArgumentsAndExactAddOrUpdateTask(bool editing)
    {
        var service = new RecordingAccountService();
        var navigation = new RecordingNavigationService();
        var view = new AddEditAccountViewModel(navigation, service, _work)
        { Name = "  original account  ", InitialBalanceText = "123.50", AccountType = AccountType.Wallet, Currency = Currency.USD };
        var id = Guid.NewGuid();
        if (editing) view.EditingId = id;
        var result = Guid.NewGuid();
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Add = () => add.Task;
        service.Update = () => update.Task;
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(view.IsSaving) || !view.IsSaving) return;
            view.Name = "later editor";
            view.AccountType = AccountType.Cash;
            view.InitialBalanceText = "999";
            view.Currency = Currency.EUR;
        };
        Task? command = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            Assert.Same(service, original.OriginalService);
            Assert.Same(original.OriginalTask, original.Action!.ActualFullTask);
            Assert.False(original.OriginalTask!.IsCompleted);
            Assert.Equal("  original account  ", service.SubmittedName);
            Assert.Equal(AccountType.Wallet, service.SubmittedType);
            Assert.Equal("123.50", original.Raw.InitialBalanceText);
            Assert.Equal(123.50m, original.ParsedInput!.OpeningBalance);
            if (editing)
            {
                Assert.Same(update.Task, original.DomainTask);
                Assert.Equal(id, service.UpdatedId);
                Assert.Null(service.AddedBalance);
                Assert.Equal(0, service.AddCalls);
            }
            else
            {
                Assert.Same(add.Task, original.DomainTask);
                Assert.Equal(123.50m, service.AddedBalance);
                Assert.Equal(Currency.USD, service.SubmittedCurrency);
                Assert.Equal(0, service.UpdateCalls);
            }
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            add.TrySetResult(result); update.TrySetResult();
            await JoinOriginalAccountTasksAsync(assertion, new[] { original?.DomainTask, original?.OriginalTask, command });
        }
        Assert.True(original!.OriginalReturnObserved);
        Assert.True(original.Action!.OriginalReturnObserved);
        if (editing) Assert.Null(original.ActualReturnedValue);
        else Assert.Equal(result, Assert.IsType<Guid>(original.ActualReturnedValue));
        Assert.True(navigation.Navigated);
    }

    [Theory]
    [InlineData("IsSaving")]
    [InlineData("StatusText")]
    [InlineData("InitialBalance")]
    public async Task FailedNotifyingPublicationKeepsExactFailureAndReleasesIntake(string property)
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "original", InitialBalanceText = "4", StatusText = "previous status" };
        var failure = new NotSupportedException("synthetic presentation failure");
        var thrown = false;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (e.PropertyName == property && !thrown) { thrown = true; throw failure; }
        };
        view.PropertyChanged += callback;
        Task? command = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            Assert.Same(failure, await Record.ExceptionAsync(() => original.OriginalTask!));
            Assert.Same(failure, original.FirstFailure);
            Assert.Same(original.OriginalTask, original.Action!.ActualFullTask);
            Assert.False(original.Action.OriginalReturnObserved);
            Assert.Null(original.DomainTask);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            verified.Add(command); verified.Add(original.OriginalTask!);
        }
        catch (Exception observation) { assertion = observation; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalAccountTasksAsync(assertion, new[] { original?.OriginalTask, command }, verified);
        }
        await view.SaveCommand.ExecuteAsync(null);
        Assert.Equal(1, service.AddCalls);
    }

    [Fact]
    public async Task OriginalParserUsesCapturedCultureAndInvariantFallbackWithoutNormalizingRaw()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var service = new RecordingAccountService();
            var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
            { Name = " fallback ", InitialBalanceText = "1234.50" };
            view.PropertyChanged += (_, _) => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            await view.SaveCommand.ExecuteAsync(null);
            Assert.Equal(1234.50m, service.AddedBalance);
            Assert.Equal("1234.50", view.LastOriginalMutation!.Raw.InitialBalanceText);
            Assert.Equal(" fallback ", service.SubmittedName);
            await view.OnNavigatedToAsync();
            view.InitialBalanceText = "not a number";
            await view.SaveCommand.ExecuteAsync(null);
            Assert.Equal("Enter a valid opening balance.", view.StatusText);
            Assert.Equal(1, service.AddCalls);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LateOriginalCompletionCannotPublishIntoANewVisit(bool editing, bool fails)
    {
        var service = new RecordingAccountService();
        var navigation = new RecordingNavigationService();
        var view = new AddEditAccountViewModel(navigation, service, _work) { Name = "old visit", InitialBalanceText = "8" };
        if (editing) view.EditingId = Guid.NewGuid();
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Add = () => add.Task; service.Update = () => update.Task;
        var failure = new NotSupportedException("synthetic old operation failure");
        Task? command = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            var session = original.Session;
            var snapshot = session.Current;
            var task = original.OriginalTask;
            var action = original.Action;
            await view.OnNavigatedFromAsync();
            Assert.Throws<InvalidOperationException>(() => session.AcceptInput(original.Raw));
            Assert.Same(snapshot, session.Current);
            Assert.Same(original.Raw, snapshot.ImmutablePayload.ImmutableRawInput);
            Assert.Same(task, original.OriginalTask);
            Assert.Same(action, original.Action);
            Assert.Null(view.CurrentRawRecovery);
            Assert.Null(view.LastOriginalAction);
            await view.OnNavigatedToAsync();
            view.Name = "new visit";
            var current = view.CaptureRawRecoverySnapshot();
            Assert.NotSame(original.Action!.Captured.OriginalSession, current.OriginalSession);
            if (fails)
            {
                if (editing) update.TrySetException(failure); else add.TrySetException(failure);
            }
            else { add.TrySetResult(Guid.NewGuid()); update.TrySetResult(); }
            var observed = await Record.ExceptionAsync(() => command);
            if (fails)
            {
                Assert.Same(failure, observed);
                Assert.Same(failure, original.FirstFailure);
                verified.Add(command); verified.Add(original.OriginalTask!); verified.Add(original.DomainTask!);
            }
            else Assert.Null(observed);
            Assert.False(navigation.Navigated);
            Assert.Null(view.LastOriginalMutation);
            Assert.Equal("new visit", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.Name);
            Assert.Equal("old visit", original.Raw.Name);
        }
        catch (Exception observation) { assertion = observation; }
        finally
        {
            if (editing) add.TrySetResult(Guid.NewGuid()); else update.TrySetResult();
            if (fails)
            {
                if (editing) update.TrySetException(failure); else add.TrySetException(failure);
            }
            else { add.TrySetResult(Guid.NewGuid()); update.TrySetResult(); }
            await JoinOriginalAccountTasksAsync(assertion,
                new Task?[] { add.Task, update.Task, original?.DomainTask, original?.OriginalTask, command }, verified);
        }
    }

    [Fact]
    public async Task ThrowingDepartureDetachesBeforeOriginalCancellationAndKeepsOriginalSettlement()
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "old private draft", InitialBalanceText = "9" };
        var release = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Add = () => release.Task;
        Task? command = null, departure = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        var visit = (PresentationVisit)typeof(AddEditAccountViewModel)
            .GetField("_visit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
        using var registration = visit.Token.Register(() => throw new InvalidOperationException("synthetic departure callback"));
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            Assert.Throws<AggregateException>(() => { departure = view.OnNavigatedFromAsync(); });
            Assert.Null(view.CurrentRawRecovery);
            Assert.Null(view.LastOriginalMutation);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.False(original.OriginalTask!.IsCompleted);
            await view.OnNavigatedToAsync();
            view.Name = "explicit new input";
            Assert.NotSame(original.Action!.Captured.OriginalSession, view.CaptureRawRecoverySnapshot().OriginalSession);
        }
        catch (Exception observation) { assertion = observation; }
        finally
        {
            release.TrySetResult(Guid.NewGuid());
            await JoinOriginalAccountTasksAsync(assertion, new[] { release.Task, original?.OriginalTask, command, departure });
        }
        Assert.Equal("old private draft", original!.Raw.Name);
        Assert.Equal("explicit new input", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrReentrantEntryCannotActivateAnOldVisit(bool nestedEntry)
    {
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), new RecordingAccountService(), _work)
        { Name = "prior", IsSaving = true };
        var old = view.CaptureRawRecoverySnapshot();
        var failure = new NotSupportedException("synthetic entry callback");
        var entered = false;
        Task? entering = null, nested = null;
        Exception? assertion = null;
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(view.IsSaving) || entered) return;
            entered = true;
            if (nestedEntry)
            {
                nested = view.OnNavigatedToAsync();
                view.Name = "nested current visit";
            }
            throw failure;
        };
        try
        {
            Assert.Same(failure, Assert.Throws<NotSupportedException>(() => { entering = view.OnNavigatedToAsync(); }));
            Assert.Null(view.LastOriginalMutation);
            if (nestedEntry)
            {
                var current = view.CaptureRawRecoverySnapshot();
                Assert.NotSame(old.OriginalSession, current.OriginalSession);
                Assert.Equal("nested current visit", current.ImmutablePayload.ImmutableRawInput.Name);
            }
            else
            {
                Assert.Null(view.CurrentRawRecovery);
                Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            }
        }
        catch (Exception observation) { assertion = observation; }
        finally
        {
            await JoinOriginalAccountTasksAsync(assertion, new[] { entering, nested });
        }
    }

    [Fact]
    public async Task ReturnedGuidSurvivesNavigationAndCleanupFailuresInOriginalOrder()
    {
        var primary = new NotSupportedException("synthetic navigation failure");
        var cleanup = new NotSupportedException("synthetic cleanup failure");
        var id = Guid.NewGuid();
        var service = new RecordingAccountService { Add = () => Task.FromResult(id) };
        var navigation = new RecordingNavigationService { Navigate = () => throw primary };
        var view = new AddEditAccountViewModel(navigation, service, _work) { Name = "original", InitialBalanceText = "1" };
        view.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(view.IsSaving) && !view.IsSaving) throw cleanup; };
        Task? command = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            var failure = Assert.IsType<AggregateException>(await Record.ExceptionAsync(() => command));
            await original.FullTaskObservation!.ActualObserverTask!;
            Assert.Collection(failure.InnerExceptions, item => Assert.Same(primary, item), item => Assert.Same(cleanup, item));
            Assert.Collection(original.Failures, item => Assert.Same(primary, item), item => Assert.Same(cleanup, item), item => Assert.Same(failure, item));
            Assert.Equal(id, Assert.IsType<Guid>(original.ActualReturnedValue));
            Assert.True(original.Action!.OriginalReturnObserved);
            Assert.Same(original.ActualReturnedValue, original.Action.ActualReturnedValue);
            verified.Add(command); verified.Add(original.OriginalTask!);
        }
        catch (Exception observation) { assertion = observation; }
        finally
        {
            await JoinOriginalAccountTasksAsync(assertion,
                new[] { original?.DomainTask, original?.OriginalTask, command }, verified);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OriginalAccountCustodySurvivesDepartureAndTerminalWork(bool editing, bool fails)
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "retained original", InitialBalanceText = "8" };
        if (editing) view.EditingId = Guid.NewGuid();
        var add = editing ? null : new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = editing ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        service.Add = () => add!.Task; service.Update = () => update!.Task;
        var failure = new NotSupportedException("original late failure");
        var returned = Guid.NewGuid();
        Task? command = null, departure = null, entering = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            var custody = Assert.IsType<FormRecoveryActions<AccountFormRawInput>.OriginalWork>(view.LastOriginalAccountCustody);
            AssertAccountCustody(custody, original);
            Assert.Same(editing ? update!.Task : add!.Task, original.DomainTask);
            departure = view.OnNavigatedFromAsync();
            await departure;
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.CurrentRawRecovery);
            Assert.True(custody.HasOriginalCustody);
            Assert.Throws<InvalidOperationException>(() => original.Session.AcceptInput(original.Raw));
            entering = view.OnNavigatedToAsync(); await entering;
            view.Name = "fresh visit";
            var current = view.CaptureRawRecoverySnapshot();
            Assert.NotSame(original.Action!.Captured.OriginalSession, current.OriginalSession);
            if (fails) { add?.TrySetException(failure); update?.TrySetException(failure); }
            else { add?.TrySetResult(returned); update?.TrySetResult(); }
            var observed = await Record.ExceptionAsync(() => command);
            if (fails)
            {
                Assert.Same(failure, observed); Assert.Same(failure, original.FirstFailure);
                verified.UnionWith([command, original.OriginalTask!, original.OriginalUiBodyTask!, original.DomainTask!]);
            }
            else Assert.Null(observed);
            await original.FullTaskObservation!.ActualObserverTask!;
            AssertAccountCustody(custody, original);
            Assert.Same(current, view.CurrentRawRecovery);
            Assert.Equal("fresh visit", current.ImmutablePayload.ImmutableRawInput.Name);
            Assert.Null(view.LastOriginalMutation);
            Assert.True(original.OriginalTask!.IsCompleted);
            Assert.Equal(!fails, original.OriginalReturnObserved);
            if (!fails)
            {
                if (editing) Assert.Null(original.ActualReturnedValue);
                else Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
            }
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            if (fails) { add?.TrySetException(failure); update?.TrySetException(failure); }
            else { add?.TrySetResult(returned); update?.TrySetResult(); }
            await JoinOriginalAccountTasksAsync(assertion,
                [original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask,
                 original?.FullTaskObservation?.ActualObserverBodyTask,
                 original?.FullTaskObservation?.ActualObserverTask, command, departure, entering], verified);
        }
    }

    [Fact]
    public async Task ConstructorFailureRetainsReceivedPrefixWithoutInventingContextOrAction()
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "constructor raw", InitialBalanceText = "3" };
        var previous = CultureInfo.CurrentCulture;
        var failure = new NotSupportedException("original culture clone failure");
        FormRecoveryActions<AccountFormRawInput>.OriginalWork? received = null;
        var rootedBeforeConstructorReturned = false;
        Task? command = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            CultureInfo.CurrentCulture = new ConstructorCallbackCulture(() =>
            {
                received = view.LastOriginalAccountCustody;
                rootedBeforeConstructorReturned = received?.HasOriginalCustody == true;
                throw failure;
            });
            command = view.SaveCommand.ExecuteAsync(null);
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            var custody = Assert.IsType<FormRecoveryActions<AccountFormRawInput>.OriginalWork>(received);
            Assert.True(rootedBeforeConstructorReturned); Assert.True(custody.HasOriginalCustody);
            Assert.Null(custody.AccountReceiver); Assert.Null(custody.AccountAction);
            Assert.Equal("constructor raw", custody.AccountRaw!.Name);
            Assert.Same(custody.AccountRaw, custody.AccountSession!.Current.ImmutablePayload.ImmutableRawInput);
            Assert.Same(failure, custody.FirstCaughtAccountFailure);
            Assert.Same(command, custody.AccountFullTask);
            Assert.Same(custody.AccountFullTask, custody.AccountObserver!.ActualOriginalTask);
            Assert.NotSame(custody.AccountFullTask, custody.AccountUiBodyTask);
            await custody.AccountObserver.ActualObserverTask!;
            Assert.Same(failure, custody.AccountObserver.OriginalFailure);
            Assert.Null(view.LastOriginalMutation); Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            verified.UnionWith([command, custody.AccountFullTask!, custody.AccountUiBodyTask!]);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            await JoinOriginalAccountTasksAsync(assertion,
                [received?.AccountFullTask, received?.AccountUiBodyTask,
                 received?.AccountObserver?.ActualObserverBodyTask,
                 received?.AccountObserver?.ActualObserverTask, command], verified);
        }
    }

    [Fact]
    public async Task ConstructorReentryRetainsActualClosedSessionAndReceivedReceiver()
    {
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, _work)
        { Name = "before departure", InitialBalanceText = "3" };
        var previous = CultureInfo.CurrentCulture;
        Task? command = null, departure = null;
        FormRecoveryActions<AccountFormRawInput>.OriginalWork? custody = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            CultureInfo.CurrentCulture = new ConstructorCallbackCulture(() =>
            {
                custody = view.LastOriginalAccountCustody;
                departure = view.OnNavigatedFromAsync();
            });
            command = view.SaveCommand.ExecuteAsync(null);
            var failure = Assert.IsType<InvalidOperationException>(await Record.ExceptionAsync(() => command));
            Assert.NotNull(custody); Assert.True(custody.HasOriginalCustody);
            var original = Assert.IsType<AddEditAccountViewModel.OriginalAccountMutation>(custody.AccountReceiver);
            Assert.Same(original.Session, custody.AccountSession); Assert.Same(original.Raw, custody.AccountRaw);
            Assert.Same(failure, custody.FirstCaughtAccountFailure); Assert.Same(failure, original.FirstFailure);
            Assert.Null(custody.AccountAction); Assert.Null(original.Action); Assert.Null(original.DomainTask);
            Assert.Same(original.OriginalTask, custody.AccountFullTask);
            Assert.Same(original.OriginalUiBodyTask, custody.AccountUiBodyTask);
            Assert.Same(command, custody.AccountFullTask);
            Assert.Same(original.FullTaskObservation, custody.AccountObserver);
            Assert.Same(custody.AccountFullTask, custody.AccountObserver!.ActualOriginalTask);
            await custody.AccountObserver.ActualObserverTask!;
            Assert.Same(failure, custody.AccountObserver.OriginalFailure);
            Assert.Throws<InvalidOperationException>(() => original.Session.AcceptInput(original.Raw));
            Assert.Equal("before departure", original.Raw.Name);
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            verified.UnionWith([command, custody.AccountFullTask!, custody.AccountUiBodyTask!]);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            await JoinOriginalAccountTasksAsync(assertion,
                [custody?.AccountFullTask, custody?.AccountUiBodyTask,
                 custody?.AccountObserver?.ActualObserverBodyTask,
                 custody?.AccountObserver?.ActualObserverTask, command, departure], verified);
        }
    }

    [Fact]
    public async Task ReturnedOutcomeAndOrderedFailuresRemainOwnedAfterObserverAndDeparture()
    {
        var primary = new NotSupportedException("original navigation failure");
        var cleanup = new NotSupportedException("original cleanup failure");
        var returned = Guid.NewGuid();
        var service = new RecordingAccountService { Add = () => Task.FromResult(returned) };
        var view = new AddEditAccountViewModel(new RecordingNavigationService { Navigate = () => throw primary }, service, _work)
        { Name = "known original", InitialBalanceText = "1" };
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (e.PropertyName == nameof(view.IsSaving) && !view.IsSaving) throw cleanup;
        };
        view.PropertyChanged += callback;
        Task? command = null, departure = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            var aggregate = Assert.IsType<AggregateException>(await Record.ExceptionAsync(() => command));
            await original.FullTaskObservation!.ActualObserverTask!;
            var custody = view.LastOriginalAccountCustody!;
            AssertAccountCustody(custody, original);
            Assert.Same(aggregate, custody.FirstCaughtAccountFailure);
            Assert.Same(primary, original.FirstFailure);
            Assert.Collection(original.Failures, item => Assert.Same(primary, item),
                item => Assert.Same(cleanup, item), item => Assert.Same(aggregate, item));
            Assert.Same(aggregate, original.FullTaskObservation.OriginalFailure);
            Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
            Assert.Same(original.ActualReturnedValue, original.Action!.ActualReturnedValue);
            view.PropertyChanged -= callback;
            departure = view.OnNavigatedFromAsync(); await departure;
            Assert.Null(view.LastOriginalMutation); Assert.True(custody.HasOriginalCustody);
            Assert.Equal(1, service.AddCalls);
            verified.UnionWith([command, original.OriginalTask!, original.OriginalUiBodyTask!]);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalAccountTasksAsync(assertion,
                [original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask,
                 original?.FullTaskObservation?.ActualObserverBodyTask,
                 original?.FullTaskObservation?.ActualObserverTask, command, departure], verified);
        }
    }

    [Fact]
    public async Task RealTransientNavigationPopAndWorkDrainDoNotReleaseOriginalAccountCustody()
    {
        var service = new RecordingAccountService();
        var release = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Add = () => release.Task;
        NavigationService? navigation = null;
        var services = new ServiceCollection();
        services.AddTransient<AddEditAccountViewModel>(_ => new(navigation!, service, _work));
        using var provider = services.BuildServiceProvider();
        navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: _work);
        var previous = new AccountReturnPage();
        Task? command = null, drain = null, retirement = null;
        AddEditAccountViewModel.OriginalAccountMutation? original = null;
        Exception? assertion = null;
        try
        {
            navigation.NavigateTo(previous); navigation.NavigateTo<AddEditAccountViewModel>();
            var view = Assert.IsType<AddEditAccountViewModel>(navigation.CurrentView);
            view.Name = "transient original"; view.InitialBalanceText = "2";
            command = view.SaveCommand.ExecuteAsync(null); original = view.LastOriginalMutation!;
            var custody = view.LastOriginalAccountCustody!;
            AssertAccountCustody(custody, original);
            Assert.False(_work.IsClosing); Assert.True(navigation.TryGoBack());
            Assert.Same(previous, navigation.CurrentView);
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.CurrentRawRecovery);
            Assert.True(custody.HasOriginalCustody);
            drain = _work.CloseAdmission(); Assert.False(drain.IsCompleted);
            release.TrySetResult(Guid.NewGuid());
            await command; await original.FullTaskObservation!.ActualObserverTask!; await drain;
            AssertAccountCustody(custody, original);
            Assert.True(original.OriginalTask!.IsCompleted);
            Assert.Same(release.Task, original.DomainTask);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            release.TrySetResult(Guid.NewGuid());
            retirement = navigation.RetireAsync();
            drain ??= _work.CloseAdmission();
            await JoinOriginalAccountTasksAsync(assertion,
                [release.Task, original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask,
                 original?.FullTaskObservation?.ActualObserverBodyTask,
                 original?.FullTaskObservation?.ActualObserverTask, command, drain, retirement]);
        }
    }

    private static void AssertAccountCustody(FormRecoveryActions<AccountFormRawInput>.OriginalWork custody,
        AddEditAccountViewModel.OriginalAccountMutation original)
    {
        Assert.True(custody.HasOriginalCustody);
        Assert.Same(original.Session, custody.AccountSession); Assert.Same(original.Raw, custody.AccountRaw);
        Assert.Same(original, custody.AccountReceiver); Assert.Same(original.Action, custody.AccountAction);
        Assert.Same(original.OriginalTask, custody.AccountFullTask);
        Assert.Same(original.OriginalUiBodyTask, custody.AccountUiBodyTask);
        Assert.Same(original.FullTaskObservation, custody.AccountObserver);
        Assert.Same(original.OriginalTask, custody.AccountObserver!.ActualOriginalTask);
        Assert.Same(original.Raw, original.Action!.Captured.ImmutablePayload.ImmutableRawInput);
        Assert.Same(original.Session.Current.OriginalSession, original.Action.Captured.OriginalSession);
        Assert.Same(original.OriginalTask, original.Action.ActualFullTask);
    }

    private sealed class ConstructorCallbackCulture(Action callback) : CultureInfo("en-US", false)
    {
        public override object Clone() { callback(); return new CultureInfo("en-US", false); }
    }

    private sealed class AccountReturnPage : ViewModelBase { }

    private static async Task JoinOriginalAccountTasksAsync(Exception? assertion, IEnumerable<Task?> originals,
        ISet<Task>? verifiedFailures = null)
    {
        var failures = new List<Exception>();
        if (assertion is not null) failures.Add(assertion);
        foreach (var task in originals.Where(item => item is not null).Cast<Task>().Distinct())
        {
            try { await task; }
            catch (Exception failure)
            {
                if (assertion is not null || verifiedFailures?.Contains(task) != true)
                    if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            }
        }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original account fixture settlement failed.", failures);
    }

    private sealed class RecordingAccountService(Exception? error = null) : IAccountService
    {
        public decimal? AddedBalance { get; private set; }
        public Func<Task<Guid>>? Add { get; set; }
        public Func<Task>? Update { get; set; }
        public int AddCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public string? SubmittedName { get; private set; }
        public AccountType? SubmittedType { get; private set; }
        public Currency? SubmittedCurrency { get; private set; }
        public Guid? UpdatedId { get; private set; }

        public Task<Guid> AddAsync(
            string name,
            AccountType accountType,
            decimal initialBalance,
            Currency currency = Currency.INR,
            string? iconKey = null,
            CancellationToken ct = default)
        {
            AddCalls++;
            SubmittedName = name; SubmittedType = accountType; SubmittedCurrency = currency;
            if (error is not null)
                return Task.FromException<Guid>(error);

            AddedBalance = initialBalance;
            return Add?.Invoke() ?? Task.FromResult(Guid.NewGuid());
        }

        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null, CancellationToken ct = default)
        {
            UpdateCalls++; UpdatedId = id; SubmittedName = name; SubmittedType = accountType;
            return Update?.Invoke() ?? Task.CompletedTask;
        }
        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public bool Navigated { get; private set; }
        public Action? Navigate { get; set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
            => throw new NotSupportedException();
        public void NavigateTo(ViewModelBase viewModel) => throw new NotSupportedException();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { Navigate?.Invoke(); Navigated = true; }

        public event Action<ViewModelBase>? CurrentViewChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? BackRequestAvailabilityChanged
        {
            add { }
            remove { }
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinancialObserverAdmissionRefusal_RetainsLatestBeforeAnyAccountContext(bool firstRefused)
    {
        using var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: 1);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? occupied = firstRefused ? work.RunAsync(_ => release.Task) : null;
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, work) { Name = "Original" };
        Task? command = null;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            var observation = Assert.IsType<Kanakkupilla.UI.Recovery.OriginalActionFullTaskObserver>(view.LastOriginalFullTaskObservation);
            var refusal = await Record.ExceptionAsync(() => command);
            Assert.NotNull(refusal); Assert.Null(view.LastOriginalMutation);
            Assert.Equal(0, service.AddCalls); Assert.Equal(0, service.UpdateCalls);
            Assert.Null(observation.BeforeOriginalTaskFailure);
            if (firstRefused)
            {
                Assert.False(observation.ObserverEntered); Assert.Null(observation.ActualOriginalTask);
                Assert.Same(refusal, observation.ObserverAdmissionFailure);
            }
            else
            {
                Assert.True(observation.ObserverEntered); Assert.NotNull(observation.ActualOriginalTask);
                await observation.ActualObserverTask!;
                Assert.Same(refusal, observation.OriginalFailure);
            }
        }
        finally
        {
            release.TrySetResult();
            if (occupied is not null) await occupied;
            if (command is not null) _ = await Record.ExceptionAsync(() => command);
            var observer = view.LastOriginalFullTaskObservation?.ActualObserverTask;
            if (observer is not null) _ = await Record.ExceptionAsync(() => observer);
            var drain = work.CloseAdmission(); await work.RequestStop(); await drain;
        }
    }

    [Fact]
    public async Task CaptureBeforeAccountContextFailure_RetainsRealEnvelopeAndLatestObserver()
    {
        using var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var failure = new IOException("synthetic original draft factory failure");
        var service = new RecordingAccountService();
        var view = new AddEditAccountViewModel(new RecordingNavigationService(), service, work,
            new ThrowOriginalDraftFactory(failure))
        { Name = "Original" };
        Task? command = null;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            var observation = Assert.IsType<Kanakkupilla.UI.Recovery.OriginalActionFullTaskObserver>(view.LastOriginalFullTaskObservation);
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            await observation.ActualObserverTask!;
            Assert.NotNull(observation.ActualOriginalTask); // A real Task returned before its capture body failed.
            Assert.Same(failure, observation.OriginalFailure);
            Assert.Null(observation.BeforeOriginalTaskFailure); Assert.Null(view.LastOriginalMutation);
            Assert.Equal(0, service.AddCalls); Assert.Equal(0, service.UpdateCalls);
        }
        finally
        {
            if (command is not null) _ = await Record.ExceptionAsync(() => command);
            var observer = view.LastOriginalFullTaskObservation?.ActualObserverTask;
            if (observer is not null) _ = await Record.ExceptionAsync(() => observer);
            var drain = work.CloseAdmission(); await work.RequestStop(); await drain;
        }
    }

    private sealed class ThrowOriginalDraftFactory(Exception failure) : IFormRecoveryStoreFactory
    {
        public Innvt.Framework.Abstractions.Persistence.IConditionalDocumentStore<Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<TInput>> Create<TInput>(
            FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class
            => throw failure;
        public string CreateRecordIdentity() => throw new InvalidOperationException("No record operation may enter.");
    }

}
