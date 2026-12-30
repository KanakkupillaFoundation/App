using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Innvt.Framework.Abstractions.Presentation;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class OnboardingMotionTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public async Task InitialReducedUnknownOrMissingPublisherKeepsMeaningfulLoadingFeedback(
        bool? reduced, bool dark, bool publishPolicy)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(OnboardingMotionTests));
        await session.Dispatch(() => WithView(reduced, dark, fixture =>
        {
            if (publishPolicy) Assert.Contains("reduce-motion", fixture.Window.Classes);
            Assert.DoesNotContain("innvt-motion-enabled", fixture.Window.Classes);
            AssertAdmission(fixture, expected: false);
            AssertLoadingFeedback(fixture);
        }, publishPolicy), CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingPolicyStopsAndReadmitsTheSameSharedBarWithoutReplacingFeedback(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(OnboardingMotionTests));
        await session.Dispatch(() => WithView(false, dark, fixture =>
        {
            var brush = fixture.Bar.Foreground;
            var indicators = fixture.Indicators.ToArray();
            AssertAdmission(fixture, expected: true);
            AssertLoadingFeedback(fixture);

            fixture.Source.Set(new(ReducedMotion: true));
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: false);
            AssertLoadingFeedback(fixture);

            fixture.Source.Set(new(ReducedMotion: null));
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: false);
            AssertLoadingFeedback(fixture);

            fixture.Source.Set(new(ReducedMotion: false));
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: true);
            AssertLoadingFeedback(fixture);

            fixture.Classes.SetActive(false);
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: false);
            AssertLoadingFeedback(fixture);

            fixture.Classes.SetActive(true);
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: true);
            AssertLoadingFeedback(fixture);
            Assert.Same(brush, fixture.Bar.Foreground);
            Assert.Same(indicators[0], fixture.Indicators[0]);
            Assert.Same(indicators[1], fixture.Indicators[1]);
        }), CancellationToken.None);
    }

    [Fact]
    public async Task DetachAndReattachUseCurrentAncestorAdmissionWithoutRetainingTheOldAnimatedValue()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(OnboardingMotionTests));
        await session.Dispatch(() => WithView(false, false, fixture =>
        {
            AssertAdmission(fixture, expected: true);
            fixture.Mount.Child = null;
            Settle(fixture.Window);
            Assert.Null(TopLevel.GetTopLevel(fixture.View));
            AssertAdmission(fixture, expected: false);
            AssertDetachedTemplateOpacityIsNotAnimated(fixture);

            fixture.Source.Set(new(ReducedMotion: true));
            fixture.Mount.Child = fixture.View;
            InitializeTemplate(fixture.Bar);
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: false);
            AssertLoadingFeedback(fixture);

            fixture.Source.Set(new(ReducedMotion: false));
            Settle(fixture.Window);
            AssertAdmission(fixture, expected: true);
            AssertLoadingFeedback(fixture);
        }), CancellationToken.None);
    }

    private static void AssertAdmission(Fixture fixture, bool expected)
    {
        // Inspect the real shared bar's effective template values without replacing
        // its theme animation or claiming private frame counts/native timing.
        Assert.Equal(expected, fixture.Bar.IsIndeterminate);
        if (TopLevel.GetTopLevel(fixture.View) is not null)
            Assert.Equal(expected, fixture.Bar.IsVisible);
        Assert.Equal(Avalonia.Layout.Orientation.Horizontal, fixture.Bar.Orientation);
        foreach (var indicator in fixture.Indicators)
        {
            var admitted = false;
            if (indicator.RenderTransform is not null)
            {
                var group = Assert.IsType<TransformGroup>(indicator.RenderTransform);
                var transform = Assert.Single(group.Children.OfType<TranslateTransform>());
                admitted = transform.GetDiagnostic(TranslateTransform.XProperty).Priority == BindingPriority.Animation;
            }
            Assert.Equal(expected, admitted);
        }
        var topLevel = TopLevel.GetTopLevel(fixture.View);
        foreach (var root in fixture.TemplateRoots)
        {
            if (topLevel is not null)
            {
                Assert.Same(topLevel, TopLevel.GetTopLevel(root));
                Assert.Null(root.Transitions);
            }
            else
            {
                Assert.Null(TopLevel.GetTopLevel(root));
                Assert.NotEqual(BindingPriority.Animation, root.GetDiagnostic(Visual.OpacityProperty).Priority);
            }
        }
    }

    private static void AssertDetachedTemplateOpacityIsNotAnimated(Fixture fixture)
    {
        // Detached Fluent parts can retain transition definitions, but must not
        // retain or start an animation-priority opacity value.
        foreach (var root in fixture.TemplateRoots)
        {
            Assert.Null(TopLevel.GetTopLevel(root));
            var originalOpacity = root.Opacity;
            var currentOpacity = originalOpacity == 0.25d ? 0.75d : 0.25d;
            try
            {
                root.SetCurrentValue(Visual.OpacityProperty, currentOpacity);
                Assert.Equal(currentOpacity, root.Opacity);
                Assert.NotEqual(BindingPriority.Animation, root.GetDiagnostic(Visual.OpacityProperty).Priority);
            }
            finally
            {
                root.SetCurrentValue(Visual.OpacityProperty, originalOpacity);
            }
            Assert.Equal(originalOpacity, root.Opacity);
            Assert.NotEqual(BindingPriority.Animation, root.GetDiagnostic(Visual.OpacityProperty).Priority);
        }
    }

    private static void AssertLoadingFeedback(Fixture fixture)
    {
        Assert.True(fixture.Model.IsStarting);
        Assert.True(fixture.Loading.IsVisible);
        Assert.Equal(fixture.Bar.IsVisible, fixture.Bar.IsEffectivelyVisible);
        Assert.True(fixture.Preparing.IsEffectivelyVisible);
        Assert.True(fixture.View.TryFindResource("Onboarding.Preparing", out var text));
        Assert.Equal(Assert.IsType<string>(text), fixture.Preparing.Text);
        Assert.False(string.IsNullOrWhiteSpace(fixture.Preparing.Text));
        Assert.Equal(fixture.Preparing.Text, Avalonia.Automation.AutomationProperties.GetName(fixture.Bar));
        Assert.Equal(3d, fixture.Bar.Height);
        Assert.Equal(0d, fixture.Bar.Value);
        Assert.NotNull(fixture.Bar.Foreground);
    }

    private static void WithView(bool? reduced, bool dark, Action<Fixture> verify, bool publishPolicy = true)
    {
        // Presentation only: no navigation/startup/Infrastructure/native preference source.
        var source = new FakeSource(new(ReducedMotion: reduced));
        var accessor = new HostTopLevelAccessor();
        using var presenter = new PresentationPreferencesPresenter(source);
        using var classes = publishPolicy ? new PresentationClassLease(accessor, presenter) : null;
        var mount = new Border();
        var window = new Window
        {
            Content = mount,
            Width = 375,
            Height = 812,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        IHostTopLevelLease? rootLease = null;
        try
        {
            window.Show();
            rootLease = accessor.Attach(mount);
            classes?.SetActive(true);
            // Establish the existing root policy before the actual view joins the tree.
            var model = new OnboardingViewModel(null!, null!, null!, null!, null!, null!, null!,
                NullLogger<OnboardingViewModel>.Instance)
            { IsStarting = true };
            var view = new OnboardingView { DataContext = model };
            mount.Child = view;
            var loading = view.FindControl<StackPanel>("LoadingFeedback")!;
            var bar = view.FindControl<ProgressBar>("LoadingBar")!;
            var preparing = view.FindControl<TextBlock>("PreparingStatus")!;
            Assert.NotNull(loading);
            Assert.NotNull(bar);
            Assert.NotNull(preparing);
            InitializeTemplate(bar);
            Settle(window);
            var indicators = new[]
            {
                TemplatePart<Border>(bar, "IndeterminateProgressBarIndicator"),
                TemplatePart<Border>(bar, "IndeterminateProgressBarIndicator2"),
            };
            var roots = new[] { TemplatePart<Panel>(bar, "DeterminateRoot"), TemplatePart<Panel>(bar, "IndeterminateRoot") };
            verify(new(source, classes, window, mount, model, view, bar, loading, preparing, indicators, roots));
        }
        finally
        {
            mount.Child = null;
            rootLease?.Dispose();
            window.Close();
        }
    }

    private static void InitializeTemplate(ProgressBar bar)
    {
        bar.ApplyStyling();
        bar.ApplyTemplate();
        foreach (var part in bar.GetTemplateDescendants().OfType<Control>()) part.ApplyStyling();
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

    private sealed record Fixture(FakeSource Source, PresentationClassLease? PolicyClasses, Window Window,
        Border Mount, OnboardingViewModel Model, OnboardingView View, ProgressBar Bar,
        StackPanel Loading, TextBlock Preparing, Border[] Indicators, Panel[] TemplateRoots)
    {
        public PresentationClassLease Classes => PolicyClasses ??
            throw new Xunit.Sdk.XunitException("This case intentionally has no policy publisher.");
    }

    private sealed class FakeSource(SystemPresentationPreferencesSnapshot initial)
        : ISystemPresentationPreferencesSource
    {
        private SystemPresentationPreferencesSnapshot _snapshot = initial;
        public SystemPresentationPreferencesSnapshot Snapshot => _snapshot;
        public event EventHandler? Changed;
        public void Refresh() { }
        public void Set(SystemPresentationPreferencesSnapshot snapshot)
        {
            _snapshot = snapshot;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public void Dispose() { }
    }
}
