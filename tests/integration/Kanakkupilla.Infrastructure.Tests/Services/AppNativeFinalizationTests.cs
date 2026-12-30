using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.Infrastructure.Tests.Services;

// Pure managed custody cases; fake native/provider tasks deliberately outlive caller waits.
// All cases are UNRUN. They do not activate SQLite, HTTP, platform APIs or a visual clock.
public sealed class AppNativeFinalizationTests
{
    [Fact]
    public async Task BoundedGatewayLoadWaitDoesNotRetireItsEnteredProtectedRead()
    {
        var work = new AppWorkLifetime();
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        var storage = new GatewayTestStorage { BeforeRead = () => { entered.SetResult(); release.Wait(); } };
        var time = new GatewayTestTimeProvider();
        var service = new OptionalGatewayConnectionService(storage, new GatewayTestClient(), time,
            new LocalDataOperationCoordinator(), work);
        var loading = service.LoadConfigurationAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            time.Advance(TimeSpan.FromSeconds(3));
            var abandonedWait = await loading.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(GatewayConfigurationKnowledge.Unknown, abandonedWait.ConfigurationKnowledge);
            var drain = work.CloseAsync();
            Assert.False(drain.IsCompleted);
            release.Set();
            await drain.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, storage.Reads);
            Assert.Equal(GatewayConfigurationKnowledge.Unknown, service.GetCachedStatus().ConfigurationKnowledge);
        }
        finally
        {
            release.Set();
            await work.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task TimedOutGatewayMutationStillOwnsActualWriteAndKeepsPersistedTruth()
    {
        var work = new AppWorkLifetime();
        var storage = new GatewayTestStorage();
        var time = new GatewayTestTimeProvider();
        var service = new OptionalGatewayConnectionService(storage, new GatewayTestClient(), time,
            new LocalDataOperationCoordinator(), work);
        await service.LoadConfigurationAsync();
        var entered = Signal();
        var release = Signal();
        storage.BeforeWrite = () => { entered.SetResult(); return release.Task; };
        var notifications = 0;
        service.StateChanged += (_, _) => Interlocked.Increment(ref notifications);
        var mutation = service.SaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(GatewayConnectionError.SecureStorageUnavailable,
            (await mutation.WaitAsync(TimeSpan.FromSeconds(5))).Error);
        var drain = work.CloseAsync();
        Assert.False(drain.IsCompleted);
        release.SetResult();
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(storage.Values.ContainsKey(GatewayFixture.StorageKey));
        Assert.True(service.GetCachedStatus().ConsentEnabled);
        Assert.Equal(0, notifications); // Closing UI does not consume a late worker publication.
    }

    [Fact]
    public async Task GatewayDeadlineIsOnlyACallerOutcomeUntilIgnoringProducerActuallyReturns()
    {
        var work = new AppWorkLifetime();
        var storage = new GatewayTestStorage();
        var time = new GatewayTestTimeProvider();
        var entered = Signal();
        var release = Signal<GatewayCapabilitiesResultDto>();
        CancellationToken actualToken = default;
        var client = new GatewayTestClient
        {
            Check = (_, _, token) => { actualToken = token; entered.SetResult(); return release.Task; },
        };
        var service = new OptionalGatewayConnectionService(storage, client, time,
            new LocalDataOperationCoordinator(), work);
        await service.SaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, true);
        var checking = service.CheckCapabilitiesAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal(GatewayConnectionError.TimedOut,
            (await checking.WaitAsync(TimeSpan.FromSeconds(5))).Error);
        Assert.True(actualToken.IsCancellationRequested);
        var drain = work.CloseAsync();
        Assert.False(drain.IsCompleted);
        release.SetResult(new GatewayCapabilitiesResultDto([], GatewayConnectionError.None));
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(service.GetCachedStatus().Capabilities);
        Assert.Equal(1, client.Calls);
    }

    [Fact]
    public async Task NotificationDrainIncludesTokenlessStaleScheduleCleanup()
    {
        var work = new AppWorkLifetime();
        var native = new PausedNotifications();
        var data = new NotificationData();
        var service = new LocalNotificationCoordinator(null!, null!, native, TimeProvider.System,
            dataAccess: data, work: work);
        var operation = service.RefreshAsync();
        await native.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEmpty(native.FirstRequests!);
        var drain = work.CloseAsync();
        native.FirstRelease.SetResult();
        await native.CleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(native.FirstToken.IsCancellationRequested);
        Assert.False(native.CleanupToken.CanBeCanceled);
        Assert.False(operation.IsCompleted);
        Assert.False(drain.IsCompleted);
        native.CleanupRelease.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(native.Scheduled);
        Assert.Equal(2, native.Replacements);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectAndAutomaticLiveRateTasksRemainOwnedAfterSessionRetirement(bool automatic)
    {
        var work = new AppWorkLifetime();
        var rates = new PausedRates { Status = Status(stale: automatic) };
        var time = new RecordingTime();
        var appLock = new AppLockState(time);
        appLock.Configure(false);
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);
        navigation.NavigateTo(new ProtectedView());
        using var session = new LiveExchangeRateSession(rates, new CurrentUser(), navigation, appLock,
            new LocalDataOperationCoordinator(), time, work);
        session.Initialize();
        session.MarkLocalDataReady();
        Task<LiveExchangeRateStatusDto>? direct = automatic ? null : session.RefreshAsync();
        await rates.RefreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var drain = work.CloseAsync();
        session.Dispose(); // Forgetting the presentation cycle is not producer settlement.
        Assert.False(drain.IsCompleted);
        Assert.True(rates.ActualToken.IsCancellationRequested);
        var expected = rates.Status with { IsStale = false };
        rates.RefreshRelease.SetResult(expected);
        if (direct is not null) Assert.Equal(expected, await direct.WaitAsync(TimeSpan.FromSeconds(5)));
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        var timersAtDrain = time.Timers;
        session.OnForegrounded();
        session.MarkLocalDataReady();
        session.ConfigurationChanged();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.RefreshAsync());
        Assert.Equal(timersAtDrain, time.Timers);
        Assert.Equal(1, rates.RefreshCalls);
    }

    [Fact]
    public async Task DeferredAssetPreludeReentrantCloseRetainsStreamAndRefusesLaterScopeWork()
    {
        var work = new AppWorkLifetime();
        Task? drain = null;
        var asset = new ObservedStream();
        var assets = new StartupAssets(() =>
        {
            drain = work.CloseAsync();
            Assert.False(drain.IsCompleted); // Reserved but not yet bound producer.
            return asset;
        });
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var service = new AppStartupCoordinator(provider.GetRequiredService<IServiceScopeFactory>(), assets,
            new NullAppReadinessReporter(), NullLogger<AppStartupCoordinator>.Instance,
            new LocalDataOperationCoordinator(), work);
        await service.RunDeferredWorkAsync();
        await drain!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(asset.Disposed);
        Assert.Equal(1, assets.Opens);
        Assert.Same(drain, work.CloseAsync());
        // Empty provider could not run either DB/native step. Cancellation retains the old
        // deferred-step policy and ends normally after disposing the captured source stream.
    }

    [Fact]
    public async Task SuccessfulStartupHandoffRetiresItsVisitButStillOwnsDeferredWork()
    {
        var work = new AppWorkLifetime();
        var startup = new PausedStartup();
        var navigation = new StartupNavigation();
        var appLock = new AppLockState(TimeProvider.System);
        var view = new OnboardingViewModel(startup, navigation, new StartupTheme(), new StartupLanguage(),
            new StartupFont(), appLock, new NullAppReadinessReporter(), NullLogger<OnboardingViewModel>.Instance,
            work: work);
        navigation.AfterClear = () => { _ = view.OnNavigatedFromAsync(); };
        startup.InitializeRelease.SetResult(new AppStartupResult(ThemePreference.Light, "en", 1,
            new SecuritySettingsDto(false, false, false)));
        await view.OnNavigatedToAsync();
        await startup.DeferredEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(typeof(DashboardViewModel), navigation.ClearedTo);
        Assert.True(appLock.IsUnlocked);
        Assert.False(view.IsStarting);
        var drain = work.CloseAsync();
        Assert.False(drain.IsCompleted);
        startup.DeferredRelease.SetResult();
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, startup.DeferredCalls);
    }

    [Fact]
    public async Task ClosingStartupJoinsIgnoredInitializationAndDoesNotPublishAnErrorOrRoute()
    {
        var work = new AppWorkLifetime();
        var startup = new PausedStartup();
        var navigation = new StartupNavigation();
        var view = new OnboardingViewModel(startup, navigation, new StartupTheme(), new StartupLanguage(),
            new StartupFont(), new AppLockState(TimeProvider.System), new NullAppReadinessReporter(),
            NullLogger<OnboardingViewModel>.Instance, work: work);
        var starting = view.OnNavigatedToAsync();
        await startup.InitializeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var drain = work.CloseAsync();
        Assert.True(startup.ActualToken.IsCancellationRequested);
        Assert.False(drain.IsCompleted);
        startup.InitializeRelease.SetResult(new AppStartupResult(ThemePreference.Dark, "hi", 1.5,
            new SecuritySettingsDto(true, true, true)));
        await starting.WaitAsync(TimeSpan.FromSeconds(5));
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(navigation.ClearedTo);
        Assert.False(view.IsStarting);
        Assert.False(view.HasStartupError);
        Assert.Equal(0, startup.DeferredCalls);
    }

    [Fact]
    public async Task ClosingBiometricCommandKeepsItsActualPromptTaskAndCannotUnlockLate()
    {
        var work = new AppWorkLifetime();
        var biometric = new PausedBiometric();
        var navigation = new StartupNavigation();
        var appLock = new AppLockState(TimeProvider.System);
        appLock.Configure(true);
        appLock.Lock();
        var view = new LockViewModel(null!, biometric, appLock, navigation,
            new NullAppReadinessReporter(), work: work)
        { IsBiometricVisible = true };
        var command = view.UnlockWithBiometricCommand.ExecuteAsync(null);
        await biometric.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var drain = work.CloseAsync();
        await view.OnNavigatedFromAsync();
        Assert.True(biometric.ActualToken.IsCancellationRequested);
        Assert.False(drain.IsCompleted);
        biometric.Release.SetResult(true);
        await command.WaitAsync(TimeSpan.FromSeconds(5));
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(appLock.IsUnlocked);
        Assert.Null(navigation.ClearedTo);
        Assert.False(view.IsBusy);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => view.UnlockWithBiometricCommand.ExecuteAsync(null));
        Assert.Equal(1, biometric.Calls);
    }

    [Fact]
    public async Task TimerReturnedAfterReentrantCloseIsDisposedInsteadOfRearmed()
    {
        var work = new AppWorkLifetime();
        var rates = new PausedRates { Status = Status(stale: false) };
        var time = new RecordingTime();
        var entered = Signal();
        Task? drain = null;
        LiveExchangeRateSession? session = null;
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var navigation = new NavigationService(provider, NullLogger<NavigationService>.Instance, work: work);
        navigation.NavigateTo(new ProtectedView());
        var appLock = new AppLockState(time);
        appLock.Configure(false);
        using var owner = session = new LiveExchangeRateSession(rates, new CurrentUser(), navigation, appLock,
            new LocalDataOperationCoordinator(), time, work);
        time.OnCreate = () =>
        {
            drain = work.CloseAsync();
            session!.Dispose();
            entered.TrySetResult();
        };
        session.Initialize();
        session.MarkLocalDataReady();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await drain!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, time.Timers);
        Assert.Equal(1, time.Disposals);
        Assert.Equal(0, rates.RefreshCalls);
    }

    private sealed class PausedStartup : IAppStartupCoordinator
    {
        public TaskCompletionSource InitializeEntered { get; } = Signal();
        public TaskCompletionSource<AppStartupResult> InitializeRelease { get; } = Signal<AppStartupResult>();
        public TaskCompletionSource DeferredEntered { get; } = Signal();
        public TaskCompletionSource DeferredRelease { get; } = Signal();
        public CancellationToken ActualToken { get; private set; }
        public int DeferredCalls { get; private set; }
        public Task<AppStartupResult> InitializeAsync(CancellationToken ct = default)
        { ActualToken = ct; InitializeEntered.TrySetResult(); return InitializeRelease.Task; }
        public Task RunDeferredWorkAsync(CancellationToken ct = default)
        { DeferredCalls++; DeferredEntered.TrySetResult(); return DeferredRelease.Task; }
    }

    private sealed class PausedBiometric : IBiometricUnlockService
    {
        public bool IsAvailable => true;
        public int Calls { get; private set; }
        public CancellationToken ActualToken { get; private set; }
        public TaskCompletionSource Entered { get; } = Signal();
        public TaskCompletionSource<bool> Release { get; } = Signal<bool>();
        public Task<bool> AuthenticateAsync(CancellationToken ct = default)
        { Calls++; ActualToken = ct; Entered.TrySetResult(); return Release.Task; }
    }

    private sealed class StartupNavigation : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public Type? ClearedTo { get; private set; }
        public Action? AfterClear { get; set; }
        public void NavigateAndClear<T>() where T : ViewModelBase { ClearedTo = typeof(T); AfterClear?.Invoke(); }
        public void NavigateTo<T>() where T : ViewModelBase { }
        public void NavigateTo<T>(Action<T> configure) where T : ViewModelBase { }
        public void NavigateTo(ViewModelBase view) { }
        public bool TryGoBack() => false;
        public bool TryHandleBackRequest() => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
    }

    private sealed class StartupTheme : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; }
        public event Action<AppTheme>? ThemeChanged { add { } remove { } }
        public void SetTheme(AppTheme theme) => CurrentTheme = theme;
    }

    private sealed class StartupLanguage : ILocalizationService
    {
        public AppLanguage CurrentLanguage { get; private set; }
        public string GetString(string key, string englishFallback) => englishFallback;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public void SetLanguage(AppLanguage language) => CurrentLanguage = language;
    }

    private sealed class StartupFont : IFontScaleService
    {
        public double CurrentScale => UserScale;
        public double UserScale { get; private set; } = 1;
        public void Initialize() { }
        public void SetUserScale(double scale) => UserScale = scale;
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class NotificationData : ILocalNotificationDataAccess
    {
        private readonly LocalNotificationDataIdentity _identity = new(Guid.NewGuid(), 0);
        public Task<LocalNotificationDataIdentity> GetIdentityAsync(CancellationToken ct = default)
        { ct.ThrowIfCancellationRequested(); return Task.FromResult(_identity); }
        public Task<bool> SetEnabledAsync(LocalNotificationDataIdentity identity, bool enabled, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<LocalNotificationDataSnapshot?> ReadAsync(LocalNotificationDataIdentity identity, CancellationToken ct = default)
            => Task.FromResult<LocalNotificationDataSnapshot?>(new(true,
                [new FinancialAlertDto(Guid.NewGuid(), AlertType.SubscriptionDue, AlertSeverity.Info,
                    "Synthetic source", "Synthetic details", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)), false)], []));
    }

    private sealed class PausedNotifications : ILocalNotificationService
    {
        public bool IsSupported => true;
        public LocalNotificationActivation? PendingActivation => null;
        public event Action<LocalNotificationActivation>? Activated { add { } remove { } }
        public TaskCompletionSource FirstEntered { get; } = Signal();
        public TaskCompletionSource FirstRelease { get; } = Signal();
        public TaskCompletionSource CleanupEntered { get; } = Signal();
        public TaskCompletionSource CleanupRelease { get; } = Signal();
        public CancellationToken FirstToken { get; private set; }
        public CancellationToken CleanupToken { get; private set; }
        public IReadOnlyCollection<LocalNotificationRequest>? FirstRequests { get; private set; }
        public IReadOnlyCollection<LocalNotificationRequest> Scheduled { get; private set; } = [];
        public int Replacements { get; private set; }
        public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(CancellationToken ct = default)
            => Task.FromResult(LocalNotificationAuthorizationStatus.Authorized);
        public Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public async Task ReplaceScheduledAsync(IReadOnlyCollection<LocalNotificationRequest> requests, CancellationToken ct = default)
        {
            Replacements++;
            if (Replacements == 1)
            {
                FirstRequests = requests;
                FirstToken = ct;
                FirstEntered.SetResult();
                await FirstRelease.Task;
            }
            else
            {
                CleanupToken = ct;
                CleanupEntered.SetResult();
                await CleanupRelease.Task;
            }
            Scheduled = requests.ToArray();
        }
        public void ClearPendingActivation() { }
    }

    private static LiveExchangeRateStatusDto Status(bool stale)
        => new(true, true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(-1),
            DateTimeOffset.UtcNow.AddDays(1), stale, ImmutableArray<LiveExchangeRateQuoteDto>.Empty,
            LiveExchangeRateError.None, false, LiveExchangeRateKeyValidationState.Validated, null);

    private sealed class PausedRates : ILiveExchangeRateService, ILiveExchangeRateOriginalOperations
    {
        public required LiveExchangeRateStatusDto Status { get; init; }
        public TaskCompletionSource RefreshEntered { get; } = Signal();
        public TaskCompletionSource<LiveExchangeRateStatusDto> RefreshRelease { get; } = Signal<LiveExchangeRateStatusDto>();
        public CancellationToken ActualToken { get; private set; }
        public int RefreshCalls { get; private set; }
        public event EventHandler? ConfigurationStateChanged { add { } remove { } }
        public LiveExchangeRateStatusDto GetCachedStatus() => Status;
        public Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default) => Task.FromResult(Status);
        public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
        { RefreshCalls++; ActualToken = ct; RefreshEntered.TrySetResult(); return RefreshRelease.Task; }
        public Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string apiKey, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> BeginGetStatusAsync(CancellationToken ct = default) => GetStatusAsync(ct);
        public Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken ct = default) => RefreshAsync(ct);
        public Task<LiveExchangeRateStatusDto> BeginReplaceApiKeyAsync(string apiKey, CancellationToken ct = default) => ReplaceApiKeyAsync(apiKey, ct);
        public Task<LiveExchangeRateStatusDto> BeginSetEnabledAsync(bool enabled, CancellationToken ct = default) => SetEnabledAsync(enabled, ct);
        public Task<LiveExchangeRateStatusDto> BeginRemoveApiKeyAsync(CancellationToken ct = default) => RemoveApiKeyAsync(ct);
        public Task<LiveExchangeRateStatusDto> BeginClearLocalConfigurationAsync(CancellationToken ct = default) => ClearLocalConfigurationAsync(ct);
    }

    private sealed class CurrentUser : ICurrentUserProvider
    {
        private readonly CurrentUserSnapshot _snapshot = new(Guid.NewGuid(), Currency.INR, true);
        public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default) => Task.FromResult(_snapshot);
        public Task<Guid?> GetUserIdAsync(CancellationToken ct = default) => Task.FromResult(_snapshot.UserId);
        public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default) => Task.FromResult(Currency.INR);
    }

    private sealed class ProtectedView : ViewModelBase { }

    private sealed class RecordingTime : TimeProvider
    {
        public int Timers { get; private set; }
        public int Disposals { get; private set; }
        public Action? OnCreate { get; set; }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        { Timers++; OnCreate?.Invoke(); return new TimerStub(() => Disposals++); }
        private sealed class TimerStub(Action dispose) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            private bool _disposed;
            public void Dispose() { if (!_disposed) { _disposed = true; dispose(); } }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class ObservedStream : MemoryStream
    {
        public bool Disposed { get; private set; }
        public ObservedStream() : base("{}"u8.ToArray()) { }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    private sealed class StartupAssets(Func<Stream> open) : IStartupAssetProvider
    {
        public int Opens { get; private set; }
        public Stream OpenFinancialLiteracyManifest() { Opens++; return open(); }
    }
}
