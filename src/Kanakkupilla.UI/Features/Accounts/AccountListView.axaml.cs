using Avalonia;
using Avalonia.Controls;
using System.Runtime.ExceptionServices;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class AccountListView : UserControl, IAccountListPresentationView
{
    private const double ExpandedWorkspaceWidth = 900d;
    private const double CompactHeaderWidth = 620d;
    private AccountViewBinding? _binding;
    private readonly List<AccountViewBinding> _heldBindings = [];
    private readonly Dictionary<object, AccountViewBinding> _bindings = new(ReferenceEqualityComparer.Instance);
    private object? _rootSlot;
    private object? _groupsSlot;
    private object? _detailSlot;
    private bool _attached;
    private bool _rebinding;
    private bool _rebindPending;

    public AccountListView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        DataContextChanged += (_, _) => { Rebind(); ApplyLayout(); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Rebind();
        ApplyLayout();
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
                // Capture/invalidate before calling the old source or any property setter.
                _binding = null;
                if (old is not null)
                {
                    old.Active = false;
                    try { old.Source.ReleaseView(this, old.Identity); }
                    catch { if (!_heldBindings.Contains(old)) _heldBindings.Add(old); throw; }
                }
                if (_heldBindings.Count != 0 || !_attached || DataContext is not AccountListViewModel source) return;
                var next = new AccountViewBinding(source);
                _binding = next;
                _bindings.Add(next.Identity, next);
                try { source.AttachView(this, next.Identity); }
                catch (Exception first)
                {
                    next.Active = false;
                    if (ReferenceEquals(_binding, next)) _binding = null;
                    try { source.ReleaseView(this, next.Identity); }
                    catch (Exception cleanup) { if (!_heldBindings.Contains(next)) _heldBindings.Add(next); throw new AggregateException(first, cleanup); }
                    throw;
                }
            } while (_rebindPending);
        }
        finally { _rebinding = false; }
    }

    bool IAccountListPresentationView.Owns(AccountListViewModel source, object binding)
        => _attached && _binding is { Active: true } current && ReferenceEquals(current.Source, source) &&
            ReferenceEquals(current.Identity, binding) && ReferenceEquals(DataContext, source);

    void IAccountListPresentationView.Apply(AccountListViewModel source, object binding, AccountListPresentation root, object identity)
    {
        var original = _bindings[binding];
        try
        {
            bool Current() => ((IAccountListPresentationView)this).Owns(source, binding) && source.OwnsView(this, binding, root, identity);
            if (!Current()) return;
            original.Root = root;
            _rootSlot = binding;
            AccountPresentationRoot.DataContext = root;
            if (!Current()) return;
            original.Groups = root.Groups;
            _groupsSlot = binding;
            AccountGroups.ItemsSource = root.Groups;
            if (!Current()) return;
            original.Detail = root.SelectedAccount;
            _detailSlot = binding;
            SelectedAccountDetail.DataContext = root.SelectedAccount;
            if (!Current()) return;
        }
        catch (Exception failure) { original.Failures.Add(failure); throw; }
    }

    void IAccountListPresentationView.Detach(AccountListViewModel source, object binding)
    {
        _bindings.TryGetValue(binding, out var original);
        if (original is not null) original.Active = false;
        if (ReferenceEquals(_binding, original)) _binding = null;
        var failures = new List<Exception>();
        // Each slot is invalidated before its setter. A returning old callback cannot clear a new slot.
        if (ReferenceEquals(_detailSlot, binding))
        {
            _detailSlot = null;
            try { SelectedAccountDetail.DataContext = null; } catch (Exception failure) { failures.Add(failure); }
        }
        if (ReferenceEquals(_groupsSlot, binding))
        {
            _groupsSlot = null;
            try { AccountGroups.ItemsSource = null; } catch (Exception failure) { failures.Add(failure); }
        }
        if (ReferenceEquals(_rootSlot, binding))
        {
            _rootSlot = null;
            try { AccountPresentationRoot.DataContext = null; } catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count != 0 && original is not null)
        {
            // Retain VIEW debt here, before an outer Release can become an association no-op.
            original.Failures.AddRange(failures);
            if (!_heldBindings.Contains(original)) _heldBindings.Add(original);
        }
        else _bindings.Remove(binding);
        Rethrow(failures);
    }

    private static void Rethrow(List<Exception> failures)
    {
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private void ApplyLayout()
    {
        var width = Bounds.Width;
        var expanded = width >= ExpandedWorkspaceWidth;
        WorkspaceGrid.ColumnDefinitions = expanded
            ? new ColumnDefinitions("380,*")
            : new ColumnDefinitions("*");
        Grid.SetColumn(MasterPane, 0);
        Grid.SetColumn(DetailPane, expanded ? 1 : 0);
        DetailPane.IsVisible = expanded;

        var compactHeader = width < CompactHeaderWidth;
        WorkspaceHeader.ColumnDefinitions = compactHeader
            ? new ColumnDefinitions("*,Auto")
            : new ColumnDefinitions("*,Auto,Auto");
        WorkspaceHeader.RowDefinitions = compactHeader
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Place(TitlePanel, 0, 0, compactHeader ? 2 : 1);
        Place(ArchivedToggle, compactHeader ? 1 : 0, compactHeader ? 0 : 1);
        Place(AddAccountButton, compactHeader ? 1 : 0, compactHeader ? 1 : 2);

        if (DataContext is AccountListViewModel viewModel)
            _ = viewModel.SetExpandedWorkspaceAsync(expanded);
    }

    private static void Place(Control control, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
    }

    private sealed class AccountViewBinding(AccountListViewModel source)
    {
        internal AccountListViewModel Source { get; } = source;
        internal object Identity { get; } = new();
        internal bool Active { get; set; } = true;
        internal List<Exception> Failures { get; } = [];
        internal AccountListPresentation? Root { get; set; }
        internal object? Groups { get; set; }
        internal AccountWorkspaceDetailViewModel? Detail { get; set; }
    }
}
