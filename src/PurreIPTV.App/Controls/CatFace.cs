using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PurreIPTV.App.Controls;

/// <summary>The cat from the app icon, in the colour of a profile.</summary>
public sealed class CatFace : Viewbox
{
    public static readonly (string Name, Brush Brush)[] Palette =
    [
        ("Peach", Make("#FFAE7C")), ("Mint", Make("#5CC8B8")), ("Blue", Make("#7FA6FF")),
        ("Pink", Make("#F48FB1")), ("Yellow", Make("#F7C948")), ("Lilac", Make("#B79CFF")),
    ];

    public static Brush ColourOf(int colour) => Palette[Math.Clamp(colour, 0, Palette.Length - 1)].Brush;

    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(nameof(Colour), typeof(int), typeof(CatFace),
        new PropertyMetadata(0, (o, _) => ((CatFace)o).Paint()));

    public int Colour { get => (int)GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    private readonly Path ears, head;

    public CatFace()
    {
        var canvas = new Canvas { Width = 104, Height = 104, RenderTransform = new TranslateTransform(-8, -6) };
        ears = new Path { Data = Geometry.Parse("M18,48 L22,12 L48,32 Z M102,48 L98,12 L72,32 Z") };
        head = new Path { Data = new EllipseGeometry(new Point(60, 66), 50, 42) };
        canvas.Children.Add(ears);
        canvas.Children.Add(head);
        canvas.Children.Add(new Path { Fill = Make("#2A1422"), Data = new RectangleGeometry(new Rect(24, 42, 72, 50), 20, 20) });
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M37,63 Q45,55 53,63 M67,63 Q75,55 83,63"), Stroke = Brushes.White, StrokeThickness = 5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        });
        canvas.Children.Add(new Path { Data = Geometry.Parse("M54,74 H66 L60,81 Z"), Fill = Brushes.White });
        Child = canvas;
        IsHitTestVisible = false;
        Focusable = false;
        Paint();
    }

    private void Paint() => ears.Fill = head.Fill = ColourOf(Colour);

    private static Brush Make(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }
}
