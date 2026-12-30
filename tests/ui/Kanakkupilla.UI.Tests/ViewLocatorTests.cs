using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class ViewLocatorTests
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<DatePickerAccessibilityTests.DatePickerTestApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public void NullAndUnrelatedValuesHaveNoPresenter()
    {
        var locator = new ViewLocator();
        Assert.False(locator.Match(null));
        Assert.Null(locator.Build(null));
        var unrelated = new object();
        Assert.False(locator.Match(unrelated));
        Assert.Null(locator.Build(unrelated));
    }

    [Fact]
    public void UnsupportedViewModelMatchesTheHostTemplateButPresentsNothing()
    {
        var locator = new ViewLocator();
        var unsupported = new UnsupportedViewModel();
        Assert.True(locator.Match(unsupported));
        Assert.Null(locator.Build(unsupported));
    }

    [Fact]
    public async Task SupportedViewFactoriesReturnFreshUnparentedControls()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(ViewLocatorTests));
        await session.Dispatch(() =>
        {
            var locator = new ViewLocator();
            var model = new MoreViewModel(_ => throw new InvalidOperationException("No command should execute during presentation."));
            Assert.True(locator.Match(model));
            var first = Assert.IsType<MoreView>(locator.Build(model));
            var second = Assert.IsType<MoreView>(locator.Build(model));
            Assert.NotSame(first, second);
            Assert.Null(first.Parent);
            Assert.Null(second.Parent);
        }, CancellationToken.None);
    }

    [Fact]
    [RequiresUnreferencedCode("This headless resource-identity regression uses Avalonia's URI loader; production retains compile-time factories.")]
    public async Task MovedMoreViewRetainsItsCompiledLegacyResourceUrl()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(ViewLocatorTests));
        await session.Dispatch(() =>
        {
            var view = Assert.IsType<MoreView>(AvaloniaXamlLoader.Load(
                new Uri("avares://Kanakkupilla.UI/Views/MoreView.axaml")));
            Assert.Null(view.Parent);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Strings.en.axaml", "App.Name", "Kanakkupilla")]
    [InlineData("Strings.gateway.en.axaml", "Gateway.Title", "Optional services")]
    public async Task MovedDictionariesRetainTheirCompiledLegacyResourceUrls(
        string dictionaryName, string key, string expected)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(ViewLocatorTests));
        await session.Dispatch(() =>
        {
            var dictionary = new ResourceInclude(new Uri("avares://Kanakkupilla.UI/"))
            {
                Source = new Uri($"avares://Kanakkupilla.UI/Strings/{dictionaryName}"),
            }.Loaded;
            Assert.Equal(expected, Assert.IsType<string>(dictionary[key]));
        }, CancellationToken.None);
    }

    private sealed class UnsupportedViewModel : ViewModelBase { }
}
