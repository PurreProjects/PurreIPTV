using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace PurreIPTV.App.Dialogs;

/// <summary>What the small windows have in common: the colours, the font, and Esc to close.</summary>
public abstract class Dialog : Window
{
    protected Dialog(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 60;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Plum");
        Foreground = Brushes.White;
        FontFamily = (FontFamily)Application.Current.FindResource("AppFont");
        FontSize = 16;
        UseLayoutRounding = true;
        SourceInitialized += (_, _) =>
        {
            var (handle, dark, colour) = (new WindowInteropHelper(this).Handle, 1, 0x190E1F);
            _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 35, ref colour, sizeof(int));
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    protected static Button MakeButton(string text, Action click, bool primary = false, string? spoken = null)
    {
        var button = new Button { Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }, Style = (Style)Application.Current.FindResource(primary ? "Primary" : "Flat") };
        System.Windows.Automation.AutomationProperties.SetName(button, spoken ?? text);
        button.Click += (_, _) => click();
        return button;
    }

    protected static TextBlock MakeText(string text, double size = 16, bool bold = false, bool soft = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
        Foreground = soft ? (Brush)Application.Current.FindResource("PeachText") : Brushes.White,
    };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
