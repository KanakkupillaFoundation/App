using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class OnboardingStartupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnabledPinWithoutCredential_FailsClosedToLockEvenWhenSetupIsIncomplete(bool needsSetup)
    {
        var startup = new RecordingStartupCoordinator(new AppStartupResult(ThemePreference.Light,
            "en", 1.0, new SecuritySettingsDto(true, false, false), NeedsSetup: needsSetup));
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(false);
        var viewModel = CreateViewModel(startup, navigation, new RecordingThemeService(),
            new RecordingLocalizationService(), lockState);

        await viewModel.OnNavigatedToAsync();

        Assert.True(lockState.IsLockRequired);
        Assert.False(lockState.IsUnlocked);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
    }

    [Fact]
    public async Task Startup_WithPin_AppliesPreferencesAndRoutesToLock()
    {
        var startup = new RecordingStartupCoordinator(new AppStartupResult(
            ThemePreference.Dark,
            "hi",
            1.3,
            new SecuritySettingsDto(true, true, true),
            AreAmountsHidden: true));
        var navigation = new RecordingNavigationService();
        var theme = new RecordingThemeService();
        var localization = new RecordingLocalizationService();
        var fontScale = new RecordingFontScaleService();
        var lockState = new AppLockState(TimeProvider.System);
        var privacyPresentation = new PrivacyPresentationState();
        var viewModel = CreateViewModel(
            startup,
            navigation,
            theme,
            localization,
            lockState,
            fontScale: fontScale,
            privacyPresentation: privacyPresentation);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(AppTheme.Dark, theme.CurrentTheme);
        Assert.Equal(AppLanguage.Hindi, localization.CurrentLanguage);
        Assert.Equal(1.3, fontScale.UserScale);
        Assert.True(privacyPresentation.AreAmountsHidden);
        Assert.True(lockState.IsLockRequired);
        Assert.False(lockState.IsUnlocked);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
        Assert.Equal(1, startup.DeferredWorkCalls);
        Assert.False(viewModel.HasStartupError);
    }

    [Fact]
    public async Task Startup_WithoutPin_RoutesToDashboardAndDefersRecurrence()
    {
        var events = new List<string>();
        var startup = new RecordingStartupCoordinator(events, new AppStartupResult(
            ThemePreference.System,
            "en",
            1.0,
            new SecuritySettingsDto(false, false, false)));
        var navigation = new RecordingNavigationService(events);
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = CreateViewModel(
            startup,
            navigation,
            new RecordingThemeService(),
            new RecordingLocalizationService(),
            lockState);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(typeof(DashboardViewModel), navigation.ClearedTo);
        Assert.False(lockState.IsLockRequired);
        Assert.True(lockState.IsUnlocked);
        Assert.Equal(["initialize", "navigate:DashboardViewModel", "deferred"], events);
    }

    [Fact]
    public async Task Startup_WhenSetupIsIncomplete_RoutesToQuickStartBeforeDashboard()
    {
        var startup = new RecordingStartupCoordinator(new AppStartupResult(
            ThemePreference.System,
            "en",
            1.0,
            new SecuritySettingsDto(false, false, false),
            NeedsSetup: true));
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = CreateViewModel(
            startup,
            navigation,
            new RecordingThemeService(),
            new RecordingLocalizationService(),
            lockState);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(typeof(SetupWizardViewModel), navigation.ClearedTo);
        Assert.False(lockState.IsLockRequired);
        Assert.Equal(1, startup.DeferredWorkCalls);
    }

    [Fact]
    public async Task Startup_WhenPartialSetupHasPin_RoutesToLockFirst()
    {
        var startup = new RecordingStartupCoordinator(new AppStartupResult(
            ThemePreference.System,
            "en",
            1.0,
            new SecuritySettingsDto(true, false, true),
            NeedsSetup: true));
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = CreateViewModel(
            startup,
            navigation,
            new RecordingThemeService(),
            new RecordingLocalizationService(),
            lockState);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
        Assert.True(lockState.IsLockRequired);
        Assert.False(lockState.IsUnlocked);
    }

    [Fact]
    public async Task StartupFailure_StaysOnRetryableNonSensitiveScreen()
    {
        var startup = new RecordingStartupCoordinator(
            new IOException("database unavailable"));
        var navigation = new RecordingNavigationService();
        var readiness = new RecordingReadinessReporter();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = CreateViewModel(
            startup,
            navigation,
            new RecordingThemeService(),
            new RecordingLocalizationService(),
            lockState,
            readiness);

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.HasStartupError);
        Assert.True(lockState.IsLockRequired);
        Assert.False(lockState.IsUnlocked);
        Assert.False(viewModel.IsStarting);
        Assert.NotEmpty(viewModel.StartupErrorMessage);
        Assert.Null(navigation.ClearedTo);
        Assert.Equal(0, startup.DeferredWorkCalls);
        Assert.Equal("local-startup", readiness.FailedOperation);
        Assert.IsType<IOException>(readiness.Failure);
    }

    [Fact]
    public async Task NavigatingAway_CancelsPendingStartupWithoutRouting()
    {
        var startup = new RecordingStartupCoordinator();
        var navigation = new RecordingNavigationService();
        var viewModel = CreateViewModel(
            startup,
            navigation,
            new RecordingThemeService(),
            new RecordingLocalizationService(),
            new AppLockState(TimeProvider.System));

        var pending = viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.IsStarting);

        await viewModel.OnNavigatedFromAsync();
        await pending;

        Assert.True(startup.InitializationWasCanceled);
        Assert.False(viewModel.IsStarting);
        Assert.False(viewModel.HasStartupError);
        Assert.Null(navigation.ClearedTo);
    }

    [Fact]
    public async Task Retry_AfterFailureCanCompleteStartup()
    {
        var startup = new RecordingStartupCoordinator(
            new IOException("first attempt failed"),
            new AppStartupResult(
                ThemePreference.Light,
                "en",
                1.0,
                new SecuritySettingsDto(false, false, false)));
        var navigation = new RecordingNavigationService();
        var viewModel = CreateViewModel(
            startup,
            navigation,
            new RecordingThemeService(),
            new RecordingLocalizationService(),
            new AppLockState(TimeProvider.System));

        await viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.HasStartupError);

        await viewModel.RetryCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasStartupError);
        Assert.Equal(typeof(DashboardViewModel), navigation.ClearedTo);
        Assert.Equal(2, startup.InitializeCalls);
    }

    [Fact]
    public async Task InvalidatedDisabledPinResult_StaysFailClosedUntilFreshPolicyRetry()
    {
        var stale = new TaskCompletionSource<AppStartupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fresh = new TaskCompletionSource<AppStartupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startup = new DelayedStartupCoordinator(stale.Task, fresh.Task);
        var coordinator = new RecordingDataCoordinator();
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(false);
        var theme = new RecordingThemeService();
        var viewModel = CreateViewModel(startup, navigation, theme,
            new RecordingLocalizationService(), lockState, dataOperations: coordinator);
        var pending = viewModel.OnNavigatedToAsync();

        coordinator.InvalidateLifecycle();
        stale.SetResult(new AppStartupResult(ThemePreference.Dark, "hi", 1.5,
            new SecuritySettingsDto(false, false, false)));
        await pending;

        Assert.True(lockState.IsLockRequired);
        Assert.False(lockState.IsUnlocked);
        Assert.True(viewModel.HasStartupError);
        Assert.False(viewModel.IsStarting);
        Assert.Null(navigation.ClearedTo);
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(0, startup.DeferredWorkCalls);

        var retry = viewModel.RetryCommand.ExecuteAsync(null);
        fresh.SetResult(new AppStartupResult(ThemePreference.Light, "en", 1.0,
            new SecuritySettingsDto(true, false, true)));
        await retry;
        Assert.False(viewModel.HasStartupError);
        Assert.False(lockState.IsUnlocked);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OlderDepartedStartup_CannotPublishOrEndTheNewStartup(bool fails)
    {
        var old = new TaskCompletionSource<AppStartupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<AppStartupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startup = new DelayedStartupCoordinator(old.Task, current.Task);
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(true);
        lockState.Lock();
        var viewModel = CreateViewModel(startup, navigation, new RecordingThemeService(),
            new RecordingLocalizationService(), lockState);
        var oldWork = viewModel.OnNavigatedToAsync();
        await viewModel.OnNavigatedFromAsync();
        var newWork = viewModel.OnNavigatedToAsync();
        if (fails) old.SetException(new IOException("obsolete failure"));
        else old.SetResult(new AppStartupResult(ThemePreference.Dark, "hi", 1.5,
            new SecuritySettingsDto(false, false, false)));
        await oldWork;

        Assert.True(viewModel.IsStarting);
        Assert.False(viewModel.HasStartupError);
        Assert.False(lockState.IsUnlocked);
        Assert.Null(navigation.ClearedTo);
        current.SetResult(new AppStartupResult(ThemePreference.Light, "en", 1.0,
            new SecuritySettingsDto(true, false, true)));
        await newWork;
        Assert.False(viewModel.IsStarting);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
    }

    public static IEnumerable<object[]> PreferencePublicationCases()
    {
        yield return ["theme", new[] { "theme" }];
        yield return ["language", new[] { "theme", "language" }];
        yield return ["font", new[] { "theme", "language", "font" }];
        yield return ["privacy", new[] { "theme", "language", "font", "privacy" }];
    }

    [Theory]
    [MemberData(nameof(PreferencePublicationCases))]
    public async Task PreferencePublicationRetiresVisit_StopsOlderStartup(
        string boundary, string[] expectedPublications)
    {
        PreferenceScenario? scenario = null;
        scenario = new PreferenceScenario(step =>
        {
            if (step == boundary)
                scenario!.ViewModel.OnNavigatedFromAsync().GetAwaiter().GetResult();
        });

        await scenario.ViewModel.OnNavigatedToAsync();

        Assert.Equal(expectedPublications, scenario.Publications);
        Assert.True(scenario.LockState.IsLockRequired);
        Assert.False(scenario.LockState.IsUnlocked);
        Assert.Null(scenario.Navigation.ClearedTo);
        Assert.Equal(0, scenario.LiveRates.LocalDataReadyCalls);
        Assert.Equal(0, scenario.Notifications.RouteCalls);
        Assert.Equal(0, scenario.Startup.DeferredWorkCalls);
        Assert.Equal(["initialization-started"], scenario.Readiness.Marks);
        Assert.Null(scenario.Readiness.Failure);
        Assert.False(scenario.ViewModel.HasStartupError);
        Assert.False(scenario.ViewModel.IsStarting);
    }

    [Theory]
    [MemberData(nameof(PreferencePublicationCases))]
    public async Task PreferencePublicationInvalidatesGeneration_StopsOlderResultAndEndsOwnedBusyState(
        string boundary, string[] expectedPublications)
    {
        PreferenceScenario? scenario = null;
        scenario = new PreferenceScenario(step =>
        {
            if (step == boundary)
                scenario!.Data.InvalidateLifecycle();
        });

        await scenario.ViewModel.OnNavigatedToAsync();

        Assert.Equal(expectedPublications, scenario.Publications);
        Assert.Equal(1, scenario.Data.Generation);
        Assert.True(scenario.LockState.IsLockRequired);
        Assert.False(scenario.LockState.IsUnlocked);
        Assert.Null(scenario.Navigation.ClearedTo);
        Assert.Equal(0, scenario.LiveRates.LocalDataReadyCalls);
        Assert.Equal(0, scenario.Notifications.RouteCalls);
        Assert.Equal(0, scenario.Startup.DeferredWorkCalls);
        Assert.Equal(["initialization-started"], scenario.Readiness.Marks);
        Assert.Null(scenario.Readiness.Failure);
        Assert.False(scenario.ViewModel.HasStartupError);
        Assert.False(scenario.ViewModel.IsStarting);
    }

    [Fact]
    public async Task InvalidatedGenerationCallbackFailure_CannotPublishObsoleteError()
    {
        PreferenceScenario? scenario = null;
        scenario = new PreferenceScenario(step =>
        {
            if (step != "language") return;
            scenario!.Data.InvalidateLifecycle();
            throw new IOException("obsolete generation callback");
        });

        await scenario.ViewModel.OnNavigatedToAsync();

        Assert.Equal(["theme", "language"], scenario.Publications);
        Assert.Null(scenario.Readiness.Failure);
        Assert.False(scenario.ViewModel.HasStartupError);
        Assert.Empty(scenario.ViewModel.StartupErrorMessage);
        Assert.False(scenario.ViewModel.IsStarting);
        Assert.True(scenario.LockState.IsLockRequired);
        Assert.False(scenario.LockState.IsUnlocked);
        Assert.Null(scenario.Navigation.ClearedTo);
        Assert.Equal(0, scenario.LiveRates.LocalDataReadyCalls);
        Assert.Equal(0, scenario.Notifications.RouteCalls);
        Assert.Equal(0, scenario.Startup.DeferredWorkCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LanguagePublicationStartsReplacement_OlderContinuationCannotPublishOrEndIt(
        bool throwAfterReplacement)
    {
        var fresh = new TaskCompletionSource<AppStartupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startup = new DelayedStartupCoordinator(
            Task.FromResult(new AppStartupResult(ThemePreference.Dark, "hi", 1.5,
                new SecuritySettingsDto(false, false, false), AreAmountsHidden: true)), fresh.Task);
        var navigation = new RecordingNavigationService();
        var theme = new RecordingThemeService();
        var language = new RecordingLocalizationService();
        var font = new RecordingFontScaleService();
        var privacy = new PrivacyPresentationState();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(true);
        lockState.Lock();
        var readiness = new RecordingReadinessReporter();
        var rates = new RecordingLiveRates();
        var notifications = new RecordingNotificationRouter();
        var viewModel = CreateViewModel(startup, navigation, theme, language, lockState,
            readiness, font, privacy, liveRates: rates, notifications: notifications);
        Task? replacement = null;
        language.LanguageChanged += selected =>
        {
            if (selected != AppLanguage.Hindi) return;
            viewModel.OnNavigatedFromAsync().GetAwaiter().GetResult();
            replacement = viewModel.OnNavigatedToAsync();
            if (throwAfterReplacement) throw new IOException("obsolete preference callback");
        };

        await viewModel.OnNavigatedToAsync();

        Assert.NotNull(replacement);
        Assert.False(replacement.IsCompleted);
        Assert.True(viewModel.IsStarting);
        Assert.False(viewModel.HasStartupError);
        Assert.Null(readiness.Failure);
        Assert.True(lockState.IsLockRequired);
        Assert.False(lockState.IsUnlocked);
        Assert.Equal(1.0, font.UserScale);
        Assert.False(privacy.AreAmountsHidden);
        Assert.Null(navigation.ClearedTo);
        Assert.Equal(0, rates.LocalDataReadyCalls);
        Assert.Equal(0, notifications.RouteCalls);
        Assert.Equal(0, startup.DeferredWorkCalls);

        fresh.SetResult(new AppStartupResult(ThemePreference.Light, "en", 1.0,
            new SecuritySettingsDto(true, false, true)));
        await replacement;

        Assert.False(viewModel.IsStarting);
        Assert.False(viewModel.HasStartupError);
        Assert.Null(readiness.Failure);
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(AppLanguage.English, language.CurrentLanguage);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
        Assert.Equal(1, rates.LocalDataReadyCalls);
        Assert.Equal(1, notifications.RouteCalls);
        Assert.Equal(1, startup.DeferredWorkCalls);
    }

    [Theory]
    [InlineData(false, false, typeof(DashboardViewModel), 1)]
    [InlineData(true, false, typeof(SetupWizardViewModel), 0)]
    [InlineData(false, true, typeof(LockViewModel), 1)]
    [InlineData(true, true, typeof(LockViewModel), 0)]
    public async Task IntendedRouteRetiresVisit_PreservesItsActivationAndDeferredHandoff(
        bool needsSetup, bool pinEnabled, Type expectedRoute, int expectedActivationCalls)
    {
        var startup = new RecordingStartupCoordinator(new AppStartupResult(ThemePreference.Light,
            "en", 1.0, new SecuritySettingsDto(pinEnabled, false, pinEnabled), NeedsSetup: needsSetup));
        var navigation = new RecordingNavigationService();
        var notifications = new RecordingNotificationRouter();
        var rates = new RecordingLiveRates();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = CreateViewModel(startup, navigation, new RecordingThemeService(),
            new RecordingLocalizationService(), lockState, liveRates: rates, notifications: notifications);
        navigation.AfterClear = () => viewModel.OnNavigatedFromAsync().GetAwaiter().GetResult();

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(expectedRoute, navigation.ClearedTo);
        Assert.Equal(pinEnabled, lockState.IsLockRequired);
        Assert.Equal(!pinEnabled, lockState.IsUnlocked);
        Assert.False(viewModel.IsStarting);
        Assert.False(viewModel.HasStartupError);
        Assert.Equal(1, rates.LocalDataReadyCalls);
        Assert.Equal(expectedActivationCalls, notifications.RouteCalls);
        Assert.Equal(1, startup.DeferredWorkCalls);
    }

    [Fact]
    public async Task RoutingReadinessCallbackRetiresVisit_PreventsItsNavigationAndDeferredWork()
    {
        var scenario = new PreferenceScenario(_ => { });
        scenario.Readiness.MarkCallback = state =>
        {
            if (state == "routing-dashboard")
                scenario.ViewModel.OnNavigatedFromAsync().GetAwaiter().GetResult();
        };

        await scenario.ViewModel.OnNavigatedToAsync();

        Assert.Equal(["theme", "language", "font", "privacy"], scenario.Publications);
        Assert.Equal(["initialization-started", "routing-dashboard"], scenario.Readiness.Marks);
        Assert.Null(scenario.Navigation.ClearedTo);
        Assert.Equal(1, scenario.LiveRates.LocalDataReadyCalls);
        Assert.Equal(0, scenario.Notifications.RouteCalls);
        Assert.Equal(0, scenario.Startup.DeferredWorkCalls);
        Assert.False(scenario.ViewModel.IsStarting);
        Assert.False(scenario.ViewModel.HasStartupError);
    }

    private static OnboardingViewModel CreateViewModel(
        IAppStartupCoordinator startup,
        INavigationService navigation,
        IThemeService theme,
        ILocalizationService localization,
        IAppLockState lockState,
        IAppReadinessReporter? readiness = null,
        IFontScaleService? fontScale = null,
        IPrivacyPresentationState? privacyPresentation = null,
        ILocalDataOperationCoordinator? dataOperations = null,
        ILiveExchangeRateSession? liveRates = null,
        ILocalNotificationActivationRouter? notifications = null)
        => new(
            startup,
            navigation,
            theme,
            localization,
            fontScale ?? new RecordingFontScaleService(),
            lockState,
            readiness ?? new NullAppReadinessReporter(),
            NullLogger<OnboardingViewModel>.Instance,
            privacyPresentationState: privacyPresentation,
            localDataOperations: dataOperations,
            liveExchangeRates: liveRates,
            notificationActivationRouter: notifications);

    private sealed class DelayedStartupCoordinator(params Task<AppStartupResult>[] results) : IAppStartupCoordinator
    {
        private readonly Queue<Task<AppStartupResult>> _results = new(results);
        public int DeferredWorkCalls { get; private set; }
        public Task<AppStartupResult> InitializeAsync(CancellationToken ct = default) => _results.Dequeue();
        public Task RunDeferredWorkAsync(CancellationToken ct = default)
        {
            DeferredWorkCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDataCoordinator : ILocalDataOperationCoordinator
    {
        public long Generation { get; private set; }
        public void InvalidateLifecycle() => Generation++;
        public ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingReadinessReporter : IAppReadinessReporter
    {
        public string? FailedOperation { get; private set; }
        public Exception? Failure { get; private set; }
        public List<string> Marks { get; } = [];
        public Action<string>? MarkCallback { get; set; }

        public void Mark(string state)
        {
            Marks.Add(state);
            MarkCallback?.Invoke(state);
        }

        public void ReportFailure(string operation, Exception exception)
        {
            FailedOperation = operation;
            Failure = exception;
        }

        public void ReportReady(string destination)
        {
        }
    }

    private sealed class RecordingStartupCoordinator : IAppStartupCoordinator
    {
        private readonly Queue<object> _results;
        private readonly IList<string> _events;

        public RecordingStartupCoordinator(params object[] results)
            : this(new List<string>(), results)
        {
        }

        public RecordingStartupCoordinator(IList<string> events, params object[] results)
        {
            _events = events;
            _results = new Queue<object>(results);
        }

        public int InitializeCalls { get; private set; }
        public int DeferredWorkCalls { get; private set; }
        public bool InitializationWasCanceled { get; private set; }
        public async Task<AppStartupResult> InitializeAsync(CancellationToken ct = default)
        {
            InitializeCalls++;
            _events.Add("initialize");

            if (_results.Count == 0)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                catch (OperationCanceledException)
                {
                    InitializationWasCanceled = true;
                    throw;
                }
            }

            var result = _results.Dequeue();
            if (result is Exception exception)
                throw exception;

            return (AppStartupResult)result;
        }

        public Task RunDeferredWorkAsync(CancellationToken ct = default)
        {
            DeferredWorkCalls++;
            _events.Add("deferred");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        private readonly IList<string>? _events;

        public RecordingNavigationService(IList<string>? events = null)
        {
            _events = events;
        }

        public Type? ClearedTo { get; private set; }
        public Action? AfterClear { get; set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo<TViewModel>(Action<TViewModel> configure)
            where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo(ViewModelBase viewModel)
        {
        }

        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        {
            ClearedTo = typeof(TViewModel);
            _events?.Add($"navigate:{typeof(TViewModel).Name}");
            AfterClear?.Invoke();
        }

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

    private sealed class RecordingThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

        public void SetTheme(AppTheme theme)
        {
            CurrentTheme = theme;
            ThemeChanged?.Invoke(theme);
        }

        public event Action<AppTheme>? ThemeChanged;
    }

    private sealed class RecordingLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage { get; private set; } = AppLanguage.English;

        public string GetString(string key, string englishFallback) => englishFallback;

        public void SetLanguage(AppLanguage language)
        {
            CurrentLanguage = language;
            LanguageChanged?.Invoke(language);
        }

        public event Action<AppLanguage>? LanguageChanged;
    }

    private sealed class RecordingFontScaleService : IFontScaleService
    {
        public double CurrentScale => UserScale;
        public double UserScale { get; private set; } = 1.0;
        public Action? Published { get; set; }

        public void Initialize()
        {
        }

        public void SetUserScale(double scale)
        {
            UserScale = scale;
            Published?.Invoke();
        }
    }

    private sealed class PreferenceScenario
    {
        public List<string> Publications { get; } = [];
        public RecordingDataCoordinator Data { get; } = new();
        public RecordingNavigationService Navigation { get; } = new();
        public RecordingReadinessReporter Readiness { get; } = new();
        public RecordingLiveRates LiveRates { get; } = new();
        public RecordingNotificationRouter Notifications { get; } = new();
        public AppLockState LockState { get; } = new(TimeProvider.System);
        public RecordingStartupCoordinator Startup { get; } = new(new AppStartupResult(
            ThemePreference.Dark, "hi", 1.5, new SecuritySettingsDto(false, false, false), AreAmountsHidden: true));
        public OnboardingViewModel ViewModel { get; }

        public PreferenceScenario(Action<string> onPublication)
        {
            var theme = new RecordingThemeService();
            var language = new RecordingLocalizationService();
            var font = new RecordingFontScaleService();
            var privacy = new PrivacyPresentationState();
            void Observe(string name)
            {
                Publications.Add(name);
                onPublication(name);
            }
            theme.ThemeChanged += _ => Observe("theme");
            language.LanguageChanged += _ => Observe("language");
            font.Published = () => Observe("font");
            privacy.PropertyChanged += (_, _) => Observe("privacy");
            LockState.Configure(true);
            LockState.Lock();
            ViewModel = CreateViewModel(Startup, Navigation, theme, language, LockState,
                Readiness, font, privacy, Data, LiveRates, Notifications);
        }
    }

    private sealed class RecordingNotificationRouter : ILocalNotificationActivationRouter
    {
        public int RouteCalls { get; private set; }
        public void Initialize() { }
        public bool TryRoutePending()
        {
            RouteCalls++;
            return false;
        }
    }

    private sealed class RecordingLiveRates : ILiveExchangeRateSession
    {
        public int LocalDataReadyCalls { get; private set; }
        public void MarkLocalDataReady() => LocalDataReadyCalls++;
        public void Initialize() { }
        public void OnBackgrounded() { }
        public void OnForegrounded() { }
        public void ConfigurationChanged() { }
        public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public event Action? RatesChanged { add { } remove { } }
        public event Action? StatusChanged { add { } remove { } }
        public event Action? SensitiveDraftsInvalidated { add { } remove { } }
    }
}
