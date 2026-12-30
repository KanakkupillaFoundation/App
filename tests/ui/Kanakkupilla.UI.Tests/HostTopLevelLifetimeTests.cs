using Avalonia;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.SyntheticUiPreview;
using Kanakkupilla.UI.Recovery;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Tokens;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel;
using System.Reflection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class HostTopLevelLifetimeTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public Task ActualMainRootPublishesAppliedBodyToExistingNote()
        => WithUiAsync((Func<Task>)(() => WithMainRootNoteAsync(scene =>
        {
            AssertMainRootNoteFont(scene, 16);
            scene.Fonts.SetUserScale(1.25);
            AssertMainRootNoteFont(scene, 20);
            scene.Accessibility.Raise(2);
            AssertMainRootNoteFont(scene, 40);
            Assert.Equal(2.5, scene.Fonts.CurrentScale);
            AssertFontSceneVisit(scene);
        })));

    [Fact]
    public Task ActualMainRootPreservesLocalNoteAndExistingRolePriority()
        => WithUiAsync((Func<Task>)(() => WithMainRootNoteAsync(scene =>
        {
            var root = Assert.IsType<MainView>(scene.Window.Content);
            var note = ActualFontNote(scene);
            var role = root.FindControl<Button>("ShellBackButton")!;
            var roleBefore = role.GetDiagnostic(Button.FontSizeProperty);
            Assert.Equal(28, role.FontSize);
            Assert.True(roleBefore.Priority < BindingPriority.Inherited);
            note.FontSize = 19.5; // Deliberate local override on this actual child only.
            Assert.Equal(BindingPriority.LocalValue, note.GetDiagnostic(TextBox.FontSizeProperty).Priority);
            scene.Fonts.SetUserScale(1.25);
            SettleFontScene(scene.Window);
            Assert.Equal(20, root.FontSize);
            Assert.Equal(19.5, note.FontSize);
            scene.Accessibility.Raise(2);
            SettleFontScene(scene.Window);
            Assert.Equal(40, root.FontSize);
            Assert.Equal(19.5, note.FontSize);
            Assert.Equal(BindingPriority.LocalValue, note.GetDiagnostic(TextBox.FontSizeProperty).Priority);
            Assert.Equal(28, role.FontSize);
            Assert.Equal(roleBefore.Priority, role.GetDiagnostic(Button.FontSizeProperty).Priority);
            note.ClearValue(TextBox.FontSizeProperty);
            AssertMainRootNoteFont(scene, 40);
            AssertFontSceneVisit(scene);
        })));

    [Fact]
    public Task ReplacementMainRootInheritsCurrentBodyAndRestoresOriginalResources()
        => WithUiAsync((Func<Task>)(() => WithMainRootNoteAsync(scene =>
        {
            scene.Fonts.SetUserScale(1.25);
            AssertMainRootNoteFont(scene, 20);
            var original = Assert.IsType<MainView>(scene.Window.Content);
            var originalNote = ActualFontNote(scene);
            var changes = new List<TopLevel?>();
            void Changed(object? sender, EventArgs args) => changes.Add(scene.Fixture.Hosts.Current);
            scene.Fixture.Hosts.Changed += Changed;
            try
            {
                original.Retire(); // The shared current model stays alive until final scene cleanup.
                scene.Window.Content = null;
                SettleFontScene(scene.Window);
                Assert.Null(scene.Fixture.Hosts.Current);
                var replacement = scene.Fixture.CreateRoot(scene.Model);
                scene.Roots.Add(replacement);
                replacement.DataTemplates.Add(new ViewLocator());
                replacement.SetOwnedDataContext(scene.Model);
                scene.Window.Content = replacement;
                AssertMainRootNoteFont(scene, 20);
                var replacementNote = ActualFontNote(scene);
                Assert.NotSame(originalNote, replacementNote);
                Assert.Contains(replacement, replacementNote.GetVisualAncestors());
                Assert.DoesNotContain(original, replacementNote.GetVisualAncestors());
                Assert.Same(scene.Model, replacement.DataContext);
                Assert.Same(scene.Preview.Expense, scene.Model.CurrentPage);
                Assert.Same(scene.Window, scene.Fixture.Hosts.Current); // Real TopLevel, not an invented root getter.
                Assert.Contains((TopLevel?)null, changes);
                Assert.Contains(scene.Window, changes);
                scene.Accessibility.Raise(2);
                AssertMainRootNoteFont(scene, 40);
                AssertFontSceneVisit(scene);
            }
            finally { scene.Fixture.Hosts.Changed -= Changed; }
        })));

    private sealed record FontNoteScene(MainViewFixture Fixture, SyntheticPreviewSession Preview,
        MainViewModel Model, Window Window, FontScaleService Fonts, FontAccessibilitySource Accessibility,
        List<MainView> Roots, FormRecoverySnapshot<TransactionFormRawInput> OriginalInput);

    private static async Task WithMainRootNoteAsync(Action<FontNoteScene> verify)
    {
        var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
        var resources = FontScaleService.BaseSizes.Keys.Append("App.AppliedFontScale").Select(key =>
        {
            var present = app.Resources.TryGetValue(key, out var value);
            return (Key: key, Present: present, Value: value);
        }).ToArray();
        var accessibility = new FontAccessibilitySource();
        var roots = new List<MainView>();
        SyntheticPreviewSession? preview = null;
        MainViewFixture? fixture = null;
        MainViewModel? model = null;
        FontScaleService? fonts = null;
        Window? window = null;
        bool retirementAttempted = false;
        Exception? observation = null;
        void RetirePresentation()
        {
            retirementAttempted = true;
            var cleanup = new PresentationCleanup();
            foreach (var root in roots) cleanup.Attempt(root.Retire);
            cleanup.Attempt(() => model?.Retire());
            cleanup.ThrowIfFailed();
        }
        try
        {
            preview = new SyntheticPreviewSession(app.Localization, retirePresentation: RetirePresentation);
            fixture = new MainViewFixture(preview.Navigation);
            var root = fixture.CreateRoot();
            roots.Add(root);
            model = Assert.IsType<MainViewModel>(root.DataContext);
            root.DataTemplates.Add(new ViewLocator());
            root.SetOwnedDataContext(model);
            window = new Window { Content = root, Width = 390, Height = 844 };
            fonts = new FontScaleService(accessibility);
            fonts.Initialize();
            window.Show(); SettleFontScene(window);
            preview.Start();
            preview.Transactions.AddTransactionCommand.Execute(null); // Actual allowlist over real NavigationService.
            SettleFontScene(window);
            Assert.Same(preview.Expense, model.CurrentPage);
            Assert.Same(preview.Expense, preview.Navigation.CurrentView);
            Assert.Empty(preview.Navigation.LifecycleFailures);
            preview.Expense.IsAdvancedExpanded = true;
            preview.Expense.Note = "  original font\r\nNote  ";
            SettleFontScene(window);
            var input = preview.Expense.CaptureRawRecoverySnapshot();
            var scene = new FontNoteScene(fixture, preview, model, window, fonts, accessibility, roots, input);
            AssertFontSceneVisit(scene);
            verify(scene);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            var cleanup = new PresentationCleanup(observation);
            cleanup.Attempt(() => fonts?.Dispose());
            Task? actualClose = null;
            if (preview is not null)
            {
                try { actualClose = preview.CloseAsync(); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                try { await OriginalUiTaskSettlement.JoinAsync(null, [actualClose]); }
                catch (Exception failure) { cleanup.Attempt(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw()); }
                cleanup.Attempt(() => Assert.NotNull(actualClose));
                cleanup.Attempt(() => Assert.Same(actualClose, preview.ActualRetirementTask));
                cleanup.Attempt(() => Assert.True(preview.IsQuiescent));
                cleanup.Attempt(() => Assert.Empty(preview.Navigation.LifecycleFailures));
            }
            if (!retirementAttempted) cleanup.Attempt(RetirePresentation);
            cleanup.Attempt(() => window?.Close());
            cleanup.Attempt(() => fixture?.Dispose());
            foreach (var saved in resources)
                cleanup.Attempt(() =>
                {
                    if (saved.Present) app.Resources[saved.Key] = saved.Value;
                    else app.Resources.Remove(saved.Key);
                });
            cleanup.Attempt(() => Dispatcher.UIThread.RunJobs());
            foreach (var saved in resources)
                cleanup.Attempt(() =>
                {
                    Assert.Equal(saved.Present, app.Resources.TryGetValue(saved.Key, out var value));
                    if (saved.Present) Assert.Equal(saved.Value, value);
                });
            cleanup.Attempt(() => Assert.Equal(0, accessibility.ListenerCount));
            cleanup.ThrowIfFailed();
        }
    }

    private static void SettleFontScene(Window window)
    {
        for (var i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
        window.UpdateLayout();
    }

    private static TextBox ActualFontNote(FontNoteScene scene)
    {
        var root = Assert.IsType<MainView>(scene.Window.Content);
        Assert.Equal("MainRoot", root.Name);
        Assert.Same(scene.Window, scene.Fixture.Hosts.Current);
        var view = root.GetVisualDescendants().OfType<AddEditTransactionView>().Single();
        Assert.Same(scene.Preview.Expense, view.DataContext);
        var note = view.FindControl<TextBox>("TransactionNoteInput")!;
        Assert.Same(scene.Window, TopLevel.GetTopLevel(note));
        Assert.Contains(root, note.GetVisualAncestors());
        return note;
    }

    private static void AssertMainRootNoteFont(FontNoteScene scene, double expected)
    {
        SettleFontScene(scene.Window);
        var root = Assert.IsType<MainView>(scene.Window.Content);
        var note = ActualFontNote(scene);
        Assert.Equal(expected, root.FontSize);
        Assert.Equal(expected, note.FontSize); // Actual control, never inferred from resource alone.
        Assert.Equal(BindingPriority.LocalValue, root.GetDiagnostic(UserControl.FontSizeProperty).Priority);
        Assert.Equal(BindingPriority.Inherited, note.GetDiagnostic(TextBox.FontSizeProperty).Priority);
        var publisher = note.GetLogicalAncestors().OfType<AvaloniaObject>()
            .FirstOrDefault(owner => owner.GetDiagnostic(TextBox.FontSizeProperty).Priority < BindingPriority.Inherited);
        Assert.Same(root, publisher); // Public ancestry plus diagnostics; no private InheritanceParent getter.
        Assert.Equal(expected, Assert.IsType<double>(root.GetDiagnostic(UserControl.FontSizeProperty).Value));
        Assert.Equal(expected, Assert.IsType<double>(note.GetDiagnostic(TextBox.FontSizeProperty).Value));
    }

    private static void AssertFontSceneVisit(FontNoteScene scene)
    {
        var current = Assert.IsType<FormRecoverySnapshot<TransactionFormRawInput>>(scene.Preview.Expense.CurrentRawRecovery);
        Assert.Same(scene.OriginalInput, current);
        Assert.Same(scene.OriginalInput.OriginalSession, current.OriginalSession);
        Assert.Equal(scene.OriginalInput.InputVersion, current.InputVersion);
        Assert.Equal(scene.OriginalInput.SubmissionVersion, current.SubmissionVersion);
        Assert.Equal(scene.OriginalInput.ImmutablePayload.ImmutableRawInput.Note, scene.Preview.Expense.Note);
        Assert.Equal(scene.Preview.Expense.Note, ActualFontNote(scene).Text);
        Assert.Null(scene.Preview.Expense.LastOriginalMutationTask);
        Assert.Null(scene.Preview.Expense.LastOriginalUiBodyTask);
        Assert.Null(scene.Preview.Expense.LastOriginalDomainTask);
        Assert.Null(scene.Preview.Expense.LastOriginalDefaultTask);
        Assert.False(scene.Preview.Expense.IsSaving);
        Assert.False(scene.Preview.Expense.IsConfirming);
    }

    private sealed class FontAccessibilitySource : IAccessibilityService
    {
        private Action<double>? _changed;
        private double _fontScale = 1;
        public double FontScale => _fontScale;
        public int ListenerCount => _changed?.GetInvocationList().Length ?? 0;
        public event Action<double>? FontScaleChanged { add => _changed += value; remove => _changed -= value; }
        public void Raise(double value) { _fontScale = value; _changed?.Invoke(value); }
    }

    [Fact]
    public Task OlderLeaseCannotDetachReplacementAndDetachedCurrentRootIsNotReady()
        => WithUiAsync(() =>
        {
            var hosts = new HostTopLevelAccessor();
            var rootA = new Border();
            var rootB = new Border();
            var windowA = new Window { Content = rootA };
            var windowB = new Window { Content = rootB };
            var changes = new List<TopLevel?>();
            hosts.Changed += (_, _) => changes.Add(hosts.Current);
            try
            {
                Assert.Throws<InvalidOperationException>(() => hosts.Attach(new Border()));
                Show(windowA);
                Show(windowB);
                using var leaseA = hosts.Attach(rootA);
                using var leaseB = hosts.Attach(rootB);
                Assert.Same(windowB, hosts.Current);
                Assert.False(leaseA.IsCurrent);
                Assert.True(leaseB.IsCurrent);

                leaseA.Dispose();
                leaseA.Dispose();
                Assert.Same(windowB, hosts.Current);
                Assert.Equal(new TopLevel?[] { windowA, windowB }, changes);

                windowB.Content = null;
                windowB.UpdateLayout();
                Assert.Null(hosts.Current);
                Assert.False(leaseB.IsCurrent);
                leaseB.Dispose();
                leaseB.Dispose();
                Assert.Equal(new TopLevel?[] { windowA, windowB, null }, changes);
                Assert.Null(hosts.Current);
            }
            finally
            {
                windowB.Close();
                windowA.Close();
            }
        });

    [Fact]
    public Task FilePickersResolveCurrentHostAndRejectDetachedRoot()
        => WithUiAsync(async () =>
        {
            var hosts = new HostTopLevelAccessor();
            var rootA = new Border();
            var rootB = new Border();
            var callsA = new List<string>();
            var callsB = new List<string>();
            var windowA = FeatureWindow(rootA, Storage(callsA));
            var windowB = FeatureWindow(rootB, Storage(callsB));
            var request = new UserFilePickerRequest("Backup", "test.kpbackup", "Backup", "kpbackup",
                "application/octet-stream", "public.data", UserFilePurpose.BackupSave);
            var files = new AvaloniaUserFileService(hostTopLevels: hosts);
            try
            {
                Show(windowA);
                Show(windowB);
                using var leaseA = hosts.Attach(rootA);
                Assert.Null(await files.SaveFileAsync(request));
                using var leaseB = hosts.Attach(rootB);
                leaseA.Dispose();
                Assert.Null(await files.OpenFileAsync(request));
                Assert.Null(await files.SaveFileAsync(request));
                Assert.Equal(new[] { "save" }, callsA);
                Assert.Equal(new[] { "open", "save" }, callsB);

                windowB.Content = null;
                windowB.UpdateLayout();
                Assert.Null(hosts.Current);
                var saveError = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => files.SaveFileAsync(request));
                var openError = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => files.OpenFileAsync(request));
                Assert.Equal("The native document provider is not ready.", saveError.Message);
                Assert.Equal(saveError.Message, openError.Message);
                Assert.Equal(new[] { "save" }, callsA);
                Assert.Equal(new[] { "open", "save" }, callsB);
            }
            finally
            {
                windowB.Close();
                windowA.Close();
            }
        });

    [Fact]
    public Task ThemeFollowsReplacementHostAndDisposalUnsubscribesHostChanges()
        => WithUiAsync(() =>
        {
            var hosts = new HostTopLevelAccessor();
            var rootA = new Border();
            var rootB = new Border();
            var barsA = new List<Color?>();
            var barsB = new List<Color?>();
            var windowA = FeatureWindow(rootA, insets: Insets(barsA));
            var windowB = FeatureWindow(rootB, insets: Insets(barsB));
            var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(
                Avalonia.Application.Current);
            var originalTheme = app.RequestedThemeVariant;
            using var themes = new ThemeService(NullLogger<ThemeService>.Instance, hosts);
            try
            {
                themes.SetTheme(AppTheme.Dark);
                Show(windowA);
                Show(windowB);
                using var leaseA = hosts.Attach(rootA);
                Assert.Equal(TokenColors.SurfaceDark, Assert.Single(barsA));
                using var leaseB = hosts.Attach(rootB);
                Assert.Equal(TokenColors.SurfaceDark, Assert.Single(barsB));
                leaseA.Dispose();
                Assert.Single(barsA);
                Assert.Single(barsB);

                themes.SetTheme(AppTheme.Light);
                Assert.Same(ThemeVariant.Light, app.RequestedThemeVariant);
                Assert.Equal(AppTheme.Light, themes.CurrentTheme);
                Assert.Equal(new Color?[] { TokenColors.SurfaceDark, TokenColors.SurfaceLight }, barsB);
                Assert.Single(barsA);

                themes.Dispose();
                using var leaseAfterDispose = hosts.Attach(rootA);
                Assert.Same(windowA, hosts.Current);
                Assert.Single(barsA);
                Assert.Equal(2, barsB.Count);
            }
            finally
            {
                app.RequestedThemeVariant = originalTheme;
                windowB.Close();
                windowA.Close();
            }
        });

    [Fact]
    public Task VisibleRationaleHandsFocusToReplacementWithoutFocusingOldRoot()
        => WithUiAsync(() =>
        {
            using var fixture = new MainViewFixture();
            var rootA = fixture.CreateRoot();
            var rootB = fixture.CreateRoot();
            var windowA = new Window { Content = rootA, Width = 640, Height = 700 };
            var windowB = new Window { Content = rootB, Width = 640, Height = 700 };
            var oldButton = rootA.FindControl<Button>("NativeAccessContinueButton")!;
            var newButton = rootB.FindControl<Button>("NativeAccessContinueButton")!;
            var oldFocusEvents = 0;
            oldButton.GotFocus += (_, _) => oldFocusEvents++;
            try
            {
                Show(windowA);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(windowA, fixture.Hosts.Current);
                var request = fixture.Rationale.RequestAsync(NativeAccessPurpose.BackupSave);
                Assert.True(fixture.Rationale.IsVisible);

                // Unload synchronously before the old focus callback can run.
                windowA.Content = null;
                windowA.UpdateLayout();
                Assert.Null(fixture.Hosts.Current);
                Show(windowB);
                Dispatcher.UIThread.RunJobs();

                Assert.Same(windowB, fixture.Hosts.Current);
                Assert.True(newButton.IsFocused);
                Assert.Same(newButton, windowB.FocusManager.GetFocusedElement());
                Assert.False(oldButton.IsFocused);
                Assert.Equal(0, oldFocusEvents);
                Assert.False(request.IsCompleted);
                Assert.True(fixture.Rationale.TryCancel());
            }
            finally
            {
                fixture.Rationale.TryCancel();
                windowB.Close();
                windowA.Close();
                Dispatcher.UIThread.RunJobs();
            }
        });

    [Fact]
    public Task ReloadInvalidatesQueuedFocusBeforeNewLoadedGenerationTakesFocus()
        => WithUiAsync(() =>
        {
            using var fixture = new MainViewFixture();
            var root = fixture.CreateRoot();
            var window = new Window { Content = root, Width = 640, Height = 700 };
            var button = root.FindControl<Button>("NativeAccessContinueButton")!;
            var focusEvents = 0;
            button.GotFocus += (_, _) => focusEvents++;
            try
            {
                Show(window);
                Dispatcher.UIThread.RunJobs();
                var request = fixture.Rationale.RequestAsync(NativeAccessPurpose.BackupSave);
                window.Content = null;
                window.UpdateLayout();
                Assert.Null(fixture.Hosts.Current);
                window.Content = root;
                window.UpdateLayout();
                Assert.Same(window, TopLevel.GetTopLevel(button));

                var checkpointRan = false;
                // Loaded runs before Default. Its fresh focus is appended after this
                // sentinel, while the stale Default callback remains ahead of it.
                Dispatcher.UIThread.Post(() =>
                {
                    checkpointRan = true;
                    Assert.Same(window, fixture.Hosts.Current);
                    Assert.False(button.IsFocused);
                    Assert.Equal(0, focusEvents);
                }, DispatcherPriority.Default);

                Dispatcher.UIThread.RunJobs();
                Assert.True(checkpointRan);
                Assert.Same(window, fixture.Hosts.Current);
                Assert.True(button.IsFocused);
                Assert.Equal(1, focusEvents);
                Assert.False(request.IsCompleted);
                Assert.True(fixture.Rationale.TryCancel());
            }
            finally
            {
                fixture.Rationale.TryCancel();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActivityFactoryRoots_RetireBeforeLateStartupFailureDisposesProvider(bool failFirstRoot)
        => WithUiAsync(async () =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var first = fixture.CreateActivityRoot(app);
            var second = fixture.CreateActivityRoot(app);
            Assert.Contains(first, ActivityRoots(app));
            Assert.Contains(second, ActivityRoots(app));
            var rootFailure = new InvalidOperationException("Original root release failed.");
            var releases = new List<string>();
            SetField(first, "_hostLease", new RecordingHostLease(() =>
            {
                releases.Add("first");
                if (failFirstRoot) throw rootFailure;
            }));
            SetField(second, "_hostLease", new RecordingHostLease(() => releases.Add("second")));
            var work = new HeldDrainWork();
            var providerDisposals = 0;
            var profileReleases = 0;
            SetField(app, "_shutdown", new AppShutdownCoordinator(work,
                [() => InvokePrivate(app, "RetireRootViews")], () => Task.CompletedTask,
                () =>
                {
                    Assert.True(IsRetired(first));
                    Assert.True(IsRetired(second));
                    providerDisposals++;
                    fixture.Dispose();
                    return Task.CompletedTask;
                }, () => profileReleases++));
            var primary = new InvalidOperationException("Original late startup failure.");
            SetField(app, "_closing", true);
            SetField(app, "_startupFailure", primary);
            var retirement = (Task)InvokePrivate(app, "RetireFailedStartupAsync", primary)!;
            Assert.False(retirement.IsCompleted);
            Assert.Equal(2, releases.Count);
            Assert.Contains("first", releases);
            Assert.Contains("second", releases);
            Assert.True(IsRetired(first));
            Assert.True(IsRetired(second));
            Assert.Equal(0, providerDisposals);
            Assert.Equal(0, profileReleases);
            Assert.Equal(1, work.AdmissionClosures);
            work.Drain.SetResult();
            await retirement;
            Assert.Equal(1, providerDisposals);
            Assert.Equal(failFirstRoot ? 0 : 1, profileReleases);
            if (failFirstRoot)
            {
                var failures = Assert.IsType<AggregateException>(GetField(app, "_startupFailure"))
                    .Flatten().InnerExceptions;
                Assert.Contains(primary, failures);
                Assert.Contains(rootFailure, failures);
                Assert.Contains(first, ActivityRoots(app));
                Assert.DoesNotContain(second, ActivityRoots(app));
                // Neither MainView's retired flag nor a second App retirement
                // may erase the failed original release or invoke it again.
                Assert.Same(rootFailure, Assert.Throws<InvalidOperationException>(first.Retire));
                var repeated = Assert.Throws<AggregateException>(() => InvokePrivate(app, "RetireRootViews"));
                Assert.Contains(rootFailure, repeated.Flatten().InnerExceptions);
                Assert.Equal(2, releases.Count);
            }
            else
            {
                Assert.Same(primary, GetField(app, "_startupFailure"));
                Assert.Empty(ActivityRoots(app));
            }
        });

    [Fact]
    public Task ActivityRoot_UnloadsWithoutStrongCustodyAndClosingReloadCannotReopenHost()
        => WithUiAsync(() =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var root = fixture.CreateActivityRoot(app);
            var window = new Window { Content = root, Width = 640, Height = 700 };
            try
            {
                Show(window);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(root, ActivityRoots(app));
                Assert.Same(window, fixture.Hosts.Current);
                window.Content = null;
                window.UpdateLayout();
                Assert.Empty(ActivityRoots(app));
                Assert.Null(fixture.Hosts.Current);
                window.Content = root;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(root, ActivityRoots(app));
                Assert.Same(window, fixture.Hosts.Current);
                window.Content = null;
                window.UpdateLayout();
                SetField(app, "_closing", true);
                window.Content = root;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.True(IsRetired(root));
                Assert.Null(fixture.Hosts.Current);
                Assert.Empty(ActivityRoots(app));
                var refusingProvider = new RefusingServiceProvider();
                Assert.IsType<LocalStartupRefusalView>(InvokePrivate(app, "CreateActivityRootView",
                    refusingProvider, fixture.CreateViewModel()));
                Assert.Equal(0, refusingProvider.Calls);
                Assert.Empty(ActivityRoots(app));
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        });

    [Fact]
    public Task ActivityRoot_FailedUnloadRetainsBothOriginalResourcesAndRefusesProviderReload()
        => WithUiAsync(() =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var refusingProvider = new RefusingServiceProvider();
            var root = Assert.IsType<MainView>(InvokePrivate(app, "CreateActivityRootView",
                refusingProvider, fixture.CreateViewModel()));
            var notifierFailure = new InvalidOperationException("Original notifier removal failed.");
            var leaseFailure = new InvalidOperationException("Original lease release failed.");
            var notifier = new FailingNotifier(notifierFailure);
            var lease = new RecordingHostLease(() => throw leaseFailure);
            SetField(root, "_nativeAccessNotifier", notifier);
            SetField(root, "_hostLease", lease);
            var unloaded = Assert.Throws<AggregateException>(() => InvokePrivate(root, "OnUnloaded",
                new Avalonia.Interactivity.RoutedEventArgs(Control.UnloadedEvent, root)));
            Assert.Equal(new Exception[] { notifierFailure, leaseFailure }, unloaded.InnerExceptions);
            Assert.Contains(root, ActivityRoots(app));
            Assert.Null(GetField(root, "_hostLease"));
            Assert.Null(GetField(root, "_nativeAccessNotifier"));
            var custody = Assert.IsType<ValueTuple<Exception, IHostTopLevelLease?, INotifyPropertyChanged?>>(
                GetField(root, "_hostReleaseFailure"));
            Assert.Same(unloaded, custody.Item1);
            Assert.Same(lease, custody.Item2);
            Assert.Same(notifier, custody.Item3);
            Assert.Same(unloaded, Assert.Throws<AggregateException>(() => InvokePrivate(root, "OnLoaded",
                new Avalonia.Interactivity.RoutedEventArgs(Control.LoadedEvent, root))));
            Assert.Equal(0, refusingProvider.Calls);
            Assert.Same(unloaded, Assert.Throws<AggregateException>(root.Retire));
            Assert.Same(unloaded, Assert.Throws<AggregateException>(root.Retire));
            Assert.Equal(1, lease.Releases);
            Assert.Equal(1, notifier.Removals);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MainView_AttachmentObserverFailureKeepsEarlyLeaseAndSettledReleaseResult(bool failRelease)
        => WithUiAsync(() =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var root = fixture.CreateActivityRoot(app);
            var window = new Window { Content = root, Width = 640, Height = 700 };
            var attachFailure = new InvalidOperationException("Original attachment observer failed.");
            var releaseFailure = new InvalidOperationException("Original release observer failed.");
            IHostTopLevelLease? actualLease = null;
            InvalidOperationException? nestedRelease = null;
            var changes = 0;
            EventHandler observer = (_, _) =>
            {
                changes++;
                if (changes == 1)
                {
                    actualLease = Assert.IsAssignableFrom<IHostTopLevelLease>(GetField(root, "_hostLease"));
                    Assert.True(actualLease.IsCurrent);
                    throw attachFailure;
                }
                nestedRelease = Assert.Throws<InvalidOperationException>(actualLease!.Dispose);
                if (failRelease) throw releaseFailure;
            };
            fixture.Hosts.Changed += observer;
            try
            {
                Show(window);
                Assert.Same(attachFailure, Assert.Throws<InvalidOperationException>(() => InvokePrivate(root,
                    "OnLoaded", new Avalonia.Interactivity.RoutedEventArgs(Control.LoadedEvent, root))));
                Assert.Same(actualLease, GetField(root, "_hostLease"));
                Assert.Same(window, fixture.Hosts.Current);
                SetField(app, "_closing", true);
                if (failRelease)
                {
                    var failures = Assert.Throws<AggregateException>(() => InvokePrivate(app, "RetireRootViews"));
                    Assert.Contains(releaseFailure, failures.Flatten().InnerExceptions);
                    Assert.Contains(root, ActivityRoots(app));
                    Assert.Same(releaseFailure, Assert.Throws<InvalidOperationException>(root.Retire));
                    Assert.Same(releaseFailure, Assert.Throws<InvalidOperationException>(actualLease!.Dispose));
                }
                else
                {
                    InvokePrivate(app, "RetireRootViews");
                    Assert.Empty(ActivityRoots(app));
                    actualLease!.Dispose();
                }
                Assert.NotNull(nestedRelease);
                Assert.Contains("still in progress", nestedRelease.Message, StringComparison.Ordinal);
                Assert.Null(fixture.Hosts.Current);
                Assert.Equal(2, changes);
            }
            finally
            {
                fixture.Hosts.Changed -= observer;
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AttachmentPublisher_CannotResurrectDisposedLeaseOrOverwriteReentrantReplacement(bool replaceOwner)
        => WithUiAsync(() =>
        {
            var hosts = new HostTopLevelAccessor();
            var first = new Border();
            var second = new Border();
            var firstWindow = new Window { Content = first };
            var secondWindow = new Window { Content = second };
            IHostTopLevelLease? replacement = null;
            IHostTopLevelLease? transferred = null;
            try
            {
                Show(firstWindow);
                Show(secondWindow);
                using var original = hosts.Attach(first);
                Assert.Throws<InvalidOperationException>(() => hosts.Attach(second, lease =>
                {
                    transferred = lease;
                    if (replaceOwner) replacement = hosts.Attach(first);
                    else lease.Dispose();
                }));
                Assert.NotNull(transferred);
                Assert.False(transferred.IsCurrent);
                Assert.Same(firstWindow, hosts.Current);
                Assert.Equal(!replaceOwner, original.IsCurrent);
                if (replaceOwner) Assert.True(replacement!.IsCurrent);
            }
            finally
            {
                replacement?.Dispose();
                secondWindow.Close();
                firstWindow.Close();
            }
        });

    [Fact]
    public Task CompatibilityAttachmentFailure_RetainsOriginalAndCleanupErrorsWithFailedLease()
        => WithUiAsync(() =>
        {
            var hosts = new HostTopLevelAccessor();
            var root = new Border();
            var window = new Window { Content = root };
            var primary = new InvalidOperationException("Original attachment failure.");
            var cleanup = new InvalidOperationException("Original cleanup failure.");
            var calls = 0;
            EventHandler observer = (_, _) => throw (++calls == 1 ? primary : cleanup);
            hosts.Changed += observer;
            try
            {
                Show(window);
                var failure = Assert.Throws<AggregateException>(() => hosts.Attach(root));
                Assert.Equal(new Exception[] { primary, cleanup }, failure.InnerExceptions);
                var failedLease = Assert.IsAssignableFrom<IHostTopLevelLease>(failure.Data["FailedHostAttachmentLease"]);
                Assert.False(failedLease.IsCurrent);
                Assert.Same(cleanup, Assert.Throws<InvalidOperationException>(failedLease.Dispose));
                Assert.Null(hosts.Current);
                Assert.Equal(2, calls);
            }
            finally
            {
                hosts.Changed -= observer;
                window.Close();
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task RootReleaseInProgress_RefusesNestedRetirementAndRetainsOriginalResult(bool unload, bool failRelease)
        => WithUiAsync(() =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var root = fixture.CreateActivityRoot(app);
            var originalFailure = new InvalidOperationException("Original in-flight release failed.");
            InvalidOperationException? nestedFailure = null;
            var lease = new RecordingHostLease(() =>
            {
                nestedFailure = Assert.Throws<InvalidOperationException>(root.Retire);
                if (failRelease) throw originalFailure;
            });
            SetField(root, "_hostLease", lease);
            Action release = unload
                ? () => InvokePrivate(root, "OnUnloaded",
                    new Avalonia.Interactivity.RoutedEventArgs(Control.UnloadedEvent, root))
                : root.Retire;
            if (failRelease) Assert.Same(originalFailure, Assert.Throws<InvalidOperationException>(release));
            else release();
            Assert.NotNull(nestedFailure);
            Assert.Contains("still in progress", nestedFailure.Message, StringComparison.Ordinal);
            if (failRelease)
                Assert.Same(originalFailure, Assert.Throws<InvalidOperationException>(root.Retire));
            else root.Retire();
            Assert.True(IsRetired(root));
            Assert.Equal(1, lease.Releases);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReentrantAppRetirement_PublishesOnlyOriginalSettledResult(bool catchNestedRefusal)
        => WithUiAsync(async () =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var root = fixture.CreateActivityRoot(app);
            AggregateException? nestedRefusal = null;
            var lease = new RecordingHostLease(() =>
            {
                nestedRefusal = Assert.Throws<AggregateException>(() => InvokePrivate(app, "RetireRootViews"));
                if (!catchNestedRefusal) throw nestedRefusal;
            });
            SetField(root, "_hostLease", lease);
            SetField(app, "_closing", true);
            var work = new HeldDrainWork();
            var providerDisposals = 0;
            var profileReleases = 0;
            var shutdown = new AppShutdownCoordinator(work, [() => InvokePrivate(app, "RetireRootViews")],
                () => Task.CompletedTask, () => { providerDisposals++; return Task.CompletedTask; },
                () => profileReleases++);
            var completion = shutdown.CloseAsync();
            Assert.False(completion.IsCompleted);
            Assert.NotNull(nestedRefusal);
            Assert.Equal(1, work.AdmissionClosures);
            Assert.Equal(0, providerDisposals);
            Assert.Equal(0, profileReleases);
            Assert.Empty(Assert.IsType<HashSet<MainView>>(GetField(app, "_rootRetirementsInProgress")));
            work.Drain.SetResult();
            if (catchNestedRefusal)
            {
                await completion;
                Assert.Equal(1, profileReleases);
                Assert.Empty(ActivityRoots(app));
                Assert.Empty(Assert.IsType<Dictionary<MainView, Exception>>(GetField(app, "_rootRetirementFailures")));
                root.Retire();
            }
            else
            {
                var failure = await Assert.ThrowsAsync<AggregateException>(() => completion);
                Assert.Contains(nestedRefusal.InnerExceptions[0], failure.Flatten().InnerExceptions);
                Assert.Equal(0, profileReleases);
                Assert.Contains(root, ActivityRoots(app));
                Assert.Same(nestedRefusal, Assert.Throws<AggregateException>(root.Retire));
                var custody = Assert.IsType<ValueTuple<Exception, IHostTopLevelLease?, INotifyPropertyChanged?>>(
                    GetField(root, "_hostReleaseFailure"));
                Assert.Same(lease, custody.Item2);
                Assert.Same(nestedRefusal, custody.Item1);
            }
            Assert.Equal(1, providerDisposals);
            Assert.Equal(1, lease.Releases);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task UnloadedRelease_NestedAppRetirementPublishesOnlyOriginalSettledResult(bool catchNestedRefusal)
        => WithUiAsync(async () =>
        {
            using var fixture = new MainViewFixture();
            var app = new App();
            var root = fixture.CreateActivityRoot(app);
            AggregateException? nestedRefusal = null;
            var lease = new RecordingHostLease(() =>
            {
                nestedRefusal = Assert.Throws<AggregateException>(() => InvokePrivate(app, "RetireRootViews"));
                if (!catchNestedRefusal) throw nestedRefusal;
            });
            SetField(root, "_hostLease", lease);
            SetField(app, "_closing", true);
            Action unload = () => InvokePrivate(root, "OnUnloaded",
                new Avalonia.Interactivity.RoutedEventArgs(Control.UnloadedEvent, root));
            if (catchNestedRefusal) unload();
            else
            {
                var originalFailure = Assert.Throws<AggregateException>(unload);
                Assert.Same(nestedRefusal, originalFailure);
            }
            Assert.NotNull(nestedRefusal);
            Assert.Contains("still in progress", Assert.Single(nestedRefusal.InnerExceptions).Message,
                StringComparison.Ordinal);
            Assert.Empty(Assert.IsType<HashSet<MainView>>(GetField(app, "_rootRetirementsInProgress")));
            // The nested refusal is temporary; only the original release may settle it.
            Assert.Empty(Assert.IsType<Dictionary<MainView, Exception>>(GetField(app, "_rootRetirementFailures")));
            if (catchNestedRefusal) Assert.Empty(ActivityRoots(app));
            else Assert.Contains(root, ActivityRoots(app));

            var work = new HeldDrainWork();
            var providerDisposals = 0;
            var profileReleases = 0;
            var shutdown = new AppShutdownCoordinator(work, [() => InvokePrivate(app, "RetireRootViews")],
                () => Task.CompletedTask, () => { providerDisposals++; return Task.CompletedTask; },
                () => profileReleases++);
            var completion = shutdown.CloseAsync();
            Assert.False(completion.IsCompleted);
            Assert.Equal(1, work.AdmissionClosures);
            Assert.Equal(0, providerDisposals);
            Assert.Equal(0, profileReleases);
            work.Drain.SetResult();
            if (catchNestedRefusal)
            {
                await completion;
                Assert.Equal(1, profileReleases);
                Assert.Empty(ActivityRoots(app));
                Assert.Empty(Assert.IsType<Dictionary<MainView, Exception>>(GetField(app, "_rootRetirementFailures")));
                root.Retire();
            }
            else
            {
                var failure = await Assert.ThrowsAsync<AggregateException>(() => completion);
                Assert.Contains(nestedRefusal.InnerExceptions[0], failure.Flatten().InnerExceptions);
                Assert.Equal(0, profileReleases);
                Assert.Contains(root, ActivityRoots(app));
                Assert.Same(nestedRefusal, Assert.Throws<AggregateException>(root.Retire));
                Assert.Same(nestedRefusal,
                    Assert.IsType<Dictionary<MainView, Exception>>(GetField(app, "_rootRetirementFailures"))[root]);
                var custody = Assert.IsType<ValueTuple<Exception, IHostTopLevelLease?, INotifyPropertyChanged?>>(
                    GetField(root, "_hostReleaseFailure"));
                Assert.Same(lease, custody.Item2);
                Assert.Same(nestedRefusal, custody.Item1);
            }
            Assert.Equal(1, providerDisposals);
            Assert.Equal(1, lease.Releases);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ManagedCloseTask_JoinsRealProviderDisposalAfterWorkQuiescence(bool disposalFails)
        => WithUiAsync(async () =>
        {
            var work = new HeldDrainWork();
            var disposalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var allowDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var originalFailure = new InvalidOperationException("Original provider disposal failed.");
            var disposalCalls = 0;
            var profileReleases = 0;
            var services = new ServiceCollection();
            services.AddSingleton<OriginalCloseResource>(_ => new OriginalCloseResource(async () =>
            {
                disposalCalls++;
                disposalEntered.SetResult();
                await allowDisposal.Task;
                if (disposalFails) throw originalFailure;
            }));
            var provider = services.BuildServiceProvider();
            _ = provider.GetRequiredService<OriginalCloseResource>(); // Actual DI-owned resource.
            var shutdown = new AppShutdownCoordinator(work, [], () => Task.CompletedTask,
                () => provider.DisposeAsync().AsTask(), () => profileReleases++);
            Assert.Null(shutdown.ActualRetirementTask);
            var originalClose = shutdown.CloseAsync();
            Assert.Same(originalClose, shutdown.ActualRetirementTask);
            Assert.Same(originalClose, shutdown.CloseAsync());
            Assert.False(originalClose.IsCompleted);
            Assert.False(shutdown.IsQuiescent);
            Assert.Equal(0, disposalCalls);
            try
            {
                work.Drain.SetResult();
                await disposalEntered.Task;
                Assert.True(shutdown.IsQuiescent); // Actual work tail ended, actual DI tail has not.
                Assert.False(originalClose.IsCompleted);
                Assert.Equal(0, profileReleases);
                Assert.Equal(1, disposalCalls);
                allowDisposal.SetResult();
                if (disposalFails)
                {
                    var failure = await Assert.ThrowsAsync<AggregateException>(() => originalClose);
                    Assert.Contains(originalFailure, failure.Flatten().InnerExceptions);
                    Assert.True(originalClose.IsFaulted);
                    Assert.False(originalClose.IsCompletedSuccessfully);
                    Assert.Equal(0, profileReleases);
                }
                else
                {
                    await originalClose;
                    Assert.True(originalClose.IsCompletedSuccessfully);
                    Assert.Equal(1, profileReleases);
                }
                Assert.Same(originalClose, shutdown.ActualRetirementTask);
                Assert.Same(originalClose, shutdown.CloseAsync());
                Assert.Equal(1, work.AdmissionClosures);
                Assert.Equal(1, disposalCalls); // A second observer never retries DI disposal.
            }
            finally
            {
                work.Drain.TrySetResult();
                allowDisposal.TrySetResult();
                // Join the original graph even if an assertion failed; preserve its real error.
                try { await originalClose; }
                catch (Exception) when (originalClose.IsFaulted) { }
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FailedPreProviderStartupLeaseRelease_RefusesActualDesktopCloseWithoutRetry(bool releaseFails)
        => WithUiAsync(async () =>
        {
            var app = new App();
            var originalBodyFailure = new InvalidOperationException("Original pre-provider startup failed.");
            var originalReleaseFailure = new InvalidOperationException("Original startup lease release failed.");
            var releaseCalls = 0;
            var lease = new OriginalCloseLease(() =>
            {
                releaseCalls++;
                if (releaseFails) throw originalReleaseFailure;
            }); // Recording managed ownership only; no native/profile admission.
            SetField(app, "_closing", true);
            SetField(app, "_startupFailure", originalBodyFailure);
            SetField(app, "_profileLease", lease);
            var originalRetirement = (Task)InvokePrivate(app, "RetireFailedStartupAsync", originalBodyFailure)!;
            SetField(app, "_startupRetirement", originalRetirement);
            await originalRetirement; // Actual handler retains failure, rather than faulting this task.
            Assert.Null(GetField(app, "_provider"));
            Assert.Equal(1, releaseCalls);
            if (releaseFails)
            {
                Assert.Same(lease, GetField(app, "_profileLease"));
                var failures = Assert.IsType<AggregateException>(GetField(app, "_startupFailure"))
                    .Flatten().InnerExceptions;
                Assert.Contains(originalBodyFailure, failures);
                Assert.Contains(originalReleaseFailure, failures);
            }
            else
            {
                Assert.Null(GetField(app, "_profileLease"));
                Assert.Same(originalBodyFailure, GetField(app, "_startupFailure"));
            }
            var shutdownCalls = 0;
            app.ApplicationLifetime = RecordingServiceProxy.Create<
                Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime>((method, _) =>
                {
                    if (method.Name != "TryShutdown")
                        throw new InvalidOperationException($"Unexpected desktop lifetime operation: {method.Name}");
                    shutdownCalls++;
                    return true;
                });
            try
            {
                await (Task)InvokePrivate(app, "CompleteDesktopCloseAsync")!;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(releaseFails ? 0 : 1, shutdownCalls);
                Assert.Equal(!releaseFails, (bool)GetField(app, "_allowDesktopClose")!);
                Assert.Equal(1, releaseCalls); // No repeated disposal or fallback release.
                Assert.Same(originalRetirement, GetField(app, "_startupRetirement"));
                if (releaseFails) Assert.Same(lease, GetField(app, "_profileLease"));
            }
            finally { app.ApplicationLifetime = null; }
        });

    private sealed class OriginalCloseLease(Action release) : Innvt.Framework.Abstractions.Lifecycle.IProcessProfileLease
    {
        public void Dispose() => release();
    }

    private sealed class OriginalCloseResource(Func<Task> dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(dispose());
    }

    private static HashSet<MainView> ActivityRoots(App app)
        => (HashSet<MainView>)GetField(app, "_activityRootViews")!;

    private static bool IsRetired(MainView view) => (bool)GetField(view, "_retired")!;

    private static object? GetField(object target, string name)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    private static void SetField(object target, string name, object? value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static object? InvokePrivate(object target, string name, params object?[] arguments)
    {
        try
        {
            return target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(target, arguments);
        }
        catch (TargetInvocationException failure) when (failure.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure.InnerException).Throw();
            throw;
        }
    }

    private sealed class RecordingHostLease(Action release) : IHostTopLevelLease
    {
        public bool IsCurrent => true;
        public int Releases { get; private set; }
        public void Dispose() { Releases++; release(); }
    }

    private sealed class FailingNotifier(Exception failure) : INotifyPropertyChanged
    {
        public int Removals { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { Removals++; throw failure; }
        }
    }

    private sealed class RefusingServiceProvider : IServiceProvider
    {
        public int Calls { get; private set; }
        public object? GetService(Type serviceType)
        {
            Calls++;
            throw new InvalidOperationException("A closing or failed root must not resolve a provider.");
        }
    }

    private sealed class HeldDrainWork : IAppWorkLifetime
    {
        public TaskCompletionSource Drain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int AdmissionClosures { get; private set; }
        public bool IsClosing => AdmissionClosures != 0;
        public CancellationToken Stopping => CancellationToken.None;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
            => throw new InvalidOperationException("Retirement must use the original drain, not admit work.");
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
            => throw new InvalidOperationException("Retirement must use the original drain, not admit work.");
        public Task CloseAdmission() { AdmissionClosures++; return Drain.Task; }
        public Task RequestStop() => Task.CompletedTask;
        public Task CloseAsync() { CloseAdmission(); return Drain.Task; }
    }

    private static async Task WithUiAsync(Action verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HostTopLevelLifetimeTests));
        await session.Dispatch(verify, CancellationToken.None);
    }

    private static async Task WithUiAsync(Func<Task> verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HostTopLevelLifetimeTests));
        await session.Dispatch<bool>(async () =>
        {
            await verify();
            return true;
        }, CancellationToken.None);
    }

    private static void Show(Window window)
    {
        window.Show();
        window.UpdateLayout();
    }

    private static Window FeatureWindow(Control root, IStorageProvider? storage = null, IInsetsManager? insets = null)
    {
        var headless = PlatformManager.CreateWindow();
        var platform = RecordingServiceProxy.Create<IWindowImpl>((method, arguments) =>
        {
            if (method.Name == "TryGetFeature" && arguments is [Type feature])
            {
                if (feature == typeof(IStorageProvider)) return storage;
                if (feature == typeof(IInsetsManager)) return insets;
            }
            return method.Invoke(headless, arguments);
        });
        return new Window(platform) { Content = root, Width = 400, Height = 600 };
    }

    private static IStorageProvider Storage(List<string> calls)
    {
        return RecordingServiceProxy.Create<IStorageProvider>((method, _) => method.Name switch
        {
            "get_CanOpen" or "get_CanSave" => true,
            nameof(IStorageProvider.SaveFilePickerAsync) => Save(),
            nameof(IStorageProvider.OpenFilePickerAsync) => Open(),
            nameof(IDisposable.Dispose) => null,
            _ => throw new InvalidOperationException($"Unexpected storage call: {method.Name}"),
        });

        Task<IStorageFile?> Save()
        {
            calls.Add("save");
            return Task.FromResult<IStorageFile?>(null);
        }

        Task<IReadOnlyList<IStorageFile>> Open()
        {
            calls.Add("open");
            return Task.FromResult<IReadOnlyList<IStorageFile>>([]);
        }
    }

    private static IInsetsManager Insets(List<Color?> colors)
        => RecordingServiceProxy.Create<IInsetsManager>((method, arguments) =>
        {
            if (method.Name == "set_SystemBarColor")
            {
                colors.Add((Color?)arguments![0]);
                return null;
            }
            return method.Name switch
            {
                "get_SystemBarColor" => colors.LastOrDefault(),
                "get_SafeAreaPadding" => default(Thickness),
                "get_DisplaysEdgeToEdge" or "get_DisplayEdgeToEdgePreference" => false,
                "get_IsSystemBarVisible" => null,
                "set_DisplayEdgeToEdgePreference" or "set_IsSystemBarVisible"
                    or "add_SafeAreaChanged" or "remove_SafeAreaChanged" => null,
                _ => throw new InvalidOperationException($"Unexpected insets call: {method.Name}"),
            };
        });

    private sealed class MainViewFixture : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly INavigationService _navigation;
        public HostTopLevelAccessor Hosts { get; } = new();
        public NativeAccessRationaleState Rationale { get; }

        public MainViewFixture(INavigationService? navigation = null)
        {
            var localization = RecordingServiceProxy.Create<ILocalizationService>((method, arguments) =>
                method.Name == nameof(ILocalizationService.GetString) ? arguments![1]
                : throw new InvalidOperationException($"Unexpected localization call: {method.Name}"));
            Rationale = new NativeAccessRationaleState(localization);
            _navigation = navigation ?? RecordingServiceProxy.Create<INavigationService>((method, _) => method.Name switch
            {
                "add_CurrentViewChanged" or "remove_CurrentViewChanged"
                    or "add_BackRequestAvailabilityChanged" or "remove_BackRequestAvailabilityChanged" => null,
                _ => throw new InvalidOperationException($"Unexpected navigation call: {method.Name}"),
            });
            var lifecycle = RecordingServiceProxy.Create<IAppLifecycleCoordinator>((method, _) =>
                throw new InvalidOperationException($"Unexpected lifecycle call: {method.Name}"));
            _services = new ServiceCollection()
                .AddSingleton<IHostTopLevelAccessor>(Hosts)
                .AddSingleton<INativeAccessRationaleState>(Rationale)
                .AddSingleton(_navigation)
                .AddSingleton(lifecycle)
                .BuildServiceProvider();
        }

        public MainView CreateRoot(MainViewModel? model = null) => new(_services)
        {
            DataContext = model ?? new MainViewModel(_navigation, nativeAccessRationale: Rationale),
        };

        public MainViewModel CreateViewModel() => new(_navigation, nativeAccessRationale: Rationale);

        public MainView CreateActivityRoot(App app)
            => Assert.IsType<MainView>(InvokePrivate(app, "CreateActivityRootView", _services, CreateViewModel()));

        public void Dispose() => _services.Dispose();
    }
}
