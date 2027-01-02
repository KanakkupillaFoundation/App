using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Features.Onboarding;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
#if INNVT_FRAMEWORK_OPENSOURCE
using Avalonia.Layout;
using Avalonia.Media;
#else
using Innvt.Framework.Avalonia.Controls;
#endif

namespace Kanakkupilla.UI.Views;

public partial class MainView : UserControl, IOwnedNavigationView
{
    private readonly IServiceProvider? _services;
    private IAppLifecycleCoordinator? _lifecycleCoordinator;
    private INavigationService? _navigationService;
    private INativeAccessRationaleState? _nativeAccessRationale;
    private INotifyPropertyChanged? _nativeAccessNotifier;
    private IHostTopLevelLease? _hostLease;
    private (Exception Error, IHostTopLevelLease? Lease, INotifyPropertyChanged? Notifier)? _hostReleaseFailure;
    private bool _releasingHost;
    private bool _retirementInProgress;
    private bool _retired;
    private Exception? _retirementFailure;
    private MainViewModel? _ownedModel;
    private PresentationCommandScope? _ownedScope;
    private object? _ownedChange;
    private object? _ownedEpoch;
    private Exception? _presentationFailure;
    private bool _settingOwnedContext;
    private bool _acceptOwnedPublication;
    private int _backPreflightDepth;
    private bool _refreshAfterBackPreflight;
    private MainViewModel? _overlaySubscribedModel;
#if !INNVT_FRAMEWORK_OPENSOURCE
    private InnvtWhatsNewDialog? _whatsNewDialog;
    private InnvtExpandableAgreementCard? _termsAgreementCard;
#endif

    internal PresentationCommandScope OwnedNavigationScope
        => _ownedScope ??= PresentationCommandScope.ForHost(this);

    internal void EnterBackPreflight() => _backPreflightDepth++;

    internal void ExitBackPreflight(bool failed)
    {
        if (_backPreflightDepth <= 0) return;
        _backPreflightDepth--;
        if (_backPreflightDepth == 0 && _refreshAfterBackPreflight)
        {
            _refreshAfterBackPreflight = false;
            if (!failed && !_retired && _acceptOwnedPublication && _presentationFailure is null
                && _ownedModel is { } model && ReferenceEquals(DataContext, model))
                model.OwnedNavigation.Refresh();
        }
    }

    internal bool OwnsDashboardSource(DashboardViewModel source)
        => _acceptOwnedPublication && !_retired && _ownedEpoch is { } epoch
            && _ownedModel is { } model && ReferenceEquals(DataContext, model)
            && ReferenceEquals(model.CurrentPage, source) && model.IsOwnedNavigationCurrent(epoch);

    internal bool TryCaptureDirectAgendaParent(PlanViewModel plan, UnifiedAgendaViewModel agenda,
        out PresentationCommandScope? parent, out object? change)
    {
        Dispatcher.UIThread.VerifyAccess();
        parent = null; change = null;
        if (!_acceptOwnedPublication || _retired || _presentationFailure is not null
            || _ownedEpoch is not { } epoch || _ownedModel is not { } model
            || !ReferenceEquals(DataContext, model) || !ReferenceEquals(model.CurrentPage, plan)
            || !ReferenceEquals(plan.Agenda, agenda) || !model.IsOwnedNavigationCurrent(epoch)
            || _ownedScope is not { IsCleanupHeld: false } scope || _ownedChange is null) return false;
        parent = scope;
        change = _ownedChange;
        return true;
    }

    public void SetOwnedDataContext(MainViewModel model)
    {
        Dispatcher.UIThread.VerifyAccess();
        ArgumentNullException.ThrowIfNull(model);
        if (_retired) throw new InvalidOperationException("The original root is retired.");
        _acceptOwnedPublication = false;
        _ownedEpoch = null;
        if (_ownedModel is { } previous && !ReferenceEquals(previous, model))
            previous.OwnedNavigation.Remove(this);
        if (((IOwnedNavigationView)this).HasOwnedNavigationDebt)
            throw new InvalidOperationException("The original root presentation cleanup is unresolved.", _presentationFailure);
        _ownedModel = model;
        _acceptOwnedPublication = true;
        model.OwnedNavigation.Add(this);
        var epoch = model.OwnedNavigation.Begin();
        _settingOwnedContext = true;
        try { model.OwnedNavigation.Publish(epoch, () => DataContext = model); }
        finally { _settingOwnedContext = false; }
        model.OwnedNavigation.Complete(epoch);
        AttachOverlayModel(model);
    }

    void IOwnedNavigationView.BeginOwnedNavigation(object source, object epoch)
    {
        _ownedEpoch = null;
        if (_backPreflightDepth > 0)
        {
            ((IOwnedNavigationView)this).CloseOwnedNavigation();
            _refreshAfterBackPreflight = true;
            return;
        }
        if (!_acceptOwnedPublication || _retired || !ReferenceEquals(source, _ownedModel)) return;
        _ownedChange = OwnedNavigationScope.BeginChange(source);
        _ownedEpoch = epoch;
    }

    void IOwnedNavigationView.PublishOwnedNavigation(object epoch, Action publishSource)
    {
        var entered = false;
        try
        {
            if (ReferenceEquals(_ownedEpoch, epoch) && _ownedChange is { } change)
                OwnedNavigationScope.Publish(change, () => { entered = true; publishSource(); });
        }
        catch (Exception failure)
        {
            ((IOwnedNavigationView)this).RetainOwnedNavigationFailure(failure);
            if (entered) throw;
        }
        if (!entered) publishSource(); // Presentation refusal does not veto original security/business source writes.
    }

    void IOwnedNavigationView.CompleteOwnedNavigation(object epoch)
    {
        if (!_acceptOwnedPublication || _retired || !ReferenceEquals(_ownedEpoch, epoch)
            || _ownedModel is not { } model || !ReferenceEquals(DataContext, model)
            || !model.IsOwnedNavigationCurrent(epoch) || _ownedChange is not { } change) return;
        try { OwnedNavigationScope.TryCompleteChange(change); }
        catch (Exception failure) { ((IOwnedNavigationView)this).RetainOwnedNavigationFailure(failure); }
    }

    void IOwnedNavigationView.CloseOwnedNavigation()
    {
        _ownedEpoch = null;
        if (_ownedScope is not { } scope) return;
        var cleanup = new PresentationCleanup();
        cleanup.Attempt(() => scope.Close(cleanup));
        try { cleanup.ThrowIfFailed(); }
        catch (Exception failure) { ((IOwnedNavigationView)this).RetainOwnedNavigationFailure(failure); }
    }

    void IOwnedNavigationView.RetainOwnedNavigationFailure(Exception failure)
    {
        _presentationFailure ??= failure;
        _ownedModel?.OwnedNavigation.RetainFailure(failure);
    }
    bool IOwnedNavigationView.HasOwnedNavigationDebt => _presentationFailure is not null || _ownedScope?.IsCleanupHeld == true;

    internal bool IsRetirementInProgress => _retirementInProgress || _releasingHost;

    public MainView() : this(null) { }

    public MainView(IServiceProvider? services)
    {
        _services = services;
        InitializeComponent();
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(WhatsNewOverlayBackdrop);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(TermsModalBackdrop);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(NativeAccessRationaleBackdrop);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel bound)
                AttachOverlayModel(bound);
            else
                DetachOverlayModel();

            if (_settingOwnedContext || ReferenceEquals(DataContext, _ownedModel)) return;
            _acceptOwnedPublication = false;
            _ownedEpoch = null;
            _ownedModel?.OwnedNavigation.Remove(this);
        };
        LayoutUpdated += (_, _) =>
        {
            if (_ownedEpoch is { } epoch) ((IOwnedNavigationView)this).CompleteOwnedNavigation(epoch);
        };
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_retired) return;
        if (_ownedModel is { } model && ReferenceEquals(DataContext, model)
            && !((IOwnedNavigationView)this).HasOwnedNavigationDebt)
        {
            _acceptOwnedPublication = true;
            model.OwnedNavigation.Add(this);
            model.OwnedNavigation.Refresh();
        }
        ThrowIfHostReleaseFailed();

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null || _hostLease is not null) return;

        var services = _services ?? App.Services;
        var lifecycle = services.GetRequiredService<IAppLifecycleCoordinator>();
        if (_retired) return;
        var navigation = services.GetRequiredService<INavigationService>();
        if (_retired) return;
        var rationale = services.GetRequiredService<INativeAccessRationaleState>();
        if (_retired) return;
        _lifecycleCoordinator = lifecycle;
        _navigationService = navigation;
        _nativeAccessRationale = rationale;
        _nativeAccessNotifier = rationale as INotifyPropertyChanged;
        if (_nativeAccessNotifier is { } notifier)
        {
            notifier.PropertyChanged += OnNativeAccessPropertyChanged;
            if (_retired) { notifier.PropertyChanged -= OnNativeAccessPropertyChanged; return; }
        }
        ThemeService.ConfigureEdgeToEdge(topLevel);
        if (_retired) return;
        services.GetRequiredService<IHostTopLevelAccessor>().Attach(this, RetainHostLease);
        if (_retired) return; // A reentrant observer already retired the owned lease.
        QueueRationaleFocus();
    }

    private void RetainHostLease(IHostTopLevelLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (_retired || _retirementInProgress || _releasingHost || _hostReleaseFailure is not null
            || (_hostLease is not null && !ReferenceEquals(_hostLease, lease)))
            throw new InvalidOperationException("The root cannot receive a new host attachment.");
        _hostLease = lease; // Fixed no-I/O transfer before any host-change observer.
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        _acceptOwnedPublication = false;
        _ownedEpoch = null;
        _ownedModel?.OwnedNavigation.Remove(this);
        DetachOverlayModel();
        ReleaseHost();
        base.OnUnloaded(e);
    }

    public void Retire()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_retirementInProgress || _releasingHost)
            throw new InvalidOperationException("The original root retirement is still in progress.");
        if (_retired)
        {
            if (_retirementFailure is { } retained)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(retained).Throw();
            ThrowIfHostReleaseFailed();
            if (_presentationFailure is { } presentation)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(presentation).Throw();
            return;
        }
        _retirementInProgress = true;
        try
        {
            _retired = true;
            _acceptOwnedPublication = false;
            _ownedEpoch = null;
            var originalPresentationFailure = _presentationFailure;
            var cleanup = new PresentationCleanup(originalPresentationFailure);
            cleanup.Attempt(DetachOverlayModel);
            cleanup.Attempt(() => _ownedModel?.OwnedNavigation.Remove(this));
            if (originalPresentationFailure is null && _presentationFailure is { } newlyRetained)
                cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(newlyRetained).Throw());
            cleanup.Attempt(() => RemoveHandler(PointerPressedEvent, OnPointerPressed));
            cleanup.Attempt(() => RemoveHandler(KeyDownEvent, OnKeyDown));
            cleanup.Attempt(() => RemoveHandler(PointerWheelChangedEvent, OnPointerWheelChanged));
            cleanup.Attempt(ReleaseHost);
            cleanup.ThrowIfFailed();
        }
        catch (Exception failure) { _retirementFailure ??= failure; throw; }
        finally { _retirementInProgress = false; }
    }

    private void ReleaseHost()
    {
        if (_releasingHost)
            throw new InvalidOperationException("The original root host release is still in progress.");
        ThrowIfHostReleaseFailed();
        _releasingHost = true;
        try
        {
            var lease = _hostLease;
            var notifier = _nativeAccessNotifier;
            _hostLease = null;
            _nativeAccessNotifier = null;
            _nativeAccessRationale = null;
            _lifecycleCoordinator = null;
            _navigationService = null;
            // Disable active callbacks first, but retain each failed original resource.
            // A later Retire must join this failure rather than mistake cleared fields
            // or the idempotent retired flag for a successful release.
            var failures = new List<Exception>();
            INotifyPropertyChanged? failedNotifier = null;
            IHostTopLevelLease? failedLease = null;
            try { if (notifier is not null) notifier.PropertyChanged -= OnNativeAccessPropertyChanged; }
            catch (Exception failure) { failedNotifier = notifier; failures.Add(failure); }
            try { lease?.Dispose(); }
            catch (Exception failure) { failedLease = lease; failures.Add(failure); }
            if (failures.Count == 0) return;
            var error = failures.Count == 1 ? failures[0]
                : new AggregateException("Root host release failed.", failures);
            _hostReleaseFailure = (error, failedLease, failedNotifier);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
        finally { _releasingHost = false; }
    }

    private void ThrowIfHostReleaseFailed()
    {
        if (_releasingHost)
            throw new InvalidOperationException("The original root host release is still in progress.");
        if (_hostReleaseFailure is { } failure)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure.Error).Throw();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        => e.Handled |= _lifecycleCoordinator?.OnUserActivity() ?? false;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var isBackRequest = e.Key == Key.Escape
            || (e.Key == Key.Left && e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        var initialModel = DataContext as MainViewModel;
        var initialDashboard = isBackRequest ? initialModel?.CurrentPage as DashboardViewModel : null;
        var originalNavigation = _navigationService as NavigationService;
        var original = initialDashboard is not null && initialModel is not null && originalNavigation is not null
            ? CaptureDashboardBack(initialModel, initialDashboard, originalNavigation) : default;
        try
        {
            if (_lifecycleCoordinator?.OnUserActivity() == true)
            {
                e.Handled = true;
                return;
            }
            if (isBackRequest && _nativeAccessRationale?.TryCancel() == true)
            {
                e.Handled = true;
                return;
            }
            if (!isBackRequest) return;
            if (initialDashboard is not null)
            {
                if (originalNavigation is not null
                    && originalNavigation.TryHandleOwnedBackRequest(original, out var handled) && handled)
                    e.Handled = true;
                return; // Missing/stale original Dashboard is refusal, never a fresh raw B fallback.
            }
            // Other initial page origins remain the original domain route, separately pending.
            if (_navigationService?.TryHandleBackRequest() == true) e.Handled = true;
        }
        catch (Exception failure)
        {
            if (initialDashboard is not null && initialModel is not null)
            {
                if (original.Root is not null) original.RetainFailure(failure);
                else RetainDashboardBackFailure(initialModel, failure);
            }
            throw;
        }
    }

    internal DashboardBackSnapshot CaptureDashboardBack(
        MainViewModel model, DashboardViewModel page, NavigationService navigation,
        NavigationService.BackRequestSnapshot? domain = null, bool commandInput = false)
    {
        if (!ReferenceEquals(model, _ownedModel) || !ReferenceEquals(DataContext, model)
            || !ReferenceEquals(_navigationService, navigation) || !ReferenceEquals(model.CurrentPage, page)
            || _ownedEpoch is null || _hostLease is null || !navigation.IsRegisteredOwnedRoot(model)) return default;
        var originalDomain = domain ?? navigation.CaptureBackRequest();
        if (!ReferenceEquals(originalDomain.Owner, navigation) || !ReferenceEquals(originalDomain.Page, page)
            || !page.OwnedNavigation.TryCaptureDashboardBack(this, model, originalDomain, out var capture)) return default;
        if (!commandInput) return capture;
        if (_nativeAccessRationale is not { } hostRationale) return default;
        return capture.WithCommandInput(new DashboardBackCommandInput(this, model, ShellBackButton,
            model.GoBackCommand, model.NativeAccessRationale, hostRationale));
    }

    internal DashboardBackSnapshot CaptureDashboardRootBack(MainViewModel model, DashboardViewModel page,
        NavigationService navigation, NavigationService.BackRequestSnapshot domain, Func<bool> isCurrentOrigin)
    {
        var original = CaptureDashboardBack(model, page, navigation, domain, commandInput: false);
        if (original.Root is null || _nativeAccessRationale is not { } rationale) return default;
        return original.WithRootInput(new DashboardBackRootInput(this, rationale, isCurrentOrigin));
    }

    internal bool OwnsDashboardRootBackInput(INativeAccessRationaleState originalRationale)
        => _acceptOwnedPublication && !_retired && !_retirementInProgress && !_releasingHost
            && _presentationFailure is null && _hostReleaseFailure is null
            && ReferenceEquals(_nativeAccessRationale, originalRationale);

    internal bool OwnsDashboardBackCommandInput(MainViewModel model, Button button,
        CommunityToolkit.Mvvm.Input.IRelayCommand command, INativeAccessRationaleState boundRationale,
        INativeAccessRationaleState hostRationale)
        => _acceptOwnedPublication && !_retired && !_retirementInProgress && !_releasingHost
            && _presentationFailure is null && _hostReleaseFailure is null
            && ReferenceEquals(_ownedModel, model) && ReferenceEquals(DataContext, model)
            && ReferenceEquals(button, ShellBackButton) && ReferenceEquals(button.Command, command)
            && ReferenceEquals(button.CommandParameter, this) && ReferenceEquals(model.GoBackCommand, command)
            && ReferenceEquals(model.NativeAccessRationale, boundRationale)
            && ReferenceEquals(_nativeAccessRationale, hostRationale);

    internal object? DashboardBackEpoch => _ownedEpoch;
    internal IHostTopLevelLease? DashboardBackLease => _hostLease;

    internal bool IsOriginalDashboardBack(in DashboardBackSnapshot original, bool entered)
        => _acceptOwnedPublication && !_retired && !_retirementInProgress && !_releasingHost
            && _hostReleaseFailure is null && _presentationFailure is null
            && ReferenceEquals(_ownedModel, original.Model) && ReferenceEquals(_hostLease, original.Lease)
            && ReferenceEquals(original.Model.CurrentPage, original.Source)
            && original.Domain.Owner.IsRegisteredOwnedRoot(original.Model)
            && (entered || (ReferenceEquals(_ownedEpoch, original.RootEpoch)
                && ReferenceEquals(DataContext, original.Model)
                && original.Model.IsOwnedNavigationCurrent(original.RootEpoch)));

    internal void RetainDashboardBackFailure(MainViewModel originalModel, Exception failure)
    {
        _ownedEpoch = null;
        _presentationFailure ??= failure;
        originalModel.OwnedNavigation.RetainFailure(failure);
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        => e.Handled |= _lifecycleCoordinator?.OnUserActivity() ?? false;

    private void OnNativeAccessPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INativeAccessRationaleState.IsVisible))
            QueueRationaleFocus();
    }

    private void QueueRationaleFocus()
    {
        if (_nativeAccessRationale?.IsVisible != true || _hostLease is not { } lease)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(_hostLease, lease) && lease.IsCurrent
                && _nativeAccessRationale?.IsVisible == true)
                NativeAccessContinueButton.Focus();
        });
    }

    private void AttachOverlayModel(MainViewModel model)
    {
        if (ReferenceEquals(_overlaySubscribedModel, model))
        {
            SyncOverlayHosts(model);
            return;
        }

        DetachOverlayModel();
        _overlaySubscribedModel = model;
        model.PropertyChanged += OnOverlayModelPropertyChanged;
        EnsureOverlayHosts();
        SyncOverlayHosts(model);
    }

    private void DetachOverlayModel()
    {
        if (_overlaySubscribedModel is not null)
        {
            _overlaySubscribedModel.PropertyChanged -= OnOverlayModelPropertyChanged;
            _overlaySubscribedModel = null;
        }

#if !INNVT_FRAMEWORK_OPENSOURCE
        if (_whatsNewDialog is not null)
        {
            _whatsNewDialog.ContinueRequested -= OnWhatsNewContinueRequested;
            _whatsNewDialog = null;
        }

        if (_termsAgreementCard is not null)
        {
            _termsAgreementCard.ReadFullTermsRequested -= OnTermsOpenPrivacyUrlRequested;
            _termsAgreementCard = null;
        }
#endif
        WhatsNewModalHost.Content = null;
        TermsModalHost.Content = null;
    }

    private void OnOverlayModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_overlaySubscribedModel is not { } model)
            return;

        if (e.PropertyName is nameof(MainViewModel.IsWhatsNewVisible)
            or nameof(MainViewModel.IsTermsModalVisible)
            or nameof(MainViewModel.WhatsNewVersion))
        {
            SyncOverlayHosts(model);
        }
    }

    private void EnsureOverlayHosts()
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        if (WhatsNewModalHost.Content is null)
            WhatsNewModalHost.Content = BuildOssWhatsNewCard();
        if (TermsModalHost.Content is null)
            TermsModalHost.Content = BuildOssTermsContent();
#else
        if (_whatsNewDialog is null)
        {
            var dialog = new InnvtWhatsNewDialog
            {
                AppDisplayName = "Kanakkupilla",
                LogoContent = OnboardingLogoHelper.CreateLogoBadge(52),
                Release = KanakkupillaOnboardingContent.ToFrameworkWhatsNewRelease(
                    _overlaySubscribedModel?.WhatsNewVersion ?? "0.2.2"),
                IsSolid = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsSolidEffective(this),
                IsReducedMotion = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsReducedMotionEffective(this),
            };
            dialog.ContinueRequested += OnWhatsNewContinueRequested;
            _whatsNewDialog = dialog;
            WhatsNewOverlayBackdrop.Background = global::Avalonia.Media.Brushes.Transparent;
            WhatsNewOverlayBackdrop.Padding = default;
            WhatsNewModalHost.MaxWidth = double.PositiveInfinity;
            WhatsNewModalHost.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch;
            WhatsNewModalHost.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Stretch;
            WhatsNewModalHost.Content = dialog;
        }

        if (_termsAgreementCard is null)
        {
            var card = new InnvtExpandableAgreementCard
            {
                SummaryText = KanakkupillaOnboardingContent.TermsSummary,
                FullAgreementText = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
                FullTermsBody = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
                FullTermsUrl = KanakkupillaOnboardingContent.LegalTermsUrl,
                TermsHighlights = KanakkupillaOnboardingContent.ToFrameworkTermsHighlights(),
                ReadFullTermsButtonText = "Open Privacy Policy Online",
                IsExpanded = true,
                IsReducedMotion = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsReducedMotionEffective(this),
            };
            card.ReadFullTermsRequested += OnTermsOpenPrivacyUrlRequested;
            _termsAgreementCard = card;
            TermsModalHost.Content = card;
        }
#endif
    }

    private void SyncOverlayHosts(MainViewModel model)
    {
        EnsureOverlayHosts();
#if !INNVT_FRAMEWORK_OPENSOURCE
        if (_whatsNewDialog is not null)
        {
            _whatsNewDialog.Release = KanakkupillaOnboardingContent.ToFrameworkWhatsNewRelease(model.WhatsNewVersion);
        }
#endif
    }

#if INNVT_FRAMEWORK_OPENSOURCE
    private Control BuildOssWhatsNewCard()
    {
        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(OnboardingLogoHelper.CreateLogoBadge(52));
        stack.Children.Add(new TextBlock
        {
            Text = $"What's New in Kanakkupilla v{_overlaySubscribedModel?.WhatsNewVersion ?? "0.2.2"}",
            FontSize = 20,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = KanakkupillaOnboardingContent.WhatsNewHeadline,
            TextWrapping = TextWrapping.Wrap,
        });

        foreach (var item in KanakkupillaOnboardingContent.WhatsNewHighlights)
        {
            stack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = item.Headline, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = item.UserBenefit, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                    },
                },
            });
        }

        var continueButton = new Button
        {
            Content = "Continue to Kanakkupilla",
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        continueButton.Click += OnWhatsNewContinueRequested;
        stack.Children.Add(continueButton);

        return new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24),
            Child = stack,
        };
    }

    private Control BuildOssTermsContent()
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new TextBlock
        {
            Text = KanakkupillaOnboardingContent.TermsSummary,
            FontWeight = global::Avalonia.Media.FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        foreach (var highlight in KanakkupillaOnboardingContent.TermsHighlightItems)
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"• {highlight.Title}: {highlight.Summary}",
                TextWrapping = TextWrapping.Wrap,
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });

        var openOnlineButton = new Button
        {
            Content = "Open Privacy Policy Online",
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left,
        };
        openOnlineButton.Click += OnTermsOpenPrivacyUrlRequested;
        stack.Children.Add(openOnlineButton);

        return new ScrollViewer
        {
            MaxHeight = 420,
            Content = stack,
        };
    }
#endif

    private async void OnTermsOpenPrivacyUrlRequested(object? sender, EventArgs e)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is not null && Uri.TryCreate(KanakkupillaOnboardingContent.LegalTermsUrl, UriKind.Absolute, out var uri))
                await topLevel.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception)
        {
            // Keep modal calm if host OS has no default browser handler in sandboxed/headless runs.
        }
    }

    private void OnWhatsNewContinueRequested(object? sender, EventArgs e)
        => _ownedModel?.DismissWhatsNewCommand.Execute(null);
}
