using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace LEGDBComparer.Converters;

public sealed class StatusBrushConverter : IValueConverter
{
    public static readonly StatusBrushConverter Instance = new();

    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#43A047"));
    private static readonly IBrush Orange = new SolidColorBrush(Color.Parse("#FB8C00"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#E53935"));
    private static readonly IBrush Gray = new SolidColorBrush(Color.Parse("#9E9E9E"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as string) switch
    {
        "Missing in Target" or "New" => Green,
        "Different" or "Modified" or "With differences" => Orange,
        "Extra in Target" or "Deleted" => Red,
        _ => Gray
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
