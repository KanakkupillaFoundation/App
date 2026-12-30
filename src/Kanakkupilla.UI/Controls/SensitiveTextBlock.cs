using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace Kanakkupilla.UI.Controls;

/// <summary>
/// Displays a bound financial value or an accessible non-sensitive replacement based on the
/// inherited privacy-presentation state. The source value remains unchanged.
/// </summary>
public sealed class SensitiveTextBlock : TextBlock
{
    public static readonly StyledProperty<string?> SensitiveTextProperty =
        AvaloniaProperty.Register<SensitiveTextBlock, string?>(nameof(SensitiveText));

    public static readonly StyledProperty<string> HiddenTextProperty =
        AvaloniaProperty.Register<SensitiveTextBlock, string>(
            nameof(HiddenText),
            "Amount hidden");

    public static readonly StyledProperty<bool> MaskWhenHiddenProperty =
        AvaloniaProperty.Register<SensitiveTextBlock, bool>(
            nameof(MaskWhenHidden),
            true);

    static SensitiveTextBlock()
    {
        SensitiveTextProperty.Changed.AddClassHandler<SensitiveTextBlock>(
            static (control, _) => control.UpdateDisplayedText());
        HiddenTextProperty.Changed.AddClassHandler<SensitiveTextBlock>(
            static (control, _) => control.UpdateDisplayedText());
        MaskWhenHiddenProperty.Changed.AddClassHandler<SensitiveTextBlock>(
            static (control, _) => control.UpdateDisplayedText());
        PrivacyPresentation.AreAmountsHiddenProperty.Changed.AddClassHandler<SensitiveTextBlock>(
            static (control, _) => control.UpdateDisplayedText());
    }

    public string? SensitiveText
    {
        get => GetValue(SensitiveTextProperty);
        set => SetValue(SensitiveTextProperty, value);
    }

    public string HiddenText
    {
        get => GetValue(HiddenTextProperty);
        set => SetValue(HiddenTextProperty, value);
    }

    public bool MaskWhenHidden
    {
        get => GetValue(MaskWhenHiddenProperty);
        set => SetValue(MaskWhenHiddenProperty, value);
    }

    private void UpdateDisplayedText()
    {
        var text = MaskWhenHidden && PrivacyPresentation.GetAreAmountsHidden(this)
            ? HiddenText
            : SensitiveText;
        SetCurrentValue(TextProperty, text);
        SetCurrentValue(AutomationProperties.NameProperty, text);
    }
}
