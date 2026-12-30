using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.TextInput;
using Kanakkupilla.UI.Controls;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SecureTextBoxTests
{
    public static AppBuilder BuildAvaloniaApp() => LiveTextBlockTests.BuildAvaloniaApp();

    [Theory]
    [InlineData("")]
    [InlineData("1234")]
    [InlineData("Synthetic Recovery 123!")]
    public async Task CredentialValuesAndChangeEventsExposeOnlyMasks(string initial)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SecureTextBoxTests));
        await session.Dispatch(() =>
        {
            var field = new SecureTextBox { Text = initial, PlaceholderText = "Test credential" };
            AutomationProperties.SetName(field, "Local PIN");
            var window = new Window { Content = field };
            try
            {
                window.Show();
                var peer = ControlAutomationPeer.CreatePeerForElement(field);
                var value = Assert.IsAssignableFrom<IValueProvider>(peer.GetProvider<IValueProvider>());
                Assert.Equal(new string('*', initial.Length), value.Value);
                Assert.Equal("Local PIN", peer.GetName());
                Assert.Equal(AutomationControlType.Edit, peer.GetAutomationControlType());
                Assert.Empty(peer.GetChildren());
                Assert.True(TextInputOptions.GetIsSensitive(field));
                Assert.False(TextInputOptions.GetShowSuggestions(field));
                var changes = new List<AutomationPropertyChangedEventArgs>();
                peer.PropertyChanged += (_, e) => changes.Add(e);

                value.SetValue("Changed123");
                Assert.Equal("Changed123", field.Text);
                Assert.Equal("**********", value.Value);
                var change = Assert.Single(changes, e => e.Property == ValuePatternIdentifiers.ValueProperty);
                Assert.Equal(new string('*', initial.Length), change.OldValue);
                Assert.Equal("**********", change.NewValue);
                field.Text = null;
                Assert.Equal(string.Empty, value.Value);
                Assert.Equal("Local PIN", peer.GetName());
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutomationCannotChangeReadOnlyOrDisabledCredentials(bool readOnly)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SecureTextBoxTests));
        await session.Dispatch(() =>
        {
            var field = new SecureTextBox { Text = "1234", IsReadOnly = readOnly, IsEnabled = readOnly };
            var value = Assert.IsAssignableFrom<IValueProvider>(ControlAutomationPeer.CreatePeerForElement(field));
            if (readOnly)
                Assert.Throws<InvalidOperationException>(() => value.SetValue("5678"));
            else
                Assert.Throws<ElementNotEnabledException>(() => value.SetValue("5678"));
            Assert.Equal("1234", field.Text);
            Assert.Equal("****", value.Value);
        }, CancellationToken.None);
    }
}
