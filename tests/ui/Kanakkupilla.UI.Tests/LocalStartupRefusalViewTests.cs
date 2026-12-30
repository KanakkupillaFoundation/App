using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.UI.Views;
using Kanakkupilla.Application.Services;
using System.Reflection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LocalStartupRefusalViewTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task Refusal_is_presentable_without_an_application_service_graph_or_mutating_actions()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var servicesBefore = App.Services;
            var view = new LocalStartupRefusalView();

            Assert.Same(servicesBefore, App.Services);
            Assert.Null(view.DataContext);
            Assert.Null(view.Parent);
            Assert.Equal("Kanakkupilla local startup recovery", AutomationProperties.GetName(view));
            Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
            var heading = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("StartupRefusalHeading"));
            Assert.Equal("Local data needs attention", AutomationProperties.GetName(heading));
            var text = string.Join(" ", view.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text));
            Assert.Contains("Close other copies", text, StringComparison.Ordinal);
            Assert.Contains("authenticated backup", text, StringComparison.Ordinal);
            Assert.Contains("Keep your existing local data", text, StringComparison.Ordinal);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(LocalStartupRefusalReason.ProtectedProfile)]
    [InlineData(LocalStartupRefusalReason.DesktopConfiguration)]
    [InlineData(LocalStartupRefusalReason.MobileIdentity)]
    [InlineData(LocalStartupRefusalReason.ProfileAlreadyInUse)]
    [InlineData(LocalStartupRefusalReason.ProfileOwnershipUnverified)]
    [InlineData(LocalStartupRefusalReason.ProfileAccessUnavailable)]
    public async Task Unexpected_startup_failure_does_not_prescribe_key_recovery_or_backup_restore(LocalStartupRefusalReason reason)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var view = new LocalStartupRefusalView(expectedRefusal: false, reason: reason);
            Assert.Equal("Kanakkupilla startup failure", AutomationProperties.GetName(view));
            var advice = view.FindControl<TextBlock>("StartupFailureRecoveryAdvice");
            Assert.NotNull(advice);
            Assert.False(advice.IsVisible);
            var visibleText = string.Join(" ", view.GetLogicalDescendants().OfType<TextBlock>()
                .Where(block => block.IsVisible).Select(block => block.Text));
            Assert.Contains("An application error", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("authenticated backup", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("protected storage", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Development_configuration_refusal_prescribes_the_launcher_without_key_recovery()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var view = new LocalStartupRefusalView(expectedRefusal: true, reason: LocalStartupRefusalReason.DesktopConfiguration);
            var visibleText = string.Join(" ", view.GetLogicalDescendants().OfType<TextBlock>()
                .Where(block => block.IsVisible).Select(block => block.Text));
            Assert.Contains("configured development launcher", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("authenticated backup", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("protected storage", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Closing_activity_factory_classifies_only_direct_mobile_identity_refusal_without_provider_access(int failureKind)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var servicesBefore = App.Services;
            var app = new App();
            var mobileFailure = new MobileProfileConfigurationException("Sensitive host identity detail.");
            Exception failure = failureKind switch
            {
                0 => mobileFailure,
                1 => new InvalidOperationException("Sensitive arbitrary failure detail."),
                _ => new AggregateException(mobileFailure, new InvalidOperationException("Retirement failed.")),
            };
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(App).GetField("_closing", flags)!.SetValue(app, true);
            typeof(App).GetField("_startupFailure", flags)!.SetValue(app, failure);
            var expected = (bool)typeof(App).GetMethod("IsExpectedStartupRefusal", flags)!.Invoke(app, null)!;
            typeof(App).GetField("_startupExpectedRefusal", flags)!.SetValue(app, expected);
            var provider = new RefusingServiceProvider();
            var view = Assert.IsType<LocalStartupRefusalView>(
                typeof(App).GetMethod("CreateActivityRootView", flags)!.Invoke(app, [provider, null]));
            Assert.Equal(failureKind == 0, expected);
            Assert.Equal(0, provider.Calls);
            Assert.Same(servicesBefore, App.Services);
            Assert.Null(view.DataContext);
            Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
            var visibleText = string.Join(" ", view.GetLogicalDescendants().OfType<TextBlock>()
                .Where(block => block.IsVisible).Select(block => block.Text));
            Assert.DoesNotContain("Sensitive", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("Retirement failed", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("authenticated backup", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("protected storage", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("configured development launcher", visibleText, StringComparison.Ordinal);
            Assert.Contains("Keep your existing local data", visibleText, StringComparison.Ordinal);
            if (expected)
            {
                Assert.Equal("Kanakkupilla app identity mismatch", AutomationProperties.GetName(view));
                Assert.Equal("App identity needs attention",
                    AutomationProperties.GetName(view.FindControl<TextBlock>("StartupRefusalHeading")!));
                Assert.Contains("This build's app identity does not match the running app.", visibleText,
                    StringComparison.Ordinal);
                Assert.Contains("matching Kanakkupilla build", visibleText, StringComparison.Ordinal);
                Assert.DoesNotContain("Close other copies", visibleText, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal("Kanakkupilla startup failure", AutomationProperties.GetName(view));
                Assert.Contains("An application error", visibleText, StringComparison.Ordinal);
                Assert.DoesNotContain("matching Kanakkupilla build", visibleText, StringComparison.Ordinal);
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ProcessProfileLeaseUnavailableReason.AlreadyOwned, 0)]
    [InlineData(ProcessProfileLeaseUnavailableReason.LockingUnverified, 0)]
    [InlineData(ProcessProfileLeaseUnavailableReason.AccessFailure, 0)]
    [InlineData(ProcessProfileLeaseUnavailableReason.AlreadyOwned, 1)]
    [InlineData(ProcessProfileLeaseUnavailableReason.LockingUnverified, 1)]
    [InlineData(ProcessProfileLeaseUnavailableReason.AccessFailure, 1)]
    [InlineData(ProcessProfileLeaseUnavailableReason.AlreadyOwned, 2)]
    [InlineData(ProcessProfileLeaseUnavailableReason.LockingUnverified, 2)]
    [InlineData(ProcessProfileLeaseUnavailableReason.AccessFailure, 2)]
    public async Task Closing_activity_factory_keeps_ownership_guidance_specific_without_provider_access(
        ProcessProfileLeaseUnavailableReason reason, int failureKind)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var servicesBefore = App.Services;
            var app = new App();
            var ownershipFailure = new ProcessProfileLeaseUnavailableException(reason,
                new InvalidOperationException("Sensitive profile diagnostic detail."));
            Exception failure = failureKind switch
            {
                0 => ownershipFailure,
                1 => new InvalidOperationException("Sensitive arbitrary failure detail."),
                _ => new AggregateException(ownershipFailure, new InvalidOperationException("Retirement failed.")),
            };
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(App).GetField("_closing", flags)!.SetValue(app, true);
            typeof(App).GetField("_startupFailure", flags)!.SetValue(app, failure);
            var expected = (bool)typeof(App).GetMethod("IsExpectedStartupRefusal", flags)!.Invoke(app, null)!;
            var presentationReason = (LocalStartupRefusalReason)typeof(App)
                .GetMethod("GetStartupRefusalReason", flags)!.Invoke(app, null)!;
            typeof(App).GetField("_startupExpectedRefusal", flags)!.SetValue(app, expected);
            var provider = new RefusingServiceProvider();
            var view = Assert.IsType<LocalStartupRefusalView>(
                typeof(App).GetMethod("CreateActivityRootView", flags)!.Invoke(app, [provider, null]));
            Assert.Equal(failureKind == 0, expected);
            Assert.Same(failure, typeof(App).GetField("_startupFailure", flags)!.GetValue(app));
            Assert.Equal(0, provider.Calls);
            Assert.Same(servicesBefore, App.Services);
            Assert.Null(view.DataContext);
            Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
            var advice = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("StartupFailureRecoveryAdvice"));
            Assert.False(advice.IsVisible);
            var visibleText = string.Join(" ", view.GetLogicalDescendants().OfType<TextBlock>()
                .Where(block => block.IsVisible).Select(block => block.Text));
            Assert.DoesNotContain("Sensitive", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("Retirement failed", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("authenticated backup", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("protected storage", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("configured development launcher", visibleText, StringComparison.Ordinal);
            Assert.Contains("Keep your existing local data", visibleText, StringComparison.Ordinal);
            if (expected)
            {
                var (name, summary, nextStep) = reason switch
                {
                    ProcessProfileLeaseUnavailableReason.AlreadyOwned => (
                        "Kanakkupilla profile already in use",
                        "Kanakkupilla can't open the same local profile in another copy.",
                        "Close other copies of Kanakkupilla, then reopen this app."),
                    ProcessProfileLeaseUnavailableReason.LockingUnverified => (
                        "Kanakkupilla safe profile access unavailable",
                        "Kanakkupilla couldn't verify exclusive, safe access to this local profile.",
                        "Close this app and contact support before trying to open this profile again."),
                    ProcessProfileLeaseUnavailableReason.AccessFailure => (
                        "Kanakkupilla profile access unavailable",
                        "Kanakkupilla couldn't access this local profile safely.",
                        "Close this app and ask for help checking device access permissions. Keep your existing local data."),
                    _ => throw new ArgumentOutOfRangeException(nameof(reason)),
                };
                Assert.Equal(name, AutomationProperties.GetName(view));
                Assert.Equal(summary, view.FindControl<TextBlock>("StartupFailureSummary")!.Text);
                Assert.Equal(nextStep, view.FindControl<TextBlock>("StartupFailureNextStep")!.Text);
                Assert.Equal(reason == ProcessProfileLeaseUnavailableReason.AlreadyOwned,
                    visibleText.Contains("Close other copies", StringComparison.Ordinal));
            }
            else
            {
                Assert.Equal("Kanakkupilla startup failure", AutomationProperties.GetName(view));
                Assert.Contains("An application error", visibleText, StringComparison.Ordinal);
                Assert.DoesNotContain("Close other copies", visibleText, StringComparison.Ordinal);
            }

            // Existing hosts reuse this view. Earlier recovery advice must not survive a new refusal.
            var originalName = AutomationProperties.GetName(view);
            var originalSummary = view.FindControl<TextBlock>("StartupFailureSummary")!.Text;
            var originalNextStep = view.FindControl<TextBlock>("StartupFailureNextStep")!.Text;
            view.SetExpectedRefusal(true, LocalStartupRefusalReason.ProtectedProfile);
            Assert.True(advice.IsVisible);
            view.SetExpectedRefusal(expected, presentationReason);
            Assert.False(advice.IsVisible);
            Assert.Equal(originalName, AutomationProperties.GetName(view));
            Assert.Equal(originalSummary, view.FindControl<TextBlock>("StartupFailureSummary")!.Text);
            Assert.Equal(originalNextStep, view.FindControl<TextBlock>("StartupFailureNextStep")!.Text);
            Assert.Same(failure, typeof(App).GetField("_startupFailure", flags)!.GetValue(app));
            Assert.Equal(0, provider.Calls);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Unsupported_refusal_reason_keeps_generic_guidance_without_recovery_or_mutating_actions()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var servicesBefore = App.Services;
            var view = new LocalStartupRefusalView(expectedRefusal: true,
                reason: (LocalStartupRefusalReason)int.MaxValue);
            Assert.Equal("Kanakkupilla startup failure", AutomationProperties.GetName(view));
            var visibleText = string.Join(" ", view.GetLogicalDescendants().OfType<TextBlock>()
                .Where(block => block.IsVisible).Select(block => block.Text));
            Assert.Contains("An application error", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("Close other copies", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("authenticated backup", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain("protected storage", visibleText, StringComparison.Ordinal);
            Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
            Assert.Same(servicesBefore, App.Services);
            Assert.Null(view.DataContext);
        }, CancellationToken.None);
    }

    private sealed class RefusingServiceProvider : IServiceProvider
    {
        public int Calls { get; private set; }
        public object? GetService(Type serviceType)
        {
            Calls++;
            throw new InvalidOperationException("A refused root must not resolve protected services.");
        }
    }

    [Fact]
    public async Task Recovery_instructions_remain_reachable_in_a_small_large_text_viewport()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalStartupRefusalViewTests));
        await session.Dispatch(() =>
        {
            var view = new LocalStartupRefusalView();
            foreach (var block in view.GetLogicalDescendants().OfType<TextBlock>())
                block.FontSize = 28;
            var window = new Window { Width = 320, Height = 220, Content = view };
            try
            {
                window.Show();
                window.UpdateLayout();
                var scroll = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("StartupRecoveryScrollViewer"));
                var last = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("StartupRecoveryPreservationText"));
                Assert.True(scroll.Viewport.Width > 0 && scroll.Viewport.Height > 0);
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                Assert.Equal(TextWrapping.Wrap, last.TextWrapping);

                scroll.Offset = new Vector(0, scroll.Extent.Height);
                window.UpdateLayout();
                var center = last.TranslatePoint(
                    new Point(last.Bounds.Width / 2, last.Bounds.Height / 2), scroll);
                Assert.True(center.HasValue);
                Assert.InRange(center.GetValueOrDefault().Y, 0, scroll.Bounds.Height);
                Assert.True(last.Bounds.Width > 0 && last.Bounds.Width <= scroll.Bounds.Width);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
