using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input.TextInput;

namespace Kanakkupilla.UI.Controls;

/// <summary>Edits credentials without exposing their text through accessibility values or events.</summary>
public sealed class SecureTextBox : TextBox
{
    public SecureTextBox()
    {
        PasswordChar = '*';
        TextInputOptions.SetIsSensitive(this, true);
        TextInputOptions.SetShowSuggestions(this, false);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    protected override AutomationPeer OnCreateAutomationPeer() => new SecureTextBoxAutomationPeer(this);

    private sealed class SecureTextBoxAutomationPeer : ControlAutomationPeer, IValueProvider
    {
        private readonly SecureTextBox _owner;

        public SecureTextBoxAutomationPeer(SecureTextBox owner) : base(owner)
        {
            _owner = owner;
            owner.PropertyChanged += OnOwnerPropertyChanged;
        }

        public bool IsReadOnly => _owner.IsReadOnly;
        public string Value => Mask(_owner.Text);

        public void SetValue(string? value)
        {
            EnsureEnabled();
            if (IsReadOnly) throw new InvalidOperationException("The credential field is read-only.");
            _owner.Text = value;
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
        protected override string? GetNameCore() => AutomationProperties.GetName(_owner) ?? _owner.PlaceholderText;
        protected override string? GetPlaceholderTextCore() => _owner.PlaceholderText;
        protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => Array.Empty<AutomationPeer>();

        private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TextProperty)
                RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty,
                    Mask(e.OldValue as string), Mask(e.NewValue as string));
        }

        private static string Mask(string? value) => new('*', value?.Length ?? 0);
    }
}
