using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Services;

/// <summary>Host metadata and authorization for the shared, presentation-only navigation bar.</summary>
public sealed class DashboardNavigationPresentation : ObservableObject
{
    private readonly DashboardViewModel _owner;
    private readonly Func<IReadOnlyList<string>> _slots;
    private readonly ILocalizationService? _localization;
    private readonly INavigationService? _navigation;
    private readonly IAppLockState? _lockState;
    private readonly IAppLifecycleCoordinator? _lifecycle;
    private readonly ILocalDataOperationCoordinator? _operations;
    private readonly INativeAccessRationaleState? _rationale;
    private readonly IHostTopLevelAccessor? _hosts;
    private bool _active;
    private object _visit = new();
    private long _generation;
    private IReadOnlyList<NavigationDestination> _items = [];

    public DashboardNavigationPresentation(
        DashboardViewModel owner, IServiceProvider services, Func<IReadOnlyList<string>> slots)
    {
        _owner = owner;
        _slots = slots;
        _localization = services.GetService<ILocalizationService>();
        _navigation = services.GetService<INavigationService>();
        _lockState = services.GetService<IAppLockState>();
        _lifecycle = services.GetService<IAppLifecycleCoordinator>();
        _operations = services.GetService<ILocalDataOperationCoordinator>();
        _rationale = services.GetService<INativeAccessRationaleState>();
        _hosts = services.GetService<IHostTopLevelAccessor>();
        ActivateCommand = new RelayCommand<string?>(Activate, CanActivate);
        RefreshItems();
    }

    public IReadOnlyList<NavigationDestination> Items => _items;
    public string SelectedId => _slots().Contains(_owner.SelectedFeatureId, StringComparer.Ordinal)
        ? _owner.SelectedFeatureId : FeatureIds.More;
    public string AccessibleLabel => Localize("Nav.Region", "Main navigation");
    public string CurrentItemText => Localize("Nav.Current", "Current destination");
    public IRelayCommand<string?> ActivateCommand { get; }

    public void Enter()
    {
        Leave();
        _generation = _operations?.Generation ?? -1;
        _active = true;
        if (_localization is not null) _localization.LanguageChanged += LanguageChanged;
        if (_rationale is INotifyPropertyChanged notifier) notifier.PropertyChanged += RationaleChanged;
        RefreshItems();
    }

    public void Leave()
    {
        _owner.OwnedNavigation.Invalidate();
        _active = false;
        _visit = new object();
        if (_localization is not null) _localization.LanguageChanged -= LanguageChanged;
        if (_rationale is INotifyPropertyChanged notifier) notifier.PropertyChanged -= RationaleChanged;
        ActivateCommand.NotifyCanExecuteChanged();
    }

    public void RefreshItems()
    {
        var publication = _owner.OwnedNavigation;
        var epoch = publication.Begin();
        publication.Publish(epoch, () =>
        {
            var items = _slots().Append(FeatureIds.More)
                .Select(id => new NavigationDestination(id, Label(id), new NavigationIcon(IconFor(id))))
                .ToArray();
            if (!publication.IsPending(epoch)) return;
            OnPropertyChanging(nameof(Items));
            if (!publication.IsPending(epoch)) return;
            _items = items;
            OnPropertyChanged(nameof(Items));
            if (!publication.IsPending(epoch)) return;
            OnPropertyChanged(nameof(AccessibleLabel));
            if (!publication.IsPending(epoch)) return;
            OnPropertyChanged(nameof(CurrentItemText));
            RefreshSelectionCore(epoch);
        });
        publication.Complete(epoch);
    }

    public void RefreshSelection()
    {
        var publication = _owner.OwnedNavigation;
        var epoch = publication.Begin();
        publication.Publish(epoch, () => RefreshSelectionCore(epoch));
        publication.Complete(epoch);
    }

    internal void RefreshSelectionCore(object epoch)
    {
        if (!_owner.OwnedNavigation.IsPending(epoch)) return;
        OnPropertyChanged(nameof(SelectedId));
        if (_owner.OwnedNavigation.IsPending(epoch)) ActivateCommand.NotifyCanExecuteChanged();
    }

    public ICommand CreateViewCommand(Control view) => new ViewCommand(this, view);

    private bool CanActivate(string? id) => CanActivate(id, null);

    private bool CanActivate(string? id, Func<bool>? isCurrentView)
    {
        if (!_active || id is null || (id != FeatureIds.More && !FeatureIds.AllBottomAssignable.Contains(id))
            || !Items.Any(item => string.Equals(item.Id, id, StringComparison.Ordinal))
            || _navigation is null || _lockState is null || _lifecycle is null
            || _operations is null || _rationale is null)
            return false;

        // IsUnlocked may expire inactivity itself. Let the existing coordinator publish the lock first.
        var visit = _visit;
        _lifecycle.CheckInactivity();
        return ReferenceEquals(visit, _visit) && _active && ReferenceEquals(_navigation.CurrentView, _owner)
            && _generation == _operations.Generation && !_rationale.IsVisible && _lockState.IsUnlocked
            && ReferenceEquals(visit, _visit) && _active
            && Items.Any(item => string.Equals(item.Id, id, StringComparison.Ordinal))
            && (isCurrentView is null || isCurrentView());
    }

    private void Activate(string? id)
    {
        // Capture the original metadata before any borrowed domain or host query.
        // The real published bar entry needs its exact Id object, not a caller's equal string.
        if (!_active || id is null) return;
        var visit = _visit;
        var generation = _generation;
        var items = _items;
        string? publishedId = null;
        foreach (var item in items)
        {
            if (!string.Equals(item.Id, id, StringComparison.Ordinal)) continue;
            if (publishedId is not null) return;
            publishedId = item.Id;
        }
        if (publishedId is null || !_owner.OwnedNavigation.TryCaptureDashboardActivation(_owner, out var original)
            || !_active || !ReferenceEquals(visit, _visit) || generation != _generation
            || !ReferenceEquals(items, _items)) return;
        // The same existing slot runs the genuine domain query and final ancestor checks once.
        // CanActivate stays a domain query; routing it through this slot would recurse.
        original.View.ExecuteDashboardActivation(in original, publishedId);
    }

    private sealed class ViewCommand(DashboardNavigationPresentation owner, Control view) : ICommand
    {
        private readonly WeakReference<Control> _view = new(view);

        private bool IsCurrentView() => _view.TryGetTarget(out var current)
            && TopLevel.GetTopLevel(current) is { } topLevel
            && ReferenceEquals(owner._hosts?.Current, topLevel);

        public bool CanExecute(object? parameter) => parameter is string id && IsCurrentView()
            && owner.CanActivate(id, IsCurrentView);

        public void Execute(object? parameter)
        {
            if (parameter is string id && IsCurrentView() && owner.CanActivate(id, IsCurrentView))
                owner._owner.OpenFeature(id);
        }

        // The shared bar subscribes only while attached. No host-owned resource is disposed here.
        public event EventHandler? CanExecuteChanged
        {
            add
            {
                owner.ActivateCommand.CanExecuteChanged += value;
                if (owner._hosts is not null) owner._hosts.Changed += value;
            }
            remove
            {
                owner.ActivateCommand.CanExecuteChanged -= value;
                if (owner._hosts is not null) owner._hosts.Changed -= value;
            }
        }
    }

    internal ICommand CreatePublishedViewCommand(
        Control view, Func<bool> ownsOriginalSource, Func<string?>? readActivatedId = null)
        => new PublishedViewCommand(this, view, ownsOriginalSource, readActivatedId);

    private sealed class PublishedViewCommand(
        DashboardNavigationPresentation owner, Control view, Func<bool> ownsOriginalSource,
        Func<string?>? readActivatedId = null) : ICommand
    {
        private readonly WeakReference<Control> _view = new(view);
        private bool IsCurrentView() => _view.TryGetTarget(out var current)
            && TopLevel.GetTopLevel(current) is { } topLevel
            && ReferenceEquals(owner._hosts?.Current, topLevel);

        private string? ResolveTargetId(object? parameter) => parameter as string ?? readActivatedId?.Invoke();

        // Borrowed domain/host callbacks run here, BEFORE the shared scope's final invocation checks.
        public bool CanExecute(object? parameter) => ownsOriginalSource() && ResolveTargetId(parameter) is { } id
            && IsCurrentView() && owner.CanActivate(id, IsCurrentView) && ownsOriginalSource();

        public void Execute(object? parameter)
        {
            // Private original of the real shared navigation slot, never installed raw on the bar.
            // The scope has just validated the exact source, entry and this command after CanExecute.
            if (ResolveTargetId(parameter) is { } id) owner._owner.OpenFeature(id);
        }

        public event EventHandler? CanExecuteChanged
        {
            add
            {
                owner.ActivateCommand.CanExecuteChanged += value;
                if (owner._hosts is not null) owner._hosts.Changed += value;
            }
            remove
            {
                owner.ActivateCommand.CanExecuteChanged -= value;
                if (owner._hosts is not null) owner._hosts.Changed -= value;
            }
        }
    }

    private void LanguageChanged(AppLanguage _)
    {
        if (_active) RefreshItems();
    }

    private void RationaleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_active && ReferenceEquals(sender, _rationale)
            && e.PropertyName == nameof(INativeAccessRationaleState.IsVisible))
            ActivateCommand.NotifyCanExecuteChanged();
    }

    private string Label(string id)
    {
        if (id == FeatureIds.More) return Localize("Nav.More", "More");
        var key = id switch
        {
            FeatureIds.Dashboard => "Nav.Dashboard",
            FeatureIds.Accounts => "Nav.Accounts",
            FeatureIds.Transactions => "Nav.Transactions",
            FeatureIds.Budgets => "Nav.Budgets",
            FeatureIds.Goals => "Nav.Goals",
            FeatureIds.Plan => "Nav.Plan",
            FeatureIds.Reports => "Nav.Reports",
            FeatureIds.Settings => "Nav.Settings",
            _ => "Nav.Feature." + id,
        };
        return Localize(key, UiFeatureCatalog.Get(id).Label);
    }

    private string Localize(string key, string fallback) => _localization?.GetString(key, fallback) ?? fallback;

    private static string IconFor(string id) => id switch
    {
        FeatureIds.Dashboard => "home",
        FeatureIds.Accounts => "storage",
        FeatureIds.Subscriptions or FeatureIds.RecurringExpenses or FeatureIds.RecurringInvestments
            or FeatureIds.RecurringSavings => "refresh",
        FeatureIds.AccountFunding or FeatureIds.Automation or FeatureIds.Plan => "route",
        FeatureIds.Alerts => "warning",
        FeatureIds.Settings => "settings",
        FeatureIds.Goals => "check-circle",
        FeatureIds.Assets => "layers",
        FeatureIds.Categories => "workspace",
        FeatureIds.Setup => "profile",
        FeatureIds.Customization => "appearance",
        FeatureIds.Assistant => "help",
        FeatureIds.More => "menu",
        _ => "document",
    };
}

/// <summary>Decorative navigation metadata; not a persisted category alias or a capability.</summary>
public sealed record NavigationIcon(string CanonicalId);

public sealed record NavigationDestination(string Id, string Label, NavigationIcon Icon);

/// <summary>Materializes Avalonia presentation objects on the control binding path, not in host visits.</summary>
public sealed class DashboardNavigationItemsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is IReadOnlyList<NavigationDestination> destinations
            ? destinations.Select(item => new NavigationItem(item.Id, item.Label) { Icon = item.Icon }).ToArray()
            : Array.Empty<NavigationItem>();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException("Navigation metadata is owned by the host.");
}
