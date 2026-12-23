using System.Diagnostics;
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
    private void OnVersion(object sender, RoutedEventArgs e) => Model.Open(Item<ViewModels.Version>(sender).Title);

    private void OnTrailer(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://www.youtube.com/watch?v=" + Model.Detail!.Card.Title.Trailer) { UseShellExecute = true });

    private void OnPageSize(object sender, SizeChangedEventArgs e) => Model.Columns = (int)((e.NewSize.Width - 60) / 204);

    private void OnEditGroups(object sender, RoutedEventArgs e) =>
        ((MainWindow)Window.GetWindow(this)).EditGroups(Model.IsSeries ? "series:" : "film:");

    private void OnGroupMenu(object sender, RoutedEventArgs e)
    {
        var shelf = Item<Shelf>(sender);
        var main = (MainModel)DataContext;
        var menu = Menus.At((Button)sender);
        menu.Add("Show all", () =>
        {
            Model.Tab = shelf.Key.StartsWith("film:") ? WatchTab.Films : WatchTab.Series;
            Model.Only = shelf.Key;
        }, icon: "\uE8A9");
        menu.Add("Move to the top", () => main.MoveGroupFirst(shelf.Key), icon: "\uE74A");
        menu.Add("Hide this group", () => main.HideGroup(shelf.Key), icon: "\uED1A");
        menu.IsOpen = true;
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At((Button)sender);
        foreach (var sort in Enum.GetValues<SortBy>()) menu.Add(WatchModel.SortLabel(sort), () => Model.Sort = sort, Model.Sort == sort);
        menu.IsOpen = true;
    }

    private void OnOnly(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At((Button)sender);
        var (groups, genres) = Model.Choices();
        menu.Add("All groups", () => Model.Only = "", Model.Only.Length == 0);
        menu.AddSeparator();
        if (genres.Count > 0) menu.AddHeading("Genres");
        foreach (var genre in genres) Add(genre);
        menu.AddHeading("Groups");
        foreach (var group in groups) Add(group);
        menu.IsOpen = true;
        void Add(string key) => menu.Add(key[(key.IndexOf(':') + 1)..], () => Model.Only = key, Model.Only == key);
    }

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
