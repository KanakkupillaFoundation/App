using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LoadingMotionTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, null, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, null, false)]
    [InlineData(true, null, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task InitialReducedOrUnknownPolicyShowsStaticLoadingWithoutAdmittingThemeLoops(
        bool agenda, bool? reduced, bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, reduced, dark, fixture =>
        {
            Assert.Contains("reduce-motion", fixture.Window.Classes);
            AssertLoadingState(fixture, motionAllowed: false);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ActiveKnownMotionAdmitsTheActualThemeAndRetainsTheExistingLoadingName(
        bool agenda, bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, dark, fixture =>
        {
            Assert.DoesNotContain("reduce-motion", fixture.Window.Classes);
            AssertLoadingState(fixture, motionAllowed: true);
            Assert.Equal(3d, fixture.Bar.Height);
            Assert.NotNull(fixture.Bar.Foreground);
            Assert.NotNull(fixture.StaticText.Foreground);
            Assert.True(double.IsFinite(fixture.StaticText.FontSize) && fixture.StaticText.FontSize > 0);
            Assert.Equal(Avalonia.Media.TextWrapping.Wrap, fixture.StaticText.TextWrapping);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidActiveObservationKeepsActualStaticFeedbackUntilUnchangedSuccessfulRefresh(bool agenda)
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        Task? dispatch = null;
        Task? disposal = null;
        Exception? observation = null;
        try
        {
            dispatch = session.Dispatch(() => WithView(agenda, false, false, fixture =>
            {
                var originalBar = fixture.Bar;
                var originalText = fixture.StaticText;
                var indicators = fixture.Indicators.ToArray();
                var loading = fixture.IsLoading();
                var refreshes = fixture.Source.Refreshes;
                var reads = fixture.Source.SnapshotReads;
                var callbacks = 0;
                var grantAtRefresh = true;
                var reductionAtRefresh = false;
                var failure = new InvalidOperationException("Original loading preference refresh failed");
                try
                {
                    AssertLoadingState(fixture, motionAllowed: true);
                    AssertOrdinaryDeterminate(fixture.Determinate);
                    fixture.Source.RefreshFailure = failure;
                    fixture.Source.RefreshEntered = () =>
                    {
                        callbacks++;
                        grantAtRefresh = fixture.Window.Classes.Contains("innvt-motion-enabled");
                        reductionAtRefresh = fixture.Window.Classes.Contains("reduce-motion");
                    };
                    fixture.Classes.SetActive(true);
                    Assert.Equal(1, callbacks);
                    Assert.False(grantAtRefresh);
                    Assert.True(reductionAtRefresh);
                    Assert.Equal(refreshes + 1, fixture.Source.Refreshes);
                    Assert.Equal(reads, fixture.Source.SnapshotReads);
                    Assert.Same(failure, Assert.Single(fixture.Failures));
                    Settle(fixture.Window);
                    Assert.Contains("reduce-motion", fixture.Window.Classes);
                    Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
                    AssertLoadingState(fixture, motionAllowed: false);
                    Assert.Same(indicators[0], TemplatePart<Border>(fixture.Bar, "IndeterminateProgressBarIndicator"));
                    Assert.Same(indicators[1], TemplatePart<Border>(fixture.Bar, "IndeterminateProgressBarIndicator2"));
                    AssertOrdinaryDeterminate(fixture.Determinate);
                    Assert.Equal(loading, fixture.IsLoading());
                    AssertNoDataEffects(fixture);
                    fixture.Source.RefreshEntered = null;
                    fixture.Source.Set(new(ReducedMotion: false)); // Same cached values cannot repair the failed refresh.
                    Settle(fixture.Window);
                    Assert.Equal(refreshes + 1, fixture.Source.Refreshes);
                    Assert.Equal(reads + 1, fixture.Source.SnapshotReads);
                    Assert.Same(failure, Assert.Single(fixture.Failures));
                    Assert.Contains("reduce-motion", fixture.Window.Classes);
                    Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
                    AssertLoadingState(fixture, motionAllowed: false);
                    Assert.Same(indicators[0], TemplatePart<Border>(fixture.Bar, "IndeterminateProgressBarIndicator"));
                    Assert.Same(indicators[1], TemplatePart<Border>(fixture.Bar, "IndeterminateProgressBarIndicator2"));
                    AssertOrdinaryDeterminate(fixture.Determinate);
                    Assert.Equal(loading, fixture.IsLoading());
                    AssertNoDataEffects(fixture);
                    fixture.Source.RefreshFailure = null;
                    fixture.Classes.SetActive(true);
                    Settle(fixture.Window);
                    Assert.Equal(refreshes + 2, fixture.Source.Refreshes);
                    Assert.Equal(reads + 2, fixture.Source.SnapshotReads);
                    Assert.Same(failure, Assert.Single(fixture.Failures));
                    Assert.Contains("innvt-motion-enabled", fixture.Window.Classes);
                    Assert.DoesNotContain("reduce-motion", fixture.Window.Classes);
                    AssertLoadingState(fixture, motionAllowed: true);
                    Assert.Same(indicators[0], TemplatePart<Border>(fixture.Bar, "IndeterminateProgressBarIndicator"));
                    Assert.Same(indicators[1], TemplatePart<Border>(fixture.Bar, "IndeterminateProgressBarIndicator2"));
                    Assert.Same(originalBar, fixture.View.FindControl<ProgressBar>("LoadingBar"));
                    Assert.Same(originalText, fixture.View.FindControl<TextBlock>("StaticLoadingText"));
                    AssertOrdinaryDeterminate(fixture.Determinate);
                    Assert.Equal(loading, fixture.IsLoading());
                    AssertNoDataEffects(fixture);
                }
                finally
                {
                    fixture.Source.RefreshEntered = null;
                    fixture.Source.RefreshFailure = null;
                }
            }), CancellationToken.None);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingLeaseStopsAndReadmitsBothIndicatorsWithoutChangingTheLoadOrData(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, false, fixture =>
        {
            var brush = fixture.Bar.Foreground;
            var originalIndicators = fixture.Indicators.ToArray();
            AssertLoadingState(fixture, motionAllowed: true);

            fixture.Source.Set(new(ReducedMotion: true));
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: false);
            fixture.Source.Set(new(ReducedMotion: null));
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: false);
            fixture.Source.Set(new(ReducedMotion: false));
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: true);

            fixture.Classes.SetActive(false);
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: false);
            fixture.Classes.SetActive(true);
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: true);
            Assert.Same(brush, fixture.Bar.Foreground);
            Assert.Same(originalIndicators[0], fixture.Indicators[0]);
            Assert.Same(originalIndicators[1], fixture.Indicators[1]);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task IsLoadingOwnsTheOuterVisibilityInEitherMotionState(bool agenda, bool reduced)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, reduced, false, fixture =>
        {
            AssertLoadingState(fixture, motionAllowed: !reduced);
            fixture.SetLoading(false);
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: !reduced, loading: false);
            fixture.SetLoading(true);
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: !reduced);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetachRemovesAnimatedValuesAndReattachUsesCurrentAncestorPolicy(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, false, fixture =>
        {
            AssertLoadingState(fixture, motionAllowed: true);
            fixture.Mount.Child = null;
            Settle(fixture.Window);
            Assert.Null(TopLevel.GetTopLevel(fixture.View));
            Assert.False(fixture.Bar.IsIndeterminate);
            // The existing template parts may retain their transforms after detach,
            // but neither may retain an effective animation-priority value.
            foreach (var indicator in fixture.Indicators)
                Assert.False(HasIndicatorAnimation(indicator));

            fixture.Source.Set(new(ReducedMotion: true));
            fixture.Mount.Child = fixture.View;
            InitializeTemplate(fixture.Bar);
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: false);
            fixture.Source.Set(new(ReducedMotion: false));
            Settle(fixture.Window);
            AssertLoadingState(fixture, motionAllowed: true);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoTopLevelUsesConservativeDefaultsInsteadOfTheFormerAncestorAdmission(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, false, fixture =>
        {
            AssertLoadingState(fixture, motionAllowed: true);
            var bar = fixture.Bar;
            var staticText = fixture.StaticText;
            fixture.Mount.Child = null;
            Settle(fixture.Window);
            Assert.Null(TopLevel.GetTopLevel(fixture.View));
            Assert.Null(TopLevel.GetTopLevel(bar));
            Assert.False(bar.IsIndeterminate);
            Assert.Equal(fixture.LoadingText, staticText.Text);
            Assert.Equal(fixture.LoadingName, AutomationProperties.GetName(bar));
            // Detach removes the application style ancestry. A raw IsVisible default
            // is not an attached surface or permission to retain an animated value.
            foreach (var indicator in fixture.Indicators)
                Assert.False(HasIndicatorAnimation(indicator));

            fixture.RootLease.Dispose();
            Assert.Null(fixture.Accessor.Current);
            Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
            fixture.Mount.Child = fixture.View;
            InitializeTemplate(bar);
            Settle(fixture.Window);
            Assert.Same(bar, fixture.View.FindControl<ProgressBar>("LoadingBar"));
            Assert.Same(staticText, fixture.View.FindControl<TextBlock>("StaticLoadingText"));
            AssertLoadingState(fixture, motionAllowed: false);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryDeterminateValuesRemainOutsideTheLoadingPolicy(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, false, fixture =>
        {
            AssertOrdinaryDeterminate(fixture.Determinate);
            fixture.Source.Set(new(ReducedMotion: true));
            Settle(fixture.Window);
            AssertOrdinaryDeterminate(fixture.Determinate);
            fixture.Source.Set(new(ReducedMotion: null));
            fixture.Classes.SetActive(false);
            Settle(fixture.Window);
            AssertOrdinaryDeterminate(fixture.Determinate);
            fixture.Source.Set(new(ReducedMotion: false));
            fixture.Classes.SetActive(true);
            Settle(fixture.Window);
            AssertOrdinaryDeterminate(fixture.Determinate);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingPublisherDoesNotTreatAnAbsentReductionClassAsPermission(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, false, fixture =>
        {
            Assert.DoesNotContain("reduce-motion", fixture.Window.Classes);
            Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
            AssertLoadingState(fixture, motionAllowed: false);
            AssertNoDataEffects(fixture);
        }, publishPolicy: false), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HighContrastUsesTheSameReductionPolicyAndDeniesMotion(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, false, false, fixture =>
        {
            fixture.Source.Set(new(ReducedMotion: false, HighContrast: true));
            Settle(fixture.Window);
            Assert.Contains("reduce-motion", fixture.Window.Classes);
            Assert.Contains("high-contrast", fixture.Window.Classes);
            Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
            AssertLoadingState(fixture, motionAllowed: false);
            fixture.Source.Set(new(ReducedMotion: false, HighContrast: false));
            Settle(fixture.Window);
            Assert.Contains("innvt-motion-enabled", fixture.Window.Classes);
            AssertLoadingState(fixture, motionAllowed: true);
            AssertNoDataEffects(fixture);
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReentrantSnapshotDuringCosmeticPublicationCannotGrantTheOlderPolicy(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, true, false, fixture =>
        {
            var replaced = false;
            NotifyCollectionChangedEventHandler observer = (_, _) =>
            {
                if (replaced || fixture.Window.Classes.Contains("reduce-motion")) return;
                replaced = true;
                fixture.Source.Set(new(ReducedMotion: true, HighContrast: true));
            };
            fixture.Window.Classes.CollectionChanged += observer;
            try
            {
                fixture.Source.Set(new(ReducedMotion: false));
                Settle(fixture.Window);
                Assert.True(replaced);
                Assert.Contains("reduce-motion", fixture.Window.Classes);
                Assert.Contains("high-contrast", fixture.Window.Classes);
                Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
                AssertLoadingState(fixture, motionAllowed: false);
                AssertNoDataEffects(fixture);
            }
            finally { fixture.Window.Classes.CollectionChanged -= observer; }
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReentrantRootReplacementDuringGrantCannotLeavePermissionOnTheRetiredRoot(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, true, false, fixture =>
        {
            var anchor = new Border();
            var replacement = new Window { Content = anchor, Width = 200, Height = 200 };
            IHostTopLevelLease? replacementLease = null;
            var replaced = false;
            NotifyCollectionChangedEventHandler observer = (_, _) =>
            {
                if (replaced || !fixture.Window.Classes.Contains("innvt-motion-enabled")) return;
                replaced = true;
                replacementLease = fixture.Accessor.Attach(anchor);
                fixture.Classes.SetActive(true);
            };
            try
            {
                replacement.Show();
                fixture.Classes.SetActive(true);
                fixture.Window.Classes.CollectionChanged += observer;
                fixture.Source.Set(new(ReducedMotion: false));
                Settle(fixture.Window);
                Assert.True(replaced);
                Assert.Same(replacement, fixture.Accessor.Current);
                Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
                Assert.Contains("innvt-motion-enabled", replacement.Classes);
                fixture.RootLease.Dispose(); // Retired attachment must not revoke the successor.
                Assert.Same(replacement, fixture.Accessor.Current);
                Assert.Contains("innvt-motion-enabled", replacement.Classes);
                AssertLoadingState(fixture, motionAllowed: false);
                AssertNoDataEffects(fixture);
            }
            finally
            {
                fixture.Window.Classes.CollectionChanged -= observer;
                replacementLease?.Dispose();
                Assert.DoesNotContain("innvt-motion-enabled", replacement.Classes);
                replacement.Close();
            }
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingGrantObserverRevokesOnlyItsCurrentPermissionAndKeepsStaticFeedback(bool agenda)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() => WithView(agenda, true, false, fixture =>
        {
            var failure = new InvalidOperationException("Synthetic class publication failure");
            var threw = false;
            NotifyCollectionChangedEventHandler observer = (_, _) =>
            {
                if (threw || !fixture.Window.Classes.Contains("innvt-motion-enabled")) return;
                threw = true;
                throw failure;
            };
            fixture.Window.Classes.CollectionChanged += observer;
            try
            {
                fixture.Source.Set(new(ReducedMotion: false));
                Settle(fixture.Window);
                Assert.True(threw);
                Assert.Same(failure, Assert.Single(fixture.Failures));
                Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
                AssertLoadingState(fixture, motionAllowed: false);
                AssertNoDataEffects(fixture);
            }
            finally { fixture.Window.Classes.CollectionChanged -= observer; }
        }), CancellationToken.None);
    }

    [Fact]
    public async Task ReleaseClearsPermissionInsteadOfRestoringAStaleGrantAndKeepsCosmeticBaselines()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        await session.Dispatch(() =>
        {
            var anchor = new Border();
            var window = new Window { Content = anchor, Width = 200, Height = 200 };
            window.Classes.Add("reduce-motion");
            window.Classes.Add("high-contrast");
            window.Classes.Add("innvt-motion-enabled");
            window.Classes.Add("unrelated");
            var accessor = new HostTopLevelAccessor();
            var source = new FakeSource(new(ReducedMotion: false, HighContrast: false));
            using var presenter = new PresentationPreferencesPresenter(source);
            using var classes = new PresentationClassLease(accessor, presenter);
            try
            {
                window.Show();
                using var rootLease = accessor.Attach(anchor);
                classes.SetActive(true);
                Assert.Contains("innvt-motion-enabled", window.Classes);
                Assert.DoesNotContain("reduce-motion", window.Classes);
                Assert.DoesNotContain("high-contrast", window.Classes);
                classes.Dispose();
                Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
                Assert.Contains("reduce-motion", window.Classes);
                Assert.Contains("high-contrast", window.Classes);
                Assert.Contains("unrelated", window.Classes);
                source.Set(new(ReducedMotion: false));
                classes.SetActive(true);
                Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QueuedRetiredCleanupCannotEraseTheSameRootSuccessorsPositivePermission()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(LoadingMotionTests));
        var failures = new List<Exception>();
        Task? disposal = null;
        try
        {
            await session.Dispatch(() =>
            {
                var anchor = new Border();
                var window = new Window { Content = anchor, Width = 200, Height = 200 };
                var accessor = new HostTopLevelAccessor();
                var oldSource = new FakeSource(new(ReducedMotion: false));
                var currentSource = new FakeSource(new(ReducedMotion: false));
                PresentationPreferencesPresenter? oldPresenter = null;
                PresentationPreferencesPresenter? currentPresenter = null;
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
                    currentPresenter = new PresentationPreferencesPresenter(currentSource);
                    window.Show();
                    shown = true;
                    rootLease = accessor.Attach(anchor);
                    old = new PresentationClassLease(accessor, oldPresenter);
                    old.SetActive(true);
                    Assert.Contains("innvt-motion-enabled", window.Classes);
                    OriginalUiBackgroundWork.Start(old.Dispose, out originalDisposer);
                    originalDisposer.GetAwaiter().GetResult();
                    Assert.Contains("innvt-motion-enabled", window.Classes); // The original cleanup is still queued.
                    current = new PresentationClassLease(accessor, currentPresenter);
                    current.SetActive(true);
                    Dispatcher.UIThread.RunJobs();
                    oldSource.Set(new(ReducedMotion: true));
                    old.SetActive(false);
                    Assert.Contains("innvt-motion-enabled", window.Classes);
                    Assert.DoesNotContain("reduce-motion", window.Classes);
                    current.Dispose();
                    Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
                    currentSource.Set(new(ReducedMotion: false));
                    Assert.DoesNotContain("innvt-motion-enabled", window.Classes);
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
                    if (currentPresenter is not null) Attempt(currentPresenter.Dispose);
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

    private static void AssertLoadingState(Fixture fixture, bool motionAllowed, bool loading = true)
    {
        Assert.Equal(loading, fixture.IsLoading());
        Assert.Equal(loading, fixture.Owner.IsVisible);
        Assert.Equal(motionAllowed, fixture.Bar.IsIndeterminate);
        Assert.Equal(motionAllowed, fixture.Bar.IsVisible);
        Assert.True(fixture.StaticText.IsVisible);
        Assert.Equal(loading && motionAllowed, fixture.Bar.IsEffectivelyVisible);
        Assert.Equal(loading, fixture.StaticText.IsEffectivelyVisible);
        if (loading && motionAllowed)
            Assert.True(fixture.StaticText.Bounds.Top >= fixture.Bar.Bounds.Bottom);
        Assert.Equal(fixture.LoadingName, AutomationProperties.GetName(fixture.Bar));
        Assert.Equal(fixture.LoadingName, AutomationProperties.GetName(fixture.StaticText));
        Assert.Equal(fixture.LoadingText, fixture.StaticText.Text);
        // No fabricated determinate percentage supplies the suppressed-motion feedback.
        Assert.Equal(0d, fixture.Bar.Value);
        AssertThemeAdmission(fixture, motionAllowed);
    }

    private static void AssertThemeAdmission(Fixture fixture, bool motionAllowed)
    {
        // The selected FluentAvalonia theme animates TranslateTransform.X on these
        // two actual horizontal template parts. Observe its effective bindings through
        // the public property diagnostic; no private frame count or identity is claimed.
        Assert.Equal(Avalonia.Layout.Orientation.Horizontal, fixture.Bar.Orientation);
        foreach (var indicator in fixture.Indicators)
            Assert.Equal(motionAllowed, HasIndicatorAnimation(indicator));
        foreach (var root in fixture.TemplateRoots)
            Assert.Null(root.Transitions);
    }

    private static bool HasIndicatorAnimation(Border indicator)
    {
        // A suppressed initial selector may never have created a transform. When an
        // animator has run, require its real group and exactly one translation target.
        if (indicator.RenderTransform is null) return false;
        var group = Assert.IsType<TransformGroup>(indicator.RenderTransform);
        var transform = Assert.Single(group.Children.OfType<TranslateTransform>());
        return transform.GetDiagnostic(TranslateTransform.XProperty).Priority == BindingPriority.Animation;
    }

    private static void AssertOrdinaryDeterminate(ProgressBar bar)
    {
        Assert.True(bar.IsVisible);
        Assert.False(bar.IsIndeterminate);
        Assert.Equal(10d, bar.Minimum);
        Assert.Equal(90d, bar.Maximum);
        Assert.Equal(37d, bar.Value);
        Assert.DoesNotContain("innvt-loading-progress", bar.Classes);
    }

    private static void AssertNoDataEffects(Fixture fixture)
    {
        Assert.Equal(0, fixture.Data.Calls);
        Assert.Equal(fixture.OriginalData, fixture.ReadData());
    }

    private static void WithView(bool agenda, bool? reduced, bool dark, Action<Fixture> verify,
        bool publishPolicy = true)
    {
        var source = new FakeSource(new(ReducedMotion: reduced));
        var accessor = new HostTopLevelAccessor();
        var failures = new List<Exception>();
        PresentationPreferencesPresenter? presenter = null;
        PresentationClassLease? classes = null;
        Border? mount = null;
        Window? window = null;
        IHostTopLevelLease? rootLease = null;
        Exception? observation = null;
        try
        {
            presenter = new PresentationPreferencesPresenter(source);
            classes = publishPolicy ? new PresentationClassLease(accessor, presenter, failures.Add) : null;
            mount = new Border();
            var determinate = new ProgressBar { Minimum = 10, Maximum = 90, Value = 37, Height = 3 };
            Grid.SetRow(determinate, 1);
            var host = new Grid { RowDefinitions = new("*,Auto"), Children = { mount, determinate } };
            window = new Window
            {
                Content = host,
                Width = 375,
                Height = 812,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            window.Show();
            rootLease = accessor.Attach(mount);
            classes?.SetActive(true);
            var data = new UnexpectedDataServices();
            UserControl view;
            Func<bool> isLoading;
            Action<bool> setLoading;
            Func<string[]> readData;
            if (agenda)
            {
                var model = new UnifiedAgendaViewModel(data, null!, null!, null!, TimeProvider.System)
                {
                    IsLoading = true,
                    SummaryText = "Retained local agenda summary",
                    DateRangeText = "Retained agenda date range",
                };
                view = new UnifiedAgendaView { DataContext = model };
                isLoading = () => model.IsLoading;
                setLoading = value => model.IsLoading = value;
                readData = () => [model.SummaryText, model.DateRangeText];
            }
            else
            {
                // No navigation/load command runs; unused action dependencies are deliberately
                // absent, while any reached data/guidance call fails and is counted.
                var model = new HomeViewModel(data, data, null!, new AppLockState(TimeProvider.System),
                    new NullAppReadinessReporter())
                {
                    IsLoading = true,
                    DashboardPeriodText = "Retained Home period",
                    NetWorthFormatted = "Retained recorded amount",
                };
                view = new HomeView { DataContext = model };
                isLoading = () => model.IsLoading;
                setLoading = value => model.IsLoading = value;
                readData = () => [model.DashboardPeriodText, model.NetWorthFormatted];
            }
            var originalData = readData();
            mount.Child = view;
            Settle(window);
            var owner = view.FindControl<Grid>("LoadingFeedback")!;
            var bar = view.FindControl<ProgressBar>("LoadingBar")!;
            var staticText = view.FindControl<TextBlock>("StaticLoadingText")!;
            Assert.NotNull(owner);
            Assert.NotNull(bar);
            Assert.NotNull(staticText);
            InitializeTemplate(bar);
            Settle(window);
            var indicators = new[]
            {
                TemplatePart<Border>(bar, "IndeterminateProgressBarIndicator"),
                TemplatePart<Border>(bar, "IndeterminateProgressBarIndicator2"),
            };
            var roots = new[] { TemplatePart<Panel>(bar, "DeterminateRoot"), TemplatePart<Panel>(bar, "IndeterminateRoot") };
            var name = agenda ? "Loading local agenda" : "Loading local Home overview";
            var text = agenda ? "Loading local agenda" : "Preparing your local wealth overview…";
            verify(new(source, classes, accessor, rootLease!, failures, window, mount, view, owner, bar, staticText, indicators, roots,
                determinate, data, isLoading, setLoading, readData, originalData, name, text));
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            var cleanup = new PresentationCleanup(observation);
            cleanup.Attempt(() => { source.RefreshEntered = null; source.RefreshFailure = null; });
            if (mount is { } ownedMount) cleanup.Attempt(() => ownedMount.Child = null);
            if (rootLease is not null) cleanup.Attempt(rootLease.Dispose);
            if (window is not null) cleanup.Attempt(window.Close);
            if (classes is not null) cleanup.Attempt(classes.Dispose);
            if (presenter is not null) cleanup.Attempt(presenter.Dispose);
            cleanup.ThrowIfFailed();
        }
    }

    private static void InitializeTemplate(ProgressBar bar)
    {
        // Ordinary public styling/template initialization is explicit for initially hidden bars.
        // Never attach a substitute test animation or use an internal animation clock.
        bar.ApplyStyling();
        bar.ApplyTemplate();
        foreach (var part in bar.GetTemplateDescendants().OfType<Control>())
            part.ApplyStyling();
    }

    private static T TemplatePart<T>(ProgressBar bar, string name) where T : Control
        => Assert.Single(bar.GetTemplateDescendants().OfType<T>(), control => control.Name == name);

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        // Process supported headless render/composition work, then its dispatcher callbacks.
        // These ticks use real elapsed time; no duration or interpolation is asserted.
        for (var frame = 0; frame < 2; frame++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
        window.UpdateLayout();
    }

    private sealed record Fixture(FakeSource Source, PresentationClassLease? PolicyClasses,
        HostTopLevelAccessor Accessor, IHostTopLevelLease RootLease, List<Exception> Failures, Window Window,
        Border Mount, UserControl View, Grid Owner, ProgressBar Bar, TextBlock StaticText,
        Border[] Indicators, Panel[] TemplateRoots, ProgressBar Determinate, UnexpectedDataServices Data,
        Func<bool> IsLoading, Action<bool> SetLoading, Func<string[]> ReadData, string[] OriginalData,
        string LoadingName, string LoadingText)
    {
        public PresentationClassLease Classes => PolicyClasses ??
            throw new Xunit.Sdk.XunitException("This case intentionally has no policy publisher.");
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

    private sealed class UnexpectedDataServices : IPhaseOneDashboardService, IUnifiedAgendaService, ILiteracyContentService
    {
        public int Calls { get; private set; }
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Unexpected<Task<DashboardSummaryDto>>();
        public Task<UnifiedAgendaDto> GetAsync(DateOnly anchorDate, AgendaPeriod period, CancellationToken ct = default)
            => Unexpected<Task<UnifiedAgendaDto>>();
        public string GetInlineGuidance(string key) => Unexpected<string>();
        private T Unexpected<T>()
        {
            Calls++;
            throw new Xunit.Sdk.XunitException("Presentation policy invoked a local data or guidance service.");
        }
    }
}
