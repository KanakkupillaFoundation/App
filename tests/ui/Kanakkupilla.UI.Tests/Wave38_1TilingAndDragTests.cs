// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kanakkupilla.UI.Views;
#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Avalonia.Presentation;
#endif

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave38_1TilingAndDragTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task Wave38_1_DesktopWindowDefaults_EnforceTilingSafeMinHeight480_And_ZeroLegacyDragBehavior()
    {
        Assert.Null(typeof(Kanakkupilla.UI.App).Assembly.GetType("Kanakkupilla.UI.Controls.OverlayWindowDragBehavior"));

        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave38_1TilingAndDragTests));
        await session.Dispatch(() =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            var mainWindow = new Window
            {
                Title = "Kanakkupilla",
            };
            InnvtWindowChrome.SetEnableUnifiedChrome(mainWindow, true);
            InnvtWindowChrome.ApplyDesktopWindowDefaults(
                mainWindow,
                defaultWidth: 1200,
                defaultHeight: 820,
                minWidth: 390,
                minHeight: InnvtWindowChrome.DefaultTilingSafeMinHeight,
                allowTransparency: true);

            Assert.True(mainWindow.CanResize);
            Assert.Equal(390d, mainWindow.MinWidth);
            Assert.Equal(480d, mainWindow.MinHeight);
            Assert.True(mainWindow.MinHeight <= InnvtWindowChrome.MaxTilingSafeMinHeight);
            Assert.Equal(1200d, mainWindow.Width);
            Assert.Equal(820d, mainWindow.Height);
            Assert.Equal(WindowDecorations.Full, mainWindow.WindowDecorations);
            Assert.True(mainWindow.ExtendClientAreaToDecorationsHint);

            var failureWindow = new Window
            {
                Title = "Kanakkupilla",
            };
            InnvtWindowChrome.SetEnableUnifiedChrome(failureWindow, true);
            InnvtWindowChrome.ApplyDesktopWindowDefaults(
                failureWindow,
                defaultWidth: 700,
                defaultHeight: 540,
                minWidth: 390,
                minHeight: InnvtWindowChrome.DefaultTilingSafeMinHeight,
                allowTransparency: true);

            Assert.True(failureWindow.CanResize);
            Assert.Equal(390d, failureWindow.MinWidth);
            Assert.Equal(480d, failureWindow.MinHeight);
            Assert.Equal(700d, failureWindow.Width);
            Assert.Equal(540d, failureWindow.Height);
#endif
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Wave38_1_InnvtOverlayDragHelper_UsesVisualOnlyDepthCappedWalk_AcrossOverlays()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave38_1TilingAndDragTests));
        await session.Dispatch(() =>
        {
#if !INNVT_FRAMEWORK_OPENSOURCE
            Assert.Equal(256, InnvtOverlayDragHelper.MaxVisualAncestorDepth);

            var calmLabel = new TextBlock { Text = "Backdrop" };
            var interactiveButton = new Button { Content = new TextBlock { Text = "Save" } };
            var backdrop = new StackPanel();
            backdrop.Children.Add(calmLabel);
            backdrop.Children.Add(interactiveButton);
            InnvtOverlayDragHelper.AttachBackdropWindowDrag(backdrop);

            var leafWithinCap = new TextBlock { Text = "NestedInCap" };
            var chainWithinCap = BuildVisualChain(leafWithinCap, 16);
            var buttonWithinCap = new Button { Content = chainWithinCap };
            backdrop.Children.Add(buttonWithinCap);

            var leafBeyondCap = new TextBlock { Text = "NestedBeyondCap" };
            var chainBeyondCap = BuildVisualChain(leafBeyondCap, InnvtOverlayDragHelper.MaxVisualAncestorDepth + 8);
            var buttonBeyondCap = new Button { Content = chainBeyondCap };
            backdrop.Children.Add(buttonBeyondCap);

            var hostWindow = new Window
            {
                Width = 640,
                Height = 480,
                Content = backdrop,
            };
            try
            {
                hostWindow.Show();
                hostWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.False(InnvtOverlayDragHelper.IsFromInteractiveDescendant(backdrop));
                Assert.False(InnvtOverlayDragHelper.IsFromInteractiveDescendant(calmLabel));
                Assert.True(InnvtOverlayDragHelper.IsFromInteractiveDescendant(interactiveButton));
                Assert.True(leafWithinCap.GetVisualParent() is not null);
                Assert.True(InnvtOverlayDragHelper.IsFromInteractiveDescendant(leafWithinCap));
                Assert.True(leafBeyondCap.GetVisualParent() is not null);
                Assert.False(InnvtOverlayDragHelper.IsFromInteractiveDescendant(leafBeyondCap));

                // Logical-only child without visual parent must not traverse via ILogical.Parent fallback.
                var logicalChild = new TextBlock { Text = "LogicalOnly" };
                var logicalButton = new LogicalOnlyButtonHost();
                logicalButton.AttachLogical(logicalChild);
                Assert.Null(logicalChild.GetVisualParent());
                Assert.False(InnvtOverlayDragHelper.IsFromInteractiveDescendant(logicalChild));

                hostWindow.Content = new LocalStartupRefusalView(expectedRefusal: true);
                hostWindow.Content = new OnboardingView();
                hostWindow.Content = new MainView();
            }
            finally
            {
                hostWindow.Close();
            }
#endif
        }, CancellationToken.None);
    }

    private static Border BuildVisualChain(Control leaf, int wrapperCount)
    {
        var current = new Border { Child = leaf };
        for (var i = 1; i < wrapperCount; i++)
            current = new Border { Child = current };
        return current;
    }

    private sealed class LogicalOnlyButtonHost : Button
    {
        public void AttachLogical(ILogical child) => LogicalChildren.Add(child);
    }
}
