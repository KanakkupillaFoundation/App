using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class DashboardView : UserControl, IOwnedNavigationView
{
    private DashboardViewModel? _ownedSource;
    private MainView? _ownedRoot;
    private PresentationCommandScope? _scope;
    private object? _change;
    private object? _epoch;
    private Exception? _presentationFailure;
    private bool _acceptPublication;
    private bool _hasInitialSource;
    private bool _unknownContext;
    private int _activationPreflightDepth;
    private bool _closeAfterActivationPreflight;
    private bool _refreshAfterActivationPreflight;
    private bool _viewportSubscribed;
    private readonly object _layoutEpoch = new();
    private readonly object _navigationSlotToken = new();
    private PresentationCommandSlot? _navigationSlot;
    private object? _navigationSlotChange;
    private ICommand? _publishedNavCommand;
    private object? _publishedNavParameter;
    private string? _pendingActivationId;

    public DashboardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => ReceiveInitialContext();
        Loaded += (_, _) => AttachOwnedNavigation();
        Unloaded += (_, _) => DetachOwnedNavigation();
        LayoutUpdated += (_, _) =>
        {
            if (_epoch is { } epoch) ((IOwnedNavigationView)this).CompleteOwnedNavigation(epoch);
        };
        SpatialShell.NavItemSelected += OnSpatialNavItemSelected;
        SpatialShell.CollectionItemSelected += OnSpatialCollectionItemSelected;
        SpatialShell.SizeChanged += (_, e) =>
            ApplyViewportProfile(new ViewportGeometry(e.NewSize.Width, e.NewSize.Height,
                global::Avalonia.Application.Current?.TryGetResource("App.AppliedFontScale", out var s) == true && s is double d ? d : 1.0));
        SpatialShell.PropertyChanged += (_, e) =>
        {
            if (e.Property == InnvtSpatialShell.IsCompactLayoutProperty && DataContext is DashboardViewModel vm)
                vm.IsCompactViewport = SpatialShell.IsCompactLayout;
        };
    }

    private void OnSpatialNavItemSelected(object? sender, SpatialNavSelectedEventArgs args)
    {
        if (!_acceptPublication || _unknownContext || _ownedSource is not { } source || !ReferenceEquals(DataContext, source))
            return;
        source.OpenSpatialDestination(args.Item.Id);
    }

    private void OnSpatialCollectionItemSelected(object? sender, SpatialCollectionSelectedEventArgs args)
    {
        if (!_acceptPublication || _unknownContext || _ownedSource is not { } source || !ReferenceEquals(DataContext, source))
            return;
        source.OpenSpatialCollection(args.Item.Id);
    }

    private void ReceiveInitialContext()
    {
        if (_hasInitialSource)
        {
            if (!ReferenceEquals(DataContext, _ownedSource))
            {
                _unknownContext = true;
                _acceptPublication = false;
                _epoch = null;
                _ownedSource?.OwnedNavigation.Remove(this);
            }
            return;
        }
        if (DataContext is not DashboardViewModel source) return;
        _hasInitialSource = true;
        _ownedSource = source;
        if (this.IsAttachedToVisualTree())
            AttachOwnedNavigation();
        else
        {
            source.IsCompactViewport = SpatialShell.IsCompactLayout;
            source.OwnedNavigation.Add(this);
            source.OwnedNavigation.Refresh();
        }
    }

    private void AttachOwnedNavigation()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_unknownContext || _ownedSource is not { } source || !ReferenceEquals(DataContext, source)) return;
        _acceptPublication = true;
        source.IsCompactViewport = SpatialShell.IsCompactLayout;
        var root = this.GetVisualAncestors().OfType<MainView>().FirstOrDefault();
        if (!ReferenceEquals(root, _ownedRoot))
        {
            ((IOwnedNavigationView)this).CloseOwnedNavigation();
            if (((IOwnedNavigationView)this).HasOwnedNavigationDebt) return;
            _scope = null;
            _ownedRoot = root;
        }
        source.OwnedNavigation.Add(this);
        source.OwnedNavigation.Refresh();
        if (!_viewportSubscribed)
        {
            MultiDeviceContinuityState.Shared.ViewportChanged += OnSharedViewportChanged;
            _viewportSubscribed = true;
        }
        if (MultiDeviceContinuityState.Shared.CurrentViewport is { } activeViewport)
            ApplyViewportProfile(activeViewport);
    }

    private void DetachOwnedNavigation()
    {
        if (_viewportSubscribed && !this.IsAttachedToVisualTree())
        {
            MultiDeviceContinuityState.Shared.ViewportChanged -= OnSharedViewportChanged;
            _viewportSubscribed = false;
        }
        _acceptPublication = false;
        _epoch = null;
        _ownedSource?.OwnedNavigation.Remove(this);
    }

    void IOwnedNavigationView.BeginOwnedNavigation(object source, object epoch)
    {
        _epoch = null;
        _navigationSlot = null;
        _navigationSlotChange = null;
        if (_activationPreflightDepth > 0)
        {
            _refreshAfterActivationPreflight = true;
            return;
        }
        if (!_acceptPublication || !ReferenceEquals(source, _ownedSource)) return;
        _scope ??= PresentationCommandScope.ForHost(this, _ownedRoot?.OwnedNavigationScope);
        _change = _scope.BeginChange(source);
        _epoch = epoch;
    }

    void IOwnedNavigationView.PublishOwnedNavigation(object epoch, Action publishSource)
    {
        var entered = false;
        try
        {
            if (ReferenceEquals(_epoch, epoch) && _scope is { } scope && _change is { } change)
            {
                scope.Publish(change, () => { entered = true; publishSource(); });
                if (entered && _ownedSource is { } source && ReferenceEquals(_epoch, epoch)
                    && !((IOwnedNavigationView)this).HasOwnedNavigationDebt)
                {
                    var slotCommand = source.Navigation.CreatePublishedViewCommand(
                        this, () => OwnsSource(epoch), () => _pendingActivationId);
                    if (scope.TryCreateSlot(
                        change,
                        this,
                        PresentationCommandRole.Primary,
                        _ => slotCommand,
                        _ => _navigationSlotToken,
                        () => _publishedNavCommand,
                        cmd => _publishedNavCommand = cmd,
                        () => _publishedNavParameter,
                        param => _publishedNavParameter = param,
                        null,
                        out var createdSlot))
                    {
                        _navigationSlot = createdSlot;
                        _navigationSlotChange = change;
                    }
                }
            }
        }
        catch (Exception failure)
        {
            ((IOwnedNavigationView)this).RetainOwnedNavigationFailure(failure);
            if (entered) throw;
        }
        if (!entered) publishSource();
    }

    void IOwnedNavigationView.CompleteOwnedNavigation(object epoch)
    {
        try
        {
            var actualRoot = this.GetVisualAncestors().OfType<MainView>().FirstOrDefault();
            if (!ReferenceEquals(actualRoot, _ownedRoot) || !OwnsSource(epoch)
                || _scope is not { } scope || _change is not { } change
                || _ownedSource is not { } source) return;
            if (scope.TryCompleteChange(change)) scope.NotifyAvailability();
        }
        catch (Exception failure) { ((IOwnedNavigationView)this).RetainOwnedNavigationFailure(failure); }
    }

    private bool OwnsPendingOrCurrentSource(object epoch) => _acceptPublication && ReferenceEquals(_epoch, epoch)
        && this.IsAttachedToVisualTree()
        && _ownedSource is { } source && ReferenceEquals(DataContext, source)
        && source.OwnedNavigation.IsPending(epoch)
        && (_ownedRoot is null || _ownedRoot.OwnsDashboardSource(source));

    private bool OwnsSource(object epoch) => OwnsPendingOrCurrentSource(epoch)
        && _ownedSource!.OwnedNavigation.IsCurrent(epoch);

    internal void EnterBackPreflight() => _activationPreflightDepth++;

    internal void ExitBackPreflight(bool failed)
    {
        if (_activationPreflightDepth <= 0) return;
        _activationPreflightDepth--;
        if (_activationPreflightDepth == 0)
        {
            var close = _closeAfterActivationPreflight;
            var refresh = _refreshAfterActivationPreflight;
            _closeAfterActivationPreflight = false;
            _refreshAfterActivationPreflight = false;
            if (close) ((IOwnedNavigationView)this).CloseOwnedNavigation();
            if (refresh && !failed && _acceptPublication && !_unknownContext && _presentationFailure is null
                && !((IOwnedNavigationView)this).HasOwnedNavigationDebt)
                _ownedSource?.OwnedNavigation.Refresh();
        }
    }

    void IOwnedNavigationView.CloseOwnedNavigation()
    {
        _epoch = null;
        _navigationSlot = null;
        _navigationSlotChange = null;
        if (_activationPreflightDepth > 0)
        {
            _closeAfterActivationPreflight = true;
            return;
        }
        if (_scope is not { } scope) return;
        var cleanup = new PresentationCleanup();
        cleanup.Attempt(() => scope.Close(cleanup));
        try { cleanup.ThrowIfFailed(); }
        catch (Exception failure) { ((IOwnedNavigationView)this).RetainOwnedNavigationFailure(failure); }
    }

    void IOwnedNavigationView.RetainOwnedNavigationFailure(Exception failure)
    {
        _epoch = null;
        _presentationFailure ??= failure;
        _ownedSource?.OwnedNavigation.RetainFailure(failure);
    }

    bool IOwnedNavigationView.HasOwnedNavigationDebt => _presentationFailure is not null || _scope?.IsCleanupHeld == true;

    internal bool TryCaptureAgendaParent(PlanViewModel plan, UnifiedAgendaViewModel agenda,
        out PresentationCommandScope? parent, out object? change, out AdaptiveShell? shell)
    {
        Dispatcher.UIThread.VerifyAccess();
        parent = null; change = null; shell = null;
        if (_presentationFailure is not null || _unknownContext || _epoch is not { } epoch
            || !OwnsSource(epoch) || _ownedSource is not { } source
            || !ReferenceEquals(source.ActiveTab, plan) || !ReferenceEquals(plan.Agenda, agenda)
            || _scope is not { IsCleanupHeld: false } scope || _change is null) return false;
        parent = scope;
        change = _change;
        shell = null;
        return true;
    }

    internal bool TryCaptureDashboardBack(MainView root, MainViewModel model,
        NavigationService.BackRequestSnapshot domain, out DashboardBackSnapshot capture)
    {
        capture = default;
        if (!ReferenceEquals(_ownedRoot, root) || _ownedSource is not { } source
            || !ReferenceEquals(domain.Page, source) || _epoch is not { } epoch || !OwnsSource(epoch)
            || _scope is not { } scope || _change is not { } change
            || root.DashboardBackEpoch is not { } rootEpoch || root.DashboardBackLease is not { } lease) return false;
        capture = new(root, model, source, this, scope, change, rootEpoch, epoch,
            null, _layoutEpoch, lease, domain);
        return true;
    }

    internal bool IsOriginalDashboardBack(in DashboardBackSnapshot original, bool entered)
        => _acceptPublication && !_unknownContext && _presentationFailure is null
            && ReferenceEquals(_ownedRoot, original.Root) && ReferenceEquals(_ownedSource, original.Source)
            && ReferenceEquals(_scope, original.Scope) && ReferenceEquals(_change, original.Change)
            && (entered || (ReferenceEquals(_epoch, original.ViewEpoch) && OwnsSource(original.ViewEpoch)
                && ReferenceEquals(_layoutEpoch, original.LayoutGeneration)));

    internal void RetainDashboardBackFailure(DashboardViewModel originalSource, Exception failure)
    {
        _epoch = null;
        _presentationFailure ??= failure;
        originalSource.OwnedNavigation.RetainFailure(failure);
    }

    internal bool TryCaptureDashboardActivation(DashboardViewModel source, out DashboardActivationSnapshot capture)
        => TryCaptureActivationCore(source, allowPending: false, out capture);

    internal bool TryCapturePendingActivation(DashboardViewModel source, out DashboardActivationSnapshot capture)
        => TryCaptureActivationCore(source, allowPending: true, out capture);

    private bool TryCaptureActivationCore(DashboardViewModel source, bool allowPending, out DashboardActivationSnapshot capture)
    {
        capture = default;
        if (!ReferenceEquals(_ownedSource, source) || _scope is not { IsCleanupHeld: false } scope
            || _change is not { } change || _epoch is not { } epoch) return false;
        var terminal = source.Navigation.CreatePublishedViewCommand(this, () => OwnsSource(epoch));
        var original = new DashboardActivationSnapshot(this, source, _ownedRoot, scope, change, epoch, null, terminal);
        if (!IsOriginalDashboardActivation(in original, allowPending)) return false;
        capture = original;
        return true;
    }

    private bool IsOriginalDashboardActivation(in DashboardActivationSnapshot original, bool allowPending = false)
        => ReferenceEquals(original.View, this) && _acceptPublication && !_unknownContext
            && _presentationFailure is null && ReferenceEquals(_ownedSource, original.Source)
            && ReferenceEquals(_ownedRoot, original.Root) && ReferenceEquals(_scope, original.Scope)
            && ReferenceEquals(_change, original.Change) && ReferenceEquals(_epoch, original.Epoch)
            && (allowPending ? OwnsPendingOrCurrentSource(original.Epoch) : OwnsSource(original.Epoch));

    internal void ExecuteDashboardActivation(in DashboardActivationSnapshot original, string publishedId)
    {
        if (!IsOriginalDashboardActivation(in original, allowPending: false) || original.Terminal is null) return;
        var failed = false;
        EnterBackPreflight();
        original.Root?.EnterBackPreflight();
        try
        {
            if (original.Slot is not null)
                original.Slot.Execute(publishedId);
            else if (_navigationSlot is { } navSlot && ReferenceEquals(_navigationSlotChange, original.Change))
            {
                var priorActivationId = _pendingActivationId;
                _pendingActivationId = publishedId;
                try { navSlot.Execute(_navigationSlotToken); }
                finally { _pendingActivationId = priorActivationId; }
            }
            else if (original.Terminal.CanExecute(publishedId))
                original.Terminal.Execute(publishedId);
        }
        catch (Exception failure)
        {
            failed = true;
            _epoch = null;
            _navigationSlot = null;
            _navigationSlotChange = null;
            _presentationFailure ??= failure;
            original.Source.OwnedNavigation.RetainFailure(failure);
            throw;
        }
        finally
        {
            original.Root?.ExitBackPreflight(failed);
            ExitBackPreflight(failed);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_viewportSubscribed)
        {
            MultiDeviceContinuityState.Shared.ViewportChanged += OnSharedViewportChanged;
            _viewportSubscribed = true;
        }
        if (MultiDeviceContinuityState.Shared.CurrentViewport is { } activeViewport)
            ApplyViewportProfile(activeViewport);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_viewportSubscribed && !this.IsAttachedToVisualTree())
        {
            MultiDeviceContinuityState.Shared.ViewportChanged -= OnSharedViewportChanged;
            _viewportSubscribed = false;
        }
        base.OnDetachedFromVisualTree(e);
    }

    public void ApplyViewportProfile(ViewportGeometry viewport)
    {
        if (DataContext is DashboardViewModel vm && double.IsFinite(viewport.Width) && viewport.Width > 0)
            vm.IsCompactViewport = SpatialShell.IsCompactLayout || viewport.Width < 680d;
        PropagateViewportToChildren(viewport);
    }

    private void OnSharedViewportChanged(ViewportGeometry viewport)
    {
        if (_presentationFailure is not null || (!this.IsAttachedToVisualTree() && !_acceptPublication))
            return;
        if (Dispatcher.UIThread.CheckAccess())
            ApplyViewportProfile(viewport);
        else
            Dispatcher.UIThread.Post(() =>
            {
                if (_presentationFailure is null && (this.IsAttachedToVisualTree() || _acceptPublication))
                    ApplyViewportProfile(viewport);
            });
    }

    private void PropagateViewportToChildren(ViewportGeometry viewport)
    {
        foreach (var transactionView in this.GetVisualDescendants().OfType<TransactionListView>())
            transactionView.ApplyViewportProfile(viewport);
        foreach (var reportsView in this.GetVisualDescendants().OfType<ReportsView>())
            reportsView.ApplyViewportProfile(viewport);
    }
}

/// <summary>Received references for one actual published Dashboard bar, never a fresh host lookup.</summary>
internal readonly record struct DashboardActivationSnapshot(
    DashboardView View, DashboardViewModel Source, MainView? Root, PresentationCommandScope Scope,
    object Change, object Epoch, PresentationCommandSlot? Slot, ICommand? Terminal);
