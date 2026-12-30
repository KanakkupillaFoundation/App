using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IAppOverlayCoordinator? _overlayCoordinator;
    private readonly INotifyPropertyChanged? _nativeAccessNotifier;
    private bool _retired;
    private Exception? _retirementFailure;

    public IPrivacyPresentationState PrivacyPresentation { get; }
    public INativeAccessRationaleState NativeAccessRationale { get; }
    internal IAppOverlayCoordinator? OverlayCoordinator => _overlayCoordinator;

    public bool IsWhatsNewVisible => _overlayCoordinator?.IsWhatsNewVisible == true;
    public bool IsTermsModalVisible => _overlayCoordinator?.IsTermsVisible == true;
    public string WhatsNewVersion => _overlayCoordinator?.CurrentAppVersion ?? "0.2.2";
    public string TermsSummaryText => Kanakkupilla.UI.Features.Onboarding.KanakkupillaOnboardingContent.TermsSummary;
    public string TermsFullText => Kanakkupilla.UI.Features.Onboarding.KanakkupillaOnboardingContent.FullTermsAndPrivacyText;
    public bool IsWorkspaceInteractive =>
        !NativeAccessRationale.IsVisible && !IsWhatsNewVisible && !IsTermsModalVisible;

    private ViewModelBase? _currentPage;
    private object? _navigationPublicationEpoch;
    internal OwnedNavigationPublication OwnedNavigation { get; }

    public ViewModelBase? CurrentPage
    {
        get => _currentPage;
        set
        {
            if (ReferenceEquals(_currentPage, value)) return;
            if (_retired)
            {
                if (value is null) SetProperty(ref _currentPage, value);
                return;
            }
            var epoch = OwnedNavigation.Begin();
            OwnedNavigation.Publish(epoch, () =>
            {
                OnPropertyChanging(nameof(CurrentPage));
                if (!OwnedNavigation.IsPending(epoch) || _retired) return;
                _currentPage = value;
                OnPropertyChanged(nameof(CurrentPage));
            });
            OwnedNavigation.Complete(epoch);
        }
    }

    internal bool IsOwnedNavigationCurrent(object epoch)
        => !_retired && OwnedNavigation.IsCurrent(epoch)
            && (_navigationService is not NavigationService actual
                || actual.IsOwnedNavigationCurrent(_navigationPublicationEpoch));

    internal void InvalidateOwnedNavigation()
    {
        try { OwnedNavigation.Invalidate(); }
        catch (Exception failure) { OwnedNavigation.RetainFailure(failure); }
    }

    internal void CompleteOwnedNavigation(NavigationService navigation, object epoch)
    {
        if (_retired || !ReferenceEquals(_navigationService, navigation)
            || !ReferenceEquals(_currentPage, navigation.CurrentView)) return;
        _navigationPublicationEpoch = epoch;
        OwnedNavigation.Refresh();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    private bool _canGoBack;

    public override string Title => "Kanakkupilla";

    public MainViewModel(
        INavigationService navigationService,
        IPrivacyPresentationState? privacyPresentation = null,
        INativeAccessRationaleState? nativeAccessRationale = null,
        IAppOverlayCoordinator? overlayCoordinator = null)
    {
        _navigationService = navigationService;
        _overlayCoordinator = overlayCoordinator;
        OwnedNavigation = new OwnedNavigationPublication(this);
        if (navigationService is NavigationService actual)
        {
            _navigationPublicationEpoch = actual.CaptureOwnedNavigationEpoch();
        }
        PrivacyPresentation = privacyPresentation ?? new PrivacyPresentationState();
        NativeAccessRationale = nativeAccessRationale ?? new NativeAccessRationaleState(
            new FallbackLocalizationService());
        if (NativeAccessRationale is INotifyPropertyChanged rationaleNotifier)
        {
            _nativeAccessNotifier = rationaleNotifier;
            rationaleNotifier.PropertyChanged += OnNativeRationaleChanged;
        }
        if (_overlayCoordinator is not null)
            _overlayCoordinator.StateChanged += OnOverlayStateChanged;
        _navigationService.CurrentViewChanged += OnCurrentViewChanged;
        _navigationService.BackRequestAvailabilityChanged += OnBackRequestAvailabilityChanged;
        if (navigationService is NavigationService registered) registered.RegisterOwnedRoot(this);
    }

    private void OnNativeRationaleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_retired && e.PropertyName == nameof(INativeAccessRationaleState.IsVisible))
            OnPropertyChanged(nameof(IsWorkspaceInteractive));
    }

    private void OnOverlayStateChanged(object? sender, EventArgs e)
    {
        if (_retired) return;
        OnPropertyChanged(nameof(IsWhatsNewVisible));
        OnPropertyChanged(nameof(IsTermsModalVisible));
        OnPropertyChanged(nameof(WhatsNewVersion));
        OnPropertyChanged(nameof(IsWorkspaceInteractive));
    }

    [RelayCommand]
    private void DismissWhatsNew()
    {
        if (_retired) return;
        _overlayCoordinator?.DismissWhatsNew();
    }

    [RelayCommand]
    private void DismissTermsModal()
    {
        if (_retired) return;
        _overlayCoordinator?.DismissTerms();
    }

    private void OnCurrentViewChanged(ViewModelBase newView)
    {
        if (_retired) return;
        CurrentPage = newView;
        if (!_retired && ReferenceEquals(_currentPage, newView))
            CanGoBack = _navigationService.CanGoBack;
        if (!_retired && newView is DashboardViewModel)
            _overlayCoordinator?.TryPresentQueuedWhatsNew();
    }

    private void OnBackRequestAvailabilityChanged(bool _)
    {
        if (!_retired) CanGoBack = _navigationService.CanGoBack;
    }

    private RelayCommand<object?>? _goBackCommand;

    // Keep the original public interface and one lazy command family while carrying a view origin.
    public IRelayCommand GoBackCommand
        => _goBackCommand ??= new RelayCommand<object?>(GoBack, _ => CanGoBack);

    private void GoBack(object? origin)
    {
        if (_retired) return;
        var initialPage = _currentPage;
        if (_navigationService is not NavigationService navigation || initialPage is not DashboardViewModel dashboard)
        {
            _navigationService.TryHandleBackRequest(); // Preserve the original non-Dashboard/domain route.
            return;
        }

        DashboardBackSnapshot original = default;
        try
        {
            var domain = navigation.CaptureBackRequest(); // SAME targets before any origin/query callback.
            if (origin is MainView root)
                original = root.CaptureDashboardBack(this, dashboard, navigation, domain, commandInput: true);
            else if (origin is null)
                OwnedNavigation.TryCaptureDashboardCommandBack(this, dashboard, navigation, domain, out original);

            // Even missing/wrong/ambiguous origin preserves the existing security prefix via default capture.
            // Ordinary refusal never falls back to a fresh raw replacement target.
            navigation.TryHandleOwnedBackRequest(original, out _);
        }
        catch (Exception failure)
        {
            if (original.Root is not null) original.RetainFailure(failure);
            else OwnedNavigation.RetainFailure(failure);
            throw;
        }
    }

    /// <summary>
    /// Defensive cleanup — MainViewModel is the root and never navigated away from,
    /// but correct lifecycle management prevents leaks if architecture evolves.
    /// </summary>
    public override Task OnNavigatedFromAsync()
    {
        try { Retire(); return Task.CompletedTask; }
        catch (Exception failure) { return Task.FromException(failure); }
    }

    /// <summary>Synchronous UI retirement, separately attempted before asynchronous DI disposal.</summary>
    public void Retire()
    {
        if (_retired)
        {
            if (_retirementFailure is { } retained)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(retained).Throw();
            return;
        }
        _retired = true;
        try { OwnedNavigation.Retire(); }
        catch (Exception failure) { OwnedNavigation.RetainFailure(failure); }
        if (_navigationService is NavigationService actual) actual.UnregisterOwnedRoot(this);
        var failures = new List<Exception>();
        try { OwnedNavigation.ThrowRetainedFailures(); }
        catch (Exception failure) { failures.Add(failure); }
        try { _navigationService.CurrentViewChanged -= OnCurrentViewChanged; }
        catch (Exception failure) { failures.Add(failure); }
        try { _navigationService.BackRequestAvailabilityChanged -= OnBackRequestAvailabilityChanged; }
        catch (Exception failure) { failures.Add(failure); }
        try { if (_overlayCoordinator is not null) _overlayCoordinator.StateChanged -= OnOverlayStateChanged; }
        catch (Exception failure) { failures.Add(failure); }
        try { if (_nativeAccessNotifier is not null) _nativeAccessNotifier.PropertyChanged -= OnNativeRationaleChanged; }
        catch (Exception failure) { failures.Add(failure); }
        try { CurrentPage = null; }
        catch (Exception failure) { failures.Add(failure); }
        try { CanGoBack = false; }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count != 0)
        {
            var failure = new AggregateException("Root view-model retirement failed.", failures);
            _retirementFailure = failure;
            throw failure;
        }
    }

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
