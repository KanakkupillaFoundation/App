using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Kanakkupilla.Application.DTOs;
using Microsoft.Extensions.Logging.Abstractions;
using ProductPath = Avalonia.Controls.Shapes.Path;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class CategoryIconTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task CategoryChoiceTemplates_RetainSelectedArtworkPaletteAndFallback()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(CategoryIconTests));
        await session.Dispatch(() =>
        {
            var selected = new TransactionCategoryChoice("food", "My category", iconKey: "IconSalary", colorHex: "#8C1D40");
            var first = new CategoryChoiceContent { DataContext = selected };
            var second = new CategoryChoiceContent { DataContext = selected };
            var window = new Window
            {
                Content = new StackPanel { Children = { first, second } },
            };
            try
            {
                window.Show();
                SettleLayout(window);
                var firstIcon = Assert.Single(first.GetVisualDescendants().OfType<CategoryIcon>());
                var secondIcon = Assert.Single(second.GetVisualDescendants().OfType<CategoryIcon>());
                var firstArtwork = Assert.IsType<IconView>(firstIcon.Child);
                var secondArtwork = Assert.IsType<IconView>(secondIcon.Child);
                Assert.NotSame(firstArtwork, secondArtwork);
                Assert.True(firstArtwork.IsResolved);
                Assert.Equal("account-balance-wallet-filled", firstArtwork.ResolvedIconId);
                Assert.Equal(firstArtwork.ResolvedIconId, secondArtwork.ResolvedIconId);
                Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(firstArtwork.Foreground).Color);
                Assert.Same(selected.ColorBrush, Assert.IsType<Border>(firstIcon.Parent).Background);

                var fallback = new TransactionCategoryChoice("unknown-category", "Fallback");
                first.DataContext = fallback;
                SettleLayout(window);
                Assert.Equal("IconGeneral", firstIcon.IconKey);
                Assert.Equal("category-filled", firstArtwork.ResolvedIconId);
                Assert.Same(fallback.ColorBrush, Assert.IsType<Border>(firstIcon.Parent).Background);
                Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(firstArtwork.Foreground).Color);
                Assert.Equal("account-balance-wallet-filled", secondArtwork.ResolvedIconId);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CanonicalAlias_UsesSharedRendererWithInheritedAndOverriddenForeground()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(CategoryIconTests));
        await session.Dispatch(() =>
        {
            var icon = new CategoryIcon { IconKey = "house", Width = 23, Height = 23 };
            var host = new ContentControl { Foreground = Brushes.Red, Content = icon };
            var window = new Window { Content = host };
            try
            {
                window.Show();
                SettleLayout(window);
                var renderer = Assert.IsType<IconView>(icon.Child);
                Assert.True(renderer.IsResolved);
                Assert.Equal("home", renderer.ResolvedIconId);
                Assert.Equal(24, renderer.IconSize);
                Assert.True(renderer.IsDecorative);
                Assert.False(renderer.HasAccessibleDescription);
                Assert.False(icon.Focusable);
                Assert.False(icon.IsHitTestVisible);
                Assert.Same(Brushes.Red, renderer.Foreground);

                icon.Foreground = Brushes.Blue;
                Assert.Same(Brushes.Blue, renderer.Foreground);
                icon.Fill = Brushes.Green;
                Assert.Same(Brushes.Green, renderer.Foreground);
                icon.Fill = null;
                Assert.Same(Brushes.Blue, renderer.Foreground);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ExistingDynamicFillBinding_TracksActualLightAndDarkPaletteForMappedAndGenericIds()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(CategoryIconTests));
        await session.Dispatch(() =>
        {
            var icon = new CategoryIcon { IconKey = "home", Width = 22, Height = 22 };
            using var binding = icon.Bind(CategoryIcon.FillProperty, new DynamicResourceExtension("Brush.Primary"));
            var window = new Window { Content = icon };
            try
            {
                window.Show();
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark, ThemeVariant.Light })
                {
                    window.RequestedThemeVariant = theme;
                    icon.IconKey = "home";
                    SettleLayout(window);
                    Assert.True(icon.TryFindResource("Brush.Primary", icon.ActualThemeVariant, out var resource));
                    var brush = Assert.IsAssignableFrom<IBrush>(resource);
                    Assert.Same(brush, Assert.IsType<IconView>(icon.Child).Foreground);

                    icon.IconKey = "IconSaving";
                    SettleLayout(window);
                    var artwork = Assert.IsType<IconView>(icon.Child);
                    Assert.True(artwork.IsResolved);
                    Assert.Equal("savings-filled", artwork.ResolvedIconId);
                    Assert.Same(brush, artwork.Foreground);
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReentrantSelectionAndReattachment_DoNotRestoreStaleArtworkOrMetadata()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(CategoryIconTests));
        await session.Dispatch(() =>
        {
            const string customKey = "TestCategoryCustomGeometry";
            var customGeometry = Geometry.Parse("M0 0 L24 0 L24 24 Z");
            var app = Avalonia.Application.Current!;
            Assert.False(app.Resources.ContainsKey(customKey));
            app.Resources.Add(customKey, customGeometry);
            var icon = new CategoryIcon { IconKey = customKey, Fill = Brushes.White, Width = 22, Height = 22 };
            var panel = new StackPanel { Children = { icon } };
            var window = new Window { Content = panel };
            try
            {
                window.Show();
                SettleLayout(window);
                var artwork = Assert.IsType<ProductPath>(icon.Child);
                Assert.Same(customGeometry, artwork.Data);

                icon.IconKey = "house";
                var renderer = Assert.IsType<IconView>(icon.Child);
                Assert.Null(artwork.Data);
                renderer.PropertyChanged += RedirectToProduct;
                try
                {
                    icon.IconKey = "book";
                    Assert.Equal(customKey, icon.IconKey);
                    Assert.Same(artwork, icon.Child);
                    Assert.Same(customGeometry, artwork.Data);
                    Assert.Null(renderer.IconId);
                    Assert.False(renderer.IsResolved);
                }
                finally
                {
                    renderer.PropertyChanged -= RedirectToProduct;
                }

                panel.Children.Remove(icon);
                icon.IconKey = "IconTravel";
                panel.Children.Add(icon);
                SettleLayout(window);
                Assert.Same(renderer, icon.Child);
                Assert.True(renderer.IsResolved);
                Assert.Equal("flight-filled", renderer.ResolvedIconId);
                Assert.Null(artwork.Data);
                foreach (var unknown in new string?[] { null, " ", "unknown-icon", new string('x', 129) })
                {
                    icon.IconKey = unknown;
                    Assert.Same(artwork, icon.Child);
                    Assert.Null(artwork.Data);
                    Assert.Null(renderer.IconId);
                    Assert.False(renderer.IsResolved);
                }

                void RedirectToProduct(object? sender, AvaloniaPropertyChangedEventArgs change)
                {
                    if (change.Property == IconView.ResolvedIconIdProperty && renderer.ResolvedIconId == "book")
                        icon.IconKey = customKey;
                }
            }
            finally
            {
                window.Close();
                app.Resources.Remove(customKey);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Onboarding_OnlySuccessfulIconChangesReplaceInitialOrPriorArtwork()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(CategoryIconTests));
        await session.Dispatch(() =>
        {
            // Presentation only: never navigate/start storage or call real Infrastructure.
            var vm = new OnboardingViewModel(null!, null!, null!, null!, null!, null!, null!,
                NullLogger<OnboardingViewModel>.Instance);
            var view = new OnboardingView { DataContext = vm };
            var window = new Window { Content = view };
            try
            {
                window.Show();
                SettleLayout(window);
                var icon = Assert.Single(view.GetVisualDescendants().OfType<CategoryIcon>());
                var renderer = Assert.IsType<IconView>(icon.Child);
                Assert.Equal("IconFinancialLiteracy", icon.IconKey);
                Assert.Equal("menu-book-filled", renderer.ResolvedIconId);
                Assert.True(icon.TryFindResource("Brush.BrandInk", icon.ActualThemeVariant, out var fill));
                Assert.Same(fill, renderer.Foreground);
                Assert.Equal(24, renderer.IconSize);
                var viewbox = Assert.IsType<Viewbox>(icon.Parent);
                Assert.True(viewbox.Width > 0);
                Assert.Equal(viewbox.Width, viewbox.Height);

                vm.CurrentTip = Tip("missing-category-icon");
                var gradient = Assert.IsType<LinearGradientBrush>(
                    view.FindControl<Border>("GradientBackground")!.Background);
                Assert.Equal(Color.Parse("#112233"), gradient.GradientStops[0].Color);
                Assert.Equal(Color.Parse("#334455"), gradient.GradientStops[^1].Color);
                Assert.Equal(new[] { 0.0, 0.3, 0.6, 1.0 },
                    gradient.GradientStops.Select(stop => stop.Offset));
                Assert.Equal("IconFinancialLiteracy", icon.IconKey);
                Assert.Same(renderer, icon.Child);
                vm.CurrentTip = Tip("IconFood");
                Assert.Equal("restaurant-filled", renderer.ResolvedIconId);
                vm.CurrentTip = Tip("another-missing-icon");
                Assert.Equal("IconFood", icon.IconKey);
                Assert.Equal("restaurant-filled", renderer.ResolvedIconId);

                var custom = Geometry.Parse("M0 0 L24 0 L24 24 Z");
                view.Resources.Add("TestOnboardingCustom", custom);
                vm.CurrentTip = Tip("TestOnboardingCustom");
                var path = Assert.IsType<ProductPath>(icon.Child);
                Assert.Same(custom, path.Data);
                Assert.Same(fill, path.Fill);
                vm.CurrentTip = Tip("still-missing-icon");
                Assert.Equal("TestOnboardingCustom", icon.IconKey);
                Assert.Same(custom, path.Data);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

        static TipCardModel Tip(string key) => new(new DailyTipDto(
            0, "general", "General", "Title", "Body", "#112233", "#334455", key));
    }

    private static void SettleLayout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
