using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Kanakkupilla.Domain.Enums;
using Avalonia.Layout;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.SyntheticUiPreview;

public sealed class SyntheticPreviewWindow : Window
{
    public const string IsolationNotice = "ISOLATED SYNTHETIC UI PREVIEW — MEMORY ONLY — DATA DISCARDED ON EXIT";
    private readonly ContentControl _screen = new() { Name = "SyntheticScreen" };
    private readonly TextBlock _status = new() { Name = "SyntheticStatus", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private Task? _close;
    private bool _allowClose;
    private bool _insideClosing;
    private bool _closeStarted;
    private bool _closeWasCancelled;
    private TaskCompletionSource? _closeCompletion;
    private readonly List<Exception> _closingFailures = [];
    private Exception? _presentationFailure;
    public SyntheticPreviewSession Session { get; }
    public Control? CurrentScreen => _screen.Content as Control;
    public string PreviewStatus => _status.Text ?? string.Empty;
    public Task? ActualCloseTask => _close;
    public bool ClosedObserved { get; private set; }
    public Exception? CloseFailure { get; private set; }

    public SyntheticPreviewWindow(ILocalizationService localization, TimeProvider? clock = null)
    {
        Title = "Kanakkupilla — Synthetic UI Preview (no saved data)";
        Width = 1100; Height = 800; MinWidth = 360; MinHeight = 400;
        var notice = new TextBlock
        {
            Name = "SyntheticIsolationNotice",
            Text = IsolationNotice,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontWeight = Avalonia.Media.FontWeight.Bold
        };
        var instructions = new TextBlock
        {
            Text = "Synthetic INR seed only. Add Expense → Review → Confirm changes memory, never a bank or saved history. Close and reopen to reset. Unsplit Expense only; edit, void, templates, income and transfers are unavailable.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        var header = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children = { notice, instructions, _status }
        };
        DockPanel.SetDock(header, Dock.Top);
        Content = new DockPanel { LastChildFill = true, Children = { header, _screen } };
        Session = new(localization, clock, RetirePresentation);
        Session.Navigation.CurrentViewChanged += ShowScreen;
        Session.Navigation.UnsupportedRoute += ShowUnsupported;
        Opened += (_, _) => Session.Start();
        LayoutUpdated += (_, _) =>
        {
            if (_presentationFailure is not null) return;
            try { ApplyPreviewLimits(); }
            catch (Exception failure)
            {
                _presentationFailure = failure;
                _ = ClosePreviewAsync();
            }
        };
        Closed += (_, _) => ClosedObserved = true; // Actual event, never inferred from Hide/IsVisible.
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Publish ownership before borrowed Closing observers can synchronously reenter.
        var completion = EnsureCloseCompletion();
        if (_insideClosing) { e.Cancel = true; return; }
        _insideClosing = true;
        try
        {
            try { base.OnClosing(e); }
            catch (Exception failure)
            {
                // Do not let a borrowed observer throw past Avalonia's close-finally while work is held.
                _closingFailures.Add(failure);
                e.Cancel = true;
            }
            if (e.Cancel) _closeWasCancelled = true;
        }
        finally
        {
            if (!_allowClose) e.Cancel = true;
            _insideClosing = false;
        }
        if (!_allowClose) StartClose(completion);
    }

    private void ShowScreen(ViewModelBase model)
    {
        _status.Text = string.Empty;
        _screen.Content = model switch
        {
            TransactionListViewModel => new TransactionListView { DataContext = model },
            AddEditTransactionViewModel => new AddEditTransactionView { DataContext = model },
            _ => throw new InvalidOperationException("A non-preview view entered the synthetic window."),
        };
    }
    private void ApplyPreviewLimits()
    {
        // These are the actual original buttons/commands. No replacement ViewModel or command family.
        foreach (var button in _screen.GetVisualDescendants().OfType<Button>())
        {
            var command = button.Command;
            var unsupported = ReferenceEquals(command, Session.Transactions.EditTransactionCommand)
                || ReferenceEquals(command, Session.Transactions.VoidTransactionCommand)
                || ReferenceEquals(command, Session.Expense.SaveTemplateCommand)
                || (ReferenceEquals(command, Session.Expense.SelectTypeCommand)
                    && !Equals(button.CommandParameter, TransactionType.Expense));
            if (!unsupported || !button.IsEnabled) continue;
            button.IsEnabled = false;
            ToolTip.SetTip(button, "Outside this memory-only synthetic preview.");
        }
    }
    private void ShowUnsupported(string message) => _status.Text = message;
    private void RetirePresentation()
    {
        Session.Navigation.CurrentViewChanged -= ShowScreen;
        Session.Navigation.UnsupportedRoute -= ShowUnsupported;
        _screen.IsEnabled = false;
        _screen.Content = null;
    }

    public Task ClosePreviewAsync()
    {
        var completion = EnsureCloseCompletion();
        StartClose(completion);
        return completion.Task;
    }
    private TaskCompletionSource EnsureCloseCompletion()
    {
        if (_closeCompletion is not null) return _closeCompletion;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _closeCompletion = completion;
        _close = completion.Task;
        return completion;
    }
    private void StartClose(TaskCompletionSource completion)
    {
        if (_closeStarted) return;
        _closeStarted = true;
        _ = CloseCoreAsync(completion);
    }
    private async Task CloseCoreAsync(TaskCompletionSource completion)
    {
        var failures = Session.Navigation.LifecycleFailures.ToList();
        if (_presentationFailure is not null) failures.Add(_presentationFailure);
        failures.AddRange(_closingFailures);
        try
        {
            try { await Session.CloseAsync(); }
            catch (Exception cleanup) { failures.Add(cleanup); }
            foreach (var failure in Session.Navigation.LifecycleFailures)
                if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            // Post never calls Close on the original Closing stack, even for synchronous retirement.
            Dispatcher.UIThread.Post(() => FinishClose(completion, failures));
        }
        catch (Exception failure)
        {
            failures.Add(failure);
            FailClose(completion, failures);
        }
    }
    private void FinishClose(TaskCompletionSource completion, List<Exception> failures)
    {
        foreach (var failure in _closingFailures)
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        if (_insideClosing)
            failures.Add(new InvalidOperationException("The original Closing observer is still active; window close was refused."));
        if (_closeWasCancelled && failures.Count == 0)
            failures.Add(new InvalidOperationException("Closing was cancelled; the actual Closed event was not accepted."));
        if (failures.Count == 0)
        {
            _allowClose = true;
            try { Close(); }
            catch (Exception failure) { failures.Add(failure); }
            finally { _allowClose = false; } // Never authorises a later close after cancellation/throw.
            foreach (var failure in _closingFailures)
                if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            if (!ClosedObserved && failures.Count == 0)
                failures.Add(new InvalidOperationException("Window close was cancelled; no actual Closed event was received."));
        }
        if (failures.Count != 0) { FailClose(completion, failures); return; }
        completion.TrySetResult();
    }
    private void FailClose(TaskCompletionSource completion, List<Exception> failures)
    {
        var failure = failures.Count == 1 ? failures[0] : new AggregateException("Synthetic preview failed.", failures);
        CloseFailure = failure;
        try { _status.Text = "Preview retirement/close failed; its original task and Closed outcome are retained."; }
        catch (Exception statusFailure)
        {
            completion.TrySetException(new AggregateException(failure, statusFailure));
            return;
        }
        completion.TrySetException(failure);
    }
}
