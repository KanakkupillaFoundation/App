using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SelectionChoiceAccessibilityTests
{
    public static AppBuilder BuildAvaloniaApp() => LiveTextBlockTests.BuildAvaloniaApp();

    [Fact]
    public Task CurrencySelectorAnnouncesPresentationLabels()
        => VerifySelectorAsync(Currency.INR, "INR - Indian rupee", Currency.USD, "USD - US dollar");

    [Fact]
    public Task IdentifierSelectorDoesNotAnnounceInternalIdentifiers()
        => VerifySelectorAsync(Guid.NewGuid(), "Household", Guid.NewGuid(), "Another owner");

    [Fact]
    public Task NumericSelectorAnnouncesItsExplainedChoice()
        => VerifySelectorAsync(1, "Monthly", 12, "Yearly");

    private static async Task VerifySelectorAsync<T>(T firstValue, string firstLabel, T secondValue, string secondLabel)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SelectionChoiceAccessibilityTests));
        await session.Dispatch(() =>
        {
            var first = new SelectionChoice<T>(firstValue, firstLabel);
            var second = new SelectionChoice<T>(secondValue, secondLabel);
            var selector = new ComboBox { ItemsSource = new[] { first, second }, SelectedItem = first };
            var window = new Window { Content = selector };
            try
            {
                window.Show();
                var peer = ControlAutomationPeer.CreatePeerForElement(selector);
                var value = Assert.IsAssignableFrom<IValueProvider>(peer);
                var selection = Assert.IsAssignableFrom<ISelectionProvider>(peer);
                Assert.Equal(firstLabel, value.Value);
                Assert.Equal(firstLabel, Assert.Single(selection.GetSelection()).GetName());

                selector.SelectedItem = second;
                Assert.Equal(secondLabel, value.Value);
                Assert.Equal(secondLabel, Assert.Single(selection.GetSelection()).GetName());
                Assert.Equal(firstValue, first.Value);
                Assert.Equal(secondValue, second.Value);
                Assert.Equal(new SelectionChoice<T>(firstValue, firstLabel), first);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
