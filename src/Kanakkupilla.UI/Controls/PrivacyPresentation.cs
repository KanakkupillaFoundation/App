using Avalonia;

namespace Kanakkupilla.UI.Controls;

public sealed class PrivacyPresentation : AvaloniaObject
{
    public static readonly AttachedProperty<bool> AreAmountsHiddenProperty =
        AvaloniaProperty.RegisterAttached<PrivacyPresentation, AvaloniaObject, bool>(
            "AreAmountsHidden",
            defaultValue: false,
            inherits: true);

    public static bool GetAreAmountsHidden(AvaloniaObject element)
        => element.GetValue(AreAmountsHiddenProperty);

    public static void SetAreAmountsHidden(AvaloniaObject element, bool value)
        => element.SetValue(AreAmountsHiddenProperty, value);
}
