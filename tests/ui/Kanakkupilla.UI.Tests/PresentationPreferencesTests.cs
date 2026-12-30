using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class PresentationPreferencesTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(null, null, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(false, null, false, false)]
    public async Task CachedNullableProjectionDoesNotQueryAgain(
        bool? motion, bool? contrast, bool expectedMotion, bool expectedContrast)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        await session.Dispatch(() =>
        {
            var source = new FakeSource(new(motion, HighContrast: contrast));
            using var presenter = new PresentationPreferencesPresenter(source);
            var reads = source.SnapshotReads;
            var refreshes = source.Refreshes;
            var snapshot = presenter.Snapshot;
            Assert.Equal(new PresentationPreferenceFlags(expectedMotion, expectedContrast), snapshot.Presentation);
            Assert.Same(snapshot, presenter.Snapshot);
            Assert.Equal(snapshot.Preferences, presenter.Snapshot.Preferences);
            Assert.Equal(reads, source.SnapshotReads);
            Assert.Equal(refreshes, source.Refreshes);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReentrantRootReplacementStopsOldSecondClassMutation()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        await session.Dispatch(() =>
        {
            var accessor = new HostTopLevelAccessor();
            var firstRoot = new Border();
            var secondRoot = new Border();
            var first = new Window { Content = firstRoot, Width = 200, Height = 200 };
            var second = new Window { Content = secondRoot, Width = 200, Height = 200 };
            var source = new FakeSource(new(false, HighContrast: false));
            using var presenter = new PresentationPreferencesPresenter(source);
            using var classes = new PresentationClassLease(accessor, presenter);
            IHostTopLevelLease? replacement = null;
            var replaced = false;
            NotifyCollectionChangedEventHandler onClasses = (_, _) =>
            {
                if (replaced || !first.Classes.Contains("reduce-motion")) return;
                replaced = true;
                replacement = accessor.Attach(secondRoot);
            };
            try
            {
                first.Show();
                second.Show();
                using var original = accessor.Attach(firstRoot);
                classes.SetActive(true);
                first.Classes.CollectionChanged += onClasses;
                source.Set(new(true, HighContrast: true));

                Assert.True(replaced);
                Assert.Same(second, accessor.Current);
                Assert.DoesNotContain("reduce-motion", first.Classes);
                Assert.DoesNotContain("high-contrast", first.Classes);
                Assert.Contains("reduce-motion", second.Classes);
                Assert.Contains("high-contrast", second.Classes);
                original.Dispose(); // Old host lease cannot detach the replacement.
                Assert.Same(second, accessor.Current);
                replacement!.Dispose();
                Assert.Null(accessor.Current);
                Assert.DoesNotContain("reduce-motion", second.Classes);
                Assert.DoesNotContain("high-contrast", second.Classes);
                source.Set(new(false, HighContrast: true));
                Assert.DoesNotContain("high-contrast", first.Classes);
                Assert.DoesNotContain("high-contrast", second.Classes);
            }
            finally
            {
                first.Classes.CollectionChanged -= onClasses;
                replacement?.Dispose();
                first.Close();
                second.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReentrantNewSnapshotStopsOldSecondClassMutation()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        await session.Dispatch(() =>
        {
            var root = new Border();
            var window = new Window { Content = root, Width = 200, Height = 200 };
            var accessor = new HostTopLevelAccessor();
            var source = new FakeSource(new(false, HighContrast: false));
            using var presenter = new PresentationPreferencesPresenter(source);
            using var classes = new PresentationClassLease(accessor, presenter);
            var replaced = false;
            NotifyCollectionChangedEventHandler onClasses = (_, _) =>
            {
                if (replaced || !window.Classes.Contains("reduce-motion")) return;
                replaced = true;
                source.Set(new(false, HighContrast: false));
            };
            try
            {
                window.Show();
                using var rootLease = accessor.Attach(root);
                classes.SetActive(true);
                window.Classes.CollectionChanged += onClasses;
                source.Set(new(true, HighContrast: true));
                Assert.True(replaced);
                Assert.Contains("reduce-motion", window.Classes);
                Assert.False(presenter.Snapshot.IsObservationCurrent);
                Assert.DoesNotContain("high-contrast", window.Classes);
                Assert.Same(window, accessor.Current);
            }
            finally
            {
                window.Classes.CollectionChanged -= onClasses;
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QueuedOldCleanupCannotEraseSameRootSuccessor()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        var failures = new List<Exception>();
        Task? disposal = null;
        try
        {
            await session.Dispatch(() =>
            {
                var root = new Border();
                var window = new Window { Content = root, Width = 200, Height = 200 };
                window.Classes.Add("unrelated");
                var accessor = new HostTopLevelAccessor();
                var oldSource = new FakeSource(new(true, HighContrast: false));
                var newSource = new FakeSource(new(false, HighContrast: true));
                PresentationPreferencesPresenter? oldPresenter = null;
                PresentationPreferencesPresenter? newPresenter = null;
                IHostTopLevelLease? rootLease = null;
                PresentationClassLease? old = null;
                PresentationClassLease? current = null;
                Task? originalDisposer = null;
                var shown = false;
                var closed = false;
                EventHandler onClosed = (_, _) => closed = true;
                window.Closed += onClosed;
                try
                {
                    oldPresenter = new PresentationPreferencesPresenter(oldSource);
                    newPresenter = new PresentationPreferencesPresenter(newSource);
                    window.Show();
                    shown = true;
                    rootLease = accessor.Attach(root);
                    old = new PresentationClassLease(accessor, oldPresenter);
                    old.SetActive(true);
                    Assert.Contains("reduce-motion", window.Classes);
                    // UI is occupied: off-thread disposal queues only the old baseline cleanup.
                    OriginalUiBackgroundWork.Start(old.Dispose, out originalDisposer);
                    originalDisposer.GetAwaiter().GetResult();
                    Assert.Contains("reduce-motion", window.Classes); // The original cleanup is still queued.
                    current = new PresentationClassLease(accessor, newPresenter);
                    current.SetActive(true);
                    Dispatcher.UIThread.RunJobs();
                    oldSource.Set(new(true, HighContrast: false));
                    old.SetActive(false);
                    Assert.Contains("reduce-motion", window.Classes);
                    Assert.Contains("high-contrast", window.Classes);
                    Assert.Contains("unrelated", window.Classes);

                    current.Dispose();
                    current.Dispose();
                    Assert.DoesNotContain("reduce-motion", window.Classes);
                    Assert.DoesNotContain("high-contrast", window.Classes);
                    Assert.Contains("unrelated", window.Classes);
                    newSource.Set(new(true, HighContrast: true));
                    Assert.DoesNotContain("reduce-motion", window.Classes);
                    Assert.DoesNotContain("high-contrast", window.Classes);
                }
                catch (Exception failure) { RetainFailure(failure); }
                finally
                {
                    if (originalDisposer is { } original)
                        Attempt(() => original.GetAwaiter().GetResult());
                    Attempt(() => Dispatcher.UIThread.RunJobs());
                    foreach (var owner in new IDisposable?[] { current, old, rootLease })
                        if (owner is not null) Attempt(owner.Dispose);
                    Attempt(window.Close);
                    if (shown && !closed)
                        RetainFailure(new InvalidOperationException("The original fixture window did not close."));
                    window.Closed -= onClosed;
                    if (newPresenter is not null) Attempt(newPresenter.Dispose);
                    if (oldPresenter is not null) Attempt(oldPresenter.Dispose);
                }
            }, CancellationToken.None);
        }
        catch (Exception failure) { RetainFailure(failure); }
        finally
        {
            try { disposal = session.DisposeAsync().AsTask(); }
            catch (Exception failure) { RetainFailure(failure); }
            Exception? observationFailure = failures.Count switch
            {
                0 => null,
                1 => failures[0],
                _ => new AggregateException("Original queued-cleanup observation and settlement failed.", failures),
            };
            await OriginalUiTaskSettlement.JoinAsync(observationFailure, [disposal]);
        }

        void RetainFailure(Exception failure)
        {
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        }

        void Attempt(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception failure) { RetainFailure(failure); }
        }
    }

    [Fact]
    public async Task InvalidActiveObservationUsesChangedBeforeRefreshAndCannotBeRepairedByLateCacheEvent()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        Task? dispatch = null;
        Task? disposal = null;
        Exception? observation = null;
        try
        {
            dispatch = session.Dispatch(() =>
            {
                var root = new Border();
                var window = new Window { Content = root, Width = 200, Height = 200 };
                var accessor = new HostTopLevelAccessor();
                var source = new FakeSource(new(false, HighContrast: false));
                var failures = new List<Exception>();
                PresentationPreferencesPresenter? presenter = null;
                PresentationClassLease? classes = null;
                IHostTopLevelLease? rootLease = null;
                Exception? first = null;
                try
                {
                    var actualPresenter = presenter = new PresentationPreferencesPresenter(source);
                    window.Show();
                    rootLease = accessor.Attach(root);
                    var actualClasses = classes = new PresentationClassLease(accessor, actualPresenter, failures.Add);
                    actualClasses.SetActive(true);
                    var original = actualPresenter.Snapshot;
                    Assert.True(original.IsObservationCurrent);
                    Assert.True(original.IsActive);
                    Assert.False(original.Presentation.SystemReduceMotion);
                    Assert.False(original.Presentation.HighContrast);
                    Assert.Contains("innvt-motion-enabled", window.Classes);
                    var refreshes = source.Refreshes;
                    var reads = source.SnapshotReads;
                    var callbacks = 0;
                    SystemPresentationPreferencesState<PresentationPreferenceFlags>? atRefresh = null;
                    var grantAtRefresh = true;
                    var reductionAtRefresh = false;
                    var failure = source.RefreshFailure = new InvalidOperationException("Original active refresh failed");
                    source.RefreshEntered = () =>
                    {
                        callbacks++;
                        atRefresh = actualPresenter.Snapshot;
                        grantAtRefresh = window.Classes.Contains("innvt-motion-enabled");
                        reductionAtRefresh = window.Classes.Contains("reduce-motion");
                    }; // Record facts here; diagnostic handling cannot swallow a callback assertion.
                    actualClasses.SetActive(true);
                    Assert.Equal(1, callbacks);
                    Assert.Equal(refreshes + 1, source.Refreshes);
                    Assert.Equal(reads, source.SnapshotReads);
                    Assert.Same(failure, Assert.Single(failures));
                    var observed = Assert.IsType<SystemPresentationPreferencesState<PresentationPreferenceFlags>>(atRefresh);
                    Assert.False(observed.IsObservationCurrent);
                    Assert.True(observed.IsActive);
                    Assert.Equal(original.Preferences, observed.Preferences);
                    Assert.Equal(original.Presentation, observed.Presentation);
                    Assert.False(grantAtRefresh);
                    Assert.True(reductionAtRefresh);
                    Assert.Same(observed, actualPresenter.Snapshot);
                    Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
                    Assert.Contains("reduce-motion", window.Classes);
                    Assert.DoesNotContain("high-contrast", window.Classes);
                    Assert.Same(window, accessor.Current);
                    source.RefreshEntered = null;
                    source.Set(original.Preferences); // A cache event is not a returned explicit refresh.
                    Assert.Equal(refreshes + 1, source.Refreshes);
                    Assert.Equal(reads + 1, source.SnapshotReads);
                    Assert.False(actualPresenter.Snapshot.IsObservationCurrent);
                    Assert.True(actualPresenter.Snapshot.IsActive);
                    Assert.Equal(original.Preferences, actualPresenter.Snapshot.Preferences);
                    Assert.Equal(original.Presentation, actualPresenter.Snapshot.Presentation);
                    Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
                    Assert.Contains("reduce-motion", window.Classes);
                    Assert.Same(failure, Assert.Single(failures));
                    source.RefreshFailure = null;
                    actualClasses.SetActive(true);
                    Assert.Equal(refreshes + 2, source.Refreshes);
                    Assert.Equal(reads + 2, source.SnapshotReads);
                    Assert.True(actualPresenter.Snapshot.IsObservationCurrent);
                    Assert.Equal(original.Preferences, actualPresenter.Snapshot.Preferences);
                    Assert.Equal(original.Presentation, actualPresenter.Snapshot.Presentation);
                    Assert.Contains("innvt-motion-enabled", window.Classes);
                    Assert.DoesNotContain("reduce-motion", window.Classes);
                    Assert.Same(window, accessor.Current);
                    Assert.Same(failure, Assert.Single(failures));
                }
                catch (Exception failure) { first = failure; }
                finally
                {
                    var cleanup = new PresentationCleanup(first);
                    cleanup.Attempt(() => { source.RefreshEntered = null; source.RefreshFailure = null; });
                    if (classes is not null) cleanup.Attempt(classes.Dispose);
                    if (rootLease is not null) cleanup.Attempt(rootLease.Dispose);
                    cleanup.Attempt(window.Close);
                    if (presenter is not null) cleanup.Attempt(presenter.Dispose);
                    cleanup.ThrowIfFailed();
                }
            }, CancellationToken.None);
            await dispatch;
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            var cleanup = new PresentationCleanup(observation);
            cleanup.Attempt(() => disposal = session.DisposeAsync().AsTask());
            Exception? first = null;
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure) { first = failure; }
            await OriginalUiTaskSettlement.JoinAsync(first, [dispatch, disposal]);
        }
    }

    [Fact]
    public async Task EarlierChangedFailureStillGetsConservativeFinallyRead()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        Task? dispatch = null;
        Task? disposal = null;
        Exception? observation = null;
        try
        {
            dispatch = session.Dispatch(() =>
            {
                var root = new Border();
                var window = new Window { Content = root, Width = 200, Height = 200 };
                var accessor = new HostTopLevelAccessor();
                var source = new FakeSource(new(false, HighContrast: false));
                var failures = new List<Exception>();
                PresentationPreferencesPresenter? presenter = null;
                PresentationClassLease? classes = null;
                IHostTopLevelLease? rootLease = null;
                var armed = false;
                var signals = 0;
                var subscriberAttempted = false;
                var signalFailure = new InvalidOperationException("Original earlier Changed failure");
                EventHandler earlier = (_, _) =>
                {
                    if (!armed) return;
                    armed = false;
                    signals++;
                    throw signalFailure;
                };
                Exception? first = null;
                try
                {
                    var actualPresenter = presenter = new PresentationPreferencesPresenter(source);
                    subscriberAttempted = true;
                    actualPresenter.Changed += earlier; // Before lease subscription, but unarmed during setup.
                    window.Show();
                    rootLease = accessor.Attach(root);
                    var actualClasses = classes = new PresentationClassLease(accessor, actualPresenter, failures.Add);
                    actualClasses.SetActive(true);
                    var original = actualPresenter.Snapshot;
                    Assert.True(original.IsObservationCurrent);
                    Assert.Contains("innvt-motion-enabled", window.Classes);
                    Assert.DoesNotContain("reduce-motion", window.Classes);
                    var refreshes = source.Refreshes;
                    var reads = source.SnapshotReads;
                    var nativeEntries = 0;
                    SystemPresentationPreferencesState<PresentationPreferenceFlags>? atRefresh = null;
                    source.RefreshEntered = () => { nativeEntries++; atRefresh = actualPresenter.Snapshot; };
                    var nativeFailure = source.RefreshFailure = new InvalidOperationException("Original refresh after signal failure");
                    armed = true;
                    actualClasses.SetActive(true);
                    Assert.Equal(1, signals);
                    Assert.Equal(1, nativeEntries); // The earlier signal failure did not skip the actual refresh.
                    Assert.Equal(refreshes + 1, source.Refreshes);
                    Assert.Equal(reads, source.SnapshotReads);
                    var aggregate = Assert.IsType<AggregateException>(Assert.Single(failures));
                    Assert.Collection(aggregate.InnerExceptions,
                        error => Assert.Same(signalFailure, error),
                        error => Assert.Same(nativeFailure, error));
                    var observed = Assert.IsType<SystemPresentationPreferencesState<PresentationPreferenceFlags>>(atRefresh);
                    Assert.False(observed.IsObservationCurrent);
                    Assert.Equal(original.Preferences, observed.Preferences);
                    Assert.Equal(original.Presentation, observed.Presentation);
                    // The earlier subscriber blocked notification: denial is required AFTER SetActive's finally pull.
                    Assert.False(actualPresenter.Snapshot.IsObservationCurrent);
                    Assert.True(actualPresenter.Snapshot.IsActive);
                    Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
                    Assert.Contains("reduce-motion", window.Classes);
                    Assert.DoesNotContain("high-contrast", window.Classes);
                    Assert.Same(window, accessor.Current);
                    armed = false;
                    source.RefreshEntered = null;
                    source.RefreshFailure = null;
                    actualClasses.SetActive(true);
                    Assert.Equal(refreshes + 2, source.Refreshes);
                    Assert.Equal(reads + 1, source.SnapshotReads);
                    Assert.True(actualPresenter.Snapshot.IsObservationCurrent);
                    Assert.Equal(original.Preferences, actualPresenter.Snapshot.Preferences);
                    Assert.Equal(original.Presentation, actualPresenter.Snapshot.Presentation);
                    Assert.Contains("innvt-motion-enabled", window.Classes);
                    Assert.DoesNotContain("reduce-motion", window.Classes);
                    Assert.Same(aggregate, Assert.Single(failures));
                    Assert.Equal(1, signals);
                }
                catch (Exception failure) { first = failure; }
                finally
                {
                    armed = false;
                    var cleanup = new PresentationCleanup(first);
                    cleanup.Attempt(() => { source.RefreshEntered = null; source.RefreshFailure = null; });
                    if (subscriberAttempted && presenter is { } ownedPresenter)
                        cleanup.Attempt(() => ownedPresenter.Changed -= earlier);
                    if (classes is not null) cleanup.Attempt(classes.Dispose);
                    if (rootLease is not null) cleanup.Attempt(rootLease.Dispose);
                    cleanup.Attempt(window.Close);
                    if (presenter is not null) cleanup.Attempt(presenter.Dispose);
                    cleanup.ThrowIfFailed();
                }
            }, CancellationToken.None);
            await dispatch;
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            var cleanup = new PresentationCleanup(observation);
            cleanup.Attempt(() => disposal = session.DisposeAsync().AsTask());
            Exception? first = null;
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure) { first = failure; }
            await OriginalUiTaskSettlement.JoinAsync(first, [dispatch, disposal]);
        }
    }

    [Fact]
    public async Task FailedNativeRefreshStillAppliesCachedInactiveState()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        await session.Dispatch(() =>
        {
            var root = new Border();
            var window = new Window { Content = root, Width = 200, Height = 200 };
            var accessor = new HostTopLevelAccessor();
            var source = new FakeSource(new(false, HighContrast: false));
            using var presenter = new PresentationPreferencesPresenter(source);
            var failures = new List<Exception>();
            try
            {
                window.Show();
                using var rootLease = accessor.Attach(root);
                using var classes = new PresentationClassLease(accessor, presenter, failures.Add);
                classes.SetActive(true);
                Assert.DoesNotContain("reduce-motion", window.Classes);
                var failure = source.RefreshFailure = new InvalidOperationException("Unavailable observation");
                classes.SetActive(false);
                Assert.False(presenter.Snapshot.IsActive);
                Assert.Contains("reduce-motion", window.Classes);
                Assert.Same(failure, Assert.Single(failures));
                Assert.DoesNotContain("high-contrast", window.Classes);
                source.RefreshFailure = null;
                classes.SetActive(true);
                Assert.DoesNotContain("reduce-motion", window.Classes);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CurrentRootPreferencesKeepProductThemeFocusDisabledAndFontResources(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        await session.Dispatch(() =>
        {
            var button = new StateButton { Content = "Account action", Classes = { "HomeOverviewTile" } };
            var window = new Window
            {
                Content = button,
                Width = 400,
                Height = 200,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            var accessor = new HostTopLevelAccessor();
            var source = new FakeSource(new(false, HighContrast: false));
            using var presenter = new PresentationPreferencesPresenter(source);
            var app = Avalonia.Application.Current!;
            Assert.True(app.TryFindResource("App.AppliedFontScale", out var fontScale));
            try
            {
                window.Show();
                using var rootLease = accessor.Attach(button);
                using var classes = new PresentationClassLease(accessor, presenter);
                classes.SetActive(true);
                window.UpdateLayout();
                button.ApplyTemplate();
                var part = Assert.Single(button.GetTemplateDescendants().OfType<ContentPresenter>(),
                    control => control.Name == "PART_ContentPresenter");
                var originalBackground = Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color;
                // InnvtTheme supplies default Button transitions in normal mode, cleared under .reduce-motion, and restored afterward.
                var originalTransitions = button.Transitions;
                Assert.NotNull(originalTransitions);

                source.Set(new(null, HighContrast: true));
                window.UpdateLayout();
                Assert.Contains("reduce-motion", window.Classes);
                Assert.Contains("high-contrast", window.Classes);
                Assert.Null(button.Transitions);
                Assert.Equal(originalBackground, Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color);
                Assert.Equal(originalBackground, Assert.IsAssignableFrom<ISolidColorBrush>(ResolvedBackground(part)).Color);
                Assert.Equal(new Thickness(2), part.BorderThickness);
                AssertResourceBrush("InnvtTextBrush", part.BorderBrush);

                button.SetFocusVisible(true);
                window.UpdateLayout();
                AssertResourceBrush("InnvtFocusBrush", part.BorderBrush);
                button.SetFocusVisible(false);
                button.IsEnabled = false;
                window.UpdateLayout();
                AssertResourceBrush("InnvtDisabledBrush", part.Foreground);
                AssertResourceBrush("InnvtRaisedSurfaceBrush", ResolvedBackground(part));
                Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, window.RequestedThemeVariant);
                Assert.True(app.TryFindResource("App.AppliedFontScale", out var retainedFontScale));
                Assert.Equal(fontScale, retainedFontScale);

                button.IsEnabled = true;
                source.Set(new(false, HighContrast: false));
                window.UpdateLayout();
                Assert.DoesNotContain("reduce-motion", window.Classes);
                Assert.DoesNotContain("high-contrast", window.Classes);
                Assert.Same(originalTransitions, button.Transitions);
                Assert.Equal(originalBackground, Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color);
            }
            finally { window.Close(); }

            void AssertResourceBrush(string key, IBrush? actual)
            {
                Assert.True(app.Resources.TryGetResource(key, window.ActualThemeVariant, out var expected));
                Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(expected).Color,
                    Assert.IsAssignableFrom<ISolidColorBrush>(actual).Color);
            }
        }, CancellationToken.None);
    }

    // Compare the configured palette destination; the provider animates Background for 83ms.
    // This does not assert that a rendering clock has completed the transition.
    private static IBrush? ResolvedBackground(ContentPresenter presenter)
    {
        var background = presenter.GetBaseValue(ContentPresenter.BackgroundProperty);
        Assert.True(background.HasValue);
        return background.Value;
    }

    private sealed class FakeSource(SystemPresentationPreferencesSnapshot initial)
        : ISystemPresentationPreferencesSource
    {
        private SystemPresentationPreferencesSnapshot _snapshot = initial;
        public int SnapshotReads { get; private set; }
        public int Refreshes { get; private set; }
        public Exception? RefreshFailure { get; set; }
        public Action? RefreshEntered { get; set; }
        public SystemPresentationPreferencesSnapshot Snapshot { get { SnapshotReads++; return _snapshot; } }
        public event EventHandler? Changed;
        public void Refresh()
        {
            Refreshes++;
            RefreshEntered?.Invoke();
            if (RefreshFailure is not null) throw RefreshFailure;
        }
        public void Set(SystemPresentationPreferencesSnapshot snapshot)
        {
            _snapshot = snapshot;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public void Dispose() { }
    }

    private sealed class StateButton : Button
    {
        protected override Type StyleKeyOverride => typeof(Button);
        public void SetFocusVisible(bool value) => PseudoClasses.Set(":focus-visible", value);
    }

    [Fact]
    public async Task PresentationPreferencesPresenter_Deduplicates_Unchanged_Notifications()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(PresentationPreferencesTests));
        await session.Dispatch(() =>
        {
            var root = new Border();
            var window = new Window { Content = root, Width = 200, Height = 200 };
            var accessor = new HostTopLevelAccessor();
            var source = new FakeSource(new(false, HighContrast: false));
            using var presenter = new PresentationPreferencesPresenter(source);
            var changedCount = 0;
            presenter.Changed += (_, _) => changedCount++;

            try
            {
                window.Show();
                using var rootLease = accessor.Attach(root);
                using var classes = new PresentationClassLease(accessor, presenter);
                classes.SetActive(true);
                changedCount = 0;

                // Repeated identical source notifications must be deduplicated cleanly.
                source.Set(new(false, HighContrast: false));
                source.Set(new(false, HighContrast: false));
                Assert.Equal(0, changedCount);

                // An actual preference change notifies once (invalidate + commit); repeating it does not notify again.
                source.Set(new(true, HighContrast: false));
                var afterFirstChange = changedCount;
                Assert.True(afterFirstChange > 0);
                source.Set(new(true, HighContrast: false));
                source.Set(new(true, HighContrast: false));
                Assert.Equal(afterFirstChange, changedCount);

                source.Set(new(true, HighContrast: true));
                var afterSecondChange = changedCount;
                Assert.True(afterSecondChange > afterFirstChange);
                source.Set(new(true, HighContrast: true));
                source.Set(new(true, HighContrast: true));
                Assert.Equal(afterSecondChange, changedCount);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
