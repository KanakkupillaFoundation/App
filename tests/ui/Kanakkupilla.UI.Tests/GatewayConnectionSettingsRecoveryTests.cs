using System.Text;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed partial class GatewayConnectionSettingsTests
{
    [Theory]
    [InlineData("held")]
    [InlineData("keep")]
    [InlineData("history-refuse")]
    public async Task GatewayOwned37_DraftCloseAndKeepPreserveCurrentSecretAndConditionalAuthority(string scenario)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var time = new LiveRateTimeProvider();
            var connection = new Connection { Status = Loaded() }; var navigation = new Navigation(); var local = new LocalData();
            var state = new Kanakkupilla.UI.Services.AppLockState(time); state.Configure(false);
            var lifetime = new Kanakkupilla.UI.Services.GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new RecoveryTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, work: work,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope)
            { ServiceAddressDraft = "https://unfinished-gateway.invalid", AccessTokenDraft = "current unfinished token", ConsentDraft = true };
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry; // Genuine cached-only activation.
                Assert.Equal(0, connection.LoadCalls + connection.SaveCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls);
                var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
                Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, reader)); var current = view.CaptureRawRecoveryInput();
                await NextThreeOwnedDraft.ObserveAsync(view.DraftRecovery, stores.Binding<GatewayFormRawInput>(FormRecoveryKind.Gateway), current,
                    () => view.AccessTokenDraft, raw => Assert.Equal(current, raw), scenario, scope);
                var encoded = stores.Codec<GatewayFormRawInput>(FormRecoveryKind.Gateway).Encode(new FormRecoveryPayload<GatewayFormRawInput>(current, 1, 0, []));
                var text = Encoding.UTF8.GetString(encoded); Assert.DoesNotContain("current unfinished token", text); Assert.DoesNotContain("unfinished-gateway.invalid", text);
                Assert.Equal(0, connection.LoadCalls + connection.SaveCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                try { lifetime.Dispose(); } catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, retained, work: work);
            }
        });
    }

    [Fact]
    public async Task GatewayOriginal53_PendingCachedProjectionFailureRetainsExactOutcomeAndPreventsCleanRetirement()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var connection = new Connection { Status = Loaded() }; var navigation = new Navigation();
            var local = new LocalData(); var state = new Kanakkupilla.UI.Services.AppLockState(time); state.Configure(false);
            var lifetime = new Kanakkupilla.UI.Services.GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var localization = new NextThreeProjectionLocalization();
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, localization: localization,
                work: capturedWork, timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var child = NewCompletion(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new ApplicationException("actual pending Gateway cached formatter failure"); var armed = false; var failed = false;
            localization.Read = (_, fallback) => { if (armed && !failed) { failed = true; throw failure; } return fallback; };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (e.PropertyName == nameof(view.IsBusy) && !view.IsBusy) armed = true; };
            var returned = Connected(); var reader = new object(); GatewayConnectionSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null; var retained = new List<Task?>(); Task? command = null; Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                connection.Save = (_, _, _, _) => { entered.TrySetResult(); return child.Task; };
                view.ServiceAddressDraft = "https://synthetic-gateway.invalid"; view.AccessTokenDraft = "synthetic-gateway-token-00000001"; view.ConsentDraft = true;
                view.PropertyChanged += changed; command = view.SaveConnectionCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                Assert.True(view.IsBusy); connection.Publish(); Assert.False(armed); child.TrySetResult(returned);
                var commandFailure = await Record.ExceptionAsync(() => command); if (commandFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(commandFailure, failure);
                var finalFailure = await Record.ExceptionAsync(() => custody.ActionFinalizationTask!); if (finalFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(finalFailure, failure);
                Assert.True(failed); Assert.Same(failure, custody.ActionFrame!.FirstFailure);
                Assert.Same(child.Task, custody.ActionDomainTask); Assert.Same(returned, custody.ActionDomainReturnedValue); Assert.Null(custody.ActionDomainFailure);
                var original = Assert.IsType<GatewayConnectionSettingsViewModel.OriginalProviderAction>(custody.ActionReceiver);
                Assert.True(original.ActualChildReturnObserved); Assert.Same(returned, original.ActualReturnedStatus);
                Assert.Equal(1, connection.SaveCalls); Assert.Equal(0, connection.LoadCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls);
                Assert.Null(custody.ActionRetirementReceipt);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; localization.Read = null; child.TrySetResult(returned);
                retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, child.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure); }
                catch (Exception error) { first = error; }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); Assert.Null(custody!.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { lifetime.Dispose(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GatewayOwned37_ActualUiSlotZeroValuePrecedesCommonObservationAndCleanCut(bool nullReturn)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var connection = new Connection { Status = Loaded() }; var navigation = new Navigation();
            var local = new LocalData(); var state = new Kanakkupilla.UI.Services.AppLockState(time); state.Configure(false);
            var lifetime = new Kanakkupilla.UI.Services.GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var child = NewCompletion(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var returned = nullReturn ? null : Connected(); connection.Save = (_, _, _, _) => { entered.TrySetResult(); return child.Task; };
            var reader = new object(); GatewayConnectionSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null; var returnAttempted = false;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                view.ServiceAddressDraft = "https://synthetic-original-gateway.invalid"; view.AccessTokenDraft = "synthetic-original-token-0000001"; view.ConsentDraft = true;
                command = view.SaveConnectionCommand.ExecuteAsync(null); retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                Assert.Same(child.Task, custody.ActionDomainTask); child.TrySetResult(returned!); await command;
                var actualUi = Assert.IsAssignableFrom<Task<Kanakkupilla.Application.DTOs.GatewayConnectionStatusDto?>>(custody.ActionBodyTask);
                retained.Add(actualUi); var actualUiValue = await actualUi; await custody.ActionFinalizationTask!;
                Assert.True(custody.ActionUiReturnObserved); Assert.Same(actualUiValue, custody.ActionUiReturnedValue);
                Assert.Same(returned, custody.ActionDomainReturnedValue); Assert.Same(returned, actualUiValue);
                var original = Assert.IsType<GatewayConnectionSettingsViewModel.OriginalProviderAction>(custody.ActionReceiver);
                Assert.True(original.PrimaryInvocationEntered); Assert.True(original.ActualChildReturnObserved); Assert.Same(returned, original.ActualReturnedStatus);
                Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames); // An initial wrong null slot0 value would conflict on nonnull return.
                Assert.Equal(1, connection.SaveCalls); Assert.Equal(0, connection.LoadCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls + connection.LegacyCalls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                child.TrySetResult(returned!); retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, child.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { lifetime.Dispose(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GatewayOwned37_NormalBeforePrimaryUsesActualNullableUiReturnAndExactReaderRelease(bool changedNotice)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var connection = new Connection { Status = Loaded() }; var navigation = new Navigation();
            var local = new LocalData(); var state = new Kanakkupilla.UI.Services.AppLockState(time); state.Configure(false);
            var lifetime = new Kanakkupilla.UI.Services.GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var reader = new object(); GatewayConnectionSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null; var fired = false; var returnAttempted = false;
            void Supersede()
            {
                if (fired) return; fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                retained.AddRange(NextThreeOriginalTasks.Handles(custody)); lifetime.OnBackgrounded();
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            { if (!changedNotice && e.PropertyName == nameof(view.IsBusy) && !view.IsBusy) Supersede(); };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (changedNotice && e.PropertyName == nameof(view.IsBusy) && view.IsBusy) Supersede(); };
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                view.ServiceAddressDraft = "https://synthetic-original-gateway.invalid"; view.AccessTokenDraft = "synthetic-original-token-0000001"; view.ConsentDraft = true;
                view.PropertyChanging += changing; view.PropertyChanged += changed;
                command = view.SaveConnectionCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.True(fired); Assert.NotNull(custody);
                var body = Assert.IsAssignableFrom<Task<Kanakkupilla.Application.DTOs.GatewayConnectionStatusDto?>>(custody!.ActionBodyTask); retained.Add(body);
                Assert.Null(await body); await custody.ActionFinalizationTask!;
                Assert.NotSame(custody.ActionDecisionTask, body); Assert.True(custody.ActionUiReturnObserved); Assert.Null(custody.ActionUiReturnedValue);
                var original = Assert.IsType<GatewayConnectionSettingsViewModel.OriginalProviderAction>(custody.ActionReceiver);
                Assert.False(original.PrimaryInvocationEntered); Assert.False(original.ActualChildReturnObserved);
                Assert.Null(custody.ActionDomainTask); Assert.True(custody.ActionPostludeReturnsJoined); Assert.True(custody.ActionTailReturnsJoined);
                Assert.Equal(0, connection.LoadCalls + connection.SaveCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.Null(custody.ActionRetirementReceipt);
                returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames); Assert.False(original.ActualChildReturnObserved);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; view.PropertyChanged -= changed; retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                retained.AddRange([command, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { lifetime.Dispose(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("load", 3, "value")]
    [InlineData("save", 5, "value")]
    [InlineData("disable", 5, "value")]
    [InlineData("forget", 3, "value")]
    [InlineData("check", 16, "value")]
    [InlineData("save", 5, "null")]
    [InlineData("save", 5, "fault")]
    public async Task GatewayOwned37_DeadlineLeavesOriginalChildFullAndActualTailHeld(string kind, int seconds, string outcome)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var time = new LiveRateTimeProvider(); var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var capturedWork = new NextThreeWorkCapture(work); var connection = new Connection { Status = Loaded() };
            var navigation = new Navigation(); var local = new LocalData();
            var state = new Kanakkupilla.UI.Services.AppLockState(time); state.Configure(false);
            var lifetime = new Kanakkupilla.UI.Services.GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var child = NewCompletion(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<Kanakkupilla.Application.DTOs.GatewayConnectionStatusDto> Provider() { entered.TrySetResult(); return child.Task; }
            var failure = new ApplicationException("original held Gateway child failed");
            var reader = new object(); GatewayConnectionSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialTail) { retained.Add(initialTail); await initialTail; }
                Assert.Equal(0, connection.LoadCalls); // Navigation retains cached-only semantics.
                connection.Load = _ => Provider(); connection.Save = (_, _, _, _) => Provider(); connection.Check = _ => Provider();
                connection.Disable = _ => Provider(); connection.Forget = _ => Provider();
                view.ServiceAddressDraft = kind == "check" ? string.Empty : "https://synthetic-private-gateway.invalid";
                view.AccessTokenDraft = kind == "check" ? string.Empty : "synthetic-private-gateway-token1"; view.ConsentDraft = true;
                command = kind switch
                {
                    "load" => view.LoadConnectionCommand.ExecuteAsync(null),
                    "save" => view.SaveConnectionCommand.ExecuteAsync(null),
                    "disable" => view.DisableConnectionCommand.ExecuteAsync(null),
                    "forget" => view.ForgetConnectionCommand.ExecuteAsync(null),
                    _ => view.CheckConnectionCommand.ExecuteAsync(null),
                };
                retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                Assert.Same(child.Task, custody.ActionDomainTask); Assert.NotSame(command, custody.ActionFullTask);
                Assert.Same(view.LastOriginalRecoveryFinalizationTask, custody.ActionFinalizationTask);
                time.Advance(TimeSpan.FromSeconds(seconds)); time.FireObservationTimers(); await command;
                Assert.True(custody.ActionDecisionTask!.IsCompleted); Assert.False(child.Task.IsCompleted);
                Assert.False(custody.ActionFullTask!.IsCompleted); Assert.False(custody.ActionBodyTask!.IsCompleted);
                Assert.False(custody.ActionPostludeTask!.IsCompleted); Assert.False(custody.ActionCallerTask!.IsCompleted);
                Assert.False(custody.ActionTailTask!.IsCompleted); Assert.False(custody.ActionTailBodyTask!.IsCompleted);
                Assert.False(custody.ActionFinalizationTask!.IsCompleted); Assert.False(view.IsBusy);
                Assert.Contains(custody.ActionTailTask, capturedWork.Returned); Assert.Contains(custody.ActionTailBodyTask, capturedWork.Bodies);
                Assert.Equal(1, connection.LoadCalls + connection.SaveCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls);
                Assert.Equal(0, connection.LegacyCalls); Assert.Empty(view.AccessTokenDraft);
                var raw = System.Text.Json.JsonSerializer.Serialize(read!.Borrow.Snapshot.ImmutablePayload);
                Assert.DoesNotContain("synthetic-private-gateway", raw); Assert.Null(custody.ActionRetirementReceipt);
                if (outcome == "fault") child.TrySetException(failure); else child.TrySetResult(outcome == "null" ? null! : Connected());
                var finalFailure = await Record.ExceptionAsync(() => custody.ActionFinalizationTask!);
                if (outcome == "fault")
                {
                    if (finalFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(finalFailure, failure);
                    Assert.Same(failure, custody.ActionDomainFailure); Assert.Same(failure, custody.ActionFrame!.FirstFailure);
                }
                else
                {
                    Assert.Null(finalFailure); Assert.True(child.Task.IsCompletedSuccessfully);
                    Assert.Same(await child.Task, custody.ActionDomainReturnedValue); // Genuine null is a successful actual child return.
                }
                Assert.Null(custody.ActionRetirementReceipt); // The issued original reader is still held.
            }
            catch (Exception error) { first = error; }
            finally
            {
                child.TrySetResult(Connected()); retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                retained.AddRange([command, child.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure); }
                catch (Exception error) { first = error; }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                try { lifetime.Dispose(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("default")]
    [InlineData("locked")]
    [InlineData("busy")]
    [InlineData("closing")]
    public async Task GatewayFactoryDefaultExistingAndSnapshotPermission(string permission)
    {
        var factory = new GatewayFreshFactory();
        var work = permission == "closing" ? new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime() : null;
        var context = new Context(work: work, formRecoveryStores: permission == "default" ? null : factory);
        context.Connection.Status = Loaded();
        var tasks = new List<Task?>(); Exception? assertion = null;
        try
        {
            Assert.Throws<InvalidOperationException>(() => context.View.CaptureRawRecoverySnapshot());
            var entering = context.View.OnNavigatedToAsync(); tasks.Add(entering); await entering;
            var before = GatewayFactoryEntryCounts(context);
            if (permission == "locked") { context.LockState.Configure(true); context.LockState.Lock(); }
            if (permission == "busy") context.View.IsBusy = true;
            if (work is not null) tasks.Add(work.CloseAdmission());
            var first = context.View.CaptureRawRecoverySnapshot();
            var second = context.View.CaptureRawRecoverySnapshot();
            Assert.Same(first.OriginalSession, second.OriginalSession);
            Assert.Equal(first.InputVersion + 1, second.InputVersion);
            Assert.Equal(0, second.SubmissionVersion);
            Assert.Equal(context.View.CaptureRawRecoveryInput(), second.ImmutablePayload.ImmutableRawInput);
            GatewayAssertFlagsOnly(second.ImmutablePayload.ImmutableRawInput);
            Assert.Equal(before, GatewayFactoryEntryCounts(context));
            Assert.Null(context.View.CurrentOriginalAction); Assert.Null(context.View.LastOriginalActionCustody);
            Assert.Null(context.View.LastOriginalFullTaskObservation);
            Assert.Equal(permission == "default" ? 0 : 1, factory.Receivers.Count);
            if (permission != "default")
            {
                var receiver = Assert.Single(factory.Receivers);
                Assert.Equal(new FormRecoverySlot(FormRecoveryKind.Gateway, string.Empty), Assert.Single(receiver.Slots));
                var codec = receiver.Codec<GatewayFormRawInput>(FormRecoveryKind.Gateway);
                Assert.Equal(FormRecoveryKind.Gateway, codec.Kind); Assert.Equal(string.Empty, codec.Context);
                var encoded = codec.Encode(second.ImmutablePayload);
                Assert.Equal(second.ImmutablePayload.ImmutableRawInput, codec.Decode(encoded).ImmutableRawInput);
                Assert.Equal(encoded, codec.Encode(codec.Decode(encoded)));
                Assert.Equal(0, receiver.ReadStarts); Assert.Equal(0, receiver.ChangeReserves);
            }
        }
        catch (Exception failure) { assertion = failure; }
        finally { await FinishGatewayFactoryCaseAsync(context, work, assertion, tasks); }
    }

    [Theory]
    [InlineData(false, "departure")]
    [InlineData(true, "departure")]
    [InlineData(false, "newvisit")]
    [InlineData(true, "newvisit")]
    [InlineData(false, "nested")]
    [InlineData(true, "nested")]
    public async Task GatewayFactoryStaleSynchronousIntake(bool draft, string schedule)
    {
        var factory = new GatewayFreshFactory(); var context = new Context(formRecoveryStores: factory);
        context.Connection.Status = Loaded();
        var tasks = new List<Task?>(); Exception? assertion = null;
        FormRecoverySnapshot<GatewayFormRawInput>? nested = null;
        try
        {
            var entering = context.View.OnNavigatedToAsync(); tasks.Add(entering); await entering;
            context.View.ReconcileAfterLocalDataAction();
            var before = GatewayFactoryEntryCounts(context);
            var commands = context.View.DraftRecovery;
            factory.OnCreate = () =>
            {
                if (schedule != "nested")
                {
                    var departure = context.View.OnNavigatedFromAsync(); tasks.Add(departure);
                    Assert.True(departure.IsCompletedSuccessfully);
                }
                if (schedule == "newvisit")
                {
                    var reentry = context.View.OnNavigatedToAsync(); tasks.Add(reentry);
                    Assert.True(reentry.IsCompletedSuccessfully);
                }
                if (schedule != "departure") nested = context.View.CaptureRawRecoverySnapshot();
            };
            if (draft)
            {
                var read = commands.ReadCommand.ExecuteAsync(null); tasks.Add(read); await read;
                Assert.IsType<InvalidOperationException>(commands.FirstFailure);
                Assert.Null(commands.LastOriginalReservation); Assert.Null(commands.LastOriginalTask);
            }
            else Assert.Throws<InvalidOperationException>(() => context.View.CaptureRawRecoverySnapshot());
            Assert.Equal(before, GatewayFactoryEntryCounts(context));
            Assert.Null(context.View.CurrentOriginalAction); Assert.Null(context.View.LastOriginalActionCustody);
            Assert.All(factory.Receivers, receiver => { Assert.Equal(0, receiver.ReadStarts); Assert.Equal(0, receiver.ChangeReserves); });
            if (nested is not null)
            {
                var current = context.View.CaptureRawRecoverySnapshot(); // Explicit observation accepts once more.
                Assert.Same(nested.OriginalSession, current.OriginalSession);
                Assert.Equal(nested.InputVersion + 1, current.InputVersion);
                Assert.Equal(0, current.SubmissionVersion); Assert.Equal(2, factory.Receivers.Count);
                Assert.NotSame(factory.Receivers[0], factory.Receivers[1]);
                Assert.NotSame(factory.CreatedStores[0], factory.CreatedStores[1]);
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => context.View.CaptureRawRecoverySnapshot());
                Assert.Single(factory.Receivers);
                var reentry = context.View.OnNavigatedToAsync(); tasks.Add(reentry); await reentry;
                var retry = context.View.CaptureRawRecoverySnapshot();
                Assert.Equal(1, retry.InputVersion); Assert.Equal(2, factory.Receivers.Count);
            }
        }
        catch (Exception failure) { assertion = failure; }
        finally { await FinishGatewayFactoryCaseAsync(context, null, assertion, tasks); }
    }

    [Theory]
    [InlineData("consent")]
    [InlineData("recipient")]
    [InlineData("credential")]
    public async Task GatewayFactoryVisibleFlagsDrift(string field)
    {
        var factory = new GatewayFreshFactory(); var context = new Context(formRecoveryStores: factory);
        context.Connection.Status = Loaded();
        var tasks = new List<Task?>(); Exception? assertion = null;
        try
        {
            var entering = context.View.OnNavigatedToAsync(); tasks.Add(entering); await entering;
            context.View.ReconcileAfterLocalDataAction(); // Real public clearing seeds BOTH privacy flags true.
            var before = context.View.CaptureRawRecoveryInput();
            Assert.False(before.ConsentDraft); Assert.True(before.CredentialRequired);
            Assert.True(before.RecipientDraftWasPrivacyCleared); Assert.True(before.CredentialDraftWasPrivacyCleared);
            var entries = GatewayFactoryEntryCounts(context);
            factory.OnCreate = () =>
            {
                if (field == "consent") context.View.ConsentDraft = true;
                else if (field == "recipient") context.View.ServiceAddressDraft = "synthetic-private-recipient";
                else context.View.AccessTokenDraft = "synthetic-private-token";
            };
            Assert.Throws<InvalidOperationException>(() => context.View.CaptureRawRecoverySnapshot());
            var after = context.View.CaptureRawRecoveryInput();
            Assert.NotEqual(before, after); Assert.True(after.CredentialRequired);
            Assert.Equal(field == "consent", after.ConsentDraft);
            Assert.Equal(field != "recipient", after.RecipientDraftWasPrivacyCleared);
            Assert.Equal(field != "credential", after.CredentialDraftWasPrivacyCleared);
            var retry = context.View.CaptureRawRecoverySnapshot();
            Assert.Equal(2, factory.Receivers.Count); Assert.Equal(1, retry.InputVersion);
            Assert.Equal(after, retry.ImmutablePayload.ImmutableRawInput); Assert.Equal(0, retry.SubmissionVersion);
            GatewayAssertFlagsOnly(after);
            var bytes = factory.Receivers[1].Codec<GatewayFormRawInput>(FormRecoveryKind.Gateway).Encode(retry.ImmutablePayload);
            Assert.DoesNotContain("synthetic-private", Encoding.UTF8.GetString(bytes));
            Assert.Equal(entries, GatewayFactoryEntryCounts(context));
            Assert.Null(context.View.CurrentOriginalAction); Assert.Null(context.View.LastOriginalActionCustody);
        }
        catch (Exception failure) { assertion = failure; }
        finally { await FinishGatewayFactoryCaseAsync(context, null, assertion, tasks); }
    }

    [Theory]
    [InlineData(true, "departure")]
    [InlineData(false, "departure")]
    [InlineData(true, "nested")]
    [InlineData(false, "nested")]
    [InlineData(true, "consent")]
    [InlineData(false, "consent")]
    [InlineData(true, "busy")]
    [InlineData(false, "busy")]
    [InlineData(true, "locked")]
    [InlineData(false, "locked")]
    [InlineData(true, "generation")]
    [InlineData(false, "generation")]
    [InlineData(true, "factorythrow")]
    [InlineData(false, "factorythrow")]
    [InlineData(false, "closing")]
    public async Task GatewayFactoryActionRefusalSettlesObserverRoutes(bool withoutWork, string schedule)
    {
        var factory = new GatewayFreshFactory();
        var work = withoutWork ? null : new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var context = new Context(work: work, formRecoveryStores: factory); context.Connection.Status = Loaded();
        var expected = new IOException("original gateway factory failed");
        var tasks = new List<Task?>(); var verified = new HashSet<Task>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observer = null; FormRecoverySnapshot<GatewayFormRawInput>? nested = null;
        try
        {
            var entering = context.View.OnNavigatedToAsync(); tasks.Add(entering); await entering;
            context.View.ReconcileAfterLocalDataAction();
            var before = GatewayFactoryEntryCounts(context);
            factory.OnCreate = () =>
            {
                switch (schedule)
                {
                    case "departure":
                        var departure = context.View.OnNavigatedFromAsync(); tasks.Add(departure);
                        Assert.True(departure.IsCompletedSuccessfully); break;
                    case "nested": nested = context.View.CaptureRawRecoverySnapshot(); break;
                    case "consent": context.View.ConsentDraft = true; break;
                    case "busy": context.View.IsBusy = true; break;
                    case "locked": context.LockState.Configure(true); context.LockState.Lock(); break;
                    case "generation": context.LocalData.InvalidateLifecycle(); break;
                    case "factorythrow": throw expected;
                    case "closing": tasks.Add(work!.CloseAdmission()); break;
                }
            };
            var command = context.View.ForgetConnectionCommand.ExecuteAsync(null); tasks.Add(command);
            observer = context.View.LastOriginalFullTaskObservation;
            var failure = await Record.ExceptionAsync(() => command);
            if (schedule == "factorythrow") Assert.Same(expected, failure);
            else Assert.IsType<InvalidOperationException>(failure);
            verified.Add(command);
            Assert.NotNull(observer); await observer!.ActualObserverTask!;
            Assert.True(observer.ObserverEntered); Assert.NotNull(observer.ActualObserverBodyTask);
            Assert.Null(observer.ActualOriginalTask); Assert.Same(failure, observer.BeforeOriginalTaskFailure);
            Assert.False(observer.OriginalAwaitCompleted); Assert.False(observer.OriginalAwaitSucceeded);
            Assert.Null(context.View.CurrentOriginalAction); Assert.Null(context.View.LastOriginalActionCustody);
            Assert.Equal(before, GatewayFactoryEntryCounts(context));
            Assert.All(factory.Receivers, receiver => { Assert.Equal(0, receiver.ReadStarts); Assert.Equal(0, receiver.ChangeReserves); });
            if (schedule == "nested")
            {
                Assert.NotNull(nested); var current = context.View.CaptureRawRecoverySnapshot();
                Assert.Same(nested!.OriginalSession, current.OriginalSession);
                Assert.Equal(nested.InputVersion + 1, current.InputVersion); Assert.Equal(2, factory.Receivers.Count);
            }
            else if (schedule is "busy" or "locked" or "generation" or "closing")
            {
                // Flags-only memory intake succeeded; the distinct action permission then refused.
                var current = context.View.CaptureRawRecoverySnapshot();
                Assert.Equal(2, current.InputVersion); Assert.Single(factory.Receivers);
                Assert.Equal(0, current.SubmissionVersion);
            }
            else if (schedule == "factorythrow")
            {
                Assert.Single(factory.CreatedStores); Assert.Empty(factory.ReturnedStores);
                var retry = context.View.CaptureRawRecoverySnapshot();
                Assert.Equal(1, retry.InputVersion); Assert.Equal(2, factory.Receivers.Count);
            }
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            tasks.Add(observer?.ActualOriginalTask); tasks.Add(observer?.ActualObserverBodyTask); tasks.Add(observer?.ActualObserverTask);
            await FinishGatewayFactoryCaseAsync(context, work, assertion, tasks, verified);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GatewayFactoryRequestInvalidation(bool withoutWork)
    {
        var factory = new GatewayFreshFactory();
        var work = withoutWork ? null : new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var context = new Context(work: work, formRecoveryStores: factory); context.Connection.Status = Loaded();
        var tasks = new List<Task?>(); var verified = new HashSet<Task>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observer = null;
        try
        {
            var entering = context.View.OnNavigatedToAsync(); tasks.Add(entering); await entering;
            context.View.ReconcileAfterLocalDataAction();
            var before = context.View.CaptureRawRecoveryInput(); var entries = GatewayFactoryEntryCounts(context);
            factory.OnCreate = () => { context.View.ReconcileAfterLocalDataAction(); Assert.Equal(before, context.View.CaptureRawRecoveryInput()); };
            var command = context.View.ForgetConnectionCommand.ExecuteAsync(null); tasks.Add(command);
            observer = context.View.LastOriginalFullTaskObservation;
            var failure = await Record.ExceptionAsync(() => command);
            Assert.IsType<InvalidOperationException>(failure); verified.Add(command);
            Assert.NotNull(observer); await observer!.ActualObserverTask!;
            Assert.Null(observer.ActualOriginalTask); Assert.Same(failure, observer.BeforeOriginalTaskFailure);
            Assert.False(observer.OriginalAwaitCompleted); Assert.False(observer.OriginalAwaitSucceeded);
            Assert.Null(context.View.CurrentOriginalAction); Assert.Null(context.View.LastOriginalActionCustody);
            Assert.Equal(entries, GatewayFactoryEntryCounts(context));
            var current = context.View.CaptureRawRecoverySnapshot();
            Assert.Equal(before, current.ImmutablePayload.ImmutableRawInput);
            Assert.Equal(2, current.InputVersion); Assert.Single(factory.Receivers); Assert.Equal(0, current.SubmissionVersion);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            tasks.Add(observer?.ActualOriginalTask); tasks.Add(observer?.ActualObserverBodyTask); tasks.Add(observer?.ActualObserverTask);
            await FinishGatewayFactoryCaseAsync(context, work, assertion, tasks, verified);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task GatewayAcceptedFactoryActionOriginalGraph(bool withoutWork, bool fail)
    {
        var factory = new GatewayFreshFactory(); var time = new LiveRateTimeProvider();
        var work = withoutWork ? null : new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var context = new Context(time, work, formRecoveryStores: factory); context.Connection.Status = Loaded();
        var release = NewCompletion(); var returned = Connected(); var expected = new IOException("original held gateway child failed");
        var tasks = new List<Task?>(); var verified = new HashSet<Task>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observer = null;
        GatewayConnectionSettingsViewModel.OriginalProviderAction? original = null;
        FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
        try
        {
            var entering = context.View.OnNavigatedToAsync(); tasks.Add(entering); await entering;
            context.View.ReconcileAfterLocalDataAction();
            context.View.ServiceAddressDraft = "synthetic-private-recipient"; context.View.AccessTokenDraft = "synthetic-private-token";
            var raw = context.View.CaptureRawRecoveryInput(); var entries = GatewayFactoryEntryCounts(context);
            context.Connection.Forget = _ => release.Task;
            var command = context.View.ForgetConnectionCommand.ExecuteAsync(null); tasks.Add(command);
            observer = context.View.LastOriginalFullTaskObservation;
            original = context.View.CurrentOriginalAction; custody = context.View.LastOriginalActionCustody;
            Assert.NotNull(original); Assert.NotNull(custody); Assert.NotNull(observer);
            OriginalActionCustodyAssertions.Rooted(custody, original!.RecoveryAction!, original.ActualFullTask!, custody!.ActionBodyTask!, observer!);
            Assert.Same(original.Session, custody.ActionSession);
            Assert.Same(release.Task, Assert.Single(original.ActualProviderTasks));
            Assert.Equal(raw, original.RecoveryAction!.Captured.ImmutablePayload.ImmutableRawInput);
            Assert.Same(original.ActualFullTask, original.RecoveryAction.ActualFullTask);
            Assert.NotSame(command, original.ActualFullTask); Assert.NotSame(original.Observer.Task, original.ActualFullTask);
            if (withoutWork) Assert.Same(original.ActualFullTask, custody.ActionBodyTask);
            else Assert.NotSame(original.ActualFullTask, custody.ActionBodyTask);
            Assert.Single(factory.Receivers); GatewayAssertFlagsOnly(raw);
            var encoded = factory.Receivers[0].Codec<GatewayFormRawInput>(FormRecoveryKind.Gateway).Encode(original.RecoveryAction.Captured.ImmutablePayload);
            Assert.DoesNotContain("synthetic-private", Encoding.UTF8.GetString(encoded));
            time.Advance(TimeSpan.FromSeconds(3)); time.FireObservationTimers();
            await original.Observer.Task;
            Assert.False(release.Task.IsCompleted); Assert.False(original.ActualFullTask!.IsCompleted);
            Assert.False(custody.ActionBodyTask!.IsCompleted); Assert.False(observer!.OriginalAwaitCompleted);
            if (withoutWork) Assert.False(command.IsCompleted); else await command;
            if (fail) release.TrySetException(expected); else release.TrySetResult(returned);
            var failure = await Record.ExceptionAsync(() => original.ActualFullTask!);
            if (fail)
            {
                Assert.Same(expected, failure); Assert.Same(expected, original.FirstFailure);
                Assert.False(original.ActualChildReturnObserved); Assert.False(original.RecoveryAction.OriginalReturnObserved);
                verified.UnionWith([release.Task, original.ActualFullTask!, custody.ActionBodyTask!]);
            }
            else
            {
                Assert.Null(failure); Assert.True(original.ActualChildReturnObserved);
                Assert.Same(returned, original.ActualReturnedStatus); Assert.True(original.RecoveryAction.OriginalReturnObserved);
            }
            await command; await observer.ActualObserverTask!;
            Assert.True(observer.OriginalAwaitCompleted); Assert.Equal(!fail, observer.OriginalAwaitSucceeded);
            if (fail) Assert.Same(expected, observer.OriginalFailure); else Assert.Null(observer.OriginalFailure);
            Assert.Equal(entries.Load, context.Connection.LoadCalls); Assert.Equal(entries.Save, context.Connection.SaveCalls);
            Assert.Equal(entries.Check, context.Connection.CheckCalls); Assert.Equal(entries.Disable, context.Connection.DisableCalls);
            Assert.Equal(entries.Forget + 1, context.Connection.ForgetCalls); Assert.Equal(entries.Legacy, context.Connection.LegacyCalls);
            Assert.Equal(entries.Originals + 1, context.Connection.OriginalTasks.Count);
            Assert.True(custody.HasOriginalCustody); Assert.Equal(0, factory.Receivers[0].ChangeReserves);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            if (fail) release.TrySetException(expected); else release.TrySetResult(returned);
            tasks.Add(release.Task); tasks.Add(original?.ActualFullTask); tasks.Add(custody?.ActionBodyTask);
            tasks.Add(observer?.ActualOriginalTask); tasks.Add(observer?.ActualObserverBodyTask); tasks.Add(observer?.ActualObserverTask);
            await FinishGatewayFactoryCaseAsync(context, work, assertion, tasks, verified);
        }
    }

    private static (int Load, int Save, int Check, int Disable, int Forget, int Legacy, int Originals) GatewayFactoryEntryCounts(Context context)
        => (context.Connection.LoadCalls, context.Connection.SaveCalls, context.Connection.CheckCalls,
            context.Connection.DisableCalls, context.Connection.ForgetCalls, context.Connection.LegacyCalls, context.Connection.OriginalTasks.Count);

    private static void GatewayAssertFlagsOnly(GatewayFormRawInput raw)
    {
        Assert.True(raw.CredentialRequired);
        var encoded = System.Text.Json.JsonSerializer.Serialize(raw);
        Assert.DoesNotContain("synthetic-private", encoded);
        Assert.DoesNotContain("ServiceAddressDraft", encoded); Assert.DoesNotContain("AccessTokenDraft", encoded);
    }

    private static async Task FinishGatewayFactoryCaseAsync(Context context,
        Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime? work, Exception? assertion,
        IEnumerable<Task?> tasks, ISet<Task>? verified = null)
    {
        Task? departure = null;
        try { departure = context.View.OnNavigatedFromAsync(); }
        catch (Exception cleanup)
        { assertion = assertion is null ? cleanup : new AggregateException(assertion, cleanup); }
        await OriginalUiTaskSettlement.JoinAsync(assertion,
            tasks.Concat(context.Connection.OriginalTasks).Append(departure), verified, work: work, owner: context.Lifetime);
    }

    private sealed class GatewayFreshFactory : IFormRecoveryStoreFactory
    {
        public Action? OnCreate { get; set; }
        public List<RecoveryTestStores> Receivers { get; } = [];
        public List<object> CreatedStores { get; } = [];
        public List<object> ReturnedStores { get; } = [];
        public string CreateRecordIdentity() => Receivers[^1].CreateRecordIdentity();
        public IConditionalDocumentStore<FormRecoveryPayload<T>> Create<T>(FormRecoverySlot slot, IFormRecoveryPayloadCodec<T> codec) where T : class
        {
            var receiver = new RecoveryTestStores(); Receivers.Add(receiver);
            var store = receiver.Create(slot, codec); CreatedStores.Add(store); // Retain the real receiver/store before callback.
            var callback = OnCreate; OnCreate = null; callback?.Invoke();
            ReturnedStores.Add(store); return store;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GatewayActualActionRootSurvivesBoundedDecisionDepartureAndTerminalReturn(bool withoutWork, bool fail)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        var time = new LiveRateTimeProvider();
        var work = withoutWork ? null : new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var context = new Context(time, work); context.Connection.Status = Loaded();
        var release = NewCompletion(); var expected = new IOException("actual original gateway child failure");
        FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
        GatewayConnectionSettingsViewModel.OriginalProviderAction? original = null;
        Task? command = null, departure = null, entering = null;
        Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            await context.View.OnNavigatedToAsync(); context.Connection.Forget = _ => release.Task;
            command = context.View.ForgetConnectionCommand.ExecuteAsync(null);
            originalObservation = context.View.LastOriginalFullTaskObservation;
            custody = context.View.LastOriginalActionCustody;
            original = context.View.CurrentOriginalAction!; custody = context.View.LastOriginalActionCustody;
            Assert.False(context.View.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.RecoveryAction!, original.ActualFullTask!,
                custody!.ActionBodyTask!, originalObservation!);
            Assert.Same(original.Session, custody.ActionSession);
            Assert.Same(release.Task, Assert.Single(original.ActualProviderTasks));
            Assert.NotSame(original.Observer.Task, custody.ActionBodyTask);
            if (withoutWork) Assert.Same(original.ActualFullTask, custody.ActionBodyTask);
            else Assert.NotSame(original.ActualFullTask, custody.ActionBodyTask);
            time.Advance(TimeSpan.FromSeconds(3)); time.FireObservationTimers();
            await original.Observer.Task;
            Assert.False(original.ActualFullTask!.IsCompleted); Assert.False(custody.ActionBodyTask!.IsCompleted);
            if (withoutWork) Assert.False(command.IsCompleted); else await command;
            departure = context.View.OnNavigatedFromAsync(); await departure;
            Assert.Null(context.View.CurrentOriginalAction); Assert.True(custody.HasOriginalCustody);
            Assert.False(context.View.HasDraftRecoveryAdapter);
            entering = context.View.OnNavigatedToAsync(); await entering;
            var next = context.View.CaptureRawRecoverySnapshot();
            Assert.NotSame(original.RecoveryAction!.Captured.OriginalSession, next.OriginalSession);
            if (fail) release.TrySetException(expected); else release.TrySetResult(Connected());
            var actual = await Record.ExceptionAsync(() => original.ActualFullTask!);
            if (fail)
            {
                Assert.Same(expected, actual); Assert.Same(expected, original.FirstFailure);
                Assert.False(original.ActualChildReturnObserved);
                verified.UnionWith([release.Task, original.ActualFullTask!, custody.ActionBodyTask!]);
            }
            else { Assert.Null(actual); Assert.True(original.ActualChildReturnObserved); Assert.Equal(Connected(), original.ActualReturnedStatus); }
            await command;
            await originalObservation!.ActualObserverTask!;
            Assert.True(custody.HasOriginalCustody);
            var explicitCurrent = context.View.CaptureRawRecoverySnapshot();
            Assert.Same(next.OriginalSession, explicitCurrent.OriginalSession);
            Assert.Equal(next.InputVersion + 1, explicitCurrent.InputVersion);
            Assert.Equal(next.SubmissionVersion, explicitCurrent.SubmissionVersion);
            Assert.Null(context.View.CurrentOriginalAction); Assert.False(context.View.HasDraftRecoveryAdapter);
            Assert.Equal(1, context.Connection.ForgetCalls); Assert.Equal(0, context.Connection.CheckCalls);
            Assert.Equal(0, context.Connection.LoadCalls); Assert.Equal(0, context.Connection.LegacyCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? context.View.LastOriginalFullTaskObservation;
            if (fail) release.TrySetException(expected); else release.TrySetResult(Connected());
            await OriginalUiTaskSettlement.JoinAsync(assertion,
                [release.Task, command, original?.ActualFullTask, custody?.ActionBodyTask,
                 originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask,
                 departure, entering], verified, work: work, owner: context.Lifetime);
        }
    }

    [Fact]
    public async Task GatewaySingleSlotRefusalRetainsFullButNoProducedBodyOrProviderEntry()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: 1);
        var context = new Context(work: work); context.Connection.Status = Loaded();
        FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
        Task? command = null; Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            await context.View.OnNavigatedToAsync();
            command = context.View.ForgetConnectionCommand.ExecuteAsync(null);
            originalObservation = context.View.LastOriginalFullTaskObservation;
            custody = context.View.LastOriginalActionCustody; await command;
            var original = context.View.CurrentOriginalAction!; custody = context.View.LastOriginalActionCustody;
            Assert.NotNull(custody); Assert.True(custody!.HasOriginalCustody);
            Assert.False(context.View.HasDraftRecoveryAdapter); Assert.Null(custody.ActionBodyTask);
            Assert.Same(original, custody.ActionReceiver); Assert.Same(original.RecoveryAction, custody.ActionFrame);
            Assert.Same(original.Session, custody.ActionSession); Assert.Same(original.ActualFullTask, custody.ActionFullTask);
            Assert.NotNull(custody.ActionFullTask);
            var refusal = await Record.ExceptionAsync(() => custody.ActionFullTask!);
            Assert.NotNull(refusal); Assert.Same(refusal, original.FirstFailure);
            Assert.Same(refusal, custody.FirstCaughtActionFailure);
            Assert.Same(custody.ActionFullTask, custody.ActionObserver!.ActualOriginalTask);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
            Assert.Empty(original.ActualProviderTasks); Assert.False(original.ActualChildReturnObserved);
            Assert.Equal(0, context.Connection.ForgetCalls); Assert.Equal(0, context.Connection.LegacyCalls);
            verified.Add(custody.ActionFullTask!);
            await originalObservation!.ActualObserverTask!;
            Assert.True(custody.HasOriginalCustody); Assert.Null(custody.ActionBodyTask);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? context.View.LastOriginalFullTaskObservation;
            await OriginalUiTaskSettlement.JoinAsync(assertion,
                [command, custody?.ActionFullTask, custody?.ActionBodyTask,
                 originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask],
                verified, work: work, owner: context.Lifetime);
        }
    }

    [Fact]
    public async Task GatewayRealBusyPublicationFailureKeepsRootBeforeSupplementalReporting()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        var context = new Context(); context.Connection.Status = Loaded();
        var expected = new IOException("original actual busy callback failed");
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        { if (e.PropertyName == nameof(context.View.IsBusy) && context.View.IsBusy) throw expected; };
        GatewayConnectionSettingsViewModel.OriginalProviderAction? original = null;
        FormRecoveryActions<GatewayFormRawInput>.OriginalWork? custody = null;
        Task? command = null; Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            await context.View.OnNavigatedToAsync(); context.View.PropertyChanged += callback;
            command = context.View.ForgetConnectionCommand.ExecuteAsync(null);
            originalObservation = context.View.LastOriginalFullTaskObservation;
            custody = context.View.LastOriginalActionCustody; original = context.View.CurrentOriginalAction!;
            custody = context.View.LastOriginalActionCustody; await command;
            Assert.False(context.View.HasDraftRecoveryAdapter);
            Assert.Same(expected, await Record.ExceptionAsync(() => original.ActualFullTask!));
            OriginalActionCustodyAssertions.Rooted(custody, original.RecoveryAction!, original.ActualFullTask!,
                custody!.ActionBodyTask!, originalObservation!);
            Assert.Null(custody.FirstCaughtActionFailure); // The producer receiver caught this failure, not outer wiring.
            Assert.Same(expected, original.FirstFailure); Assert.Same(expected, custody.ActionFrame!.FirstFailure);
            Assert.Same(expected, custody.ActionObserver!.OriginalFailure);
            Assert.Same(original.ActualFullTask, custody.ActionBodyTask);
            Assert.Empty(original.ActualProviderTasks); Assert.Equal(0, context.Connection.ForgetCalls);
            Assert.False(original.ActualChildReturnObserved);
            verified.UnionWith([original.ActualFullTask!, custody.ActionBodyTask!]);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? context.View.LastOriginalFullTaskObservation;
            context.View.PropertyChanged -= callback;
            await OriginalUiTaskSettlement.JoinAsync(assertion,
                [command, original?.ActualFullTask, custody?.ActionBodyTask,
                 originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask],
                verified, owner: context.Lifetime);
        }
    }

    [Fact]
    public async Task Draft_notification_failure_on_departure_retains_first_error_and_still_clears_recipient_and_token()
    {
        var context = new Context(formRecoveryStores: new RecoveryTestStores());
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = "unfinished private recipient";
        context.View.AccessTokenDraft = "unfinished private token";
        var oldCommands = context.View.DraftRecovery;
        var original = new InvalidOperationException("original synthetic draft observer");
        System.ComponentModel.PropertyChangedEventHandler observer = (_, args) =>
        {
            if (args.PropertyName == nameof(context.View.DraftRecovery)) throw original;
        };
        context.View.PropertyChanged += observer;
        try
        {
            await context.View.OnNavigatedFromAsync();
            Assert.Empty(context.View.ServiceAddressDraft); Assert.Empty(context.View.AccessTokenDraft);
            Assert.True(context.View.CaptureRawRecoveryInput().RecipientDraftWasPrivacyCleared);
            Assert.True(context.View.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
            Assert.Same(original, context.View.FirstDraftPresentationFailure);
            Assert.Same(original, oldCommands.FirstFailure);
            Assert.Equal(0, context.Connection.LoadCalls); Assert.Equal(0, context.Connection.SaveCalls);
        }
        finally { context.View.PropertyChanged -= observer; }
    }

    [Fact]
    public async Task Gateway_thirteenth_slot_roundtrips_only_nonsecret_raw_and_resume_does_not_touch_live_secrets()
    {
        var stores = new RecoveryTestStores();
        var context = new Context(formRecoveryStores: stores);
        await context.View.OnNavigatedToAsync();
        try
        {
            context.View.CaptureRawRecoverySnapshot();
            var codec = stores.Codec<GatewayFormRawInput>(FormRecoveryKind.Gateway);
            var raw = new GatewayFormRawInput(true, true, true, true);
            var payload = FormRecoveryDraftTests.Payload(raw);
            var bytes = codec.Encode(payload);
            Assert.Equal(raw, codec.Decode(bytes).ImmutableRawInput);
            Assert.Equal(bytes, codec.Encode(codec.Decode(bytes)));
            Assert.Equal(FormRecoveryKind.Gateway, codec.Kind); Assert.Equal("", codec.Context);
            stores.Binding<GatewayFormRawInput>(FormRecoveryKind.Gateway).SetPayload(payload);
            var commands = context.View.DraftRecovery;
            await commands.ReadCommand.ExecuteAsync(null);
            context.View.ServiceAddressDraft = "  newly typed private recipient  ";
            context.View.AccessTokenDraft = "newly typed private token";
            var before = context.View.CaptureRawRecoveryInput();
            Assert.False(before.RecipientDraftWasPrivacyCleared);
            Assert.False(before.CredentialDraftWasPrivacyCleared);
            commands.ResumeCommand.Execute(null);
            Assert.True(context.View.ConsentDraft);
            Assert.Equal("  newly typed private recipient  ", context.View.ServiceAddressDraft);
            Assert.Equal("newly typed private token", context.View.AccessTokenDraft);
            var after = context.View.CaptureRawRecoveryInput();
            Assert.False(after.RecipientDraftWasPrivacyCleared); Assert.False(after.CredentialDraftWasPrivacyCleared);
            Assert.DoesNotContain("private", Encoding.UTF8.GetString(codec.Encode(FormRecoveryDraftTests.Payload(after))));
            Assert.Equal(0, context.Connection.LoadCalls); Assert.Equal(0, context.Connection.SaveCalls);
            Assert.Equal(0, context.Connection.CheckCalls); Assert.Equal(0, stores.ChangeReserves);
            Assert.Null(context.View.CurrentOriginalAction);
        }
        finally { await context.View.OnNavigatedFromAsync(); }
    }

    [Theory]
    [InlineData(false, nameof(GatewayConnectionSettingsViewModel.AccessTokenDraft))]
    [InlineData(false, nameof(GatewayConnectionSettingsViewModel.ServiceAddressDraft))]
    [InlineData(false, nameof(GatewayConnectionSettingsViewModel.ConsentDraft))]
    [InlineData(false, nameof(GatewayConnectionSettingsViewModel.CanCheck))]
    [InlineData(true, nameof(GatewayConnectionSettingsViewModel.AccessTokenDraft))]
    [InlineData(true, nameof(GatewayConnectionSettingsViewModel.CanCheck))]
    public async Task Sensitive_invalidation_callbacks_observe_complete_clear_before_their_original_failure(
        bool changing, string propertyName)
    {
        var context = new Context();
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = "unfinished private recipient";
        context.View.AccessTokenDraft = "unfinished private token";
        context.View.ConsentDraft = true;
        var original = new InvalidOperationException("original synthetic invalidation observer");
        int observations = 0;
        void Observe(string? name, bool isChanging)
        {
            if (isChanging != changing || name != propertyName) return;
            observations++;
            Assert.Empty(context.View.ServiceAddressDraft);
            Assert.Empty(context.View.AccessTokenDraft);
            var raw = context.View.CaptureRawRecoveryInput();
            Assert.True(raw.RecipientDraftWasPrivacyCleared);
            Assert.True(raw.CredentialDraftWasPrivacyCleared);
            Assert.False(raw.ConsentDraft);
            throw original;
        }
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) => Observe(args.PropertyName, true);
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) => Observe(args.PropertyName, false);
        context.View.PropertyChanging += before;
        context.View.PropertyChanged += after;
        Task? departure = null;
        try
        {
            var observed = Record.Exception(() => { departure = context.View.OnNavigatedFromAsync(); });
            if (departure is not null) observed ??= await Record.ExceptionAsync(() => departure);
            Assert.Same(original, observed);
            Assert.Equal(1, observations);
            Assert.Equal(0, context.Connection.LoadCalls);
            Assert.Equal(0, context.Connection.SaveCalls);
            Assert.Equal(0, context.Connection.CheckCalls);
            Assert.Equal(0, context.Connection.DisableCalls);
            Assert.Equal(0, context.Connection.ForgetCalls);
        }
        finally
        {
            context.View.PropertyChanging -= before;
            context.View.PropertyChanged -= after;
            try
            {
                if (departure is not null) await departure;
                await context.View.OnNavigatedFromAsync();
            }
            finally { context.Lifetime.Dispose(); }
        }
    }

    [Theory]
    [InlineData("token", "recipient", true, "changing:AccessTokenDraft|changing:CanCheck|changed:AccessTokenDraft|changed:CanCheck|changing:ServiceAddressDraft|changing:CanCheck|changed:ServiceAddressDraft|changed:CanCheck|changing:ConsentDraft|changed:ConsentDraft")]
    [InlineData("token", "", false, "changing:AccessTokenDraft|changing:CanCheck|changed:AccessTokenDraft|changed:CanCheck")]
    [InlineData("", "recipient", false, "changing:ServiceAddressDraft|changing:CanCheck|changed:ServiceAddressDraft|changed:CanCheck")]
    [InlineData("", "", true, "changing:ConsentDraft|changed:ConsentDraft")]
    [InlineData("", "", false, "")]
    [InlineData(null, "", false, "changing:AccessTokenDraft|changing:CanCheck|changed:AccessTokenDraft|changed:CanCheck")]
    public async Task Sensitive_invalidation_prefix_preserves_exact_change_admission_and_both_phase_order(
        string? token, string? recipient, bool consent, string expectedPrefix)
    {
        var context = new Context();
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = recipient!;
        context.View.AccessTokenDraft = token!;
        context.View.ConsentDraft = consent;
        Assert.False(context.View.IsBusy); // The first CanLoad notification starts the unchanged tail.
        var prefix = new List<string>();
        bool tailStarted = false;
        void Observe(string phase, string? name)
        {
            if (tailStarted) return;
            if (phase == "changed" && name == nameof(context.View.CanLoad))
            { tailStarted = true; return; }
            if (name != nameof(context.View.AccessTokenDraft) && name != nameof(context.View.ServiceAddressDraft) &&
                name != nameof(context.View.ConsentDraft) && name != nameof(context.View.CanCheck)) return;
            prefix.Add($"{phase}:{name}");
            Assert.Empty(context.View.ServiceAddressDraft);
            Assert.Empty(context.View.AccessTokenDraft);
            var raw = context.View.CaptureRawRecoveryInput();
            Assert.True(raw.RecipientDraftWasPrivacyCleared);
            Assert.True(raw.CredentialDraftWasPrivacyCleared);
            Assert.False(raw.ConsentDraft);
        }
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) => Observe("changing", args.PropertyName);
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) => Observe("changed", args.PropertyName);
        context.View.PropertyChanging += before;
        context.View.PropertyChanged += after;
        try
        {
            await context.View.OnNavigatedFromAsync();
            Assert.True(tailStarted);
            Assert.Equal(expectedPrefix, string.Join("|", prefix));
            Assert.Empty(context.View.ServiceAddressDraft);
            Assert.Empty(context.View.AccessTokenDraft);
            var raw = context.View.CaptureRawRecoveryInput();
            Assert.True(raw.RecipientDraftWasPrivacyCleared);
            Assert.True(raw.CredentialDraftWasPrivacyCleared);
            Assert.False(raw.ConsentDraft);
            Assert.Equal(0, context.Connection.LoadCalls);
            Assert.Equal(0, context.Connection.SaveCalls);
            Assert.Equal(0, context.Connection.CheckCalls);
        }
        finally
        {
            context.View.PropertyChanging -= before;
            context.View.PropertyChanged -= after;
            try { await context.View.OnNavigatedFromAsync(); }
            finally { context.Lifetime.Dispose(); }
        }
    }

    [Fact]
    public async Task Sensitive_clear_observer_failure_does_not_replace_or_release_original_provider_work()
    {
        var context = new Context();
        await context.View.OnNavigatedToAsync();
        var child = NewCompletion();
        context.Connection.Load = _ => child.Task;
        var notificationFailure = new InvalidOperationException("original synthetic token notification");
        System.ComponentModel.PropertyChangedEventHandler observerFailure = (_, args) =>
        {
            if (args.PropertyName == nameof(context.View.AccessTokenDraft)) throw notificationFailure;
        };
        Task? observer = null, full = null, departure = null;
        GatewayConnectionSettingsViewModel.OriginalProviderAction? original = null;
        Exception? assertion = null;
        try
        {
            observer = context.View.LoadConnectionCommand.ExecuteAsync(null);
            original = context.View.CurrentOriginalAction!;
            full = original.ActualFullTask;
            Assert.Same(child.Task, Assert.Single(original.ActualProviderTasks));
            var submitted = original.RecoveryAction!.Captured;
            context.View.ServiceAddressDraft = "unfinished private recipient";
            context.View.AccessTokenDraft = "unfinished private token";
            context.View.ConsentDraft = true;
            context.View.PropertyChanged += observerFailure;
            var observed = Record.Exception(() => { departure = context.View.OnNavigatedFromAsync(); });
            if (departure is not null) observed ??= await Record.ExceptionAsync(() => departure);
            Assert.Same(notificationFailure, observed);
            Assert.Empty(context.View.ServiceAddressDraft);
            Assert.Empty(context.View.AccessTokenDraft);
            var raw = context.View.CaptureRawRecoveryInput();
            Assert.True(raw.RecipientDraftWasPrivacyCleared);
            Assert.True(raw.CredentialDraftWasPrivacyCleared);
            Assert.False(raw.ConsentDraft);
            Assert.Same(full, original.ActualFullTask);
            Assert.Same(child.Task, Assert.Single(original.ActualProviderTasks));
            Assert.Same(submitted, original.RecoveryAction.Captured);
            Assert.False(full!.IsCompleted);
            Assert.False(child.Task.IsCompleted);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction.OriginalReturnObserved);
            Assert.Null(original.FirstFailure); // A UI notification is not an original provider failure.
            Assert.Equal(1, context.Connection.LoadCalls);
            Assert.Equal(0, context.Connection.SaveCalls);
            Assert.Equal(0, context.Connection.CheckCalls);
            Assert.Equal(0, context.Connection.DisableCalls);
            Assert.Equal(0, context.Connection.ForgetCalls);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            context.View.PropertyChanged -= observerFailure;
            child.TrySetResult(Loaded());
            try
            {
                await OriginalUiTaskSettlement.JoinAsync(assertion,
                    new Task?[] { observer, full, child.Task, departure });
            }
            finally
            {
                try { await context.View.OnNavigatedFromAsync(); }
                finally { context.Lifetime.Dispose(); }
            }
        }
    }
}
