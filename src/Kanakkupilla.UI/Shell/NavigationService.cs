using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.Services;

public sealed class NavigationService : INavigationService, IAuthenticationNavigation, INavigationRetirement
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<NavigationService> _logger;
    private readonly IAppLockState? _lockState;
    private readonly Stack<ViewModelBase> _navigationStack = new();
    private IBackNavigationHandler? _activeBackHandler;
    private readonly IAppWorkLifetime? _work;
    private bool _retired;
    private long _revision;
    private long _backInputRevision;
    private Task? _retirement;
    private bool IsRetired => _retired || _work?.IsClosing == true;
    private AuthenticationSuspension? _authenticationSuspension;
    private readonly List<MainViewModel> _ownedRoots = [];
    private object? _ownedNavigationEpoch = new();
    private bool _ownedNavigationComplete = true;

    internal object? CaptureOwnedNavigationEpoch() => _ownedNavigationEpoch;
    internal bool IsOwnedNavigationCurrent(object? epoch) => !_retired && _ownedNavigationComplete
        && epoch is not null && ReferenceEquals(epoch, _ownedNavigationEpoch);
    internal void RegisterOwnedRoot(MainViewModel root)
    {
        if (!_ownedRoots.Contains(root)) _ownedRoots.Add(root);
    }
    internal void UnregisterOwnedRoot(MainViewModel root) => _ownedRoots.Remove(root);

    private object BeginOwnedNavigation()
    {
        // All original roots refuse before allocation or the first individual root cleanup callback.
        _ownedNavigationComplete = false;
        _ownedNavigationEpoch = null;
        var epoch = new object();
        _ownedNavigationEpoch = epoch;
        foreach (var root in _ownedRoots.ToArray())
        {
            if (!ReferenceEquals(epoch, _ownedNavigationEpoch)) break;
            root.InvalidateOwnedNavigation();
        }
        return epoch;
    }

    private void CompleteOwnedNavigation(object epoch)
    {
        if (IsRetired || !ReferenceEquals(epoch, _ownedNavigationEpoch)) return;
        _ownedNavigationComplete = true;
        foreach (var root in _ownedRoots.ToArray())
        {
            if (!ReferenceEquals(epoch, _ownedNavigationEpoch)) break;
            root.CompleteOwnedNavigation(this, epoch);
        }
    }

    public NavigationService(
        IServiceProvider serviceProvider,
        ILogger<NavigationService> logger,
        IAppLockState? lockState = null,
        IAppWorkLifetime? work = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _lockState = lockState;
        _work = work;
    }

    public ViewModelBase? CurrentView => _navigationStack.TryPeek(out var vm) ? vm : null;
    public bool CanGoBack => _authenticationSuspension is null && _navigationStack.Count > 1;
    public bool CanHandleBackRequest => CanGoBack
        || CurrentView is IBackNavigationHandler { CanHandleBackRequest: true };

    public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
        => RunNavigationPrelude(() => ResolveAndNavigate<TViewModel>(null));

    public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
        => RunNavigationPrelude(() => ResolveAndNavigate(configure));

    private Task ResolveAndNavigate<TViewModel>(Action<TViewModel>? configure) where TViewModel : ViewModelBase
    {
        if (IsRetired || RedirectLockedNavigation(IsPublicEntry<TViewModel>())) return Task.CompletedTask;
        var revision = _revision;
        var vm = _serviceProvider.GetRequiredService<TViewModel>();
        if (IsRetired || revision != _revision) return RetireUnpublished(vm);
        configure?.Invoke(vm);
        if (IsRetired || revision != _revision) return RetireUnpublished(vm);
        NavigateTo(vm);
        return Task.CompletedTask;
    }

    // DI/configuration is invoked eagerly while its completion reservation is unbound.
    private void RunNavigationPrelude(Func<Task> producer)
        => AppWorkPrelude.Run(_work, producer, () => IsRetired);

    private Task RetireUnpublished(ViewModelBase view)
        => _navigationStack.Contains(view) ? Task.CompletedTask : view.OnNavigatedFromAsync();

    public void NavigateTo(ViewModelBase viewModel)
    {
        var presentation = BeginOwnedNavigation();
        try
        {
            if (IsRetired) return;
            if (RedirectLockedNavigation(viewModel is LockViewModel or OnboardingViewModel))
                return;
            CancelAuthenticationSuspension();
            presentation = BeginOwnedNavigation();
            if (IsRetired) return;
            var revision = _revision;
            // Notify the current top VM that it is being navigated away from
            if (_navigationStack.TryPeek(out var previous))
            {
                _ = SafeLifecycleAsync(previous.OnNavigatedFromAsync);
            }

            if (IsRetired || revision != _revision) return;
            _navigationStack.Push(viewModel);
            ++_revision;
            PublishCurrentView(viewModel, "NavigateTo");

            if (!IsRetired && ReferenceEquals(CurrentView, viewModel))
                _ = SafeLifecycleAsync(viewModel.OnNavigatedToAsync);

        }
        finally { CompleteOwnedNavigation(presentation); }
    }

    public bool TryGoBack() => TryGoBackCore(null);

    private bool TryGoBackCore(DashboardBackSnapshot? originalTarget)
    {
        var presentation = BeginOwnedNavigation();
        try
        {
            if (IsRetired) return false;
            if (TryHandleLockedBack(out var handled))
                return handled;
            CancelAuthenticationSuspension();
            presentation = BeginOwnedNavigation();
            if (IsRetired || _navigationStack.Count <= 1)
                return false;

            // Own Begin closes UI epochs; it must not retarget an already entered original operation.
            if (originalTarget is { } original && !original.IsEnteredTarget) return false;

            var departing = _navigationStack.Pop();
            var revision = ++_revision;
            _ = SafeLifecycleAsync(departing.OnNavigatedFromAsync);
            if (IsRetired || revision != _revision || _navigationStack.Count == 0) return false;

            var destination = _navigationStack.Peek();
            PublishCurrentView(destination, "TryGoBack");

            if (!IsRetired && ReferenceEquals(CurrentView, destination))
                _ = SafeLifecycleAsync(destination.OnNavigatedToAsync);
            return !IsRetired;

        }
        finally { CompleteOwnedNavigation(presentation); }
    }

    public bool TryHandleBackRequest()
    {
        if (IsRetired) return false;
        if (TryHandleLockedBack(out var handled))
            return handled;
        CancelAuthenticationSuspension();
        if (IsRetired) return false;
        if (CurrentView is IBackNavigationHandler { CanHandleBackRequest: true } handler
            && handler.HandleBackRequested())
        {
            PublishBackRequestAvailability();
            return true;
        }

        return TryGoBack();
    }

    /// <summary>Presentation entry for the original root callback; raw domain APIs stay separate.</summary>
    /// <returns>For an initial Dashboard, actual owned admission. For other initial pages,
    /// true means the raw invocation completed; its received result remains independent.</returns>
    public bool TryHandleRootBackRequest(Func<bool> isCurrentOrigin, out bool originalResult, out bool dashboardOrigin)
    {
        var domain = CaptureBackRequest(); // No handler/security/input query has run yet.
        dashboardOrigin = domain.Page is DashboardViewModel; // Also survives an original callback failure.
        originalResult = false;
        if (!dashboardOrigin)
        {
            originalResult = TryHandleBackRequest(); // Preserve the genuine initial non-Dashboard route once.
            return true;
        }

        var source = (DashboardViewModel)domain.Page!;
        DashboardBackSnapshot original = default;
        try
        {
            MainViewModel? model = null;
            var ambiguous = false;
            foreach (var registered in _ownedRoots)
            {
                if (!ReferenceEquals(registered.CurrentPage, source)) continue;
                if (model is not null) { ambiguous = true; break; }
                model = registered;
            }
            if (!ambiguous && model is not null)
                model.OwnedNavigation.TryCaptureDashboardRootBack(model, source, this, domain,
                    isCurrentOrigin, out original);

            // Default capture still reaches lock/authentication cancellation, then refuses ordinary effects.
            return TryHandleOwnedBackRequest(original, out originalResult);
        }
        catch (Exception failure)
        {
            if (original.Root is not null) original.RetainFailure(failure);
            else
            {
                // Preserve A on the original source before cleanup can report a later failure.
                source.OwnedNavigation.RetainFailure(failure);
                source.OwnedNavigation.Invalidate();
            }
            throw;
        }
    }

    // A value-only capture, before event activity/security/query callbacks. No handler getter runs here.
    internal BackRequestSnapshot CaptureBackRequest()
    {
        using var entries = _navigationStack.GetEnumerator();
        var page = entries.MoveNext() ? entries.Current : null;
        var destination = entries.MoveNext() ? entries.Current : null;
        return new(this, page, destination, _navigationStack.Count, _revision, _backInputRevision,
            _authenticationSuspension, _ownedNavigationEpoch);
    }

    internal bool IsRegisteredOwnedRoot(MainViewModel root)
    {
        foreach (var original in _ownedRoots)
            if (ReferenceEquals(original, root)) return true;
        return false;
    }

    internal bool TryHandleOwnedBackRequest(in DashboardBackSnapshot original, out bool originalResult)
    {
        originalResult = false;
        // The original security prefix is never conditional on ordinary visual admission.
        if (IsRetired) return false;
        if (TryHandleLockedBack(out originalResult)) return true;
        CancelAuthenticationSuspension();
        if (IsRetired || !original.IsCurrent || !ReferenceEquals(original.Domain.Owner, this)) return false;
        return new DashboardBackRequest(original).TryInvoke(out originalResult);
    }

    internal bool InvokeOriginalBackHandler(in BackRequestSnapshot original)
    {
        var handled = original.Handler!.HandleBackRequested();
        if (handled) PublishBackRequestAvailability(); // Preserve the original post-effect notification policy.
        return handled;
    }

    internal bool InvokeOriginalBackStack(in DashboardBackSnapshot original)
        => TryGoBackCore(original);

    internal readonly struct BackRequestSnapshot(
        NavigationService owner, ViewModelBase? page, ViewModelBase? destination, int count,
        long revision, long inputRevision, object? authentication, object? navigationEpoch)
    {
        internal NavigationService Owner { get; } = owner;
        internal ViewModelBase? Page { get; } = page;
        internal IBackNavigationHandler? Handler { get; } = page as IBackNavigationHandler;

        internal bool IsCurrent => Owner is not null && !Owner.IsRetired
            && IsOriginalTarget && Owner.IsOwnedNavigationCurrent(navigationEpoch);

        // This is an original domain target check, not a fresh UI/host-currentness query.
        internal bool IsOriginalTarget
        {
            get
            {
                if (Owner is null || Owner._retired || Owner._revision != revision
                    || Owner._backInputRevision != inputRevision || Owner._navigationStack.Count != count
                    || !ReferenceEquals(Owner._authenticationSuspension, authentication)) return false;
                using var entries = Owner._navigationStack.GetEnumerator();
                var actualPage = entries.MoveNext() ? entries.Current : null;
                var actualDestination = entries.MoveNext() ? entries.Current : null;
                return ReferenceEquals(actualPage, Page) && ReferenceEquals(actualDestination, destination);
            }
        }
    }

    public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        => RunNavigationPrelude(NavigateAndClearCore<TViewModel>);

    private Task NavigateAndClearCore<TViewModel>() where TViewModel : ViewModelBase
    {
        var presentation = BeginOwnedNavigation();
        try
        {
            if (IsRetired || RedirectLockedNavigation(IsPublicEntry<TViewModel>())) return Task.CompletedTask;
            CancelAuthenticationSuspension();
            presentation = BeginOwnedNavigation();
            var revision = _revision;
            // Covered entries already received departure when a newer entry was pushed.
            if (_navigationStack.TryPeek(out var active)) _ = SafeLifecycleAsync(active.OnNavigatedFromAsync);
            if (IsRetired || revision != _revision) return Task.CompletedTask;
            _navigationStack.Clear();
            revision = ++_revision;
            var vm = _serviceProvider.GetRequiredService<TViewModel>();
            if (IsRetired || revision != _revision) return RetireUnpublished(vm);
            _navigationStack.Push(vm);
            ++_revision;
            PublishCurrentView(vm, "NavigateAndClear");
            if (!IsRetired && ReferenceEquals(CurrentView, vm)) _ = SafeLifecycleAsync(vm.OnNavigatedToAsync);
            return Task.CompletedTask;

        }
        finally { CompleteOwnedNavigation(presentation); }
    }

    public IAuthenticationNavigationSuspension SuspendForAuthentication()
    {
        var presentation = BeginOwnedNavigation();
        try
        {
            if (IsRetired) throw new InvalidOperationException("Application navigation is retired.");
            if (_authenticationSuspension is not null || CurrentView is null or LockViewModel or OnboardingViewModel)
                throw new InvalidOperationException("There is no document workflow available to suspend.");
            if (_lockState?.IsLockRequired != true || _lockState.IsUnlocked)
                throw new InvalidOperationException("Document authentication requires an active lock barrier.");

            var owner = CurrentView;
            var revision = _revision;
            var authentication = _serviceProvider.GetRequiredService<LockViewModel>();
            if (IsRetired || revision != _revision || !ReferenceEquals(CurrentView, owner))
                throw new InvalidOperationException("The document owner changed during authentication resolution.");
            var suspension = new AuthenticationSuspension(this, owner, authentication);
            _authenticationSuspension = suspension;
            _navigationStack.Push(authentication);
            ++_revision;
            PublishCurrentView(authentication, "SuspendForAuthentication");
            _ = SafeLifecycleAsync(authentication.OnNavigatedToAsync);
            return suspension;

        }
        finally { CompleteOwnedNavigation(presentation); }
    }

    private bool ResumeAuthenticationSuspension(AuthenticationSuspension suspension)
    {
        var presentation = BeginOwnedNavigation();
        try
        {
            if (IsRetired || !ReferenceEquals(_authenticationSuspension, suspension)
                || !ReferenceEquals(CurrentView, suspension.AuthenticationView)
                || _lockState?.IsUnlocked != true)
                return false;

            presentation = BeginOwnedNavigation();
            _authenticationSuspension = null;
            _navigationStack.Pop();
            var revision = ++_revision;
            _ = SafeLifecycleAsync(suspension.AuthenticationView.OnNavigatedFromAsync);
            if (IsRetired || revision != _revision) return false;
            PublishCurrentView(suspension.Owner, "ResumeAfterAuthentication");
            return true;

        }
        finally { CompleteOwnedNavigation(presentation); }
    }

    private void CancelAuthenticationSuspension()
    {
        if (IsRetired) return;
        var suspension = _authenticationSuspension;
        if (suspension is null) return;
        var presentation = BeginOwnedNavigation();
        try
        {
            _authenticationSuspension = null;
            var revision = _revision;
            _ = SafeLifecycleAsync(suspension.Owner.OnNavigatedFromAsync);
            if (IsRetired || revision != _revision) return;
            // The hidden stack must never become a Back route after canceled authentication.
            _navigationStack.Clear();
            _navigationStack.Push(suspension.AuthenticationView);
            ++_revision;
            PublishBackRequestAvailability();
        }
        finally { CompleteOwnedNavigation(presentation); }
    }

    private sealed class AuthenticationSuspension(
        NavigationService navigation, ViewModelBase owner, LockViewModel authentication)
        : IAuthenticationNavigationSuspension
    {
        public ViewModelBase Owner { get; } = owner;
        public ViewModelBase AuthenticationView { get; } = authentication;
        public bool TryResume() => navigation.ResumeAuthenticationSuspension(this);
        public void Dispose()
        {
            if (ReferenceEquals(navigation._authenticationSuspension, this))
                navigation.CancelAuthenticationSuspension();
        }
    }

    private static bool IsPublicEntry<TViewModel>() where TViewModel : ViewModelBase
        => typeof(TViewModel) == typeof(LockViewModel)
            || typeof(TViewModel) == typeof(OnboardingViewModel);

    private bool RedirectLockedNavigation(bool isPublicEntry)
    {
        if (isPublicEntry || _lockState?.IsUnlocked != false)
            return false;

        // Retain native authentication or a fresh startup policy read across late navigation.
        if (CurrentView is not LockViewModel and not OnboardingViewModel)
            NavigateAndClear<LockViewModel>();
        return true;
    }

    private bool TryHandleLockedBack(out bool handled)
    {
        handled = false;
        if (_lockState?.IsUnlocked != false)
            return false;

        if (CurrentView is not LockViewModel and not OnboardingViewModel)
        {
            NavigateAndClear<LockViewModel>();
            handled = true;
        }
        return true;
    }

    public event Action<ViewModelBase>? CurrentViewChanged;
    public event Action<bool>? BackRequestAvailabilityChanged;

    private void PublishCurrentView(ViewModelBase viewModel, string operation)
    {
        if (IsRetired) return;
        SetActiveBackHandler(viewModel as IBackNavigationHandler);
        if (IsRetired || !ReferenceEquals(CurrentView, viewModel)) return;

        try
        {
            foreach (var observer in CurrentViewChanged?.GetInvocationList().Cast<Action<ViewModelBase>>() ?? [])
            {
                if (IsRetired || !ReferenceEquals(CurrentView, viewModel)) break;
                observer(viewModel);
            }
        }
        catch (Exception ex) { _logger.LogError(ex, "CurrentViewChanged subscriber threw during {Operation}", operation); }

        PublishBackRequestAvailability();
    }

    private void SetActiveBackHandler(IBackNavigationHandler? handler)
    {
        ++_backInputRevision; // Before old remove/new add can synchronously reenter.
        var previous = _activeBackHandler;
        _activeBackHandler = null;
        if (previous is not null)
            previous.BackNavigationStateChanged -= OnBackNavigationStateChanged;
        if (IsRetired) return;
        _activeBackHandler = handler;
        if (handler is not null)
        {
            handler.BackNavigationStateChanged += OnBackNavigationStateChanged;
            // A custom event accessor can retire during attachment.
            if (IsRetired || !ReferenceEquals(_activeBackHandler, handler))
                handler.BackNavigationStateChanged -= OnBackNavigationStateChanged;
        }
    }

    private void OnBackNavigationStateChanged()
    {
        ++_backInputRevision; // An availability A-to-B-to-A cannot revive an old event decision.
        PublishBackRequestAvailability();
    }

    private void PublishBackRequestAvailability()
    {
        if (IsRetired) return;
        try { BackRequestAvailabilityChanged?.Invoke(CanHandleBackRequest); }
        catch (Exception ex) { _logger.LogError(ex, "BackRequestAvailabilityChanged subscriber threw"); }
    }

    public Task RetireAsync()
    {
        if (_retirement is not null) return _retirement;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _retirement = completion.Task;
        _retired = true;
        _ownedNavigationComplete = false;
        _ownedNavigationEpoch = null;
        var failures = new List<Exception>();
        try { BeginOwnedNavigation(); }
        catch (Exception failure) { failures.Add(failure); }
        ++_revision;
        var active = CurrentView;
        var suspendedOwner = _authenticationSuspension?.Owner;
        _authenticationSuspension = null;
        _navigationStack.Clear();
        try { SetActiveBackHandler(null); }
        catch (Exception failure) { failures.Add(failure); }
        CurrentViewChanged = null;
        BackRequestAvailabilityChanged = null;
        _ = RetireCoreAsync(active, suspendedOwner, failures, completion);
        return completion.Task;
    }

    private static async Task RetireCoreAsync(ViewModelBase? active, ViewModelBase? suspendedOwner,
        List<Exception> failures, TaskCompletionSource completion)
    {
        foreach (var view in new[] { active, suspendedOwner }.Where(view => view is not null).Distinct())
        {
            try { await view!.OnNavigatedFromAsync(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(new AggregateException("Navigation retirement failed.", failures));
    }

    /// <summary>
    /// Wraps lifecycle callbacks so exceptions are logged instead of becoming
    /// unobserved task exceptions (which can crash the app on some .NET configs).
    /// </summary>
    private Task SafeLifecycleAsync(Func<Task> lifecycle)
        => IsRetired ? Task.CompletedTask
            : _work is null ? RunLifecycleAsync(lifecycle) : _work.RunAsync(_ => RunLifecycleAsync(lifecycle));

    private async Task RunLifecycleAsync(Func<Task> lifecycle)
    {
        try
        {
            await lifecycle();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Navigation lifecycle error");
        }
    }
}
