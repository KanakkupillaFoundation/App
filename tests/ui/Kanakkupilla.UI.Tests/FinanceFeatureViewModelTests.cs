using System.Reflection;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.Tests;

public sealed class FinanceFeatureViewModelTests : IAsyncLifetime
{
    [Fact]
    public async Task FinancePublication53_IntervalChangedNewFrequencyStopsTheOlderDependentNoticeChain()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(() =>
        {
            var view = FinanceIntakeView(FeatureIds.Subscriptions);
            var newer = view.ScheduleFrequencyChoices.Single(choice => choice.Value == Frequency.Weekly);
            var old = view.ScheduleFrequencyChoices.Single(choice => choice.Value == Frequency.Yearly);
            var fired = false; var newerReturned = false; var staleDerived = new List<string?>();
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (newerReturned && e.PropertyName is nameof(view.IsRecurrenceIntervalVisible) or nameof(view.IsDueDayVisible))
                    staleDerived.Add(e.PropertyName);
                if (fired || e.PropertyName != nameof(view.EveryNMonthsText) || view.EveryNMonthsText != "12") return;
                fired = true; view.SelectedScheduleFrequency = newer;
                Assert.Same(newer, view.SelectedScheduleFrequency); Assert.Equal("1", view.EveryNMonthsText);
                newerReturned = true;
            };
            view.PropertyChanged += changed;
            try
            {
                view.SelectedScheduleFrequency = old;
                Assert.True(fired); Assert.Same(newer, view.SelectedScheduleFrequency); Assert.Equal("1", view.EveryNMonthsText);
                Assert.Empty(staleDerived); Assert.False(view.IsRecurrenceIntervalVisible); Assert.False(view.IsDueDayVisible);
            }
            finally { view.PropertyChanged -= changed; }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task FinanceIntent52_OnlyCleanCompletionAndExplicitCancelOrEditCreateFreshSameVisitIntents()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var baseSetup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)baseSetup).HasProfile = true;
            var basePlan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); ((PlanServiceProxy)(object)basePlan).LifecycleFeatureId = FeatureIds.Income;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>(); var serviceTasks = new List<Task?>();
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            TaskCompletionSource? child = null, entered = null; var calls = new List<string>();
            object? Invoke(object receiver, MethodInfo method, object?[]? args)
            {
                if (method.Name is nameof(IPhaseOneSetupService.AddIncomeSourceAsync) or nameof(IPhaseOnePlanService.UpdateIncomeSourceAsync))
                { calls.Add(method.Name); entered!.TrySetResult(); serviceTasks.Add(child!.Task); return child.Task; }
                var returned = ForwardFinance53(receiver, method, args); if (returned is Task task) serviceTasks.Add(task); return returned;
            }
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => Invoke(baseSetup, method, args));
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) => Invoke(basePlan, method, args));
            var view = new FinanceFeatureViewModel(FeatureIds.Income, setup, plan, null!, capturedWork, accountService: accounts,
                formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            var eligible = new List<bool>(); EventHandler eligibility = (_, _) => eligible.Add(view.AddCommand.CanExecute(null));
            var retained = new List<Task?>(); Exception? first = null;
            view.AddCommand.CanExecuteChanged += eligibility;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                for (var cycle = 0; cycle < 3; cycle++)
                {
                    if (cycle == 1) view.CancelEditCommand.Execute(null);
                    if (cycle == 2)
                    {
                        var row = Assert.Single(view.Rows); row.EditCommand!.Execute(row); Assert.True(view.IsEditing);
                        view.GrossAmountText = string.Empty; view.TaxWithheldAmountText = string.Empty;
                    }
                    view.NameText = "explicit intent " + cycle; view.AmountText = "500";
                    child = new(TaskCreationOptions.RunContinuationsAsynchronously); entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null; var returnedRead = false;
                    Task? command = null; FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null; Exception? inner = null;
                    try
                    {
                        Assert.True(view.AddCommand.CanExecute(null)); command = view.AddCommand.ExecuteAsync(null); retained.Add(command);
                        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                        Assert.Same(child.Task, custody.ActionDomainTask); Assert.True(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn);
                        child.TrySetResult(); await command; Assert.Equal(cycle + 1, calls.Count);
                        Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn); Assert.False(view.IsEditing);
                        Assert.Equal(string.Empty, view.NameText); Assert.True(view.AddCommand.CanExecute(null)); Assert.NotEmpty(eligible); Assert.True(eligible[^1]);
                        Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                        returnedRead = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                        Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
                    }
                    catch (Exception error) { inner = error; }
                    finally
                    {
                        child.TrySetResult(); retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, child.Task]);
                        try { await NextThreeOriginalTasks.JoinAsync(inner, retained.Concat(serviceTasks).Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                        catch (Exception error) { inner = error; }
                        if (read is not null && !returnedRead)
                            try { returnedRead = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                            catch (Exception error) { inner = inner is null ? error : new AggregateException(inner, error); }
                        await OriginalUiTaskSettlement.JoinAsync(inner, []);
                    }
                }
                Assert.Equal(new[] { nameof(IPhaseOneSetupService.AddIncomeSourceAsync), nameof(IPhaseOneSetupService.AddIncomeSourceAsync), nameof(IPhaseOnePlanService.UpdateIncomeSourceAsync) }, calls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.AddCommand.CanExecuteChanged -= eligibility; child?.TrySetResult();
                await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(serviceTasks).Concat(capturedWork.Bodies).Concat(capturedWork.Returned));
            }
        });
    }

    [Theory]
    [InlineData(true, "draft", false)]
    [InlineData(false, "draft", false)]
    [InlineData(false, "draft", true)]
    [InlineData(true, "token", false)]
    [InlineData(false, "root", false)]
    [InlineData(false, "field", false)]
    public async Task FinanceTransition51_AllPrivacyRootsRetireBeforeCallbacksAndOldCleanupCannotTouchSuccessor(
        bool repeatedEntry, string boundary, bool throwAfterSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)setup).HasProfile = true;
            var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); ((PlanServiceProxy)(object)plan).LifecycleFeatureId = FeatureIds.Income;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>(); var rates = new RecordingLiveRateSession();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false); var capturedWork = new NextThreeWorkCapture(_work);
            var view = new FinanceFeatureViewModel(FeatureIds.Income, setup, plan, null!, capturedWork, accountService: accounts,
                liveRates: rates, formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            object[] Roots() => [view.Rows, view.AccountChoices, view.SourceAccountChoices, view.ExpenseCategoryChoices, view.GoalChoices, view.AssetChoices];
            CancellationTokenSource CurrentCancellation() => Assert.IsType<CancellationTokenSource>(typeof(FinanceFeatureViewModel)
                .GetField("_visitCancellation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view));
            var failure = new ApplicationException("exact old Finance retirement callback failure");
            var retained = new List<Task?>(); Task? successor = null; object[]? successorRoots = null; CancellationTokenSource? successorCancellation = null;
            FinanceFormRawInput? expected = null; var fired = false; var armed = false; var lateNameNotices = 0; Exception? first = null;
            object[] oldRoots = []; var oldDictionaries = new Dictionary<string, object>();
            void Reenter()
            {
                if (fired) return; fired = true;
                Assert.Equal(string.Empty, view.NameText); Assert.Equal("0", view.AmountText); Assert.Equal(string.Empty, view.PriceChangeReasonText);
                Assert.Null(view.SelectedAccount); Assert.False(view.IsEditing); Assert.False(view.IsBusy);
                var currentRoots = Roots();
                for (var i = 0; i < oldRoots.Length; i++) Assert.NotSame(oldRoots[i], currentRoots[i]);
                foreach (var (name, original) in oldDictionaries)
                {
                    var current = typeof(FinanceFeatureViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view);
                    Assert.NotSame(original, current); Assert.Equal(0, Assert.IsAssignableFrom<System.Collections.IDictionary>(current).Count);
                }
                view.NameText = "exact successor Finance"; view.AmountText = "new unfinished .."; view.PriceChangeReasonText = "new private reason";
                view.StartDate = new DateTimeOffset(2031, 2, 3, 4, 5, 6, TimeSpan.FromMinutes(330));
                view.EndDate = view.StartDate.AddYears(2); view.NextBillingDate = view.StartDate.AddMonths(2);
                view.TrialEndDate = view.StartDate.AddDays(3); view.PriceChangeEffectiveDate = view.StartDate.AddDays(4);
                successor = view.OnNavigatedToAsync(); retained.Add(successor); successorRoots = Roots(); successorCancellation = CurrentCancellation();
                expected = view.CaptureRawRecoveryInput(); armed = true;
                if (throwAfterSuccessor) throw failure;
            }
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (armed && e.PropertyName == nameof(view.NameText)) lateNameNotices++;
                if (boundary == "draft" && e.PropertyName == nameof(view.DraftRecovery)) Reenter();
                if (boundary == "field" && e.PropertyName == nameof(view.NameText)) Reenter();
            };
            System.Collections.Specialized.NotifyCollectionChangedEventHandler rootChanged = (_, _) => { if (boundary == "root") Reenter(); };
            CancellationTokenRegistration registration = default;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial; Assert.NotEmpty(view.Rows);
                view.NameText = "old confidential Finance"; view.AmountText = "777 unfinished"; view.PriceChangeReasonText = "old private reason";
                var oldDraft = view.DraftRecovery; var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var oldSession, out var borrow));
                Assert.True(oldSession!.TryReturnSnapshotBorrow(borrow!, view, reader)); oldRoots = Roots();
                foreach (var name in new[] { "_incomeSources", "_loanEmis", "_subscriptions", "_recurringExpenses", "_recurringInvestments", "_recurringSavings" })
                    oldDictionaries.Add(name, typeof(FinanceFeatureViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!);
                var oldCancellation = CurrentCancellation(); var oldToken = oldCancellation.Token;
                registration = oldToken.Register(() => { if (boundary == "token") Reenter(); });
                view.PropertyChanged += changed; view.Rows.CollectionChanged += rootChanged;
                Task? transition = null;
                var transitionFailure = await Record.ExceptionAsync(async () => { transition = repeatedEntry ? view.OnNavigatedToAsync() : view.OnNavigatedFromAsync(); retained.Add(transition); await transition; });
                if (throwAfterSuccessor) { Assert.NotNull(transitionFailure); NextThreeOriginalTasks.AssertRawLeaves(transitionFailure!, failure); }
                else Assert.Null(transitionFailure);
                Assert.True(fired); await successor!; Assert.True(oldToken.IsCancellationRequested);
                Assert.NotSame(oldCancellation, successorCancellation); Assert.Same(successorCancellation, CurrentCancellation()); Assert.False(successorCancellation!.IsCancellationRequested);
                Assert.NotNull(expected); var after = view.CaptureRawRecoveryInput(); Assert.Equal(expected!.Main, after.Main);
                Assert.True(expected.Main.StartDate.EqualsExact(after.Main.StartDate)); Assert.True(expected.Main.EndDate.EqualsExact(after.Main.EndDate));
                Assert.True(expected.Main.NextBillingDate.EqualsExact(after.Main.NextBillingDate)); Assert.True(expected.Main.TrialEndDate.EqualsExact(after.Main.TrialEndDate));
                Assert.True(expected.Main.PriceChangeEffectiveDate.EqualsExact(after.Main.PriceChangeEffectiveDate));
                for (var i = 0; i < successorRoots!.Length; i++) Assert.Same(successorRoots[i], Roots()[i]);
                Assert.Equal(0, lateNameNotices); Assert.True(view.AddCommand.CanExecute(null));
                // This genuine session event proves the new rate subscription survived old cleanup.
                var previousRateLoad = view.LastOriginalRateLoadTask; rates.PublishRatesChanged();
                var rateLoad = Assert.IsAssignableFrom<Task>(view.LastOriginalRateLoadTask); retained.Add(rateLoad);
                Assert.NotSame(previousRateLoad, rateLoad); await rateLoad;
                Assert.Equal("exact successor Finance", view.NameText); Assert.Equal("new unfinished ..", view.AmountText);
            }
            catch (Exception error) { first = error; }
            finally
            {
                armed = false; view.PropertyChanged -= changed;
                if (oldRoots.Length != 0) ((System.Collections.ObjectModel.ObservableCollection<FeatureRowViewModel>)oldRoots[0]).CollectionChanged -= rootChanged;
                registration.Dispose(); retained.AddRange([successor, view.LastOriginalRateLoadTask]);
                await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure);
            }
        });
    }

    [Fact]
    public async Task FinanceEntry51_GenuineInactiveInputPreservesRawDatesAndFormInsteadOfRetiringIncomingData()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)setup).HasProfile = true;
            var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); ((PlanServiceProxy)(object)plan).LifecycleFeatureId = FeatureIds.Income;
            var view = new FinanceFeatureViewModel(FeatureIds.Income, setup, plan, null!, _work);
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave;
                view.NameText = "configured inactive incoming form"; view.AmountText = "unfinished amount";
                view.StartDate = new DateTimeOffset(2031, 7, 9, 10, 11, 12, TimeSpan.FromMinutes(330));
                view.EndDate = view.StartDate.AddYears(3); view.NextBillingDate = view.StartDate.AddMonths(1);
                view.TrialEndDate = view.StartDate.AddDays(2); view.PriceChangeEffectiveDate = view.StartDate.AddDays(3);
                var before = view.CaptureRawRecoveryInput().Main;
                var entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry; var after = view.CaptureRawRecoveryInput().Main;
                Assert.Equal(before.NameText, after.NameText); Assert.Equal(before.AmountText, after.AmountText);
                Assert.True(before.StartDate.EqualsExact(after.StartDate)); Assert.True(before.EndDate.EqualsExact(after.EndDate));
                Assert.True(before.NextBillingDate.EqualsExact(after.NextBillingDate)); Assert.True(before.TrialEndDate.EqualsExact(after.TrialEndDate));
                Assert.True(before.PriceChangeEffectiveDate.EqualsExact(after.PriceChangeEffectiveDate)); Assert.False(view.HasEnteredSubmission);
            }
            catch (Exception error) { first = error; }
            finally { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
        });
    }

    [Theory]
    [InlineData("held")]
    [InlineData("keep")]
    [InlineData("history-refuse")]
    public async Task FinanceOwned37_DraftUsesFeatureContextAndGenuineCloseWithoutGrantingImportedHistory(string scenario)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new RecoveryTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(FeatureIds.Emis, null!, null!, null!, _work,
                formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope)
            { NameText = "current unfinished Finance", AmountText = "not parsed .." };
            var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
            Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, reader));
            var current = view.CaptureRawRecoveryInput(); var kept = new FinanceFormRawInput(current.Main with { NameText = "stored other Finance" }, current.Rows);
            await NextThreeOwnedDraft.ObserveAsync(view.DraftRecovery, stores.Binding<FinanceFormRawInput>(FormRecoveryKind.Finance, FeatureIds.Emis),
                kept, () => view.NameText, raw => { Assert.Equal(current.Main, raw.Main); Assert.Equal(current.Rows, raw.Rows); }, scenario, scope);
            Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinanceOwned37_GenuineUiBeforeCoreUsesOnlyItsActualDecisionAndNeverInventsCoreReturn(bool callbackFails)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var setupCalls = 0; var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
            { setupCalls++; throw new ApplicationException("The original UI must decline before Core/setup: " + method.Name); });
            var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); ((PlanServiceProxy)(object)plan).LifecycleFeatureId = FeatureIds.Income;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(FeatureIds.Income, setup, plan, null!, capturedWork, accountService: accounts,
                formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            var failure = new ApplicationException("actual original pre-Core busy callback failure");
            for (var cycle = 0; cycle < (callbackFails ? 1 : 5); cycle++)
            {
                view.NameText = "original before-Core form"; view.AmountText = "500";
                var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null;
                FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
                var retained = new List<Task?>(); Task? command = null, successorEntry = null; Exception? first = null;
                var fired = false; var returnAttempted = false;
                System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
                {
                    if (fired || e.PropertyName != nameof(view.IsBusy) || view.IsBusy) return;
                    fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody)); successorEntry = view.OnNavigatedToAsync(); retained.Add(successorEntry);
                    view.NameText = "successor before-Core form"; view.AmountText = "successor invalid raw";
                    if (callbackFails) throw failure;
                };
                view.PropertyChanging += changing;
                try
                {
                    command = view.AddCommand.ExecuteAsync(null); retained.Add(command);
                    var commandFailure = await Record.ExceptionAsync(() => command);
                    if (commandFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(commandFailure, failure);
                    Assert.True(fired); Assert.NotNull(custody); await successorEntry!;
                    var ui = Assert.IsAssignableFrom<Task<OriginalUiActionDecision>>(custody!.ActionBodyTask); retained.Add(ui);
                    var uiFailure = await Record.ExceptionAsync(() => ui);
                    if (callbackFails)
                    {
                        if (uiFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(uiFailure, failure);
                        else Assert.Equal(OriginalUiActionDecisionKind.HeldOrUnresolved, (await ui).Kind);
                        Assert.Same(failure, custody.ActionFrame!.FirstFailure);
                    }
                    else
                    {
                        Assert.Null(uiFailure); var decision = await ui;
                        Assert.Equal(OriginalUiActionDecisionKind.NormalBeforeDomain, decision.Kind); Assert.Same(decision, custody.ActionUiReturnedValue);
                        Assert.True(custody.ActionUiReturnObserved); Assert.True(custody.ActionPostludeReturnsJoined);
                    }
                    Assert.Equal(0, setupCalls); Assert.Null(custody.ActionDomainTask); Assert.Null(custody.ActionDefaultTask);
                    Assert.Equal(new[] { 3, 4, 5 }, custody.ActionAdditionalReturns.Select(operand => operand.Index));
                    Assert.All(custody.ActionAdditionalReturns, operand => { Assert.Null(operand.Actual); Assert.Null(operand.Value); });
                    Assert.Equal("successor before-Core form", view.NameText); Assert.Equal("successor invalid raw", view.AmountText);
                    Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn); Assert.True(view.AddCommand.CanExecute(null));
                    Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                    returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                    if (callbackFails) { Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames); }
                    else { Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames); }
                    Assert.Equal("successor before-Core form", view.NameText); Assert.Equal("successor invalid raw", view.AmountText);
                }
                catch (Exception error) { first = error; }
                finally
                {
                    view.PropertyChanging -= changing; retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, successorEntry]);
                    try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure); }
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
    [InlineData("add", false, false)]
    [InlineData("add", true, false)]
    [InlineData("other-edit", false, false)]
    [InlineData("other-edit", true, false)]
    [InlineData("same-edit", false, false)]
    [InlineData("same-edit", true, false)]
    [InlineData("other-edit", true, true)]
    public async Task FinanceRowRemoval52_OnlyRemovingTheEditedRowResetsTheActiveForm(string intent, bool owned, bool archive)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var baseSetup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)baseSetup).HasProfile = true;
            var basePlan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); var planProxy = (PlanServiceProxy)(object)basePlan; planProxy.LifecycleFeatureId = FeatureIds.Income;
            var seed = await basePlan.GetIncomeSourcesAsync(); var firstDto = Assert.Single(seed); var secondDto = firstDto with { Id = Guid.NewGuid(), Name = "Other income" };
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.GetAllAsync), method.Name);
                return Task.FromResult<IReadOnlyList<AccountSummaryDto>>([new(planProxy.LinkedAccountId, "Linked account", AccountType.Savings, Currency.EUR, 1000m, null, false, 0)]);
            });
            var child = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var deleteCalls = 0; Guid? deleted = null; var actualQueries = new List<Task?>();
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) =>
            {
                if (method.Name is nameof(IPhaseOnePlanService.DeleteIncomeSourceAsync) or nameof(IPhaseOnePlanService.ArchiveIncomeSourceAsync))
                { Assert.Equal(archive ? nameof(IPhaseOnePlanService.ArchiveIncomeSourceAsync) : nameof(IPhaseOnePlanService.DeleteIncomeSourceAsync), method.Name); deleteCalls++; deleted = (Guid)args![0]!; entered.TrySetResult(); return child.Task; }
                if (method.Name == nameof(IPhaseOnePlanService.GetIncomeSourcesAsync))
                {
                    IReadOnlyList<IncomeSourceDto> values = child.Task.IsCompletedSuccessfully && deleted is Guid removed
                        ? new[] { firstDto, secondDto }.Where(value => value.Id != removed).ToArray() : [firstDto, secondDto];
                    var actual = Task.FromResult(values); actualQueries.Add(actual); return actual;
                }
                var query = ForwardFinance53(basePlan, method, args); if (query is Task task) actualQueries.Add(task); return query;
            });
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(FeatureIds.Income, baseSetup, plan, null!, capturedWork,
                accountService: accounts, formRecoveryStores: owned ? stores : null, recoveryLockState: state, recoveryRetentionScope: owned ? scope : null);
            var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null; var returnAttempted = false;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial; Assert.Equal(2, view.Rows.Count);
                var deleting = view.Rows.Single(row => row.Id == firstDto.Id);
                if (intent != "add")
                {
                    var editingRow = view.Rows.Single(row => row.Id == (intent == "same-edit" ? firstDto.Id : secondDto.Id));
                    editingRow.EditCommand!.Execute(editingRow); Assert.True(view.IsEditing);
                }
                view.NameText = "unrelated unfinished form"; view.AmountText = "invalid unfinished amount";
                view.PriceChangeReasonText = "preserved unfinished evidence";
                var before = view.CaptureRawRecoveryInput().Main;
                if (archive) command = deleting.ArchiveCommand!.ExecuteAsync(deleting);
                else { deleting.RequestDeleteCommand.Execute(null); Assert.True(deleting.IsDeleteConfirmationVisible); command = deleting.ConfirmDeleteCommand.ExecuteAsync(null); }
                retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(firstDto.Id, deleted);
                if (owned) { Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody; }
                else custody = view.LastOriginalActionCustody;
                Assert.NotNull(custody); Assert.Same(child.Task, custody!.ActionDomainTask); Assert.False(command.IsCompleted);
                child.TrySetResult(); await command; Assert.Equal(1, deleteCalls);
                var after = view.CaptureRawRecoveryInput().Main;
                if (intent == "same-edit")
                { Assert.False(after.IsEditing); Assert.Null(after.EditingItemId); Assert.Equal(string.Empty, after.NameText); Assert.Equal("0", after.AmountText); }
                else
                {
                    Assert.Equal(before, after); Assert.True(before.StartDate.EqualsExact(after.StartDate)); Assert.True(before.EndDate.EqualsExact(after.EndDate));
                    Assert.True(before.NextBillingDate.EqualsExact(after.NextBillingDate)); Assert.True(before.TrialEndDate.EqualsExact(after.TrialEndDate));
                    Assert.True(before.PriceChangeEffectiveDate.EqualsExact(after.PriceChangeEffectiveDate));
                    Assert.Equal(intent == "other-edit", view.IsEditing);
                }
                Assert.Equal(secondDto.Id, Assert.Single(view.Rows).Id); Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn);
                Assert.True(view.AddCommand.CanExecute(null));
            }
            catch (Exception error) { first = error; }
            finally
            {
                child.TrySetResult(); retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, child.Task, archive ? view.ArchiveCommand.ExecutionTask : view.DeleteCommand.ExecutionTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(actualQueries).Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData("sync", false, false)]
    [InlineData("sync", false, true)]
    [InlineData("sync", true, false)]
    [InlineData("sync", true, true)]
    [InlineData("fault", false, false)]
    [InlineData("fault", false, true)]
    [InlineData("fault", true, false)]
    [InlineData("fault", true, true)]
    [InlineData("notification", false, false)]
    [InlineData("notification", false, true)]
    [InlineData("notification", true, false)]
    [InlineData("notification", true, true)]
    [InlineData("status", false, false)]
    [InlineData("status", false, true)]
    [InlineData("status", true, false)]
    [InlineData("status", true, true)]
    [InlineData("reset", false, false)]
    [InlineData("reset", false, true)]
    [InlineData("reset", true, false)]
    [InlineData("reset", true, true)]
    [InlineData("reload", false, false)]
    [InlineData("reload", false, true)]
    [InlineData("reload", true, false)]
    [InlineData("reload", true, true)]
    [InlineData("eligibility", false, false)]
    [InlineData("eligibility", false, true)]
    [InlineData("eligibility", true, false)]
    [InlineData("eligibility", true, true)]
    public async Task FinanceIntent52_EnteredOriginalDoesNotRenewAfterUnknownOrLaterTailFailure(string failureAt, bool owned, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new ApplicationException("exact original Finance " + failureAt + " failure");
            var domain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reload = new TaskCompletionSource<PlanSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reloadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var baseSetup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)baseSetup).HasProfile = true;
            var basePlan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); ((PlanServiceProxy)(object)basePlan).LifecycleFeatureId = FeatureIds.Emis;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
            var calls = 0; var domainReturned = false; var serviceTasks = new List<Task?>();
            object? Invoke(object receiver, MethodInfo method, object?[]? args)
            {
                if (method.Name is "AddLoanEmiAsync" or "UpdateLoanEmiAsync")
                {
                    calls++; entered.TrySetResult(); if (failureAt == "sync") throw failure;
                    serviceTasks.Add(domain.Task); return domain.Task;
                }
                if (failureAt == "reload" && domainReturned && method.Name == nameof(IPhaseOnePlanService.GetPlanSummaryAsync))
                { reloadEntered.TrySetResult(); serviceTasks.Add(reload.Task); return reload.Task; }
                var actual = ForwardFinance53(receiver, method, args); if (actual is Task task) serviceTasks.Add(task); return actual;
            }
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => Invoke(baseSetup, method, args));
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) => Invoke(basePlan, method, args));
            var notification = RecordingServiceProxy.Create<ILocalNotificationCoordinator>((method, _) =>
            {
                Assert.Equal(nameof(ILocalNotificationCoordinator.RefreshAsync), method.Name);
                var actual = failureAt == "notification" ? Task.FromException<LocalNotificationRefreshResult>(failure)
                    : Task.FromResult(new LocalNotificationRefreshResult(Kanakkupilla.Application.Interfaces.Platform.LocalNotificationAuthorizationStatus.Authorized, true, 0));
                serviceTasks.Add(actual); return actual;
            });
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, capturedWork,
                localNotificationCoordinator: notification, accountService: accounts,
                formRecoveryStores: owned ? stores : null, recoveryLockState: state, recoveryRetentionScope: owned ? scope : null);
            var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null; var returnAttempted = false; var notifiedFailure = false;
            var eligibility = new List<bool>(); var statuses = new List<string>();
            System.ComponentModel.PropertyChangedEventHandler statusChanged = (_, e) =>
            { if (e.PropertyName == nameof(view.Status)) statuses.Add(view.Status); };
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (notifiedFailure || !view.HasKnownSubmissionReturn) return;
                if ((failureAt == "status" && e.PropertyName == nameof(view.Status)) ||
                    (failureAt == "reset" && e.PropertyName == nameof(view.NameText))) { notifiedFailure = true; throw failure; }
            };
            EventHandler eligibilityChanged = (_, _) =>
            {
                eligibility.Add(view.AddCommand.CanExecute(null));
                if (!notifiedFailure && failureAt == "eligibility" && view.HasKnownSubmissionReturn && !view.IsBusy)
                { notifiedFailure = true; throw failure; }
            };
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (editing) { var row = Assert.Single(view.Rows); row.EditCommand!.Execute(row); }
                view.NameText = "original form"; view.AmountText = "500"; view.OutstandingAmountText = "5000";
                view.PropertyChanging += changing; view.PropertyChanged += statusChanged; view.AddCommand.CanExecuteChanged += eligibilityChanged;
                command = view.AddCommand.ExecuteAsync(null); retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (owned) { Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody; }
                else custody = view.LastOriginalActionCustody;
                Assert.NotNull(custody); Assert.True(view.HasEnteredSubmission); Assert.False(view.AddCommand.CanExecute(null));
                if (failureAt != "sync")
                {
                    Assert.Same(domain.Task, custody!.ActionDomainTask); Assert.Contains("still in progress", view.Status, StringComparison.Ordinal);
                    if (failureAt == "fault") domain.TrySetException(failure);
                    else { domainReturned = true; domain.TrySetResult(); }
                }
                else Assert.Null(custody!.ActionDomainTask);
                if (failureAt == "reload")
                {
                    await reloadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.False(command.IsCompleted); Assert.Equal(string.Empty, view.NameText); // Reset already looked complete.
                    Assert.True(view.HasEnteredSubmission); Assert.True(view.HasKnownSubmissionReturn);
                    var premature = view.AddCommand.ExecuteAsync(null); retained.Add(premature); await premature; Assert.Equal(1, calls);
                    Assert.False(view.AddCommand.CanExecute(null)); reload.TrySetException(failure);
                }
                var commandFailure = await Record.ExceptionAsync(() => command);
                if (commandFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(commandFailure, failure);
                Assert.Equal(1, calls); Assert.True(view.HasEnteredSubmission);
                Assert.Equal(failureAt is not ("sync" or "fault"), view.HasKnownSubmissionReturn);
                Assert.Same(failure, custody.ActionFrame!.FirstFailure); Assert.False(view.IsBusy);
                var outcome = failureAt is "sync" or "fault" ? "outcome is unconfirmed" : "returned normally";
                Assert.Contains(outcome, view.Status, StringComparison.Ordinal); Assert.NotEmpty(statuses);
                Assert.Contains(outcome, statuses[^1], StringComparison.Ordinal); // The existing binding really received the outcome.
                Assert.False(view.AddCommand.CanExecute(null)); Assert.NotEmpty(eligibility); Assert.False(eligibility[^1]);
                if (failureAt is "status" or "reset" or "eligibility") Assert.True(notifiedFailure);
                if (failureAt is "reload" or "eligibility") Assert.Equal(string.Empty, view.NameText);
                view.NameText = "changed text is same failed intent"; view.AmountText = "900";
                var repeat = view.AddCommand.ExecuteAsync(null); retained.Add(repeat); await repeat;
                Assert.Equal(1, calls); Assert.False(view.AddCommand.CanExecute(null)); Assert.True(view.HasEnteredSubmission);
                Assert.Null(custody.ActionRetirementReceipt);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; view.PropertyChanged -= statusChanged; view.AddCommand.CanExecuteChanged -= eligibilityChanged;
                domain.TrySetResult(); reload.TrySetResult(new PlanSummaryDto(0m, 0m, 0m, 0, 0, 0, [], IsCurrencyComplete: true));
                retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, domain.Task, reload.Task]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(serviceTasks).Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                if (owned && custody is not null)
                    try { Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinanceOwned37_UnknownPreflightAcrossFeatureContextsKeepsC3AndRefusesFourth(bool beforeTask)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var capturedWork = new NextThreeWorkCapture(_work); var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var queries = 0; var domains = 0; var retained = new List<Task?>(); var failures = new List<Exception>();
            var reads = new List<(FinanceFeatureViewModel View, FinanceFeatureViewModel.OriginalActionRead Read, object Reader)>();
            var holds = new List<TaskCompletionSource<PhaseOneSetupStatusDto>>(); var custodies = new List<FormRecoveryActions<FinanceFormRawInput>.OriginalWork>();
            Exception? first = null;
            try
            {
                foreach (var feature in new[] { FeatureIds.Income, FeatureIds.Subscriptions, FeatureIds.Emis })
                {
                    var failure = new ApplicationException("exact unknown original setup " + feature); failures.Add(failure);
                    var query = new TaskCompletionSource<PhaseOneSetupStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously); holds.Add(query);
                    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
                    {
                        if (method.Name != nameof(IPhaseOneSetupService.GetStatusAsync)) { domains++; throw new NotSupportedException(method.Name); }
                        queries++; entered.TrySetResult(); if (beforeTask) throw failure; retained.Add(query.Task); return query.Task;
                    });
                    var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
                    var view = new FinanceFeatureViewModel(feature, setup, plan, null!, capturedWork,
                        formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope)
                    { NameText = "original unknown form", AmountText = "500" };
                    var command = view.AddCommand.ExecuteAsync(null); retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    var reader = new object(); Assert.True(view.TryBorrowLastOriginalAction(reader, out var read)); reads.Add((view, read!, reader));
                    var custody = read!.Custody; custodies.Add(custody);
                    var setupOperand = Assert.Single(custody.ActionAdditionalReturns.Where(value => value.Index == 4));
                    if (beforeTask) Assert.Null(setupOperand.Actual); else { Assert.Same(query.Task, setupOperand.Actual); query.TrySetException(failure); }
                    var commandFailure = await Record.ExceptionAsync(() => command); if (commandFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(commandFailure, failure);
                    Assert.Same(failure, custody.ActionFrame!.FirstFailure); Assert.Null(custody.ActionDomainTask); Assert.Null(custody.ActionRetirementReceipt);
                    Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn);
                    Assert.Equal(OriginalUiActionDecisionKind.HeldOrUnresolved, Assert.IsType<OriginalUiActionDecision>(custody.ActionUiReturnedValue).Kind);
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                }
                Assert.Equal(3, queries); Assert.Equal(0, domains); Assert.Equal(3, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount);
                var fourthSetup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
                { queries++; throw new ApplicationException("Fourth capacity-refused owner must not call " + method.Name); });
                var fourth = new FinanceFeatureViewModel(FeatureIds.RecurringExpenses, fourthSetup,
                    DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(), null!, capturedWork,
                    formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope)
                { NameText = "fourth unknown original", AmountText = "500" };
                var refused = fourth.AddCommand.ExecuteAsync(null); retained.Add(refused); await refused;
                Assert.Equal(3, queries); Assert.Equal(3, scope.ChargedCustodyFrames); Assert.Equal(0, domains);
                foreach (var custody in custodies) Assert.Null(custody.ActionRetirementReceipt);
            }
            catch (Exception error) { first = error; }
            finally
            {
                foreach (var hold in holds) hold.TrySetResult(new(false, false, 0, 0, 0, 0, 0, 0, SetupState.NotStarted));
                foreach (var custody in custodies) retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failures.ToArray()); }
                catch (Exception error) { first = error; }
                foreach (var item in reads)
                    try { Assert.True(item.View.ReturnOriginalActionRead(item.Read, item.Reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { Assert.Equal(3, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData("status")]
    [InlineData("title")]
    [InlineData("button")]
    public async Task FinancePublication53_ChangingPreservesNonrawListenerBackingAndRefusesOldReset(string target)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(() =>
        {
            var view = FinanceIntakeView(FeatureIds.Emis); view.NameText = "original form"; view.AmountText = "17"; view.DueDayText = "9";
            var fired = false;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired || e.PropertyName != nameof(view.NameText)) return; fired = true;
                switch (target)
                {
                    case "status": view.Status = "listener exact value"; break;
                    case "title": view.FormTitle = "listener exact value"; break;
                    case "button": view.ActionButtonText = "listener exact value"; break;
                }
            };
            view.PropertyChanging += changing;
            try
            {
                view.CancelEditCommand.Execute(null); Assert.True(fired);
                Assert.Equal("original form", view.NameText); Assert.Equal("17", view.AmountText); Assert.Equal("9", view.DueDayText);
                Assert.Equal("listener exact value", target switch { "status" => view.Status, "title" => view.FormTitle, _ => view.ActionButtonText });
            }
            finally { view.PropertyChanging -= changing; }
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinancePublication53_NestedOrdinaryChangedEditRunsItsRealDependentHook(bool accountEdit)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var feature = accountEdit ? FeatureIds.RecurringSavings : FeatureIds.Subscriptions;
            var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)setup).HasProfile = true;
            var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); var proxy = (PlanServiceProxy)(object)plan; proxy.LifecycleFeatureId = feature;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
            var view = new FinanceFeatureViewModel(feature, setup, plan, null!, _work, accountService: accounts);
            var retained = new List<Task?>(); Exception? first = null; var fired = false; var listenerReturned = false; var laterOldNotices = 0;
            AccountChoice? selected = null; FrequencyChoice? frequency = null;
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (listenerReturned && e.PropertyName == (accountEdit ? nameof(view.SelectedAccount) : nameof(view.SelectedScheduleFrequency))) laterOldNotices++;
                if (fired || e.PropertyName != nameof(view.NameText)) return;
                fired = true;
                if (accountEdit) { selected = view.AccountChoices.Last(); view.SelectedAccount = selected; }
                else { frequency = view.ScheduleFrequencyChoices.Single(choice => choice.Value == Frequency.Yearly); view.SelectedScheduleFrequency = frequency; }
                listenerReturned = true;
            };
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                view.NameText = "before staged edit";
                view.PropertyChanged += changed; var row = Assert.Single(view.Rows); row.EditCommand!.Execute(row);
                Assert.True(fired); Assert.Equal(0, laterOldNotices);
                if (accountEdit)
                {
                    Assert.Same(selected, view.SelectedAccount); Assert.NotNull(view.SelectedSourceAccount);
                    Assert.DoesNotContain(view.SourceAccountChoices, choice => choice.Id == selected!.Id);
                    Assert.All(view.SourceAccountChoices, choice => Assert.NotEqual(selected!.Id, choice.Id));
                    Assert.Contains(view.SourceAccountChoices, choice => choice.Id == view.AccountChoices.First().Id);
                    Assert.NotEqual(selected!.Id, view.SelectedSourceAccount!.Id);
                }
                else { Assert.Same(frequency, view.SelectedScheduleFrequency); Assert.Equal("12", view.EveryNMonthsText); }
                Assert.Equal(0, ((SetupServiceProxy)(object)setup).MutationCalls + proxy.UpdateCalls + proxy.ArchiveCalls + proxy.DeleteCalls);
            }
            catch (Exception error) { first = error; }
            finally { view.PropertyChanged -= changed; await OriginalUiTaskSettlement.JoinAsync(first, retained); }
        });
    }

    [Theory]
    [InlineData(FeatureIds.Income, "archive", "ArchiveIncomeSourceAsync", false)]
    [InlineData(FeatureIds.Subscriptions, "archive", "ArchiveSubscriptionAsync", false)]
    [InlineData(FeatureIds.Emis, "archive", "ArchiveLoanEmiAsync", false)]
    [InlineData(FeatureIds.RecurringExpenses, "archive", "ArchiveRecurringExpenseAsync", false)]
    [InlineData(FeatureIds.RecurringInvestments, "archive", "ArchiveRecurringInvestmentAsync", false)]
    [InlineData(FeatureIds.RecurringSavings, "archive", "ArchiveRecurringSavingAsync", false)]
    [InlineData(FeatureIds.Subscriptions, "toggle", "SetSubscriptionActiveAsync", false)]
    [InlineData(FeatureIds.Emis, "toggle", "SetLoanEmiActiveAsync", false)]
    [InlineData(FeatureIds.RecurringExpenses, "toggle", "SetRecurringExpenseActiveAsync", false)]
    [InlineData(FeatureIds.RecurringInvestments, "toggle", "SetRecurringInvestmentActiveAsync", false)]
    [InlineData(FeatureIds.RecurringSavings, "toggle", "SetRecurringSavingActiveAsync", false)]
    [InlineData(FeatureIds.RecurringInvestments, "contribution", "RecordInvestmentAsync", true)]
    [InlineData(FeatureIds.RecurringSavings, "contribution", "RecordSavingAsync", true)]
    [InlineData(FeatureIds.Subscriptions, "renewal", "RecordAsync", true)]
    [InlineData(FeatureIds.Emis, "payment", "RecordScheduledPaymentAsync", true)]
    [InlineData(FeatureIds.Emis, "prepayment", "RecordPrepaymentAsync", true)]
    [InlineData(FeatureIds.Emis, "rate", "ChangeRateAsync", true)]
    [InlineData(FeatureIds.Emis, "close", "CloseExternallyAsync", true)]
    [InlineData(FeatureIds.Emis, "reopen", "ReopenExternalClosureAsync", true)]
    [InlineData(FeatureIds.RecurringExpenses, "skip", "SkipNextOccurrenceAsync", false)]
    [InlineData(FeatureIds.RecurringExpenses, "undo-skip", "UndoLatestSkippedOccurrenceAsync", false)]
    [InlineData(FeatureIds.Subscriptions, "cancel", "CancelSubscriptionAsync", false)]
    [InlineData(FeatureIds.Subscriptions, "undo-cancel", "UndoSubscriptionCancellationAsync", false)]
    [InlineData(FeatureIds.Income, "delete", "DeleteIncomeSourceAsync", false)]
    [InlineData(FeatureIds.Subscriptions, "delete", "DeleteSubscriptionAsync", false)]
    [InlineData(FeatureIds.Emis, "delete", "DeleteLoanEmiAsync", false)]
    [InlineData(FeatureIds.RecurringExpenses, "delete", "DeleteRecurringExpenseAsync", false)]
    [InlineData(FeatureIds.RecurringInvestments, "delete", "DeleteRecurringInvestmentAsync", false)]
    [InlineData(FeatureIds.RecurringSavings, "delete", "DeleteRecurringSavingAsync", false)]
    public async Task FinanceOwned37_AllTwentyNineRowBranchesKeepActualTaskValueAndOriginalOperands(string feature, string action, string expectedMethod, bool returnsGuid)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var baseSetup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(); ((SetupServiceProxy)(object)baseSetup).HasProfile = true;
            var basePlan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(); var planProxy = (PlanServiceProxy)(object)basePlan;
            planProxy.LifecycleFeatureId = feature; planProxy.SubscriptionNextOccurrenceDate = DateOnly.FromDateTime(DateTime.Today);
            planProxy.LoanNextDueDate = DateOnly.FromDateTime(DateTime.Today);
            if (action == "reopen") planProxy.LoanClosureKind = LoanClosureKind.SettledExternally;
            var seedTasks = new List<Task?>();
            if (action == "undo-skip") { var seed = basePlan.SkipNextOccurrenceAsync(RecurringPlanKind.RecurringExpense, Guid.Empty); seedTasks.Add(seed); await seed; }
            if (action == "undo-cancel") { var seed = basePlan.CancelSubscriptionAsync(Guid.Empty, new SubscriptionCancellationDto(DateOnly.FromDateTime(DateTime.Today))); seedTasks.Add(seed); await seed; }
            var baseContributions = DispatchProxy.Create<IRecurringContributionService, ContributionServiceProxy>();
            var baseRenewals = DispatchProxy.Create<ISubscriptionRenewalService, SubscriptionRenewalServiceProxy>();
            var baseLoans = DispatchProxy.Create<ILoanEmiServicingService, LoanEmiServicingServiceProxy>();
            var child = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var typedChild = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var returnedId = Guid.NewGuid(); var calls = new List<(string Method, object?[] Arguments)>(); var serviceTasks = new List<Task?>();
            object? Invoke(object receiver, MethodInfo method, object?[]? args)
            {
                if (!method.Name.StartsWith("Get", StringComparison.Ordinal))
                {
                    calls.Add((method.Name, args?.ToArray() ?? [])); entered.TrySetResult();
                    var actual = method.ReturnType == typeof(Task<Guid>) ? (Task)typedChild.Task : child.Task;
                    serviceTasks.Add(actual); return actual;
                }
                var query = ForwardFinance53(receiver, method, args); if (query is Task task) serviceTasks.Add(task); return query;
            }
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => Invoke(baseSetup, method, args));
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) => Invoke(basePlan, method, args));
            var contributions = RecordingServiceProxy.Create<IRecurringContributionService>((method, args) => Invoke(baseContributions, method, args));
            var renewals = RecordingServiceProxy.Create<ISubscriptionRenewalService>((method, args) => Invoke(baseRenewals, method, args));
            var loans = RecordingServiceProxy.Create<ILoanEmiServicingService>((method, args) => Invoke(baseLoans, method, args));
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(feature, setup, plan, null!, capturedWork,
                contributionService: contributions, subscriptionRenewalService: renewals, loanEmiServicingService: loans,
                formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null; var returnAttempted = false;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                var row = Assert.Single(view.Rows); var rowId = Assert.IsType<Guid>(row.Id);
                row.LoanPrepaymentAmountText = "12500"; row.LoanPrepaymentNoteText = "submitted bonus";
                row.SelectedLoanPrepaymentStrategy = row.LoanPrepaymentStrategies[1]; row.LoanNewAnnualRateText = "6.75";
                row.SelectedLoanRateChangeStrategy = row.LoanRateChangeStrategies[1]; row.LoanRateReasonText = "submitted rate reason";
                row.LoanClosureReasonText = "submitted closure reason";
                var originalDate = new DateTimeOffset(2026, 7, 19, 3, 4, 5, TimeSpan.FromHours(5.5)); row.LoanActionDate = originalDate;
                switch (action)
                {
                    case "archive": command = row.ArchiveCommand!.ExecuteAsync(row); break;
                    case "toggle": command = row.ToggleActiveCommand!.ExecuteAsync(row); break;
                    case "contribution": Assert.True(row.CanRecordContribution); command = row.RecordContributionCommand!.ExecuteAsync(row); break;
                    case "renewal": row.RequestSubscriptionRenewalCommand.Execute(null); Assert.True(row.IsSubscriptionRenewalConfirmationVisible); command = row.ConfirmSubscriptionRenewalCommand.ExecuteAsync(null); break;
                    case "payment": row.RequestLoanPaymentCommand.Execute(null); Assert.True(row.IsLoanPaymentConfirmationVisible); command = row.ConfirmLoanPaymentCommand.ExecuteAsync(null); break;
                    case "prepayment": row.RequestLoanPrepaymentCommand.Execute(null); Assert.True(row.IsLoanPrepaymentEditorVisible); row.LoanPrepaymentAmountText = "12500"; row.LoanPrepaymentNoteText = "submitted bonus"; row.SelectedLoanPrepaymentStrategy = row.LoanPrepaymentStrategies[1]; row.LoanActionDate = originalDate; command = row.ConfirmLoanPrepaymentCommand.ExecuteAsync(null); break;
                    case "rate": row.RequestLoanRateChangeCommand.Execute(null); Assert.True(row.IsLoanRateEditorVisible); row.LoanNewAnnualRateText = "6.75"; row.LoanRateReasonText = "submitted rate reason"; row.SelectedLoanRateChangeStrategy = row.LoanRateChangeStrategies[1]; row.LoanActionDate = originalDate; command = row.ConfirmLoanRateChangeCommand.ExecuteAsync(null); break;
                    case "close": row.RequestLoanExternalClosureCommand.Execute(null); Assert.True(row.IsLoanClosureConfirmationVisible); row.LoanClosureReasonText = "submitted closure reason"; row.LoanActionDate = originalDate; command = row.ConfirmLoanExternalClosureCommand.ExecuteAsync(null); break;
                    case "reopen": row.RequestLoanReopenCommand.Execute(null); Assert.True(row.IsLoanReopenConfirmationVisible); command = row.ConfirmLoanReopenCommand.ExecuteAsync(null); break;
                    case "skip": Assert.True(row.CanSkipOccurrence); command = row.SkipOccurrenceCommand!.ExecuteAsync(row); break;
                    case "undo-skip": Assert.True(row.CanUndoSkip); command = row.UndoSkipCommand!.ExecuteAsync(row); break;
                    case "cancel": row.RequestSubscriptionCancellationCommand.Execute(null); Assert.True(row.IsSubscriptionCancellationConfirmationVisible); command = row.ConfirmSubscriptionCancellationCommand.ExecuteAsync(null); break;
                    case "undo-cancel": Assert.True(row.CanUndoSubscriptionCancellation); command = row.UndoSubscriptionCancellationCommand!.ExecuteAsync(row); break;
                    case "delete": row.RequestDeleteCommand.Execute(null); Assert.True(row.IsDeleteConfirmationVisible); command = row.ConfirmDeleteCommand.ExecuteAsync(null); break;
                    default: throw new ArgumentOutOfRangeException(nameof(action));
                }
                retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                var call = Assert.Single(calls); Assert.Equal(expectedMethod, call.Method); Assert.Contains(rowId, call.Arguments.OfType<Guid>());
                Assert.Same(returnsGuid ? (Task)typedChild.Task : child.Task, custody.ActionDomainTask);
                Assert.False(custody.ActionFullTask!.IsCompleted); Assert.False(custody.ActionCallerTask!.IsCompleted);
                Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn); // Row action does not latch form intent.
                if (action == "toggle") Assert.Contains(!row.IsActive, call.Arguments.OfType<bool>());
                if (action is "contribution" or "renewal" or "payment")
                {
                    var expectedDate = action == "contribution" ? row.ContributionOccurrenceDate : action == "renewal" ? row.SubscriptionRenewalOccurrenceDate : row.LoanPaymentOccurrenceDate;
                    Assert.Equal(expectedDate, Assert.Single(call.Arguments.OfType<DateOnly>()));
                }
                if (action == "prepayment")
                { var input = Assert.Single(call.Arguments.OfType<LoanPrepaymentDto>()); Assert.Equal(12500m, input.Amount); Assert.Equal("submitted bonus", input.Note); Assert.Equal(LoanPrepaymentStrategy.ReduceEmi, input.Strategy); }
                if (action == "rate")
                { var input = Assert.Single(call.Arguments.OfType<LoanRateChangeDto>()); Assert.Equal(6.75m, input.NewAnnualInterestRate); Assert.Equal("submitted rate reason", input.Reason); Assert.Equal(LoanRateChangeStrategy.KeepTenure, input.Strategy); }
                if (action == "close") Assert.Equal("submitted closure reason", Assert.Single(call.Arguments.OfType<LoanExternalClosureDto>()).Reason);
                var submittedRow = Assert.Single(custody.ActionRaw!.Rows.Where(value => value.Id == rowId));
                Assert.True(submittedRow.LoanActionDate.EqualsExact(originalDate));
                child.TrySetResult(); typedChild.TrySetResult(returnedId); await command;
                if (returnsGuid) Assert.Equal(returnedId, Assert.IsType<Guid>(custody.ActionDomainReturnedValue)); else Assert.Null(custody.ActionDomainReturnedValue);
                Assert.Null(custody.ActionDomainFailure); Assert.Single(calls); Assert.Null(custody.ActionRetirementReceipt);
                Assert.Null(Assert.Single(custody.ActionAdditionalReturns.Where(value => value.Index == 4)).Actual); // Row core never borrows Add setup.
                Assert.NotNull(Assert.Single(custody.ActionAdditionalReturns.Where(value => value.Index == 5)).Actual);
                returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader)); Assert.NotNull(custody.ActionRetirementReceipt);
            }
            catch (Exception error) { first = error; }
            finally
            {
                child.TrySetResult(); typedChild.TrySetResult(returnedId); retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                retained.AddRange([command, child.Task, typedChild.Task]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(seedTasks).Concat(serviceTasks).Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("amount")]
    [InlineData("account")]
    [InlineData("read-only")]
    public async Task FinanceOwned37_NormalPreflightDecisionDoesNotExhaustCapacityOrDisableCorrection(string reason)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var feature = reason == "read-only" ? FeatureIds.AccountFunding : FeatureIds.Income;
            var basePlan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
            ((PlanServiceProxy)(object)basePlan).AddFeatureId = feature;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
            ((AccountServiceProxy)(object)accounts).HasActiveAccount = reason != "account";
            var queryTasks = new List<Task?>(); var domainCalls = 0;
            TaskCompletionSource<PhaseOneSetupStatusDto>? setupReturn = null; TaskCompletionSource? setupEntered = null;
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
            {
                if (method.Name == nameof(IPhaseOneSetupService.GetStatusAsync))
                { setupEntered!.TrySetResult(); queryTasks.Add(setupReturn!.Task); return setupReturn.Task; }
                domainCalls++; throw new ApplicationException("A normal preflight decision cannot enter " + method.Name);
            });
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) =>
            {
                object? actual = method.Name == nameof(IPhaseOnePlanService.GetAccountFundingAsync)
                    ? Task.FromResult<IReadOnlyList<AccountFundingRowDto>>([]) : ForwardFinance53(basePlan, method, args);
                if (actual is Task task) queryTasks.Add(task); return actual;
            });
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(feature, setup, plan, null!, capturedWork, accountService: accounts,
                formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            var initial = view.OnNavigatedToAsync(); await initial; queryTasks.Add(initial);
            for (var cycle = 0; cycle < 5; cycle++)
            {
                view.NameText = "unchanged correctable form"; view.AmountText = reason == "amount" ? "invalid amount" : "500";
                setupReturn = new(TaskCreationOptions.RunContinuationsAsynchronously); setupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var status = new PhaseOneSetupStatusDto(reason != "profile", true, 0, 0, 0, 0, 0, 0, SetupState.Completed);
                var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null;
                FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
                var retained = new List<Task?>(); var eligibility = new List<bool>(); Task? command = null; Exception? first = null;
                var returnAttempted = false;
                EventHandler changed = (_, _) => eligibility.Add(view.AddCommand.CanExecute(null));
                view.AddCommand.CanExecuteChanged += changed;
                try
                {
                    command = view.AddCommand.ExecuteAsync(null); retained.Add(command); await setupEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                    var setupOperand = Assert.Single(custody.ActionAdditionalReturns.Where(value => value.Index == 4));
                    Assert.Same(setupReturn.Task, setupOperand.Actual); Assert.False(custody.ActionFullTask!.IsCompleted);
                    setupReturn.TrySetResult(status); await command;
                    var coreOperand = Assert.Single(custody.ActionAdditionalReturns.Where(value => value.Index == 3));
                    var core = Assert.IsAssignableFrom<Task<OriginalUiActionDecision>>(coreOperand.Actual); retained.Add(core);
                    var decision = await core; Assert.Equal(OriginalUiActionDecisionKind.NormalBeforeDomain, decision.Kind);
                    Assert.Same(decision, coreOperand.Value); Assert.Same(decision, custody.ActionUiReturnedValue); Assert.Same(status, setupOperand.Value);
                    Assert.Null(custody.ActionDomainTask); Assert.Null(custody.ActionDefaultTask);
                    Assert.Null(Assert.Single(custody.ActionAdditionalReturns.Where(value => value.Index == 5)).Actual);
                    Assert.False(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn); Assert.Equal(0, domainCalls);
                    var expectedStatus = reason switch { "profile" => "local profile", "amount" => "amount", "account" => "active account", _ => "read-only" };
                    Assert.Contains(expectedStatus, view.Status, StringComparison.OrdinalIgnoreCase);
                    Assert.True(view.AddCommand.CanExecute(null)); Assert.NotEmpty(eligibility); Assert.True(eligibility[^1]);
                    Assert.Equal("unchanged correctable form", view.NameText); Assert.Equal(reason == "amount" ? "invalid amount" : "500", view.AmountText);
                    Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                    returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                    Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames); Assert.Equal(1, scope.AcknowledgedHistoryCount);
                }
                catch (Exception error) { first = error; }
                finally
                {
                    view.AddCommand.CanExecuteChanged -= changed; setupReturn.TrySetResult(status);
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, setupReturn.Task]);
                    try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(queryTasks).Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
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
    [InlineData(FeatureIds.Income, false, "AddIncomeSourceAsync")]
    [InlineData(FeatureIds.Income, true, "UpdateIncomeSourceAsync")]
    [InlineData(FeatureIds.Subscriptions, false, "AddSubscriptionAsync")]
    [InlineData(FeatureIds.Subscriptions, true, "UpdateSubscriptionAsync")]
    [InlineData(FeatureIds.Emis, false, "AddLoanEmiAsync")]
    [InlineData(FeatureIds.Emis, true, "UpdateLoanEmiAsync")]
    [InlineData(FeatureIds.RecurringExpenses, false, "AddRecurringExpenseAsync")]
    [InlineData(FeatureIds.RecurringExpenses, true, "UpdateRecurringExpenseAsync")]
    [InlineData(FeatureIds.RecurringInvestments, false, "AddRecurringInvestmentAsync")]
    [InlineData(FeatureIds.RecurringInvestments, true, "UpdateRecurringInvestmentAsync")]
    [InlineData(FeatureIds.RecurringSavings, false, "AddRecurringSavingAsync")]
    [InlineData(FeatureIds.RecurringSavings, true, "UpdateRecurringSavingAsync")]
    public async Task FinanceOwned37_TwelveFormBranchesRetainActualChildAndSubmittedInput(string feature, bool editing, string expectedMethod)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var baseSetup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
            ((SetupServiceProxy)(object)baseSetup).HasProfile = true;
            var basePlan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
            var planProxy = (PlanServiceProxy)(object)basePlan; planProxy.LifecycleFeatureId = feature;
            if (!editing) planProxy.AddFeatureId = feature;
            var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
            var domain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var serviceTasks = new List<Task?>(); var calls = new List<(string Method, object?[] Arguments)>();
            object? Invoke(object receiver, MethodInfo method, object?[]? args)
            {
                if (method.Name.StartsWith("Add", StringComparison.Ordinal) || method.Name.StartsWith("Update", StringComparison.Ordinal))
                {
                    calls.Add((method.Name, args?.ToArray() ?? [])); entered.TrySetResult(); serviceTasks.Add(domain.Task); return domain.Task;
                }
                var actual = ForwardFinance53(receiver, method, args); if (actual is Task task) serviceTasks.Add(task); return actual;
            }
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => Invoke(baseSetup, method, args));
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) => Invoke(basePlan, method, args));
            var capturedWork = new NextThreeWorkCapture(_work); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
            var view = new FinanceFeatureViewModel(feature, setup, plan, null!, capturedWork, accountService: accounts,
                formRecoveryStores: stores, recoveryLockState: state, recoveryRetentionScope: scope);
            var reader = new object(); FinanceFeatureViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (editing) Assert.Single(view.Rows).EditCommand!.Execute(Assert.Single(view.Rows));
                if (editing && feature == FeatureIds.Income) { view.GrossAmountText = string.Empty; view.TaxWithheldAmountText = string.Empty; }
                view.NameText = "original submitted item"; view.AmountText = "500"; view.OutstandingAmountText = "5000";
                var originalRaw = view.CaptureRawRecoveryInput();
                command = view.AddCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                var call = Assert.Single(calls); Assert.Equal(expectedMethod, call.Method);
                var input = Assert.Single(call.Arguments.Where(value => value is IncomeSourceSetupDto or SubscriptionSetupDto or
                    LoanEmiSetupDto or RecurringExpenseSetupDto or RecurringInvestmentSetupDto or RecurringSavingSetupDto));
                Assert.Equal("original submitted item", input!.GetType().GetProperty("Name")!.GetValue(input));
                Assert.Equal(originalRaw.Main, custody.ActionRaw!.Main); Assert.True(originalRaw.Rows.SequenceEqual(custody.ActionRaw.Rows));
                Assert.Same(domain.Task, custody.ActionDomainTask); Assert.False(domain.Task.IsCompleted);
                Assert.False(custody.ActionFullTask!.IsCompleted); Assert.False(custody.ActionBodyTask!.IsCompleted);
                Assert.False(custody.ActionPostludeTask!.IsCompleted); Assert.False(custody.ActionCallerTask!.IsCompleted);
                Assert.True(view.HasEnteredSubmission); Assert.False(view.HasKnownSubmissionReturn); Assert.False(view.AddCommand.CanExecute(null));
                view.NameText = "same intent later text"; view.AmountText = "9000";
                var repeat = view.AddCommand.ExecuteAsync(null); retained.Add(repeat); await repeat; Assert.Single(calls);
                Assert.Equal("original submitted item", input.GetType().GetProperty("Name")!.GetValue(input));
                domain.TrySetResult(); await command;
                Assert.True(domain.Task.IsCompletedSuccessfully); Assert.Null(custody.ActionDomainReturnedValue);
                Assert.Null(custody.ActionDomainFailure); Assert.Null(custody.ActionRetirementReceipt);
                Assert.Single(calls); // The issued original reader still owns the completed original graph.
            }
            catch (Exception error) { first = error; }
            finally
            {
                domain.TrySetResult(); retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, domain.Task]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(serviceTasks).Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    private static object? ForwardFinance53(object receiver, MethodInfo method, object?[]? args)
    {
        try { return method.Invoke(receiver, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw new InvalidOperationException("Unreachable original receiver failure.");
        }
    }

    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    [Theory]
    [InlineData(FeatureIds.Income)]
    [InlineData(FeatureIds.Emis)]
    [InlineData(FeatureIds.Subscriptions)]
    [InlineData(FeatureIds.RecurringExpenses)]
    [InlineData(FeatureIds.RecurringInvestments)]
    [InlineData(FeatureIds.RecurringSavings)]
    [InlineData(FeatureIds.AccountFunding)]
    public void FactoryDefaultAndExistingIntakePreservesSevenContexts(string feature)
    {
        var withoutStore = FinanceIntakeView(feature);
        var first = withoutStore.CaptureRawRecoverySnapshot();
        var second = withoutStore.CaptureRawRecoverySnapshot();
        Assert.Same(first.OriginalSession, second.OriginalSession);
        Assert.Equal(2, second.InputVersion); Assert.Equal(0, second.SubmissionVersion);

        var factory = new FinanceIntakeFactory();
        var view = FinanceIntakeView(feature, factory);
        var before = view.CaptureRawRecoveryInput();
        var received = view.CaptureRawRecoverySnapshot();
        var after = view.CaptureRawRecoveryInput();
        Assert.NotSame(before, after); Assert.NotSame(before.Rows, after.Rows);
        Assert.Equal(before.Main, after.Main); Assert.True(before.Rows.SequenceEqual(after.Rows));
        Assert.Equal(before.Main, received.ImmutablePayload.ImmutableRawInput.Main);
        Assert.True(before.Rows.SequenceEqual(received.ImmutablePayload.ImmutableRawInput.Rows));
        var stores = Assert.Single(factory.Receivers);
        Assert.Equal(new FormRecoverySlot(FormRecoveryKind.Finance, feature), Assert.Single(stores.Slots));
        Assert.Equal(feature, stores.Codec<FinanceFormRawInput>(FormRecoveryKind.Finance, feature).Context);
        view.NameText = "  explicit existing edit  ";
        var edited = view.CaptureRawRecoverySnapshot();
        Assert.Same(received.OriginalSession, edited.OriginalSession);
        Assert.Equal(2, edited.InputVersion); Assert.Equal(0, edited.SubmissionVersion);
        Assert.Equal(view.NameText, edited.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Single(factory.Receivers); Assert.Null(view.LastOriginalMutationAction);
        Assert.Null(view.LastOriginalActionCustody); Assert.False(view.HasDraftRecoveryAdapter);
        Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves);
    }

    [Theory]
    [InlineData(false, "leave")]
    [InlineData(false, "reenter")]
    [InlineData(false, "nested")]
    [InlineData(true, "leave")]
    [InlineData(true, "reenter")]
    [InlineData(true, "nested")]
    public async Task StaleFactorySynchronousIntakeRefusesWithoutReplacingNewPublication(bool draft, string change)
    {
        var factory = new FinanceIntakeFactory();
        var view = FinanceIntakeView(FeatureIds.Emis, factory);
        var owners = new List<Task?>();
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<FinanceFormRawInput>? nested = null;
        factory.OnCreate = call => { if (call == 1) nested = ReenterFinanceIntake(view, change, owners); };
        var panel = draft ? view.DraftRecovery : null;
        Task? command = null; Exception? assertion = null;
        var errors = new List<Exception>();
        try
        {
            if (draft)
            {
                command = panel!.ReadCommand.ExecuteAsync(null);
                await command;
                Assert.IsType<InvalidOperationException>(panel.FirstFailure);
                Assert.Null(panel.LastOriginalReservation); Assert.Null(panel.LastOriginalTask);
            }
            else Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            if (change == "leave") Assert.Null(view.CurrentRawRecovery);
            else
            {
                Assert.NotNull(nested); Assert.Same(nested, view.CurrentRawRecovery);
                Assert.Empty(view.CurrentRawRecovery!.ImmutablePayload.Submissions);
                Assert.Equal(1, nested!.InputVersion); Assert.Equal(0, nested.SubmissionVersion);
            }
            Assert.Equal(change == "leave" ? 1 : 2, factory.Receivers.Count);
            Assert.All(factory.Receivers, stores => { Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves); });
            Assert.Null(view.LastOriginalMutationAction); Assert.Null(view.LastOriginalActionCustody);
        }
        catch (Exception error) { assertion = error; }
        finally { await JoinAppWorkEnvelopeTasksAsync(assertion, owners.Append(command), errors); }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("id")]
    [InlineData("active")]
    [InlineData("flag")]
    [InlineData("date")]
    [InlineData("text")]
    [InlineData("order")]
    [InlineData("remove")]
    [InlineData("main-offset")]
    [InlineData("row-offset")]
    public void CompleteVisibleBaselineRejectsMainAndOrderedRowDrift(string change)
    {
        var factory = new FinanceIntakeFactory();
        var view = FinanceIntakeView(FeatureIds.Emis, factory);
        var before = view.CaptureRawRecoveryInput();
        factory.OnCreate = call =>
        {
            if (call != 1) return;
            switch (change)
            {
                case "main": view.NameText = "  later main  "; break;
                case "id": view.Rows[0] = FinanceIntakeRow(view, Guid.NewGuid()); break;
                case "active": view.Rows[0] = FinanceIntakeRow(view, view.Rows[0].Id!.Value, false); break;
                case "flag": view.Rows[0].IsDeleteConfirmationVisible = true; break;
                case "date": view.Rows[0].LoanActionDate = view.Rows[0].LoanActionDate.AddDays(1); break;
                case "text": view.Rows[0].LoanPrepaymentNoteText = "  later row  "; break;
                case "order": view.Rows.Move(0, 1); break;
                case "remove": view.Rows.RemoveAt(0); break;
                case "main-offset":
                    var mainDate = view.StartDate;
                    var mainOffset = mainDate.Offset == TimeSpan.FromHours(-14) ? TimeSpan.FromHours(14) : TimeSpan.FromHours(-14);
                    view.StartDate = mainDate.AddDays(1); // A same-instant first set can be ignored by the generated setter.
                    view.StartDate = mainDate.ToOffset(mainOffset);
                    break;
                case "row-offset":
                    var rowDate = view.Rows[0].LoanActionDate;
                    var rowOffset = rowDate.Offset == TimeSpan.FromHours(-14) ? TimeSpan.FromHours(14) : TimeSpan.FromHours(-14);
                    view.Rows[0].LoanActionDate = rowDate.AddDays(1);
                    view.Rows[0].LoanActionDate = rowDate.ToOffset(rowOffset);
                    break;
                default: throw new NotSupportedException(change);
            }
        };
        Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
        var currentVisible = view.CaptureRawRecoveryInput();
        if (change == "main") Assert.NotEqual(before.Main, currentVisible.Main);
        else if (change == "main-offset")
        {
            Assert.Equal(before.Main, currentVisible.Main); Assert.True(before.Rows.SequenceEqual(currentVisible.Rows));
            Assert.Equal(before.Main.StartDate.UtcTicks, currentVisible.Main.StartDate.UtcTicks);
            Assert.NotEqual(before.Main.StartDate.Offset, currentVisible.Main.StartDate.Offset);
            Assert.NotEqual(before.Main.StartDate.DateTime.Date, currentVisible.Main.StartDate.DateTime.Date);
            Assert.False(before.Main.StartDate.EqualsExact(currentVisible.Main.StartDate));
        }
        else if (change == "row-offset")
        {
            Assert.Equal(before.Main, currentVisible.Main); Assert.True(before.Rows.SequenceEqual(currentVisible.Rows));
            var oldDate = before.Rows[0].LoanActionDate; var newDate = currentVisible.Rows[0].LoanActionDate;
            Assert.Equal(oldDate.UtcTicks, newDate.UtcTicks); Assert.NotEqual(oldDate.Offset, newDate.Offset);
            Assert.NotEqual(oldDate.DateTime.Date, newDate.DateTime.Date); Assert.False(oldDate.EqualsExact(newDate));
        }
        else { Assert.Equal(before.Main, currentVisible.Main); Assert.False(before.Rows.SequenceEqual(currentVisible.Rows)); }
        Assert.Equal("  original raw  ", before.Main.NameText);
        Assert.Equal(2, before.Rows.Count); Assert.Equal("  original row  ", before.Rows[0].LoanPrepaymentNoteText);
        Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutationAction);
        Assert.Null(view.LastOriginalActionCustody); Assert.False(view.HasDraftRecoveryAdapter);
        var stores = Assert.Single(factory.Receivers); Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves);
    }

    [Theory]
    [InlineData("reenter")]
    [InlineData("nested")]
    [InlineData("main")]
    [InlineData("rows")]
    [InlineData("busy")]
    [InlineData("closing")]
    public async Task StaleMutationAdmissionStopsBeforeCustodyAndReleasesOwnedGate(string change)
    {
        var factory = new FinanceIntakeFactory();
        var setupCalls = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PhaseOneSetupStatusDto>? supplier = null;
        async Task<PhaseOneSetupStatusDto> Setup()
        {
            setupCalls++; entered.TrySetResult(); await release.Task;
            return new(false, false, 0, 0, 0, 0, 0, 0, SetupState.NotStarted);
        }
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => supplier = Setup(),
            _ => throw new NotSupportedException(method.Name),
        });
        var view = FinanceIntakeView(FeatureIds.Emis, factory, setup);
        var owners = new List<Task?>();
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<FinanceFormRawInput>? nested = null;
        factory.OnCreate = call =>
        {
            if (call != 1) return;
            if (change == "closing") owners.Add(_work.CloseAdmission());
            else if (change == "busy") view.IsBusy = true;
            else if (change == "main") view.NameText = "later main";
            else if (change == "rows") view.Rows.Move(0, 1);
            else nested = ReenterFinanceIntake(view, change, owners);
        };
        Task? command = null, original = null, retry = null, retryFull = null, retryBody = null;
        OriginalActionFullTaskObserver? observation = null, retryObservation = null;
        Exception? assertion = null; var errors = new List<Exception>();
        try
        {
            command = view.AddCommand.ExecuteAsync(null);
            observation = view.LastOriginalFullTaskObservation;
            original = observation?.ActualOriginalTask;
            await command;
            Assert.NotNull(original); Assert.NotNull(observation);
            Assert.Equal(0, setupCalls); Assert.Null(view.LastOriginalMutationAction);
            Assert.Null(view.LastOriginalMutationTask); Assert.Null(view.LastOriginalUiBodyTask);
            Assert.Null(view.LastOriginalActionCustody); Assert.False(view.HasDraftRecoveryAdapter);
            if (nested is not null) Assert.Same(nested, view.CurrentRawRecovery);
            await OriginalTaskObservationAssertions.JoinAndAssertAsync(original!, observation!);
            foreach (var owner in owners) if (owner is not null && change != "closing") await owner;
            if (change != "closing")
            {
                if (change == "busy") view.IsBusy = false;
                factory.OnCreate = null;
                retry = view.AddCommand.ExecuteAsync(null);
                retryObservation = view.LastOriginalFullTaskObservation;
                retryFull = retryObservation?.ActualOriginalTask; retryBody = view.LastOriginalUiBodyTask;
                Assert.Same(entered.Task, await Task.WhenAny(entered.Task, retry));
                Assert.Equal(1, setupCalls); Assert.NotNull(retryFull); Assert.NotNull(retryBody);
                Assert.False(retryFull!.IsCompleted);
                OriginalActionCustodyAssertions.Rooted(view.LastOriginalActionCustody, view.LastOriginalMutationAction!,
                    retryFull, retryBody!, retryObservation!);
            }
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            observation ??= view.LastOriginalFullTaskObservation;
            release.TrySetResult();
            await JoinAppWorkEnvelopeTasksAsync(assertion, owners.Concat(new Task?[] { supplier, retryBody, retryFull,
                retryObservation?.ActualOriginalTask, retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask,
                retry, original, observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask, command }), errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("draft")]
    [InlineData("mutation")]
    public async Task OriginalFactoryFailureAndGateRecoveryPreserveFIRST(string route)
    {
        var failure = new InvalidOperationException("synthetic actual factory failure");
        var factory = new FinanceIntakeFactory { OnCreate = _ => throw failure };
        var view = FinanceIntakeView(FeatureIds.Emis, factory);
        Task? command = null, retry = null, original = null, retryFull = null, retryBody = null;
        OriginalActionFullTaskObserver? observation = null, retryObservation = null;
        FormRecoveryActions<FinanceFormRawInput>? panel = null;
        Exception? assertion = null; var errors = new List<Exception>(); var expected = new HashSet<Task>();
        try
        {
            if (route == "snapshot") Assert.Same(failure, Record.Exception(() => view.CaptureRawRecoverySnapshot()));
            else if (route == "draft")
            {
                panel = view.DraftRecovery; command = panel.ReadCommand.ExecuteAsync(null); await command;
                Assert.Same(failure, panel.FirstFailure); Assert.Null(panel.LastOriginalReservation); Assert.Null(panel.LastOriginalTask);
            }
            else
            {
                command = view.AddCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
                original = observation?.ActualOriginalTask;
                Assert.Same(failure, await Record.ExceptionAsync(() => command)); expected.Add(command);
                Assert.NotNull(original); expected.Add(original!);
                Assert.Same(failure, await Record.ExceptionAsync(() => original!));
                await observation!.ActualObserverTask!; Assert.Same(failure, observation.OriginalFailure);
            }
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalMutationAction);
            Assert.Null(view.LastOriginalActionCustody); Assert.False(view.IsBusy);
            Assert.All(factory.Receivers, stores => { Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves); });
            factory.OnCreate = null;
            if (route == "mutation")
            {
                retry = view.AddCommand.ExecuteAsync(null); retryObservation = view.LastOriginalFullTaskObservation;
                retryFull = retryObservation?.ActualOriginalTask; retryBody = view.LastOriginalUiBodyTask; await retry;
                Assert.NotNull(retryFull); Assert.Contains("profile", view.Status, StringComparison.OrdinalIgnoreCase);
                OriginalActionCustodyAssertions.Rooted(view.LastOriginalActionCustody, view.LastOriginalMutationAction!,
                    retryFull!, retryBody!, retryObservation!);
            }
            else Assert.NotNull(view.CaptureRawRecoverySnapshot());
            Assert.Equal(2, factory.Receivers.Count);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinAppWorkEnvelopeTasksAsync(assertion, new Task?[] { retryBody, retryFull,
                retryObservation?.ActualOriginalTask, retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask,
                retry, original, observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask, command }, errors, expected);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Fact]
    public async Task AcceptedFactoryMutationRetainsOriginalRawTaskGraphAndReloadTail()
    {
        var factory = new FinanceIntakeFactory();
        var setupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var setupRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var domainEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var domain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reloadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reloadRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PhaseOneSetupStatusDto>? setupTask = null; Task<PlanSummaryDto>? reloadTask = null;
        LoanEmiSetupDto? saved = null;
        async Task<PhaseOneSetupStatusDto> Setup()
        {
            setupEntered.TrySetResult(); await setupRelease.Task;
            return new(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed);
        }
        async Task<PlanSummaryDto> Reload()
        {
            reloadEntered.TrySetResult(); await reloadRelease.Task;
            return new(0m, 0m, 0m, 0, 0, 0, [], IsCurrencyComplete: true);
        }
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => setupTask = Setup(),
            nameof(IPhaseOneSetupService.AddLoanEmiAsync) => Save((LoanEmiSetupDto)args![0]!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Save(LoanEmiSetupDto input) { saved = input; domainEntered.TrySetResult(); return domain.Task; }
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => reloadTask = Reload(),
            nameof(IPhaseOnePlanService.GetLoanEmisAsync) => Task.FromResult<IReadOnlyList<LoanEmiDto>>([]),
            _ => throw new NotSupportedException(method.Name),
        });
        var view = FinanceIntakeView(FeatureIds.Emis, factory, setup, plan);
        view.NameText = "Original"; view.AmountText = "2000"; view.OutstandingAmountText = "15000";
        view.RemainingMonthsText = "12"; view.DueDayText = "1";
        view.SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR);
        Task? command = null, full = null, body = null;
        OriginalActionFullTaskObserver? observation = null;
        FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
        Innvt.Framework.Core.Recovery.FormRecoverySession<FinanceFormRawInput>.OriginalAction? action = null;
        Exception? assertion = null; var errors = new List<Exception>();
        try
        {
            command = view.AddCommand.ExecuteAsync(null); observation = view.LastOriginalFullTaskObservation;
            full = view.LastOriginalMutationTask; body = view.LastOriginalUiBodyTask;
            action = view.LastOriginalMutationAction; custody = view.LastOriginalActionCustody;
            Assert.Same(setupEntered.Task, await Task.WhenAny(setupEntered.Task, command));
            Assert.NotNull(action); Assert.NotNull(full); Assert.NotNull(body);
            OriginalActionCustodyAssertions.Rooted(custody, action!, full!, body!, observation!);
            Assert.Equal(1, action!.Captured.InputVersion); Assert.Equal(0, action.Captured.SubmissionVersion);
            Assert.Equal(1, view.CurrentRawRecovery!.InputVersion); Assert.Equal(2, view.CurrentRawRecovery.SubmissionVersion);
            Assert.Single(factory.Receivers); Assert.False(full!.IsCompleted);
            view.NameText = "Later edit"; view.AmountText = "9000";
            var later = view.CaptureRawRecoverySnapshot();
            Assert.Same(action.Captured.OriginalSession, later.OriginalSession);
            Assert.Equal(2, later.InputVersion); Assert.Equal(2, later.SubmissionVersion);
            Assert.Equal("Original", action.Captured.ImmutablePayload.ImmutableRawInput.Main.NameText);
            setupRelease.TrySetResult();
            Assert.Same(domainEntered.Task, await Task.WhenAny(domainEntered.Task, command));
            Assert.NotNull(saved); Assert.Equal("Original", saved!.Name); Assert.Equal(2000m, saved.EmiAmount);
            Assert.Same(saved, view.LastOriginalParsedRequest); Assert.False(full.IsCompleted);
            domain.TrySetResult();
            Assert.Same(reloadEntered.Task, await Task.WhenAny(reloadEntered.Task, command));
            Assert.True(domain.Task.IsCompletedSuccessfully); Assert.False(full.IsCompleted); Assert.False(body!.IsCompleted);
            Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            observation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            setupRelease.TrySetResult(); domain.TrySetResult(); reloadRelease.TrySetResult();
            await JoinAppWorkEnvelopeTasksAsync(assertion, new Task?[] { setupTask, domain.Task, reloadTask, body, full,
                observation?.ActualOriginalTask, observation?.ActualObserverBodyTask, observation?.ActualObserverTask, command }, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
        Assert.True(action!.OriginalReturnObserved); Assert.Null(action.FirstFailure);
        Assert.True(custody!.HasOriginalCustody); Assert.Single(factory.Receivers);
    }

    private FinanceFeatureViewModel FinanceIntakeView(string feature, FinanceIntakeFactory? factory = null,
        IPhaseOneSetupService? setup = null, IPhaseOnePlanService? plan = null)
    {
        var state = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System); state.Configure(false);
        var view = new FinanceFeatureViewModel(feature,
            setup ?? DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>(),
            plan ?? DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>(), null!, _work,
            formRecoveryStores: factory, recoveryLockState: state)
        { NameText = "  original raw  ", AmountText = "invalid raw" };
        view.Rows.Add(FinanceIntakeRow(view, Guid.NewGuid()));
        view.Rows.Add(FinanceIntakeRow(view, Guid.NewGuid()));
        return view;
    }

    private static FeatureRowViewModel FinanceIntakeRow(FinanceFeatureViewModel view, Guid id, bool active = true)
        => new(id, "synthetic row", "metadata", "invalid raw", view.EditCommand, view.ToggleActiveCommand,
            view.ArchiveCommand, view.DeleteCommand, active)
        { LoanPrepaymentNoteText = "  original row  ", LoanActionDate = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero) };

    private static Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<FinanceFormRawInput>? ReenterFinanceIntake(
        FinanceFeatureViewModel view, string change, List<Task?> owners)
    {
        if (change is "leave" or "reenter")
        {
            owners.Add(view.OnNavigatedFromAsync());
            if (change == "leave") return null;
            owners.Add(view.OnNavigatedToAsync());
            view.NameText = "  current new visit  "; view.AmountText = "new invalid raw";
        }
        return view.CaptureRawRecoverySnapshot(); // Nested path deliberately keeps the same visible values.
    }

    private sealed class FinanceIntakeFactory : IFormRecoveryStoreFactory
    {
        internal readonly List<RecoveryTestStores> Receivers = new();
        internal Action<int>? OnCreate;
        public string CreateRecordIdentity() => Guid.NewGuid().ToString("N");
        public Innvt.Framework.Abstractions.Persistence.IConditionalDocumentStore<Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<T>>
            Create<T>(FormRecoverySlot slot, IFormRecoveryPayloadCodec<T> codec) where T : class
        {
            var receiver = new RecoveryTestStores(); Receivers.Add(receiver); var call = Receivers.Count;
            var store = receiver.Create(slot, codec);
            OnCreate?.Invoke(call);
            return store;
        }
    }

    [Fact]
    public async Task AppShutdown_WaitsForOriginalFinanceReloadBeyondGateCleanup()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PlanSummaryDto>? reload = null;
        Task? domain = null;
        async Task<PlanSummaryDto> Reload()
        {
            entered.TrySetResult();
            await release.Task;
            return new(0m, 0m, 0m, 0, 0, 0, [], IsCurrencyComplete: true);
        }
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed)),
            nameof(IPhaseOneSetupService.AddLoanEmiAsync) => domain = Task.CompletedTask,
            _ => throw new NotSupportedException(method.Name),
        });
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => reload = Reload(),
            nameof(IPhaseOnePlanService.GetLoanEmisAsync) => Task.FromResult<IReadOnlyList<LoanEmiDto>>([]),
            _ => throw new NotSupportedException(method.Name),
        });
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        {
            NameText = "Original",
            AmountText = "2000",
            OutstandingAmountText = "15000",
            RemainingMonthsText = "12",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR)
        };
        var sawMutationPresentationCleanup = false;
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FinanceFeatureViewModel.IsBusy) && !view.IsBusy)
                sawMutationPresentationCleanup = true;
        };
        var providerDisposals = 0;
        var releases = 0;
        var shutdown = new Kanakkupilla.UI.Services.AppShutdownCoordinator(_work, [],
            view.OnNavigatedFromAsync, () => { providerDisposals++; return Task.CompletedTask; }, () => releases++);
        Task? command = null, original = null, body = null, close = null;
        Exception? assertion = null;
        var errors = new List<Exception>();
        try
        {
            command = view.AddCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody;
            await entered.Task;
            original = view.LastOriginalMutationTask;
            body = view.LastOriginalUiBodyTask;
            Assert.NotNull(original); Assert.NotNull(body);
            Assert.NotSame(body, original);
            Assert.Same(original, view.LastOriginalMutationAction!.ActualFullTask);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, view.LastOriginalMutationAction!, original!, body!, originalObservation!);
            Assert.True(domain!.IsCompletedSuccessfully);
            Assert.True(sawMutationPresentationCleanup); // Original reload may acquire the gate and set busy again.
            close = shutdown.CloseAsync();
            Assert.False(close.IsCompleted);
            Assert.False(original!.IsCompleted);
            Assert.False(body!.IsCompleted);
            Assert.Equal(0, providerDisposals); Assert.Equal(0, releases);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            release.TrySetResult();
            await JoinAppWorkEnvelopeTasksAsync(assertion, [domain, reload, body, original, originalObservation?.ActualObserverTask, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, command, close], errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
        await OriginalTaskObservationAssertions.JoinAndAssertAsync(original!, originalObservation!);
        Assert.Equal(1, providerDisposals); Assert.Equal(1, releases);
        Assert.True(shutdown.IsQuiescent);
        Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusedFinanceEnvelope_EntersNoRawOrGateOrSetup(bool exhausted)
    {
        var owner = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: 2);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? occupied1 = exhausted ? owner.RunAsync(_ => release.Task) : null;
        Task? occupied2 = exhausted ? owner.RunAsync(_ => release.Task) : null;
        var calls = 0;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) =>
        {
            calls++;
            return Task.FromResult(new PhaseOneSetupStatusDto(false, false, 0, 0, 0, 0, 0, 0, SetupState.NotStarted));
        });
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, null!, null!, owner);
        Task? command = null, retry = null, drain = null, stop = null;
        if (!exhausted) drain = owner.CloseAdmission();
        Exception? assertion = null;
        var errors = new List<Exception>();
        var expected = new HashSet<Task>();
        try
        {
            command = view.AddCommand.ExecuteAsync(null);
            var refusal = await Record.ExceptionAsync(() => command);
            if (exhausted) Assert.IsType<InvalidOperationException>(refusal);
            else Assert.IsAssignableFrom<OperationCanceledException>(refusal);
            expected.Add(command);
            Assert.Equal(0, calls); Assert.Null(view.CurrentRawRecovery);
            Assert.Null(view.LastOriginalMutationTask); Assert.False(view.IsBusy);
            if (exhausted)
            {
                release.TrySetResult(); await occupied1!; await occupied2!;
                retry = view.AddCommand.ExecuteAsync(null);
                await retry;
                Assert.Equal(1, calls); // A later explicit action proves the refused attempt never stranded a gate.
                Assert.NotNull(view.LastOriginalMutationTask);
            }
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            release.TrySetResult();
            drain = owner.CloseAdmission(); stop = owner.RequestStop();
            await JoinAppWorkEnvelopeTasksAsync(assertion,
                [occupied1, occupied2, retry, view.LastOriginalUiBodyTask, view.LastOriginalMutationTask, command, stop, drain], errors, expected);
            try { owner.Dispose(); } catch (Exception error) { errors.Add(error); }
            ThrowRecoveryTestFailures(assertion, errors);
        }
    }

    [Fact]
    public async Task AdmittedFinancePublicationClose_RetainsEnvelopeAndSettlesWithoutSetup()
    {
        var calls = 0;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) =>
        {
            calls++; throw new NotSupportedException(method.Name);
        });
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, null!, null!, _work);
        Task? drain = null, original = null, body = null, command = null;
        Exception? assertion = null;
        var errors = new List<Exception>();
        var expected = new HashSet<Task>();
        void CloseDuringPublication(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(FinanceFeatureViewModel.IsBusy) || !view.IsBusy) return;
            original = view.LastOriginalMutationTask; body = view.LastOriginalUiBodyTask;
            drain = _work.CloseAdmission();
            Assert.NotNull(original); Assert.NotNull(body);
            Assert.NotSame(original, body);
            Assert.Same(original, view.LastOriginalMutationAction!.ActualFullTask);
            Assert.False(drain.IsCompleted);
        }
        view.PropertyChanged += CloseDuringPublication;
        try
        {
            command = view.AddCommand.ExecuteAsync(null);
            Assert.IsAssignableFrom<OperationCanceledException>(await Record.ExceptionAsync(() => command));
            expected.Add(command); expected.Add(original!); expected.Add(body!);
            Assert.Equal(0, calls);
            Assert.False(view.LastOriginalMutationAction!.OriginalReturnObserved);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= CloseDuringPublication;
            await JoinAppWorkEnvelopeTasksAsync(assertion, [body, original, command, drain], errors, expected);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    private static async Task JoinAppWorkEnvelopeTasksAsync(Exception? assertion, IEnumerable<Task?> originals,
        List<Exception> errors, ISet<Task>? expected = null)
    {
        foreach (var task in originals.Where(item => item is not null).Cast<Task>().Distinct())
        {
            var failure = await Record.ExceptionAsync(() => task);
            if (failure is not null && !ReferenceEquals(failure, assertion)
                && (assertion is not null || expected?.Contains(task) != true))
                if (!errors.Any(prior => ReferenceEquals(prior, failure))) errors.Add(failure);
        }
        // Caller retains assertion first and retires any local owner before throwing.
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
    public void RawRecoveryCopy_PreservesInvalidWhitespaceAndDoesNotBorrowRows()
    {
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, null!, null!, null!, _work)
        { NameText = "  unfinished  ", AmountText = "not a number ", DueDayText = " 32 " };
        var row = new FeatureRowViewModel("loan", "", "", Guid.NewGuid())
        { LoanPrepaymentAmountText = " ??? ", LoanPrepaymentNoteText = "  note  " };
        view.Rows.Add(row);
        var copy = view.CaptureRawRecoveryInput();
        view.AmountText = "1";
        row.LoanPrepaymentNoteText = "changed";
        view.Rows.Clear();
        Assert.Equal("not a number ", copy.Main.AmountText);
        Assert.Equal(" 32 ", copy.Main.DueDayText);
        Assert.Equal("  note  ", Assert.Single(copy.Rows).LoanPrepaymentNoteText);
        Assert.DoesNotContain("unfinished", copy.ToString());
    }

    [Fact]
    public async Task SubmissionBeforeSetupAwait_UsesCapturedInputAndRetainsOriginalProducer()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LoanEmiSetupDto? saved = null;
        async Task<PhaseOneSetupStatusDto> OriginalSetup()
        {
            entered.TrySetResult();
            await release.Task;
            return new(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed);
        }
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => OriginalSetup(),
            nameof(IPhaseOneSetupService.AddLoanEmiAsync) => Save((LoanEmiSetupDto)args![0]!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Save(LoanEmiSetupDto input) { saved = input; return Task.CompletedTask; }
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        {
            NameText = "Original",
            AmountText = "2000",
            OutstandingAmountText = "15000",
            RemainingMonthsText = "12",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR)
        };
        var command = view.AddCommand.ExecuteAsync(null);
        Exception? assertion = null;
        Exception? producerFailure = null;
        try
        {
            await entered.Task;
            Assert.Same(view.LastOriginalMutationTask, view.LastOriginalMutationAction!.ActualFullTask);
            Assert.Equal("2000", view.LastOriginalMutationAction!.Captured.ImmutablePayload.ImmutableRawInput.Main.AmountText);
            view.NameText = "Later edit";
            view.AmountText = "9000";
            var later = view.CaptureRawRecoverySnapshot();
            Assert.Equal("Later edit", later.ImmutablePayload.ImmutableRawInput.Main.NameText);
            Assert.Equal("Original", view.LastOriginalMutationAction!.Captured.ImmutablePayload.ImmutableRawInput.Main.NameText);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            release.TrySetResult();
            producerFailure = await Record.ExceptionAsync(() => command);
            if (view.LastOriginalMutationTask is { } original)
            {
                var originalFailure = await Record.ExceptionAsync(() => original);
                if (producerFailure is null) producerFailure = originalFailure;
                else if (originalFailure is not null && !ReferenceEquals(producerFailure, originalFailure))
                    producerFailure = new AggregateException(producerFailure, originalFailure);
            }
        }
        if (assertion is not null)
        {
            if (producerFailure is not null) throw new AggregateException(assertion, producerFailure);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(assertion).Throw();
        }
        Assert.Null(producerFailure);
        Assert.NotNull(saved);
        Assert.Equal("Original", saved.Name);
        Assert.Equal(2000m, saved.EmiAmount);
        Assert.Same(saved, view.LastOriginalParsedRequest);
        Assert.True(view.LastOriginalMutationAction!.OriginalReturnObserved);
        Assert.NotNull(view.CurrentRawRecovery);
        Assert.Equal("Later edit", view.CurrentRawRecovery.ImmutablePayload.ImmutableRawInput.Main.NameText);
    }

    [Fact]
    public async Task FailedPublication_SettlesOriginalProducerWithoutSetupAndPreservesFirstAndCleanup()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        Task? receivedUiBody = null;
        var setupCalls = 0;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) =>
        {
            setupCalls++;
            return method.Name == nameof(IPhaseOneSetupService.GetStatusAsync)
                ? Task.FromResult(new PhaseOneSetupStatusDto(false, false, 0, 0, 0, 0, 0, 0, SetupState.NotStarted))
                : throw new NotSupportedException(method.Name);
        });
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, null!, null!, _work);
        var publicationFailure = new InvalidOperationException("synthetic publication failure");
        var cleanupFailure = new InvalidOperationException("synthetic presentation cleanup failure");
        void FailOriginalPresentation(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(FinanceFeatureViewModel.IsBusy))
                throw view.IsBusy ? publicationFailure : cleanupFailure;
        }
        view.PropertyChanged += FailOriginalPresentation;
        Task? command = null;
        Exception? observation = null;
        Exception? originalFailure = null;
        try
        {
            command = view.AddCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            receivedUiBody = view.LastOriginalUiBodyTask;
            observation = await Record.ExceptionAsync(() => command);
        }
        finally
        {
            originalObservation ??= view.LastOriginalFullTaskObservation;
            view.PropertyChanged -= FailOriginalPresentation;
            if (originalObservation?.ActualOriginalTask is { } actual)
                originalFailure = await Record.ExceptionAsync(() => actual);
            receivedUiBody ??= view.LastOriginalUiBodyTask;
            var reportFailures = new List<Exception>();
            foreach (var report in new Task?[] { receivedUiBody, originalObservation?.ActualObserverBodyTask,
                         originalObservation?.ActualObserverTask }.OfType<Task>().Distinct())
            {
                var reportFailure = await Record.ExceptionAsync(() => report);
                if (reportFailure is not null && !ReferenceEquals(reportFailure, originalFailure) &&
                    !ReferenceEquals(reportFailure, observation) && !reportFailures.Any(error => ReferenceEquals(error, reportFailure)))
                    reportFailures.Add(reportFailure);
            }
            if (reportFailures.Count > 0)
            {
                var failures = new[] { observation, originalFailure }.OfType<Exception>().Concat(reportFailures)
                    .Distinct<Exception>(ReferenceEqualityComparer.Instance).ToArray();
                throw new AggregateException("Original finance outcome then independent report failed.", failures);
            }
        }
        var aggregate = Assert.IsType<AggregateException>(observation);
        Assert.Same(publicationFailure, aggregate.InnerExceptions[0]);
        Assert.Same(cleanupFailure, aggregate.InnerExceptions[1]);
        Assert.Same(aggregate, originalFailure);
        Assert.Same(view.LastOriginalMutationTask, view.LastOriginalMutationAction!.ActualFullTask);
        Assert.True(view.LastOriginalMutationTask!.IsCompleted);
        var custody = view.LastOriginalActionCustody;
        Assert.False(view.HasDraftRecoveryAdapter);
        OriginalActionCustodyAssertions.Rooted(custody, view.LastOriginalMutationAction!,
            view.LastOriginalMutationTask!, view.LastOriginalUiBodyTask!, originalObservation!);
        Assert.Same(publicationFailure, custody!.FirstCaughtActionFailure);
        Assert.Same(publicationFailure, view.LastOriginalMutationAction!.FirstFailure);
        Assert.False(view.LastOriginalMutationAction!.OriginalReturnObserved);
        Assert.Equal(0, setupCalls);
        Assert.False(view.IsBusy);
        await view.AddCommand.ExecuteAsync(null); // A new explicit action is not wedged by the old gate.
        Assert.Contains("profile", view.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OriginalMutationFailure_RemainsDistinctFromHandledCommandReturnAndRawHistory()
    {
        var originalFailure = new InvalidOperationException("synthetic original setup failure");
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => Task.FromException<PhaseOneSetupStatusDto>(originalFailure),
            _ => throw new NotSupportedException(method.Name),
        });
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, null!, null!, _work)
        { NameText = "  invalid draft  ", AmountText = "invalid amount" };
        var command = view.AddCommand.ExecuteAsync(null);
        Exception? commandFailure = null;
        Exception? actualFailure = null;
        try { commandFailure = await Record.ExceptionAsync(() => command); }
        finally
        {
            if (view.LastOriginalMutationTask is { } actual)
                actualFailure = await Record.ExceptionAsync(() => actual);
        }
        Assert.Null(commandFailure); // Existing presentation policy handles mutation failures.
        Assert.Null(actualFailure);
        Assert.Same(originalFailure, view.LastOriginalMutationAction!.FirstFailure);
        Assert.False(view.LastOriginalMutationAction!.OriginalReturnObserved);
        Assert.Equal("  invalid draft  ", view.LastOriginalMutationAction!.Captured.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Equal(Innvt.Framework.Abstractions.Recovery.FormSubmissionDescription.FailedUnknown,
            Assert.Single(view.CurrentRawRecovery!.ImmutablePayload.Submissions).Description);
    }

    [Fact]
    public async Task Departure_DetachesCurrentRawAndLateSetupReturnsOnlyToOriginalSession()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PhaseOneSetupStatusDto>? setupProducer = null;
        var mutationCalls = 0;
        async Task<PhaseOneSetupStatusDto> OriginalSetup()
        {
            entered.TrySetResult();
            await release.Task; // The entered provider task deliberately settles after departure.
            return new(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed);
        }
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => setupProducer = OriginalSetup(),
            nameof(IPhaseOneSetupService.AddLoanEmiAsync) => Save(),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Save() { mutationCalls++; return Task.CompletedTask; }
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        {
            NameText = "  prior visit  ",
            AmountText = "2000",
            OutstandingAmountText = "15000",
            RemainingMonthsText = "12",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR)
        };
        var command = view.AddCommand.ExecuteAsync(null);
        var original = view.LastOriginalMutationTask;
        var action = view.LastOriginalMutationAction;
        Task? nextVisit = null;
        Exception? assertion = null;
        var cleanup = new List<Exception>();
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.FinanceFormRawInput>? current = null;
        try
        {
            await entered.Task;
            Assert.NotNull(original);
            Assert.NotNull(action);
            Assert.Same(original, action.ActualFullTask);
            await view.OnNavigatedFromAsync();
            Assert.Null(view.CurrentRawRecovery);
            Assert.Null(view.LastOriginalMutationTask);
            Assert.Null(view.LastOriginalParsedRequest);
            Assert.Null(view.LastOriginalMutationAction);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.Equal(string.Empty, view.NameText);
            Assert.False(original.IsCompleted);
            nextVisit = view.OnNavigatedToAsync();
            view.NameText = "  new visit  ";
            view.AmountText = "still invalid ";
            current = view.CaptureRawRecoverySnapshot();
            Assert.NotSame(action.Captured.OriginalSession, current.OriginalSession);
            Assert.Empty(current.ImmutablePayload.Submissions);
            Assert.Null(view.LastOriginalMutationAction);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            release.TrySetResult();
            foreach (var producer in new Task?[] { setupProducer, original, command, nextVisit })
            {
                if (producer is null) continue;
                var error = await Record.ExceptionAsync(() => producer);
                if (error is not null && !cleanup.Any(existing => ReferenceEquals(existing, error))) cleanup.Add(error);
            }
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
        Assert.Equal(0, mutationCalls); // The original visit check prevents a later domain write.
        Assert.True(action!.OriginalReturnObserved);
        Assert.Null(action.FirstFailure);
        Assert.Null(action.BookkeepingFailure);
        Assert.Equal("  prior visit  ", action.Captured.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Same(current, view.CurrentRawRecovery);
        Assert.Equal("  new visit  ", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Empty(view.CurrentRawRecovery.ImmutablePayload.Submissions);
        Assert.Null(view.LastOriginalMutationAction);
    }

    [Fact]
    public async Task EnteredMutationFailureAfterDeparture_StaysWithOriginalActionAcrossNewVisit()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<FinanceFormRawInput>.OriginalWork? custody = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var domain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new InvalidOperationException("synthetic original entered mutation failure");
        LoanEmiSetupDto? saved = null;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed)),
            nameof(IPhaseOneSetupService.AddLoanEmiAsync) => Save((LoanEmiSetupDto)args![0]!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Save(LoanEmiSetupDto input) { saved = input; entered.TrySetResult(); return domain.Task; }
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        {
            NameText = "Original",
            AmountText = "2000",
            OutstandingAmountText = "15000",
            RemainingMonthsText = "12",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR)
        };
        Task? command = null, original = null;
        Innvt.Framework.Core.Recovery.FormRecoverySession<FinanceFormRawInput>.OriginalAction? action = null;
        Task? nextVisit = null;
        Exception? assertion = null;
        Exception? domainOutcome = null;
        var cleanup = new List<Exception>();
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.FinanceFormRawInput>? current = null;
        try
        {
            command = view.AddCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody;
            original = view.LastOriginalMutationTask; action = view.LastOriginalMutationAction;
            await entered.Task;
            Assert.NotNull(saved);
            Assert.NotNull(original);
            Assert.NotNull(action);
            Assert.Same(saved, view.LastOriginalParsedRequest);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action!, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            await view.OnNavigatedFromAsync();
            Assert.Null(view.CurrentRawRecovery);
            Assert.Null(view.LastOriginalParsedRequest);
            Assert.Null(view.LastOriginalMutationAction);
            nextVisit = view.OnNavigatedToAsync();
            view.NameText = "New raw";
            view.AmountText = "invalid new amount";
            current = view.CaptureRawRecoverySnapshot();
            Assert.NotSame(action.Captured.OriginalSession, current.OriginalSession);
            Assert.Empty(current.ImmutablePayload.Submissions);
            Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            domain.TrySetException(failure);
            domainOutcome = await Record.ExceptionAsync(() => domain.Task);
            if (domainOutcome is not null && (assertion is not null || !ReferenceEquals(domainOutcome, failure))) cleanup.Add(domainOutcome);
            foreach (var producer in new Task?[] { original, command, nextVisit, custody?.ActionBodyTask, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask })
            {
                if (producer is null) continue;
                var error = await Record.ExceptionAsync(() => producer);
                if (error is not null && !cleanup.Any(existing => ReferenceEquals(existing, error))) cleanup.Add(error);
            }
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
        Assert.Same(failure, domainOutcome);
        Assert.True(custody!.HasOriginalCustody);
        Assert.Same(action, custody.ActionFrame); Assert.Same(original, custody.ActionFullTask);
        Assert.Same(failure, action!.FirstFailure);
        Assert.Null(action.BookkeepingFailure);
        Assert.False(action.OriginalReturnObserved);
        Assert.Same(original, action.ActualFullTask);
        Assert.True(original!.IsCompleted);
        Assert.Equal("Original", action.Captured.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Same(current, view.CurrentRawRecovery);
        Assert.Equal("New raw", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Empty(view.CurrentRawRecovery.ImmutablePayload.Submissions);
        Assert.Null(view.LastOriginalMutationTask);
        Assert.Null(view.LastOriginalParsedRequest);
        Assert.Null(view.LastOriginalMutationAction);
    }

    [Fact]
    public async Task FailedDepartureCallback_DetachesPublicationBeforeClearingAndRefusesInactiveSnapshot()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var departureFailure = new InvalidOperationException("synthetic original departure callback failure");
        FinanceFeatureViewModel? view = null;
        Task<PhaseOneSetupStatusDto>? setupProducer = null;
        var detachedInsideCallback = false;
        Exception? inactiveCaptureFailure = null;
        async Task<PhaseOneSetupStatusDto> OriginalSetup(CancellationToken cancellation)
        {
            using var registration = cancellation.Register(() =>
            {
                detachedInsideCallback = view!.CurrentRawRecovery is null && view.LastOriginalMutationTask is null &&
                    view.LastOriginalParsedRequest is null && view.LastOriginalMutationAction is null;
                inactiveCaptureFailure = Record.Exception(() => view.CaptureRawRecoverySnapshot());
                throw departureFailure;
            });
            entered.TrySetResult();
            await release.Task;
            return new(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed);
        }
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => setupProducer = OriginalSetup((CancellationToken)args![0]!),
            _ => throw new NotSupportedException(method.Name),
        });
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        view = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        { NameText = "Uncleared original raw", AmountText = "invalid original raw" };
        var command = view.AddCommand.ExecuteAsync(null);
        var original = view.LastOriginalMutationTask;
        var action = view.LastOriginalMutationAction;
        Task? nextVisit = null;
        Exception? assertion = null;
        var cleanup = new List<Exception>();
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.FinanceFormRawInput>? current = null;
        try
        {
            await entered.Task;
            Assert.NotNull(original);
            Assert.NotNull(action);
            var departureOutcome = Record.Exception(() => { _ = view.OnNavigatedFromAsync(); });
            Assert.Same(departureFailure, Assert.Single(Assert.IsType<AggregateException>(departureOutcome).InnerExceptions));
            Assert.True(detachedInsideCallback);
            Assert.IsType<InvalidOperationException>(inactiveCaptureFailure);
            Assert.Equal(string.Empty, view.NameText); // Privacy cut clears inputs before departure callbacks.
            Assert.Null(view.CurrentRawRecovery);
            Assert.Null(view.LastOriginalMutationAction);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            nextVisit = view.OnNavigatedToAsync();
            view.NameText = "Explicit new visit raw";
            view.AmountText = "new invalid raw";
            current = view.CaptureRawRecoverySnapshot();
            Assert.NotSame(action.Captured.OriginalSession, current.OriginalSession);
            Assert.Empty(current.ImmutablePayload.Submissions);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            release.TrySetResult();
            foreach (var producer in new Task?[] { setupProducer, original, command, nextVisit })
            {
                if (producer is null) continue;
                var error = await Record.ExceptionAsync(() => producer);
                if (error is not null && !cleanup.Any(existing => ReferenceEquals(existing, error))) cleanup.Add(error);
            }
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
        Assert.True(action!.OriginalReturnObserved);
        Assert.Null(action.FirstFailure);
        Assert.Null(action.BookkeepingFailure);
        Assert.Equal("Uncleared original raw", action.Captured.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Same(current, view.CurrentRawRecovery);
        Assert.Equal("Explicit new visit raw", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.Main.NameText);
        Assert.Empty(view.CurrentRawRecovery.ImmutablePayload.Submissions);
        Assert.Null(view.LastOriginalMutationAction);
    }

    private static void ThrowRecoveryTestFailures(Exception? assertion, IReadOnlyList<Exception> cleanup)
    {
        if (assertion is not null)
        {
            if (cleanup.Count != 0) throw new AggregateException(new[] { assertion }.Concat(cleanup));
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(assertion).Throw();
        }
        if (cleanup.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanup[0]).Throw();
        if (cleanup.Count != 0) throw new AggregateException(cleanup);
    }

    [Fact]
    public async Task ExcessiveEmi_ScheduleArithmeticShowsValidationAndDoesNotWrite()
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        ((SetupServiceProxy)(object)setup).HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        {
            NameText = "Loan",
            AmountText = decimal.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            OutstandingAmountText = "0",
            RemainingMonthsText = "1200",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR),
        };

        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.Contains("too large", viewModel.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Null(((PlanServiceProxy)(object)plan).LastAddedInput);
        Assert.Equal(0, ((SetupServiceProxy)(object)setup).MutationCalls);
    }
    [Theory]
    [InlineData("15000", 15000)]
    [InlineData("18000", 18000)]
    public async Task LoanEditor_PreservesExplicitOutstandingWithoutSubstitutingFuturePayments(
        string outstanding,
        int expectedPrincipal)
    {
        LoanEmiSetupDto? saved = null;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
        {
            nameof(IPhaseOneSetupService.GetStatusAsync) => Task.FromResult(
                new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed)),
            nameof(IPhaseOneSetupService.AddLoanEmiAsync) => Save((LoanEmiSetupDto)args![0]!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Save(LoanEmiSetupDto input)
        {
            saved = input;
            return Task.CompletedTask;
        }
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, null!, _work)
        {
            NameText = "Statement balance",
            AmountText = "2000",
            OutstandingAmountText = outstanding,
            RemainingMonthsText = "12",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR),
        };

        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.NotNull(saved);
        Assert.Equal((decimal)expectedPrincipal, saved.OutstandingAmount);
    }

    [Fact]
    public async Task NewLoan_RequiresRecordedPositiveOutstandingBeforeAnyMutation()
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        ((SetupServiceProxy)(object)setup).HasProfile = true;
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Emis, setup, null!, null!, _work)
        {
            NameText = "Missing statement balance",
            AmountText = "2000",
            OutstandingAmountText = "0",
            RemainingMonthsText = "12",
            DueDayText = "1",
            SelectedAccount = new AccountChoice(Guid.NewGuid(), "Main", 0m, Currency.INR),
        };

        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.Contains("recorded outstanding principal", viewModel.Status);
        Assert.Equal(0, ((SetupServiceProxy)(object)setup).MutationCalls);
    }

    [Fact]
    public void RecurringExpenseEditor_UsesCanonicalExpenseCategoriesOnly()
    {
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.RecurringExpenses,
            null!,
            null!,
            null!,
            _work);

        Assert.Equal("household", viewModel.CategoryText);
        Assert.Contains(viewModel.ExpenseCategoryChoices, choice => choice.Key == "rent");
        Assert.Contains(viewModel.ExpenseCategoryChoices, choice => choice.Key == "utilities");
        Assert.Contains(viewModel.ExpenseCategoryChoices, choice => choice.Key == "insurance");
        Assert.Contains(viewModel.ExpenseCategoryChoices, choice => choice.Key == "travel");
        Assert.DoesNotContain(viewModel.ExpenseCategoryChoices, choice => choice.Key == "salary");
        Assert.DoesNotContain(viewModel.ExpenseCategoryChoices, choice => choice.Key == "transfer");
    }

    [Fact]
    public async Task AddWithoutProfile_ShowsSetupRequirementInsteadOfCallingMutation()
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Subscriptions,
            setup,
            null!,
            null!,
            _work);
        viewModel.NameText = "Tablet reminder";
        viewModel.AmountText = "250";

        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.Contains("profile", viewModel.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, ((SetupServiceProxy)(object)setup).MutationCalls);
    }

    [Fact]
    public async Task MissingRate_ShowsExplicitRowStateAndOpensRateEditor()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        string? openedFeature = null;
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Income,
            null!,
            plan,
            null!,
            _work,
            openFeature: featureId => openedFeature = featureId);

        await viewModel.OnNavigatedToAsync();
        viewModel.ManageExchangeRatesCommand.Execute(null);

        Assert.True(viewModel.IsCurrencyWarningVisible);
        Assert.Equal("Manual rate needed", Assert.Single(viewModel.Rows).Amount);
        Assert.Equal(FeatureIds.Assets, openedFeature);
    }

    [Theory]
    [InlineData(FeatureIds.Income)]
    [InlineData(FeatureIds.Subscriptions)]
    [InlineData(FeatureIds.Emis)]
    [InlineData(FeatureIds.RecurringExpenses)]
    [InlineData(FeatureIds.RecurringInvestments)]
    [InlineData(FeatureIds.RecurringSavings)]
    public async Task ManagedPlanningRow_EditArchiveAndGuardedDeletePreserveMetadata(string featureId)
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        ((SetupServiceProxy)(object)setup).HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var planProxy = (PlanServiceProxy)(object)plan;
        planProxy.LifecycleFeatureId = featureId;
        var viewModel = new FinanceFeatureViewModel(featureId, setup, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        row.EditCommand?.Execute(row);

        Assert.True(viewModel.IsEditing);
        Assert.Equal("Update locally", viewModel.ActionButtonText);
        if (featureId == FeatureIds.Income)
        {
            Assert.Equal("260", viewModel.GrossAmountText);
            Assert.Equal("10", viewModel.TaxWithheldAmountText);
        }
        viewModel.AmountText = "250";
        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.Equal(1, planProxy.UpdateCalls);
        Assert.Equal(Currency.EUR, planProxy.UpdatedCurrency);
        Assert.Equal(planProxy.LinkedAccountId, planProxy.UpdatedAccountId);
        if (featureId == FeatureIds.RecurringInvestments)
        {
            Assert.Equal(InvestmentInstrumentType.MutualFund, planProxy.UpdatedInvestmentInstrument);
            Assert.Equal(7.5m, planProxy.UpdatedExpectedReturn);
        }
        if (featureId == FeatureIds.RecurringSavings)
        {
            Assert.Equal(SavingInstrumentType.CashReserve, planProxy.UpdatedSavingInstrument);
            Assert.Equal(4m, planProxy.UpdatedExpectedReturn);
        }
        if (featureId == FeatureIds.Income)
        {
            Assert.Equal(Frequency.Weekly, planProxy.UpdatedIncomeFrequency);
            Assert.Equal(260m, planProxy.UpdatedGrossAmount);
            Assert.Equal(10m, planProxy.UpdatedTaxWithheldAmount);
        }

        row = Assert.Single(viewModel.Rows);
        await (row.ArchiveCommand?.ExecuteAsync(row) ?? Task.CompletedTask);
        Assert.Equal(1, planProxy.ArchiveCalls);

        row = Assert.Single(viewModel.Rows);
        row.RequestDeleteCommand.Execute(null);
        Assert.True(row.IsDeleteConfirmationVisible);
        Assert.Equal(0, planProxy.DeleteCalls);
        await row.ConfirmDeleteCommand.ExecuteAsync(null);

        Assert.Equal(1, planProxy.DeleteCalls);
        Assert.False(row.IsDeleteConfirmationVisible);
    }

    [Theory]
    [InlineData(FeatureIds.Subscriptions)]
    [InlineData(FeatureIds.Emis)]
    [InlineData(FeatureIds.RecurringExpenses)]
    public async Task RecurringEditor_RestoresAndPersistsFeatureSpecificScheduleFields(string featureId)
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        ((SetupServiceProxy)(object)setup).HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var proxy = (PlanServiceProxy)(object)plan;
        proxy.LifecycleFeatureId = featureId;
        var viewModel = new FinanceFeatureViewModel(featureId, setup, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        row.EditCommand!.Execute(row);
        await viewModel.AddCommand.ExecuteAsync(null);

        switch (proxy.LastUpdatedInput)
        {
            case SubscriptionSetupDto subscription:
                Assert.Equal(Frequency.Quarterly, subscription.BillingFrequency);
                Assert.Equal(new DateOnly(2026, 10, 4), subscription.NextBillingDate);
                Assert.True(subscription.IsEssential);
                Assert.Equal(new DateOnly(2026, 1, 4), subscription.StartDate);
                Assert.Equal(new DateOnly(2027, 1, 4), subscription.EndDate);
                Assert.Equal(new DateOnly(2026, 1, 18), subscription.TrialEndDate);
                Assert.False(subscription.IsAutoRenewing);
                Assert.Equal(DateOnly.FromDateTime(DateTime.Today), subscription.PriceChangeEffectiveDate);
                break;
            case LoanEmiSetupDto loan:
                Assert.Equal(90_000m, loan.OutstandingAmount);
                Assert.Equal(48, loan.RemainingMonths);
                Assert.Equal(9, loan.DueDayOfMonth);
                Assert.Equal(7.25m, loan.AnnualInterestRate);
                Assert.Equal(new DateOnly(2030, 1, 9), loan.EndDate);
                break;
            case RecurringExpenseSetupDto expense:
                Assert.Equal(Frequency.HalfYearly, expense.Frequency);
                Assert.Equal(6, expense.EveryNMonths);
                Assert.Equal(14, expense.DueDayOfMonth);
                Assert.Equal(new DateOnly(2028, 1, 14), expense.EndDate);
                break;
            default:
                throw new Xunit.Sdk.XunitException("Expected a recurring schedule update.");
        }
    }

    [Theory]
    [InlineData(FeatureIds.Income)]
    [InlineData(FeatureIds.Subscriptions)]
    [InlineData(FeatureIds.Emis)]
    [InlineData(FeatureIds.RecurringExpenses)]
    [InlineData(FeatureIds.RecurringInvestments)]
    [InlineData(FeatureIds.RecurringSavings)]
    public async Task NewCashMovingItem_UsesSelectedActiveAccountAndItsCurrency(string featureId)
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        var setupProxy = (SetupServiceProxy)(object)setup;
        setupProxy.HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var planProxy = (PlanServiceProxy)(object)plan;
        planProxy.AddFeatureId = featureId;
        var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
        var accountProxy = (AccountServiceProxy)(object)accounts;
        var viewModel = new FinanceFeatureViewModel(
            featureId,
            setup,
            plan,
            null!,
            _work,
            accountService: accounts)
        {
            NameText = "Planned item",
            AmountText = "500",
            OutstandingAmountText = "5000",
        };

        await viewModel.OnNavigatedToAsync();
        await viewModel.AddCommand.ExecuteAsync(null);

        var input = setupProxy.LastAddedInput ?? planProxy.LastAddedInput
            ?? throw new Xunit.Sdk.XunitException("Expected an add input.");
        var (accountId, currency) = input switch
        {
            IncomeSourceSetupDto value => (value.CreditAccountId, value.Currency),
            SubscriptionSetupDto value => (value.DebitAccountId, value.Currency),
            LoanEmiSetupDto value => (value.DebitAccountId, value.Currency),
            RecurringExpenseSetupDto value => (value.DebitAccountId, value.Currency),
            RecurringInvestmentSetupDto value => (value.DebitAccountId, (Currency?)value.Currency),
            RecurringSavingSetupDto value => (value.BankAccountId, (Currency?)value.Currency),
            _ => throw new Xunit.Sdk.XunitException($"Unexpected input type {input.GetType().Name}."),
        };

        Assert.Equal(accountProxy.AccountId, accountId);
        Assert.Equal(Currency.EUR, currency);
        if (input is RecurringSavingSetupDto saving)
            Assert.Equal(accountProxy.SourceAccountId, saving.SourceAccountId);
    }

    [Fact]
    public async Task DueContributionRow_RecordsThroughDedicatedService()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        ((PlanServiceProxy)(object)plan).LifecycleFeatureId = FeatureIds.RecurringInvestments;
        var contributions = DispatchProxy.Create<IRecurringContributionService, ContributionServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.RecurringInvestments,
            null!,
            plan,
            null!,
            _work,
            contributionService: contributions);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanRecordContribution);

        await (row.RecordContributionCommand?.ExecuteAsync(row) ?? Task.CompletedTask);

        var proxy = (ContributionServiceProxy)(object)contributions;
        Assert.Equal(1, proxy.RecordInvestmentCalls);
        Assert.Equal(new DateOnly(2026, 7, 1), proxy.OccurrenceDate);
        Assert.Contains("Recorded", viewModel.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewCashMovingItem_WithoutActiveAccount_ShowsActionableStatusAndDoesNotMutate()
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        var setupProxy = (SetupServiceProxy)(object)setup;
        setupProxy.HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        ((PlanServiceProxy)(object)plan).AddFeatureId = FeatureIds.Income;
        var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
        ((AccountServiceProxy)(object)accounts).HasActiveAccount = false;
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Income,
            setup,
            plan,
            null!,
            _work,
            accountService: accounts)
        {
            NameText = "Unassigned income",
            AmountText = "500",
        };

        await viewModel.OnNavigatedToAsync();
        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.Contains("active account", viewModel.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, setupProxy.MutationCalls);
        Assert.Null(((PlanServiceProxy)(object)plan).LastAddedInput);
    }

    [Fact]
    public async Task IncomeWithInconsistentGrossAndTax_ShowsValidationAndDoesNotMutate()
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        var setupProxy = (SetupServiceProxy)(object)setup;
        setupProxy.HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        ((PlanServiceProxy)(object)plan).AddFeatureId = FeatureIds.Income;
        var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Income,
            setup,
            plan,
            null!,
            _work,
            accountService: accounts)
        {
            NameText = "Salary",
            AmountText = "80000",
            GrossAmountText = "85000",
            TaxWithheldAmountText = "10000",
        };

        await viewModel.OnNavigatedToAsync();
        await viewModel.AddCommand.ExecuteAsync(null);

        Assert.Contains("cannot exceed", viewModel.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, setupProxy.MutationCalls);
    }

    [Fact]
    public async Task NewOneTimeIncome_PersistsExplicitCadenceAndHidesMonthInterval()
    {
        var setup = DispatchProxy.Create<IPhaseOneSetupService, SetupServiceProxy>();
        var setupProxy = (SetupServiceProxy)(object)setup;
        setupProxy.HasProfile = true;
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        ((PlanServiceProxy)(object)plan).AddFeatureId = FeatureIds.Income;
        var accounts = DispatchProxy.Create<IAccountService, AccountServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Income,
            setup,
            plan,
            null!,
            _work,
            accountService: accounts)
        {
            NameText = "Project payment",
            AmountText = "50000",
        };

        await viewModel.OnNavigatedToAsync();
        viewModel.SelectedIncomeFrequency = viewModel.IncomeFrequencyChoices
            .Single(choice => choice.Value == Frequency.OneTime);

        Assert.False(viewModel.IsRecurrenceIntervalVisible);
        await viewModel.AddCommand.ExecuteAsync(null);

        var income = Assert.IsType<IncomeSourceSetupDto>(setupProxy.LastAddedInput);
        Assert.Equal(Frequency.OneTime, income.Frequency);
        Assert.Equal(0, income.EveryNMonths);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), income.StartDate);
    }

    [Fact]
    public async Task OneTimeIncomeRow_ShowsFullAmountInsteadOfFalseMonthlyZero()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        ((PlanServiceProxy)(object)plan).ReturnOneTimeIncome = true;
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Income, null!, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();

        var row = Assert.Single(viewModel.Rows);
        Assert.Contains("One-time", row.Subtitle, StringComparison.Ordinal);
        Assert.DoesNotContain("/mo", row.Amount, StringComparison.Ordinal);
        Assert.Contains("50,000", row.Amount, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FeatureIds.RecurringInvestments)]
    [InlineData(FeatureIds.RecurringSavings)]
    public async Task RecurringContributionRow_ExposesNextRunAndPause(string featureId)
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var proxy = (PlanServiceProxy)(object)plan;
        proxy.LifecycleFeatureId = featureId;
        var viewModel = new FinanceFeatureViewModel(featureId, null!, plan, null!, _work);
        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);

        Assert.True(row.CanPause);
        Assert.Contains("next", row.Subtitle, StringComparison.OrdinalIgnoreCase);
        await row.ToggleActiveCommand!.ExecuteAsync(row);

        Assert.Equal(1, proxy.ActiveStateCalls);
        Assert.False(proxy.LastRequestedActiveState);
    }

    [Theory]
    [InlineData(FeatureIds.Subscriptions, RecurringPlanKind.Subscription)]
    [InlineData(FeatureIds.Emis, RecurringPlanKind.LoanEmi)]
    [InlineData(FeatureIds.RecurringExpenses, RecurringPlanKind.RecurringExpense)]
    [InlineData(FeatureIds.RecurringInvestments, RecurringPlanKind.RecurringInvestment)]
    [InlineData(FeatureIds.RecurringSavings, RecurringPlanKind.RecurringSaving)]
    public async Task RecurringPlanRow_SkipAndUndoUseDurablePlanService(
        string featureId,
        RecurringPlanKind expectedKind)
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var proxy = (PlanServiceProxy)(object)plan;
        proxy.LifecycleFeatureId = featureId;
        var viewModel = new FinanceFeatureViewModel(featureId, null!, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanSkipOccurrence);
        await row.SkipOccurrenceCommand!.ExecuteAsync(row);

        Assert.Equal(1, proxy.SkipCalls);
        Assert.Equal(expectedKind, proxy.LastRecurringPlanKind);
        row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanUndoSkip);
        await row.UndoSkipCommand!.ExecuteAsync(row);

        Assert.Equal(1, proxy.UndoSkipCalls);
        Assert.False(Assert.Single(viewModel.Rows).CanUndoSkip);
    }

    [Fact]
    public async Task SubscriptionRow_ConfirmsCancellationAndOffersReversibleRestore()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var proxy = (PlanServiceProxy)(object)plan;
        proxy.LifecycleFeatureId = FeatureIds.Subscriptions;
        var viewModel = new FinanceFeatureViewModel(FeatureIds.Subscriptions, null!, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanCancelSubscription);
        Assert.False(row.CanUndoSubscriptionCancellation);

        row.RequestSubscriptionCancellationCommand.Execute(null);
        Assert.True(row.IsSubscriptionCancellationConfirmationVisible);
        Assert.Equal(0, proxy.CancelSubscriptionCalls);
        await row.ConfirmSubscriptionCancellationCommand.ExecuteAsync(null);

        Assert.Equal(1, proxy.CancelSubscriptionCalls);
        Assert.Equal(new DateOnly(2026, 10, 4), proxy.CancellationEffectiveDate);
        row = Assert.Single(viewModel.Rows);
        Assert.False(row.CanCancelSubscription);
        Assert.True(row.CanUndoSubscriptionCancellation);
        Assert.Contains("Canceled effective", row.Subtitle, StringComparison.Ordinal);

        await row.UndoSubscriptionCancellationCommand!.ExecuteAsync(row);

        Assert.Equal(1, proxy.UndoSubscriptionCancellationCalls);
        Assert.True(Assert.Single(viewModel.Rows).CanCancelSubscription);
    }

    [Fact]
    public async Task DueSubscriptionRow_RequiresConfirmationBeforeRecordingLocalExpense()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var planProxy = (PlanServiceProxy)(object)plan;
        planProxy.LifecycleFeatureId = FeatureIds.Subscriptions;
        planProxy.SubscriptionNextOccurrenceDate = DateOnly.FromDateTime(DateTime.Today);
        var renewals = DispatchProxy.Create<ISubscriptionRenewalService, SubscriptionRenewalServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Subscriptions,
            null!,
            plan,
            null!,
            _work,
            subscriptionRenewalService: renewals);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanRecordSubscriptionRenewal);

        row.RequestSubscriptionRenewalCommand.Execute(null);
        Assert.True(row.IsSubscriptionRenewalConfirmationVisible);
        Assert.Equal(0, ((SubscriptionRenewalServiceProxy)(object)renewals).RecordCalls);
        await row.ConfirmSubscriptionRenewalCommand.ExecuteAsync(null);

        var renewalProxy = (SubscriptionRenewalServiceProxy)(object)renewals;
        Assert.Equal(1, renewalProxy.RecordCalls);
        Assert.Equal(planProxy.SubscriptionNextOccurrenceDate, renewalProxy.OccurrenceDate);
        Assert.Contains("paid locally", viewModel.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DueLoanRow_RequiresConfirmationBeforeRecordingLocalExpense()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var planProxy = (PlanServiceProxy)(object)plan;
        planProxy.LifecycleFeatureId = FeatureIds.Emis;
        planProxy.LoanNextDueDate = DateOnly.FromDateTime(DateTime.Today);
        var servicing = DispatchProxy.Create<ILoanEmiServicingService, LoanEmiServicingServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Emis,
            null!,
            plan,
            null!,
            _work,
            loanEmiServicingService: servicing);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanRecordLoanPayment);
        Assert.Contains("projected payoff", row.Subtitle, StringComparison.OrdinalIgnoreCase);

        row.RequestLoanPaymentCommand.Execute(null);
        Assert.True(row.IsLoanPaymentConfirmationVisible);
        Assert.Equal(0, ((LoanEmiServicingServiceProxy)(object)servicing).ScheduledPaymentCalls);
        await row.ConfirmLoanPaymentCommand.ExecuteAsync(null);

        var proxy = (LoanEmiServicingServiceProxy)(object)servicing;
        Assert.Equal(1, proxy.ScheduledPaymentCalls);
        Assert.Equal(planProxy.LoanNextDueDate, proxy.OccurrenceDate);
        Assert.Contains("No lender was contacted", viewModel.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoanRow_RecordsPrepaymentAndRateChangeFromExplicitEditors()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        ((PlanServiceProxy)(object)plan).LifecycleFeatureId = FeatureIds.Emis;
        var servicing = DispatchProxy.Create<ILoanEmiServicingService, LoanEmiServicingServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Emis,
            null!,
            plan,
            null!,
            _work,
            loanEmiServicingService: servicing);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        row.RequestLoanPrepaymentCommand.Execute(null);
        Assert.True(row.IsLoanPrepaymentEditorVisible);
        row.LoanPrepaymentAmountText = "12500";
        row.SelectedLoanPrepaymentStrategy = row.LoanPrepaymentStrategies[1];
        row.LoanActionDate = new DateTimeOffset(new DateTime(2026, 7, 19));
        row.LoanPrepaymentNoteText = "Annual bonus";
        await row.ConfirmLoanPrepaymentCommand.ExecuteAsync(null);

        var proxy = (LoanEmiServicingServiceProxy)(object)servicing;
        Assert.Equal(12_500m, proxy.Prepayment?.Amount);
        Assert.Equal(LoanPrepaymentStrategy.ReduceEmi, proxy.Prepayment?.Strategy);
        Assert.Equal("Annual bonus", proxy.Prepayment?.Note);

        row = Assert.Single(viewModel.Rows);
        row.RequestLoanRateChangeCommand.Execute(null);
        Assert.True(row.IsLoanRateEditorVisible);
        row.LoanNewAnnualRateText = "6.75";
        row.SelectedLoanRateChangeStrategy = row.LoanRateChangeStrategies[1];
        row.LoanActionDate = new DateTimeOffset(new DateTime(2026, 7, 19));
        row.LoanRateReasonText = "Lender reset";
        await row.ConfirmLoanRateChangeCommand.ExecuteAsync(null);

        Assert.Equal(6.75m, proxy.RateChange?.NewAnnualInterestRate);
        Assert.Equal(LoanRateChangeStrategy.KeepTenure, proxy.RateChange?.Strategy);
        Assert.Equal("Lender reset", proxy.RateChange?.Reason);
    }

    [Fact]
    public async Task LoanRow_ConfirmsExternalSettlementAndReopensOnlyThatClosureKind()
    {
        var plan = DispatchProxy.Create<IPhaseOnePlanService, PlanServiceProxy>();
        var planProxy = (PlanServiceProxy)(object)plan;
        planProxy.LifecycleFeatureId = FeatureIds.Emis;
        var servicing = DispatchProxy.Create<ILoanEmiServicingService, LoanEmiServicingServiceProxy>();
        var viewModel = new FinanceFeatureViewModel(
            FeatureIds.Emis,
            null!,
            plan,
            null!,
            _work,
            loanEmiServicingService: servicing);

        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanCloseLoanExternally);
        row.RequestLoanExternalClosureCommand.Execute(null);
        Assert.True(row.IsLoanClosureConfirmationVisible);
        row.LoanActionDate = new DateTimeOffset(new DateTime(2026, 7, 19));
        row.LoanClosureReasonText = "Settlement confirmed by lender";
        await row.ConfirmLoanExternalClosureCommand.ExecuteAsync(null);

        var proxy = (LoanEmiServicingServiceProxy)(object)servicing;
        Assert.Equal("Settlement confirmed by lender", proxy.ExternalClosure?.Reason);
        Assert.Contains("No payment", viewModel.Status, StringComparison.Ordinal);

        planProxy.LoanClosureKind = LoanClosureKind.SettledExternally;
        await viewModel.RefreshCommand.ExecuteAsync(null);
        row = Assert.Single(viewModel.Rows);
        Assert.True(row.CanReopenLoan);
        Assert.False(row.CanResume);
        Assert.False(row.CanDelete);
        row.RequestLoanReopenCommand.Execute(null);
        Assert.True(row.IsLoanReopenConfirmationVisible);
        await row.ConfirmLoanReopenCommand.ExecuteAsync(null);
        Assert.Equal(1, proxy.ReopenCalls);
    }

    public class SetupServiceProxy : DispatchProxy
    {
        public int MutationCalls { get; private set; }
        public bool HasProfile { get; set; }
        public object? LastAddedInput { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPhaseOneSetupService.GetStatusAsync))
            {
                return Task.FromResult(new PhaseOneSetupStatusDto(
                    HasProfile,
                    HasProfile,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    SetupState.NotStarted));
            }

            if (targetMethod?.Name.StartsWith("Add", StringComparison.Ordinal) == true)
            {
                MutationCalls++;
                LastAddedInput = args?[0];
                return Task.CompletedTask;
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    public class PlanServiceProxy : DispatchProxy
    {
        public string? LifecycleFeatureId { get; set; }
        public string? AddFeatureId { get; set; }
        public bool ReturnOneTimeIncome { get; set; }
        public Guid LinkedAccountId { get; } = Guid.NewGuid();
        public int UpdateCalls { get; private set; }
        public int ArchiveCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public int ActiveStateCalls { get; private set; }
        public bool? LastRequestedActiveState { get; private set; }
        public Currency? UpdatedCurrency { get; private set; }
        public Guid? UpdatedAccountId { get; private set; }
        public Frequency? UpdatedIncomeFrequency { get; private set; }
        public decimal? UpdatedGrossAmount { get; private set; }
        public decimal? UpdatedTaxWithheldAmount { get; private set; }
        public InvestmentInstrumentType? UpdatedInvestmentInstrument { get; private set; }
        public SavingInstrumentType? UpdatedSavingInstrument { get; private set; }
        public decimal? UpdatedExpectedReturn { get; private set; }
        public object? LastAddedInput { get; private set; }
        public object? LastUpdatedInput { get; private set; }
        public int SkipCalls { get; private set; }
        public int UndoSkipCalls { get; private set; }
        public RecurringPlanKind? LastRecurringPlanKind { get; private set; }
        public bool HasSkippedHistory { get; private set; }
        public bool HasCancellation { get; private set; }
        public int CancelSubscriptionCalls { get; private set; }
        public int UndoSubscriptionCancellationCalls { get; private set; }
        public DateOnly? CancellationEffectiveDate { get; private set; }
        public DateOnly SubscriptionNextOccurrenceDate { get; set; } = new(2026, 10, 4);
        public DateOnly LoanNextDueDate { get; set; } = new(2026, 8, 9);
        public LoanClosureKind? LoanClosureKind { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetPlanSummaryAsync))
            {
                return Task.FromResult(new PlanSummaryDto(
                    0m,
                    0m,
                    0m,
                    0,
                    0,
                    0,
                    [],
                    IsCurrencyComplete: LifecycleFeatureId is not null || AddFeatureId is not null || ReturnOneTimeIncome,
                    MissingExchangeRates: LifecycleFeatureId is null && AddFeatureId is null && !ReturnOneTimeIncome
                        ? [Currency.EUR]
                        : []));
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetIncomeSourcesAsync))
            {
                if (ReturnOneTimeIncome)
                {
                    return Task.FromResult<IReadOnlyList<IncomeSourceDto>>([
                        new(
                            Guid.NewGuid(),
                            "Project payment",
                            50_000m,
                            Currency.INR,
                            Frequency.OneTime,
                            true,
                            CreditAccountName: "Salary account",
                            EveryNMonths: 0,
                            StartDate: new DateOnly(2026, 7, 19),
                            AmountInInr: 50_000m,
                            MonthlyAmountInInr: 0m),
                    ]);
                }

                if (AddFeatureId == FeatureIds.Income)
                    return Task.FromResult<IReadOnlyList<IncomeSourceDto>>([]);

                if (LifecycleFeatureId == FeatureIds.Income)
                {
                    return Task.FromResult<IReadOnlyList<IncomeSourceDto>>([
                        new(
                            Guid.NewGuid(),
                            "Consulting",
                            200m,
                            Currency.EUR,
                            Frequency.Weekly,
                            true,
                            CreditAccountName: "Linked account",
                            EveryNMonths: 1,
                            StartDate: new DateOnly(2026, 7, 1),
                            CreditAccountId: LinkedAccountId,
                            ExpectedDayOfMonth: 10,
                            GrossAmount: 260m,
                            TaxWithheldAmount: 10m),
                    ]);
                }

                return Task.FromResult<IReadOnlyList<IncomeSourceDto>>([
                    new(
                        Guid.NewGuid(),
                        "Foreign income",
                        10m,
                        Currency.EUR,
                        Frequency.Monthly,
                        true,
                        MonthlyAmountInInr: 0m,
                        HasExchangeRate: false),
                ]);
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetLoanEmisAsync))
            {
                if (LifecycleFeatureId == FeatureIds.Emis)
                {
                    return Task.FromResult<IReadOnlyList<LoanEmiDto>>([
                        new(
                            Guid.NewGuid(),
                            "Home loan",
                            LoanClosureKind.HasValue ? 0m : 90_000m,
                            LoanClosureKind.HasValue ? 0m : 200m,
                            LoanClosureKind.HasValue ? 0 : 48,
                            9,
                            Currency.EUR,
                            !LoanClosureKind.HasValue,
                            "Linked account",
                            new DateOnly(2026, 1, 9),
                            new DateOnly(2030, 1, 9),
                            LoanClosureKind.HasValue ? null : LoanNextDueDate,
                            AnnualInterestRate: 7.25m,
                            DebitAccountId: LinkedAccountId,
                            SkipStatus: SkipStatus(),
                            PrincipalAmount: 100_000m,
                            OriginalTenureMonths: 60,
                            ClosureDate: LoanClosureKind.HasValue ? new DateOnly(2026, 7, 19) : null,
                            ClosureKind: LoanClosureKind,
                            ClosureReason: LoanClosureKind.HasValue ? "Settled outside app" : null,
                            ServicingHistory: LoanClosureKind.HasValue
                                ? [ClosedLoanEvent()]
                                : [],
                            Amortization: LoanClosureKind.HasValue
                                ? null
                                : new LoanAmortizationSummaryDto(
                                    48,
                                    15_000m,
                                    0m,
                                    true,
                                    new DateOnly(2030, 7, 9))),
                    ]);
                }

                return Task.FromResult<IReadOnlyList<LoanEmiDto>>([]);
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetSubscriptionsAsync))
            {
                if (LifecycleFeatureId == FeatureIds.Subscriptions)
                {
                    return Task.FromResult<IReadOnlyList<SubscriptionDto>>([
                        new(
                            Guid.NewGuid(),
                            "Workspace",
                            "software",
                            200m,
                            Currency.EUR,
                            Frequency.Quarterly,
                            new DateOnly(2026, 10, 4),
                            true,
                            true,
                            "Linked account",
                            3,
                            new DateOnly(2026, 1, 4),
                            new DateOnly(2027, 1, 4),
                            NextOccurrenceDate: SubscriptionNextOccurrenceDate,
                            DebitAccountId: LinkedAccountId,
                            SkipStatus: SkipStatus(),
                            TrialEndDate: new DateOnly(2026, 1, 18),
                            TrialStatus: SubscriptionTrialStatus.Ended,
                            IsAutoRenewing: false,
                            CancellationEffectiveDate: HasCancellation ? new DateOnly(2026, 10, 4) : null,
                            CancellationReason: HasCancellation ? "Canceled at renewal by user." : null,
                            CancellationRequestedAtUtc: HasCancellation ? new DateTime(2026, 7, 19, 10, 0, 0, DateTimeKind.Utc) : null,
                            PriceHistory:
                            [
                                new SubscriptionPriceChangeDto(
                                    Guid.NewGuid(),
                                    null,
                                    null,
                                    200m,
                                    Currency.EUR,
                                    new DateOnly(2026, 1, 4),
                                    "Initial recorded subscription price.",
                                    true,
                                    new DateTime(2026, 1, 4, 10, 0, 0, DateTimeKind.Utc)),
                            ]),
                    ]);
                }

                return Task.FromResult<IReadOnlyList<SubscriptionDto>>([]);
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetRecurringExpensesAsync))
            {
                if (LifecycleFeatureId == FeatureIds.RecurringExpenses)
                {
                    return Task.FromResult<IReadOnlyList<RecurringExpenseDto>>([
                        new(
                            Guid.NewGuid(),
                            "Insurance",
                            "protection",
                            200m,
                            Currency.EUR,
                            Frequency.HalfYearly,
                            14,
                            true,
                            "Linked account",
                            6,
                            new DateOnly(2026, 1, 14),
                            new DateOnly(2028, 1, 14),
                            NextOccurrenceDate: new DateOnly(2026, 7, 14),
                            DebitAccountId: LinkedAccountId,
                            SkipStatus: SkipStatus()),
                    ]);
                }

                return Task.FromResult<IReadOnlyList<RecurringExpenseDto>>([]);
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetGoalsAsync))
                return Task.FromResult<IReadOnlyList<GoalProgressDto>>([]);

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetRecurringInvestmentsAsync))
            {
                if (AddFeatureId == FeatureIds.RecurringInvestments)
                    return Task.FromResult<IReadOnlyList<RecurringInvestmentDto>>([]);

                return Task.FromResult<IReadOnlyList<RecurringInvestmentDto>>([
                    new(
                        Guid.NewGuid(),
                        "Index plan",
                        "index fund",
                        200m,
                        Currency.EUR,
                        1,
                        "Linked account",
                        new DateOnly(2026, 7, 1),
                        null,
                        true,
                        0m,
                        0m,
                        DebitAccountId: LinkedAccountId,
                        NextOccurrenceDate: new DateOnly(2026, 7, 1),
                        InstrumentType: InvestmentInstrumentType.MutualFund,
                        InstrumentName: "Broad index fund",
                        ExpectedAnnualReturnPercent: 7.5m,
                        Projection: new ContributionProjectionDto(24_000m, 30_000m, 120, "recurring-contribution-v1"),
                        ContributionStatus: new RecurringContributionStatusDto(2, 400m, new DateOnly(2026, 6, 1), new DateOnly(2026, 7, 1)),
                        SkipStatus: SkipStatus()),
                ]);
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.GetRecurringSavingsAsync))
            {
                if (AddFeatureId == FeatureIds.RecurringSavings)
                    return Task.FromResult<IReadOnlyList<RecurringSavingDto>>([]);

                return Task.FromResult<IReadOnlyList<RecurringSavingDto>>([
                    new(
                        Guid.NewGuid(),
                        "Reserve plan",
                        200m,
                        Currency.EUR,
                        1,
                        "Linked account",
                        new DateOnly(2026, 7, 1),
                        null,
                        true,
                        0m,
                        0m,
                        BankAccountId: LinkedAccountId,
                        NextOccurrenceDate: new DateOnly(2026, 7, 1),
                        InstrumentType: SavingInstrumentType.CashReserve,
                        ExpectedAnnualReturnPercent: 4m,
                        Projection: new ContributionProjectionDto(24_000m, 27_000m, 120, "recurring-contribution-v1"),
                        ContributionStatus: new RecurringContributionStatusDto(2, 400m, new DateOnly(2026, 6, 1), new DateOnly(2026, 7, 1)),
                        SkipStatus: SkipStatus()),
                ]);
            }

            if (targetMethod?.Name.StartsWith("Add", StringComparison.Ordinal) == true)
            {
                LastAddedInput = args?[0];
                return Task.CompletedTask;
            }

            if (targetMethod?.Name.StartsWith("Update", StringComparison.Ordinal) == true)
            {
                UpdateCalls++;
                LastUpdatedInput = args?[1];
                switch (args?[1])
                {
                    case IncomeSourceSetupDto income:
                        UpdatedCurrency = income.Currency;
                        UpdatedAccountId = income.CreditAccountId;
                        UpdatedIncomeFrequency = income.Frequency;
                        UpdatedGrossAmount = income.GrossAmount;
                        UpdatedTaxWithheldAmount = income.TaxWithheldAmount;
                        break;
                    case RecurringInvestmentSetupDto investment:
                        UpdatedCurrency = investment.Currency;
                        UpdatedAccountId = investment.DebitAccountId;
                        UpdatedInvestmentInstrument = investment.InstrumentType;
                        UpdatedExpectedReturn = investment.ExpectedAnnualReturnPercent;
                        break;
                    case RecurringSavingSetupDto saving:
                        UpdatedCurrency = saving.Currency;
                        UpdatedAccountId = saving.BankAccountId;
                        UpdatedSavingInstrument = saving.InstrumentType;
                        UpdatedExpectedReturn = saving.ExpectedAnnualReturnPercent;
                        break;
                    case SubscriptionSetupDto subscription:
                        UpdatedCurrency = subscription.Currency;
                        UpdatedAccountId = subscription.DebitAccountId;
                        break;
                    case LoanEmiSetupDto loan:
                        UpdatedCurrency = loan.Currency;
                        UpdatedAccountId = loan.DebitAccountId;
                        break;
                    case RecurringExpenseSetupDto expense:
                        UpdatedCurrency = expense.Currency;
                        UpdatedAccountId = expense.DebitAccountId;
                        break;
                }

                return Task.CompletedTask;
            }

            if (targetMethod?.Name.StartsWith("SetRecurring", StringComparison.Ordinal) == true)
            {
                ActiveStateCalls++;
                LastRequestedActiveState = (bool?)args?[1];
                return Task.CompletedTask;
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.SkipNextOccurrenceAsync))
            {
                SkipCalls++;
                LastRecurringPlanKind = (RecurringPlanKind?)args?[0];
                HasSkippedHistory = true;
                return Task.CompletedTask;
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.UndoLatestSkippedOccurrenceAsync))
            {
                UndoSkipCalls++;
                LastRecurringPlanKind = (RecurringPlanKind?)args?[0];
                HasSkippedHistory = false;
                return Task.CompletedTask;
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.CancelSubscriptionAsync))
            {
                CancelSubscriptionCalls++;
                HasCancellation = true;
                CancellationEffectiveDate = ((SubscriptionCancellationDto?)args?[1])?.EffectiveDate;
                return Task.CompletedTask;
            }

            if (targetMethod?.Name == nameof(IPhaseOnePlanService.UndoSubscriptionCancellationAsync))
            {
                UndoSubscriptionCancellationCalls++;
                HasCancellation = false;
                CancellationEffectiveDate = null;
                return Task.CompletedTask;
            }

            if (targetMethod?.Name.StartsWith("Archive", StringComparison.Ordinal) == true)
            {
                ArchiveCalls++;
                return Task.CompletedTask;
            }

            if (targetMethod?.Name.StartsWith("Delete", StringComparison.Ordinal) == true)
            {
                DeleteCalls++;
                return Task.CompletedTask;
            }

            throw new NotSupportedException(targetMethod?.Name);
        }

        private RecurringOccurrenceSkipStatusDto SkipStatus()
            => new(HasSkippedHistory ? 1 : 0, HasSkippedHistory ? new DateOnly(2026, 7, 1) : null);

        private LoanEmiServicingEventDto ClosedLoanEvent()
            => new(
                Guid.NewGuid(),
                null,
                LoanEmiEventType.ClosedExternally,
                new DateOnly(2026, 7, 19),
                null,
                null,
                null,
                null,
                null,
                90_000m,
                0m,
                7.25m,
                7.25m,
                200m,
                0m,
                48,
                0,
                "Settled outside app",
                DateTime.UtcNow);
    }

    public class ContributionServiceProxy : DispatchProxy
    {
        public int RecordInvestmentCalls { get; private set; }
        public DateOnly? OccurrenceDate { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IRecurringContributionService.RecordInvestmentAsync))
            {
                RecordInvestmentCalls++;
                OccurrenceDate = (DateOnly?)args?[1];
                return Task.FromResult(Guid.NewGuid());
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    public class SubscriptionRenewalServiceProxy : DispatchProxy
    {
        public int RecordCalls { get; private set; }
        public DateOnly? OccurrenceDate { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(ISubscriptionRenewalService.RecordAsync))
            {
                RecordCalls++;
                OccurrenceDate = (DateOnly?)args?[1];
                return Task.FromResult(Guid.NewGuid());
            }

            if (targetMethod?.Name == nameof(ISubscriptionRenewalService.GetHistoryAsync))
                return Task.FromResult<IReadOnlyList<SubscriptionRenewalDto>>([]);

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    public class LoanEmiServicingServiceProxy : DispatchProxy
    {
        public int ScheduledPaymentCalls { get; private set; }
        public int ReopenCalls { get; private set; }
        public DateOnly? OccurrenceDate { get; private set; }
        public LoanPrepaymentDto? Prepayment { get; private set; }
        public LoanRateChangeDto? RateChange { get; private set; }
        public LoanExternalClosureDto? ExternalClosure { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.RecordScheduledPaymentAsync))
            {
                ScheduledPaymentCalls++;
                OccurrenceDate = (DateOnly?)args?[1];
                return Task.FromResult(Guid.NewGuid());
            }
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.RecordPrepaymentAsync))
            {
                Prepayment = (LoanPrepaymentDto?)args?[1];
                return Task.FromResult(Guid.NewGuid());
            }
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.ChangeRateAsync))
            {
                RateChange = (LoanRateChangeDto?)args?[1];
                return Task.FromResult(Guid.NewGuid());
            }
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.CloseExternallyAsync))
            {
                ExternalClosure = (LoanExternalClosureDto?)args?[1];
                return Task.FromResult(Guid.NewGuid());
            }
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.ReopenExternalClosureAsync))
            {
                ReopenCalls++;
                return Task.FromResult(Guid.NewGuid());
            }
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.GetHistoryAsync))
                return Task.FromResult<IReadOnlyList<LoanEmiServicingEventDto>>([]);
            if (targetMethod?.Name == nameof(ILoanEmiServicingService.GetAmortizationAsync))
                return Task.FromResult<LoanAmortizationDto?>(null);
            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    public class AccountServiceProxy : DispatchProxy
    {
        public Guid AccountId { get; } = Guid.NewGuid();
        public Guid SourceAccountId { get; } = Guid.NewGuid();
        public bool HasActiveAccount { get; set; } = true;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IAccountService.GetAllAsync))
            {
                IReadOnlyList<AccountSummaryDto> accounts = HasActiveAccount
                    ? [
                        new(
                            AccountId,
                            "Euro account",
                            AccountType.Savings,
                            Currency.EUR,
                            1000m,
                            null,
                            false,
                            0),
                        new(
                            SourceAccountId,
                            "Euro source",
                            AccountType.Savings,
                            Currency.EUR,
                            500m,
                            null,
                            false,
                            1),
                    ]
                    : [];
                return Task.FromResult(accounts);
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }
}


// Real retaining-root correspondence only; no release, reset, queue or synthetic producer.
internal static class OriginalActionCustodyAssertions
{
    internal static void Rooted<T>(FormRecoveryActions<T>.OriginalWork? actual,
        Innvt.Framework.Core.Recovery.FormRecoverySession<T>.OriginalAction action,
        Task fullTask, Task bodyTask, OriginalActionFullTaskObserver observer) where T : class
    {
        Assert.NotNull(actual); var custody = actual!;
        Assert.True(custody.HasOriginalCustody);
        Assert.Same(action, custody.ActionFrame);
        Assert.Same(action.OriginalReceiver, custody.ActionReceiver);
        Assert.Same(action.Captured.ImmutablePayload.ImmutableRawInput, custody.ActionRaw);
        Assert.NotNull(custody.ActionSession);
        Assert.Same(action.Captured.OriginalSession, custody.ActionSession!.Current.OriginalSession);
        Assert.Same(fullTask, custody.ActionFullTask); Assert.Same(fullTask, action.ActualFullTask);
        Assert.Same(bodyTask, custody.ActionBodyTask); Assert.Same(observer, custody.ActionObserver);
        OriginalTaskObservationAssertions.AssertBinding(fullTask, observer);
        Assert.NotSame(bodyTask, observer.ActualObserverTask);
        Assert.NotSame(bodyTask, observer.ActualObserverBodyTask);
    }
}
