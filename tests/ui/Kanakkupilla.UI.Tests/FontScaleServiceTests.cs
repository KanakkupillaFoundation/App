using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class FontScaleServiceTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public void SetUserScale_CombinesAppAndSystemPreferences()
    {
        var accessibility = new FakeAccessibilityService(1.25);
        using var service = new FontScaleService(accessibility);

        service.Initialize();
        service.SetUserScale(1.2);

        Assert.Equal(1.2, service.UserScale);
        Assert.Equal(1.5, service.CurrentScale);
    }

    [Theory]
    [InlineData(2.0, 1.4, 2.5)]
    [InlineData(0.5, 0.8, 0.8)]
    [InlineData(1.0, 9.0, 1.4)]
    public void EffectiveScale_ClampsToSupportedBounds(
        double systemScale,
        double userScale,
        double expected)
    {
        using var service = new FontScaleService(new FakeAccessibilityService(systemScale));

        service.Initialize();
        service.SetUserScale(userScale);

        Assert.Equal(expected, service.CurrentScale);
    }

    [Fact]
    public void InvalidScale_FallsBackToDefault()
    {
        using var service = new FontScaleService(new FakeAccessibilityService(double.NaN));

        service.Initialize();
        service.SetUserScale(double.PositiveInfinity);

        Assert.Equal(1.0, service.UserScale);
        Assert.Equal(1.0, service.CurrentScale);
    }

    [Fact]
    public async Task SharedAndLegacyTypography_UpdatesExistingControlsWithUserAndSystemScale()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(FontScaleServiceTests));
        await session.Dispatch(() =>
        {
            var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
            var accessibility = new FakeAccessibilityService(1);
            using var service = new FontScaleService(accessibility);
            service.Initialize();

            var caption = new TextBlock { Text = "Caption", Classes = { "Caption" } };
            var body = new TextBlock { Text = "Body", Classes = { "Body" } };
            var section = new TextBlock { Text = "Section", Classes = { "SectionHeader" } };
            var heading = new TextBlock { Text = "Heading", Classes = { "PageTitle" } };
            var amount = new TextBlock { Text = "₹123.45", Classes = { "Amount" } };
            var dashboard = new DashboardView { Width = 1000, Height = 300 };
            var spatialShell = dashboard.FindControl<InnvtSpatialShell>("SpatialShell")!;
            var shell = new AdaptiveShell
            {
                Width = 1000,
                Height = 200,
                Navigation = new NavigationBar(),
                Breakpoints = Services.AdaptiveLayoutPolicy.KanakkupillaShellBreakpoints,
                [!AdaptiveShell.AppliedFontScaleProperty] = app.GetResourceObservable("App.AppliedFontScale").ToBinding(),
                PrimaryContent = new TextBlock { Text = "Scaled content" },
            };
            var window = new Window
            {
                Width = 1200,
                Height = 900,
                Content = new StackPanel { Children = { caption, body, section, heading, amount, dashboard, shell } },
            };
            try
            {
                window.Show();
                Settle();
                AssertTypography(12, 16, 24, 28, 57, 20);
                AssertShellScale(1, NavigationLayout.NavigationRail);

                service.SetUserScale(1.25);
                Settle();
                AssertTypography(15, 20, 30, 35, 71.2, 25);
                AssertShellScale(1.25, NavigationLayout.BottomBar);

                accessibility.Raise(2);
                Settle();
                Assert.Equal(2.5, service.CurrentScale);
                AssertTypography(30, 40, 60, 70, 142.5, 50);
                AssertShellScale(2.5, NavigationLayout.BottomBar);
            }
            finally
            {
                window.Close();
                using var reset = new FontScaleService(new FakeAccessibilityService(1));
                reset.Initialize();
            }

            void Settle()
            {
                for (var i = 0; i < 3; i++)
                {
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                }
                window.UpdateLayout();
            }

            void AssertShellScale(double expected, NavigationLayout layout)
            {
                AssertResource("App.AppliedFontScale", expected);
                Assert.Equal(expected, shell.AppliedFontScale);
                Assert.True(shell.IsLayoutCurrent);
                Assert.True(shell.HasMeasuredViewport);
                Assert.Equal(layout, shell.ResolvedNavigationLayout);
            }

            void AssertTypography(double captionSize, double bodySize, double sectionSize,
                double headingSize, double displaySize, double amountSize)
            {
                Assert.Equal(captionSize, caption.FontSize);
                Assert.Equal(bodySize, body.FontSize);
                Assert.Equal(sectionSize, section.FontSize);
                Assert.Equal(headingSize, heading.FontSize);
                Assert.Equal(amountSize, amount.FontSize);
                AssertResource("InnvtFontCaption", captionSize);
                AssertResource("InnvtFontBody", bodySize);
                AssertResource("InnvtFontSection", sectionSize);
                AssertResource("InnvtFontHeading", headingSize);
                AssertResource("InnvtFontDisplay", displaySize);
                AssertResource("Type.BodyLarge", bodySize);
                AssertResource("Type.HeadlineMedium", headingSize);
                AssertResource("Type.DisplayLarge", displaySize);
                AssertResource("Type.Amount", amountSize);
            }

            void AssertResource(string key, double expected)
            {
                Assert.True(app.TryFindResource(key, out var value));
                Assert.Equal(expected, Assert.IsType<double>(value));
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DisposedSourceCannotReplaceCurrentResourcesAfterQueuedWork()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(FontScaleServiceTests));
        await session.Dispatch(() =>
        {
            var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
            var oldAccessibility = new FakeAccessibilityService(1);
            using var old = new FontScaleService(oldAccessibility);
            old.Initialize();
            var caption = new TextBlock { Text = "Caption", Classes = { "Caption" } };
            var dashboard = new DashboardView { Width = 1000, Height = 300 };
            var spatialShell = dashboard.FindControl<InnvtSpatialShell>("SpatialShell")!;
            var shell = new AdaptiveShell
            {
                Width = 1000,
                Height = 200,
                Navigation = new NavigationBar(),
                Breakpoints = Services.AdaptiveLayoutPolicy.KanakkupillaShellBreakpoints,
                [!AdaptiveShell.AppliedFontScaleProperty] = app.GetResourceObservable("App.AppliedFontScale").ToBinding(),
                PrimaryContent = new TextBlock { Text = "Scaled content" },
            };
            var window = new Window
            {
                Width = 1200,
                Height = 800,
                Content = new StackPanel { Children = { caption, dashboard, shell } },
            };
            try
            {
                window.Show();
                Settle();
                Assert.Equal(12, caption.FontSize);
                Assert.Equal(1, oldAccessibility.ListenerCount);

                oldAccessibility.Raise(2); // Admitted source event, UI callback still queued.
                old.Dispose();
                old.Dispose();
                Assert.Equal(0, oldAccessibility.ListenerCount);
                old.Initialize();
                old.SetUserScale(1.4);
                Assert.Equal(1, oldAccessibility.ReadCount);
                Assert.Equal(1, old.UserScale);
                Assert.Equal(12, caption.FontSize);

                using var replacement = new FontScaleService(new FakeAccessibilityService(1));
                replacement.Initialize();
                replacement.SetUserScale(1.25);
                oldAccessibility.Raise(3); // Removed observer cannot admit another event.
                Settle(); // Drain the callback queued before Dispose.

                Assert.Equal(1.25, replacement.CurrentScale);
                Assert.Equal(1, old.CurrentScale);
                Assert.Equal(15, caption.FontSize);
                AssertResource("InnvtFontCaption", 15);
                AssertResource("Type.BodyLarge", 20);
                AssertResource("App.AppliedFontScale", 1.25);
                Assert.Equal(1.25, shell.AppliedFontScale);
                Assert.True(shell.IsLayoutCurrent);
                Assert.Equal(NavigationLayout.BottomBar, shell.ResolvedNavigationLayout);
            }
            finally
            {
                window.Close();
                using var reset = new FontScaleService(new FakeAccessibilityService(1));
                reset.Initialize();
            }

            void Settle()
            {
                for (var i = 0; i < 3; i++)
                {
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                }
                window.UpdateLayout();
            }

            void AssertResource(string key, double expected)
            {
                Assert.True(app.TryFindResource(key, out var value));
                Assert.Equal(expected, Assert.IsType<double>(value));
            }
        }, CancellationToken.None);
    }

    private sealed class FakeAccessibilityService(double fontScale) : IAccessibilityService
    {
        private Action<double>? _changed;
        public int ReadCount { get; private set; }
        public int ListenerCount => _changed?.GetInvocationList().Length ?? 0;
        public double FontScale { get { ReadCount++; return fontScale; } }
        public event Action<double>? FontScaleChanged { add => _changed += value; remove => _changed -= value; }

        public void Raise(double scale) => _changed?.Invoke(scale);
    }
}
