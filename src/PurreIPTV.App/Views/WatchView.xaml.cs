using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PurreIPTV.App.Controls;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

public partial class WatchView : UserControl
{
    public WatchView() => InitializeComponent();

    private WatchModel Model => ((MainModel)DataContext).Watch;
    private static VideoHost Host => ((MainWindow)Application.Current.MainWindow).Film.Host;
    private static T Item<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    private void OnCard(object sender, RoutedEventArgs e) => Model.Open(Item<Card>(sender).Title);
    private void OnContinue(object sender, RoutedEventArgs e) => Model.Play(Item<Card>(sender).Title, Host);
    private void OnHeroPlay(object sender, RoutedEventArgs e) => Model.Play(Item<Hero>(sender).Card.Title, Host);
    private void OnHeroInfo(object sender, RoutedEventArgs e) => Model.Open(Item<Hero>(sender).Card.Title);

    private void OnDetailPlay(object sender, RoutedEventArgs e) => Model.Play(Model.Detail!.Card.Title, Host);
    private void OnEpisode(object sender, RoutedEventArgs e) => Model.Play(Model.Detail!.Card.Title, Host, Item<EpisodeRow>(sender).Episode);
    private void OnMyList(object sender, RoutedEventArgs e) => Model.ToggleMyList();
    private void OnRetry(object sender, RoutedEventArgs e) => Model.Detail?.Retry();
    private void OnClose(object sender, RoutedEventArgs e) => Model.CloseDetail();
    private void OnOutside(object sender, MouseButtonEventArgs e) => Model.CloseDetail();
    private void OnInside(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnForward(object sender, RoutedEventArgs e) => Move(sender, 1);
    private void OnBack(object sender, RoutedEventArgs e) => Move(sender, -1);

    private static void Move(object button, int direction)
    {
        var shelf = (StackPanel)((FrameworkElement)((FrameworkElement)button).Parent).Parent;
        if (Ui.Find<ScrollViewer>(shelf) is { } row) row.ScrollToHorizontalOffset(row.HorizontalOffset + direction * row.ViewportWidth * 0.8);
    }

    /// <summary>The wheel scrolls the page, and with Shift it scrolls the row under the pointer.</summary>
    private void OnShelfWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift && Ui.Find<ScrollViewer>((DependencyObject)sender) is { } row)
        {
            row.ScrollToHorizontalOffset(row.HorizontalOffset - e.Delta * 2);
            return;
        }
        ((UIElement)VisualTreeHelper.GetParent((DependencyObject)sender)).RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = sender });
    }
}
