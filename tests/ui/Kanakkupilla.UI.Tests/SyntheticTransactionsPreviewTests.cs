using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.SyntheticUiPreview;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SyntheticTransactionsPreviewTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(390, 844, 1)]
    [InlineData(1200, 820, 1)]
    [InlineData(390, 844, 2.5)]
    public Task NoteRoleUsesOriginalViewportAndContextBudget(double width, double height, double scale)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            var app = Avalonia.Application.Current!;
            var resources = FontScaleService.BaseSizes.Keys.Append("App.AppliedFontScale").Select(key =>
            {
                var present = app.Resources.TryGetValue(key, out var value);
                return (Key: key, Present: present, Value: value);
            }).ToArray();
            var note = view.FindControl<TextBox>("TransactionNoteInput")!;
            var oldFont = Avalonia.Diagnostics.AvaloniaObjectExtensions.GetDiagnostic(note, TextBox.FontSizeProperty);
            var fonts = new FontScaleService(new NoteAccessibility(scale));
            IDisposable? fontBinding = null; bool clearTestFont = false;
            Exception? observation = null;
            try
            {
                Assert.NotEqual(Avalonia.Data.BindingPriority.LocalValue, oldFont.Priority);
                clearTestFont = true;
                // Explicit managed large-text stress on this real Note; no new production font binding is implied.
                fontBinding = note.Bind(TextBox.FontSizeProperty,
                    new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("InnvtFontBody"));
                fonts.Initialize();
                model.IsAdvancedExpanded = true; model.Note = "  original\r\nnote  ";
                ArrangeNoteWindow(window, width, height);
                Assert.Equal(scale, fonts.CurrentScale);
                Assert.Equal(Math.Round(16 * scale, 1), Assert.IsType<double>(app.Resources["InnvtFontBody"]));
                Assert.Equal(Math.Round(16 * scale, 1), note.FontSize); // Real 40px Note at scale2.5, not only budgetscale.
                Assert.Equal(width == 1200 ? 2 : 1, view.FindControl<Grid>("CaptureGrid")!.ColumnDefinitions.Count);
                var capture = view.FindControl<ScrollViewer>("CaptureScrollViewer")!;
                Assert.Contains("innvt-multiline", note.Classes);
                Assert.Equal(0, note.MinLines); Assert.Equal(4, note.MaxLines);
                Assert.True(double.IsNaN(note.Height)); Assert.Equal(500, note.MaxLength);
                Assert.True(note.AcceptsReturn); Assert.False(note.AcceptsTab);
                Assert.Equal(Avalonia.Media.TextWrapping.Wrap, note.TextWrapping);
                Assert.False(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(note)));
                Assert.Equal(model.Note, note.Text);
                Assert.True(double.IsFinite(capture.Viewport.Height) && capture.Viewport.Height >= 0);
                if (scale == 1) Assert.True(capture.Viewport.Height > 0);
                var budget = AdaptiveLayoutPolicy.GetMaximumControlsHeight(capture.Viewport.Height, scale);
                if (capture.Viewport.Height > 0 && double.IsFinite(budget) && budget >= note.MinHeight)
                    Assert.Equal(budget, note.MaxHeight);
                else Assert.True(double.IsPositiveInfinity(note.MaxHeight)); // Scaled preview header may exhaust room: defer.
                Assert.Same(model.SaveCommand, view.FindControl<Button>("ReviewButton")!.Command);
                Assert.Same(model.CancelCommand, view.FindControl<Button>("CancelButton")!.Command);
                Assert.False(view.FindControl<Button>("ConfirmButton")!.IsDefault);
                Assert.Equal("  original\r\nnote  ", model.CaptureRawRecoveryInput().Note);
                await Task.CompletedTask;
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                var cleanup = new Innvt.Framework.Avalonia.Presentation.PresentationCleanup(observation);
                cleanup.Attempt(fonts.Dispose);
                cleanup.Attempt(() => fontBinding?.Dispose());
                if (clearTestFont) cleanup.Attempt(() => note.ClearValue(TextBox.FontSizeProperty));
                foreach (var saved in resources)
                    cleanup.Attempt(() =>
                    {
                        if (saved.Present) app.Resources[saved.Key] = saved.Value;
                        else app.Resources.Remove(saved.Key);
                    });
                if (clearTestFont) cleanup.Attempt(() =>
                {
                    var restored = Avalonia.Diagnostics.AvaloniaObjectExtensions.GetDiagnostic(note, TextBox.FontSizeProperty);
                    Assert.Equal(oldFont.Priority, restored.Priority);
                    Assert.Equal(oldFont.Value, restored.Value); // Original local absence/binding priority and resolved value restored.
                });
                cleanup.ThrowIfFailed();
            }
        }));

    [Fact]
    public Task NoteUnarrangedAndBelowMinimumDeferWithoutFabricatedHeight()
        => OnUiAsync(() => WithEditorAsync(async (window, original, model, originals) =>
        {
            var replacement = new AddEditTransactionView { DataContext = model };
            var note = replacement.FindControl<TextBox>("TransactionNoteInput")!;
            var capture = replacement.FindControl<ScrollViewer>("CaptureScrollViewer")!;
            Assert.Equal(0, capture.Viewport.Height);
            Assert.True(double.IsPositiveInfinity(note.MaxHeight));
            var screen = window.GetVisualDescendants().OfType<ContentControl>()
                .Single(control => control.Name == "SyntheticScreen");
            try
            {
                screen.Content = replacement;
                window.UpdateLayout();
                Assert.True(capture.Viewport.Height > 0);
                note.MinHeight = capture.Viewport.Height * 2; // Actual public property; no fabricated readonly viewport.
                Assert.True(double.IsPositiveInfinity(note.MaxHeight));
                Assert.Equal(capture.Viewport.Height * 2, note.MinHeight);
                model.Note = "retained while fit is deferred";
                Assert.Equal(model.Note, model.CaptureRawRecoveryInput().Note);
                screen.Content = null;
                Assert.True(double.IsPositiveInfinity(note.MaxHeight));
                note.ClearValue(Control.MinHeightProperty);
                screen.Content = replacement; window.UpdateLayout();
                Assert.Same(model, replacement.DataContext);
                Assert.Equal("retained while fit is deferred", model.Note);
                await Task.CompletedTask;
            }
            finally
            {
                note.ClearValue(Control.MinHeightProperty);
                screen.Content = original;
            }
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteSynchronousCapCallbackDefersLatestMinimumOrResourceWithoutAnotherEvent(bool resource)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            var app = Avalonia.Application.Current!;
            var hadScale = app.Resources.TryGetValue("App.AppliedFontScale", out var oldScale);
            var note = view.FindControl<TextBox>("TransactionNoteInput")!;
            bool observed = false;
            void ChangeLatest(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property != Control.MaxHeightProperty || observed || !double.IsFinite(note.MaxHeight)) return;
                observed = true;
                if (resource) app.Resources["App.AppliedFontScale"] = 1.4;
                else note.MinHeight = note.MaxHeight + 1;
            }
            try
            {
                app.Resources["App.AppliedFontScale"] = 1.0;
                ArrangeNoteWindow(window, 390, 1600);
                Assert.True(view.FindControl<ScrollViewer>("CaptureScrollViewer")!.Viewport.Height > 600);
                note.PropertyChanged += ChangeLatest;
                app.Resources["App.AppliedFontScale"] = 1.1; // Actual synchronous resource -> cap -> watched callback.
                Assert.True(observed);
                Assert.True(double.IsPositiveInfinity(note.MaxHeight)); // BEFORE any next layout/event/job.
                Assert.False(model.IsConfirming); Assert.False(model.IsSaving);
                await Task.CompletedTask;
            }
            finally
            {
                note.PropertyChanged -= ChangeLatest;
                note.ClearValue(Control.MinHeightProperty);
                if (hadScale) app.Resources["App.AppliedFontScale"] = oldScale;
                else app.Resources.Remove("App.AppliedFontScale");
            }
        }));

    [Fact]
    public Task NoteSameViewReattachmentDuringCapCannotAdmitAnOldFiniteBudget()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            var app = Avalonia.Application.Current!;
            var hadScale = app.Resources.TryGetValue("App.AppliedFontScale", out var oldScale);
            var note = view.FindControl<TextBox>("TransactionNoteInput")!;
            var screen = window.GetVisualDescendants().OfType<ContentControl>()
                .Single(control => control.Name == "SyntheticScreen");
            bool reentered = false; int finiteWrites = 0;
            void Reattach(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property != Control.MaxHeightProperty || !double.IsFinite(note.MaxHeight)) return;
                finiteWrites++;
                if (reentered) return;
                reentered = true;
                screen.Content = null;
                screen.Content = view;
            }
            try
            {
                app.Resources["App.AppliedFontScale"] = 1.0;
                ArrangeNoteWindow(window, 390, 1600);
                note.PropertyChanged += Reattach;
                app.Resources["App.AppliedFontScale"] = 1.1;
                Assert.True(reentered); Assert.Equal(1, finiteWrites);
                Assert.True(double.IsPositiveInfinity(note.MaxHeight)); // Current epoch is explicitly deferred now.
                Assert.Same(model, view.DataContext);
                var before = finiteWrites;
                app.Resources["App.AppliedFontScale"] = 1.2; // A genuine later input may admit a new cap.
                Assert.Equal(before + 1, finiteWrites);
                Assert.True(double.IsFinite(note.MaxHeight));
                Assert.Same(model.SaveCommand, view.FindControl<Button>("ReviewButton")!.Command);
                await Task.CompletedTask;
            }
            finally
            {
                note.PropertyChanged -= Reattach;
                if (hadScale) app.Resources["App.AppliedFontScale"] = oldScale;
                else app.Resources.Remove("App.AppliedFontScale");
            }
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteActualCallbackFailuresKeepOriginalFirstAndAlwaysAttemptDeferredCleanup(bool privacyFirst)
        => OnUiAsync(async () =>
        {
            var window = new SyntheticPreviewWindow(Localization());
            var originals = new List<Task?>(); var verified = new HashSet<Task>();
            Exception? observation = null;
            var app = Avalonia.Application.Current!;
            var hadScale = app.Resources.TryGetValue("App.AppliedFontScale", out var oldScale);
            TextBox? note = null; StackPanel? content = null;
            var first = new InvalidOperationException("original note or privacy property callback");
            var later = new InvalidOperationException("original note deferred-clear callback");
            bool firstRaised = false, laterRaised = false;
            void NoteFailure(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property != Control.MaxHeightProperty || note is null) return;
                if (!privacyFirst && !firstRaised && double.IsFinite(note.MaxHeight))
                { firstRaised = true; throw first; }
                if (firstRaised && !laterRaised && double.IsPositiveInfinity(note.MaxHeight))
                { laterRaised = true; throw later; }
            }
            void PrivacyFailure(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property == Control.DataContextProperty && content?.DataContext is null && !firstRaised)
                { firstRaised = true; throw first; }
            }
            try
            {
                window.Show(); window.UpdateLayout();
                window.Session.Transactions.AddTransactionCommand.Execute(null); window.UpdateLayout();
                var view = Assert.IsType<AddEditTransactionView>(window.CurrentScreen);
                var model = window.Session.Expense;
                note = view.FindControl<TextBox>("TransactionNoteInput")!;
                content = view.FindControl<StackPanel>("ReviewDetailsContent")!;
                var screen = window.GetVisualDescendants().OfType<ContentControl>()
                    .Single(control => control.Name == "SyntheticScreen");
                app.Resources["App.AppliedFontScale"] = 1.0;
                ArrangeNoteWindow(window, 390, 1600);
                if (privacyFirst)
                {
                    model.AmountText = "100";
                    await ReviewAsync(model, originals); window.UpdateLayout();
                    ClickOriginalButton(window, view.FindControl<Button>("ReviewDetailsButton")!); window.UpdateLayout();
                    Assert.Same(model, content.DataContext);
                    note.MaxHeight = 80; // Real finite local state before the actual detach clear below.
                    content.PropertyChanged += PrivacyFailure;
                }
                note.PropertyChanged += NoteFailure;
                var actual = Record.Exception(() =>
                {
                    if (privacyFirst) screen.Content = null;
                    else app.Resources["App.AppliedFontScale"] = 1.1;
                });
                var aggregate = Assert.IsType<AggregateException>(actual);
                Assert.Same(first, aggregate.InnerExceptions[0]); Assert.Same(later, aggregate.InnerExceptions[1]);
                Assert.Equal(2, aggregate.InnerExceptions.Count);
                Assert.True(firstRaised); Assert.True(laterRaised);
                if (privacyFirst) Assert.Null(content.DataContext); // Original privacy setter preceded Note clear.
                // Set occurred before a callback threw; this is NOT a successful-cleanup/fit receipt.
                Assert.True(double.IsPositiveInfinity(note.MaxHeight));
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                if (note is not null) note.PropertyChanged -= NoteFailure;
                if (content is not null) content.PropertyChanged -= PrivacyFailure;
                if (hadScale) app.Resources["App.AppliedFontScale"] = oldScale;
                else app.Resources.Remove("App.AppliedFontScale");
                var close = window.ClosePreviewAsync(); originals.Add(close);
                var closeFailure = await Record.ExceptionAsync(() => close);
                if (closeFailure is not null && observation is null)
                {
                    var errors = closeFailure is AggregateException many
                        ? many.Flatten().InnerExceptions.ToArray() : new[] { closeFailure };
                    try
                    {
                        Assert.Contains(errors, error => ReferenceEquals(error, first) || ReferenceEquals(error, later));
                        Assert.All(errors, error => Assert.True(ReferenceEquals(error, first) || ReferenceEquals(error, later)));
                        verified.Add(close); // Exact retained callback debt, not a successful physical close.
                    }
                    catch (Exception failure) { observation = failure; }
                }
                await OriginalUiTaskSettlement.JoinAsync(observation, originals, verified);
            }
        });

    private static void ArrangeNoteWindow(SyntheticPreviewWindow window, double width, double height)
    {
        window.Width = width; window.Height = height;
        window.UpdateLayout();
        // Actual Headless client resize is posted at Send; arrangement alone can retain the previous client size.
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
        window.UpdateLayout();
        Assert.Equal(width, window.ClientSize.Width);
        Assert.Equal(height, window.ClientSize.Height);
    }

    private sealed class NoteAccessibility(double scale) : Kanakkupilla.Application.Interfaces.Platform.IAccessibilityService
    {
        public double FontScale => scale;
        public event Action<double>? FontScaleChanged { add { } remove { } }
    }

    [Fact]
    public Task OriginalViewsRenderWithPermanentMemoryOnlyLabelAndUnsupportedButtonsDisabled()
        => OnUiAsync(() => WithWindowAsync(async window =>
        {
            Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == SyntheticPreviewWindow.IsolationNotice);
            var view = Assert.IsType<TransactionListView>(window.CurrentScreen);
            Assert.Same(window.Session.Transactions, view.DataContext);
            Assert.Single(Assert.Single(window.Session.Transactions.TransactionGroups).Transactions);
            var unsupported = view.GetVisualDescendants().OfType<Button>().Where(button =>
                ReferenceEquals(button.Command, window.Session.Transactions.EditTransactionCommand)
                || ReferenceEquals(button.Command, window.Session.Transactions.VoidTransactionCommand)).ToArray();
            Assert.NotEmpty(unsupported);
            Assert.All(unsupported, button => Assert.False(button.IsEnabled));
            await Task.CompletedTask;
        }));

    [Fact]
    public Task ActualReviewThenExplicitConfirmChangesOnlyMemoryAndReturnsToOriginalList()
        => OnUiAsync(() => WithWindowAsync(async window =>
        {
            var session = window.Session;
            session.Transactions.AddTransactionCommand.Execute(null);
            window.UpdateLayout();
            var view = Assert.IsType<AddEditTransactionView>(window.CurrentScreen);
            Assert.Same(session.Expense, view.DataContext);
            Assert.Same(session.Expense.SaveCommand, view.FindControl<Button>("ReviewButton")!.Command);
            session.Expense.AmountText = "25.50";
            session.Expense.Note = "Synthetic manual Expense";
            var before = session.Finance.Snapshot();
            var review = session.Expense.SaveCommand.ExecuteAsync(null);
            await review;
            Assert.True(session.Expense.IsConfirming);
            Assert.Equal(before, session.Finance.Snapshot());
            var confirm = session.Expense.ConfirmSaveCommand.ExecuteAsync(null);
            await confirm;
            Assert.Same(session.Transactions, session.Navigation.CurrentView);
            Assert.IsType<TransactionListView>(window.CurrentScreen);
            Assert.Equal(2, session.Finance.Snapshot().Count);
            Assert.Contains(session.Finance.Snapshot(), row => row.Amount == 25.50m && row.Note == "Synthetic manual Expense");
            Assert.Equal(2, session.Transactions.TransactionGroups.SelectMany(group => group.Transactions).Count());
            Assert.All(new[] { session.Expense.ConfirmationTypeText, session.Expense.ConfirmationAccountText,
                session.Expense.ConfirmationCategoryText, session.Expense.ConfirmationDateText }, value => Assert.Empty(value));
        }));

    [Fact]
    public Task ReviewCentersWhenFittingAndOriginalKeepPreservesCaptureContext()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            var capture = view.FindControl<ScrollViewer>("CaptureScrollViewer")!;
            var review = view.FindControl<ScrollViewer>("ReviewScrollViewer")!;
            var card = view.FindControl<Border>("ConfirmationCard")!;
            var heading = view.FindControl<TextBlock>("ReviewHeading")!;
            var keep = view.FindControl<Button>("KeepEditingButton")!;
            model.IsAdvancedExpanded = true;
            model.AmountText = "100";
            model.Note = "Retained original capture input";
            window.UpdateLayout();
            capture.Offset = new Vector(0, 160);
            window.UpdateLayout();
            var offset = capture.Offset;
            Assert.True(offset.Y > 0);
            var seed = window.Session.Finance.Snapshot();
            await ReviewAsync(model, originals);
            model.StatusText = "Review status remains scrollable";
            window.UpdateLayout();

            Assert.True(review.IsVisible);
            Assert.False(capture.IsVisible);
            Assert.True(heading.IsFocused);
            Assert.False(heading.IsTabStop);
            Assert.False(view.FindControl<Button>("ConfirmButton")!.IsDefault);
            Assert.Equal(0, review.Offset.Y);
            var group = view.FindControl<Grid>("ReviewPageGrid")!;
            Assert.True(group.Bounds.Height < review.Viewport.Height);
            var center = group.TranslatePoint(new Point(0, group.Bounds.Height / 2), review);
            Assert.True(center.HasValue);
            Assert.InRange(center.Value.Y, review.Viewport.Height / 2 - 2, review.Viewport.Height / 2 + 2);
            Assert.Contains(review, card.GetVisualAncestors());
            Assert.DoesNotContain(capture, card.GetVisualAncestors());
            var confirm = view.FindControl<Button>("ConfirmButton")!;
            Assert.Contains(card, confirm.GetVisualAncestors());
            Assert.Contains(card, keep.GetVisualAncestors());
            Assert.Same(model.ConfirmSaveCommand, confirm.Command);
            Assert.Null(confirm.CommandParameter);
            Assert.True(confirm.Bounds.Height >= 48);
            Assert.True(keep.Bounds.Height >= 48);
            Assert.False(view.FindControl<Grid>("ActionGrid")!.IsEffectivelyVisible);
            Assert.Equal("Expense", model.ConfirmationTypeText);
            Assert.Equal(model.SelectedAccount!.Label, model.ConfirmationAccountText);
            Assert.Equal($"{model.TransactionDate:dd MMM yyyy}", model.ConfirmationDateText);
            Assert.Equal(model.ConfirmationTypeText, view.FindControl<TextBlock>("ReviewTypeValue")!.Text);
            Assert.Equal(model.ConfirmationAccountText, view.FindControl<TextBlock>("ReviewAccountValue")!.Text);
            Assert.Equal(model.ConfirmationCategoryText, view.FindControl<TextBlock>("ReviewCategoryValue")!.Text);
            Assert.Equal(model.ConfirmationDateText, view.FindControl<TextBlock>("ReviewDateValue")!.Text);
            Assert.Equal(model.StatusText, view.FindControl<TextBlock>("ReviewStatusText")!.Text);
            Assert.Same(model.KeepEditingCommand, keep.Command);
            Assert.Null(keep.CommandParameter);
            ClickOriginalButton(window, keep);
            Assert.False(model.IsConfirming); // Actual Button command ran, not RaiseEvent(Click) alone.
            window.UpdateLayout();
            Assert.True(view.FindControl<Button>("ReviewButton")!.IsFocused);
            Assert.Equal(offset, capture.Offset);
            Assert.Equal("100", model.AmountText);
            Assert.Equal("Retained original capture input", model.Note);
            Assert.Equal(seed, window.Session.Finance.Snapshot());
        }));

    [Fact]
    public Task TallReviewStartsAtTopAndReentryResetsOnlyReviewScroller()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            var capture = view.FindControl<ScrollViewer>("CaptureScrollViewer")!;
            var review = view.FindControl<ScrollViewer>("ReviewScrollViewer")!;
            var keep = view.FindControl<Button>("KeepEditingButton")!;
            model.AmountText = "100";
            ArrangeNoteWindow(window, window.Width, window.MinHeight); // Actual supported 400px preview minimum, not artificial card content.
            var account = model.SelectedAccount!;
            var accountLabel = "Daily Savings - Household living costs and planned monthly commitments - Savings";
            var preparedAccount = account with { Label = accountLabel };
            model.AccountChoices[model.AccountChoices.IndexOf(account)] = preparedAccount;
            model.SelectedAccount = preparedAccount;
            window.UpdateLayout();
            capture.Offset = new Vector(0, 120);
            window.UpdateLayout();
            var captureOffset = capture.Offset;
            Assert.True(captureOffset.Y > 0);
            for (var entry = 0; entry < 2; entry++)
            {
                await ReviewAsync(model, originals);
                Assert.Equal(accountLabel, model.ConfirmationAccountText);
                Assert.Contains(accountLabel, model.ConfirmationSummary);
                Assert.Equal(accountLabel, view.FindControl<TextBlock>("ReviewAccountValue")!.Text);
                window.UpdateLayout();
                Assert.True(review.Extent.Height > review.Viewport.Height + 100);
                Assert.Equal(0, review.Offset.Y);
                Assert.True(view.FindControl<TextBlock>("ReviewHeading")!.IsFocused);
                var top = view.FindControl<Border>("ConfirmationCard")!.TranslatePoint(default, review);
                Assert.True(top.HasValue);
                Assert.InRange(top.Value.Y, 0, 60);
                review.Offset = new Vector(0, review.Extent.Height);
                window.UpdateLayout();
                Assert.True(review.Offset.Y > 0);
                ClickOriginalButton(window, keep);
                Assert.False(model.IsConfirming);
                window.UpdateLayout();
                Assert.Equal(captureOffset, capture.Offset);
                Assert.True(view.FindControl<Button>("ReviewButton")!.IsFocused);
            }
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefusedKeepExpiresBeforeAnUnrelatedFalseTransition(bool refuseDuringClick)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            var keep = view.FindControl<Button>("KeepEditingButton")!;
            void Refuse(object? sender, RoutedEventArgs args) => model.IsRecordSaved = true;
            if (refuseDuringClick) keep.Click += Refuse;
            else model.IsRecordSaved = true;
            try
            {
                Assert.Same(model.KeepEditingCommand, keep.Command);
                ClickOriginalButton(window, keep);
                Assert.True(model.IsConfirming); // Original command refused the original saved flag.
                window.UpdateLayout(); // No-transition intent must expire here.
            }
            finally { keep.Click -= Refuse; }
            model.IsRecordSaved = false;
            model.IsConfirming = false; // Later unrelated transition is not successful Keep.
            var cancel = view.FindControl<Button>("CancelButton")!;
            Assert.True(cancel.Focus());
            window.UpdateLayout();
            Assert.True(cancel.IsFocused);
            Assert.False(view.FindControl<Button>("ReviewButton")!.IsFocused);
        }));

    [Fact]
    public Task AlreadyFalseKeepReturnCannotCrossSameViewModelBackAndReopen()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            ClickOriginalButton(window, view.FindControl<Button>("KeepEditingButton")!);
            Assert.False(model.IsConfirming);
            // Exercise the SAME actual product visit hooks while retaining the same attached view/VM.
            var leave = model.OnNavigatedFromAsync();
            originals.Add(leave);
            await leave;
            var reopen = model.OnNavigatedToAsync();
            originals.Add(reopen);
            await reopen;
            Assert.Same(model, view.DataContext);
            Assert.False(model.IsConfirming); // No new false notification can cancel the old focus for us.
            var cancel = view.FindControl<Button>("CancelButton")!;
            Assert.True(cancel.Focus());
            window.UpdateLayout();
            Assert.True(cancel.IsFocused);
            Assert.False(view.FindControl<Button>("ReviewButton")!.IsFocused);
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PendingKeepFocusIsCancelledByDetachOrContextReplacement(bool detach)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            ClickOriginalButton(window, view.FindControl<Button>("KeepEditingButton")!);
            Assert.False(model.IsConfirming);
            if (detach)
            {
                var screen = window.GetVisualDescendants().OfType<ContentControl>()
                    .Single(control => control.Name == "SyntheticScreen");
                screen.Content = null;
                screen.Content = view;
            }
            else
            {
                view.DataContext = null;
                view.DataContext = model;
            }
            var cancel = view.FindControl<Button>("CancelButton")!;
            Assert.True(cancel.Focus());
            window.UpdateLayout();
            Assert.True(cancel.IsFocused);
            Assert.False(view.FindControl<Button>("ReviewButton")!.IsFocused);
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualDetailsAndCloseShowOriginalPreparedDisclosureWithoutFinancialEffects(bool correction)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            if (correction)
            {
                // Exercise original local Review preparation only; no correction is submitted.
                model.EditingId = Guid.NewGuid();
                model.CorrectionReason = "Original correction review disclosure";
                view.DataContext = null;
                view.DataContext = model;
            }
            var seed = window.Session.Finance.Snapshot();
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            var disclosure = model.ConfirmationDisclosure;
            Assert.Contains(correction ? "exact reversal and replacement" : "does not contact a bank", disclosure);
            var details = view.FindControl<Button>("ReviewDetailsButton")!;
            var close = view.FindControl<Button>("ReviewDetailsCloseButton")!;
            var flyout = Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(details));
            ClickOriginalButton(window, details);
            window.UpdateLayout();
            Assert.True(flyout.IsOpen);
            Assert.True(flyout.Popup.IsOpen);
            Assert.True(flyout.Popup.IsUsingOverlayLayer);
            Assert.Equal(disclosure, view.FindControl<TextBlock>("ReviewDetailsText")!.Text);
            Assert.True(close.IsFocused);
            Assert.True(close.Bounds.Height >= 48);
            ClickOriginalButton(window, close);
            window.UpdateLayout();
            Assert.False(flyout.IsOpen);
            Assert.False(flyout.Popup.IsOpen);
            Assert.Null(view.FindControl<StackPanel>("ReviewDetailsContent")!.DataContext);
            Assert.True(details.IsFocused);
            Assert.True(model.IsConfirming);
            Assert.Equal(seed, window.Session.Finance.Snapshot());
        }));

    [Fact]
    public Task LargeOriginalDisclosureScrollsWithinConstrainedViewAndCloseStaysReachable()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            ArrangeNoteWindow(window, window.Width, window.MinHeight);
            var details = view.FindControl<Button>("ReviewDetailsButton")!;
            details.BringIntoView();
            window.UpdateLayout();
            ClickOriginalButton(window, details);
            var text = view.FindControl<TextBlock>("ReviewDetailsText")!;
            text.FontSize = 40; // Explicit 2.5×16px managed text case, not a global/native font-scale claim.
            window.UpdateLayout();
            var scroll = view.FindControl<ScrollViewer>("ReviewDetailsScrollViewer")!;
            Assert.Equal(model.ConfirmationDisclosure, text.Text);
            Assert.True(scroll.Viewport.Width <= window.Width);
            Assert.True(scroll.Viewport.Height <= view.Bounds.Height);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            window.UpdateLayout();
            ClickOriginalButton(window, view.FindControl<Button>("ReviewDetailsCloseButton")!);
            window.UpdateLayout();
            Assert.False(Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(details)).IsOpen);
            Assert.True(details.IsFocused);
        }));

    [Theory]
    [InlineData("context")]
    [InlineData("detach")]
    [InlineData("visit")]
    public Task OpenDetailsRetiresWithActualContextDetachOrOriginalVisit(string retirement)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            var details = view.FindControl<Button>("ReviewDetailsButton")!;
            var flyout = Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(details));
            ClickOriginalButton(window, details);
            window.UpdateLayout();
            Assert.True(flyout.IsOpen);
            if (retirement == "context") view.DataContext = null;
            else if (retirement == "detach")
            {
                var screen = window.GetVisualDescendants().OfType<ContentControl>()
                    .Single(control => control.Name == "SyntheticScreen");
                screen.Content = null;
                screen.Content = view;
            }
            else
            {
                var leave = model.OnNavigatedFromAsync(); originals.Add(leave); await leave;
                var enter = model.OnNavigatedToAsync(); originals.Add(enter); await enter;
            }
            window.UpdateLayout();
            Assert.False(flyout.IsOpen);
            Assert.False(flyout.Popup.IsOpen);
            Assert.Null(view.FindControl<StackPanel>("ReviewDetailsContent")!.DataContext);
            Assert.False(details.IsFocused);
        }));

    [Fact]
    public Task PendingDetailsCloseFocusCannotCrossSameModelLeaveAndReopen()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            ClickOriginalButton(window, view.FindControl<Button>("ReviewDetailsButton")!);
            window.UpdateLayout();
            ClickOriginalButton(window, view.FindControl<Button>("ReviewDetailsCloseButton")!);
            var leave = model.OnNavigatedFromAsync(); originals.Add(leave); await leave;
            var enter = model.OnNavigatedToAsync(); originals.Add(enter); await enter;
            var cancel = view.FindControl<Button>("CancelButton")!;
            Assert.True(cancel.Focus());
            window.UpdateLayout();
            Assert.True(cancel.IsFocused);
            Assert.False(view.FindControl<Button>("ReviewDetailsButton")!.IsFocused);
        }));

    [Fact]
    public Task RefusedNativeDetailsCloseNeverClaimsCloseOrPermitsReopen()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            var details = view.FindControl<Button>("ReviewDetailsButton")!;
            var flyout = Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(details));
            ClickOriginalButton(window, details);
            window.UpdateLayout();
            void Refuse(object? sender, System.ComponentModel.CancelEventArgs args) => args.Cancel = true;
            flyout.Closing += Refuse;
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    ClickOriginalButton(window, view.FindControl<Button>("ReviewDetailsCloseButton")!));
                Assert.True(flyout.IsOpen);
                Assert.Null(view.FindControl<StackPanel>("ReviewDetailsContent")!.DataContext);
            }
            finally { flyout.Closing -= Refuse; flyout.Hide(); }
            window.UpdateLayout();
            ClickOriginalButton(window, details); // Actual native button; cleanup uncertainty stays sticky.
            window.UpdateLayout();
            Assert.False(flyout.IsOpen);
        }));

    [Theory]
    [InlineData("opening-context")]
    [InlineData("opening-visit")]
    [InlineData("focus-context")]
    public Task OriginalOpeningOrFocusRetirementCannotAcquireOrCloseReplacementDetails(string phase)
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            var details = view.FindControl<Button>("ReviewDetailsButton")!;
            var close = view.FindControl<Button>("ReviewDetailsCloseButton")!;
            var flyout = Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(details));
            var reentered = false;
            var clicks = 0;
            Task? leave = null;
            void CountClick(object? sender, RoutedEventArgs args) => clicks++;
            void Reenter()
            {
                if (reentered) return;
                reentered = true;
                if (phase == "opening-visit")
                {
                    leave = model.OnNavigatedFromAsync(); originals.Add(leave);
                    return;
                }
                view.DataContext = null;
                view.DataContext = model;
                if (phase == "opening-context")
                    ClickOriginalButton(window, details); // Genuine nested Click before original ShowAt returns.
            }
            void Opening(object? sender, EventArgs args)
            { if (phase.StartsWith("opening-", StringComparison.Ordinal)) Reenter(); }
            void Focus(object? sender, RoutedEventArgs args)
            { if (phase == "focus-context") Reenter(); }
            details.Click += CountClick;
            flyout.Opening += Opening;
            close.GotFocus += Focus;
            try
            {
                ClickOriginalButton(window, details);
                Assert.True(reentered);
                Assert.Equal(phase == "opening-context" ? 2 : 1, clicks);
                Assert.False(flyout.IsOpen);
                Assert.False(flyout.Popup.IsOpen);
                Assert.Null(view.FindControl<StackPanel>("ReviewDetailsContent")!.DataContext);
            }
            finally
            {
                details.Click -= CountClick;
                flyout.Opening -= Opening;
                close.GotFocus -= Focus;
            }
            if (leave is not null)
            {
                await leave;
                var enter = model.OnNavigatedToAsync(); originals.Add(enter); await enter;
                model.AmountText = "100";
                await ReviewAsync(model, originals);
            }
            window.UpdateLayout();
            ClickOriginalButton(window, details); // Only after the original full opening/focus call returned.
            window.UpdateLayout();
            Assert.True(flyout.IsOpen);
            Assert.Equal(model.ConfirmationDisclosure, view.FindControl<TextBlock>("ReviewDetailsText")!.Text);
            ClickOriginalButton(window, close);
            window.UpdateLayout();
            Assert.False(flyout.IsOpen);
            Assert.True(details.IsFocused);
        }));

    [Fact]
    public Task OriginalOpeningFailureReleasesSettledCustodyBeforeActualReopen()
        => OnUiAsync(() => WithEditorAsync(async (window, view, model, originals) =>
        {
            model.AmountText = "100";
            await ReviewAsync(model, originals);
            window.UpdateLayout();
            var details = view.FindControl<Button>("ReviewDetailsButton")!;
            var flyout = Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(details));
            var first = new InvalidOperationException("Original local details Opening failure");
            void Throw(object? sender, EventArgs args) => throw first;
            flyout.Opening += Throw;
            try
            {
                var observed = Assert.Throws<InvalidOperationException>(() => ClickOriginalButton(window, details));
                Assert.Same(first, observed);
                Assert.False(flyout.IsOpen);
                Assert.False(flyout.Popup.IsOpen);
                Assert.Null(view.FindControl<StackPanel>("ReviewDetailsContent")!.DataContext);
            }
            finally { flyout.Opening -= Throw; }
            window.UpdateLayout();
            ClickOriginalButton(window, details); // Settled original failure is not uncertain cleanup debt.
            window.UpdateLayout();
            Assert.True(flyout.IsOpen);
            ClickOriginalButton(window, view.FindControl<Button>("ReviewDetailsCloseButton")!);
            window.UpdateLayout();
            Assert.False(flyout.IsOpen);
            Assert.True(details.IsFocused);
        }));

    [Fact]
    public Task InvalidAmountCannotReachConfirmationOrChangeSeed()
        => OnUiAsync(() => WithSessionAsync(async (session, originals) =>
        {
            session.Start();
            session.Navigation.NavigateTo<AddEditTransactionViewModel>();
            session.Expense.AmountText = "not an amount";
            var review = session.Expense.SaveCommand.ExecuteAsync(null);
            originals.Add(review);
            await review;
            Assert.False(session.Expense.IsConfirming);
            Assert.False(string.IsNullOrWhiteSpace(session.Expense.StatusText));
            Assert.Single(session.Finance.Snapshot());
        }));

    [Fact]
    public Task UnsupportedImportAndConfiguredEditRefuseWithoutReplacingCurrentScreen()
        => OnUiAsync(() => WithWindowAsync(async window =>
        {
            var original = window.Session.Navigation.CurrentView;
            window.Session.Transactions.ImportStatementCommand.Execute(null);
            Assert.Same(original, window.Session.Navigation.CurrentView);
            Assert.Contains("Outside this MEMORY-ONLY preview", window.PreviewStatus);
            var configured = false;
            window.Session.Navigation.NavigateTo<AddEditTransactionViewModel>(_ => configured = true);
            Assert.False(configured);
            Assert.Same(original, window.Session.Navigation.CurrentView);
            Assert.Contains("Outside this MEMORY-ONLY preview", window.PreviewStatus);
            await Task.CompletedTask;
        }));

    [Theory]
    [InlineData(TransactionType.Income)]
    [InlineData(TransactionType.Transfer)]
    [InlineData(TransactionType.Investment)]
    public Task UnsupportedFinanceDirectionRefusesAndLeavesOriginalSeed(TransactionType type)
        => OnUiAsync(async () =>
        {
            var finance = new SyntheticFinanceAdapter(TimeProvider.System);
            var original = finance.AddAsync(SyntheticFinanceAdapter.AccountId, 20m, type, "food",
                DateOnly.FromDateTime(DateTime.Today));
            var verified = new HashSet<Task>();
            Exception? observation = null;
            try
            {
                var failure = await Assert.ThrowsAsync<NotSupportedException>(() => original);
                Assert.Contains("Only an unsplit manual Expense", failure.Message);
                Assert.Single(finance.Snapshot());
                verified.Add(original);
            }
            catch (Exception failure) { observation = failure; }
            finally { await OriginalUiTaskSettlement.JoinAsync(observation, [original], verified); }
        });

    [Fact]
    public Task NewSessionAfterFullOldRetirementStartsFromSeedWithoutOldRecords()
        => OnUiAsync(async () =>
        {
            await WithSessionAsync(async (old, originals) =>
            {
                var add = old.Finance.AddAsync(SyntheticFinanceAdapter.AccountId, 40m,
                    TransactionType.Expense, "food", DateOnly.FromDateTime(DateTime.Today));
                originals.Add(add);
                await add;
                Assert.Equal(2, old.Finance.Snapshot().Count);
            });
            // The earlier helper joined the actual retirement before constructing the replacement.
            await WithSessionAsync((fresh, _) =>
            {
                Assert.Single(fresh.Finance.Snapshot());
                return Task.CompletedTask;
            });
        });

    [Fact]
    public Task CloseRetainsEnteredExpenseAndWaitsForSameOriginalDomainTask()
        => OnUiAsync(async () =>
        {
            var held = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var finance = new SyntheticFinanceAdapter(TimeProvider.System);
            var service = RecordingServiceProxy.Create<ITransactionService>((method, args) => method.Name switch
            {
                nameof(ITransactionService.GetByDateRangeAsync) => finance.GetByDateRangeAsync(
                    (DateOnly)args![0]!, (DateOnly)args[1]!, (Guid?)args[2], (TransactionType?)args[3],
                    (string?)args[4], (string?)args[5], (CancellationToken)args[6]!),
                nameof(ITransactionService.AddAsync) => held.Task,
                _ => throw new NotSupportedException(method.Name),
            });
            await WithSessionAsync(async (session, originals) =>
            {
                Task? confirm = null;
                Task? departure = null;
                try
                {
                    session.Start();
                    session.Navigation.NavigateTo<AddEditTransactionViewModel>();
                    session.Expense.AmountText = "12.00";
                    var review = session.Expense.SaveCommand.ExecuteAsync(null);
                    originals.Add(review);
                    await review;
                    Assert.True(session.Expense.IsConfirming);
                    confirm = session.Expense.ConfirmSaveCommand.ExecuteAsync(null);
                    originals.Add(confirm);
                    Assert.Same(held.Task, session.Expense.LastOriginalDomainTask);
                    departure = session.CloseAsync();
                    originals.Add(departure);
                    Assert.Same(departure, session.CloseAsync());
                    Assert.False(confirm.IsCompleted);
                    Assert.False(departure.IsCompleted);
                    Assert.False(session.IsQuiescent);
                    Assert.Null(session.Navigation.CurrentView);
                }
                finally { held.TrySetResult(Guid.NewGuid()); }
                await confirm!;
                await departure!;
                Assert.True(session.IsQuiescent);
                Assert.Null(session.Navigation.CurrentView);
                Assert.False(session.Expense.IsRecordSaved);
                Assert.Empty(session.Expense.Accounts); // Old return never republishes its retired input.
                Assert.Same(departure, session.ActualRetirementTask);
            }, service);
        });

    [Fact]
    public Task FailedUiRetirementKeepsExactFailureWhileStillRetiringOriginalNavigation()
        => OnUiAsync(async () =>
        {
            var first = new InvalidOperationException("actual synthetic UI retirement failure");
            var cleanup = new InvalidOperationException("actual departing editor notification failure");
            var session = new SyntheticPreviewSession(Localization(), retirePresentation: () => throw first);
            Task? departure = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            System.ComponentModel.PropertyChangedEventHandler onClear = (_, change) =>
            {
                if (string.IsNullOrEmpty(change.PropertyName)) throw cleanup;
            };
            try
            {
                session.Start();
                session.Navigation.NavigateTo<AddEditTransactionViewModel>();
                Assert.False(string.IsNullOrEmpty(session.Expense.Category));
                session.Expense.PropertyChanged += onClear;
                departure = session.CloseAsync();
                Assert.Same(departure, session.ActualRetirementTask);
                var failure = await Assert.ThrowsAsync<AggregateException>(() => departure!);
                Assert.Equal(2, failure.InnerExceptions.Count);
                Assert.Same(first, failure.InnerExceptions[0]);
                var departureFailure = Assert.IsType<AggregateException>(failure.InnerExceptions[1]);
                Assert.Same(cleanup, Assert.Single(departureFailure.InnerExceptions));
                Assert.True(session.IsQuiescent);
                Assert.Null(session.Navigation.CurrentView);
                Assert.Same(departure, session.CloseAsync());
                verified.Add(departure);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                session.Expense.PropertyChanged -= onClear;
                departure ??= session.CloseAsync();
                await OriginalUiTaskSettlement.JoinAsync(observation, [departure], verified);
            }
        });

    [Fact]
    public Task ActualWindowCloseIncludesManagedRetirementAndReturnsSameTask()
        => OnUiAsync(() => WithWindowAsync(async window =>
        {
            var depth = 0;
            var maximumDepth = 0;
            var entries = 0;
            window.Closing += (_, _) =>
            {
                ++depth; ++entries;
                maximumDepth = Math.Max(maximumDepth, depth);
                --depth;
            };
            window.Close(); // Real ordinary event entry, not direct completion invocation.
            var close = window.ActualCloseTask!;
            Assert.NotNull(close);
            Assert.Same(close, window.ClosePreviewAsync());
            Assert.False(close.IsCompleted); // Final close is posted outside this Closing stack.
            await close;
            Assert.True(window.Session.IsQuiescent);
            Assert.True(window.ClosedObserved);
            Assert.Equal(2, entries); // Initial denied request, then the one scheduled actual close.
            Assert.Equal(1, maximumDepth);
            Assert.False(window.IsVisible);
            Assert.Null(window.CloseFailure);
        }));

    [Fact]
    public Task CancelledClosingCannotReportSuccessfulFullCloseOrLoseItsCachedFailure()
        => OnUiAsync(() => WithFailedCloseAsync(
            window => window.Closing += Cancel,
            window => window.Closing -= Cancel,
            async (window, close) =>
            {
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => close);
                Assert.Same(failure, window.CloseFailure);
                Assert.False(window.ClosedObserved);
                Assert.True(window.IsVisible);
            }));

    private static void Cancel(object? sender, WindowClosingEventArgs args) => args.Cancel = true;

    [Fact]
    public Task ThrowingClosingRetainsRawFailureAndCannotDisposeBeforeManagedRetirement()
        => OnUiAsync(async () =>
        {
            var first = new InvalidOperationException("original Closing failure");
            void Throw(object? sender, WindowClosingEventArgs args) => throw first;
            await WithFailedCloseAsync(window => window.Closing += Throw, window => window.Closing -= Throw,
                async (window, close) =>
                {
                    var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => close);
                    Assert.Same(first, failure);
                    Assert.Same(first, window.CloseFailure);
                    Assert.False(window.ClosedObserved); // The override captured/cancelled before base could escape.
                    Assert.True(window.IsVisible);
                }, ordinaryEntry: true);
        });

    [Fact]
    public Task ClosedEventAndLaterRawObserverFailureAreRetainedAsDistinctFacts()
        => OnUiAsync(async () =>
        {
            var first = new InvalidOperationException("original Closed observer failure");
            void Throw(object? sender, EventArgs args) => throw first;
            await WithFailedCloseAsync(window => window.Closed += Throw, window => window.Closed -= Throw,
                async (window, close) =>
                {
                    var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => close);
                    Assert.Same(first, failure);
                    Assert.Same(first, window.CloseFailure);
                    Assert.True(window.ClosedObserved); // A real event can occur even when Close throws.
                });
        });

    private static Task ReviewAsync(AddEditTransactionViewModel model, List<Task?> originals)
    {
        var original = model.SaveCommand.ExecuteAsync(null);
        originals.Add(original);
        return original;
    }

    private static void ClickOriginalButton(SyntheticPreviewWindow window, Button button)
    {
        Assert.True(button.IsEffectivelyVisible);
        Assert.True(button.IsEffectivelyEnabled);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
        Assert.True(point.HasValue);
        window.MouseDown(point.Value, MouseButton.Left);
        window.MouseUp(point.Value, MouseButton.Left);
    }

    private static Task WithEditorAsync(Func<SyntheticPreviewWindow, AddEditTransactionView,
        AddEditTransactionViewModel, List<Task?>, Task> verify)
        => WithWindowAsync(async window =>
        {
            ArrangeNoteWindow(window, 390, 844);
            window.Session.Transactions.AddTransactionCommand.Execute(null);
            window.UpdateLayout();
            var view = Assert.IsType<AddEditTransactionView>(window.CurrentScreen);
            var model = window.Session.Expense;
            Assert.Same(model, view.DataContext);
            var originals = new List<Task?>();
            Exception? observation = null;
            try
            {
                var body = verify(window, view, model, originals);
                originals.Add(body);
                await body;
            }
            catch (Exception failure) { observation = failure; }
            finally { await OriginalUiTaskSettlement.JoinAsync(observation, originals); }
        });

    private static async Task WithFailedCloseAsync(Action<SyntheticPreviewWindow> attach,
        Action<SyntheticPreviewWindow> detach, Func<SyntheticPreviewWindow, Task, Task> verify,
        bool ordinaryEntry = false)
    {
        var window = new SyntheticPreviewWindow(Localization());
        Task? close = null;
        Exception? observation = null;
        var verified = new HashSet<Task>();
        try
        {
            window.Show(); window.UpdateLayout();
            attach(window);
            if (ordinaryEntry) { window.Close(); close = window.ActualCloseTask!; }
            else close = window.ClosePreviewAsync();
            Assert.NotNull(close);
            await verify(window, close);
            Assert.True(window.Session.IsQuiescent);
            Assert.Same(close, window.ClosePreviewAsync());
            verified.Add(close); // Only after exact error and actual Closed outcome were verified.
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            detach(window);
            close ??= window.ClosePreviewAsync();
            // A refused/failed window remains owned until the outer headless host ends, AFTER task settlement.
            // Hiding or host disposal is not presented as a successful Closed event or a join.
            await OriginalUiTaskSettlement.JoinAsync(observation, [close], verified);
        }
    }

    private static ILocalizationService Localization()
        => ((DatePickerAccessibilityTests.DatePickerTestApplication)Avalonia.Application.Current!).Localization;

    private static async Task WithSessionAsync(Func<SyntheticPreviewSession, List<Task?>, Task> verify,
        ITransactionService? service = null)
    {
        var session = new SyntheticPreviewSession(Localization(), transactions: service);
        var originals = new List<Task?>();
        Exception? observation = null;
        try
        {
            var body = verify(session, originals);
            originals.Add(body);
            await body;
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originals.Add(session.CloseAsync());
            await OriginalUiTaskSettlement.JoinAsync(observation, originals);
        }
    }

    private static async Task WithWindowAsync(Func<SyntheticPreviewWindow, Task> verify)
    {
        var window = new SyntheticPreviewWindow(Localization());
        var originals = new List<Task?>();
        Exception? observation = null;
        try
        {
            window.Show();
            window.UpdateLayout();
            var body = verify(window);
            originals.Add(body);
            await body;
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            originals.Add(window.ClosePreviewAsync());
            await OriginalUiTaskSettlement.JoinAsync(observation, originals);
        }
    }

    private static async Task OnUiAsync(Func<Task> body)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SyntheticTransactionsPreviewTests));
        await session.Dispatch<bool>(async () => { await body(); return true; }, CancellationToken.None);
    }
}
