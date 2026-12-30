using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kanakkupilla.UI.Recovery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class BudgetViewModelPolicyTests : IAsyncLifetime
{
    [Fact]
    public async Task BudgetOwned37_FiveNormalNoDomainDecisionsRecoverCapacityAfterExactReaderReturn()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            { calls++; throw new ApplicationException("No service invocation belongs to this normal local decision: " + method.Name); });
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(TimeProvider.System); state.Configure(false);
            var view = new AddEditBudgetViewModel(new RecordingNavigationService(), service, TimeProvider.System, capturedWork, formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            for (var cycle = 0; cycle < 5; cycle++)
            {
                SetSubmittedBudget(view); view.LimitAmount = 0m; view.LimitAmountText = "004.50";
                var reader = new object(); AddEditBudgetViewModel.OriginalBudgetRead? read = null;
                FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
                AddEditBudgetViewModel.OriginalBudgetMutation? receiver = null;
                Innvt.Framework.Core.Recovery.FormRecoverySession<BudgetFormRawInput>? successorSession = null;
                var retained = new List<Task?>(); Task? command = null; Exception? first = null;
                var fired = false; var returnAttempted = false;
                System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
                {
                    if (fired || e.PropertyName != nameof(view.LimitAmount)) return;
                    fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                    receiver = Assert.IsType<AddEditBudgetViewModel.OriginalBudgetMutation>(custody.ActionReceiver);
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                    var leave = view.OnNavigatedFromAsync(); retained.Add(leave); Assert.True(leave.IsCompletedSuccessfully);
                    var enter = view.OnNavigatedToAsync(); retained.Add(enter); Assert.True(enter.IsCompletedSuccessfully);
                    SetSubmittedBudget(view); view.LimitAmount = 73.25m; view.LimitAmountText = "successor raw";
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
                    Assert.Equal(73.25m, view.LimitAmount); Assert.Equal("successor raw", view.LimitAmountText);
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
                    Assert.Equal(73.25m, view.LimitAmount); Assert.Equal("successor raw", view.LimitAmountText);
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
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BudgetEntry48_ReentrantDraftNotificationCannotEnterOrDisableSuccessor(bool throwAfter, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            { Assert.Equal(nameof(IBudgetService.AddAsync), method.Name); entered.TrySetResult(); return child.Task; });
            var categoryReturn = new TaskCompletionSource<CategoryPresentationCatalogDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((method, _) =>
            { Assert.Equal(nameof(ICategoryPresentationService.GetCatalogAsync), method.Name); return holdSuccessor ? categoryReturn.Task : Task.FromResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 0, 0, [])); });
            var navigation = new RecordingNavigationService(); var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work, categories); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            var adapter = view.DraftRecovery; var expectedEdit = Guid.NewGuid(); var expectedText = "preconfigured successor raw";
            var failure = new IOException("old entry notification"); var fired = false;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            Task? entry = null, successorEntry = null;
            AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
            void ConfigureSuccessor()
            {
                if (fired) return; fired = true;
                view.EditingId = expectedEdit; view.SelectedCategory = view.AvailableCategories.Single(item => item.Key == "food"); view.LimitAmount = 73.25m; view.LimitAmountText = expectedText;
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
                if (holdSuccessor) { Assert.False(successorEntry!.IsCompleted); categoryReturn.TrySetResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 0, 0, [])); }
                await successorEntry!;
                Assert.Equal(expectedEdit, view.EditingId); Assert.Equal(Currency.EUR, view.Currency);
                Assert.Equal(73.25m, view.LimitAmount); Assert.Equal(expectedText, view.LimitAmountText);
                var snapshot = view.CaptureRawRecoverySnapshot(); var successorAdapter = view.DraftRecovery;
                Assert.NotSame(original!.Session, snapshot.OriginalSession); Assert.NotSame(adapter, successorAdapter);
                Assert.False(original.OriginalTask!.IsCompleted); Assert.False(child.Task.IsCompleted);
                Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null));
                if (throwAfter) Assert.Same(failure, adapter.FirstFailure);
                child.TrySetResult(Guid.NewGuid()); await saving;
                Assert.Same(snapshot, view.CurrentRawRecovery); Assert.Same(successorAdapter, view.DraftRecovery);
                Assert.Equal(expectedText, view.LimitAmountText); Assert.True(view.SaveCommand.CanExecute(null));
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; child.TrySetResult(Guid.NewGuid());
                categoryReturn.TrySetResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 0, 0, [])); retained.Add(categoryReturn.Task);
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
    public async Task BudgetSave49_PredomainPublicationFailurePublishesFinalEligibleButtonState(bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var calls = 0; var failure = new ApplicationException("one original pre-domain saving notice");
            var service = RecordingServiceProxy.Create<IBudgetService>((_, _) => { calls++; return Task.FromResult(Guid.NewGuid()); });
            var navigation = new RecordingNavigationService();
            var view = owned ? new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope) : new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            var states = new List<bool>(); var thrown = false; var reader = new object();
            AddEditBudgetViewModel.OriginalBudgetRead? issued = null; AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
            FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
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
    public async Task BudgetSave49_FinalOutcomeNotificationExposesKnownOrUnconfirmedTruth(string outcome, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new ApplicationException("original unhandled outcome notification boundary");
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; var notifications = new List<(string Text, bool Known, bool Entered, bool Busy)>();
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IBudgetService.UpdateAsync) : nameof(IBudgetService.AddAsync), method.Name);
                calls++; entered.TrySetResult(); return editing ? update.Task : add.Task;
            });
            var navigation = new Save49BudgetNavigation(() => { if (outcome == "navigation") throw failure; }); var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            if (editing) view.EditingId = Guid.NewGuid();
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (e.PropertyName == nameof(view.StatusText))
                    notifications.Add((view.StatusText, view.HasKnownSubmissionReturn, view.HasEnteredSubmission, view.IsSaving));
            };
            view.PropertyChanged += changed;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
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
    public async Task BudgetOwned37_SameFamilyAcrossTransientOwnersRefusesFourthUnknownOriginal()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var failure = new InvalidOperationException("original domain outcome is unresolved");
            var domains = new List<Task>(); var retained = new List<Task?>(); var verified = new HashSet<Task>();
            var reads = new List<(AddEditBudgetViewModel View, AddEditBudgetViewModel.OriginalBudgetRead Read, object Borrower)>();
            var calls = 0; Exception? first = null;
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            {
                Assert.Equal(nameof(IBudgetService.AddAsync), method.Name); calls++;
                var actual = Task.FromException<Guid>(failure); domains.Add(actual); return actual;
            });
            try
            {
                for (var index = 0; index < 3; index++)
                {
                    var navigation = new RecordingNavigationService(); var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
                    var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                    var borrower = new object(); Assert.True(view.TryBorrowLastOriginalAction(borrower, out var read));
                    var original = Assert.IsType<AddEditBudgetViewModel.OriginalBudgetRead>(read); reads.Add((view, original, borrower));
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
                var navigation4 = new RecordingNavigationService(); var fourth = new AddEditBudgetViewModel(navigation4, service, TimeProvider.System, _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope);
                var view4 = fourth; SetSubmittedBudget(view4); view4.LimitAmountText = "004.50";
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
    [InlineData("categories", true)]
    public async Task BudgetDeparture48_PrivacyRetiresBeforeCallbackAndCannotLeaveSuccessor(string boundary, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var domain = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            { Assert.Equal(nameof(IBudgetService.AddAsync), method.Name); entered.TrySetResult(); return domain.Task; });
            var categoryReturn = new TaskCompletionSource<CategoryPresentationCatalogDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var categoryEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((method, _) =>
            { Assert.Equal(nameof(ICategoryPresentationService.GetCatalogAsync), method.Name); categoryEntered.TrySetResult(); return holdSuccessor ? categoryReturn.Task : Task.FromResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 0, 0, [])); });
            var navigation = new RecordingNavigationService(); var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work, categories); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            var oldAdapter = view.DraftRecovery;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var primary = new IOException("old draft notification cleanup");
            var fired = false; var privacyBeforeCallback = false; var expectedText = "successor exact raw";
            Task? departure = null, successorEntry = null;
            FormRecoverySnapshot<BudgetFormRawInput>? successor = null;
            FormRecoveryActions<BudgetFormRawInput>? successorAdapter = null;
            AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                privacyBeforeCallback = view.LimitAmount == 0m && view.LimitAmountText == "0" && view.SelectedCategory is null && view.AvailableCategories.Count == 0;
                successorEntry = view.OnNavigatedToAsync(); retained.Add(successorEntry);
                view.LimitAmount = 73.25m; view.LimitAmountText = expectedText;
                view.StatusText = "successor status";
                if (!holdSuccessor)
                { successor = view.CaptureRawRecoverySnapshot(); successorAdapter = view.DraftRecovery; }
            }
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (fired) return;
                if ((boundary is "draft" or "draft-throw") && e.PropertyName == nameof(view.DraftRecovery))
                { EnterSuccessor(); if (boundary == "draft-throw") throw primary; }
                else if (boundary == "reset" && e.PropertyName == nameof(view.LimitAmount)) EnterSuccessor();
            };
            CancellationTokenRegistration cancellation = default;
            var oldCategories = view.AvailableCategories;
            System.Collections.Specialized.NotifyCollectionChangedEventHandler categoryReset = (_, e) => { if (boundary == "categories" && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) EnterSuccessor(); };
            try
            {
                var saving = view.SaveCommand.ExecuteAsync(null); retained.Add(saving);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); original = view.LastOriginalMutation; Assert.NotNull(original);
                view.PropertyChanged += changed;
                oldCategories.CollectionChanged += categoryReset;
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
                Assert.True(fired); Assert.True(privacyBeforeCallback); Assert.NotSame(oldCategories, view.AvailableCategories);
                Assert.Equal(73.25m, view.LimitAmount); Assert.Equal(expectedText, view.LimitAmountText);
                if (holdSuccessor) { await categoryEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.NotNull(successorEntry); Assert.False(successorEntry!.IsCompleted); categoryReturn.TrySetResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 0, 0, [])); }
                await successorEntry!;
                successor ??= view.CaptureRawRecoverySnapshot(); successorAdapter ??= view.DraftRecovery;
                Assert.Same(successor, view.CurrentRawRecovery); Assert.Same(successorAdapter, view.DraftRecovery);
                Assert.NotSame(original.Session, successor.OriginalSession);
                Assert.Equal(expectedText, successor.ImmutablePayload.ImmutableRawInput.LimitAmountText);
                if (boundary == "draft-throw") Assert.Same(primary, oldAdapter.FirstFailure);
                else Assert.Null(departureFailure);
                domain.TrySetResult(Guid.NewGuid()); await saving;
                Assert.Equal(expectedText, view.LimitAmountText); Assert.Same(successor, view.CurrentRawRecovery);
                Assert.Same(successorAdapter, view.DraftRecovery); Assert.False(view.HasEnteredSubmission);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; cancellation.Dispose(); domain.TrySetResult(Guid.NewGuid());
                oldCategories.CollectionChanged -= categoryReset; categoryReturn.TrySetResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 0, 0, [])); retained.Add(categoryReturn.Task);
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
    public async Task BudgetSave50_ChangingCannotCommitIntoCallbackCreatedSuccessor(string boundary)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0; var failure = new InvalidOperationException("original handled domain failure");
            var successorDomain = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            {
                Assert.Equal(nameof(IBudgetService.AddAsync), method.Name); calls++;
                Task<Guid> task = boundary == "error-status" ? Task.FromException<Guid>(failure)
                    : calls == 1 ? Task.FromResult(Guid.NewGuid()) : successorDomain.Task;
                retained.Add(task); return task;
            });
            var navigation = new RecordingNavigationService();
            var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            view.StatusText = "old validation";
            var expectedText = boundary == "final-saving" ? "73.25" : "successor exact raw";
            var fired = false; Task? command = null, successorSave = null;
            AddEditBudgetViewModel.OriginalBudgetMutation? original = null, successorOriginal = null;
            object? successorSnapshot = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                original = view.LastOriginalMutation;
                retained.Add(view.OnNavigatedFromAsync()); retained.Add(view.OnNavigatedToAsync());
                view.SelectedCategory = view.AvailableCategories.Single(item => item.Key == "food"); view.LimitAmount = 73.25m; view.LimitAmountText = expectedText;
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
                    "cache" => e.PropertyName == nameof(view.LimitAmount),
                    "cache-text" => e.PropertyName == nameof(view.LimitAmountText),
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
                Assert.Equal(73.25m, view.LimitAmount); Assert.Equal(expectedText, view.LimitAmountText);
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
                Assert.Equal(expectedText, current.ImmutablePayload.ImmutableRawInput.LimitAmountText);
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
    public async Task BudgetSave49_EnteredOriginalCannotRepeatAfterHandledOutcome(string outcome, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new InvalidOperationException("original entered outcome remains owned");
            var returned = Guid.NewGuid(); var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; Task? domain = null;
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IBudgetService.UpdateAsync) : nameof(IBudgetService.AddAsync), method.Name);
                calls++; entered.TrySetResult();
                if (outcome == "sync") throw failure;
                domain = outcome == "domain" ? (editing ? Task.FromException(failure) : Task.FromException<Guid>(failure))
                    : editing ? update.Task : add.Task;
                return domain;
            });
            var navigation = new Save49BudgetNavigation(() => { if (outcome == "navigation") throw failure; });
            var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            if (editing) view.EditingId = Guid.NewGuid();
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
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
                SetSubmittedBudget(view); view.LimitAmountText = "7.25";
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
    public async Task BudgetSave49_ValidationCorrectionAndGenuineNewVisitAdmitNewOriginals()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var calls = 0;
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            { Assert.Equal(nameof(IBudgetService.AddAsync), method.Name); calls++; return Task.FromResult(Guid.NewGuid()); });
            var navigation = new RecordingNavigationService(); var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            var retained = new List<Task?>(); Exception? first = null;
            void RetainOriginal()
            {
                var original = view.LastOriginalMutation;
                retained.AddRange([original?.OriginalTask, original?.OriginalUiBodyTask, original?.DomainTask,
                    original?.FullTaskObservation?.ActualObserverTask, original?.FullTaskObservation?.ActualObserverBodyTask]);
            }
            try
            {
                view.LimitAmountText = "0";
                var invalid = view.SaveCommand.ExecuteAsync(null); retained.Add(invalid); await invalid; RetainOriginal();
                Assert.Equal(0, calls); Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null));
                SetSubmittedBudget(view); view.LimitAmountText = "7.25";
                var corrected = view.SaveCommand.ExecuteAsync(null); retained.Add(corrected); await corrected; RetainOriginal();
                Assert.Equal(1, calls); Assert.True(view.HasKnownSubmissionReturn);
                var departing = view.OnNavigatedFromAsync(); retained.Add(departing); await departing;
                var entering = view.OnNavigatedToAsync(); retained.Add(entering); await entering;
                Assert.False(view.HasEnteredSubmission); Assert.True(view.SaveCommand.CanExecute(null)); SetSubmittedBudget(view); view.LimitAmountText = "7.25";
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
    public async Task BudgetOwned37_ActualReturnAndIssuedReaderGateCleanRetirement(bool editing)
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
            var service = RecordingServiceProxy.Create<IBudgetService>((method, _) =>
            {
                Assert.Equal(editing ? nameof(IBudgetService.UpdateAsync) : nameof(IBudgetService.AddAsync), method.Name);
                calls++; entered.TrySetResult(); return editing ? update.Task : add.Task;
            });
            var navigation = new RecordingNavigationService(); var view = new AddEditBudgetViewModel(navigation, service, TimeProvider.System, _work, formRecoveryStores: stores, recoveryLockState: unlocked, recoveryRetentionScope: scope); SetSubmittedBudget(view); view.LimitAmountText = "004.50";
            if (editing) view.EditingId = Guid.NewGuid();
            var reader = new object(); AddEditBudgetViewModel.OriginalBudgetRead? read = null;
            FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var command = view.SaveCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.UsesOwnedRecovery); Assert.Same(scope, view.OriginalRecoveryRetentionScope);
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                custody = Assert.IsType<AddEditBudgetViewModel.OriginalBudgetRead>(read).Custody;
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

    private sealed class Save49BudgetNavigation(Action navigate) : INavigationService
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

    // Source definitions only: real configured work, original children and exact settlement.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();
    // Source33 regression definitions only; no execution or runtime acceptance is claimed.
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
    public async Task FirstBudgetDraftFactoryReentry_PreservesOriginalVisitAndNewerSession(string scenario)
    {
        var factory = new FreshBudgetDraftFactory();
        var service = new RecordingBudgetService();
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateFactoryEditor(service, factory, navigation, lockState);
        SetSubmittedBudget(view);
        var before = view.CaptureRawRecoveryInput();
        var oldDraft = scenario.StartsWith("draft", StringComparison.Ordinal) ? view.DraftRecovery : null;
        FormRecoverySnapshot<BudgetFormRawInput>? newer = null;
        OriginalActionFullTaskObserver? observation = null;
        var retained = new List<Task?>();
        Task? command = null; Exception? assertion = null;
        factory.OnCreate = () =>
        {
            observation = view.LastOriginalFullTaskObservation;
            if (scenario.Contains("newvisit", StringComparison.Ordinal))
            {
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
                Assert.True(leave.IsCompletedSuccessfully);
                var enter = view.OnNavigatedToAsync(); retained.Add(enter);
                Assert.True(enter.IsCompletedSuccessfully);
                SetSubmittedBudget(view); // Recreate the exact original raw values after a new visit.
            }
            if (!scenario.EndsWith("identical", StringComparison.Ordinal))
                view.LimitAmountText = "invalid newer raw";
            if (scenario.Contains("newvisit-identical", StringComparison.Ordinal))
                return; // Null field and identical raw isolate original visit/ordinal ownership.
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
            if (scenario.EndsWith("identical", StringComparison.Ordinal))
                Assert.Equal(before, view.CaptureRawRecoveryInput());
            else Assert.Equal("invalid newer raw", view.LimitAmountText);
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
            Assert.Equal(0, service.AddCalls + service.UpdateCalls); Assert.Null(navigation.LastNavigation);
            Assert.False(view.IsSaving);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null; observation ??= view.LastOriginalFullTaskObservation;
            await JoinOriginalBudgetTasksAsync(assertion, retained.Concat([command,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]));
        }
    }

    [Theory]
    [InlineData(false, "editing")]
    [InlineData(true, "editing")]
    [InlineData(false, "category")]
    [InlineData(true, "category")]
    [InlineData(false, "selection")]
    [InlineData(true, "selection")]
    [InlineData(false, "key")]
    [InlineData(true, "key")]
    [InlineData(false, "label")]
    [InlineData(true, "label")]
    [InlineData(false, "text")]
    [InlineData(true, "text")]
    [InlineData(false, "cached-limit")]
    [InlineData(true, "cached-limit")]
    [InlineData(false, "frequency")]
    [InlineData(true, "frequency")]
    [InlineData(false, "currency")]
    [InlineData(true, "currency")]
    [InlineData(false, "start")]
    [InlineData(true, "start")]
    [InlineData(false, "has-end")]
    [InlineData(true, "has-end")]
    [InlineData(false, "end")]
    [InlineData(true, "end")]
    [InlineData(false, "start-offset")]
    [InlineData(true, "start-offset")]
    [InlineData(false, "end-offset")]
    [InlineData(true, "end-offset")]
    public async Task FirstBudgetDraftFactoryFieldDrift_RefusesEveryRawConstituent(bool save, string field)
    {
        var factory = new FreshBudgetDraftFactory(); var service = new RecordingBudgetService();
        var view = CreateFactoryEditor(service, factory, new RecordingNavigationService()); SetSubmittedBudget(view);
        if (field == "key") view.Category = "unlisted-category"; // Preserve this category while only the choice key changes.
        var before = view.CaptureRawRecoveryInput();
        BudgetFormRawInput? afterCallback = null;
        Task? command = null; OriginalActionFullTaskObserver? observation = null; Exception? assertion = null;
        factory.OnCreate = () =>
        {
            switch (field)
            {
                case "editing": view.EditingId = Guid.NewGuid(); break;
                case "category": view.Category = "unlisted-category"; break;
                case "selection": view.SelectedCategory = null; break;
                case "key": view.SelectedCategory = new(view.Category, view.SelectedCategory!.Label); break;
                case "label": view.SelectedCategory = new(view.SelectedCategory!.Key, "Historical choice label"); break;
                case "text": view.LimitAmountText = "invalid newer text"; break;
                case "cached-limit": view.LimitAmount = 99m; view.LimitAmountText = before.LimitAmountText!; break;
                case "frequency": view.Frequency = Frequency.Daily; break;
                case "currency": view.Currency = Currency.INR; break;
                case "start": view.StartDate = view.StartDate.AddDays(1); break;
                case "has-end": view.HasEndDate = false; break;
                case "end": view.EndDate = view.EndDate.AddDays(1); break;
                case "start-offset":
                    var oldStart = view.StartDate;
                    view.StartDate = oldStart.AddDays(1); view.StartDate = oldStart.ToOffset(TimeSpan.Zero); break;
                case "end-offset":
                    var oldEnd = view.EndDate;
                    view.EndDate = oldEnd.AddDays(1); view.EndDate = oldEnd.ToOffset(TimeSpan.Zero); break;
                default: throw new InvalidOperationException("Unknown raw constituent.");
            }
            afterCallback = view.CaptureRawRecoveryInput();
        };
        try
        {
            if (save)
            {
                command = view.SaveCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
                await command; Assert.NotNull(observation); Assert.Same(command, observation!.ActualOriginalTask);
                await observation.ActualObserverTask!;
                Assert.True(observation.OriginalAwaitSucceeded); Assert.Null(observation.OriginalFailure);
            }
            else Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.NotNull(afterCallback);
            if (field is "start-offset" or "end-offset")
            {
                var finalRaw = Assert.IsType<BudgetFormRawInput>(afterCallback);
                Assert.Equal(before, finalRaw); // Default record equality sees the same instant, not the changed offset/civil date.
                var oldDate = field == "start-offset" ? before.StartDate : before.EndDate;
                var newDate = field == "start-offset" ? finalRaw.StartDate : finalRaw.EndDate;
                Assert.Equal(oldDate.UtcDateTime.Ticks, newDate.UtcDateTime.Ticks);
                Assert.NotEqual(oldDate.Offset, newDate.Offset); Assert.NotEqual(oldDate.Date, newDate.Date);
                Assert.NotEqual(DateOnly.FromDateTime(oldDate.DateTime), DateOnly.FromDateTime(newDate.DateTime));
                Assert.False(oldDate.EqualsExact(newDate));
                Assert.True(finalRaw.StartDate.EqualsExact(view.StartDate));
                Assert.True(finalRaw.EndDate.EqualsExact(view.EndDate));
            }
            else Assert.NotEqual(before, afterCallback);
            Assert.Equal(afterCallback, view.CaptureRawRecoveryInput());
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Null(view.LastOriginalActionCustody); Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls); Assert.False(view.IsSaving);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null; observation ??= view.LastOriginalFullTaskObservation;
            await JoinOriginalBudgetTasksAsync(assertion,
                [command, observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstBudgetFactoryAccepted_ExistingSessionAndHeldSaveKeepExactOriginalTasks(bool editing)
    {
        var factory = new FreshBudgetDraftFactory(); var add = Completion<Guid>(); var update = Completion<object?>();
        var service = new RecordingBudgetService { AddTask = add.Task, UpdateTask = update.Task };
        var navigation = new RecordingNavigationService(); var view = CreateFactoryEditor(service, factory, navigation);
        SetSubmittedBudget(view); view.EditingId = editing ? Guid.NewGuid() : null;
        Task? command = null, repeated = null, drain = null; Exception? assertion = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        OriginalActionFullTaskObserver? observation = null;
        var returned = Guid.NewGuid();
        try
        {
            var first = view.CaptureRawRecoverySnapshot(); // No OnNavigatedTo: constructor-default visit is valid.
            view.LimitAmountText = "20";
            var edited = view.CaptureRawRecoverySnapshot();
            Assert.Same(first.OriginalSession, edited.OriginalSession);
            Assert.Equal("1,234.50", first.ImmutablePayload.ImmutableRawInput.LimitAmountText);
            Assert.Equal("20", edited.ImmutablePayload.ImmutableRawInput.LimitAmountText);
            command = view.SaveCommand.ExecuteAsync(null); original = view.LastOriginalMutation!;
            observation = view.LastOriginalFullTaskObservation;
            OriginalActionCustodyAssertions.Rooted(view.LastOriginalActionCustody, original.Action!,
                original.OriginalTask!, original.OriginalUiBodyTask!, observation!);
            Assert.Same(edited.OriginalSession, original.Action!.Captured.OriginalSession);
            Assert.Same(command, original.OriginalTask); Assert.Same(command, observation!.ActualOriginalTask);
            Assert.Same(editing ? (Task)update.Task : add.Task, original.DomainTask);
            Assert.NotSame(original.OriginalUiBodyTask, command); Assert.True(view.IsSaving);
            repeated = view.SaveCommand.ExecuteAsync(null); await repeated;
            Assert.Same(original, view.LastOriginalMutation); Assert.Same(observation, view.LastOriginalFullTaskObservation);
            Assert.Equal(1, service.AddCalls + service.UpdateCalls); Assert.Null(navigation.LastNavigation);
            drain = _work.CloseAdmission(); Assert.False(drain.IsCompleted);
            Assert.False(command.IsCompleted); Assert.False(original.OriginalUiBodyTask!.IsCompleted);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            add.TrySetResult(returned); update.TrySetResult(null);
            await JoinOriginalBudgetTasksAsync(assertion, [add.Task, update.Task, command, repeated, drain,
                original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask]);
        }
        Assert.True(original!.OriginalReturnObserved); Assert.True(original.Action!.OriginalReturnObserved);
        Assert.True(observation!.OriginalAwaitSucceeded); Assert.Null(observation.OriginalFailure);
        if (editing) Assert.Null(original.ActualReturnedValue);
        else Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
        Assert.Equal(20m, editing ? service.LastUpdate!.LimitAmount : service.LastAdd!.LimitAmount);
        Assert.Null(navigation.LastNavigation); // Closing still permits settlement, not presentation navigation.
    }

    [Fact]
    public async Task BudgetDraftResume_KeepsOlderRawLabelAndIndependentCachedValueWithoutSaving()
    {
        var factory = new FreshBudgetDraftFactory(); var service = new RecordingBudgetService();
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateFactoryEditor(service, factory, new RecordingNavigationService(), lockState);
        SetSubmittedBudget(view);
        var first = view.CaptureRawRecoverySnapshot();
        var currentLabel = view.SelectedCategory!.Label;
        var kept = first.ImmutablePayload.ImmutableRawInput with
        { SelectedCategoryLabel = "Older stored label", LimitAmountText = " unfinished raw ", CachedLimitAmount = 73m };
        var receiver = Assert.Single(factory.Receivers);
        receiver.Binding<BudgetFormRawInput>(FormRecoveryKind.Budget).SetPayload(FormRecoveryDraftTests.Payload(kept));
        var draft = view.DraftRecovery; Task? read = null; Exception? assertion = null;
        try
        {
            read = draft.ReadCommand.ExecuteAsync(null); await read;
            Assert.True(draft.CanResume); draft.ResumeCommand.Execute(null);
            Assert.Null(draft.FirstFailure); Assert.Equal(kept, draft.ObservedPayload!.ImmutableRawInput);
            Assert.Equal(" unfinished raw ", view.LimitAmountText); Assert.Equal(73m, view.LimitAmount);
            Assert.Equal(currentLabel, view.SelectedCategory!.Label);
            Assert.Equal(kept with { SelectedCategoryLabel = currentLabel }, view.CaptureRawRecoveryInput());
            var resumed = Assert.IsType<FormRecoverySnapshot<BudgetFormRawInput>>(view.CurrentRawRecovery);
            Assert.Same(first.OriginalSession, resumed.OriginalSession);
            Assert.Equal(view.CaptureRawRecoveryInput(), resumed.ImmutablePayload.ImmutableRawInput);
            Assert.Single(factory.Receivers); Assert.Equal(1, receiver.ReadStarts); Assert.Equal(0, receiver.ChangeReserves);
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls);
        }
        catch (Exception failure) { assertion = failure; }
        finally { await JoinOriginalBudgetTasksAsync(assertion, [read, draft.LastOriginalTask]); }
    }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("save")]
    [InlineData("draft")]
    public async Task FirstBudgetFactoryException_PreservesRawFailureAndAllowsLaterOriginalSave(string entry)
    {
        var primary = new NotSupportedException("Synthetic original Budget factory failure");
        var factory = new FreshBudgetDraftFactory { OnCreate = () => throw primary };
        var service = new RecordingBudgetService();
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = CreateFactoryEditor(service, factory, new RecordingNavigationService(), lockState); SetSubmittedBudget(view);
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
                Assert.Same(command, failedObservation!.ActualOriginalTask);
                await failedObservation.ActualObserverTask!;
                Assert.Same(primary, failedObservation.OriginalFailure); Assert.False(failedObservation.OriginalAwaitSucceeded);
                Assert.Null(failedObservation.ReportingFailure);
                if (failedObservation.ActualObserverBodyTask is { } observerBody) verified.Add(observerBody);
            }
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Null(view.LastOriginalActionCustody); Assert.False(view.IsSaving);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            Assert.Single(factory.Receivers); Assert.Empty(factory.ReturnedStores);
            retry = view.SaveCommand.ExecuteAsync(null); retryObservation = view.LastOriginalFullTaskObservation;
            await retry; await retryObservation!.ActualObserverTask!;
            Assert.Equal(1, service.AddCalls); Assert.True(view.LastOriginalMutation!.OriginalReturnObserved);
            Assert.False(view.IsSaving); Assert.Equal(2, factory.Receivers.Count); Assert.Single(factory.ReturnedStores);
            Assert.NotSame(factory.Receivers[0], factory.Receivers[1]);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null;
            await JoinOriginalBudgetTasksAsync(assertion, [command, retry,
                failedObservation?.ActualOriginalTask, failedObservation?.ActualObserverBodyTask, failedObservation?.ActualObserverTask,
                view.LastOriginalMutation?.DomainTask, view.LastOriginalMutation?.OriginalUiBodyTask,
                retryObservation?.ActualOriginalTask, retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask], verified);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstBudgetFactoryFinalAdmission_RefusesBusyOrClosingBeforeCustody(bool closing)
    {
        var factory = new FreshBudgetDraftFactory(); var service = new RecordingBudgetService();
        var view = CreateFactoryEditor(service, factory, new RecordingNavigationService()); SetSubmittedBudget(view);
        Task? command = null, drain = null, retry = null; Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null, retryObservation = null;
        factory.OnCreate = () => { if (closing) drain = _work.CloseAdmission(); else view.IsSaving = true; };
        try
        {
            command = view.SaveCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
            await command; await observation!.ActualObserverTask!;
            Assert.Same(command, observation.ActualOriginalTask); Assert.True(observation.OriginalAwaitSucceeded);
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.LastOriginalActionCustody); Assert.Null(view.LastOriginalAction);
            Assert.NotNull(view.CurrentRawRecovery); Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            if (!closing)
            {
                view.IsSaving = false; retry = view.SaveCommand.ExecuteAsync(null);
                retryObservation = view.LastOriginalFullTaskObservation; await retry; await retryObservation!.ActualObserverTask!;
                Assert.Equal(1, service.AddCalls); // The refused attempt released only its own intake marker.
            }
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            factory.OnCreate = null;
            await JoinOriginalBudgetTasksAsync(assertion, [command, drain, retry,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask,
                view.LastOriginalMutation?.DomainTask, view.LastOriginalMutation?.OriginalUiBodyTask,
                retryObservation?.ActualOriginalTask, retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask]);
        }
    }

    private AddEditBudgetViewModel CreateFactoryEditor(RecordingBudgetService service,
        FreshBudgetDraftFactory factory, RecordingNavigationService navigation, IAppLockState? lockState = null)
        => new(navigation, service,
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 19, 12, 0, 0, TimeSpan.FromHours(5.5))),
            _work, formRecoveryStores: factory, recoveryLockState: lockState);

    private sealed class FreshBudgetDraftFactory : IFormRecoveryStoreFactory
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


    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _work.CloseAdmission();
        try { await _work.RequestStop(); } catch (Exception failure) { failures.Add(failure); }
        try { await drain; } catch (Exception failure) { failures.Add(failure); }
        try { _work.Dispose(); } catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original budget fixture retirement failed.", failures);
    }

    [Fact]
    public async Task RealBudgetNavigationPopAndDrainKeepActualActionRootWithoutDraftAdapter()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        var release = Completion<Guid>();
        var service = new RecordingBudgetService { AddTask = release.Task };
        NavigationService? navigation = null;
        AddEditBudgetViewModel? view = null;
        var services = new ServiceCollection();
        services.AddTransient<AddEditBudgetViewModel>(_ => new(navigation!, service,
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 19, 12, 0, 0, TimeSpan.Zero)), _work));
        using var provider = services.BuildServiceProvider();
        navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: _work);
        var previous = new BudgetReturnPage();
        Task? command = null, drain = null, retirement = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
        Exception? assertion = null;
        try
        {
            navigation.NavigateTo(previous); navigation.NavigateTo<AddEditBudgetViewModel>();
            view = Assert.IsType<AddEditBudgetViewModel>(navigation.CurrentView);
            SetSubmittedBudget(view); command = view.SaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody;
            original = view.LastOriginalMutation!; custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.Action!, original.OriginalTask!,
                original.OriginalUiBodyTask!, originalObservation!);
            Assert.Same(original.Session, custody!.ActionSession); Assert.Same(original.Raw, custody.ActionRaw);
            Assert.Same(release.Task, original.DomainTask); Assert.Equal(1, service.AddCalls);
            Assert.True(navigation.TryGoBack()); Assert.Same(previous, navigation.CurrentView);
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.False(view.HasDraftRecoveryAdapter); Assert.True(custody.HasOriginalCustody);
            drain = _work.CloseAdmission(); Assert.False(drain.IsCompleted);
            release.TrySetResult(Guid.NewGuid());
            await command; await originalObservation!.ActualObserverTask!; await drain;
            Assert.True(custody.HasOriginalCustody); Assert.True(original.OriginalTask!.IsCompleted);
            Assert.Equal(1, service.AddCalls); Assert.Equal(0, service.UpdateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view?.LastOriginalFullTaskObservation;
            release.TrySetResult(Guid.NewGuid());
            Exception? closeFailure = null;
            try { retirement = navigation.RetireAsync(); } catch (Exception error) { closeFailure = error; }
            try { drain ??= _work.CloseAdmission(); }
            catch (Exception error) { closeFailure = closeFailure is null ? error : new AggregateException(closeFailure, error); }
            if (closeFailure is not null)
                assertion = assertion is null ? closeFailure : new AggregateException(assertion, closeFailure);
            await JoinOriginalBudgetTasksAsync(assertion,
                [release.Task, original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask,
                 originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask,
                 command, drain, retirement]);
        }
    }

    private sealed class BudgetReturnPage : ViewModelBase { }

    [Fact]
    public void BudgetRawCopy_PreservesInvalidTextChoiceAndIndependentMetadata()
    {
        var service = new RecordingBudgetService();
        var view = CreateEditor(service);
        var id = Guid.NewGuid();
        view.ConfigureForEdit(id, "legacy_category", 73m, Currency.EUR, Frequency.Biweekly,
            new DateOnly(2026, 2, 3), new DateOnly(2026, 4, 5));
        view.LimitAmountText = "  invalid,  ";
        var raw = view.CaptureRawRecoveryInput();
        var snapshot = view.CaptureRawRecoverySnapshot();
        view.LimitAmountText = "next"; view.Category = "food";
        Assert.Equal(id, raw.EditingId); Assert.Equal("legacy_category", raw.Category);
        Assert.True(raw.HasSelectedCategory); Assert.Equal("legacy_category", raw.SelectedCategoryKey);
        Assert.NotNull(raw.SelectedCategoryLabel); Assert.Equal("  invalid,  ", raw.LimitAmountText);
        Assert.Equal(73m, raw.CachedLimitAmount); Assert.Equal(Frequency.Biweekly, raw.Frequency);
        Assert.Equal(Currency.EUR, raw.Currency); Assert.True(raw.HasEndDate);
        Assert.Equal(new DateTime(2026, 2, 3), raw.StartDate.Date);
        Assert.Equal(new DateTime(2026, 4, 5), raw.EndDate.Date);
        Assert.Equal(raw, snapshot.ImmutablePayload.ImmutableRawInput);
        Assert.Equal(0, service.AddCalls + service.UpdateCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BudgetSave_CapturesBeforeCallbacksAndRetainsSameAdmittedEnvelope(bool editing)
    {
        var add = Completion<Guid>(); var update = Completion<object?>();
        var service = new RecordingBudgetService { AddTask = add.Task, UpdateTask = update.Task };
        var view = CreateEditor(service);
        SetSubmittedBudget(view);
        var id = editing ? Guid.NewGuid() : (Guid?)null;
        view.EditingId = id;
        Task? command = null, drain = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        Exception? assertion = null;
        var returned = Guid.NewGuid();
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (e.PropertyName != nameof(view.IsSaving) || !view.IsSaving) return;
            view.EditingId = Guid.NewGuid(); view.Category = "shopping"; view.LimitAmountText = "999";
            view.Frequency = Frequency.Daily; view.Currency = Currency.INR;
            view.StartDate = view.StartDate.AddYears(2); view.HasEndDate = false;
        };
        view.PropertyChanged += callback;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutation!;
            Assert.Same(service, original.OriginalService);
            Assert.Equal(id, original.Raw.EditingId); Assert.Equal("1,234.50", original.Raw.LimitAmountText);
            Assert.Equal("food", original.Raw.SelectedCategoryKey);
            Assert.Equal(1_234.50m, original.ParsedInput!.LimitAmount);
            Assert.Equal(Currency.USD, original.ParsedInput.Currency);
            Assert.Equal(new DateOnly(2026, 7, 4), original.ParsedInput.StartDate);
            Assert.Equal(new DateOnly(2026, 12, 31), original.ParsedInput.EndDate);
            Assert.Same(editing ? (Task)update.Task : add.Task, original.DomainTask);
            Assert.NotSame(original.OriginalUiBodyTask, original.OriginalTask);
            Assert.Same(original.OriginalTask, original.Action!.ActualFullTask);
            if (editing)
            {
                Assert.Equal(id, service.LastUpdate!.Id);
                Assert.Equal(1_234.50m, service.LastUpdate.LimitAmount);
                Assert.Equal(Frequency.Biweekly, service.LastUpdate.Frequency);
                Assert.Equal(new DateOnly(2026, 12, 31), service.LastUpdate.EndDate);
                Assert.Null(service.LastAdd);
            }
            else
            {
                Assert.Equal("food", service.LastAdd!.Category);
                Assert.Equal(Currency.USD, service.LastAdd.Currency);
                Assert.Equal(Frequency.Biweekly, service.LastAdd.Frequency);
            }
            drain = _work.CloseAdmission();
            Assert.False(drain.IsCompleted); Assert.False(original.OriginalTask!.IsCompleted);
            Assert.False(original.OriginalUiBodyTask!.IsCompleted);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            view.PropertyChanged -= callback;
            add.TrySetResult(returned); update.TrySetResult(null);
            await JoinOriginalBudgetTasksAsync(assertion,
                [original?.DomainTask, original?.OriginalUiBodyTask, original?.OriginalTask, original?.FullTaskObservation?.ActualObserverTask, command, drain]);
        }
        await OriginalTaskObservationAssertions.JoinAndAssertAsync(original!.OriginalTask!, original.FullTaskObservation!);
        Assert.True(original!.OriginalReturnObserved); Assert.True(original.Action!.OriginalReturnObserved);
        if (editing) Assert.Null(original.ActualReturnedValue);
        else Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
        Assert.Same(original.ActualReturnedValue, original.Action.ActualReturnedValue);
    }

    [Fact]
    public async Task ClosedBudgetWork_RefusesBeforeRawIntakeOrDomain()
    {
        var service = new RecordingBudgetService(); var view = CreateEditor(service);
        SetSubmittedBudget(view);
        var drain = _work.CloseAdmission();
        Task? command = null; Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            Assert.IsAssignableFrom<OperationCanceledException>(await Record.ExceptionAsync(() => command));
            verified.Add(command);
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.False(view.IsSaving); Assert.Equal(0, service.AddCalls + service.UpdateCalls);
        }
        catch (Exception failure) { assertion = failure; }
        finally { await JoinOriginalBudgetTasksAsync(assertion, [command, drain], verified); }
    }

    [Theory]
    [InlineData("LimitAmount")]
    [InlineData("StatusText")]
    [InlineData("IsSaving")]
    public async Task BudgetPublicationFailure_PreservesPrimaryAndPreventsDomainEntry(string property)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
        var service = new RecordingBudgetService(); var view = CreateEditor(service);
        SetSubmittedBudget(view); view.StatusText = "previous";
        var primary = new NotSupportedException("Synthetic original publication failure");
        Task? command = null, next = null; Exception? assertion = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        var verified = new HashSet<Task>();
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (e.PropertyName == property && (property != "IsSaving" || view.IsSaving)) throw primary;
        };
        view.PropertyChanged += callback;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutation!;
            Assert.Same(primary, await Record.ExceptionAsync(() => command));
            verified.Add(command); verified.Add(original.OriginalTask!); verified.Add(original.OriginalUiBodyTask!);
            Assert.Same(primary, original.FirstFailure); Assert.Same(primary, original.Action!.FirstFailure);
            Assert.NotNull(original.ParsedInput); Assert.Null(original.DomainTask);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.Action!, original.OriginalTask!, original.OriginalUiBodyTask!, originalObservation!);
            Assert.Same(primary, custody!.FirstCaughtActionFailure);
            Assert.False(original.OriginalReturnObserved); Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            view.PropertyChanged -= callback;
            next = view.SaveCommand.ExecuteAsync(null); await next;
            Assert.Equal(1, service.AddCalls); Assert.False(view.IsSaving);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            view.PropertyChanged -= callback;
            await JoinOriginalBudgetTasksAsync(assertion,
                [original?.OriginalUiBodyTask, original?.OriginalTask, command, next, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], verified);
        }
    }

    [Theory]
    [InlineData("LimitAmount")]
    [InlineData("StatusText")]
    [InlineData("IsSaving")]
    public async Task BudgetPublicationReentry_StopsOldSaveAndPreservesNewVisit(string property)
    {
        var service = new RecordingBudgetService(); var view = CreateEditor(service);
        SetSubmittedBudget(view); view.StatusText = "previous";
        Task? command = null, departure = null, entering = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        object? nextSnapshot = null; Exception? assertion = null; var fired = false;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (fired || e.PropertyName != property || (property == "IsSaving" && !view.IsSaving)) return;
            fired = true; original = view.LastOriginalMutation;
            departure = view.OnNavigatedFromAsync(); entering = view.OnNavigatedToAsync();
            view.LimitAmountText = "new private draft";
            nextSnapshot = view.CaptureRawRecoverySnapshot();
        };
        view.PropertyChanged += callback;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null); await command;
            Assert.True(fired); Assert.NotNull(original); Assert.Null(original!.DomainTask);
            Assert.Equal(0, service.AddCalls + service.UpdateCalls);
            Assert.Null(view.LastOriginalMutation); Assert.Equal("new private draft", view.LimitAmountText);
            Assert.Same(nextSnapshot, view.CurrentRawRecovery);
            Assert.NotSame(original.Action!.Captured.OriginalSession, view.CurrentRawRecovery!.OriginalSession);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalBudgetTasksAsync(assertion,
                [original?.OriginalUiBodyTask, original?.OriginalTask, command, departure, entering]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BudgetEnteredChild_AfterDepartureSettlesOnlyItsCapturedSession(bool fail)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<BudgetFormRawInput>.OriginalWork? custody = null;
        var child = Completion<Guid>(); var service = new RecordingBudgetService { AddTask = child.Task };
        var view = CreateEditor(service); SetSubmittedBudget(view);
        var primary = new InvalidOperationException("Synthetic old child refusal"); var returned = Guid.NewGuid();
        Task? command = null, departure = null, entering = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        object? nextSnapshot = null; Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            command = view.SaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutation!;
            Assert.Same(child.Task, original.DomainTask);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.Action!, original.OriginalTask!, original.OriginalUiBodyTask!, originalObservation!);
            departure = view.OnNavigatedFromAsync(); await departure;
            Assert.Null(view.LastOriginalMutation); Assert.Null(view.CurrentRawRecovery);
            Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            entering = view.OnNavigatedToAsync(); await entering;
            view.LimitAmountText = "next private draft"; nextSnapshot = view.CaptureRawRecoverySnapshot();
            if (fail) child.TrySetException(primary); else child.TrySetResult(returned);
            await command;
            Assert.Same(nextSnapshot, view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Equal("next private draft", view.LimitAmountText); Assert.Empty(view.StatusText);
            Assert.True(custody!.HasOriginalCustody); Assert.Equal(1, service.AddCalls);
            Assert.NotSame(original.Action!.Captured.OriginalSession, view.CurrentRawRecovery!.OriginalSession);
            if (fail)
            {
                Assert.Same(primary, original.FirstFailure); Assert.False(original.OriginalReturnObserved);
                Assert.False(original.Action.OriginalReturnObserved); verified.Add(child.Task);
            }
            else
            {
                Assert.True(original.OriginalReturnObserved); Assert.Equal(returned, Assert.IsType<Guid>(original.ActualReturnedValue));
            }
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            if (fail) child.TrySetException(primary); else child.TrySetResult(returned);
            await JoinOriginalBudgetTasksAsync(assertion,
                [child.Task, original?.OriginalUiBodyTask, original?.OriginalTask, command, departure, entering, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], verified);
        }
    }

    [Fact]
    public async Task BudgetDepartureFailure_DetachesBeforeNotifyingReset()
    {
        var view = CreateEditor(new RecordingBudgetService()); SetSubmittedBudget(view);
        view.EditingId = Guid.NewGuid(); var retained = view.CaptureRawRecoverySnapshot();
        var primary = new NotSupportedException("Synthetic reset callback failure");
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        { if (e.PropertyName == nameof(view.EditingId)) throw primary; };
        Task? departure = null, entering = null; Exception? assertion = null;
        view.PropertyChanged += callback;
        try
        {
            Assert.Same(primary, Record.Exception(() => { departure = view.OnNavigatedFromAsync(); }));
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutation);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.Equal("1,234.50", retained.ImmutablePayload.ImmutableRawInput.LimitAmountText);
            view.PropertyChanged -= callback; entering = view.OnNavigatedToAsync(); await entering;
            Assert.NotSame(retained.OriginalSession, view.CaptureRawRecoverySnapshot().OriginalSession);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalBudgetTasksAsync(assertion, [departure, entering]);
        }
    }

    [Fact]
    public async Task BudgetOuterEntryFailure_DoesNotDisableReentrantSuccessfulVisit()
    {
        var view = CreateEditor(new RecordingBudgetService()); view.IsSaving = true;
        var primary = new NotSupportedException("Synthetic older entry callback failure");
        Task? entering = null, nested = null; Exception? assertion = null; var verified = new HashSet<Task>();
        object? nextSnapshot = null; var fired = false;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (fired || e.PropertyName != nameof(view.IsSaving) || view.IsSaving) return;
            fired = true; nested = view.OnNavigatedToAsync();
            view.LimitAmountText = "new visit"; nextSnapshot = view.CaptureRawRecoverySnapshot();
            throw primary;
        };
        view.PropertyChanged += callback;
        try
        {
            entering = view.OnNavigatedToAsync();
            Assert.Same(primary, await Record.ExceptionAsync(() => entering)); verified.Add(entering);
            Assert.True(fired); Assert.Same(nextSnapshot, view.CurrentRawRecovery);
            Assert.Equal("new visit", view.LimitAmountText);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalBudgetTasksAsync(assertion, [entering, nested], verified);
        }
    }

    [Fact]
    public async Task BudgetDomainAndCleanupFailures_PreserveOriginalOrderedErrors()
    {
        var primary = new NotSupportedException("Synthetic domain failure");
        var cleanup = new NotSupportedException("Synthetic saving cleanup failure");
        var child = Task.FromException<Guid>(primary);
        var service = new RecordingBudgetService { AddTask = child };
        var view = CreateEditor(service); SetSubmittedBudget(view);
        Task? command = null; Exception? assertion = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null; var verified = new HashSet<Task>();
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        { if (e.PropertyName == nameof(view.IsSaving) && !view.IsSaving) throw cleanup; };
        view.PropertyChanged += callback;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null); original = view.LastOriginalMutation!;
            var failure = Assert.IsType<AggregateException>(await Record.ExceptionAsync(() => command));
            await original.FullTaskObservation!.ActualObserverTask!;
            Assert.Collection(failure.InnerExceptions, item => Assert.Same(primary, item), item => Assert.Same(cleanup, item));
            Assert.Collection(original.Failures, item => Assert.Same(primary, item), item => Assert.Same(cleanup, item), item => Assert.Same(failure, item));
            Assert.Same(primary, original.Action!.FirstFailure); Assert.False(original.OriginalReturnObserved);
            verified.UnionWith(new[] { child, original.OriginalUiBodyTask!, original.OriginalTask!, command });
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            view.PropertyChanged -= callback;
            await JoinOriginalBudgetTasksAsync(assertion,
                [child, original?.OriginalUiBodyTask, original?.OriginalTask, command], verified);
        }
    }

    [Theory]
    [InlineData("not-a-number", true, false, "Enter a valid budget amount.")]
    [InlineData("0", true, false, "Enter a budget amount greater than zero.")]
    [InlineData("12", false, false, "Choose a budget category.")]
    [InlineData("12", true, true, "The end date cannot be before the start date.")]
    public async Task BudgetValidation_PreservesOriginalRefusalPolicy(string text, bool selected, bool reversed, string expected)
    {
        var service = new RecordingBudgetService(); var view = CreateEditor(service); SetSubmittedBudget(view);
        view.LimitAmountText = text;
        if (!selected) view.SelectedCategory = null;
        if (reversed) view.EndDate = view.StartDate.AddDays(-1);
        Task? command = null; Exception? assertion = null;
        AddEditBudgetViewModel.OriginalBudgetMutation? original = null;
        try
        {
            command = view.SaveCommand.ExecuteAsync(null); await command; original = view.LastOriginalMutation!;
            Assert.Equal(expected, view.StatusText); Assert.Equal(text, original.Raw.LimitAmountText);
            Assert.Null(original.ParsedInput); Assert.Null(original.DomainTask);
            Assert.False(original.Action!.OriginalReturnObserved); Assert.Equal(0, service.AddCalls + service.UpdateCalls);
        }
        catch (Exception failure) { assertion = failure; }
        finally { await JoinOriginalBudgetTasksAsync(assertion, [original?.OriginalUiBodyTask, original?.OriginalTask, command]); }
    }

    private static void SetSubmittedBudget(AddEditBudgetViewModel view)
    {
        view.SelectedCategory = view.AvailableCategories.Single(item => item.Key == "food");
        view.LimitAmountText = "1,234.50"; view.Currency = Currency.USD; view.Frequency = Frequency.Biweekly;
        view.StartDate = new DateTimeOffset(2026, 7, 4, 0, 0, 0, TimeSpan.FromHours(5.5));
        view.HasEndDate = true; view.EndDate = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.FromHours(5.5));
    }

    private static TaskCompletionSource<T> Completion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static async Task JoinOriginalBudgetTasksAsync(Exception? assertion, IEnumerable<Task?> originals,
        ISet<Task>? verifiedFailures = null)
    {
        var failures = new List<Exception>();
        if (assertion is not null) failures.Add(assertion);
        foreach (var task in originals.Where(item => item is not null).Cast<Task>().Distinct())
        {
            try { await task; }
            catch (Exception failure)
            {
                // An assertion failure never suppresses the original producer error it was observing.
                if (assertion is not null || verifiedFailures?.Contains(task) != true)
                    if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            }
        }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original budget fixture settlement failed.", failures);
    }

    [Fact]
    public void Editor_OffersCanonicalExpenseCategoriesAndEverySupportedCadence()
    {
        var viewModel = CreateEditor(new RecordingBudgetService());

        Assert.Equal(Enum.GetValues<Frequency>(), viewModel.AvailableFrequencies);
        Assert.DoesNotContain(viewModel.AvailableCategories, item => item.Key == "salary");
        Assert.DoesNotContain(viewModel.AvailableCategories, item => item.Key == "refund");
        Assert.DoesNotContain(viewModel.AvailableCategories, item => item.Key == "transfer");
        Assert.Contains(viewModel.AvailableCategories, item => item.Key == "food");
    }

    [Fact]
    public async Task Editor_CreatePassesCurrencyAnchorAndOptionalEndDateExactly()
    {
        var service = new RecordingBudgetService();
        var viewModel = CreateEditor(service);
        viewModel.SelectedCategory = viewModel.AvailableCategories.Single(item => item.Key == "food");
        viewModel.LimitAmountText = "1234.56";
        viewModel.Currency = Currency.USD;
        viewModel.Frequency = Frequency.Biweekly;
        viewModel.StartDate = new DateTimeOffset(2026, 7, 4, 0, 0, 0, TimeSpan.FromHours(5.5));
        viewModel.HasEndDate = true;
        viewModel.EndDate = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.FromHours(5.5));

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(service.LastAdd);
        Assert.Equal("food", service.LastAdd.Category);
        Assert.Equal(1_234.56m, service.LastAdd.LimitAmount);
        Assert.Equal(Currency.USD, service.LastAdd.Currency);
        Assert.Equal(Frequency.Biweekly, service.LastAdd.Frequency);
        Assert.Equal(new DateOnly(2026, 7, 4), service.LastAdd.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 31), service.LastAdd.EndDate);
        Assert.Equal("Budget saved locally. Do not submit this save again.", viewModel.StatusText);
        await viewModel.OnNavigatedFromAsync();
        Assert.Empty(viewModel.StatusText);
    }

    [Fact]
    public void Editor_EditPreservesLegacyIdentityForDisplay()
    {
        var viewModel = CreateEditor(new RecordingBudgetService());

        viewModel.ConfigureForEdit(
            Guid.NewGuid(),
            "legacy_category",
            500m,
            Currency.EUR,
            Frequency.Monthly,
            new DateOnly(2025, 1, 31),
            null);

        Assert.True(viewModel.IsEditing);
        Assert.Equal("legacy_category", viewModel.SelectedCategory?.Key);
        Assert.Equal(Currency.EUR, viewModel.Currency);
        Assert.Equal(new DateTime(2025, 1, 31), viewModel.StartDate.Date);
    }

    [Fact]
    public async Task List_ShowsMissingRateWithoutInventingZeroAndLoadsRevisionHistory()
    {
        var service = new RecordingBudgetService
        {
            Statuses =
            [
                new BudgetStatusDto(
                    Guid.Parse("4f60c17d-0e0f-49b7-a5e1-348061ee037f"),
                    "food",
                    "Food & Dining",
                    100m,
                    0m,
                    0m,
                    Currency.USD,
                    Frequency.Monthly,
                    0d,
                    new DateOnly(2026, 7, 1),
                    new DateOnly(2026, 7, 31),
                    IsCurrencyComplete: false,
                    MissingExchangeRates: [Currency.USD],
                    AlertState: BudgetAlertState.CurrencyIncomplete,
                    RevisionCount: 1,
                    ConfiguredStartDate: new DateOnly(2026, 7, 1)),
            ],
            History =
            [
                new BudgetRevisionDto(
                    Guid.NewGuid(),
                    1,
                    BudgetRevisionKind.Created,
                    "food",
                    100m,
                    Currency.USD,
                    Frequency.Monthly,
                    new DateOnly(2026, 7, 1),
                    null,
                    true,
                    new DateOnly(2026, 7, 1),
                    new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)),
            ],
        };
        var viewModel = new BudgetListViewModel(new NoOpNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        var card = Assert.Single(viewModel.Budgets);

        Assert.Equal("Manual rate needed", card.FormattedSpent);
        Assert.Equal("Manual rate needed", card.FormattedRemaining);
        Assert.Contains("USD", card.UsageLabel, StringComparison.Ordinal);
        Assert.Equal("Manual exchange rate needed", card.StateLabel);

        await card.HistoryCommand.ExecuteAsync(card);

        Assert.True(card.IsHistoryVisible);
        Assert.Contains("Created", Assert.Single(card.HistoryItems), StringComparison.Ordinal);
        Assert.Equal(1, service.HistoryCalls);
    }

    [Fact]
    public async Task List_ShowsLiteralPacePreviousComparisonAndEvidenceActions()
    {
        var navigation = new RecordingNavigationService();
        var service = new RecordingBudgetService
        {
            Statuses =
            [
                new BudgetStatusDto(
                    Guid.Parse("3b67a378-e401-4a2d-b0ae-0dc4830dc0db"),
                    "food",
                    "Household meals",
                    1_000m,
                    600m,
                    400m,
                    Currency.INR,
                    Frequency.Monthly,
                    0.6d,
                    new DateOnly(2026, 8, 1),
                    new DateOnly(2026, 8, 30),
                    AlertState: BudgetAlertState.None,
                    ConfiguredStartDate: new DateOnly(2026, 7, 1),
                    Pacing: new BudgetPacingDto(
                        new DateOnly(2026, 8, 15),
                        15,
                        30,
                        0.5d,
                        "category-budget-pacing-v1",
                        new BudgetPeriodComparisonDto(
                            new DateOnly(2026, 7, 1),
                            new DateOnly(2026, 7, 31),
                            450m,
                            150m,
                            true,
                            []))),
            ],
        };
        var viewModel = new BudgetListViewModel(navigation, service);

        await viewModel.OnNavigatedToAsync();

        var card = Assert.Single(viewModel.Budgets);
        Assert.Equal("60% of limit used", card.UsageLabel);
        Assert.Equal(0.5d, card.ElapsedProgressValue);
        Assert.Equal("15 of 30 days elapsed (50%)", card.PeriodProgressLabel);
        Assert.Contains("80%", card.ThresholdExplanation, StringComparison.Ordinal);
        Assert.Contains("100%", card.ThresholdExplanation, StringComparison.Ordinal);
        Assert.Equal("₹150.00 more than the previous period", card.PreviousComparisonLabel);
        Assert.Equal("₹450.00", card.FormattedPreviousSpent);
        Assert.Contains("No rollover", card.MethodLabel, StringComparison.Ordinal);

        card.CurrentEvidenceCommand.Execute(card);
        card.PreviousEvidenceCommand.Execute(card);

        Assert.Equal(2, navigation.ConfiguredNavigationCalls);
        Assert.Equal(typeof(TransactionListViewModel), navigation.LastNavigation);
    }

    [Fact]
    public void EveryBundledLanguageContainsTheCompleteBudgetResourceSetAndPlaceholders()
    {
        var stringsDirectory = Path.Combine(
            FindRepositoryRoot().FullName,
            "src",
            "Kanakkupilla.UI",
            "Localization");
        // Primary language files use Strings.<language>.axaml; modules add another segment.
        var dictionaries = Directory.GetFiles(stringsDirectory, "Strings.*.axaml")
            .Where(path => Path.GetFileName(path).Split('.').Length == 3)
            .ToArray();
        var expected = ReadBudgetResources(Path.Combine(stringsDirectory, "Strings.en.axaml"));

        Assert.Equal(12, dictionaries.Length);
        Assert.Equal(59, expected.Count);
        foreach (var path in dictionaries)
        {
            var actual = ReadBudgetResources(path);
            Assert.True(
                expected.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(actual.Keys),
                $"{Path.GetFileName(path)} does not match the complete budget resource set.");
            Assert.DoesNotContain(actual, pair => string.IsNullOrWhiteSpace(pair.Value));

            foreach (var key in expected.Keys)
            {
                Assert.Equal(
                    ReadFormatPlaceholders(expected[key]),
                    ReadFormatPlaceholders(actual[key]));
            }
        }
    }

    private static IReadOnlyDictionary<string, string> ReadBudgetResources(string path)
        => XDocument.Load(path)
            .Root!
            .Elements()
            .Select(element => new
            {
                Key = element.Attribute(XName.Get(
                    "Key",
                    "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value,
                Value = element.Value,
            })
            .Where(item => item.Key?.StartsWith("Budget.", StringComparison.Ordinal) == true)
            .ToDictionary(item => item.Key!, item => item.Value, StringComparer.Ordinal);

    private static string[] ReadFormatPlaceholders(string value)
        => Regex.Matches(value, @"\{\d+(?::[^}]*)?\}")
            .Select(match => match.Value)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "Kanakkupilla.slnx")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new InvalidOperationException("Repository root was not found.");
    }

    private AddEditBudgetViewModel CreateEditor(RecordingBudgetService service)
        => new(
            new NoOpNavigationService(),
            service,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 7, 19, 12, 0, 0, TimeSpan.FromHours(5.5))), _work);

    private sealed class RecordingBudgetService : IBudgetService
    {
        public IReadOnlyList<BudgetStatusDto> Statuses { get; init; } = [];
        public IReadOnlyList<BudgetRevisionDto> History { get; init; } = [];
        public AddRequest? LastAdd { get; private set; }
        public UpdateRequest? LastUpdate { get; private set; }
        public Task<Guid>? AddTask { get; init; }
        public Task? UpdateTask { get; init; }
        public int AddCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public int HistoryCalls { get; private set; }

        public Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default)
            => Task.FromResult(Statuses);

        public Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Statuses.FirstOrDefault(item => item.Id == id));

        public Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(
            Guid id,
            CancellationToken ct = default)
        {
            HistoryCalls++;
            return Task.FromResult(History);
        }

        public Task<Guid> AddAsync(
            string category,
            decimal limitAmount,
            Frequency frequency = Frequency.Monthly,
            Currency currency = Currency.INR,
            DateOnly? startDate = null,
            DateOnly? endDate = null,
            CancellationToken ct = default)
        {
            AddCalls++;
            LastAdd = new AddRequest(category, limitAmount, frequency, currency, startDate, endDate);
            return AddTask ?? Task.FromResult(Guid.NewGuid());
        }

        public Task UpdateAsync(
            Guid id,
            decimal limitAmount,
            Frequency frequency,
            DateOnly? endDate = null,
            CancellationToken ct = default)
        {
            UpdateCalls++;
            LastUpdate = new UpdateRequest(id, limitAmount, frequency, endDate);
            return UpdateTask ?? Task.CompletedTask;
        }

        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed record UpdateRequest(Guid Id, decimal LimitAmount, Frequency Frequency, DateOnly? EndDate);

    private sealed record AddRequest(
        string Category,
        decimal LimitAmount,
        Frequency Frequency,
        Currency Currency,
        DateOnly? StartDate,
        DateOnly? EndDate);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private sealed class NoOpNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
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
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { }
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public Type? LastNavigation { get; private set; }
        public int ConfiguredNavigationCalls { get; private set; }
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);
        public void NavigateTo<TViewModel>(Action<TViewModel> configure)
            where TViewModel : ViewModelBase
        {
            LastNavigation = typeof(TViewModel);
            ConfiguredNavigationCalls++;
        }
        public void NavigateTo(ViewModelBase viewModel) => LastNavigation = viewModel.GetType();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => LastNavigation = typeof(TViewModel);
    }
}
