using System.Windows;
using System.Windows.Media;

namespace PurreIPTV.App.Controls;

/// <summary>Small additions that the styles in Theme.xaml use.</summary>
public static class Ui
{
    public static readonly DependencyProperty CornerProperty = DependencyProperty.RegisterAttached(
        "Corner", typeof(CornerRadius), typeof(Ui), new PropertyMetadata(new CornerRadius(8)));
    public static CornerRadius GetCorner(DependencyObject o) => (CornerRadius)o.GetValue(CornerProperty);
    public static void SetCorner(DependencyObject o, CornerRadius value) => o.SetValue(CornerProperty, value);

    public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached(
        "Hint", typeof(string), typeof(Ui), new PropertyMetadata(""));
    public static string GetHint(DependencyObject o) => (string)o.GetValue(HintProperty);
    public static void SetHint(DependencyObject o, string value) => o.SetValue(HintProperty, value);

    public static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match || (match = Find<T>(child)!) is not null) return match;
        }
        return null;
    }
}
