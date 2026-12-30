using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Kanakkupilla.UI.Controls;

/// <summary>Converts DateTimeOffset / DateTimeOffset? ViewModel properties for CalendarDatePicker.SelectedDate (DateTime?).</summary>
public sealed class DateTimeOffsetToDateTimeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DateTimeOffset dto => dto.Date,
        DateTime dt => dt.Date,
        _ => null,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is DateTime dt)
            return new DateTimeOffset(DateTime.SpecifyKind(dt.Date, DateTimeKind.Unspecified), TimeSpan.Zero);

        if (value is null && targetType == typeof(DateTimeOffset))
            return BindingOperations.DoNothing;

        return null;
    }
}
