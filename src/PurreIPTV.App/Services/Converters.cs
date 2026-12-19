using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PurreIPTV.App.Services;

/// <summary>Visible when the value is true, above zero, or not empty. Pass "not" to turn it round.</summary>
public sealed class VisibleWhen : IValueConverter
{
    public static readonly VisibleWhen Instance = new();

    public object Convert(object? value, Type type, object? parameter, CultureInfo culture)
    {
        var on = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int n => n > 0,
            double d => d > 0,
            _ => true,
        };
        return on != (parameter as string == "not") ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type type, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Gives every name its own card colour, always the same one. "ink" returns the text colour for it.</summary>
public sealed class CardColour : IValueConverter
{
    public static readonly CardColour Instance = new();

    private static readonly (Brush Card, Brush Ink)[] Palette =
    [
        Pair("#F39A72", "#3C1326"), Pair("#1F4E6B", "#FFFFFF"), Pair("#FFC94D", "#4A2500"), Pair("#274A3C", "#FFFFFF"),
        Pair("#4B3A86", "#FFFFFF"), Pair("#CFE6D4", "#17402F"), Pair("#B9404A", "#FFFFFF"), Pair("#7FC4C9", "#10373D"),
        Pair("#B9D7E6", "#17364A"), Pair("#F3A3B1", "#4A1226"),
    ];

    private static (Brush, Brush) Pair(string card, string ink) => (Solid(card), Solid(ink));

    private static Brush Solid(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type type, object? parameter, CultureInfo culture)
    {
        uint hash = 2166136261;
        foreach (var c in value as string ?? "") hash = (hash ^ c) * 16777619;
        var pair = Palette[hash % Palette.Length];
        return parameter as string == "ink" ? pair.Ink : pair.Card;
    }

    public object ConvertBack(object? value, Type type, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Turns a fraction of 0 to 1 into a width, for progress lines. The parameter is the full width.</summary>
public sealed class FractionWidth : IValueConverter
{
    public static readonly FractionWidth Instance = new();

    public object Convert(object? value, Type type, object? parameter, CultureInfo culture) =>
        (value is double d ? d : 0) * double.Parse((string)parameter!, CultureInfo.InvariantCulture);

    public object ConvertBack(object? value, Type type, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
