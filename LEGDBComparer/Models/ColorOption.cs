using System.Collections.Generic;
using Avalonia.Media;

namespace LEGDBComparer.Models;

/// <summary>A selectable accent color for a connection. An empty Hex means "no color".</summary>
public sealed record ColorOption(string Name, string Hex)
{
    public IBrush Brush => !string.IsNullOrEmpty(Hex) && Color.TryParse(Hex, out var c)
        ? new SolidColorBrush(c)
        : Brushes.Transparent;

    public bool IsNone => string.IsNullOrEmpty(Hex);

    public static IReadOnlyList<ColorOption> Presets { get; } = new[]
    {
        new ColorOption("None", ""),
        new ColorOption("Blue", "#3B82F6"),
        new ColorOption("Teal", "#14B8A6"),
        new ColorOption("Green", "#22C55E"),
        new ColorOption("Amber", "#F59E0B"),
        new ColorOption("Red", "#EF4444"),
        new ColorOption("Pink", "#EC4899"),
        new ColorOption("Purple", "#8B5CF6"),
        new ColorOption("Gray", "#6B7280"),
    };
}
