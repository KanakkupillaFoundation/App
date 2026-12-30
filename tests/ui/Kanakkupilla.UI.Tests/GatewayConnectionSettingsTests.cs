using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed partial class GatewayConnectionSettingsTests
{
    [Fact]
    public async Task GatewayEntry51_GenuineInactiveConfiguredInputSurvivesCachedOnlyEntry()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(); var capturedWork = new NextThreeWorkCapture(work);
            var time = new LiveRateTimeProvider(); var connection = new Connection { Status = Loaded() }; var navigation = new Navigation();
            var local = new LocalData(); var state = new AppLockState(time); state.Configure(false);
            var lifetime = new GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var retained = new List<Task?>(); Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave;
                view.ServiceAddressDraft = "https://configured-incoming-gateway.invalid"; view.AccessTokenDraft = "configured incoming token"; view.ConsentDraft = true;
                var next = view.OnNavigatedToAsync(); retained.Add(next); await next;
                Assert.Equal("https://configured-incoming-gateway.invalid", view.ServiceAddressDraft); Assert.Equal("configured incoming token", view.AccessTokenDraft);
                Assert.True(view.ConsentDraft); Assert.False(view.CaptureRawRecoveryInput().RecipientDraftWasPrivacyCleared);
                Assert.False(view.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
                Assert.Equal(0, connection.LoadCalls + connection.SaveCalls + connection.CheckCalls + connection.DisableCalls + connection.ForgetCalls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                try { lifetime.Dispose(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    [Theory]
    [InlineData("entry", false)]
    [InlineData("entry", true)]
    [InlineData("departure", false)]
    [InlineData("departure", true)]
    [InlineData("reconcile", false)]
    [InlineData("reconcile", true)]
    public async Task GatewayTransition51_OldCleanupPreservesSuccessorDraftOperationAndSubscription(string route, bool held)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var time = new LiveRateTimeProvider(); var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
            var capturedWork = new NextThreeWorkCapture(work); var connection = new Connection { Status = Loaded() };
            var navigation = new Navigation(); var local = new LocalData(); var state = new AppLockState(time); state.Configure(false);
            var lifetime = new GatewayConnectionLifetime(connection, navigation); lifetime.Initialize();
            var stores = new OwnedEditorTestStores(); var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var view = new GatewayConnectionSettingsViewModel(connection, lifetime, state, local, work: capturedWork,
                timeProvider: time, formRecoveryStores: stores, recoveryRetentionScope: scope);
            var nextLoad = NewCompletion(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); Task? transition = null, nextEntry = null, nextCommand = null, nextFinalization = null;
            var fired = false; var published = false; var staleDraftNotices = 0; CancellationToken successorToken = default;
            void SetSuccessorDraft()
            { view.ServiceAddressDraft = "https://successor-gateway.invalid"; view.AccessTokenDraft = "successor exact token"; view.ConsentDraft = true; }
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (published && e.PropertyName is nameof(view.ServiceAddressDraft) or nameof(view.AccessTokenDraft) or nameof(view.ConsentDraft)) staleDraftNotices++;
                if (fired || e.PropertyName != nameof(view.DraftRecovery)) return;
                fired = true;
                Assert.Empty(view.ServiceAddressDraft); Assert.Empty(view.AccessTokenDraft); Assert.False(view.ConsentDraft); // Repeated active entry retires the old draft.
                SetSuccessorDraft(); nextEntry = view.OnNavigatedToAsync(); retained.Add(nextEntry); Assert.True(nextEntry.IsCompletedSuccessfully);
                if (held) { nextCommand = view.LoadConnectionCommand.ExecuteAsync(null); retained.Add(nextCommand); }
                SetSuccessorDraft(); published = true;
            };
            Exception? first = null;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial;
                view.ServiceAddressDraft = "https://original-gateway.invalid"; view.AccessTokenDraft = "original exact token"; view.ConsentDraft = true;
                _ = view.DraftRecovery; Assert.Equal(0, connection.LoadCalls);
                connection.Load = token => { successorToken = token; entered.TrySetResult(); return nextLoad.Task; };
                view.PropertyChanged += changed;
                if (route == "reconcile") view.ReconcileAfterLocalDataAction();
                else { transition = route == "entry" ? view.OnNavigatedToAsync() : view.OnNavigatedFromAsync(); retained.Add(transition); await transition; }
                Assert.True(fired); Assert.Equal("https://successor-gateway.invalid", view.ServiceAddressDraft);
                Assert.Equal("successor exact token", view.AccessTokenDraft); Assert.True(view.ConsentDraft); Assert.Equal(0, staleDraftNotices);
                if (held)
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); nextFinalization = view.LastOriginalRecoveryFinalizationTask;
                    Assert.False(nextCommand!.IsCompleted); Assert.True(view.IsBusy); Assert.False(successorToken.IsCancellationRequested);
                    Assert.Equal(1, connection.LoadCalls); nextLoad.TrySetResult(Connected()); await nextCommand;
                    if (nextFinalization is not null) await nextFinalization;
                }
                else Assert.Equal(0, connection.LoadCalls);
                Assert.Equal("successor exact token", view.AccessTokenDraft); Assert.Equal(0, staleDraftNotices);
                view.PropertyChanged -= changed;
                var newest = Connected() with { CheckedAtUtc = new DateTimeOffset(2026, 10, 3, 18, 0, 0, TimeSpan.Zero) };
                connection.Status = newest; connection.Publish();
                Assert.Contains(newest.CheckedAtUtc!.Value.ToLocalTime().ToString("g"), view.CheckedAtText);
                Assert.Equal(0, connection.CheckCalls + connection.SaveCalls + connection.DisableCalls + connection.ForgetCalls);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; nextLoad.TrySetResult(Connected());
                retained.AddRange([transition, nextEntry, nextCommand, nextFinalization, nextLoad.Task, view.LastOriginalRecoveryFinalizationTask]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                catch (Exception error) { first = error; }
                try { lifetime.Dispose(); }
                catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, [], work: work);
            }
        });
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<Avalonia.Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public async Task NonsecretRecoveryCopy_PreservesConsentWithoutRetainingClearedRecipientOrToken()
    {
        var context = new Context();
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = "  invalid unfinished recipient  ";
        context.View.AccessTokenDraft = "unfinished synthetic token";
        context.View.ConsentDraft = true;
        var snapshot = context.View.CaptureRawRecoverySnapshot();
        Assert.True(snapshot.ImmutablePayload.ImmutableRawInput.ConsentDraft);
        Assert.True(snapshot.ImmutablePayload.ImmutableRawInput.CredentialRequired);
        Assert.Empty(snapshot.ImmutablePayload.Submissions);
        Assert.DoesNotContain("synthetic", snapshot.ImmutablePayload.ImmutableRawInput.ToString());
        Assert.DoesNotContain("synthetic", System.Text.Json.JsonSerializer.Serialize(snapshot.ImmutablePayload));
        Assert.DoesNotContain("invalid unfinished recipient", System.Text.Json.JsonSerializer.Serialize(snapshot.ImmutablePayload));
        Assert.Equal("  invalid unfinished recipient  ", context.View.ServiceAddressDraft);
        Assert.Equal("unfinished synthetic token", context.View.AccessTokenDraft);
        Assert.Equal(0, context.Connection.LoadCalls);
        Assert.Equal(0, context.Connection.SaveCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
        await context.View.OnNavigatedFromAsync();
        Assert.Throws<InvalidOperationException>(() => context.View.CaptureRawRecoverySnapshot());
        var cleared = context.View.CaptureRawRecoveryInput();
        Assert.False(cleared.ConsentDraft);
        Assert.True(cleared.RecipientDraftWasPrivacyCleared);
        Assert.True(cleared.CredentialDraftWasPrivacyCleared);
        Assert.Empty(context.View.ServiceAddressDraft);
        Assert.Empty(context.View.AccessTokenDraft);
        context.View.ServiceAddressDraft = "new unfinished recipient";
        Assert.False(context.View.CaptureRawRecoveryInput().RecipientDraftWasPrivacyCleared);
        Assert.True(context.View.CaptureRawRecoveryInput().CredentialDraftWasPrivacyCleared);
        Assert.Empty(snapshot.ImmutablePayload.Submissions); // No wrapper action/frame is invented.
    }

    [Fact]
    public async Task RefusedSave_CopyDistinguishesTokenClearingFromUnclearedRecipient()
    {
        var context = new Context(); // Original form has not entered its navigation/configuration visit.
        context.View.ServiceAddressDraft = "unfinished synthetic recipient";
        context.View.AccessTokenDraft = "unfinished synthetic token";
        await context.View.SaveConnectionCommand.ExecuteAsync(null);
        Assert.Equal("unfinished synthetic recipient", context.View.ServiceAddressDraft);
        Assert.Empty(context.View.AccessTokenDraft);
        var copy = context.View.CaptureRawRecoveryInput();
        Assert.False(copy.RecipientDraftWasPrivacyCleared);
        Assert.True(copy.CredentialDraftWasPrivacyCleared);
        Assert.DoesNotContain("synthetic", System.Text.Json.JsonSerializer.Serialize(copy));
        Assert.Equal(0, context.Connection.SaveCalls);
    }

    [Fact]
    public async Task ConstructionNavigationAndForeground_NeverLoadProtectedSettingsOrCheckService()
    {
        var context = new Context();
        Assert.Equal(0, context.Connection.LoadCalls);
        await context.View.LoadConnectionCommand.ExecuteAsync(null);
        Assert.Equal(0, context.Connection.LoadCalls);
        await context.View.OnNavigatedToAsync();
        context.Lifetime.OnBackgrounded();
        context.Lifetime.OnForegrounded();
        await context.View.CheckConnectionCommand.ExecuteAsync(null);
        await context.View.OnNavigatedFromAsync();
        await context.View.OnNavigatedToAsync();

        Assert.Equal(0, context.Connection.LoadCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
        Assert.Equal(0, context.Connection.SaveCalls);
        Assert.False(context.View.CanCheck);
        Assert.True(context.View.CanLoad);
        Assert.Contains("unknown", context.View.TokenStatus);
        Assert.DoesNotContain("No access token", context.View.TokenStatus);
    }

    [Fact]
    public async Task ExplicitLoadAndCompleteSave_SendNoDiscoveryUntilExplicitCheck()
    {
        var context = new Context();
        await context.View.OnNavigatedToAsync();
        await context.View.LoadConnectionCommand.ExecuteAsync(null);
        Assert.Equal(1, context.Connection.LoadCalls);
        Assert.True(context.View.CanSave);
        Assert.False(context.View.CanCheck);

        var completion = NewCompletion();
        context.Connection.Save = (_, _, _, _) => completion.Task;
        context.View.ServiceAddressDraft = "https://example.org/services";
        context.View.AccessTokenDraft = new string('s', 32);
        context.View.ConsentDraft = true;
        var save = context.View.SaveConnectionCommand.ExecuteAsync(null);

        Assert.True(context.View.IsBusy);
        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Empty(context.View.ServiceAddressDraft);
        Assert.Equal("https://example.org/services/", context.Connection.SavedAddress);
        Assert.Equal(new string('s', 32), context.Connection.SavedSyntheticToken);
        Assert.Equal(0, context.Connection.CheckCalls);
        context.Connection.Status = Loaded();
        completion.SetResult(context.Connection.Status);
        await save;
        Assert.True(context.View.CanCheck);
        Assert.Equal(0, context.Connection.CheckCalls);

        await context.View.CheckConnectionCommand.ExecuteAsync(null);
        Assert.Equal(1, context.Connection.CheckCalls);
        Assert.Contains("no financial data", context.View.ActionStatus);
        Assert.Contains("no connected features", context.View.CapabilityStatus);
        Assert.NotEmpty(context.View.CheckedAtText);
    }

    [Theory]
    [InlineData(GatewayConfigurationKnowledge.Unknown, GatewayConnectionError.ConfigurationLoading)]
    [InlineData(GatewayConfigurationKnowledge.ProtectedStorageUnavailable, GatewayConnectionError.SecureStorageUnavailable)]
    public async Task UnknownProtectedState_FailsClosedWithoutInferringAbsentCredential(
        GatewayConfigurationKnowledge knowledge, GatewayConnectionError error)
    {
        var context = new Context();
        context.Connection.Status = Unknown() with { ConfigurationKnowledge = knowledge, Error = error };
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = "https://example.org/";
        context.View.AccessTokenDraft = new string('u', 32);
        await context.View.SaveConnectionCommand.ExecuteAsync(null);
        await context.View.DisableConnectionCommand.ExecuteAsync(null);
        await context.View.ForgetConnectionCommand.ExecuteAsync(null);
        await context.View.CheckConnectionCommand.ExecuteAsync(null);

        Assert.False(context.View.IsConfigurationLoaded);
        Assert.Contains("unknown", context.View.TokenStatus);
        Assert.DoesNotContain("No access token", context.View.TokenStatus);
        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Equal(0, context.Connection.SaveCalls);
        Assert.Equal(0, context.Connection.DisableCalls);
        Assert.Equal(0, context.Connection.ForgetCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
        Assert.Equal(0, context.Connection.LoadCalls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("existing token with whitespace is invalid")]
    public async Task ReplacementRequiresCompleteValidToken_WithoutImplicitReuse(string token)
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = "https://example.org/new-recipient";
        context.View.AccessTokenDraft = token;
        await context.View.SaveConnectionCommand.ExecuteAsync(null);

        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Empty(context.View.ServiceAddressDraft);
        Assert.Equal(0, context.Connection.SaveCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
        Assert.NotEmpty(context.View.ActionStatus);
        Assert.Equal(Loaded(), context.Connection.Status);
    }

    [Fact]
    public async Task UnsavedReplacementDraft_CannotCheckThePreviouslySavedRecipient()
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        context.View.ServiceAddressDraft = "https://example.org/new-recipient";
        context.View.AccessTokenDraft = new string('n', 32);

        Assert.False(context.View.CanCheck);
        await context.View.CheckConnectionCommand.ExecuteAsync(null);
        Assert.Equal(0, context.Connection.CheckCalls);
        Assert.Equal(0, context.Connection.SaveCalls);
        Assert.Equal(new string('n', 32), context.View.AccessTokenDraft);
        await context.View.LoadConnectionCommand.ExecuteAsync(null);
        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Empty(context.View.ServiceAddressDraft);
        Assert.Equal(0, context.Connection.CheckCalls);
    }

    [Fact]
    public async Task BackgroundWithoutPin_CancelsCheckClearsDraftsAndRejectsLateState()
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        var completion = NewCompletion();
        CancellationToken captured = default;
        context.Connection.Check = ct => { captured = ct; return completion.Task; };
        await context.View.OnNavigatedToAsync();
        var checking = context.View.CheckConnectionCommand.ExecuteAsync(null);
        context.View.AccessTokenDraft = new string('b', 32);
        context.View.ServiceAddressDraft = "https://example.org/private";
        var before = context.View.ConnectionStatus;

        var coordinator = new AppLifecycleCoordinator(context.LockState, context.Navigation,
            localDataOperations: context.LocalData, gatewayConnection: context.Lifetime);
        coordinator.OnBackgrounded();
        context.Connection.Status = Connected();
        context.Connection.Publish();
        completion.SetResult(context.Connection.Status);
        await checking;

        Assert.True(captured.IsCancellationRequested);
        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Empty(context.View.ServiceAddressDraft);
        Assert.Equal(before, context.View.ConnectionStatus);
        Assert.Empty(context.View.CheckedAtText);
        Assert.Empty(context.View.ActionStatus);
        Assert.False(context.View.IsBusy);
        Assert.False(context.View.CanLoad);
        Assert.True(context.LockState.IsUnlocked);
        var loads = context.Connection.LoadCalls;
        coordinator.OnForegrounded();
        Assert.True(context.View.CanLoad);
        Assert.False(context.View.CanSave);
        Assert.False(context.View.IsConfigurationLoaded);
        Assert.Equal(loads, context.Connection.LoadCalls);
        Assert.Equal(1, context.Connection.CheckCalls);
        Assert.Empty(context.View.CheckedAtText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DepartureOrDataReplacement_DiscardsLateLoadAndCurrentStateNotifications(bool depart)
    {
        var context = new Context();
        var completion = NewCompletion();
        context.Connection.Load = _ => completion.Task;
        await context.View.OnNavigatedToAsync();
        var loading = context.View.LoadConnectionCommand.ExecuteAsync(null);
        if (depart) await context.View.OnNavigatedFromAsync();
        else context.LocalData.InvalidateLifecycle();
        context.Connection.Status = Connected();
        context.Connection.Publish();
        completion.SetResult(context.Connection.Status);
        await loading;

        Assert.False(context.View.IsConfigurationLoaded);
        Assert.Empty(context.View.CheckedAtText);
        Assert.Empty(context.View.ActionStatus);
        Assert.False(context.View.IsBusy);
        Assert.Equal(1, context.Connection.LoadCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
    }

    [Fact]
    public async Task LockNavigation_InvalidatesDraftsAndCannotPublishLateCheck()
    {
        var context = new Context();
        context.LockState.Configure(true);
        context.LockState.Unlock();
        context.Connection.Status = Loaded();
        var completion = NewCompletion();
        context.Connection.Check = _ => completion.Task;
        await context.View.OnNavigatedToAsync();
        var checking = context.View.CheckConnectionCommand.ExecuteAsync(null);
        context.View.AccessTokenDraft = new string('l', 32);
        context.LockState.Lock();
        context.Navigation.NavigateAndClear<LockViewModel>();
        context.Connection.Status = Connected();
        context.Connection.Publish();
        completion.SetResult(context.Connection.Status);
        await checking;

        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Empty(context.View.CheckedAtText);
        Assert.Empty(context.View.ActionStatus);
        Assert.False(context.View.CanCheck);
        Assert.True(context.Connection.CancelCalls > 0);
    }

    [Fact]
    public async Task LateNativeSettlementUpdatesCachedState_WithoutConvertingTimeoutIntoSuccess()
    {
        var context = new Context();
        context.Connection.Status = Loaded(configured: false, consent: false);
        var completion = NewCompletion();
        context.Connection.Save = (_, _, _, _) => completion.Task;
        await context.View.OnNavigatedToAsync();
        var old = context.Connection.Status;
        context.View.ServiceAddressDraft = "https://example.org/";
        context.View.AccessTokenDraft = new string('t', 32);
        context.View.ConsentDraft = true;
        var saving = context.View.SaveConnectionCommand.ExecuteAsync(null);
        context.Connection.Status = Loaded();
        context.Connection.Publish();
        completion.SetResult(old with { Error = GatewayConnectionError.TimedOut });
        await saving;

        Assert.True(context.View.HasAccessToken);
        Assert.True(context.View.IsConnectionEnabled);
        Assert.Contains("timed out", context.View.ActionStatus);
        Assert.DoesNotContain("settings saved", context.View.ActionStatus);
        Assert.Equal(0, context.Connection.LoadCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
    }

    [Fact]
    public async Task TypedFailureAndUnexpectedException_NeverRevealAddressTokenOrResponse()
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        context.Connection.Check = _ => throw new InvalidOperationException("private-address raw-token response-body");
        await context.View.OnNavigatedToAsync();
        await context.View.CheckConnectionCommand.ExecuteAsync(null);

        Assert.Contains("could not be completed", context.View.ActionStatus);
        Assert.DoesNotContain("private-address", context.View.ActionStatus);
        Assert.DoesNotContain("raw-token", context.View.ActionStatus);
        Assert.DoesNotContain("response-body", context.View.ActionStatus);
        context.Connection.Check = _ => Task.FromResult(Loaded() with { Error = GatewayConnectionError.GatewayUnavailable });
        await context.View.CheckConnectionCommand.ExecuteAsync(null);
        Assert.Contains("unavailable", context.View.ActionStatus);
        Assert.DoesNotContain("disabled", context.View.ActionStatus);
    }

    [Fact]
    public async Task DisableForgetAndPostDataReconciliation_AreLocalExplicitActions()
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        await context.View.DisableConnectionCommand.ExecuteAsync(null);
        Assert.False(context.View.IsConnectionEnabled);
        Assert.True(context.View.HasAccessToken);
        await context.View.ForgetConnectionCommand.ExecuteAsync(null);
        Assert.False(context.View.HasConfiguration);
        Assert.False(context.View.HasAccessToken);
        context.View.AccessTokenDraft = new string('r', 32);
        context.LocalData.InvalidateLifecycle();
        context.View.ReconcileAfterLocalDataAction();

        Assert.Empty(context.View.AccessTokenDraft);
        Assert.Equal(1, context.Connection.DisableCalls);
        Assert.Equal(1, context.Connection.ForgetCalls);
        Assert.Equal(0, context.Connection.LoadCalls);
        Assert.Equal(0, context.Connection.CheckCalls);
    }

    [Fact]
    public void RequiredLifetimeComposition_FailsWithoutConnectionServiceAndDoesNoIoWhenResolved()
    {
        var navigation = new Navigation();
        var services = new ServiceCollection();
        services.AddSingleton<INavigationService>(navigation);
        services.AddSingleton<IGatewayConnectionLifetime, GatewayConnectionLifetime>();
        using (var incomplete = services.BuildServiceProvider())
            Assert.Throws<InvalidOperationException>(() => incomplete.GetRequiredService<IGatewayConnectionLifetime>());

        var connection = new Connection();
        services.AddSingleton<IOptionalGatewayConnectionService>(connection);
        using var provider = services.BuildServiceProvider();
        var lifetime = provider.GetRequiredService<IGatewayConnectionLifetime>();
        lifetime.Initialize();
        lifetime.OnForegrounded();
        Assert.Equal(0, connection.LoadCalls);
        Assert.Equal(0, connection.CheckCalls);
        lifetime.OnBackgrounded();
        Assert.Equal(1, connection.CancelCalls);
    }

    [Fact]
    public async Task SettingsChildReceivesBothRegisteredServices_AndDepartureClearsItsDraft()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var context = new Context();
            var settings = new SettingsViewModel(
                themeService: null!, setupService: null!, backupService: null!,
                personalDataExportService: null!, userFileService: null!, biometricUnlockService: null!,
                localizationService: null!, fontScalePreferences: null!, fontScaleService: null!,
                preferenceResetService: null!, navigationService: context.Navigation,
                timeProvider: TimeProvider.System, lockState: context.LockState,
                localDataOperations: context.LocalData, gatewayConnection: context.Connection,
                gatewayLifetime: context.Lifetime);
            var child = Assert.IsType<GatewayConnectionSettingsViewModel>(settings.GatewayConnection);
            await child.OnNavigatedToAsync();
            child.AccessTokenDraft = new string('d', 32);
            await settings.OnNavigatedFromAsync();

            Assert.Empty(child.AccessTokenDraft);
            Assert.False(child.CanLoad);
            Assert.Equal(0, context.Connection.LoadCalls);
            Assert.Equal(0, context.Connection.CheckCalls);
        });
    }

    [Fact]
    public async Task OptionalCancellationOrObserverFailure_CannotPreventDraftCleanupAndLock()
    {
        var context = new Context();
        context.LockState.Configure(true);
        context.LockState.Unlock();
        context.Connection.ThrowOnCancel = true;
        context.Lifetime.SensitiveDraftsInvalidated += () => throw new InvalidOperationException("optional observer failure");
        await context.View.OnNavigatedToAsync();
        context.View.AccessTokenDraft = new string('f', 32);
        var coordinator = new AppLifecycleCoordinator(context.LockState, context.Navigation,
            localDataOperations: context.LocalData, gatewayConnection: context.Lifetime);

        coordinator.OnBackgrounded();

        Assert.False(context.LockState.IsUnlocked);
        Assert.IsType<LockViewModel>(context.Navigation.CurrentView);
        Assert.Empty(context.View.AccessTokenDraft);
        Assert.False(context.View.CanLoad);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedNativeNotifications_RecheckNewestCacheAndLockBeforePublication(bool lockBeforeDrain)
    {
        var ui = HeadlessUnitTestSession.StartNew(typeof(GatewayConnectionSettingsTests));
        Task? firstPublisher = null, secondPublisher = null, disposal = null;
        var failures = new List<Exception>();
        void Keep(Exception failure)
        {
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        }
        void Attempt(Action action) { try { action(); } catch (Exception failure) { Keep(failure); } }
        void Join(Task? task)
        {
            if (task is not null) Attempt(() => task.GetAwaiter().GetResult());
        }
        try
        {
            await ui.Dispatch(() =>
            {
                var dispatcher = Dispatcher.UIThread;
                Context? context = null;
                try
                {
                    Assert.NotNull(Avalonia.Application.Current);
                    Assert.True(dispatcher.CheckAccess());
                    var current = new Context();
                    context = current;
                    current.LockState.Configure(true);
                    current.LockState.Unlock();
                    current.Connection.Status = Loaded();
                    current.View.OnNavigatedToAsync().GetAwaiter().GetResult();
                    var newest = Connected() with { CheckedAtUtc = new(2026, 10, 3, 14, 0, 0, TimeSpan.Zero) };
                    current.Connection.Status = Connected();
                    OriginalUiBackgroundWork.Start(current.Connection.Publish, out firstPublisher);
                    firstPublisher.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    current.Connection.Status = newest;
                    OriginalUiBackgroundWork.Start(current.Connection.Publish, out secondPublisher);
                    secondPublisher.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    Assert.Empty(current.View.CheckedAtText);
                    if (lockBeforeDrain)
                    {
                        current.LockState.Lock();
                        current.Navigation.NavigateAndClear<LockViewModel>();
                    }
                    dispatcher.RunJobs();

                    if (lockBeforeDrain) Assert.Empty(current.View.CheckedAtText);
                    else Assert.Contains(newest.CheckedAtUtc!.Value.ToLocalTime().ToString("g"), current.View.CheckedAtText);
                    Assert.Empty(current.View.ActionStatus);
                    Assert.Equal(0, current.Connection.LoadCalls);
                    Assert.Equal(0, current.Connection.CheckCalls);
                }
                catch (Exception failure) { Keep(failure); }
                finally
                {
                    // Original publishers settle before this application's dispatcher/event owners retire.
                    Join(firstPublisher);
                    Join(secondPublisher);
                    Attempt(() => dispatcher.RunJobs());
                    if (context is not null)
                    {
                        Attempt(() => context.View.OnNavigatedFromAsync().GetAwaiter().GetResult());
                        Attempt(context.Lifetime.Dispose);
                    }
                }
            }, CancellationToken.None);
        }
        catch (Exception failure) { Keep(failure); }
        finally
        {
            try { disposal = ui.DisposeAsync().AsTask(); }
            catch (Exception failure) { Keep(failure); }
            if (disposal is not null)
            {
                try { await disposal; }
                catch (Exception failure) { Keep(failure); }
            }
        }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original queued gateway fixture settlement failed.", failures);
    }

    private static TaskCompletionSource<GatewayConnectionStatusDto> NewCompletion()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static GatewayConnectionStatusDto Unknown()
        => new(GatewayConfigurationKnowledge.Unknown, GatewayConnectionState.Unknown,
            false, false, false, null, [], GatewayConnectionError.None);
    private static GatewayConnectionStatusDto Loaded(bool configured = true, bool consent = true)
        => new(GatewayConfigurationKnowledge.Loaded,
            !configured ? GatewayConnectionState.NotConfigured : !consent ? GatewayConnectionState.Disabled : GatewayConnectionState.ReadyToCheck,
            configured, consent, configured, null, [], GatewayConnectionError.None);
    private static GatewayConnectionStatusDto Connected()
        => Loaded() with { ConnectionState = GatewayConnectionState.Connected, CheckedAtUtc = new(2026, 10, 3, 12, 0, 0, TimeSpan.Zero) };

    private sealed class Context
    {
        public Connection Connection { get; } = new();
        public Navigation Navigation { get; } = new();
        public LocalData LocalData { get; } = new();
        public AppLockState LockState { get; } = new(TimeProvider.System);
        public GatewayConnectionLifetime Lifetime { get; }
        public GatewayConnectionSettingsViewModel View { get; }
        public Context(TimeProvider? timeProvider = null, IAppWorkLifetime? work = null,
            Innvt.Framework.AI.Abstractions.IProviderCapabilitySource? source = null,
            IFormRecoveryStoreFactory? formRecoveryStores = null)
        {
            LockState.Configure(false);
            Lifetime = new(Connection, Navigation);
            Lifetime.Initialize();
            View = new(Connection, Lifetime, LockState, LocalData, providerCapabilities: source, work: work, timeProvider: timeProvider, formRecoveryStores: formRecoveryStores);
        }
    }

    private sealed class Connection : IOptionalGatewayConnectionService, IOptionalGatewayOriginalOperations
    {
        public GatewayConnectionStatusDto Status { get; set; } = Unknown();
        public Func<CancellationToken, Task<GatewayConnectionStatusDto>>? Load { get; set; }
        public Func<string, string, bool, CancellationToken, Task<GatewayConnectionStatusDto>>? Save { get; set; }
        public Func<CancellationToken, Task<GatewayConnectionStatusDto>>? Check { get; set; }
        public int LoadCalls { get; private set; }
        public int SaveCalls { get; private set; }
        public int CheckCalls { get; private set; }
        public Func<CancellationToken, Task<GatewayConnectionStatusDto>>? Disable { get; set; }
        public Func<CancellationToken, Task<GatewayConnectionStatusDto>>? Forget { get; set; }
        public int DisableCalls { get; private set; }
        public int ForgetCalls { get; private set; }
        public int CancelCalls { get; private set; }
        public int LegacyCalls { get; private set; }
        public List<Task<GatewayConnectionStatusDto>> OriginalTasks { get; } = [];
        private Task<GatewayConnectionStatusDto> Original(Task<GatewayConnectionStatusDto> task)
        { OriginalTasks.Add(task); return task; }
        public Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default) { LegacyCalls++; return LoadConfigurationCoreAsync(ct); }
        public Task<GatewayConnectionStatusDto> SaveConfigurationAsync(string address, string token, bool consent, CancellationToken ct = default) { LegacyCalls++; return SaveConfigurationCoreAsync(address, token, consent, ct); }
        public Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default) { LegacyCalls++; return CheckCapabilitiesCoreAsync(ct); }
        public Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default) { LegacyCalls++; return DisableCoreAsync(ct); }
        public Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default) { LegacyCalls++; return ForgetCoreAsync(ct); }
        public Task<GatewayConnectionStatusDto> BeginLoadConfigurationAsync(CancellationToken ct = default) => Original(LoadConfigurationCoreAsync(ct));
        public Task<GatewayConnectionStatusDto> BeginSaveConfigurationAsync(string address, string token, bool consent, CancellationToken ct = default) => Original(SaveConfigurationCoreAsync(address, token, consent, ct));
        public Task<GatewayConnectionStatusDto> BeginCheckCapabilitiesAsync(CancellationToken ct = default) => Original(CheckCapabilitiesCoreAsync(ct));
        public Task<GatewayConnectionStatusDto> BeginDisableAsync(CancellationToken ct = default) => Original(DisableCoreAsync(ct));
        public Task<GatewayConnectionStatusDto> BeginForgetAsync(CancellationToken ct = default) => Original(ForgetCoreAsync(ct));

        public bool ThrowOnCancel { get; set; }
        public string? SavedAddress { get; private set; }
        public string? SavedSyntheticToken { get; private set; }
        public event EventHandler? StateChanged;
        public void Publish() => StateChanged?.Invoke(this, EventArgs.Empty);
        public GatewayConnectionStatusDto GetCachedStatus() => Status;
        private Task<GatewayConnectionStatusDto> LoadConfigurationCoreAsync(CancellationToken ct = default)
        {
            LoadCalls++;
            return Load?.Invoke(ct) ?? Task.FromResult(Status = Loaded(configured: false, consent: false));
        }
        private Task<GatewayConnectionStatusDto> SaveConfigurationCoreAsync(string baseAddress, string accessToken,
            bool consentEnabled, CancellationToken ct = default)
        {
            SaveCalls++;
            SavedAddress = baseAddress;
            SavedSyntheticToken = accessToken;
            return Save?.Invoke(baseAddress, accessToken, consentEnabled, ct)
                ?? Task.FromResult(Status = Loaded(consent: consentEnabled));
        }
        private Task<GatewayConnectionStatusDto> CheckCapabilitiesCoreAsync(CancellationToken ct = default)
        {
            CheckCalls++;
            return Check?.Invoke(ct) ?? Task.FromResult(Status = Connected());
        }
        private Task<GatewayConnectionStatusDto> DisableCoreAsync(CancellationToken ct = default)
        {
            DisableCalls++;
            if (Disable is not null) return Disable(ct);
            return Task.FromResult(Status = Loaded(consent: false));
        }
        private Task<GatewayConnectionStatusDto> ForgetCoreAsync(CancellationToken ct = default)
        {
            ForgetCalls++;
            if (Forget is not null) return Forget(ct);
            return Task.FromResult(Status = Loaded(configured: false, consent: false));
        }
        public void CancelPendingCheck()
        {
            CancelCalls++;
            if (ThrowOnCancel) throw new InvalidOperationException("optional cancellation failure");
        }
    }

    private sealed class LocalData : ILocalDataOperationCoordinator
    {
        public long Generation { get; private set; }
        public void InvalidateLifecycle() => Generation++;
        public ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default)
            => throw new InvalidOperationException("Gateway presentation must not enter the finance gate.");
    }

    private sealed class Navigation : INavigationService
    {
        public ViewModelBase? CurrentView { get; private set; }
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged;
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase => NavigateAndClear<TViewModel>();
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase => throw new NotSupportedException();
        public void NavigateTo(ViewModelBase view) { CurrentView = view; CurrentViewChanged?.Invoke(view); }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => NavigateTo((ViewModelBase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TViewModel)));
    }
    [Theory]
    [InlineData("load", 2)]
    [InlineData("save", 4)]
    [InlineData("disable", 4)]
    [InlineData("forget", 2)]
    [InlineData("check", 15)]
    public async Task OriginalGatewayObserverNeverReleasesEnteredProviderOrLeaksSubmittedInputs(string kind, int seconds)
    {
        var time = new LiveRateTimeProvider();
        var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime();
        var context = new Context(time, work);
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        context.Connection.OriginalTasks.Clear();
        var release = NewCompletion();
        context.Connection.Load = _ => release.Task;
        context.Connection.Save = (_, _, _, _) => release.Task;
        context.Connection.Disable = _ => release.Task;
        context.Connection.Forget = _ => release.Task;
        context.Connection.Check = _ => release.Task;
        const string submittedAddress = "https://synthetic-private-address.invalid";
        const string submittedToken = "synthetic-private-token-00000001";
        context.View.ServiceAddressDraft = kind == "check" ? string.Empty : submittedAddress;
        context.View.AccessTokenDraft = kind == "check" ? string.Empty : submittedToken;
        context.View.ConsentDraft = true;
        Task observer = kind switch
        {
            "load" => context.View.LoadConnectionCommand.ExecuteAsync(null),
            "save" => context.View.SaveConnectionCommand.ExecuteAsync(null),
            "disable" => context.View.DisableConnectionCommand.ExecuteAsync(null),
            "forget" => context.View.ForgetConnectionCommand.ExecuteAsync(null),
            _ => context.View.CheckConnectionCommand.ExecuteAsync(null)
        };
        var original = context.View.CurrentOriginalAction!;
        Exception? observation = null;
        try
        {
            Assert.Same(release.Task, Assert.Single(original.ActualProviderTasks));
            Assert.Same(original.ActualFullTask, original.RecoveryAction!.ActualFullTask);
            Assert.NotSame(observer, original.ActualFullTask);
            OriginalTaskObservationAssertions.AssertBinding(original.ActualFullTask!, original.FullTaskObservation!);
            time.Advance(TimeSpan.FromSeconds(seconds + 1));
            time.FireObservationTimers();
            await observer;
            Assert.False(original.ActualFullTask!.IsCompleted);
            Assert.False(context.View.IsBusy);
            Assert.Equal(0, context.Connection.LegacyCalls);
            var publicRaw = System.Text.Json.JsonSerializer.Serialize(original.RecoveryAction.Captured.ImmutablePayload);
            Assert.DoesNotContain(submittedAddress, publicRaw);
            Assert.DoesNotContain(submittedToken, publicRaw);
            Assert.Null(original.ActualReturnedStatus);
            Assert.False(work.CloseAdmission().IsCompleted);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(Connected());
            await OriginalUiTaskSettlement.JoinAsync(observation,
                new Task?[] { observer, original.ActualFullTask, original.FullTaskObservation?.ActualObserverTask }, work: work);
        }
        Assert.Equal(Connected(), original.ActualReturnedStatus);
    }

    [Fact]
    public async Task ForeignCapabilityReceiverRefusesWithoutStartingEitherHttpReceiver()
    {
        var foreign = new Connection { Status = Loaded() };
        var source = new GatewayProviderCapabilitySource(foreign);
        var context = new Context(source: source);
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        var observer = context.View.CheckConnectionCommand.ExecuteAsync(null);
        var original = context.View.CurrentOriginalAction!;
        Exception? observation = null;
        var verified = new HashSet<Task>();
        try
        {
            await observer;
            await Assert.ThrowsAsync<InvalidOperationException>(() => original.ActualFullTask!);
            Assert.Empty(original.ActualProviderTasks);
            Assert.Equal(0, context.Connection.CheckCalls);
            Assert.Equal(0, foreign.CheckCalls);
            Assert.DoesNotContain("receiver", context.View.ActionStatus);
            verified.Add(original.ActualFullTask!);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            await OriginalUiTaskSettlement.JoinAsync(observation,
                new Task?[] { observer, original.ActualFullTask }, verified);
        }
    }

    [Fact]
    public async Task GatewayDepartureDetachesBeforeThrowingVisitAndKeepsEnteredOriginal()
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        var release = NewCompletion();
        context.Connection.Save = (_, _, _, _) => release.Task;
        context.View.ServiceAddressDraft = "https://synthetic-private-address.invalid";
        context.View.AccessTokenDraft = "synthetic-private-token-for-held-save";
        context.View.ConsentDraft = true;
        var observer = context.View.SaveConnectionCommand.ExecuteAsync(null);
        var original = context.View.CurrentOriginalAction!;
        var visit = (PresentationVisit)typeof(GatewayConnectionSettingsViewModel)
            .GetField("_visit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(context.View)!;
        using var callback = visit.Token.Register(() => throw new InvalidOperationException("synthetic visit callback"));
        Task? departure = null;
        Exception? observation = null;
        try
        {
            Assert.NotNull(original);
            Assert.Equal(1, context.Connection.SaveCalls);
            Assert.Same(release.Task, Assert.Single(original.ActualProviderTasks));
            Assert.Throws<AggregateException>(() => { departure = context.View.OnNavigatedFromAsync(); });
            Assert.Null(context.View.CurrentOriginalAction);
            Assert.Throws<InvalidOperationException>(() => context.View.CaptureRawRecoverySnapshot());
            Assert.False(original.ActualFullTask!.IsCompleted);
            await context.View.OnNavigatedToAsync();
            Assert.NotSame(original.RecoveryAction!.Captured.OriginalSession,
                context.View.CaptureRawRecoverySnapshot().OriginalSession);
            Assert.DoesNotContain("synthetic-private", System.Text.Json.JsonSerializer.Serialize(context.View.CaptureRawRecoveryInput()));
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(Loaded());
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original?.ActualFullTask, release.Task, departure });
        }
    }

    [Fact]
    public async Task GatewayPublicationIsOriginalAndLateChildFailureSurvivesUiTimeout()
    {
        var time = new LiveRateTimeProvider();
        var context = new Context(time);
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        var release = NewCompletion();
        context.Connection.Forget = _ => release.Task;
        var observer = context.View.ForgetConnectionCommand.ExecuteAsync(null);
        var original = context.View.CurrentOriginalAction!;
        var failure = new InvalidOperationException("synthetic producer failure");
        Exception? observation = null;
        var verified = new HashSet<Task>();
        try
        {
            time.Advance(TimeSpan.FromSeconds(3));
            time.FireObservationTimers();
            await original.Observer.Task; // Bounded UI decision, not the null-work outside caller.
            Assert.False(observer.IsCompleted);
            OriginalTaskObservationAssertions.AssertBinding(original.ActualFullTask!, original.FullTaskObservation!);
            Assert.False(original.ActualFullTask!.IsCompleted);
            release.TrySetException(failure);
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => original.ActualFullTask!));
            await observer; // Null-work caller joins exact full settlement and independent reporting.
            Assert.Same(failure, original.FirstFailure);
            Assert.Single(original.Failures);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
            Assert.DoesNotContain(failure.Message, context.View.ActionStatus);
            verified.Add(original.ActualFullTask!);
            verified.Add(release.Task);
        }
        catch (Exception assertion) { observation = assertion; }
        finally
        {
            release.TrySetException(failure);
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original.ActualFullTask, original.FullTaskObservation?.ActualObserverTask, release.Task }, verified);
        }
    }


    [Fact]
    public async Task GatewayActualNullChildReturnIsKnownOnlyAfterTheSameOriginalSettles()
    {
        var time = new LiveRateTimeProvider();
        var context = new Context(time);
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        var release = NewCompletion();
        context.Connection.Forget = _ => release.Task;
        var observer = context.View.ForgetConnectionCommand.ExecuteAsync(null);
        var original = context.View.CurrentOriginalAction!;
        Exception? observation = null;
        try
        {
            time.Advance(TimeSpan.FromSeconds(3));
            time.FireObservationTimers();
            await original.Observer.Task; // Bounded UI decision, not the null-work outside caller.
            Assert.False(observer.IsCompleted);
            OriginalTaskObservationAssertions.AssertBinding(original.ActualFullTask!, original.FullTaskObservation!);
            Assert.False(original.ActualFullTask!.IsCompleted);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult(null!);
            await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original.ActualFullTask, original.FullTaskObservation?.ActualObserverTask, release.Task });
        }
        Assert.True(original.ActualChildReturnObserved);
        Assert.Null(original.ActualReturnedStatus);
        Assert.True(original.RecoveryAction!.OriginalReturnObserved);
        Assert.Null(original.RecoveryAction.ActualReturnedValue);
        Assert.Null(await original.ActualFullTask!);
    }

    [Fact]
    public async Task GatewaySafeActualReturnIsRetainedBeforeThrowingPresentation()
    {
        var context = new Context();
        await context.View.OnNavigatedToAsync();
        var returned = Loaded();
        context.Connection.Load = _ => Task.FromResult(returned);
        var failure = new InvalidOperationException("synthetic post-return gateway presentation failure");
        context.View.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(context.View.IsConfigurationLoaded) && context.View.IsConfigurationLoaded) throw failure;
        };
        var observer = context.View.LoadConnectionCommand.ExecuteAsync(null);
        var original = context.View.CurrentOriginalAction!;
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
    public async Task GatewayReentrantDepartureBeforeEntryKeepsNoChildReturnUnknown()
    {
        var context = new Context();
        context.Connection.Status = Loaded();
        await context.View.OnNavigatedToAsync();
        GatewayConnectionSettingsViewModel.OriginalProviderAction? original = null;
        object? originalSnapshot = null;
        object? originalRaw = null;
        Task? actualTask = null;
        object? recoveryAction = null;
        Task? departure = null;
        context.View.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(context.View.IsBusy) || !context.View.IsBusy) return;
            original = context.View.CurrentOriginalAction!;
            originalSnapshot = original.Session.Current;
            originalRaw = original.Session.Current.ImmutablePayload.ImmutableRawInput;
            actualTask = original.ActualFullTask;
            recoveryAction = original.RecoveryAction;
            departure = context.View.OnNavigatedFromAsync();
        };
        var observer = context.View.ForgetConnectionCommand.ExecuteAsync(null);
        Exception? observation = null;
        try
        {
            await observer;
            Assert.NotNull(original);
            var session = original!.Session;
            var raw = session.Current.ImmutablePayload.ImmutableRawInput;
            Assert.Same(originalRaw, raw);
            Assert.Throws<InvalidOperationException>(() => session.AcceptInput(raw));
            Assert.Same(originalSnapshot, session.Current);
            Assert.Same(actualTask, original.ActualFullTask);
            Assert.Same(recoveryAction, original.RecoveryAction);
            Assert.Null(await original.ActualFullTask!);
            Assert.Empty(original.ActualProviderTasks);
            Assert.False(original.ActualChildReturnObserved);
            Assert.False(original.RecoveryAction!.OriginalReturnObserved);
            Assert.Equal(0, context.Connection.ForgetCalls);
            Assert.Null(context.View.CurrentOriginalAction);
        }
        catch (Exception failure) { observation = failure; }
        finally { await OriginalUiTaskSettlement.JoinAsync(observation, new Task?[] { observer, original?.ActualFullTask, departure }); }
    }


    [Fact]
    public async Task FirstObserverAdmissionRefusal_RetainsActualFailureWithoutConstructingGatewayAction()
    {
        using var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: 1);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var occupied = work.RunAsync(_ => release.Task);
        var context = new Context(work: work);
        try
        {
            await context.View.OnNavigatedToAsync(); // Deliberately memory-only navigation.
            await context.View.LoadConnectionCommand.ExecuteAsync(null); // Actual refused admission, normal optional return.
            var observation = Assert.IsType<Kanakkupilla.UI.Recovery.OriginalActionFullTaskObserver>(context.View.LastOriginalFullTaskObservation);
            Assert.False(observation.ObserverEntered);
            Assert.Null(observation.ActualOriginalTask); Assert.Null(observation.BeforeOriginalTaskFailure);
            Assert.Null(context.View.CurrentOriginalAction); Assert.Equal(0, context.Connection.LoadCalls);
            var refusal = await Record.ExceptionAsync(() => observation.ActualObserverTask!);
            Assert.Same(refusal, observation.ObserverAdmissionFailure);
            Assert.False(string.IsNullOrWhiteSpace(context.View.ActionStatus));
        }
        finally
        {
            release.TrySetResult(); await occupied;
            var drain = work.CloseAdmission(); await work.RequestStop(); await drain;
        }
    }

}
