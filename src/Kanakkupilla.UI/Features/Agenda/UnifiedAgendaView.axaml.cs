using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Automation;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.UI.Controls;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Modules.Calendar;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Views;

public partial class UnifiedAgendaView : UserControl
{
    private CalendarOwner? _owner;
    private readonly List<CalendarOwner> _heldOwners = [];
    private bool _attached;
    private bool _closing;
    private bool _cleanupHeld;

    public UnifiedAgendaView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
        LayoutUpdated += (_, _) =>
        {
            if (_owner is not { } owner || !Owns(owner) || owner.Publishing) return;
            if (owner.Commands is not null && !SameCommandParent(owner)) { Rebind(); return; }
            if (owner.Scope is null && owner.Model.CalendarPublication is not null) Refresh(owner); // Await the actual root/shell's settled publication.
            CompleteRows(owner); // Same retained receivers only; never rebuild a row here.
        };
        AgendaWorkspace.SizeChanged += (_, e) => ApplyViewportLayout(e.NewSize.Height);
        SharedAgenda.PropertyChanged += (_, e) =>
        {
            if (e.Property == CalendarView.AppliedFontScaleProperty)
            {
                ApplyLayout(Bounds.Width);
                ApplyViewportLayout(AgendaWorkspace.Bounds.Height);
            }
        };
        DataContextChanged += (_, _) => { if (_attached && !_closing) Rebind(); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Rebind();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false; // Retire before native detach or external event-removal callbacks.
        var cleanup = new PresentationCleanup();
        cleanup.Attempt(CloseOwner);
        cleanup.Attempt(() => base.OnDetachedFromVisualTree(e));
        cleanup.ThrowIfFailed();
    }

    private void Rebind()
    {
        Dispatcher.UIThread.VerifyAccess();
        CloseOwner();
        if (!_attached || _closing || _cleanupHeld || DataContext is not UnifiedAgendaViewModel model) return;
        var owner = new CalendarOwner(model);
        _owner = owner;
        try
        {
            owner.Subscriptions.Begin();
            PropertyChangedEventHandler changed = (_, e) =>
            {
                if (e.PropertyName is nameof(UnifiedAgendaViewModel.CalendarPublication)
                    or nameof(UnifiedAgendaViewModel.IsLoading) or nameof(UnifiedAgendaViewModel.HasLoadError)
                    or nameof(UnifiedAgendaViewModel.SelectedPeriod)) Refresh(owner);
            };
            NotifyCollectionChangedEventHandler rowsChanged = (_, _) => Refresh(owner);
            if (!owner.Subscriptions.TryAdd(() => model.PropertyChanged += changed,
                    () => model.PropertyChanged -= changed) || !Owns(owner)) return;
            if (!owner.Subscriptions.TryAdd(() => model.Items.CollectionChanged += rowsChanged,
                    () => model.Items.CollectionChanged -= rowsChanged) || !Owns(owner)) return;
            Refresh(owner);
        }
        catch (Exception original)
        {
            var cleanup = new PresentationCleanup(original);
            cleanup.Attempt(() =>
            {
                if (ReferenceEquals(_owner, owner)) CloseOwner();
            });
            cleanup.ThrowIfFailed();
            throw;
        }
    }

    private bool Owns(CalendarOwner owner) => _attached && !_closing && !_cleanupHeld
        && !owner.Closing && ReferenceEquals(owner, _owner) && ReferenceEquals(DataContext, owner.Model);

    private bool Current(CalendarOwner owner, object scope, object publication)
        => Owns(owner) && !SharedAgenda.IsCleanupHeld && ReferenceEquals(owner.Scope, scope)
            && ReferenceEquals(owner.Publication, publication) && owner.Model.IsCalendarPublicationCurrent(publication);

    private void Refresh(CalendarOwner owner)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!Owns(owner)) return;
        if (owner.Publishing)
        {
            owner.Scope = null;
            owner.RefreshPending = true;
            return;
        }
        owner.Publishing = true;
        try
        {
            do
            {
                owner.RefreshPending = false;
                var publication = owner.Model.CalendarPublication;
                if (publication is null || !owner.Model.IsCalendarPublicationCurrent(publication))
                {
                    RetireRows(owner);
                    owner.Publication = null;
                    SharedAgenda.Snapshot = null;
                    continue;
                }
                if (owner.Scope is { } existing && ReferenceEquals(owner.Publication, publication)
                    && ReferenceEquals(SharedAgenda.Snapshot, owner.Snapshot) && Current(owner, existing, publication)) continue;
                RetireRows(owner);
                SharedAgenda.Snapshot = null;
                if (!Owns(owner) || !owner.Model.IsCalendarPublicationCurrent(publication)) continue;
                if (!CaptureCommandParent(owner)) continue;
                owner.CommandChange = owner.Commands!.BeginChange(owner.Model);
                var rows = owner.Model.Items.ToArray();
                var scope = new object();
                owner.Scope = scope;
                owner.Publication = publication;
                var entries = rows.Select(row => new CalendarPresentationEntry(row,
                    new CalendarEntrySelectionIntent(scope, row),
                    $"{row.DateLabel}, {row.KindLabel}, {row.Title}, {row.Context}")).ToArray();
                var rowTemplate = new FuncDataTemplate<UnifiedAgendaItemViewModel>((row, _) =>
                    BuildOwnedRow(owner, scope, publication, row!));
                var stateTemplate = (IDataTemplate)Resources["AgendaStateTemplate"]!;
                if (!Current(owner, scope, publication)) continue;
                var snapshot = new CalendarPresentationSnapshot(scope, _ => Current(owner, scope, publication),
                    CalendarPresentationState.Ready, CalendarPresentationMode.Agenda,
                    owner.Model.DateRangeText, owner.Model.SummaryText, [], entries, [], null,
                    new CalendarPresentationTemplates(rowTemplate, rowTemplate, stateTemplate));
                if (!Current(owner, scope, publication)) continue;
                owner.Snapshot = snapshot;
                SharedAgenda.Snapshot = snapshot;
                if (Owns(owner) && ReferenceEquals(SharedAgenda.Snapshot, snapshot)
                    && !Current(owner, scope, publication)) SharedAgenda.Snapshot = null;
            }
            while (Owns(owner) && owner.RefreshPending);
        }
        catch (Exception original)
        {
            owner.Scope = null;
            owner.CommandChange = null;
            var cleanup = new PresentationCleanup(original);
            cleanup.Attempt(() => CloseRows(owner, cleanup));
            cleanup.Attempt(() =>
            {
                if (ReferenceEquals(_owner, owner)) SharedAgenda.Snapshot = null;
            });
            if (cleanup.FailureCount > 1 || SharedAgenda.IsCleanupHeld) Hold(owner);
            cleanup.ThrowIfFailed();
            throw;
        }
        finally { owner.Publishing = false; }
    }

    private void CloseOwner()
    {
        var owner = _owner;
        if (owner is null || owner.Closing) return;
        _owner = null;
        owner.Scope = null;
        owner.CommandChange = null;
        owner.Closing = true;
        _closing = true;
        var cleanup = new PresentationCleanup();
        try
        {
            CloseRows(owner, cleanup);
            cleanup.Attempt(() => SharedAgenda.Snapshot = null);
            owner.Subscriptions.Clear(cleanup);
            if (cleanup.FailureCount != 0 || owner.Subscriptions.IsCleanupHeld || SharedAgenda.IsCleanupHeld) Hold(owner);
        }
        finally { _closing = false; }
        cleanup.ThrowIfFailed();
    }

    private bool ReadCommandParent(CalendarOwner owner, out PresentationCommandScope? parent,
        out object? change, out AdaptiveShell? shell)
    {
        parent = null; change = null; shell = null;
        var planView = this.GetVisualAncestors().OfType<PlanView>().FirstOrDefault();
        if (planView?.DataContext is not PlanViewModel plan || !ReferenceEquals(plan.Agenda, owner.Model)) return false;
        // These are the actual product owners, not a nearest-shell inference or an independent Agenda grant.
        var dashboard = this.GetVisualAncestors().OfType<DashboardView>().FirstOrDefault();
        if (dashboard is not null)
        {
            if (!dashboard.TryCaptureAgendaParent(plan, owner.Model, out parent, out change, out shell)) return false;
        }
        else
        {
            var root = this.GetVisualAncestors().OfType<MainView>().FirstOrDefault();
            if (root is null || !root.TryCaptureDirectAgendaParent(plan, owner.Model, out parent, out change)) return false;
        }
        return Owns(owner) && parent is not null && change is not null;
    }

    private bool SameCommandParent(CalendarOwner owner)
        => ReadCommandParent(owner, out var parent, out var change, out var shell)
            && ReferenceEquals(owner.Parent, parent) && ReferenceEquals(owner.ParentChange, change)
            && ReferenceEquals(owner.Shell, shell);

    private bool CaptureCommandParent(CalendarOwner owner)
    {
        if (!ReadCommandParent(owner, out var parent, out var change, out var shell)) return false;
        if (owner.Commands is not null)
            return ReferenceEquals(owner.Parent, parent) && ReferenceEquals(owner.ParentChange, change)
                && ReferenceEquals(owner.Shell, shell);
        owner.Parent = parent;
        owner.ParentChange = change;
        owner.Shell = shell;
        owner.Commands = shell is not null
            ? PresentationCommandScope.ForShell(this, shell, parent)
            : PresentationCommandScope.ForHost(this, parent); // Only the captured direct Main route is unshelled.
        return Owns(owner);
    }

    private void RetireRows(CalendarOwner owner)
    {
        owner.Scope = null;
        owner.CommandChange = null; // Close the product publication before command cleanup callbacks.
        var cleanup = new PresentationCleanup();
        CloseRows(owner, cleanup);
        cleanup.ThrowIfFailed();
    }

    private void CloseRows(CalendarOwner owner, PresentationCleanup cleanup)
    {
        if (owner.Commands is { } commands) cleanup.Attempt(() => commands.Close(cleanup));
        var rows = CurrentRows(owner);
        foreach (var row in rows)
            if (row.Publication is { } publication) cleanup.Attempt(() => publication.Close(cleanup));
        var held = rows.Where(row => row.Presenter.IsCleanupHeld || row.Publication?.IsCleanupHeld == true).ToArray();
        foreach (var row in held)
            if (!owner.RetainedRows.Contains(row)) owner.RetainedRows.Add(row);
        if (cleanup.FailureCount != 0 || owner.Commands?.IsCleanupHeld == true || held.Length != 0) Hold(owner);
        else { owner.Rows.Clear(); owner.RetainedRows.Clear(); }
    }

    private void CompleteRows(CalendarOwner owner)
    {
        if (!Owns(owner) || owner.Scope is not { } scope || owner.Publication is not { } publication
            || !Current(owner, scope, publication) || owner.Commands is not { } commands
            || owner.CommandChange is not { } change) return;
        try
        {
            commands.TryCompleteChange(change);
            foreach (var row in CurrentRows(owner))
            {
                if (!Current(owner, scope, publication) || !ReferenceEquals(owner.CommandChange, change)) return;
                if (!row.Retired && !row.Completed && row.Publication is { } rowPublication)
                {
                    row.Completed = rowPublication.TryComplete();
                    if (row.Completed && !row.Presenter.IsCleanupHeld && !rowPublication.IsCleanupHeld)
                        owner.RetainedRows.Remove(row); // Attached presenter owns its observers and same receiver now.
                }
            }
        }
        catch (Exception failure)
        {
            owner.Scope = null;
            owner.CommandChange = null;
            var cleanup = new PresentationCleanup(failure);
            CloseRows(owner, cleanup);
            Hold(owner);
            cleanup.ThrowIfFailed();
            throw;
        }
    }

    private Control BuildOwnedRow(CalendarOwner owner, object scope, object publication,
        UnifiedAgendaItemViewModel originalRow)
    {
        var presenter = new ExplicitTemplatePresenter();
        if (!Current(owner, scope, publication) || owner.Commands is not { } commands
            || owner.CommandChange is not { } change
            || !owner.Model.Items.Any(row => ReferenceEquals(row, originalRow))) return presenter;
        var parent = owner.Shell is { } shell
            ? PresentationTemplateParent.ForShell(commands, change, owner.Model, shell, PresentationCommandRole.Primary)
            : PresentationTemplateParent.ForHost(commands, change, owner.Model);
        var rowOwner = new RowOwner(presenter);
        owner.RetainedRows.Add(rowOwner); // Strong pending custody before weak registration or receiver acquisition.
        owner.Rows.Add(new WeakReference<RowOwner>(rowOwner));
        // Each live presenter keeps its own RowOwner alive. A clean virtualized detach releases the
        // pending root; held cleanup is promoted to explicit strong custody before it can be forgotten.
        presenter.DetachedFromVisualTree += (_, _) =>
        {
            rowOwner.Retired = true; // Shared presenter retired/closed its receiver before its base detach event.
            if (presenter.IsCleanupHeld || rowOwner.Publication?.IsCleanupHeld == true) RetainHeldRow(owner, rowOwner);
            else owner.RetainedRows.Remove(rowOwner);
        };
        presenter.PropertyChanged += (_, actualChange) =>
        {
            if (actualChange.Property == ExplicitTemplatePresenter.IsCleanupHeldProperty && presenter.IsCleanupHeld)
                RetainHeldRow(owner, rowOwner); // Includes a later base-detach callback failure.
        };
        var receiver = presenter.BeginOwnedTemplate<UnifiedAgendaItemViewModel>(parent);
        rowOwner.Publication = receiver; // Same returned receiver before the original source/factory callback.
        receiver.Build(originalRow, row =>
        {
            var root = new Border(); // Source-closed: no DataContext, binding, or raw command.
            if (!row.OwnView(root)) return;
            root.Classes.Add("AgendaRow");
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("76,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
                ColumnSpacing = 12,
                RowSpacing = 8,
            };
            root.Child = grid;
            var badge = new Border { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
            badge.Classes.Add("Badge");
            badge.Child = BoundText(nameof(UnifiedAgendaItemViewModel.DateLabel), "Caption", TextAlignment.Center);
            grid.Children.Add(badge);
            var details = new StackPanel { Spacing = 3 };
            Grid.SetColumn(details, 1); grid.Children.Add(details);
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 2 };
            heading.Children.Add(BoundText(nameof(UnifiedAgendaItemViewModel.Title), "Body"));
            var amount = new SensitiveTextBlock { TextWrapping = TextWrapping.NoWrap, TextAlignment = TextAlignment.Right };
            amount.Classes.Add("Amount");
            amount.Bind(SensitiveTextBlock.SensitiveTextProperty, new Binding(nameof(UnifiedAgendaItemViewModel.AmountText)));
            amount.Bind(IsVisibleProperty, new Binding(nameof(UnifiedAgendaItemViewModel.HasAmount)));
            Grid.SetColumn(amount, 1); heading.Children.Add(amount); details.Children.Add(heading);
            details.Children.Add(BoundText(nameof(UnifiedAgendaItemViewModel.KindLabel), "Label"));
            details.Children.Add(BoundText(nameof(UnifiedAgendaItemViewModel.Context), "Caption"));
            var overdue = LiteralText("Overdue", "Caption", "AmountNegative");
            overdue.Bind(IsVisibleProperty, new Binding(nameof(UnifiedAgendaItemViewModel.IsOverdue)));
            details.Children.Add(overdue);
            var today = LiteralText("Due today", "Caption", "AmountWarning");
            today.Bind(IsVisibleProperty, new Binding(nameof(UnifiedAgendaItemViewModel.IsDueToday)));
            details.Children.Add(today);
            var actions = new WrapPanel(); Grid.SetColumn(actions, 1); Grid.SetRow(actions, 1); grid.Children.Add(actions);
            var request = RowButton("Agenda.RecordLocally", "Review local agenda confirmation");
            request.Bind(IsVisibleProperty, new Binding(nameof(UnifiedAgendaItemViewModel.IsRequestVisible)));
            actions.Children.Add(request);
            var goal = RowButton("Agenda.ReviewGoal", "Review goal from agenda");
            goal.Bind(IsVisibleProperty, new Binding(nameof(UnifiedAgendaItemViewModel.CanReviewGoal)));
            actions.Children.Add(goal);
            var confirmation = new Border(); confirmation.Classes.Add("AgendaConfirmation");
            confirmation.Bind(IsVisibleProperty, new Binding(nameof(UnifiedAgendaItemViewModel.IsConfirmationVisible)));
            Grid.SetColumn(confirmation, 1); Grid.SetRow(confirmation, 2); grid.Children.Add(confirmation);
            var confirmationBody = new StackPanel { Spacing = 8 }; confirmation.Child = confirmationBody;
            confirmationBody.Children.Add(BoundText(nameof(UnifiedAgendaItemViewModel.ConfirmationText), "Body"));
            var choices = new WrapPanel(); confirmationBody.Children.Add(choices);
            var confirm = RowButton("Agenda.ConfirmLocalRecord", "Confirm local agenda record");
            confirm.Classes.Add("PrimaryButton"); choices.Children.Add(confirm);
            var keep = RowButton("Agenda.KeepPending", "Keep agenda item pending"); choices.Children.Add(keep);
            if (!row.BindButton(request, item => item.RequestConfirmationCommand, _ => null)
                || !row.BindButton(goal, item => item.ReviewGoalCommand, item => item)
                || !row.BindButton(confirm, item => item.ConfirmCommand, item => item)
                || !row.BindButton(keep, item => item.CancelConfirmationCommand, _ => null)) return;
            rowOwner.SetRowVisuals(grid, badge, details, heading, amount, actions, confirmation);
            ApplyRowLayout(rowOwner, Bounds.Width);
            row.PublishDataContext();
        });
        return presenter;
    }

    private static RowOwner[] CurrentRows(CalendarOwner owner)
    {
        var rows = new List<RowOwner>();
        for (var index = 0; index < owner.Rows.Count;)
        {
            if (owner.Rows[index].TryGetTarget(out var row)) { rows.Add(row); index++; }
            else owner.Rows.RemoveAt(index); // Only collected history, never live or held custody.
        }
        foreach (var retained in owner.RetainedRows)
            if (!rows.Contains(retained)) rows.Add(retained);
        return rows.ToArray();
    }

    private void RetainHeldRow(CalendarOwner owner, RowOwner row)
    {
        if (!owner.RetainedRows.Contains(row)) owner.RetainedRows.Add(row);
        var closeCommands = owner.CommandChange is not null;
        owner.Scope = null;
        owner.CommandChange = null;
        Hold(owner); // Refuse all product publication before the shared parent's cleanup callbacks.
        if (closeCommands && owner.Commands is { } commands)
        {
            var cleanup = new PresentationCleanup();
            cleanup.Attempt(() => commands.Close(cleanup));
            cleanup.ThrowIfFailed();
        }
    }

    private static TextBlock BoundText(string path, string style, TextAlignment? alignment = null)
    {
        var text = LiteralText(null, style);
        if (alignment is { } actualAlignment) text.TextAlignment = actualAlignment;
        text.Bind(TextBlock.TextProperty, new Binding(path));
        return text;
    }

    private static TextBlock LiteralText(string? value, params string[] styles)
    {
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
        foreach (var style in styles) text.Classes.Add(style);
        return text;
    }

    private static Button RowButton(string resourceKey, string accessibleName)
    {
        var button = new Button();
        button.Bind(ContentControl.ContentProperty, new DynamicResourceExtension(resourceKey));
        AutomationProperties.SetName(button, accessibleName);
        return button;
    }

    private void Hold(CalendarOwner owner)
    {
        _cleanupHeld = true;
        if (!_heldOwners.Contains(owner)) _heldOwners.Add(owner);
    }

    private void ApplyViewportLayout(double height)
    {
        AgendaControlsScrollViewer.MaxHeight = AdaptiveLayoutPolicy.GetMaximumControlsHeight(
            height, SharedAgenda.AppliedFontScale);
    }

    private void ApplyLayout(double width)
    {
        var compact = !AdaptiveLayoutPolicy.UseMultiColumnContent(width, SharedAgenda.AppliedFontScale);
        AgendaControlGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*") : new ColumnDefinitions("3*,2*");
        AgendaControlGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto") : new RowDefinitions("Auto");
        Grid.SetColumn(AgendaPeriodGrid, 0);
        Grid.SetRow(AgendaPeriodGrid, 0);
        Grid.SetColumn(AgendaNavigationGrid, compact ? 0 : 1);
        Grid.SetRow(AgendaNavigationGrid, compact ? 1 : 0);
        if (_owner is { } owner)
        {
            foreach (var row in CurrentRows(owner))
                ApplyRowLayout(row, width);
        }
    }

    private void ApplyRowLayout(RowOwner rowOwner, double width)
    {
        if (rowOwner.Grid is null || rowOwner.Badge is null || rowOwner.Details is null || rowOwner.Heading is null || rowOwner.Amount is null)
            return;
        var compactRow = width > 0 && width < 520d;
        if (compactRow)
        {
            rowOwner.Grid.ColumnDefinitions = new ColumnDefinitions("*");
            rowOwner.Grid.RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto");
            rowOwner.Grid.ColumnSpacing = 0;
            rowOwner.Grid.RowSpacing = 6;
            rowOwner.Badge.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(rowOwner.Badge, 0);
            Grid.SetRow(rowOwner.Badge, 0);
            Grid.SetColumn(rowOwner.Details, 0);
            Grid.SetRow(rowOwner.Details, 1);
            rowOwner.Heading.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetColumn(rowOwner.Amount, 0);
            Grid.SetRow(rowOwner.Amount, 1);
            rowOwner.Amount.HorizontalAlignment = HorizontalAlignment.Left;
            rowOwner.Amount.TextAlignment = TextAlignment.Left;
            if (rowOwner.Actions is not null)
            {
                Grid.SetColumn(rowOwner.Actions, 0);
                Grid.SetRow(rowOwner.Actions, 2);
            }
            if (rowOwner.Confirmation is not null)
            {
                Grid.SetColumn(rowOwner.Confirmation, 0);
                Grid.SetRow(rowOwner.Confirmation, 3);
            }
        }
        else
        {
            rowOwner.Grid.ColumnDefinitions = new ColumnDefinitions("76,*");
            rowOwner.Grid.RowDefinitions = new RowDefinitions("Auto,Auto,Auto");
            rowOwner.Grid.ColumnSpacing = 12;
            rowOwner.Grid.RowSpacing = 8;
            rowOwner.Badge.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(rowOwner.Badge, 0);
            Grid.SetRow(rowOwner.Badge, 0);
            Grid.SetColumn(rowOwner.Details, 1);
            Grid.SetRow(rowOwner.Details, 0);
            rowOwner.Heading.ColumnDefinitions = new ColumnDefinitions("*,Auto");
            Grid.SetColumn(rowOwner.Amount, 1);
            Grid.SetRow(rowOwner.Amount, 0);
            rowOwner.Amount.HorizontalAlignment = HorizontalAlignment.Right;
            rowOwner.Amount.TextAlignment = TextAlignment.Right;
            if (rowOwner.Actions is not null)
            {
                Grid.SetColumn(rowOwner.Actions, 1);
                Grid.SetRow(rowOwner.Actions, 1);
            }
            if (rowOwner.Confirmation is not null)
            {
                Grid.SetColumn(rowOwner.Confirmation, 1);
                Grid.SetRow(rowOwner.Confirmation, 2);
            }
        }
    }

    private sealed class RowOwner(ExplicitTemplatePresenter presenter)
    {
        public ExplicitTemplatePresenter Presenter { get; } = presenter;
        public PresentationTemplatePublication<UnifiedAgendaItemViewModel>? Publication { get; set; }
        public bool Completed { get; set; } // Only the actual same receiver's TryComplete true return.
        public bool Retired { get; set; } // Actual owned presenter's detach event, never a new grant.
        public Grid? Grid { get; private set; }
        public Border? Badge { get; private set; }
        public StackPanel? Details { get; private set; }
        public Grid? Heading { get; private set; }
        public SensitiveTextBlock? Amount { get; private set; }
        public WrapPanel? Actions { get; private set; }
        public Border? Confirmation { get; private set; }
        public void SetRowVisuals(Grid grid, Border badge, StackPanel details, Grid heading, SensitiveTextBlock amount, WrapPanel actions, Border confirmation)
        {
            Grid = grid;
            Badge = badge;
            Details = details;
            Heading = heading;
            Amount = amount;
            Actions = actions;
            Confirmation = confirmation;
        }
    }

    private sealed class CalendarOwner(UnifiedAgendaViewModel model)
    {
        public UnifiedAgendaViewModel Model { get; } = model;
        public PresentationSubscriptions Subscriptions { get; } = new();
        public PresentationCommandScope? Parent { get; set; }
        public object? ParentChange { get; set; }
        public AdaptiveShell? Shell { get; set; }
        public PresentationCommandScope? Commands { get; set; }
        public object? CommandChange { get; set; }
        public List<WeakReference<RowOwner>> Rows { get; } = [];
        public List<RowOwner> RetainedRows { get; } = []; // Original pending receivers and actual cleanup debt only.
        public object? Scope { get; set; }
        public object? Publication { get; set; }
        public CalendarPresentationSnapshot? Snapshot { get; set; }
        public bool Publishing { get; set; }
        public bool RefreshPending { get; set; }
        public bool Closing { get; set; }
    }
}
