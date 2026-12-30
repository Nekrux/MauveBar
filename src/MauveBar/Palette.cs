using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MauveBar;

internal static class Palette
{
    public static readonly Brush Base = Make("#1E1E2E");
    public static readonly Brush Surface = Make("#313244");
    public static readonly Brush Text = Make("#CDD6F4");
    public static readonly Brush Muted = Make("#A6ADC8");
    public static readonly Brush Accent = Make("#CBA6F7");
    public static readonly Brush Dim = Make("#585B70");
    public static readonly Brush Transparent = Brushes.Transparent;
    private static Brush Make(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze(); return b;
    }
    public static TextBlock TextLine(string text, double size, Brush? brush = null)
        => new() { Text = text, FontSize = size, Foreground = brush ?? Text, TextTrimming = TextTrimming.CharacterEllipsis };
}

