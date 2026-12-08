using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace LEGDBComparer.Converters;

/// <summary>Maps a DiffKind name to a background tint (parameter "bg") or a foreground brush.</summary>
public sealed class DiffBrushConverter : IValueConverter
{
    public static readonly DiffBrushConverter Instance = new();

    private static readonly IBrush AddedBg = new SolidColorBrush(Color.Parse("#3043A047"));
    private static readonly IBrush RemovedBg = new SolidColorBrush(Color.Parse("#30E53935"));
    private static readonly IBrush Added = new SolidColorBrush(Color.Parse("#43A047"));
    private static readonly IBrush Removed = new SolidColorBrush(Color.Parse("#E53935"));
    private static readonly IBrush ChangedBg = new SolidColorBrush(Color.Parse("#30FB8C00"));
    private static readonly IBrush Changed = new SolidColorBrush(Color.Parse("#FB8C00"));
    private static readonly IBrush EmptyBg = new SolidColorBrush(Color.Parse("#15808080"));
    private static readonly IBrush Same = new SolidColorBrush(Color.Parse("#9E9E9E"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var bg = parameter as string == "bg";
        return (value as string) switch
        {
            "Added" => bg ? AddedBg : Added,
            "Removed" => bg ? RemovedBg : Removed,
            "Changed" => bg ? ChangedBg : Changed,
            "Empty" => bg ? EmptyBg : Same,
            _ => bg ? Brushes.Transparent : Same
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
