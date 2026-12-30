using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Kanakkupilla.UI.Controls;

/// <summary>
/// Gives the themed date-selection button its owner's contextual accessible name.
/// An unnamed date picker still exposes a human-readable action.
/// </summary>
public sealed class DatePickerActionNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string name && !string.IsNullOrWhiteSpace(name) ? name : "Choose date";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
