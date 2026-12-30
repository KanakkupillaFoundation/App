using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.Tests;

public sealed class LiveExchangeRateSettingsViewModelTests
{
    [Fact]
    public async Task FxPublication53_CachedGetterReplacingAnAlreadyTypedKeyCannotClearTheNewerDraft()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var underlying = new RecordingLiveRateService { Status = LiveRateTestData.Status() with { IsConfigurationLoaded = false } };
            var session = new RecordingLiveRateSession(); var time = new LiveRateTimeProvider(); var stores = new OwnedEditorTestStores();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores); var state = new AppLockState(time); state.Configure(false);
            LiveExchangeRateSettingsViewModel view = null!; var reader = new object(); LiveExchangeRateSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null; var fired = false; var returnAttempted = false;
            var service = new NextThreeCachedReadRates(underlying, () =>
            {
                if (fired) return; fired = true;
                Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                view.ApiKeyDraft = "exact newer already-nonempty credential";
                Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared); // Same nonsecret flag; genuine edit differs.
            });
            view = new LiveExchangeRateSettingsViewModel(service, session, appLock: state, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope)
            { ApiKeyDraft = "old already-nonempty credential" };
            var retained = new List<Task?>(); Task? entry = null; Exception? first = null;
            try
            {
                entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry;
                Assert.True(fired); Assert.NotNull(custody); await custody!.ActionFinalizationTask!;
                var ui = Assert.IsAssignableFrom<Task<LiveExchangeRateStatusDto?>>(custody.ActionBodyTask); retained.Add(ui);
                Assert.Null(await ui); Assert.True(custody.ActionUiReturnObserved); Assert.Null(custody.ActionUiReturnedValue);
                var original = Assert.IsType<LiveExchangeRateSettingsViewModel.OriginalProviderAction>(custody.ActionReceiver);
                Assert.False(original.PrimaryInvocationEntered); Assert.False(original.ActualChildReturnObserved); Assert.Null(custody.ActionDomainTask);
                Assert.Equal("exact newer already-nonempty credential", view.ApiKeyDraft);
                Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
                Assert.Equal(0, underlying.StatusCalls + underlying.ReplaceCalls + underlying.EnableCalls + underlying.RemoveCalls + session.RefreshCalls);
                Assert.Empty(underlying.OriginalTasks); Assert.True(custody.ActionTailReturnsJoined); Assert.Null(custody.ActionRetirementReceipt);
                returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
                Assert.Equal("exact newer already-nonempty credential", view.ApiKeyDraft);
            }
            catch (Exception error) { first = error; }
            finally
            {
                retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([entry, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("held")]
    [InlineData("keep")]
    [InlineData("history-refuse")]
    public async Task FxOwned37_DraftCloseAndConditionalKeepNeverSerializeTheTypedCredential(string scenario)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var stores = new RecoveryTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var time = new LiveRateTimeProvider(); var state = new AppLockState(time); state.Configure(false);
            var service = new RecordingLiveRateService(); var rateSession = new RecordingLiveRateSession();
            var view = new LiveExchangeRateSettingsViewModel(service, rateSession, appLock: state, work: work,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope)
            { ApiKeyDraft = "current unfinished private key" };
            Exception? first = null;
            try
            {
                var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
                Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, reader)); var current = view.CaptureRawRecoveryInput();
                await NextThreeOwnedDraft.ObserveAsync(view.DraftRecovery, stores.Binding<FxFormRawInput>(FormRecoveryKind.Fx),
                    new FxFormRawInput(true, true, true), () => view.ApiKeyDraft, raw => Assert.Equal(current, raw), scenario, scope);
                var encoded = stores.Codec<FxFormRawInput>(FormRecoveryKind.Fx)
                    .Encode(new Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<FxFormRawInput>(view.CaptureRawRecoveryInput(), 1, 0, []));
                Assert.DoesNotContain("current unfinished private key", System.Text.Encoding.UTF8.GetString(encoded));
                Assert.Equal(0, service.ReplaceCalls + service.EnableCalls + service.RemoveCalls + rateSession.RefreshCalls);
            }
            catch (Exception error) { first = error; }
            finally { await OriginalUiTaskSettlement.JoinAsync(first, [], work: work); }
        });
    }

    [Fact]
    public async Task FxEntry51_GenuineInactiveConfiguredDraftSurvivesEntryWithoutSavingOrRefreshing()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var service = new RecordingLiveRateService(); var session = new RecordingLiveRateSession();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(time); state.Configure(false);
            var view = new LiveExchangeRateSettingsViewModel(service, session, appLock: state, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialTail) { retained.Add(initialTail); await initialTail; }
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave;
                view.ApiKeyDraft = "configured incoming unfinished draft"; Assert.Equal("configured incoming unfinished draft", view.ApiKeyDraft);
                var next = view.OnNavigatedToAsync(); retained.Add(next); await next;
                if (view.LastOriginalRecoveryFinalizationTask is { } nextTail) { retained.Add(nextTail); await nextTail; }
                Assert.Equal("configured incoming unfinished draft", view.ApiKeyDraft);
                Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
                Assert.Equal(0, service.ReplaceCalls + service.EnableCalls + service.RemoveCalls + session.RefreshCalls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                retained.Add(view.LastOriginalRecoveryFinalizationTask);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Fact]
    public async Task FxOriginal53_PendingCachedProjectionFailureRetainsExactOutcomeAndPreventsCleanRetirement()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var service = new RecordingLiveRateService(); var session = new RecordingLiveRateSession(); var time = new LiveRateTimeProvider();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(time); state.Configure(false); var localization = new NextThreeProjectionLocalization();
            var view = new LiveExchangeRateSettingsViewModel(service, session, localization: localization, appLock: state,
                work: capturedWork, timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var child = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new ApplicationException("actual pending FX cached formatter failure"); var armed = false; var failed = false;
            localization.Read = (_, fallback) => { if (armed && !failed) { failed = true; throw failure; } return fallback; };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (e.PropertyName == nameof(view.IsBusy) && !view.IsBusy) armed = true; };
            var returned = LiveRateTestData.Status(); var reader = new object(); LiveExchangeRateSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null; var retained = new List<Task?>(); Task? command = null; Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialTail) { retained.Add(initialTail); await initialTail; }
                var initialReads = service.StatusCalls; service.Replace = (_, _) => { entered.TrySetResult(); return child.Task; };
                view.ApiKeyDraft = new string('w', 24); view.PropertyChanged += changed;
                command = view.SaveApiKeyCommand.ExecuteAsync(null); retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody; Assert.True(view.IsBusy);
                session.PublishStatusChanged(); // This genuine notification selects the existing finally cache-drain path.
                Assert.False(armed); child.TrySetResult(returned);
                var commandFailure = await Record.ExceptionAsync(() => command); if (commandFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(commandFailure, failure);
                var finalFailure = await Record.ExceptionAsync(() => custody.ActionFinalizationTask!); if (finalFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(finalFailure, failure);
                Assert.True(failed); Assert.Same(failure, custody.ActionFrame!.FirstFailure);
                Assert.Same(child.Task, custody.ActionDomainTask); Assert.Same(returned, custody.ActionDomainReturnedValue); Assert.Null(custody.ActionDomainFailure);
                var original = Assert.IsType<LiveExchangeRateSettingsViewModel.OriginalProviderAction>(custody.ActionReceiver);
                Assert.True(original.ActualChildReturnObserved); Assert.Same(returned, original.ActualReturnedStatus);
                Assert.Equal(1, service.ReplaceCalls); Assert.Equal(initialReads, service.StatusCalls); Assert.Equal(0, session.RefreshCalls);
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
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FxOwned37_NormalBeforePrimaryUsesActualNullableUiReturnAndExactReaderRelease(bool changedNotice)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var service = new RecordingLiveRateService(); var session = new RecordingLiveRateSession();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(time); state.Configure(false);
            var view = new LiveExchangeRateSettingsViewModel(service, session, appLock: state, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var reader = new object(); LiveExchangeRateSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null; var fired = false; var returnAttempted = false;
            void Supersede()
            {
                if (fired) return; fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                retained.AddRange(NextThreeOriginalTasks.Handles(custody)); session.OnBackgrounded();
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            { if (!changedNotice && e.PropertyName == nameof(view.IsBusy) && !view.IsBusy) Supersede(); };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (changedNotice && e.PropertyName == nameof(view.IsBusy) && view.IsBusy) Supersede(); };
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialTail) { retained.Add(initialTail); await initialTail; }
                var reads = service.StatusCalls; view.ApiKeyDraft = new string('v', 24);
                view.PropertyChanging += changing; view.PropertyChanged += changed;
                command = view.SaveApiKeyCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.True(fired); Assert.NotNull(custody);
                var body = Assert.IsAssignableFrom<Task<LiveExchangeRateStatusDto?>>(custody!.ActionBodyTask); retained.Add(body);
                Assert.Null(await body); await custody.ActionFinalizationTask!;
                Assert.NotSame(custody.ActionDecisionTask, body); Assert.True(custody.ActionUiReturnObserved); Assert.Null(custody.ActionUiReturnedValue);
                var original = Assert.IsType<LiveExchangeRateSettingsViewModel.OriginalProviderAction>(custody.ActionReceiver);
                Assert.False(original.PrimaryInvocationEntered); Assert.False(original.ActualChildReturnObserved);
                Assert.Null(custody.ActionDomainTask); Assert.Null(custody.ActionDefaultTask);
                Assert.True(custody.ActionPostludeReturnsJoined); Assert.True(custody.ActionTailReturnsJoined);
                Assert.Equal(reads, service.StatusCalls); Assert.Equal(0, service.ReplaceCalls + service.EnableCalls + service.RemoveCalls + session.RefreshCalls);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.Null(custody.ActionRetirementReceipt);
                returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
                Assert.False(original.ActualChildReturnObserved); // A local UI return is not a provider return.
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
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("entry", false, false)]
    [InlineData("entry", false, true)]
    [InlineData("entry", true, false)]
    [InlineData("entry", true, true)]
    [InlineData("departure", false, false)]
    [InlineData("departure", false, true)]
    [InlineData("departure", true, false)]
    [InlineData("departure", true, true)]
    [InlineData("background", false, false)]
    [InlineData("background", false, true)]
    [InlineData("background", true, false)]
    [InlineData("background", true, true)]
    public async Task FxTransition51_PrivacyCutCannotClearOrUnsubscribeCallbackSuccessor(string route, bool held, bool throwAfter)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var service = new RecordingLiveRateService(); var session = new RecordingLiveRateSession();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var state = new AppLockState(time); state.Configure(false);
            var view = new LiveExchangeRateSettingsViewModel(service, session, appLock: state, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var nextStatus = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new ApplicationException("original FX transition callback failure");
            var retained = new List<Task?>(); Exception? first = null; Task? transition = null, nextEntry = null, nextFinalization = null;
            var fired = false; var published = false; var laterOldCredentialNotices = 0; CancellationToken successorToken = default;
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (published && e.PropertyName == nameof(view.ApiKeyDraft)) laterOldCredentialNotices++;
                if (fired || e.PropertyName != nameof(view.DraftRecovery)) return;
                fired = true;
                var cut = view.CaptureRawRecoveryInput(); Assert.True(cut.CredentialRequired);
                Assert.Empty(view.ApiKeyDraft); Assert.True(cut.CredentialDraftWasPrivacyCleared); // Repeated active entry is a privacy cut.
                nextEntry = view.OnNavigatedToAsync(); retained.Add(nextEntry); view.ApiKeyDraft = "successor exact private draft"; published = true;
                if (throwAfter) throw failure;
            };
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialTail) { retained.Add(initialTail); await initialTail; }
                view.ApiKeyDraft = "original private draft"; _ = view.DraftRecovery;
                var beforeReads = service.StatusCalls;
                service.Read = token =>
                {
                    successorToken = token; entered.TrySetResult();
                    return held ? nextStatus.Task : Task.FromResult(service.Status);
                };
                view.PropertyChanged += changed;
                var transitionFailure = route == "background" ? Record.Exception(session.OnBackgrounded)
                    : await Record.ExceptionAsync(() => transition = route == "entry" ? view.OnNavigatedToAsync() : view.OnNavigatedFromAsync());
                retained.Add(transition);
                if (throwAfter) { Assert.NotNull(transitionFailure); NextThreeOriginalTasks.AssertRawLeaves(transitionFailure!, failure); }
                else Assert.Null(transitionFailure);
                Assert.True(fired); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                nextFinalization = view.LastOriginalRecoveryFinalizationTask; retained.Add(nextFinalization);
                Assert.Equal("successor exact private draft", view.ApiKeyDraft); Assert.False(successorToken.IsCancellationRequested);
                Assert.Equal(0, laterOldCredentialNotices); Assert.Equal(beforeReads + 1, service.StatusCalls);
                if (held) { Assert.False(nextEntry!.IsCompleted); Assert.True(view.IsBusy); Assert.False(nextStatus.Task.IsCompleted); }
                nextStatus.TrySetResult(service.Status); await nextEntry!; if (nextFinalization is not null) await nextFinalization;
                Assert.Equal("successor exact private draft", view.ApiKeyDraft); Assert.Equal(0, laterOldCredentialNotices);
                // A second genuine notification proves old cleanup did not detach the successor subscription.
                view.PropertyChanged -= changed; view.ApiKeyDraft = "second successor private draft";
                session.OnBackgrounded(); Assert.Empty(view.ApiKeyDraft); Assert.Equal(beforeReads + 1, service.StatusCalls);
                Assert.Equal(0, service.ReplaceCalls + service.EnableCalls + service.RemoveCalls + session.RefreshCalls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; nextStatus.TrySetResult(service.Status);
                retained.AddRange([transition, nextEntry, nextFinalization, nextStatus.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure); }
                catch (Exception error) { first = error; }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    // New source37/51/53 cases remain UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("status", 3)]
    [InlineData("replace", 5)]
    [InlineData("enable", 5)]
    [InlineData("remove", 3)]
    [InlineData("refresh", 18)]
    public async Task FxOwned37_BoundedDecisionDoesNotSettleFullCallerOrTail(string kind, int seconds)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var capturedWork = new NextThreeWorkCapture(work); var time = new LiveRateTimeProvider();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(enabled: false) };
            var session = new RecordingLiveRateSession(); var state = new AppLockState(time); state.Configure(false);
            var view = new LiveExchangeRateSettingsViewModel(service, session, appLock: state, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var child = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<LiveExchangeRateStatusDto> Provider() { entered.TrySetResult(); return child.Task; }
            var retained = new List<Task?>(); Exception? first = null; Task? command = null;
            var reader = new object(); LiveExchangeRateSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialFinalization) { retained.Add(initialFinalization); await initialFinalization; }
                service.OriginalTasks.Clear(); session.OriginalTasks.Clear();
                service.Read = _ => Provider(); service.Replace = (_, _) => Provider(); service.Enable = (_, _) => Provider();
                service.Remove = _ => Provider(); session.Refresh = _ => Provider(); view.ApiKeyDraft = new string('t', 24);
                command = kind switch
                {
                    "status" => view.CheckProtectedConnectionCommand.ExecuteAsync(null),
                    "replace" => view.SaveApiKeyCommand.ExecuteAsync(null),
                    "enable" => view.ToggleEnabledCommand.ExecuteAsync(null),
                    "remove" => view.RemoveApiKeyCommand.ExecuteAsync(null),
                    _ => view.RefreshRatesCommand.ExecuteAsync(null),
                };
                retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                Assert.Same(child.Task, custody.ActionDomainTask); Assert.True(view.UsesOwnedRecovery);
                Assert.Same(scope, view.OriginalRecoveryRetentionScope); Assert.NotNull(custody.ActionDecisionTask);
                Assert.Same(view.LastOriginalRecoveryFinalizationTask, custody.ActionFinalizationTask);
                time.Advance(TimeSpan.FromSeconds(seconds)); time.FireObservationTimers(); await command;
                Assert.True(custody.ActionDecisionTask!.IsCompleted); Assert.False(child.Task.IsCompleted);
                Assert.False(custody.ActionFullTask!.IsCompleted); Assert.False(custody.ActionBodyTask!.IsCompleted);
                Assert.False(custody.ActionPostludeTask!.IsCompleted); Assert.False(custody.ActionCallerTask!.IsCompleted);
                Assert.False(custody.ActionTailTask!.IsCompleted); Assert.False(custody.ActionTailBodyTask!.IsCompleted);
                Assert.False(custody.ActionFinalizationTask!.IsCompleted); Assert.False(view.IsBusy);
                Assert.Contains(custody.ActionTailTask, capturedWork.Returned); Assert.Contains(custody.ActionTailBodyTask, capturedWork.Bodies);
                Assert.Equal(0, service.LegacyCalls + session.LegacyCalls); Assert.Equal(kind == "refresh" ? 1 : 0, session.RefreshCalls);
                Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                child.TrySetResult(service.Status with { Enabled = true });
                await custody.ActionFullTask; await custody.ActionCallerTask; await custody.ActionFinalizationTask;
                Assert.Same(await child.Task, custody.ActionDomainReturnedValue);
                Assert.Equal(kind == "refresh" ? 1 : 0, session.RefreshCalls); // No late enable refresh after the original deadline.
                Assert.Null(custody.ActionRetirementReceipt); // Issued original reader still prevents the cut.
            }
            catch (Exception error) { first = error; }
            finally
            {
                child.TrySetResult(service.Status with { Enabled = true }); retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                retained.AddRange([command, child.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("value")]
    [InlineData("null")]
    [InlineData("fault")]
    [InlineData("same-task")]
    public async Task FxOwned37_PrimaryAndOptionalRefreshKeepTheirOwnActualReturns(string outcome)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var capturedWork = new NextThreeWorkCapture(work); var time = new LiveRateTimeProvider();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(enabled: false) };
            var session = new RecordingLiveRateSession(); var state = new AppLockState(time); state.Configure(false);
            var view = new LiveExchangeRateSettingsViewModel(service, session, appLock: state, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var primary = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var refresh = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var primaryEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var refreshEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var returnedPrimary = LiveRateTestData.Status(); var returnedRefresh = returnedPrimary with { };
            var failure = new ApplicationException("original optional refresh fault");
            Exception? invalidResponse = null;
            var retained = new List<Task?>(); Exception? first = null; Task? command = null;
            var reader = new object(); LiveExchangeRateSettingsViewModel.OriginalActionRead? read = null;
            FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                if (view.LastOriginalRecoveryFinalizationTask is { } initialFinalization) { retained.Add(initialFinalization); await initialFinalization; }
                service.OriginalTasks.Clear(); session.OriginalTasks.Clear();
                service.Enable = (_, _) => { primaryEntered.TrySetResult(); return primary.Task; };
                session.Refresh = _ => { refreshEntered.TrySetResult(); return outcome == "same-task" ? primary.Task : refresh.Task; };
                command = view.ToggleEnabledCommand.ExecuteAsync(null); retained.Add(command);
                await primaryEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                Assert.Same(primary.Task, custody.ActionDomainTask); primary.TrySetResult(returnedPrimary);
                await refreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Same(outcome == "same-task" ? primary.Task : refresh.Task, custody.ActionDefaultTask); Assert.Same(returnedPrimary, custody.ActionDomainReturnedValue);
                if (outcome != "same-task") { Assert.False(custody.ActionFullTask!.IsCompleted); Assert.False(custody.ActionCallerTask!.IsCompleted); }
                if (outcome == "fault") refresh.TrySetException(failure);
                else refresh.TrySetResult(outcome == "null" ? null! : returnedRefresh);
                await command;
                var tailFailure = await Record.ExceptionAsync(() => custody.ActionFinalizationTask!);
                if (outcome == "fault")
                {
                    if (tailFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(tailFailure, failure);
                    Assert.Same(failure, custody.ActionFrame!.FirstFailure);
                }
                else if (outcome == "null")
                {
                    invalidResponse = Assert.IsType<InvalidOperationException>(custody.ActionFrame!.FirstFailure);
                    Assert.Equal("The optional rate refresh returned no status.", invalidResponse.Message);
                    Assert.NotNull(tailFailure); NextThreeOriginalTasks.AssertRawLeaves(tailFailure!, invalidResponse);
                    Assert.Null(custody.ActionDefaultFailure); // The actual refresh Task returned null normally; UI validity failed separately.
                    Assert.DoesNotContain(invalidResponse.Message, view.ActionStatus, StringComparison.Ordinal);
                }
                else Assert.Null(tailFailure);
                if (outcome is "value" or "same-task")
                {
                    var actualUi = Assert.IsAssignableFrom<Task<LiveExchangeRateStatusDto?>>(custody.ActionBodyTask);
                    retained.Add(actualUi); var actualUiStatus = await actualUi;
                    Assert.NotNull(actualUiStatus); Assert.True(custody.ActionUiReturnObserved);
                    Assert.Same(actualUiStatus, custody.ActionUiReturnedValue);
                }
                Assert.Same(returnedPrimary, custody.ActionDomainReturnedValue);
                if (outcome == "value") { Assert.NotSame(returnedPrimary, returnedRefresh); Assert.Same(returnedRefresh, custody.ActionDefaultReturnedValue); }
                if (outcome == "same-task") { Assert.Same(custody.ActionDomainTask, custody.ActionDefaultTask); Assert.Same(returnedPrimary, custody.ActionDefaultReturnedValue); }
                if (outcome == "null") { Assert.True(refresh.Task.IsCompletedSuccessfully); Assert.Null(await refresh.Task); Assert.Null(custody.ActionDefaultReturnedValue); }
                if (outcome == "fault") Assert.Same(failure, custody.ActionDefaultFailure);
                Assert.Equal(1, service.EnableCalls); Assert.Equal(1, session.RefreshCalls);
                Assert.Null(custody.ActionRetirementReceipt); // Held issued original read, even for genuine null.
            }
            catch (Exception error) { first = error; }
            finally
            {
                primary.TrySetResult(returnedPrimary); refresh.TrySetResult(returnedRefresh);
                retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                retained.AddRange([command, primary.Task, refresh.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), invalidResponse is null ? [failure] : [failure, invalidResponse]); }
                catch (Exception error) { first = error; }
                if (read is not null)
                    try
                    {
                        Assert.True(view.ReturnOriginalActionRead(read, reader));
                        if (outcome is "fault" or "null") Assert.Null(custody!.ActionRetirementReceipt);
                        else Assert.NotNull(custody!.ActionRetirementReceipt); // Incorrect initial null slot0 observation would hold this cut.
                    }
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
    public async Task FxFactoryDefaultExistingAndSnapshotPermission(string state)
    {
        var fixture = new FxFactoryFixture(true);
        Exception? assertion = null;
        try
        {
            if (state == "locked") { fixture.Lock.Configure(true); fixture.Lock.Lock(); }
            if (state == "busy") fixture.View.IsBusy = true;
            if (state == "closing") fixture.Tasks.Add(fixture.Work!.CloseAdmission());
            var noStore = new LiveExchangeRateSettingsViewModel(fixture.Service, fixture.Session,
                appLock: fixture.Lock, work: fixture.Work)
            { IsBusy = state == "busy" };
            noStore.ApiKeyDraft = "  synthetic private draft  ";
            var first = noStore.CaptureRawRecoverySnapshot();
            var next = noStore.CaptureRawRecoverySnapshot();
            Assert.Same(first.OriginalSession, next.OriginalSession); Assert.Equal(2, next.InputVersion);
            Assert.Equal(0, next.SubmissionVersion); Assert.True(next.ImmutablePayload.ImmutableRawInput.CredentialRequired);
            fixture.View.ApiKeyDraft = "  synthetic private draft  ";
            var stored = fixture.View.CaptureRawRecoverySnapshot();
            var edited = fixture.View.CaptureRawRecoverySnapshot();
            Assert.Same(stored.OriginalSession, edited.OriginalSession); Assert.Equal(2, edited.InputVersion);
            Assert.Equal(stored.ImmutablePayload.ImmutableRawInput, edited.ImmutablePayload.ImmutableRawInput);
            var receiver = Assert.Single(fixture.Factory.Receivers);
            Assert.Equal(new FormRecoverySlot(FormRecoveryKind.Fx, string.Empty), Assert.Single(receiver.Slots));
            Assert.Equal(0, receiver.ReadStarts); Assert.Equal(0, receiver.ChangeReserves);
            Assert.DoesNotContain("synthetic private", System.Text.Json.JsonSerializer.Serialize(edited.ImmutablePayload));
            Assert.Equal("  synthetic private draft  ", fixture.View.ApiKeyDraft);
            Assert.Null(fixture.View.CurrentOriginalAction); Assert.False(fixture.View.HasDraftRecoveryAdapter);
            Assert.Equal(0, fixture.Service.StatusCalls); Assert.Equal(0, fixture.Session.RefreshCalls);
        }
        catch (Exception error) { assertion = error; }
        finally { await fixture.Finish(assertion); }
    }

    [Theory]
    [InlineData(false, "leave")]
    [InlineData(false, "reenter")]
    [InlineData(false, "nested")]
    [InlineData(true, "leave")]
    [InlineData(true, "reenter")]
    [InlineData(true, "nested")]
    public async Task FxFactoryStaleSynchronousIntakePreservesNewFlagsSession(bool draft, string change)
    {
        var fixture = new FxFactoryFixture(true);
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<FxFormRawInput>? nested = null;
        fixture.Factory.OnCreate = call =>
        {
            if (call != 1) return;
            if (change is "leave" or "reenter")
            {
                fixture.Tasks.Add(fixture.View.OnNavigatedFromAsync());
                if (change == "leave") return;
                fixture.Tasks.Add(fixture.View.OnNavigatedToAsync()); fixture.Remember();
            }
            nested = fixture.View.CaptureRawRecoverySnapshot();
        };
        var panel = draft ? fixture.View.DraftRecovery : null;
        Exception? assertion = null;
        try
        {
            if (draft)
            {
                var command = panel!.ReadCommand.ExecuteAsync(null); fixture.Tasks.Add(command); await command;
                Assert.IsType<InvalidOperationException>(panel.FirstFailure);
                Assert.Null(panel.LastOriginalReservation); Assert.Null(panel.LastOriginalTask);
            }
            else Assert.Throws<InvalidOperationException>(() => fixture.View.CaptureRawRecoverySnapshot());
            if (change == "leave") Assert.Throws<InvalidOperationException>(() => fixture.View.CaptureRawRecoverySnapshot());
            else
            {
                Assert.NotNull(nested);
                var extraCapture = fixture.View.CaptureRawRecoverySnapshot(); // Deliberate additional Accept/version.
                Assert.Same(nested!.OriginalSession, extraCapture.OriginalSession);
                Assert.Equal(nested.InputVersion + 1, extraCapture.InputVersion);
                Assert.Equal(nested.SubmissionVersion, extraCapture.SubmissionVersion);
            }
            Assert.Equal(change == "leave" ? 1 : 2, fixture.Factory.Receivers.Count);
            Assert.All(fixture.Factory.Receivers, stores => { Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves); });
            // A reentered status action is genuine work; it is retained rather than counted as old provider entry.
        }
        catch (Exception error) { assertion = error; }
        finally { await fixture.Finish(assertion); }
    }

    [Theory]
    [InlineData("enabled")]
    [InlineData("privacy")]
    public async Task FxFactoryVisibleFlagsDriftIsRejectedWithoutSecretCapture(string change)
    {
        var fixture = new FxFactoryFixture(true);
        Exception? assertion = null;
        try
        {
            await fixture.InitializeAndClear();
            var before = fixture.View.CaptureRawRecoveryInput();
            var calls = fixture.Service.StatusCalls;
            var nextFactory = fixture.Factory.Receivers.Count + 1;
            fixture.Factory.OnCreate = call =>
            {
                if (call != nextFactory) return;
                if (change == "enabled") fixture.View.IsLiveEnabled = !fixture.View.IsLiveEnabled;
                else fixture.View.ApiKeyDraft = "  newer synthetic private draft  ";
            };
            Assert.Throws<InvalidOperationException>(() => fixture.View.CaptureRawRecoverySnapshot());
            var current = fixture.View.CaptureRawRecoveryInput(); Assert.NotEqual(before, current);
            Assert.True(current.CredentialRequired); Assert.Equal(calls, fixture.Service.StatusCalls);
            Assert.Null(fixture.View.CurrentOriginalAction);
            if (change == "privacy") Assert.Equal("  newer synthetic private draft  ", fixture.View.ApiKeyDraft);
            fixture.Factory.OnCreate = null;
            var later = fixture.View.CaptureRawRecoverySnapshot();
            Assert.Equal(nextFactory + 1, fixture.Factory.Receivers.Count); // Refused attempt installed no session.
            Assert.Equal(1, later.InputVersion); Assert.Equal(0, later.SubmissionVersion);
            Assert.DoesNotContain("synthetic private", System.Text.Json.JsonSerializer.Serialize(later.ImmutablePayload));
            Assert.All(fixture.Factory.Receivers, stores => { Assert.Equal(0, stores.ReadStarts); Assert.Equal(0, stores.ChangeReserves); });
        }
        catch (Exception error) { assertion = error; }
        finally { await fixture.Finish(assertion); }
    }

    [Theory]
    [InlineData(false, "leave")]
    [InlineData(false, "nested")]
    [InlineData(false, "flags")]
    [InlineData(false, "busy")]
    [InlineData(false, "locked")]
    [InlineData(false, "generation")]
    [InlineData(false, "throw")]
    [InlineData(true, "leave")]
    [InlineData(true, "nested")]
    [InlineData(true, "flags")]
    [InlineData(true, "busy")]
    [InlineData(true, "locked")]
    [InlineData(true, "generation")]
    [InlineData(true, "throw")]
    [InlineData(true, "closing")]
    public async Task FxFactoryActionSetupRefusalSettlesActualObserverRoutes(bool workBacked, string change)
    {
        var fixture = new FxFactoryFixture(workBacked);
        var originalFailure = new InvalidOperationException("synthetic actual factory failure");
        OriginalActionFullTaskObserver? observation = null;
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<FxFormRawInput>? nested = null;
        Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            await fixture.InitializeAndClear();
            var priorCustody = fixture.View.LastOriginalActionCustody;
            var statusCalls = fixture.Service.StatusCalls; var removeCalls = fixture.Service.RemoveCalls;
            var nextFactory = fixture.Factory.Receivers.Count + 1;
            fixture.Factory.OnCreate = call =>
            {
                if (call != nextFactory) return;
                observation = fixture.View.LastOriginalFullTaskObservation; fixture.Remember();
                switch (change)
                {
                    case "leave": fixture.Tasks.Add(fixture.View.OnNavigatedFromAsync()); break;
                    case "nested": nested = fixture.View.CaptureRawRecoverySnapshot(); break;
                    case "flags": fixture.View.IsLiveEnabled = !fixture.View.IsLiveEnabled; break;
                    case "busy": fixture.View.IsBusy = true; break;
                    case "locked": fixture.Lock.Configure(true); fixture.Lock.Lock(); break;
                    case "generation": fixture.Local.InvalidateLifecycle(); break;
                    case "throw": throw originalFailure;
                    case "closing": fixture.Tasks.Add(fixture.Work!.CloseAdmission()); break; // Never join from this member's callback.
                    default: throw new NotSupportedException(change);
                }
            };
            var command = fixture.View.RemoveApiKeyCommand.ExecuteAsync(null); fixture.Tasks.Add(command); fixture.Remember();
            var failure = await Record.ExceptionAsync(() => command); verified.Add(command);
            Assert.IsType<InvalidOperationException>(failure);
            if (change == "throw") Assert.Same(originalFailure, failure);
            Assert.NotNull(observation); Assert.True(observation!.HasObserverAdmission);
            Assert.Same(failure, observation.BeforeOriginalTaskFailure); Assert.Null(observation.ActualOriginalTask);
            Assert.False(observation.OriginalAwaitCompleted); // Genuine no action Task was selected.
            await observation.ActualObserverTask!;
            Assert.True(observation.ActualObserverTask!.IsCompletedSuccessfully);
            Assert.Same(priorCustody, fixture.View.LastOriginalActionCustody);
            Assert.Null(fixture.View.CurrentOriginalAction); Assert.False(fixture.View.HasDraftRecoveryAdapter);
            Assert.Equal(statusCalls, fixture.Service.StatusCalls); Assert.Equal(removeCalls, fixture.Service.RemoveCalls);
            Assert.Equal(0, fixture.Session.RefreshCalls);
            if (nested is not null)
            {
                var extra = fixture.View.CaptureRawRecoverySnapshot();
                Assert.Same(nested.OriginalSession, extra.OriginalSession);
                Assert.Equal(nested.InputVersion + 1, extra.InputVersion);
            }
        }
        catch (Exception error) { assertion = error; }
        finally { await fixture.Finish(assertion, verified); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FxFactoryRequestInvalidationCannotPublishOldAction(bool workBacked)
    {
        var fixture = new FxFactoryFixture(workBacked);
        OriginalActionFullTaskObserver? observation = null;
        Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            await fixture.InitializeAndClear();
            var priorCustody = fixture.View.LastOriginalActionCustody;
            var flags = fixture.View.CaptureRawRecoveryInput(); Assert.True(flags.CredentialDraftWasPrivacyCleared);
            var statusCalls = fixture.Service.StatusCalls; var removeCalls = fixture.Service.RemoveCalls;
            var nextFactory = fixture.Factory.Receivers.Count + 1;
            fixture.Factory.OnCreate = call =>
            {
                if (call != nextFactory) return;
                observation = fixture.View.LastOriginalFullTaskObservation; fixture.Remember();
                fixture.Session.OnBackgrounded(); // Same active visit/flags/null field, but original _request is invalidated.
            };
            var command = fixture.View.RemoveApiKeyCommand.ExecuteAsync(null); fixture.Tasks.Add(command); fixture.Remember();
            var failure = await Record.ExceptionAsync(() => command); verified.Add(command);
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Equal(flags, fixture.View.CaptureRawRecoveryInput());
            Assert.NotNull(observation); Assert.Same(failure, observation!.BeforeOriginalTaskFailure);
            Assert.Null(observation.ActualOriginalTask); await observation.ActualObserverTask!;
            Assert.Null(fixture.View.CurrentOriginalAction); Assert.Same(priorCustody, fixture.View.LastOriginalActionCustody);
            Assert.Equal(statusCalls, fixture.Service.StatusCalls); Assert.Equal(removeCalls, fixture.Service.RemoveCalls);
            fixture.Factory.OnCreate = null;
            var memoryOnly = fixture.View.CaptureRawRecoverySnapshot();
            Assert.Equal(2, memoryOnly.InputVersion); Assert.Equal(0, memoryOnly.SubmissionVersion);
            Assert.Equal(nextFactory, fixture.Factory.Receivers.Count); // Valid flags-only memory is not an admitted action.
        }
        catch (Exception error) { assertion = error; }
        finally { await fixture.Finish(assertion, verified); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FxAcceptedFactoryActionKeepsExactSessionProviderAndFullGraph(bool workBacked, bool fail)
    {
        var fixture = new FxFactoryFixture(workBacked);
        var release = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new InvalidOperationException("synthetic original provider failure");
        var returned = fixture.Service.Status with { Enabled = false };
        LiveExchangeRateSettingsViewModel.OriginalProviderAction? original = null;
        OriginalActionFullTaskObserver? observation = null;
        FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
        Task? command = null; Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            await fixture.InitializeAndClear();
            var removeCalls = fixture.Service.RemoveCalls;
            fixture.Service.Remove = _ => release.Task;
            fixture.View.ApiKeyDraft = "  synthetic unsubmitted private draft  ";
            command = fixture.View.RemoveApiKeyCommand.ExecuteAsync(null); fixture.Tasks.Add(command); fixture.Remember();
            original = fixture.View.CurrentOriginalAction; observation = fixture.View.LastOriginalFullTaskObservation;
            custody = fixture.View.LastOriginalActionCustody;
            Assert.NotNull(original); Assert.NotNull(observation); Assert.NotNull(custody);
            Assert.Equal(removeCalls + 1, fixture.Service.RemoveCalls);
            Assert.Same(release.Task, Assert.Single(original!.ActualProviderTasks));
            Assert.Same(original.Session, custody!.ActionSession);
            OriginalActionCustodyAssertions.Rooted(custody, original.RecoveryAction!, original.ActualFullTask!,
                custody.ActionBodyTask!, observation!);
            Assert.Equal(1, original.RecoveryAction!.Captured.InputVersion);
            Assert.Equal(0, original.RecoveryAction.Captured.SubmissionVersion);
            Assert.DoesNotContain("synthetic unsubmitted", System.Text.Json.JsonSerializer.Serialize(original.RecoveryAction.Captured.ImmutablePayload));
            fixture.Time.Advance(TimeSpan.FromSeconds(3)); fixture.Time.FireObservationTimers();
            await original.Observer.Task; // Bounded UI decision only; exact provider/body/full remain held.
            Assert.False(original.ActualFullTask!.IsCompleted); Assert.False(custody.ActionBodyTask!.IsCompleted);
            if (workBacked) await command;
            else { Assert.False(command.IsCompleted); Assert.Same(original.ActualFullTask, custody.ActionBodyTask); }
            Assert.True(custody.HasOriginalCustody); Assert.False(original.ActualChildReturnObserved);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            fixture.Remember(); observation ??= custody?.ActionObserver ?? fixture.View.LastOriginalFullTaskObservation;
            fixture.Tasks.Add(release.Task);
            if (fail)
            {
                verified.Add(release.Task);
                if (original?.ActualFullTask is { } full) verified.Add(full);
                if (custody?.ActionBodyTask is { } body) verified.Add(body);
                release.TrySetException(failure);
            }
            else release.TrySetResult(returned);
            await fixture.Finish(assertion, verified);
        }
        Assert.NotNull(original); Assert.NotNull(custody);
        if (fail)
        {
            Assert.Same(failure, await Record.ExceptionAsync(() => original!.ActualFullTask!));
            Assert.Same(failure, original!.FirstFailure); Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
        }
        else
        {
            Assert.Same(returned, original!.ActualReturnedStatus); Assert.True(original.ActualChildReturnObserved);
            Assert.True(original.RecoveryAction!.OriginalReturnObserved);
            Assert.Same(returned, original.RecoveryAction.ActualReturnedValue);
        }
        Assert.True(custody!.HasOriginalCustody); Assert.Equal(0, fixture.Service.LegacyCalls); Assert.Equal(0, fixture.Session.LegacyCalls);
    }

    private sealed class FxFactoryFixture
    {
        internal readonly RecordingLiveRateService Service = new();
        internal readonly RecordingLiveRateSession Session = new();
        internal readonly LiveRateLocalData Local = new();
        internal readonly LiveRateTimeProvider Time = new();
        internal readonly AppLockState Lock;
        internal readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime? Work;
        internal readonly FxIntakeFactory Factory = new();
        internal readonly LiveExchangeRateSettingsViewModel View;
        internal readonly List<Task?> Tasks = new();
        internal FxFactoryFixture(bool workBacked)
        {
            Lock = new AppLockState(Time); Lock.Configure(false);
            Work = workBacked ? new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime() : null;
            View = new LiveExchangeRateSettingsViewModel(Service, Session, Local, appLock: Lock,
                work: Work, timeProvider: Time, formRecoveryStores: Factory);
        }
        internal void Remember()
        {
            var observation = View.LastOriginalFullTaskObservation;
            Tasks.Add(observation?.ActualOriginalTask); Tasks.Add(observation?.ActualObserverBodyTask); Tasks.Add(observation?.ActualObserverTask);
            var custody = View.LastOriginalActionCustody;
            Tasks.Add(custody?.ActionFullTask); Tasks.Add(custody?.ActionBodyTask);
            if (View.CurrentOriginalAction is { } action)
            {
                Tasks.Add(action.ActualFullTask); Tasks.Add(action.Observer.Task);
                foreach (var child in action.ActualProviderTasks) Tasks.Add(child);
            }
        }
        internal async Task InitializeAndClear()
        {
            var initial = View.OnNavigatedToAsync(); Tasks.Add(initial); Remember(); await initial; Remember();
            var original = View.CurrentOriginalAction!; await original.ActualFullTask!;
            await View.LastOriginalFullTaskObservation!.ActualObserverTask!;
            Session.OnBackgrounded(); // Real subscription clears current flags session/action without loading another provider.
            Assert.Null(View.CurrentOriginalAction); Assert.True(View.IsConfigurationLoaded);
        }
        internal async Task Finish(Exception? assertion, ISet<Task>? verified = null)
        {
            Remember();
            await OriginalUiTaskSettlement.JoinAsync(assertion, Tasks, verified, work: Work);
        }
    }

    private sealed class FxIntakeFactory : IFormRecoveryStoreFactory
    {
        internal readonly List<RecoveryTestStores> Receivers = new();
        internal Action<int>? OnCreate;
        public string CreateRecordIdentity() => Guid.NewGuid().ToString("N");
        public Innvt.Framework.Abstractions.Persistence.IConditionalDocumentStore<Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<T>>
            Create<T>(FormRecoverySlot slot, IFormRecoveryPayloadCodec<T> codec) where T : class
        {
            var receiver = new RecoveryTestStores(); Receivers.Add(receiver); var call = Receivers.Count;
            var store = receiver.Create(slot, codec); OnCreate?.Invoke(call); return store;
        }
    }

    [Fact]
    public async Task SingleSlotFxFullRefusalRetainsActualNullBodyWithoutProviderEntryOrAdapter()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: 1);
        var service = new RecordingLiveRateService();
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession(), work: work);
        FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
        Task? command = null; Exception? assertion = null; var verified = new HashSet<Task>();
        try
        {
            command = view.OnNavigatedToAsync();
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; await command;
            var original = Assert.IsType<LiveExchangeRateSettingsViewModel.OriginalProviderAction>(view.CurrentOriginalAction);
            custody = view.LastOriginalActionCustody;
            Assert.NotNull(custody); Assert.True(custody!.HasOriginalCustody);
            Assert.False(view.HasDraftRecoveryAdapter); Assert.Null(custody.ActionBodyTask);
            Assert.Same(original, custody.ActionReceiver); Assert.Same(original.RecoveryAction, custody.ActionFrame);
            Assert.Same(original.Session, custody.ActionSession);
            Assert.Same(original.RecoveryAction!.Captured.ImmutablePayload.ImmutableRawInput, custody.ActionRaw);
            Assert.Same(original.ActualFullTask, custody.ActionFullTask);
            Assert.NotNull(custody.ActionFullTask); Assert.Same(original.FullTaskObservation, custody.ActionObserver);
            var refusal = await Record.ExceptionAsync(() => custody.ActionFullTask!);
            Assert.NotNull(refusal); Assert.Same(refusal, original.FirstFailure);
            Assert.Same(refusal, custody.FirstCaughtActionFailure);
            Assert.Same(custody.ActionFullTask, custody.ActionObserver!.ActualOriginalTask);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
            Assert.False(original.ActualChildReturnObserved); Assert.Empty(original.ActualProviderTasks);
            Assert.Equal(0, service.StatusCalls); Assert.Equal(0, service.ReplaceCalls);
            verified.Add(custody.ActionFullTask!);
            await originalObservation!.ActualObserverTask!;
            Assert.True(custody.HasOriginalCustody); Assert.Null(custody.ActionBodyTask);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            await OriginalUiTaskSettlement.JoinAsync(assertion,
                [command, custody?.ActionFullTask, custody?.ActionBodyTask,
                 originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], verified, work: work);
        }
    }

    [Fact]
    public async Task NonsecretRecoveryCopy_ExcludesTypedCredentialAndPreservesPrivacyClearing()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        view.ApiKeyDraft = "  deliberately unfinished synthetic credential  ";
        var snapshot = view.CaptureRawRecoverySnapshot();
        Assert.True(snapshot.ImmutablePayload.ImmutableRawInput.CredentialRequired);
        Assert.Empty(snapshot.ImmutablePayload.Submissions);
        Assert.DoesNotContain("synthetic", snapshot.ImmutablePayload.ImmutableRawInput.ToString());
        Assert.DoesNotContain("synthetic", System.Text.Json.JsonSerializer.Serialize(snapshot.ImmutablePayload));
        Assert.Equal("  deliberately unfinished synthetic credential  ", view.ApiKeyDraft);
        Assert.Equal(0, service.StatusCalls);
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, session.RefreshCalls);
        await view.OnNavigatedFromAsync();
        Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
        var cleared = view.CaptureRawRecoveryInput();
        Assert.True(cleared.CredentialDraftWasPrivacyCleared);
        Assert.Empty(view.ApiKeyDraft);
        view.ApiKeyDraft = "new unfinished synthetic credential";
        Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
        Assert.DoesNotContain("synthetic", System.Text.Json.JsonSerializer.Serialize(view.CaptureRawRecoveryInput()));
    }

    [Fact]
    public async Task SavingReplacement_ClearsDraftBeforeAwaitAndNeverRefreshes()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Replace = (_, _) => completion.Task;
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        var syntheticKey = new string('k', 24);
        view.ApiKeyDraft = " " + syntheticKey + " ";

        var save = view.SaveApiKeyCommand.ExecuteAsync(null);

        Assert.Empty(view.ApiKeyDraft);
        Assert.Equal(syntheticKey, service.SavedTestKey);
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, session.RefreshCalls);
        completion.SetResult(service.Status with { KeyValidationState = LiveExchangeRateKeyValidationState.Pending });
        await save;
        Assert.Contains("awaits validation", view.KeyStatus);
        Assert.Equal(1, session.ConfigurationChanges);
    }

    [Fact]
    public async Task Enable_RequiresSavedKeyAndOnlyExplicitOptInRequestsRefresh()
    {
        var service = new RecordingLiveRateService
        {
            Status = LiveRateTestData.Status(enabled: false, hasKey: false,
                validation: LiveExchangeRateKeyValidationState.NotConfigured),
        };
        var session = new RecordingLiveRateSession();
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        await view.ToggleEnabledCommand.ExecuteAsync(null);
        Assert.Equal(0, service.EnableCalls);
        Assert.Equal(0, session.RefreshCalls);

        view.ApiKeyDraft = new string('s', 24);
        await view.SaveApiKeyCommand.ExecuteAsync(null);
        Assert.Equal(0, session.RefreshCalls);
        await view.ToggleEnabledCommand.ExecuteAsync(null);
        Assert.True(view.IsLiveEnabled);
        Assert.Equal(1, service.EnableCalls);
        Assert.Equal(1, session.RefreshCalls);
    }

    [Fact]
    public async Task Backgrounding_ClearsDraftAndRejectsLateRefreshPresentationWithoutPin()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        session.Refresh = ct => { captured = ct; return completion.Task; };
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        view.ApiKeyDraft = new string('x', 24);
        var previousDate = view.AsOfText;
        var refresh = view.RefreshRatesCommand.ExecuteAsync(null);

        session.OnBackgrounded();
        completion.SetResult(service.Status with { AsOfUtc = LiveRateTestData.Now.AddHours(2) });
        await refresh;

        Assert.True(captured.IsCancellationRequested);
        Assert.Empty(view.ApiKeyDraft);
        Assert.Equal(previousDate, view.AsOfText);
        Assert.Empty(view.ActionStatus);
        Assert.False(view.IsBusy);
    }

    [Fact]
    public async Task DepartureAndGenerationChange_DiscardLateReadsAndRemoveSubscriptions()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var local = new LiveRateLocalData();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Read = _ => completion.Task;
        var view = new LiveExchangeRateSettingsViewModel(service, session, local);
        var visit = view.OnNavigatedToAsync();
        local.InvalidateLifecycle();
        await view.OnNavigatedFromAsync();
        completion.SetResult(service.Status);
        await visit;
        var readCount = service.StatusCalls;
        session.PublishStatusChanged();

        Assert.Empty(view.Quotes);
        Assert.Empty(view.KeyStatus);
        Assert.Equal(readCount, service.StatusCalls);
    }

    [Fact]
    public async Task StaleQuotaResponse_DisclosesExactAgeAndRetainsAllQuotes()
    {
        var service = new RecordingLiveRateService
        {
            Status = LiveRateTestData.Status(stale: true, error: LiveExchangeRateError.QuotaReached),
        };
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession());
        await view.OnNavigatedToAsync();

        Assert.Contains("stale", view.RateStatus);
        Assert.Contains("quota", view.RateStatus);
        Assert.Contains("UTC", view.AsOfText);
        Assert.Contains("Next allowed retry", view.NextUpdateText);
        Assert.Equal(5, view.Quotes.Count);
    }

    [Fact]
    public async Task UnexpectedFailure_NeverDisplaysRawProviderException()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession
        {
            Refresh = _ => throw new InvalidOperationException("sensitive provider URL and credential"),
        };
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        await view.RefreshRatesCommand.ExecuteAsync(null);

        Assert.DoesNotContain("sensitive", view.ActionStatus);
        Assert.DoesNotContain("credential", view.ActionStatus);
        Assert.Contains("could not be updated", view.ActionStatus);
    }

    [Fact]
    public async Task RemoveKey_DisablesLiveValuationsWhileRetainingPublicCache()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        await view.RemoveApiKeyCommand.ExecuteAsync(null);

        Assert.False(view.IsLiveEnabled);
        Assert.False(view.HasApiKey);
        Assert.Equal(5, view.Quotes.Count);
        Assert.Contains("manual", view.RateStatus);
        Assert.Equal(0, session.RefreshCalls);
    }

    [Theory]
    [InlineData(LiveExchangeRateError.ConfigurationLoading)]
    [InlineData(LiveExchangeRateError.SecureStorageUnavailable)]
    public async Task UnknownProtectedConnection_BlocksDirectMutationsWithoutInferringAbsentKey(
        LiveExchangeRateError error)
    {
        var status = LiveRateTestData.Status(enabled: false, hasKey: false,
            validation: LiveExchangeRateKeyValidationState.NotConfigured, error: error) with
        {
            IsConfigurationLoaded = false,
            Quotes = [],
            AsOfUtc = null,
            LastFetchUtc = null,
            NextUpdateUtc = null,
        };
        var service = new RecordingLiveRateService { Status = status };
        var session = new RecordingLiveRateSession();
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();

        Assert.False(view.IsConfigurationLoaded);
        Assert.False(view.CanManageConnection);
        Assert.DoesNotContain("No provider key", view.KeyStatus);
        Assert.DoesNotContain("Live rates are off", view.RateStatus);
        Assert.Contains("manual rates", view.RateStatus);
        Assert.Empty(view.Quotes);

        view.ApiKeyDraft = new string('u', 24);
        await view.SaveApiKeyCommand.ExecuteAsync(null);
        await view.RemoveApiKeyCommand.ExecuteAsync(null);
        await view.ToggleEnabledCommand.ExecuteAsync(null);
        await view.RefreshRatesCommand.ExecuteAsync(null);

        Assert.Empty(view.ApiKeyDraft);
        Assert.Equal(0, service.ReplaceCalls);
        Assert.Equal(0, service.RemoveCalls);
        Assert.Equal(0, service.EnableCalls);
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, session.RefreshCalls);
        Assert.Equal(0, session.ConfigurationChanges);
        Assert.Equal(status, service.Status);
    }

    [Fact]
    public async Task UnavailableStorage_WithQualifiedConfiguration_RetainsKnownConnectionAndCache()
    {
        var service = new RecordingLiveRateService
        {
            Status = LiveRateTestData.Status(error: LiveExchangeRateError.SecureStorageUnavailable),
        };
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession());
        await view.OnNavigatedToAsync();

        Assert.True(view.IsConfigurationLoaded);
        Assert.True(view.IsLiveEnabled);
        Assert.True(view.HasApiKey);
        Assert.Contains("saved and validated", view.KeyStatus);
        Assert.Contains("storage is unavailable", view.RateStatus);
        Assert.Contains("UTC", view.AsOfText);
        Assert.Equal(5, view.Quotes.Count);
    }

    [Fact]
    public async Task LocalConnectionCheck_ProjectsLateLoadedStateWithoutProviderRequest()
    {
        var service = new RecordingLiveRateService
        {
            Status = LiveRateTestData.Status(error: LiveExchangeRateError.ConfigurationLoading) with
            { IsConfigurationLoaded = false },
        };
        var session = new RecordingLiveRateSession();
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        Assert.False(view.CanManageConnection);

        service.Status = LiveRateTestData.Status();
        await view.CheckProtectedConnectionCommand.ExecuteAsync(null);

        Assert.True(view.CanManageConnection);
        Assert.True(view.IsLiveEnabled);
        Assert.True(view.HasApiKey);
        Assert.Equal(5, view.Quotes.Count);
        Assert.Equal(2, service.StatusCalls);
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, session.RefreshCalls);
        Assert.Equal(0, session.ConfigurationChanges);
    }

    [Fact]
    public async Task LocalConnectionCheck_DoesNotSupersedeInFlightSave()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Replace = (_, _) => completion.Task;
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        var readCount = service.StatusCalls;
        view.ApiKeyDraft = new string('b', 24);
        var save = view.SaveApiKeyCommand.ExecuteAsync(null);
        Assert.True(view.IsBusy);

        await view.CheckProtectedConnectionCommand.ExecuteAsync(null);
        Assert.Equal(readCount, service.StatusCalls);
        completion.SetResult(service.Status with { KeyValidationState = LiveExchangeRateKeyValidationState.Pending });
        await save;

        Assert.False(view.IsBusy);
        Assert.Contains("awaits validation", view.KeyStatus);
        Assert.Equal(1, session.ConfigurationChanges);
        Assert.Equal(0, session.RefreshCalls);
    }

    [Fact]
    public async Task QualifiedCachedStatus_ProjectsBeforeDelayedStatusRead()
    {
        var service = new RecordingLiveRateService();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Read = _ => completion.Task;
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession());

        var visit = view.OnNavigatedToAsync();

        Assert.False(visit.IsCompleted);
        Assert.True(view.IsConfigurationLoaded);
        Assert.True(view.IsLiveEnabled);
        Assert.True(view.HasApiKey);
        Assert.Equal(5, view.Quotes.Count);
        completion.SetResult(service.Status);
        await visit;
        Assert.Equal(0, service.RefreshCalls);
    }

    [Fact]
    public async Task BusyNotification_DrainsActualCachedStateAfterOlderTimeoutWithoutFalseSuccess()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Replace = (_, _) => completion.Task;
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        var previous = service.Status;
        var readCount = service.StatusCalls;
        view.ApiKeyDraft = new string('l', 24);
        var save = view.SaveApiKeyCommand.ExecuteAsync(null);
        Assert.True(view.IsBusy);

        service.Status = previous with { KeyValidationState = LiveExchangeRateKeyValidationState.Pending };
        session.PublishStatusChanged();
        Assert.Contains("saved and validated", view.KeyStatus);
        completion.SetResult(previous with { Error = LiveExchangeRateError.SecureStorageUnavailable });
        await save;

        Assert.False(view.IsBusy);
        Assert.Contains("awaits validation", view.KeyStatus);
        Assert.Contains("storage is unavailable", view.ActionStatus);
        Assert.DoesNotContain("Key saved", view.ActionStatus);
        Assert.Equal(5, view.Quotes.Count);
        Assert.Equal(readCount, service.StatusCalls);
        Assert.Equal(1, session.ConfigurationChanges);
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, session.RefreshCalls);
    }

    [Fact]
    public async Task Departure_DiscardsPendingBusyNotificationAndLateTimeoutPresentation()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var completion = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Replace = (_, _) => completion.Task;
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        var previous = service.Status;
        var readCount = service.StatusCalls;
        view.ApiKeyDraft = new string('d', 24);
        var save = view.SaveApiKeyCommand.ExecuteAsync(null);
        service.Status = previous with { KeyValidationState = LiveExchangeRateKeyValidationState.Pending };
        session.PublishStatusChanged();

        await view.OnNavigatedFromAsync();
        completion.SetResult(previous with { Error = LiveExchangeRateError.SecureStorageUnavailable });
        await save;

        Assert.False(view.IsBusy);
        Assert.False(view.IsConfigurationLoaded);
        Assert.Empty(view.ApiKeyDraft);
        Assert.Empty(view.KeyStatus);
        Assert.Empty(view.RateStatus);
        Assert.Empty(view.ActionStatus);
        Assert.Empty(view.Quotes);
        Assert.Equal(readCount, service.StatusCalls);
        Assert.Equal(0, session.ConfigurationChanges);
        Assert.Equal(0, service.RefreshCalls);
        Assert.Equal(0, session.RefreshCalls);
    }

    [Fact]
    public async Task TimedOutRateUpdate_PreservesCacheAndDisclosesGenericOutcomeWithoutSuccess()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession
        {
            Refresh = _ => Task.FromResult(service.Status with { Error = LiveExchangeRateError.TimedOut }),
        };
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();

        await view.RefreshRatesCommand.ExecuteAsync(null);

        Assert.False(view.IsBusy);
        Assert.Contains("The rate update timed out", view.ActionStatus);
        Assert.Contains("last good cache is retained", view.ActionStatus);
        Assert.Contains("late completion may still arrive", view.ActionStatus);
        Assert.DoesNotContain("provider timed out", view.ActionStatus);
        Assert.DoesNotContain("Rate status checked", view.ActionStatus);
        Assert.Equal(5, view.Quotes.Count);
        Assert.Equal(1, session.RefreshCalls);
        Assert.Equal(0, service.RefreshCalls);
    }
    [Theory]
    [InlineData("replace")]
    [InlineData("enable")]
    [InlineData("remove")]
    [InlineData("refresh")]
    public async Task OriginalAction_BoundedUiObservationDoesNotReleaseActualProviderOrWork(string kind)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(enabled: false) };
        var session = new RecordingLiveRateSession();
        var time = new LiveRateTimeProvider();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var view = new LiveExchangeRateSettingsViewModel(service, session, work: work, timeProvider: time);
        var release = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? observer = null;
        LiveExchangeRateSettingsViewModel.OriginalProviderAction? original = null;
        Exception? observation = null;
        try
        {
            await view.OnNavigatedToAsync();
            service.OriginalTasks.Clear();
            service.Replace = (_, _) => release.Task;
            service.Enable = (_, _) => release.Task;
            service.Remove = _ => release.Task;
            session.Refresh = _ => release.Task;
            view.ApiKeyDraft = new string('p', 24);
            observer = kind switch
            {
                "replace" => view.SaveApiKeyCommand.ExecuteAsync(null),
                "enable" => view.ToggleEnabledCommand.ExecuteAsync(null),
                "remove" => view.RemoveApiKeyCommand.ExecuteAsync(null),
                _ => view.RefreshRatesCommand.ExecuteAsync(null)
            };
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody;
            original = Assert.IsType<LiveExchangeRateSettingsViewModel.OriginalProviderAction>(view.CurrentOriginalAction);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.RecoveryAction!, original.ActualFullTask!, view.LastOriginalActionCustody!.ActionBodyTask!, originalObservation!);
            Assert.NotSame(original.Observer.Task, custody!.ActionBodyTask);
            Assert.NotSame(original.ActualFullTask, custody.ActionBodyTask);
            Assert.Same(release.Task, Assert.Single(original.ActualProviderTasks));
            Assert.Same(original.ActualFullTask, original.RecoveryAction!.ActualFullTask);
            Assert.NotSame(observer, original.ActualFullTask);
            OriginalTaskObservationAssertions.AssertBinding(original.ActualFullTask!, originalObservation!);
            time.Advance(TimeSpan.FromSeconds(kind == "refresh" ? 17 : 4));
            time.FireObservationTimers();
            await observer;
            Assert.False(original.ActualFullTask!.IsCompleted);
            Assert.False(custody!.ActionBodyTask!.IsCompleted); Assert.True(custody.HasOriginalCustody);
            Assert.False(view.IsBusy);
            Assert.Contains("not confirmed", view.ActionStatus);
            Assert.Equal(0, service.LegacyCalls);
            Assert.Equal(0, session.LegacyCalls);
            Assert.Equal(kind == "refresh" ? 1 : 0, session.RefreshCalls);
            Assert.DoesNotContain(new string('p', 24),
                System.Text.Json.JsonSerializer.Serialize(original.RecoveryAction.Captured.ImmutablePayload));
            var drain = work.CloseAdmission();
            Assert.False(drain.IsCompleted);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            release.TrySetResult(service.Status with { Enabled = true });
            await OriginalUiTaskSettlement.JoinAsync(observation,
                new Task?[] { observer, original?.ActualFullTask, originalObservation?.ActualObserverTask, custody?.ActionBodyTask, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask }, work: work);
        }
        Assert.True(custody!.HasOriginalCustody);
    }

    [Fact]
    public async Task ExpiredEnableDecision_NeverStartsALateSecondRefresh()
    {
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(enabled: false) };
        var session = new RecordingLiveRateSession();
        var time = new LiveRateTimeProvider();
        var view = new LiveExchangeRateSettingsViewModel(service, session, timeProvider: time);
        await view.OnNavigatedToAsync();
        var release = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Enable = (_, _) => release.Task;
        var observer = view.ToggleEnabledCommand.ExecuteAsync(null);
        var original = view.CurrentOriginalAction!;
        Exception? observation = null;
        try
        {
            time.Advance(TimeSpan.FromSeconds(5)); time.FireObservationTimers();
            await original.Observer.Task; // Bounded UI decision, not the null-work outside caller.
            Assert.False(observer.IsCompleted);
            OriginalTaskObservationAssertions.AssertBinding(original.ActualFullTask!, original.FullTaskObservation!);
            Assert.False(original.ActualFullTask!.IsCompleted);
            Assert.Equal(0, session.RefreshCalls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(service.Status with { Enabled = true });
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original.ActualFullTask, original.FullTaskObservation?.ActualObserverTask });
        }
        Assert.Equal(0, session.RefreshCalls);
    }

    [Fact]
    public async Task PublicationPrecedesThrowingPresentationAndPreservesOriginalFailure()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
        var service = new RecordingLiveRateService();
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession());
        await view.OnNavigatedToAsync();
        var failure = new InvalidOperationException("synthetic presentation failure");
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(view.IsBusy) && view.IsBusy) throw failure;
        };
        view.ApiKeyDraft = new string('p', 24);
        Task? observer = null;
        LiveExchangeRateSettingsViewModel.OriginalProviderAction? original = null;
        var verified = new HashSet<Task>();
        Exception? observation = null;
        try
        {
            observer = view.SaveApiKeyCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody;
            original = view.CurrentOriginalAction!;
            await observer;
            Assert.Same(original.ActualFullTask, original.RecoveryAction!.ActualFullTask);
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => original.ActualFullTask!));
            Assert.Same(failure, original.FirstFailure);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.RecoveryAction!, original.ActualFullTask!, view.LastOriginalActionCustody!.ActionBodyTask!, originalObservation!);
            Assert.Null(custody!.FirstCaughtActionFailure); // Receiver/observer own the body failure; no outer wiring catch ran.
            Assert.Same(failure, custody.ActionFrame!.FirstFailure);
            Assert.Same(failure, custody.ActionObserver!.OriginalFailure);
            Assert.Same(original.ActualFullTask, custody.ActionBodyTask);
            Assert.Equal(0, service.ReplaceCalls);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
            Assert.DoesNotContain("synthetic", view.ActionStatus);
            verified.Add(original.ActualFullTask!); verified.Add(custody!.ActionBodyTask!);
        }
        catch (Exception error) { observation = error; }
        finally { originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation; await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original?.ActualFullTask, custody?.ActionBodyTask, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask }, verified); }
    }

    [Fact]
    public async Task DepartureDetachesBeforeThrowingRealVisitCallbackAndKeepsOldActionSession()
    {
        var service = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var view = new LiveExchangeRateSettingsViewModel(service, session);
        await view.OnNavigatedToAsync();
        var release = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Replace = (_, _) => release.Task;
        view.ApiKeyDraft = new string('q', 24);
        var observer = view.SaveApiKeyCommand.ExecuteAsync(null);
        var original = view.CurrentOriginalAction!;
        var visit = (Kanakkupilla.UI.Services.PresentationVisit)typeof(LiveExchangeRateSettingsViewModel)
            .GetField("_visit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
        using var callback = visit.Token.Register(() => throw new InvalidOperationException("synthetic departure callback"));
        Task? departure = null;
        Exception? observation = null;
        try
        {
            Assert.Throws<AggregateException>(() => { departure = view.OnNavigatedFromAsync(); });
            Assert.Null(view.CurrentOriginalAction);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            Assert.False(original.ActualFullTask!.IsCompleted);
            await view.OnNavigatedToAsync();
            var next = view.CaptureRawRecoverySnapshot();
            Assert.NotSame(next.OriginalSession, original.RecoveryAction!.Captured.OriginalSession);
            Assert.DoesNotContain(new string('q', 24), System.Text.Json.JsonSerializer.Serialize(next.ImmutablePayload));
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(service.Status);
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original.ActualFullTask, departure });
        }
        Assert.Equal(0, session.ConfigurationChanges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualWorkClosingOrCapacityRefusalHasZeroProviderEntry(bool capacity)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: 1);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? occupied = capacity ? work.RunAsync(_ => gate.Task) : null;
        if (!capacity) await work.CloseAdmission();
        var service = new RecordingLiveRateService();
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession(), work: work);
        Exception? observation = null;
        Task? refused = null, entering = null;
        var verified = new HashSet<Task>();
        try
        {
            entering = view.OnNavigatedToAsync();
            originalObservation = view.LastOriginalFullTaskObservation;
            await entering;
            refused = view.CurrentOriginalAction?.ActualFullTask;
            if (refused is not null)
            {
                await Assert.ThrowsAnyAsync<Exception>(() => refused);
                verified.Add(refused);
            }
            if (capacity)
            {
                var refusedObservation = Assert.IsType<Kanakkupilla.UI.Recovery.OriginalActionFullTaskObserver>(view.LastOriginalFullTaskObservation);
                Assert.False(refusedObservation.ObserverEntered);
                Assert.Null(refusedObservation.ActualOriginalTask);
                Assert.Null(view.CurrentOriginalAction);
                Assert.Null(view.LastOriginalActionCustody); Assert.False(view.HasDraftRecoveryAdapter);
                var actualRefusal = await Record.ExceptionAsync(() => refusedObservation.ActualObserverTask!);
                Assert.Same(actualRefusal, refusedObservation.ObserverAdmissionFailure);
                Assert.False(string.IsNullOrWhiteSpace(view.ActionStatus));
                verified.Add(refusedObservation.ActualObserverTask!);
            }
            Assert.Equal(0, service.StatusCalls);
            Assert.Equal(0, service.ReplaceCalls);
            Assert.False(view.IsBusy);
            Assert.Null(view.CurrentOriginalAction?.ActualReturnedStatus);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originalObservation ??= view.LastOriginalFullTaskObservation;
            gate.TrySetResult();
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { occupied, refused, entering, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask }, verified, work: work);
        }
    }


    [Fact]
    public async Task ActualNullChildReturnIsDistinctFromAnUnobservedFaultAfterUiTimeout()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<FxFormRawInput>.OriginalWork? custody = null;
        var service = new RecordingLiveRateService();
        var time = new LiveRateTimeProvider();
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession(), timeProvider: time);
        await view.OnNavigatedToAsync();
        var release = new TaskCompletionSource<LiveExchangeRateStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Replace = (_, _) => release.Task;
        view.ApiKeyDraft = new string('n', 24);
        Task? observer = null;
        LiveExchangeRateSettingsViewModel.OriginalProviderAction? original = null;
        Exception? observation = null;
        try
        {
            observer = view.SaveApiKeyCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody;
            original = view.CurrentOriginalAction!;
            Assert.Same(release.Task, Assert.Single(original.ActualProviderTasks));
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, original.RecoveryAction!, original.ActualFullTask!, view.LastOriginalActionCustody!.ActionBodyTask!, originalObservation!);
            Assert.Same(original.ActualFullTask, custody!.ActionBodyTask);
            Assert.NotSame(original.Observer.Task, custody.ActionBodyTask);
            time.Advance(TimeSpan.FromSeconds(5));
            time.FireObservationTimers();
            await original.Observer.Task; // Bounded UI decision, not the null-work outside caller.
            Assert.False(observer.IsCompleted);
            OriginalTaskObservationAssertions.AssertBinding(original.ActualFullTask!, originalObservation!);
            Assert.False(original.ActualFullTask!.IsCompleted);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            release.TrySetResult(null!); // A real nullable runtime seam, not an absent observation.
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original?.ActualFullTask, originalObservation?.ActualObserverTask, custody?.ActionBodyTask, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, release.Task });
        }
        Assert.NotNull(original);
        Assert.True(original.ActualChildReturnObserved);
        Assert.Null(original.ActualReturnedStatus);
        Assert.True(original.RecoveryAction!.OriginalReturnObserved);
        Assert.Null(original.RecoveryAction.ActualReturnedValue);
        Assert.Null(await original.ActualFullTask!);
        Assert.True(custody!.HasOriginalCustody); Assert.Same(original, custody.ActionReceiver);
    }

    [Fact]
    public async Task SafeActualChildReturnSurvivesLaterThrowingFxPresentation()
    {
        var service = new RecordingLiveRateService { Status = LiveRateTestData.Status(enabled: false, hasKey: false) };
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession());
        await view.OnNavigatedToAsync();
        var returned = LiveRateTestData.Status();
        service.Replace = (_, _) => Task.FromResult(returned);
        var failure = new InvalidOperationException("synthetic post-return presentation failure");
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(view.IsLiveEnabled) && view.IsLiveEnabled) throw failure;
        };
        view.ApiKeyDraft = new string('r', 24);
        var observer = view.SaveApiKeyCommand.ExecuteAsync(null);
        var original = view.CurrentOriginalAction!;
        Exception? observation = null;
        var verified = new HashSet<Task>();
        try
        {
            await observer;
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => original.ActualFullTask!));
            Assert.True(original.ActualChildReturnObserved);
            Assert.Same(returned, original.ActualReturnedStatus);
            Assert.True(original.RecoveryAction!.OriginalReturnObserved);
            Assert.Same(returned, original.RecoveryAction.ActualReturnedValue);
            Assert.Same(failure, original.FirstFailure);
            verified.Add(original.ActualFullTask!);
        }
        catch (Exception assertion) { observation = assertion; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original.ActualFullTask }, verified); }
    }

    [Fact]
    public async Task ReentrantDepartureBeforeFxProviderEntryReturnsOnlySuccessfulFullNoopNull()
    {
        var service = new RecordingLiveRateService();
        var view = new LiveExchangeRateSettingsViewModel(service, new RecordingLiveRateSession());
        await view.OnNavigatedToAsync();
        LiveExchangeRateSettingsViewModel.OriginalProviderAction? original = null;
        Task? departure = null;
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(view.IsBusy) || !view.IsBusy) return;
            original = view.CurrentOriginalAction!;
            departure = view.OnNavigatedFromAsync();
        };
        view.ApiKeyDraft = new string('s', 24);
        var observer = view.SaveApiKeyCommand.ExecuteAsync(null);
        Exception? observation = null;
        try
        {
            await observer;
            Assert.NotNull(original);
            Assert.Null(await original!.ActualFullTask!);
            Assert.Empty(original.ActualProviderTasks);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
            Assert.Equal(0, service.ReplaceCalls);
            Assert.Null(view.CurrentOriginalAction);
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original?.ActualFullTask, departure }); }
    }


}

// A cache callback surrounds the real existing receiver; every async method returns
// that receiver's literal Task. No replacement UI/provider task or credential store.
internal sealed class NextThreeCachedReadRates(RecordingLiveRateService original, Action read)
    : ILiveExchangeRateService, ILiveExchangeRateOriginalOperations
{
    public event EventHandler? ConfigurationStateChanged { add => original.ConfigurationStateChanged += value; remove => original.ConfigurationStateChanged -= value; }
    public LiveExchangeRateStatusDto GetCachedStatus() { read(); return original.GetCachedStatus(); }
    public Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default) => original.GetStatusAsync(ct);
    public Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string key, CancellationToken ct = default) => original.ReplaceApiKeyAsync(key, ct);
    public Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default) => original.SetEnabledAsync(enabled, ct);
    public Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default) => original.RemoveApiKeyAsync(ct);
    public Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default) => original.ClearLocalConfigurationAsync(ct);
    public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default) => original.RefreshAsync(ct);
    public Task<LiveExchangeRateStatusDto> BeginGetStatusAsync(CancellationToken ct = default) => original.BeginGetStatusAsync(ct);
    public Task<LiveExchangeRateStatusDto> BeginReplaceApiKeyAsync(string key, CancellationToken ct = default) => original.BeginReplaceApiKeyAsync(key, ct);
    public Task<LiveExchangeRateStatusDto> BeginSetEnabledAsync(bool enabled, CancellationToken ct = default) => original.BeginSetEnabledAsync(enabled, ct);
    public Task<LiveExchangeRateStatusDto> BeginRemoveApiKeyAsync(CancellationToken ct = default) => original.BeginRemoveApiKeyAsync(ct);
    public Task<LiveExchangeRateStatusDto> BeginClearLocalConfigurationAsync(CancellationToken ct = default) => original.BeginClearLocalConfigurationAsync(ct);
    public Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken ct = default) => original.BeginRefreshAsync(ct);
}
