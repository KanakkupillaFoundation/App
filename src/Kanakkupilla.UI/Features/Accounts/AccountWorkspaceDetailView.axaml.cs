using Avalonia;
using Avalonia.Controls;
using System.Runtime.ExceptionServices;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class AccountWorkspaceDetailView : UserControl, IAccountDetailPresentationView
{
    private const double CompactWidth = 560d;
    private DetailViewBinding? _binding;
    private readonly Dictionary<object, DetailViewBinding> _bindings = new(ReferenceEqualityComparer.Instance);
    private readonly List<DetailViewBinding> _heldBindings = [];
    private object? _rootSlot;
    private object? _trendSlot;
    private object? _activitySlot;
    private bool _attached;
    private bool _rebinding;
    private bool _rebindPending;
    private bool _applying;

    public AccountWorkspaceDetailView()
    {
        InitializeComponent();
        AccountPresentationRoot.DataContext = null;
        SizeChanged += (_, _) => ApplyLayout(Bounds.Width);
        DataContextChanged += (_, _) => Rebind();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Rebind();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        var failures = new List<Exception>();
        try { Rebind(); } catch (Exception first) { failures.Add(first); }
        try { base.OnDetachedFromVisualTree(e); } catch (Exception cleanup) { failures.Add(cleanup); }
        Rethrow(failures);
    }

    private void Rebind()
    {
        if (_rebinding) { _rebindPending = true; return; }
        _rebinding = true;
        try
        {
            do
            {
                _rebindPending = false;
                var old = _binding;
                _binding = null;
                if (old is not null)
                {
                    old.Active = false;
                    try { old.Source.ReleaseView(this, old.Identity); }
                    catch { Hold(old); throw; }
                }
                // Retry only the exact retained old slots, and only after the borrowed calls
                // have returned. A replacement is not installed over unresolved cleanup debt.
                var failures = new List<Exception>();
                foreach (var held in _heldBindings.ToArray())
                    try { ((IAccountDetailPresentationView)this).Detach(held.Source, held.Identity); }
                    catch (Exception failure) { failures.Add(failure); }
                Rethrow(failures);
                if (_heldBindings.Count != 0 || !_attached || DataContext is not AccountWorkspaceDetailViewModel source) return;
                var next = new DetailViewBinding(source);
                _binding = next;
                _bindings.Add(next.Identity, next);
                try { source.AttachView(this, next.Identity); }
                catch (Exception first)
                {
                    next.Active = false;
                    if (ReferenceEquals(_binding, next)) _binding = null;
                    try { source.ReleaseView(this, next.Identity); }
                    catch (Exception cleanup) { Hold(next); throw new AggregateException(first, cleanup); }
                    throw;
                }
            } while (_rebindPending);
        }
        finally { _rebinding = false; }
    }

    bool IAccountDetailPresentationView.Owns(AccountWorkspaceDetailViewModel source, object binding)
        => _attached && _binding is { Active: true } current && ReferenceEquals(current.Source, source) &&
           ReferenceEquals(current.Identity, binding) && ReferenceEquals(DataContext, source);

    void IAccountDetailPresentationView.Apply(AccountWorkspaceDetailViewModel source, object binding,
        AccountWorkspaceDetailPresentation root, object identity)
    {
        var original = _bindings[binding];
        if (_applying)
            throw new InvalidOperationException("The original Detail view setter has not returned.");
        bool Current() => ((IAccountDetailPresentationView)this).Owns(source, binding) && source.OwnsView(this, binding, root, identity);
        if (!Current()) return;
        _applying = true;
        Exception? first = null;
        try
        {
            // Retain each exact slot before its native setter can synchronously reenter.
            original.Root = root;
            original.RootPending = true;
            _rootSlot = binding;
            Borrow(original, () => AccountPresentationRoot.DataContext = root);
            if (!Current()) return;
            original.Trend = root.TrendBalances;
            original.TrendPending = true;
            _trendSlot = binding;
            Borrow(original, () => AccountTrend.Values = root.TrendBalances);
            if (!Current()) return;
            original.Activity = root.RecentActivity;
            original.ActivityPending = true;
            _activitySlot = binding;
            Borrow(original, () => AccountActivity.ItemsSource = root.RecentActivity);
            if (!Current()) return;
        }
        catch (Exception failure) { first = failure; original.Failures.Add(failure); throw; }
        finally
        {
            _applying = false;
            if (!Current())
            {
                // A returning retired native setter may have committed after its callback.
                // Retry only the retained original slots after that exact call returned.
                try { ((IAccountDetailPresentationView)this).Detach(source, binding); }
                catch (Exception cleanup)
                {
                    if (first is not null) throw new AggregateException(first, cleanup);
                    throw;
                }
            }
        }
    }

    private static void Borrow(DetailViewBinding binding, Action setter)
    {
        ++binding.Borrowed;
        try { setter(); }
        finally { --binding.Borrowed; }
    }

    void IAccountDetailPresentationView.Detach(AccountWorkspaceDetailViewModel source, object binding)
    {
        if (!_bindings.TryGetValue(binding, out var original)) return;
        original.Active = false;
        if (ReferenceEquals(_binding, original)) _binding = null;
        var failures = new List<Exception>();
        if (original.Borrowed != 0)
        {
            Hold(original);
            throw new InvalidOperationException("The original Detail binding call has not returned.");
        }
        void Clear(ref object? slot, bool pending, Action setter, Action returned)
        {
            if (!ReferenceEquals(slot, binding) && !pending) return;
            if (slot is not null && !ReferenceEquals(slot, binding))
            {
                failures.Add(new InvalidOperationException("A replacement owns the retained Detail slot."));
                return;
            }
            slot = null;
            try { Borrow(original, setter); returned(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        Clear(ref _activitySlot, original.ActivityPending, () => AccountActivity.ItemsSource = null, () => original.ActivityPending = false);
        Clear(ref _trendSlot, original.TrendPending, () => AccountTrend.Values = null, () => original.TrendPending = false);
        Clear(ref _rootSlot, original.RootPending, () => AccountPresentationRoot.DataContext = null, () => original.RootPending = false);
        if (failures.Count != 0)
        {
            original.Failures.AddRange(failures);
            Hold(original);
        }
        else
        {
            _bindings.Remove(binding);
            _heldBindings.Remove(original);
            source.ReturnHeldView(this, binding);
        }
        Rethrow(failures);
    }

    private void Hold(DetailViewBinding binding)
    {
        if (!_heldBindings.Contains(binding)) _heldBindings.Add(binding);
    }

    private static void Rethrow(List<Exception> failures)
    {
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private sealed class DetailViewBinding(AccountWorkspaceDetailViewModel source)
    {
        internal AccountWorkspaceDetailViewModel Source { get; } = source;
        internal object Identity { get; } = new();
        internal bool Active { get; set; } = true;
        internal int Borrowed { get; set; }
        internal bool RootPending { get; set; }
        internal bool TrendPending { get; set; }
        internal bool ActivityPending { get; set; }
        internal AccountWorkspaceDetailPresentation? Root { get; set; }
        internal object? Trend { get; set; }
        internal object? Activity { get; set; }
        internal List<Exception> Failures { get; } = [];
    }

    private void ApplyLayout(double width)
    {
        var compact = width < CompactWidth;
        HeaderGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,Auto");
        HeaderGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Place(AccountIdentity, 0, 0);
        Place(BalanceSummary, compact ? 1 : 0, compact ? 0 : 1);
        BalanceSummary.HorizontalAlignment = compact
            ? Avalonia.Layout.HorizontalAlignment.Left
            : Avalonia.Layout.HorizontalAlignment.Right;

        ActionGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*,*")
            : new ColumnDefinitions("*,*,Auto");
        ActionGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Place(AddTransactionButton, 0, 0);
        Place(EditAccountButton, 0, 1);
        Place(RestoreButton, compact ? 1 : 0, compact ? 0 : 2, compact ? 2 : 1);

        TrendStatsGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,*,*");
        TrendStatsGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto,Auto")
            : new RowDefinitions("Auto");
        Place(OpeningStat, 0, 0);
        Place(ClosingStat, compact ? 1 : 0, compact ? 0 : 1);
        Place(ChangeStat, compact ? 2 : 0, compact ? 0 : 2);

        ThresholdGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,*");
        ThresholdGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Place(MinimumThresholdPanel, 0, 0);
        Place(MaximumThresholdPanel, compact ? 1 : 0, compact ? 0 : 1);
    }

    private static void Place(Control control, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
    }
}
