using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Core.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI;

public partial class App : Avalonia.Application
{
    private DispatcherTimer? _inactivityTimer;
    private PresentationPreferencesPresenter? _presentationPreferences;
    private PresentationClassLease? _presentationClasses;
    private AppShutdownCoordinator? _shutdown;
    private static IInnvtSecureStorageController? _pendingDesktopSecureStorage;
    private readonly DesktopShutdownDrainCoordinator _desktopDrainCoordinator = new(DesktopShutdownDrainCoordinator.DefaultDrainBudget);
    private IDisposable? _desktopStorageDrainAttachment;
    private MainView? _rootView;
    private readonly HashSet<MainView> _activityRootViews = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MainView, Exception> _rootRetirementFailures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MainView> _rootRetirementsInProgress = new(ReferenceEqualityComparer.Instance);
    private volatile bool _closing;
    private bool _allowDesktopClose;
    private Task? _desktopClose;
    private bool _desktopCloseClaimed;
    private Task? _originalDesktopChildren;
    private IOriginalDesktopLoopOwner? _originalDesktopLoopOwner;
    private bool _profileLeaseBorrowed;
    private static IOriginalDesktopLoopOwner? _capturedDesktopRegistrationOwner;
    private ILogger<App>? _logger;
    private ServiceProvider? _provider;
    private IProcessProfileLease? _profileLease;
    private Task? _startupRetirement;
    private Exception? _startupFailure;
    private LocalStartupRefusalView? _startupFailureView;
    private bool _startupExpectedRefusal;
    private Task? _compositionTask;
    private Task? _compositionObservation;
    private Task<IProcessProfileLease>? _registrationInvocationTask;
    private Task<IProcessProfileLease>? _platformRegistrationTask;
    private Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>>? _originalPlatformRegistration;
    private ContentControl? _rootCompositionHost;
    private MainViewModel? _composedMainViewModel;
    private readonly HashSet<ContentControl> _activityCompositionHosts = new(ReferenceEqualityComparer.Instance);
    // Keep original native receivers even after disposal: a late native delivery
    // must encounter that retired owner, never a replacement application graph.
    private readonly List<IPlatformCallbackLifetime> _nativeCallbackOwners = [];

    public static IServiceProvider Services { get; private set; } = null!;

    // Only actual Desktop Main selects this owner before application creation.
    // Other hosts keep their existing unselected legacy shutdown behavior.
    public static IOriginalDesktopLoopOwner? OriginalDesktopLoopOwner { get; private set; }

    public static void SelectOriginalDesktopLoopOwner(IOriginalDesktopLoopOwner actualOwner)
    {
        ArgumentNullException.ThrowIfNull(actualOwner);
        if (OriginalDesktopLoopOwner is not null || Avalonia.Application.Current is not null)
            throw new InvalidOperationException("Select the original Desktop loop before application creation.");
        OriginalDesktopLoopOwner = actualOwner;
    }

    /// <summary>Selects the actual Desktop root's captured registration/context and borrowed lease semantics.</summary>
    public static void SelectOriginalCapturedDesktopRegistration(IOriginalDesktopLoopOwner sameOwner)
    {
        if (!ReferenceEquals(sameOwner, OriginalDesktopLoopOwner) || _capturedDesktopRegistrationOwner is not null
            || Avalonia.Application.Current is not null)
            throw new InvalidOperationException("The actual captured Desktop root cannot be replaced.");
        _capturedDesktopRegistrationOwner = sameOwner;
    }

    public App()
    {
        Name = "Kanakkupilla";
    }

    /// <summary>
    /// Set by each platform project (Android/iOS) before Avalonia initialization
    /// to register platform-specific service implementations.
    /// </summary>
    public static Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>>? PlatformServiceRegistration { get; set; }

    /// <summary>Host-supplied recovery actions for <see cref="LocalStartupRefusalReason.DatabaseKeyUnavailable"/>.</summary>
    public static StartupDatabaseRecoveryHandlers? DatabaseRecoveryHandlers { get; set; }

    /// <summary>Optional test/host override invoked when the Desktop close sequence triggers TryShutdown.</summary>
    internal Action<IClassicDesktopStyleApplicationLifetime>? DesktopShutdownInvoker { get; set; }

    internal bool HasDesktopShutdownDrainInitiated => _desktopDrainCoordinator.IsShuttingDown;

    public static void AttachDesktopSecureStorage(IInnvtSecureStorageController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _pendingDesktopSecureStorage = controller;
        if (Current is App app)
            app.BindDesktopSecureStorage(controller);
    }

    private void BindDesktopSecureStorage(IInnvtSecureStorageController? controller)
    {
        if (controller is null) return;
        _desktopStorageDrainAttachment?.Dispose();
        _desktopStorageDrainAttachment = _desktopDrainCoordinator.AttachSecureStorage(controller);
    }

    public override void Initialize()
    {
        Name = "Kanakkupilla";
        AvaloniaXamlLoader.Load(this);
        Name = "Kanakkupilla";
        EnableInheritedTextBoxFontSize(this);
    }

    internal static void EnableInheritedTextBoxFontSize(Avalonia.Application app)
    {
        if (!app.TryFindResource(typeof(TextBox), out var resource)
            || resource is not Avalonia.Styling.ControlTheme textBoxTheme)
            return;

        for (var i = textBoxTheme.Setters.Count - 1; i >= 0; i--)
        {
            if (textBoxTheme.Setters[i] is Avalonia.Styling.Setter setter
                && setter.Property == Avalonia.Controls.Primitives.TemplatedControl.FontSizeProperty)
                textBoxTheme.Setters.RemoveAt(i);
        }
    }

    /// <summary>
    /// Builds the composition root and attaches a non-sensitive loading view immediately.
    /// Database migration, preference reads, security routing, and deferred reconciliation are
    /// orchestrated asynchronously by <see cref="IAppStartupCoordinator"/>.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();

        // Logging — AddDebug() outputs to IDE console; in RELEASE builds consider
        // adding Serilog file/crash sink for production diagnostics.
        services.AddLogging(builder => builder.AddDebug());

        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IHostTopLevelAccessor, HostTopLevelAccessor>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IFontScaleService, FontScaleService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<INativeAccessRationaleState, NativeAccessRationaleState>();
        services.AddSingleton<IAppOverlayCoordinator>(sp =>
            new AppOverlayCoordinator(sp.GetService<IOnboardingExperienceService>()));
        services.AddSingleton<ILiteracyContentService, LocalizedLiteracyContentService>();
        services.AddSingleton<ISkiaReportPdfRenderer, SkiaHarfBuzzReportPdfRenderer>();
        services.AddSingleton<IAppLockState, AppLockState>();
        services.AddSingleton<INativeDocumentSession, NativeDocumentSession>();
        services.AddSingleton<IPrivacyPresentationState, PrivacyPresentationState>();
        services.AddSingleton<ILiveExchangeRateSession, LiveExchangeRateSession>();
        services.AddSingleton<IGatewayConnectionLifetime, GatewayConnectionLifetime>();
        services.AddSingleton<IAppLifecycleCoordinator, AppLifecycleCoordinator>();
        services.AddSingleton<ILocalNotificationActivationRouter, LocalNotificationActivationRouter>();
        services.AddSingleton<IAppReadinessReporter, NullAppReadinessReporter>();
        services.AddSingleton<IStartupAssetProvider, AvaloniaStartupAssetProvider>();
        services.AddSingleton<IAppStartupCoordinator, AppStartupCoordinator>();
        services.AddSingleton<IBiometricUnlockService, UnavailableBiometricUnlockService>();
        services.AddSingleton<ILocalNotificationService, UnavailableLocalNotificationService>();
        services.AddSingleton<AvaloniaUserFileService>();
        services.AddSingleton<IUserFileService>(provider => new RationaleGatedUserFileService(
            provider.GetRequiredService<AvaloniaUserFileService>(),
            provider.GetRequiredService<INativeAccessRationaleState>()));
        services.AddTransient<MainViewModel>();
        services.AddTransient<OnboardingViewModel>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<TransactionListViewModel>();
        services.AddTransient<StatementImportViewModel>();
        services.AddTransient<StatementReviewViewModel>();
        services.AddTransient<BudgetListViewModel>();
        services.AddTransient<GoalListViewModel>();
        services.AddTransient<AccountListViewModel>();
        services.AddTransient<AccountDetailViewModel>();
        services.AddTransient<PlanViewModel>();
        services.AddTransient<UnifiedAgendaViewModel>();
        services.AddTransient<ReportsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<AlertsCenterViewModel>();
        services.AddTransient<LockViewModel>();
        services.AddTransient<SetupWizardViewModel>();
        services.AddTransient<AddEditTransactionViewModel>();
        services.AddTransient<AddEditBudgetViewModel>();
        services.AddTransient<AddEditGoalViewModel>();
        services.AddTransient<AddEditAccountViewModel>();
        services.AddTransient<BalanceSheetViewModel>();
        services.AddTransient<CashFlowAutomationViewModel>();
        services.AddTransient<CategoryPresentationViewModel>();
        services.AddTransient<CategoryPresentationEditorViewModel>();

        // The existing brand shell owns no provider, protected view model or data.
        var frameworkCompletionEntered = false;
        try
        {
            AttachPreCompositionLoading();
            frameworkCompletionEntered = true;
            base.OnFrameworkInitializationCompleted();
            BeginOriginalComposition(services, PlatformServiceRegistration);
        }
        catch (Exception startupFailure)
        {
            _closing = true;
            Services = null!;
            _startupFailure = startupFailure;
            _startupRetirement = RetireFailedStartupAsync(startupFailure);
            try { AttachStartupFailure(_startupRetirement.IsCompletedSuccessfully && IsExpectedStartupRefusal()); }
            catch (Exception presentationFailure) { RetainStartupSecondaryFailure(presentationFailure); }
            if (!frameworkCompletionEntered)
            {
                try { base.OnFrameworkInitializationCompleted(); }
                catch (Exception completionFailure) { RetainStartupSecondaryFailure(completionFailure); }
            }
        }
    }

    private void BeginOriginalComposition(IServiceCollection services,
        Func<IServiceCollection, Action<IProcessProfileLease>, Action, Task<IProcessProfileLease>>? originalRegistration)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_compositionTask is not null)
            throw new InvalidOperationException("The original application composition was already entered.");
        _originalPlatformRegistration = originalRegistration; // Keep the exact original supplier closure/frame.
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _compositionTask = ComposeOriginalAsync(services, published.Task);
        _compositionObservation = ObserveOriginalCompositionAsync(_compositionTask);
        published.SetResult(); // Actual composition and outside observer already belong to App.
    }

    private async Task ComposeOriginalAsync(IServiceCollection services, Task published)
    {
        // An uncompleted publication barrier, not scheduling assumptions, owns first entry.
        await published;
        Dispatcher.UIThread.VerifyAccess();
        VerifyContinuingStartup();
        var registration = _originalPlatformRegistration
            ?? throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);
        var invocationPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var onOriginalContext = ReferenceEquals(_capturedDesktopRegistrationOwner, _originalDesktopLoopOwner)
            && _originalDesktopLoopOwner is not null;
        async Task<IProcessProfileLease> InvokeOriginalRegistrationAsync()
        {
            if (onOriginalContext) await invocationPublished.Task;
            else await invocationPublished.Task.ConfigureAwait(false);
            VerifyContinuingStartup();
            var originalProducer = registration(services, onOriginalContext ? RetainBorrowedProfileLease : RetainProfileLease, VerifyContinuingStartup)
                ?? throw new InvalidOperationException("The original platform registration producer is unavailable.");
            _platformRegistrationTask = originalProducer; // Retain the exact callback-returned helper task.
            if (onOriginalContext) return await originalProducer;
            return await originalProducer.ConfigureAwait(false);
        }
        var originalInvocation = onOriginalContext ? InvokeOriginalRegistrationAsync()
            : Task.Run(InvokeOriginalRegistrationAsync);
        _registrationInvocationTask = originalInvocation; // Own entry, on-stack callback and returned task.
        invocationPublished.SetResult(); // Callback cannot enter before actual dispatch-task publication.
        var returnedLease = await originalInvocation;
        Dispatcher.UIThread.VerifyAccess();
        VerifyContinuingStartup(); // A settled registration does not admit a graph after close.
        if (returnedLease is null || !ReferenceEquals(returnedLease, _profileLease))
            throw new InvalidOperationException("Platform registration returned a different profile owner.");
        ComposeOriginalProtectedGraph(services);
    }

    private void VerifyContinuingStartup()
    {
        if (_closing)
            throw new OperationCanceledException("The original application startup admission is closed.");
    }

    private async Task ObserveOriginalCompositionAsync(Task originalComposition)
    {
        try { await originalComposition; }
        catch (Exception startupFailure)
        {
            _closing = true;
            Services = null!;
            _startupFailure = startupFailure;
            // This observer is outside the exact producer it has already joined.
            _startupRetirement = RetireFailedStartupAsync(startupFailure);
            await _startupRetirement;
        }
    }

    private void ComposeOriginalProtectedGraph(IServiceCollection services)
    {
        VerifyContinuingStartup();
        var provider = services.BuildServiceProvider();
        _provider = provider;
        if (provider.GetService<Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService>()
            is IInnvtSecureStorageController runtimeStorageController)
            BindDesktopSecureStorage(runtimeStorageController);
        else if (_pendingDesktopSecureStorage is { } pendingStorage)
            BindDesktopSecureStorage(pendingStorage);
        VerifyContinuingStartup();
        var work = provider.GetRequiredService<IAppWorkLifetime>();
        INavigationRetirement? navigationRetirement = null;
        var retire = new List<Action>
            {
                StopInactivityTimer, DisposePresentationPreferences, RetireRootViews
            };
        // Establish the original work drain before resolving any graph initializer.
        _shutdown = new AppShutdownCoordinator(work, retire,
            () => navigationRetirement?.RetireAsync()
                ?? (_originalDesktopLoopOwner is null ? Task.CompletedTask
                    : throw new InvalidOperationException("The actual Desktop navigation retirement owner is unavailable.")),
            () => provider.DisposeAsync().AsTask(), ReleaseProfileLease);
        if (_originalDesktopLoopOwner is { } originalOwner)
            _shutdown.SelectOriginalDesktopProviderOwner(originalOwner);
        if (provider.GetService<ILocalDataOperationCoordinator>()
            is IOriginalLocalDataOperationCoordinator { HasOriginalOperationSource: true } originalDataOperations)
            _shutdown.SelectOriginalDataOperationOwner(originalDataOperations);
        VerifyContinuingStartup();
        if (!ReferenceEquals(provider.GetService<IProcessProfileLease>(), _profileLease))
            throw new InvalidOperationException("The service graph borrowed a different profile owner.");
        VerifyContinuingStartup();
        var navigation = provider.GetRequiredService<INavigationService>();
        navigationRetirement = (INavigationRetirement)navigation;
        _logger = provider.GetRequiredService<ILogger<App>>();

        VerifyContinuingStartup();
        var lifecycle = provider.GetRequiredService<IAppLifecycleCoordinator>();
        retire.Add(((IDisposable)lifecycle).Dispose);
        VerifyContinuingStartup();
        var notifications = provider.GetRequiredService<ILocalNotificationActivationRouter>();
        retire.Add(((IDisposable)notifications).Dispose);
        VerifyContinuingStartup();
        var notificationService = provider.GetRequiredService<ILocalNotificationService>();
        if (notificationService is IPlatformCallbackLifetime nativeNotifications)
        {
            _nativeCallbackOwners.Add(nativeNotifications);
            retire.Add(nativeNotifications.RetireNativeCallbacks);
        }
        VerifyContinuingStartup();
        foreach (var nativeCallbacks in provider.GetServices<IPlatformCallbackLifetime>())
        {
            _nativeCallbackOwners.Add(nativeCallbacks);
            retire.Add(nativeCallbacks.RetireNativeCallbacks);
        }
        VerifyContinuingStartup();
        var liveRates = provider.GetRequiredService<ILiveExchangeRateSession>();
        retire.Add(((IDisposable)liveRates).Dispose);
        VerifyContinuingStartup();
        var gateway = provider.GetRequiredService<IGatewayConnectionLifetime>();
        retire.Add(((IDisposable)gateway).Dispose);
        VerifyContinuingStartup();
        var previews = provider.GetRequiredService<IStatementImportPreviewLifetime>();
        retire.Add(() => previews.Invalidate());
        VerifyContinuingStartup();
        var nativeDocument = provider.GetRequiredService<INativeDocumentSession>();
        retire.Add(((IDisposable)nativeDocument).Dispose);
        VerifyContinuingStartup();
        var localData = provider.GetRequiredService<ILocalDataOperationCoordinator>();
        retire.Add(localData.InvalidateLifecycle);
        VerifyContinuingStartup();
        var rationale = provider.GetRequiredService<INativeAccessRationaleState>();
        retire.Add(() => rationale.TryCancel());
        VerifyContinuingStartup();
        var appLock = provider.GetRequiredService<IAppLockState>();
        retire.Add(appLock.Lock);
        VerifyContinuingStartup();
        var theme = provider.GetRequiredService<IThemeService>();
        retire.Add(((IDisposable)theme).Dispose);
        VerifyContinuingStartup();
        var font = provider.GetRequiredService<IFontScaleService>();
        retire.Add(((IDisposable)font).Dispose);
        VerifyContinuingStartup();
        var mainVm = provider.GetRequiredService<MainViewModel>();
        retire.Add(mainVm.Retire);

        // Each participant's retirement was captured before its initialization.
        VerifyContinuingStartup();
        liveRates.Initialize();
        VerifyContinuingStartup();
        gateway.Initialize();
        VerifyContinuingStartup();
        notifications.Initialize();
        VerifyContinuingStartup();
        theme.SetTheme(AppTheme.Light);
        VerifyContinuingStartup();
        provider.GetRequiredService<ILocalizationService>().SetLanguage(AppLanguage.English);
        VerifyContinuingStartup();
        font.Initialize();
        VerifyContinuingStartup();
        InitializePresentationPreferences();
        VerifyContinuingStartup();
        navigation.NavigateTo<OnboardingViewModel>();

        VerifyContinuingStartup();
        _composedMainViewModel = mainVm;
        if (ApplicationLifetime is IActivityApplicationLifetime activityLifetime)
        {
            foreach (var host in _activityCompositionHosts.ToArray()) PublishCompositionHost(host);
            activityLifetime.MainViewFactory = CreateActivityCompositionHost;
        }
        else if (_rootCompositionHost is not null)
        {
            _rootView = new MainView(provider); // Retain before binding/publication can reenter.
            _rootView.SetOwnedDataContext(mainVm);
            VerifyContinuingStartup();
            _rootCompositionHost.Content = _rootView;
        }
        VerifyContinuingStartup();
        StartInactivityTimer();
#if DEBUG
        Tokens.TokenSyncValidator.Validate();
#endif
        // Native lifecycle callbacks may enter only the fully initialized graph.
        VerifyContinuingStartup();
        Services = provider;
        foreach (var nativeCallbacks in _nativeCallbackOwners)
        {
            VerifyContinuingStartup();
            nativeCallbacks.InitializeNativeCallbacks();
        }
    }

    private static Control CreatePreCompositionLoadingView()
    {
        // Reuse the actual brand/logo/loading markup; do not resolve OnboardingViewModel.
        var view = new OnboardingView { IsEnabled = false };
        // This view alone borrows the existing compiled English wording, before
        // the protected graph's localization owner or preferences can exist.
        view.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
        {
            Source = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
        });
        view.FindControl<StackPanel>("LoadingFeedback")!.IsVisible = true;
        return view;
    }

    private void AttachPreCompositionLoading()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
            activity.MainViewFactory = CreateActivityCompositionHost;
        else
        {
            _rootCompositionHost = new ContentControl { Content = CreatePreCompositionLoadingView() };
            if (ApplicationLifetime is ISingleViewApplicationLifetime single)
                single.MainView = _rootCompositionHost;
            else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var mainWindow = new Window
                {
                    Title = "Kanakkupilla",
                    Content = _rootCompositionHost,
                };
                Innvt.Framework.Avalonia.Presentation.InnvtWindowChrome.SetEnableUnifiedChrome(mainWindow, true);
                Innvt.Framework.Avalonia.Presentation.InnvtWindowChrome.ApplyDesktopWindowDefaults(
                    mainWindow,
                    defaultWidth: 1200,
                    defaultHeight: 820,
                    minWidth: 390,
                    minHeight: Innvt.Framework.Avalonia.Presentation.InnvtWindowChrome.DefaultTilingSafeMinHeight,
                    allowTransparency: true);
                desktop.MainWindow = mainWindow;
                if (OriginalDesktopLoopOwner is { } originalOwner)
                {
                    _originalDesktopLoopOwner = originalOwner;
                    originalOwner.ReceiveOriginalApplication(this, desktop);
                }
                ConfigureDesktopShutdown(desktop); // The original loading window already owns close.
            }
        }
    }

    private Control CreateActivityCompositionHost()
    {
        Dispatcher.UIThread.VerifyAccess();
        var host = new ContentControl();
        _activityCompositionHosts.Add(host);
        host.Loaded += OnCompositionHostLoaded;
        host.Unloaded += OnCompositionHostUnloaded;
        PublishCompositionHost(host);
        return host;
    }

    private void OnCompositionHostLoaded(object? sender, RoutedEventArgs args)
    {
        if (sender is not ContentControl host) return;
        _activityCompositionHosts.Add(host);
        PublishCompositionHost(host);
    }

    private void OnCompositionHostUnloaded(object? sender, RoutedEventArgs args)
    {
        if (sender is ContentControl host) _activityCompositionHosts.Remove(host);
        // Existing MainView owns its exact host release and App retains every failed root.
    }

    private void PublishCompositionHost(ContentControl host)
    {
        if (_closing)
        {
            if (host.Content is LocalStartupRefusalView refusal)
                refusal.SetExpectedRefusal(_startupExpectedRefusal, GetStartupRefusalReason(), CreateScopedRecoveryHandlers());
            else host.Content = new LocalStartupRefusalView(_startupExpectedRefusal, GetStartupRefusalReason(), CreateScopedRecoveryHandlers());
        }
        else if (_composedMainViewModel is not null && _provider is not null)
        {
            if (host.Content is not MainView)
                host.Content = CreateActivityRootView(_provider, _composedMainViewModel);
        }
        else if (host.Content is not OnboardingView)
            host.Content = CreatePreCompositionLoadingView();
    }

    private Control CreateActivityRootView(IServiceProvider provider, MainViewModel mainVm)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_closing)
            return new LocalStartupRefusalView(_startupExpectedRefusal,
                GetStartupRefusalReason(),
                CreateScopedRecoveryHandlers());
        var view = new MainView(provider);
        _activityRootViews.Add(view); // Custody precedes binding and factory publication.
        view.Loaded += OnActivityRootLoaded;
        view.Unloaded += OnActivityRootUnloaded;
        view.SetOwnedDataContext(mainVm);
        return view;
    }

    private void OnActivityRootLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is not MainView view) return;
        _activityRootViews.Add(view);
        // MainView raises Loaded before resolving services. A late reload may not
        // reopen the protected graph after application admission has closed.
        if (_closing) RetireRootView(view);
    }

    private void OnActivityRootUnloaded(object? sender, RoutedEventArgs e)
    {
        // MainView releases its host before raising Unloaded. A successful unload
        // releases strong App custody, while subscriptions guard a later reload.
        if (sender is MainView view && !_rootRetirementFailures.ContainsKey(view))
            _activityRootViews.Remove(view);
    }

    private void RetireRootViews()
    {
        Dispatcher.UIThread.VerifyAccess();
        var views = new HashSet<MainView>(_activityRootViews, ReferenceEqualityComparer.Instance);
        views.UnionWith(_rootRetirementFailures.Keys);
        if (_rootView is not null) views.Add(_rootView);
        var failures = new List<Exception>();
        foreach (var view in views)
        {
            try { RetireRootView(view); }
            catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count != 0)
            throw new AggregateException("Application root retirement failed.", failures);
    }

    private void RetireRootView(MainView view)
    {
        if (_rootRetirementFailures.TryGetValue(view, out var previousFailure))
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(previousFailure).Throw();
        // A nested refusal is not the settled result of the original retirement.
        if (view.IsRetirementInProgress || !_rootRetirementsInProgress.Add(view))
            throw new InvalidOperationException("The original application root retirement is still in progress.");
        try
        {
            try { view.Retire(); }
            catch (Exception failure)
            {
                _activityRootViews.Add(view);
                _rootRetirementFailures.TryAdd(view, failure);
                throw;
            }
            _activityRootViews.Remove(view); // A failed original remains in App custody.
        }
        finally { _rootRetirementsInProgress.Remove(view); }
    }

    private async Task RetireFailedStartupAsync(Exception primaryFailure)
    {
        try
        {
            if (_originalDesktopLoopOwner is not null)
            {
                // No outer DI/provider tail belongs inside the original loop producer,
                // including failed startup. Unknown work ownership remains held.
                if (_shutdown is not null) await _shutdown.DrainOriginalChildrenAsync();
                else if (_provider is not null)
                    throw new InvalidOperationException("Original Desktop work owner unavailable; provider/profile retained.");
            }
            else if (_shutdown is not null)
                await _shutdown.CloseAsync();
            else if (_provider is not null)
            {
                await _provider.DisposeAsync();
                // A failed work-lifetime resolution cannot establish quiescence.
                // Retain the explicit lease until exit rather than guess at custody.
                throw new InvalidOperationException(
                    "Startup work ownership could not be captured; profile ownership is retained.");
            }
            else ReleaseProfileLease(); // Provider construction entered no application graph.
        }
        catch (Exception retirementFailure)
        {
            _startupFailure = new AggregateException(
                "Application startup and retirement failed.", primaryFailure, retirementFailure);
        }
        try { System.Diagnostics.Trace.TraceError("Application startup failed: {0}", _startupFailure); }
        catch (Exception reportingFailure) { RetainStartupSecondaryFailure(reportingFailure); }
        // Typed refusal guidance is appropriate only after successful retirement.
        try { AttachStartupFailure(IsExpectedStartupRefusal()); }
        catch (Exception presentationFailure) { RetainStartupSecondaryFailure(presentationFailure); }
    }

    private bool IsExpectedStartupRefusal()
        => _startupFailure is DatabaseKeyRecoveryRequiredException
            or DatabaseMigrationRecoveryRequiredException
            or ProcessProfileLeaseUnavailableException
            or ProtectedStorageUnavailableException
            or DesktopProfileConfigurationException
            or MobileProfileConfigurationException;

    private LocalStartupRefusalReason GetStartupRefusalReason()
        => _startupFailure switch
        {
            DatabaseKeyRecoveryRequiredException => LocalStartupRefusalReason.DatabaseKeyUnavailable,
            DatabaseMigrationRecoveryRequiredException { Kind: DatabaseMigrationRecoveryKind.DowngradeRequired }
                => LocalStartupRefusalReason.DowngradeRequired,
            DatabaseMigrationRecoveryRequiredException { Kind: DatabaseMigrationRecoveryKind.MigrationFailedRestored }
                => LocalStartupRefusalReason.MigrationFailedRestored,
            DesktopProfileConfigurationException => LocalStartupRefusalReason.DesktopConfiguration,
            MobileProfileConfigurationException => LocalStartupRefusalReason.MobileIdentity,
            ProcessProfileLeaseUnavailableException { Reason: ProcessProfileLeaseUnavailableReason.AlreadyOwned }
                => LocalStartupRefusalReason.ProfileAlreadyInUse,
            ProcessProfileLeaseUnavailableException { Reason: ProcessProfileLeaseUnavailableReason.LockingUnverified }
                => LocalStartupRefusalReason.ProfileOwnershipUnverified,
            ProcessProfileLeaseUnavailableException { Reason: ProcessProfileLeaseUnavailableReason.AccessFailure }
                => LocalStartupRefusalReason.ProfileAccessUnavailable,
            _ => LocalStartupRefusalReason.ProtectedProfile,
        };

    private void RetainStartupSecondaryFailure(Exception failure)
        => _startupFailure = new AggregateException(
            "Application startup and failure handling failed.", _startupFailure!, failure);

    private void ReleaseProfileLease()
    {
        if (_profileLeaseBorrowed)
            throw new InvalidOperationException("The common captured lease remains owned by its original root.");
        var lease = _profileLease;
        if (lease is null) return;
        lease.Dispose();
        _profileLease = null; // A failed release retains the actual lease object.
    }

    private void RetainBorrowedProfileLease(IProcessProfileLease lease)
    {
        if (!ReferenceEquals(_capturedDesktopRegistrationOwner, _originalDesktopLoopOwner))
            throw new InvalidOperationException("The original captured Desktop root differs.");
        RetainProfileLease(lease);
        _profileLeaseBorrowed = true;
    }

    private void RetainProfileLease(IProcessProfileLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (_profileLease is not null && !ReferenceEquals(_profileLease, lease))
            throw new InvalidOperationException("The application already owns a different database profile.");
        _profileLease = lease; // Fixed no-I/O publication before protected access.
    }

    private StartupDatabaseRecoveryHandlers? CreateScopedRecoveryHandlers()
    {
        if (DatabaseRecoveryHandlers is not { } handlers)
            return null;

        return handlers with
        {
            DiagnosticSummary = handlers.DiagnosticSummary ?? FormatStartupDiagnosticSummary(_startupFailure),
            RelaunchApplication = () =>
            {
                try { handlers.RelaunchApplication?.Invoke(); }
                finally
                {
                    if (Dispatcher.UIThread.CheckAccess())
                        BeginDesktopClose();
                    else
                        Dispatcher.UIThread.Post(BeginDesktopClose);
                }
            },
            QuitApplication = () =>
            {
                try { handlers.QuitApplication?.Invoke(); }
                finally
                {
                    if (Dispatcher.UIThread.CheckAccess())
                        BeginDesktopClose();
                    else
                        Dispatcher.UIThread.Post(BeginDesktopClose);
                }
            },
        };
    }

    private static string? FormatStartupDiagnosticSummary(Exception? failure)
    {
        if (failure is DatabaseMigrationRecoveryRequiredException migration)
        {
            var parts = new List<string> { $"Details: {migration.Message}" };
            if (!string.IsNullOrWhiteSpace(migration.PreMigrationSnapshotPath))
                parts.Add($"Snapshot: {Path.GetFileName(migration.PreMigrationSnapshotPath)}");
            if (!string.IsNullOrWhiteSpace(migration.PreMigrationSnapshotSha384))
                parts.Add($"SHA-384: {migration.PreMigrationSnapshotSha384[..Math.Min(16, migration.PreMigrationSnapshotSha384.Length)]}...");
            return string.Join("\n", parts);
        }

        return failure is null ? null : $"Failure type: {failure.GetType().Name} — {failure.Message}";
    }

    public void ClearBorrowedProfileLeaseAfterHostRelease()
    {
        _profileLease = null;
    }

    private void AttachStartupFailure(bool expectedRefusal)
    {
        _startupExpectedRefusal = expectedRefusal;
        var refusalReason = GetStartupRefusalReason();
        var recoveryHandlers = CreateScopedRecoveryHandlers();
        foreach (var host in _activityCompositionHosts.ToArray()) PublishCompositionHost(host);
        if (_startupFailureView is not null)
        {
            _startupFailureView.SetExpectedRefusal(expectedRefusal, refusalReason, recoveryHandlers);
            return;
        }
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
            activity.MainViewFactory = () => _startupFailureView = new LocalStartupRefusalView(_startupExpectedRefusal,
                GetStartupRefusalReason(), CreateScopedRecoveryHandlers());
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            _startupFailureView = new LocalStartupRefusalView(expectedRefusal, refusalReason, recoveryHandlers);
            if (_rootCompositionHost is not null) _rootCompositionHost.Content = _startupFailureView;
            else single.MainView = _startupFailureView;
        }
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _startupFailureView = new LocalStartupRefusalView(expectedRefusal, refusalReason, recoveryHandlers);
            if (_rootCompositionHost is not null)
                _rootCompositionHost.Content = _startupFailureView;
            else
            {
                var failureWindow = new Window
                {
                    Title = "Kanakkupilla",
                    Content = _startupFailureView
                };
                Innvt.Framework.Avalonia.Presentation.InnvtWindowChrome.SetEnableUnifiedChrome(failureWindow, true);
                Innvt.Framework.Avalonia.Presentation.InnvtWindowChrome.ApplyDesktopWindowDefaults(
                    failureWindow,
                    defaultWidth: 700,
                    defaultHeight: 540,
                    minWidth: 390,
                    minHeight: Innvt.Framework.Avalonia.Presentation.InnvtWindowChrome.DefaultTilingSafeMinHeight,
                    allowTransparency: true);
                desktop.MainWindow = failureWindow;
                ConfigureDesktopShutdown(desktop);
            }
        }
    }

    /// <summary>Optional presentation only; platform callers run privacy/lock guards first.</summary>
    public static void UpdatePresentationActivity(bool active)
    {
        if (Avalonia.Application.Current is not App app || app._closing) return;
        app.UpdateOriginalPresentationActivity(active);
    }

    /// <summary>Captures this original application once for its owned native callbacks.</summary>
    public static Action<bool> CaptureOriginalPresentationActivity()
    {
        if (Avalonia.Application.Current is not App app)
            throw new InvalidOperationException("The original application presentation owner is unavailable.");
        return app.UpdateOriginalPresentationActivity;
    }

    private void UpdateOriginalPresentationActivity(bool active)
    {
        if (_closing) return;
        try { _presentationClasses?.SetActive(active); }
        catch (Exception failure) { ReportPresentationFailure(failure); }
    }

    private void InitializePresentationPreferences()
    {
        try
        {
            _presentationPreferences = _provider!.GetService<PresentationPreferencesPresenter>();
            if (_presentationPreferences is null)
                ReportPresentationFailure(new InvalidOperationException("System presentation preferences are not registered."));
        }
        catch (Exception failure) { ReportPresentationFailure(failure); }
        _presentationClasses = new PresentationClassLease(
            _provider!.GetRequiredService<IHostTopLevelAccessor>(),
            _presentationPreferences, ReportPresentationFailure);
    }

    private void DisposePresentationPreferences()
    {
        var classes = _presentationClasses;
        var preferences = _presentationPreferences;
        _presentationClasses = null;
        _presentationPreferences = null;
        var failures = new List<Exception>();
        try { classes?.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        try { preferences?.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count != 0)
            throw new AggregateException("Presentation retirement failed.", failures);
    }

    private static void ReportPresentationFailure(Exception failure)
    {
        try
        {
            if (Services?.GetService<ILogger<App>>() is { } logger)
                logger.LogWarning(failure, "Optional presentation preferences unavailable");
            else System.Diagnostics.Trace.TraceError("Optional presentation preferences: {0}", failure);
        }
        catch (Exception reportingFailure)
        {
            System.Diagnostics.Trace.TraceError("Presentation failure: {0}; diagnostic failure: {1}",
                failure, reportingFailure);
        }
    }

    private void StartInactivityTimer()
    {
        _inactivityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _inactivityTimer.Tick += OnInactivityTick;
        _inactivityTimer.Start();
    }

    private void OnInactivityTick(object? sender, EventArgs args)
    {
        if (!_closing) Services.GetRequiredService<IAppLifecycleCoordinator>().CheckInactivity();
    }

    private void StopInactivityTimer()
    {
        var timer = _inactivityTimer;
        _inactivityTimer = null;
        if (timer is null) return;
        timer.Stop();
        timer.Tick -= OnInactivityTick;
    }

    private void ConfigureDesktopShutdown(IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.ShutdownRequested -= OnShutdownRequested;
        desktop.ShutdownRequested += OnShutdownRequested;
        desktop.MainWindow!.Closing += OnDesktopClosing;
    }

    private static readonly TimeSpan DesktopCloseDrainTimeout = DesktopShutdownDrainCoordinator.MaxDrainBudget;
    private int _desktopCloseForceRequests;

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs args)
    {
        if (_allowDesktopClose) return;
        args.Cancel = true;
        if (_desktopCloseClaimed && Interlocked.Increment(ref _desktopCloseForceRequests) >= 1
            && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _allowDesktopClose = true;
                InvokeDesktopShutdown(desktop);
            });
            return;
        }
        BeginDesktopClose();
    }

    private void OnDesktopClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_allowDesktopClose) return;
        args.Cancel = true; // Keep the root/dispatcher alive through UI retirement and drain.
        if (_desktopCloseClaimed && Interlocked.Increment(ref _desktopCloseForceRequests) >= 1
            && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _allowDesktopClose = true;
                InvokeDesktopShutdown(desktop);
            });
            return;
        }
        BeginDesktopClose();
    }

    private void BeginDesktopClose()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_desktopCloseClaimed) return;
        _desktopCloseClaimed = true;
        _closing = true; // Publish before any synchronous cancellation/retirement callback.
        if (_pendingDesktopSecureStorage is { } pendingStorage)
            BindDesktopSecureStorage(pendingStorage);
        // Suppress secure-storage reads at 0 ms before awaiting bounded async drain.
        _ = _desktopDrainCoordinator.BeginShutdownAsync();
        Services = null!;
        if (_originalDesktopLoopOwner is { } originalOwner)
        {
            _originalDesktopChildren = DrainOriginalDesktopChildrenAsync();
            // Receive SAME real closed producer on the original UI thread BEFORE
            // inspection/await and before the synchronous loop may return.
            originalOwner.ReceiveOriginalChildrenDrain(this, _originalDesktopChildren);
        }
        _desktopClose = CompleteDesktopCloseAsync();
    }

    private async Task CompleteDesktopCloseAsync()
    {
        var hasDesktopLifetime = ApplicationLifetime is IClassicDesktopStyleApplicationLifetime;
        var timedOutWaitingForDesktopDrain = false;
        try
        {
            Task drainTask;
            if (_originalDesktopLoopOwner is not null)
                drainTask = _originalDesktopChildren
                    ?? throw new InvalidOperationException("The actual Desktop children were not received.");
            else
            {
                drainTask = CompleteNonOriginalLoopCloseAsync();
            }

            if (hasDesktopLifetime)
            {
                var finished = await Task.WhenAny(drainTask, Task.Delay(DesktopCloseDrainTimeout));
                if (!ReferenceEquals(finished, drainTask))
                {
                    timedOutWaitingForDesktopDrain = true;
                    try { _logger?.LogWarning("Desktop close drain exceeded {Timeout}; proceeding with clean shutdown.", DesktopCloseDrainTimeout); }
                    catch (Exception) { System.Diagnostics.Trace.TraceWarning("Desktop close drain timed out."); }
                }
                else
                {
                    await drainTask;
                }
            }
            else
            {
                await drainTask;
            }
        }
        catch (Exception failure)
        {
            // Retain/observe disposal failures; DI does not promise attempt-all siblings.
            // An unfinished producer never reaches here: stable quiescence still waits.
            try { _logger?.LogError(failure, "Orderly application shutdown failed"); }
            catch (Exception) { System.Diagnostics.Trace.TraceError("Orderly shutdown failed."); }
        }
        if (!hasDesktopLifetime || !timedOutWaitingForDesktopDrain)
        {
            if (_originalDesktopLoopOwner is not null)
            {
                if (!CanReturnOriginalManagedDesktopLoop()) return;
            }
            else if ((_profileLease is not null && !_profileLeaseBorrowed)
                || (_provider is not null && _shutdown?.ActualRetirementTask?.IsCompletedSuccessfully != true))
            {
                return;
            }
        }
        // Do not recurse into the synchronous Closing/ShutdownRequested notification.
        Dispatcher.UIThread.Post(() =>
        {
            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
            _allowDesktopClose = true;
            InvokeDesktopShutdown(desktop);
        });
    }

    private void InvokeDesktopShutdown(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (DesktopShutdownInvoker is { } invoker)
        {
            invoker(desktop);
            return;
        }
        desktop.TryShutdown();
    }

    private async Task CompleteNonOriginalLoopCloseAsync()
    {
        // Unselected legacy close never abandons a pregraph baseline producer.
        if (_compositionObservation is not null) await _compositionObservation;
        if (_startupRetirement is not null) await _startupRetirement;
        else if (_shutdown is not null) await _shutdown.CloseAsync();
        else ReleaseProfileLease();
    }

    private async Task DrainOriginalDesktopChildrenAsync()
    {
        // Actual producer over original composition + closed ordinary work; no
        // CompletedTask fallback, common final, outer DI or provider disposal.
        if (_compositionObservation is not null) await _compositionObservation;
        else
        {
            if (_compositionTask is not null) await ObserveWithoutRethrowAsync(_compositionTask);
            if (_registrationInvocationTask is not null) await ObserveWithoutRethrowAsync(_registrationInvocationTask);
            if (_platformRegistrationTask is not null) await ObserveWithoutRethrowAsync(_platformRegistrationTask);
        }
        if (_startupRetirement is not null) await _startupRetirement;
        if (_shutdown is not null)
        {
            var actualDrain = _shutdown.DrainOriginalChildrenAsync();
            Exception? actualFailure = null;
            try { await actualDrain; }
            catch (Exception failure) { actualFailure = failure; }
            // Promise publication may precede its actual producer body's return.
            if (_shutdown.OriginalChildrenDrainBodyTask is { } actualBody) await actualBody;
            else throw new InvalidOperationException("Actual child-drain body unavailable.");
            if (actualFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(actualFailure).Throw();
        }
        else
        {
            if (_provider is not null)
                throw new InvalidOperationException("The actual provider has no captured work-drain owner.");
            // An actually absent protected graph still retires concrete loading/presentation roots.
            StopInactivityTimer();
            DisposePresentationPreferences();
            RetireRootViews();
        }
    }

    private static async Task ObserveWithoutRethrowAsync(Task task)
    {
        try { await task; }
        catch (Exception) { }
    }

    private bool CanReturnOriginalManagedDesktopLoop()
        => _closing && _originalDesktopChildren?.IsCompleted == true
            && (_compositionTask is null || _compositionTask.IsCompleted)
            && (_compositionObservation is null || _compositionObservation.IsCompleted)
            && (_registrationInvocationTask is null || _registrationInvocationTask.IsCompleted)
            && (_platformRegistrationTask is null || _platformRegistrationTask.IsCompleted)
            && (_startupRetirement is null || _startupRetirement.IsCompleted)
            && ((_provider is null && _shutdown is null && (_profileLease is null || _profileLeaseBorrowed))
                || (_profileLeaseBorrowed && _provider is not null && _profileLease is not null
                    && _shutdown?.IsQuiescent == true));

    public void RequireOriginalClosedDesktopChildren(IOriginalDesktopLoopOwner sameOwner, Task exactChildrenFullTask)
    {
        if (!ReferenceEquals(sameOwner, _originalDesktopLoopOwner)
            || !ReferenceEquals(exactChildrenFullTask, _originalDesktopChildren)
            || !CanReturnOriginalManagedDesktopLoop() || _desktopClose?.IsCompleted != true)
            throw new InvalidOperationException("The actual closed managed Desktop children have not returned.");
        // Core still independently observes the SAME faulted Task; logging is not a clean receipt.
    }

    public void ReceiveOriginalManagedDesktopReturn(IOriginalDesktopLoopOwner sameOwner)
    {
        RequireOriginalClosedDesktopChildren(sameOwner, _originalDesktopChildren
            ?? throw new InvalidOperationException("Actual Desktop child producer unavailable."));
        sameOwner.RequireOriginalLoopReturned(this, _originalDesktopChildren);
        _originalDesktopChildren.GetAwaiter().GetResult();
        // Captured provider/lease remain rooted here. The SAME outside loop owner must
        // receive its actual common final/context outcomes before the DI tail below.
    }

    public bool HasCapturedDesktopProvider =>
        _profileLeaseBorrowed && _shutdown is not null && _provider is not null && _profileLease is not null;

    public async Task CompleteOriginalCapturedProviderReturnAsync(IOriginalDesktopLoopOwner sameOwner,
        Task actualReturnedCommonLifecycle)
    {
        RequireOriginalClosedDesktopChildren(sameOwner, _originalDesktopChildren
            ?? throw new InvalidOperationException("Actual closed Desktop children unavailable."));
        sameOwner.RequireOriginalLoopReturned(this, _originalDesktopChildren);
        if (!_profileLeaseBorrowed || _shutdown is null || _provider is null || _profileLease is null
            || !actualReturnedCommonLifecycle.IsCompletedSuccessfully)
            throw new InvalidOperationException("The actual common return/provider tail is unavailable.");
        var actualTail = _shutdown.CompleteOriginalDesktopProviderTailAsync(sameOwner, actualReturnedCommonLifecycle);
        await actualTail.ConfigureAwait(false);
        if (_shutdown.OriginalProviderTailBodyTask is { } actualBody) await actualBody.ConfigureAwait(false);
        else throw new InvalidOperationException("The actual provider-tail body was not received.");
        // DI borrowed these instances; no independent common-lease Dispose is allowed.
        _provider = null;
        _profileLease = null;
    }

}
