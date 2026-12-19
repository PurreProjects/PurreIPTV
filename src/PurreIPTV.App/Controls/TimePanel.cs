using System.Windows;
using System.Windows.Controls;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Controls;

/// <summary>Places the programmes of one channel along a time line.</summary>
public sealed class TimePanel : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(Width(child, available.Width), available.Height));
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size size)
    {
        foreach (UIElement child in InternalChildren)
            if (Block(child) is { } block) child.Arrange(new Rect(block.From * size.Width, 0, Width(child, size.Width), size.Height));
        return size;
    }

    private static GuideBlock? Block(UIElement child) => (child as FrameworkElement)?.DataContext as GuideBlock;

    private static new double Width(UIElement child, double all) => Block(child) is { } block && !double.IsInfinity(all) ? Math.Max(0, (block.To - block.From) * all) : 0;
}
