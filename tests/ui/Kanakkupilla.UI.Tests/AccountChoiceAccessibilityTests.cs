using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class AccountChoiceAccessibilityTests
{
    public static AppBuilder BuildAvaloniaApp() => LiveTextBlockTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(0)]
    [InlineData(-750)]
    [InlineData(123456789)]
    public async Task CollapsedAccountSelectorAnnouncesLabelWithoutRawFinancialFields(int balance)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(AccountChoiceAccessibilityTests));
        await session.Dispatch(() =>
        {
            var cash = new AccountChoice(Guid.NewGuid(), "Audit Cash · Cash · INR", balance, Currency.INR);
            var bank = new AccountChoice(Guid.NewGuid(), "Audit Bank · Savings · USD", 987654321m, Currency.USD);
            var selector = new ComboBox { ItemsSource = new[] { cash, bank }, SelectedItem = cash };
            var window = new Window { Content = selector };
            try
            {
                window.Show();
                var peer = ControlAutomationPeer.CreatePeerForElement(selector);
                var value = Assert.IsAssignableFrom<IValueProvider>(peer);
                Assert.Equal(cash.Label, value.Value);
                var selection = Assert.IsAssignableFrom<ISelectionProvider>(peer);
                Assert.Equal(cash.Label, Assert.Single(selection.GetSelection()).GetName());

                selector.SelectedItem = bank;
                Assert.Equal(bank.Label, value.Value);
                Assert.Equal(bank.Label, Assert.Single(selection.GetSelection()).GetName());
                Assert.Equal((decimal)balance, cash.Balance);
                Assert.Equal(987654321m, bank.Balance);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
