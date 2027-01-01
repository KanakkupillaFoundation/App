using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Kanakkupilla.UI.Controls;

/// <summary>
/// Enables dragging frameless unified-chrome desktop windows from calm overlay backdrops
/// and top drag strips without interfering with buttons, text inputs, or scrollbars.
/// </summary>
public static class OverlayWindowDragBehavior
{
    public const double DefaultTopDragStripHeight = 44d;

    public static void AttachBackdropDrag(Control surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        surface.AddHandler(InputElement.PointerPressedEvent, OnSurfacePointerPressed, RoutingStrategies.Bubble);
    }

    public static Border CreateTopWindowDragStrip(double height = DefaultTopDragStripHeight)
    {
        var strip = new Border
        {
            Name = "PART_AppWindowDragStrip",
            Height = height,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
            Margin = OperatingSystem.IsMacOS() ? new Thickness(78, 0, 0, 0) : default,
            Background = Brushes.Transparent,
            IsHitTestVisible = true,
        };
        strip.PointerPressed += OnTopStripPointerPressed;
        return strip;
    }

    private static void OnTopStripPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || sender is not Control control)
            return;
        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
            return;
        if (TopLevel.GetTopLevel(control) is Window window)
        {
            window.BeginMoveDrag(e);
            e.Handled = true;
        }
    }

    private static void OnSurfacePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || sender is not Control surface)
            return;
        if (!e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed)
            return;
        if (IsInteractiveSource(e.Source as Visual, surface))
            return;
        if (TopLevel.GetTopLevel(surface) is Window window)
        {
            window.BeginMoveDrag(e);
            e.Handled = true;
        }
    }

    private static bool IsInteractiveSource(Visual? source, Visual stopAt)
    {
        for (var current = source; current is not null && !ReferenceEquals(current, stopAt); current = current.GetVisualParent())
        {
            if (current is Button
                or ToggleButton
                or CheckBox
                or RadioButton
                or TextBox
                or ComboBox
                or Slider
                or ScrollBar
                or Thumb
                or SelectableTextBlock
                or NumericUpDown
                or ListBoxItem
                or TabItem
                or DatePicker
                or TimePicker)
            {
                return true;
            }
        }

        return false;
    }
}
