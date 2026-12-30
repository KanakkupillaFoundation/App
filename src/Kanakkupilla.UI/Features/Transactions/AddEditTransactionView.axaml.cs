using System.ComponentModel;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class AddEditTransactionView : UserControl
{
    public AddEditTransactionView()
    {
        InitializeComponent();
        _detailsFlyout = FlyoutBase.GetAttachedFlyout(ReviewDetailsButton) as Flyout
            ?? throw new InvalidOperationException("The original local details flyout is unavailable.");
        SizeChanged += OnSizeChanged;
        DataContextChanged += OnDataContextChanged;
        KeepEditingButton.Click += OnKeepEditingClick;
        ReviewDetailsButton.Click += OnReviewDetailsClick;
        ReviewDetailsCloseButton.Click += OnReviewDetailsCloseClick;
    }

    private AddEditTransactionViewModel? _presentation;
    private bool _attached;
    private bool _wasConfirming;
    private long _modeGeneration;
    private LayoutAction? _afterLayout;

    private readonly PresentationSubscriptions _detailsSubscriptions = new();
    private LayoutAction? _detailsOwner;
    private LayoutAction? _detailsOpeningOwner;
    private readonly Flyout _detailsFlyout;
    private LayoutAction? _retiredDetailsOwner;
    private bool _closingDetails;
    private Exception? _detailsCleanupFailure;

    private enum LayoutActionKind { ReviewEntry, KeepAttempt, KeepReturn, DetailsReturn }
    private sealed record LayoutAction(AddEditTransactionViewModel Model,
        PresentationVisitSnapshot Visit, long Generation, LayoutActionKind Kind);

    protected override void OnDetachedFromLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        _noteLogicalDetaching = true;
        DetachPresentation(() => base.OnDetachedFromLogicalTree(e));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _noteLogicalDetaching = false;
        _attached = true;
        try { ObservePresentation(); AttachNoteBudget(); }
        catch (Exception first)
        {
            _noteEpoch = null;
            var cleanup = new PresentationCleanup(first);
            ClearNoteBudget(cleanup);
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure) { _noteFailure ??= failure; throw; }
            throw;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        => DetachPresentation(() => base.OnDetachedFromVisualTree(e));

    private void DetachPresentation(Action baseDetach)
    {
        _attached = false;
        _noteEpoch = null; // Close Note admission before original observation can reenter.
        _noteDirty = true;
        _noteClosing = true;
        var cleanup = new PresentationCleanup();
        try
        {
            cleanup.Attempt(ObservePresentation);
            ClearNoteBudget(cleanup);
            cleanup.Attempt(baseDetach);
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure) { _noteFailure ??= failure; throw; }
        }
        finally { _noteClosing = false; }
    }

    private readonly PresentationSubscriptions _noteSubscriptions = new();
    private object? _noteEpoch;
    private bool _noteUpdating, _noteDirty, _noteClosing, _noteLogicalDetaching;
    private Exception? _noteFailure;

    private void AttachNoteBudget()
    {
        if (_noteClosing || _noteSubscriptions.IsCleanupHeld || _noteFailure is not null)
            throw new InvalidOperationException("The original note layout cleanup remains unresolved.", _noteFailure);
        var epoch = new object();
        _noteEpoch = epoch;
        _noteSubscriptions.Begin();
        if (!_noteSubscriptions.TryAdd(
            () => CaptureScrollViewer.PropertyChanged += OnNoteViewportChanged,
            () => CaptureScrollViewer.PropertyChanged -= OnNoteViewportChanged) ||
            !ReferenceEquals(_noteEpoch, epoch)) return;
        if (!_noteSubscriptions.TryAdd(
            () => ResourcesChanged += OnNoteResourcesChanged,
            () => ResourcesChanged -= OnNoteResourcesChanged) ||
            !ReferenceEquals(_noteEpoch, epoch)) return;
        if (!_noteSubscriptions.TryAdd(
            () => TransactionNoteInput.PropertyChanged += OnNoteMinimumChanged,
            () => TransactionNoteInput.PropertyChanged -= OnNoteMinimumChanged) ||
            !ReferenceEquals(_noteEpoch, epoch)) return;
        UpdateNoteBudget();
    }

    private void OnNoteViewportChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.ViewportProperty) UpdateNoteBudget();
    }

    private void OnNoteResourcesChanged(object? sender, Avalonia.Controls.ResourcesChangedEventArgs e)
    {
        if (_noteLogicalDetaching || !CaptureScrollViewer.IsVisible ||
            !((Avalonia.LogicalTree.ILogical)this).IsAttachedToLogicalTree) return;
        UpdateNoteBudget();
    }

    private void OnNoteMinimumChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!CaptureScrollViewer.IsVisible) return;
        if (e.Property == MinHeightProperty || e.Property == TextBox.FontSizeProperty ||
            e.Property == TextBox.FontFamilyProperty || e.Property == TextBox.LineHeightProperty)
            UpdateNoteBudget();
    }

    private readonly record struct NoteBudgetFacts(object? Epoch, double Viewport, double Scale, double Minimum);

    private NoteBudgetFacts ReadNoteBudgetFacts()
    {
        var scale = this.TryFindResource("App.AppliedFontScale", out var value) && value is double actual
            ? actual : double.NaN;
        return new(_attached && !_noteClosing ? _noteEpoch : null,
            CaptureScrollViewer.Viewport.Height, scale, TransactionNoteInput.MinHeight);
    }

    private static double NoteCap(NoteBudgetFacts facts)
    {
        if (facts.Epoch is null || !double.IsFinite(facts.Viewport) || facts.Viewport <= 0 ||
            !double.IsFinite(facts.Scale) || facts.Scale <= 0 ||
            !double.IsFinite(facts.Minimum) || facts.Minimum < 0) return double.PositiveInfinity;
        var cap = AdaptiveLayoutPolicy.GetMaximumControlsHeight(facts.Viewport, facts.Scale);
        return double.IsFinite(cap) && cap > 0 && cap >= facts.Minimum ? cap : double.PositiveInfinity;
    }

    private void DeferNoteBudget()
    {
        // This is an explicit unknown/deferred cap, not a fabricated viewport or successful fit.
        if (!double.IsPositiveInfinity(TransactionNoteInput.MaxHeight))
            TransactionNoteInput.MaxHeight = double.PositiveInfinity;
    }

    private void UpdateNoteBudget()
    {
        if (_noteUpdating) { _noteDirty = true; return; }
        if (!_attached || _noteClosing || _noteLogicalDetaching || Parent is null ||
            TopLevel.GetTopLevel(this) is null ||
            !((Avalonia.LogicalTree.ILogical)this).IsAttachedToLogicalTree ||
            _noteEpoch is null || _noteFailure is not null) return;
        _noteUpdating = true;
        _noteDirty = false;
        Exception? first = null;
        try
        {
            var facts = ReadNoteBudgetFacts();
            var cap = NoteCap(facts);
            if (TransactionNoteInput.MaxHeight != cap) TransactionNoteInput.MaxHeight = cap;
            // Ordinary property/resource subscribers run synchronously inside that setter.
            if (_noteDirty || ReadNoteBudgetFacts() != facts) DeferNoteBudget();
        }
        catch (Exception error) { first = error; }
        finally
        {
            var cleanup = new PresentationCleanup(first);
            if (first is not null) cleanup.Attempt(DeferNoteBudget);
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure) { _noteFailure ??= failure; throw; }
            finally { _noteUpdating = false; }
        }
    }

    private void ClearNoteBudget(PresentationCleanup cleanup)
    {
        // Original observation/privacy retirement already ran. Every removal is still attempted.
        _noteDirty = true;
        cleanup.Attempt(() => _noteSubscriptions.Clear(cleanup));
        var wasUpdating = _noteUpdating;
        _noteUpdating = true; // A reentrant attach can request an epoch, never commit a finite cap here.
        try { cleanup.Attempt(DeferNoteBudget); }
        finally { _noteUpdating = wasUpdating; }
    }

    private void OnDataContextChanged(object? sender, EventArgs e) => ObservePresentation();

    private void ObservePresentation()
    {
        if ((_detailsOwner ?? _detailsOpeningOwner) is { } activeDetails)
            RetireDetails(activeDetails, restoreFocus: false);
        else if (_retiredDetailsOwner is { } retiredDetails &&
                 (_detailsFlyout?.IsOpen == true || _detailsFlyout?.Popup.IsOpen == true || _detailsSubscriptions.IsCleanupHeld))
            RetireDetails(retiredDetails, restoreFocus: false);
        CancelLayoutAction();
        _modeGeneration++;
        if (_presentation is not null) _presentation.PropertyChanged -= OnPresentationChanged;
        _presentation = _attached ? DataContext as AddEditTransactionViewModel : null;
        _wasConfirming = _presentation?.IsConfirming == true;
        if (_presentation is null) return;
        _presentation.PropertyChanged += OnPresentationChanged;
        if (_wasConfirming && _presentation.TryCapturePresentationVisit(out var visit))
            QueueLayoutAction(new(_presentation, visit, _modeGeneration, LayoutActionKind.ReviewEntry));
    }

    private void OnPresentationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _presentation) || _presentation is not { } model) return;
        if (_detailsOwner is { } details && (!IsCurrentOwner(details) || !model.IsConfirming))
            RetireDetails(details, restoreFocus: false);
        if (e.PropertyName != nameof(AddEditTransactionViewModel.IsConfirming) ||
            _wasConfirming == model.IsConfirming) return;

        // Button raises the unhandled Click before executing the unchanged synchronous command.
        var keep = _afterLayout;
        var returnedFromKeep = _wasConfirming && !model.IsConfirming &&
            keep is { Kind: LayoutActionKind.KeepAttempt } && IsCurrentOwner(keep) &&
            IsOriginalKeepBinding(model) && model.CanReturnToCapture;
        CancelLayoutAction();
        _modeGeneration++;
        _wasConfirming = model.IsConfirming;
        if (_wasConfirming && model.TryCapturePresentationVisit(out var visit))
            QueueLayoutAction(new(model, visit, _modeGeneration, LayoutActionKind.ReviewEntry));
        else if (returnedFromKeep)
            QueueLayoutAction(new(model, keep!.Visit, _modeGeneration, LayoutActionKind.KeepReturn));
    }

    private bool IsOriginalKeepBinding(AddEditTransactionViewModel model)
        => ReferenceEquals(KeepEditingButton.Command, model.KeepEditingCommand) &&
            KeepEditingButton.CommandParameter is null;

    private void OnKeepEditingClick(object? sender, RoutedEventArgs e)
    {
        if (e.Handled || !ReferenceEquals(sender, KeepEditingButton) ||
            !ReferenceEquals(e.Source, KeepEditingButton) || _presentation is not { } model ||
            !model.IsConfirming || !_wasConfirming || !model.CanReturnToCapture ||
            !IsOriginalKeepBinding(model) || !KeepEditingButton.IsEffectivelyEnabled ||
            !model.TryCapturePresentationVisit(out var visit)) return;

        QueueLayoutAction(new(model, visit, _modeGeneration, LayoutActionKind.KeepAttempt));
        // No command execution/replacement and no Handled write. A refused/no-transition attempt
        // expires at the next owned layout rather than authorizing a later unrelated false mode.
    }

    private void QueueLayoutAction(LayoutAction action)
    {
        CancelLayoutAction();
        _afterLayout = action;
        LayoutUpdated += OnPresentationLayoutUpdated;
        InvalidateArrange();
    }

    private void CancelLayoutAction()
    {
        LayoutUpdated -= OnPresentationLayoutUpdated;
        _afterLayout = null;
    }

    private bool IsCurrentOwner(LayoutAction action)
        => _attached && IsEffectivelyVisible && ReferenceEquals(DataContext, action.Model) &&
            ReferenceEquals(_presentation, action.Model) && action.Generation == _modeGeneration &&
            action.Model.IsCurrentPresentationVisit(action.Visit);

    private bool IsCurrentMode(LayoutAction action)
        => IsCurrentOwner(action) && action.Model.IsConfirming ==
            (action.Kind is LayoutActionKind.ReviewEntry or LayoutActionKind.DetailsReturn);

    private void OnPresentationLayoutUpdated(object? sender, EventArgs e)
    {
        var action = _afterLayout;
        CancelLayoutAction(); // Release this action before focus can synchronously reenter.
        if (action is null || action.Kind == LayoutActionKind.KeepAttempt || !IsCurrentMode(action)) return;
        if (action.Kind == LayoutActionKind.ReviewEntry)
        {
            ReviewHeading.Focus();
            if (!IsCurrentMode(action)) return;
            ReviewScrollViewer.ScrollToHome();
            if (!IsCurrentMode(action)) return;
            ReviewScrollViewer.UpdateLayout();
            if (!IsCurrentMode(action)) return;
        }
        else if (action.Kind == LayoutActionKind.DetailsReturn)
        {
            if (_detailsOwner is not null || _detailsOpeningOwner is not null || _retiredDetailsOwner is not null) return;
            if (!ReviewDetailsButton.IsEffectivelyVisible || !ReviewDetailsButton.IsEffectivelyEnabled) return;
            var focused = ReviewDetailsButton.Focus();
            if (!focused || !IsCurrentMode(action)) return;
        }
        else
        {
            // This dock button is outside both scrollers, so focus cannot restore/change capture Offset.
            ReviewButton.Focus();
            if (!IsCurrentMode(action)) return;
        }
    }

    private bool IsCurrentDetails(LayoutAction owner)
        => !_closingDetails && ReferenceEquals(_detailsOwner, owner) && IsCurrentOwner(owner) &&
            owner.Model.IsConfirming && ReferenceEquals(FlyoutBase.GetAttachedFlyout(ReviewDetailsButton), _detailsFlyout) &&
            ReviewDetailsButton.IsEffectivelyVisible &&
            ReviewDetailsButton.IsEffectivelyEnabled;

    private void OnReviewDetailsClick(object? sender, RoutedEventArgs e)
    {
        if (e.Handled || !ReferenceEquals(sender, ReviewDetailsButton) ||
            !ReferenceEquals(e.Source, ReviewDetailsButton) || _detailsOwner is not null ||
            _detailsOpeningOwner is not null || _retiredDetailsOwner is not null || _closingDetails ||
            _detailsCleanupFailure is not null || _detailsSubscriptions.IsCleanupHeld ||
            _presentation is not { IsConfirming: true } model ||
            !model.TryCapturePresentationVisit(out var visit)) return;
        var owner = new LayoutAction(model, visit, _modeGeneration, LayoutActionKind.DetailsReturn);
        if (!IsCurrentOwner(owner) || !ReviewDetailsButton.IsEffectivelyVisible ||
            !ReviewDetailsButton.IsEffectivelyEnabled) return;
        _detailsOwner = owner;
        _detailsOpeningOwner = owner; // Refuse replacement until this original opening/Focus call fully returns.
        try
        {
            CancelLayoutAction(); // Review-entry focus must not steal focus from the local disclosure.
            if (!IsCurrentDetails(owner)) { RetireDetails(owner, false); return; }
            ReviewDetailsContent.DataContext = model;
            if (!IsCurrentDetails(owner)) { RetireDetails(owner, false); return; }
            _detailsSubscriptions.Begin();
            CancellationTokenRegistration registration = default;
            if (!_detailsSubscriptions.TryAdd(
                () => registration = visit.Token.Register(() => RetireCanceledDetails(owner)),
                () => registration.Dispose()) || !IsCurrentDetails(owner))
            { RetireDetails(owner, false); return; }
            if (!ConfigureDetailsPopup(owner)) { RetireDetails(owner, false); return; }
            _detailsFlyout.ShowAt(ReviewDetailsButton);
            if (!IsCurrentDetails(owner)) { RetireDetails(owner, false); return; }
            if (!_detailsFlyout.IsOpen || !_detailsFlyout.Popup.IsOpen)
                throw new InvalidOperationException("The local details presentation did not open.");
            if (!IsCurrentDetails(owner)) { RetireDetails(owner, false); return; }
            var focused = ReviewDetailsCloseButton.Focus();
            if (!focused || !IsCurrentDetails(owner)) { RetireDetails(owner, false); return; }
        }
        catch (Exception first) { RetireDetails(owner, false, first); throw; }
        finally
        {
            if (ReferenceEquals(_detailsOpeningOwner, owner)) _detailsOpeningOwner = null;
            ReleaseSettledDetailsOwner(owner);
        }
    }

    private bool ConfigureDetailsPopup(LayoutAction owner)
    {
        if (!IsCurrentDetails(owner) || !double.IsFinite(Bounds.Width) || !double.IsFinite(Bounds.Height) ||
            Bounds.Width <= 32 || Bounds.Height <= 32) return false;
        var popup = _detailsFlyout.Popup;
        if (!IsCurrentDetails(owner)) return false;
        popup.ShouldUseOverlayLayer = true;
        if (!IsCurrentDetails(owner)) return false;
        ReviewDetailsScrollViewer.MaxWidth = Math.Min(480, Bounds.Width - 32);
        if (!IsCurrentDetails(owner)) return false;
        ReviewDetailsScrollViewer.MaxHeight = Bounds.Height - 32;
        return IsCurrentDetails(owner);
    }

    private void RetireCanceledDetails(LayoutAction owner)
    {
        // Original visit cancellation closes admission immediately through IsCurrentOwner.
        // This post only marshals the same finite presentation's hide to the UI thread.
        if (!Dispatcher.UIThread.CheckAccess())
        { Dispatcher.UIThread.Post(() => RetireCanceledDetails(owner)); return; }
        RetireDetails(owner, restoreFocus: false);
    }

    private void OnReviewDetailsCloseClick(object? sender, RoutedEventArgs e)
    {
        if (e.Handled || !ReferenceEquals(sender, ReviewDetailsCloseButton) ||
            !ReferenceEquals(e.Source, ReviewDetailsCloseButton) ||
            _detailsOwner is not { } owner || !IsCurrentDetails(owner)) return;
        RetireDetails(owner, restoreFocus: true);
    }

    private void OnReviewDetailsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || _detailsOwner is not { } owner ||
            !IsCurrentDetails(owner)) return;
        RetireDetails(owner, restoreFocus: true);
        e.Handled = true;
    }

    private void OnReviewDetailsClosed(object? sender, EventArgs e)
    {
        if (!_closingDetails && _detailsCleanupFailure is null && ReferenceEquals(sender, _detailsFlyout) &&
            (_detailsOwner ?? _detailsOpeningOwner) is { } owner)
            RetireDetails(owner, restoreFocus: false);
    }

    private void ReleaseSettledDetailsOwner(LayoutAction owner)
    {
        if (!ReferenceEquals(_detailsOpeningOwner, owner) && ReferenceEquals(_retiredDetailsOwner, owner) &&
            _detailsCleanupFailure is null && !_detailsSubscriptions.IsCleanupHeld)
            _retiredDetailsOwner = null;
    }

    private void RetireDetails(LayoutAction owner, bool restoreFocus, Exception? first = null)
    {
        // A stale original continuation never touches the content, popup or registration of a replacement.
        if (_detailsOwner is not null && !ReferenceEquals(_detailsOwner, owner) ||
            !ReferenceEquals(_detailsOwner, owner) && !ReferenceEquals(_detailsOpeningOwner, owner) &&
            !ReferenceEquals(_retiredDetailsOwner, owner))
        {
            if (first is not null) ExceptionDispatchInfo.Capture(first).Throw();
            return;
        }
        if (_detailsCleanupFailure is { } held)
        {
            // Ordinary retirement preserves the original held graph without retrying uncertain cleanup.
            ExceptionDispatchInfo.Capture(first ?? held).Throw();
            return;
        }
        _detailsOwner = null; // Retire before DataContext, Hide, removal or focus can reenter.
        _retiredDetailsOwner ??= owner;
        if (_closingDetails)
        {
            if (first is not null) ExceptionDispatchInfo.Capture(first).Throw();
            return;
        }
        var cleanup = new PresentationCleanup(first);
        var initialFailures = cleanup.FailureCount;
        _closingDetails = true;
        try
        {
            cleanup.Attempt(() => ReviewDetailsContent.DataContext = null);
            cleanup.Attempt(() => _detailsFlyout?.Hide());
            if (!restoreFocus && ReviewDetailsButton.IsFocused)
                cleanup.Attempt(() => TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null));
            cleanup.Attempt(() =>
            {
                if (_detailsFlyout?.IsOpen == true || _detailsFlyout?.Popup.IsOpen == true)
                    throw new InvalidOperationException("Local details cleanup did not close its original popup.");
            });
            cleanup.Attempt(() => _detailsSubscriptions.Clear(cleanup));
            // Successful cleanup releases settled ownership before propagating an original FIRST.
            // An in-flight opening retains custody until its outer finally actually returns.
            if (cleanup.FailureCount == initialFailures) ReleaseSettledDetailsOwner(owner);
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure)
            {
                if (cleanup.FailureCount > initialFailures) _detailsCleanupFailure = failure;
                throw;
            }
        }
        finally { _closingDetails = false; }
        if (restoreFocus && IsCurrentOwner(owner) && owner.Model.IsConfirming)
            QueueLayoutAction(owner);
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ApplyLayout(e.NewSize.Width);
        if (_detailsOwner is { } owner && !ConfigureDetailsPopup(owner)) RetireDetails(owner, false);
    }

    private void ApplyLayout(double availableWidth)
    {
        var compact = AdaptiveLayoutPolicy.GetContentLayout(availableWidth) == AppContentLayout.Compact;
        CaptureGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,*");
        CaptureGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        CaptureGrid.ColumnSpacing = compact ? 0 : 24;
        CaptureGrid.RowSpacing = compact ? 16 : 0;

        Position(CapturePrimaryPanel, 0, 0);
        Position(CaptureDetailsPanel, compact ? 0 : 1, compact ? 1 : 0);

        ConfigureActionGrid(ActionGrid, compact);
        ConfigureActionGrid(ConfirmationActionGrid, compact);
        Position(ReviewButton, compact ? 0 : 1, 0);
        Position(CancelButton, 0, compact ? 1 : 0);
        Position(ConfirmButton, 0, 0);
        Position(KeepEditingButton, compact ? 0 : 1, compact ? 1 : 0);
        ReviewButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        CancelButton.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    private static void ConfigureActionGrid(Grid grid, bool compact)
    {
        grid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,*");
        grid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
    }

    private static void Position(Control control, int column, int row)
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
    }
}
