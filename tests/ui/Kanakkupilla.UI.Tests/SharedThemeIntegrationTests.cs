using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SharedThemeIntegrationTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductButtonPartsKeepPaletteAndSharedAccessibilityStates(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SharedThemeIntegrationTests));
        await session.Dispatch(() =>
        {
            foreach (var productClass in new[] { "PrimaryButton", "HomeOverviewTile", "NavTab" })
            {
                WithButton(dark, productClass, (button, part, window) =>
                {
                    foreach (var state in new[] { "", ":pointerover", ":pressed" })
                    {
                        button.SetVisualState(state);
                        window.UpdateLayout();
                        AssertBrush(button.Background, ResolvedBackground(part));
                        AssertBrush(button.Foreground, part.Foreground);
                        AssertBrush(button.BorderBrush, part.BorderBrush);
                        Assert.Equal(button.BorderThickness, part.BorderThickness);

                        button.SetFocusVisible(true);
                        window.UpdateLayout();
                        Assert.Equal(new Thickness(2), part.BorderThickness);
                        AssertResourceBrush(window, "InnvtFocusBrush", part.BorderBrush);

                        button.SetFocusVisible(false);
                        button.IsEnabled = false;
                        window.UpdateLayout();
                        AssertResourceBrush(window, "InnvtDisabledBrush", part.Foreground);
                        AssertResourceBrush(window, "InnvtRaisedSurfaceBrush", ResolvedBackground(part));
                        AssertResourceBrush(window, "InnvtBorderBrush", part.BorderBrush);
                        button.IsEnabled = true;

                        window.Classes.Add("high-contrast");
                        window.UpdateLayout();
                        Assert.Equal(new Thickness(2), part.BorderThickness);
                        AssertResourceBrush(window,
                            productClass == "PrimaryButton" ? "InnvtOnAccentBrush" : "InnvtTextBrush",
                            part.BorderBrush);
                        AssertBrush(button.Background, ResolvedBackground(part));
                        AssertBrush(button.Foreground, part.Foreground);

                        button.SetFocusVisible(true);
                        window.UpdateLayout();
                        Assert.Equal(new Thickness(2), part.BorderThickness);
                        AssertResourceBrush(window, "InnvtFocusBrush", part.BorderBrush);

                        button.SetFocusVisible(false);
                        button.IsEnabled = false;
                        window.UpdateLayout();
                        AssertResourceBrush(window, "InnvtDisabledBrush", part.Foreground);
                        AssertResourceBrush(window, "InnvtRaisedSurfaceBrush", ResolvedBackground(part));
                        AssertResourceBrush(window, "InnvtTextBrush", part.BorderBrush);
                        Assert.Equal(new Thickness(2), part.BorderThickness);

                        button.IsEnabled = true;
                        window.Classes.Remove("high-contrast");
                        window.UpdateLayout();
                    }

                    button.SetVisualState("");
                    window.UpdateLayout();
                    if (productClass == "PrimaryButton")
                    {
                        AssertResourceBrush(window, "Brush.ActionPrimary", ResolvedBackground(part));
                        AssertResourceBrush(window, "Brush.OnActionPrimary", part.Foreground);
                    }
                });
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HighContrastActiveNavigationKeepsItsEdgeWhileFocused(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SharedThemeIntegrationTests));
        await session.Dispatch(() =>
        {
            foreach (var productClass in new[] { "NavTab" })
            {
                WithButton(dark, productClass, (button, part, window) =>
                {
                    window.Classes.Add("high-contrast");
                    window.UpdateLayout();
                    Assert.Equal(new Thickness(2), part.BorderThickness);

                    button.Classes.Add("active");
                    var selectedEdge = new Thickness(2, 2, 2, 4);
                    window.UpdateLayout();
                    Assert.Equal(selectedEdge, part.BorderThickness);
                    AssertResourceBrush(window, "InnvtTextBrush", part.BorderBrush);

                    button.SetFocusVisible(true);
                    window.UpdateLayout();
                    Assert.Equal(selectedEdge, part.BorderThickness);
                    AssertResourceBrush(window, "InnvtFocusBrush", part.BorderBrush);

                    button.SetFocusVisible(false);
                    button.IsEnabled = false;
                    window.UpdateLayout();
                    Assert.Equal(new Thickness(2), part.BorderThickness);
                    AssertResourceBrush(window, "InnvtTextBrush", part.BorderBrush);
                    AssertResourceBrush(window, "InnvtDisabledBrush", part.Foreground);
                });
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TextBoxPlaceholdersUseHostPaletteInIdleFloatingAndDisabledStates(bool dark)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SharedThemeIntegrationTests));
        await session.Dispatch(() =>
        {
            var textBox = new TextBox
            {
                PlaceholderText = "Account name",
                UseFloatingPlaceholder = true,
                Focusable = false,
            };
            var window = new Window
            {
                Content = textBox,
                Width = 400,
                Height = 200,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                window.UpdateLayout();
                textBox.ApplyTemplate();
                var placeholder = Assert.Single(textBox.GetTemplateDescendants().OfType<TextBlock>(),
                    control => control.Name == "PART_Placeholder");
                var floating = Assert.Single(textBox.GetTemplateDescendants().OfType<TextBlock>(),
                    control => control.Name == "PART_FloatingPlaceholder");

                // An actual idle part must resolve through the parent's TemplateBinding.
                Assert.False(textBox.IsFocused);
                Assert.True(placeholder.IsVisible);
                Assert.False(floating.IsVisible);
                AssertResourceBrush(window, "InnvtMutedTextBrush", textBox.PlaceholderForeground);
                AssertResourceBrush(window, "InnvtMutedTextBrush", placeholder.Foreground);
                Assert.Equal(Color.Parse(dark ? "#858B99" : "#5F6575"),
                    Assert.IsAssignableFrom<ISolidColorBrush>(placeholder.Foreground).Color);
                Assert.Equal(1d, placeholder.Opacity);

                textBox.Text = "Savings";
                window.UpdateLayout();
                Assert.False(placeholder.IsVisible);
                Assert.True(floating.IsVisible);
                AssertResourceBrush(window, "InnvtMutedTextBrush", floating.Foreground);

                textBox.IsEnabled = false;
                window.UpdateLayout();
                AssertResourceBrush(window, "InnvtDisabledBrush", floating.Foreground);
                textBox.Text = null;
                window.UpdateLayout();
                Assert.True(placeholder.IsVisible);
                Assert.False(floating.IsVisible);
                AssertResourceBrush(window, "InnvtDisabledBrush", placeholder.Foreground);

                textBox.IsEnabled = true;
                window.UpdateLayout();
                AssertResourceBrush(window, "InnvtMutedTextBrush", placeholder.Foreground);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReducedMotionKeepsTheSelectedFluentOwnerStaticAndPreservesPressedPalette()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SharedThemeIntegrationTests));
        await session.Dispatch(() =>
        {
            WithButton(false, "HomeOverviewTile", (button, part, window) =>
            {
                // Wave 17 InnvtTheme applies scale(1)->scale(0.97) spring press and Brush/Transform transitions
                // in standard motion, and clears Transitions + freezes RenderTransform to Identity under .reduce-motion.
                Assert.NotNull(button.Transitions);
                Assert.Equal(Matrix.Identity, Assert.IsAssignableFrom<ITransform>(button.RenderTransform).Value);
                button.SetVisualState(":pressed");
                window.UpdateLayout();
                Assert.NotNull(button.Transitions);
                Assert.NotNull(button.RenderTransform);

                window.Classes.Add("reduce-motion");
                window.UpdateLayout();
                Assert.Null(button.Transitions);
                Assert.Equal(Matrix.Identity, Assert.IsAssignableFrom<ITransform>(button.RenderTransform).Value);
                AssertBrush(button.Background, ResolvedBackground(part));
                AssertBrush(button.Foreground, part.Foreground);

                button.SetVisualState("");
                button.SetVisualState(":pressed");
                window.UpdateLayout();
                Assert.Null(button.Transitions);
                Assert.Equal(Matrix.Identity, Assert.IsAssignableFrom<ITransform>(button.RenderTransform).Value);

                button.SetVisualState("");
                window.Classes.Remove("reduce-motion");
                window.UpdateLayout();
                Assert.NotNull(button.Transitions);
                Assert.Equal(Matrix.Identity, Assert.IsAssignableFrom<ITransform>(button.RenderTransform).Value);
                AssertBrush(button.Background, ResolvedBackground(part));
                AssertBrush(button.Foreground, part.Foreground);
            });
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

    private static void WithButton(
        bool dark,
        string productClass,
        Action<StateButton, ContentPresenter, Window> verify)
    {
        var button = new StateButton { Content = "Account action" };
        button.Classes.Add(productClass);
        var window = new Window
        {
            Content = button,
            Width = 400,
            Height = 200,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        try
        {
            window.Show();
            button.SetVisualState("");
            window.UpdateLayout();
            button.ApplyTemplate();
            var part = Assert.Single(button.GetTemplateDescendants().OfType<ContentPresenter>(),
                control => control.Name == "PART_ContentPresenter");
            verify(button, part, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertResourceBrush(Window window, string key, IBrush? actual)
    {
        Assert.True(Avalonia.Application.Current!.Resources.TryGetResource(key, window.ActualThemeVariant, out var expected));
        AssertBrush(Assert.IsAssignableFrom<IBrush>(expected), actual);
    }

    private static void AssertBrush(IBrush? expected, IBrush? actual)
    {
        var expectedSolid = Assert.IsAssignableFrom<ISolidColorBrush>(expected);
        var actualSolid = Assert.IsAssignableFrom<ISolidColorBrush>(actual);
        Assert.Equal(expectedSolid.Color, actualSolid.Color);
        Assert.Equal(expectedSolid.Opacity, actualSolid.Opacity);
    }

    // Drive visual states deterministically without depending on native pointer or keyboard timing.
    private sealed class StateButton : Button
    {
        protected override Type StyleKeyOverride => typeof(Button);

        public void SetVisualState(string state)
        {
            PseudoClasses.Set(":pointerover", state is ":pointerover" or ":pressed");
            PseudoClasses.Set(":pressed", state == ":pressed");
            SetFocusVisible(false);
        }

        public void SetFocusVisible(bool value) => PseudoClasses.Set(":focus-visible", value);
    }
}
