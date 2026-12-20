using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

/// <summary>The picture of a film, and the row of episodes under it. The controls float above, in <see cref="PlayerControls"/>.</summary>
public partial class PlayerView : UserControl
{
    private const double CardWidth = 308;

    private readonly DispatcherTimer keep = new() { Interval = TimeSpan.FromSeconds(15) };
    private PlayerControls? controls;
    private bool mini;
    private int shownSeason = -1;

    public PlayerView()
    {
        InitializeComponent();
        // Remember the position now and then, in case the computer is switched off.
        keep.Tick += (_, _) => { Model.Watch.KeepPosition(); Model.Save(); };
        IsVisibleChanged += (_, _) => { keep.IsEnabled = IsVisible; ShowControls(); };
        Host.PointerMoved += () => controls?.PointerMoved();
        Host.Clicked += () => { if (Model.Watch.IsTrayOpen) Model.Watch.CloseTray(); else if (!mini) controls?.Clicked(); };
        Host.DoubleClicked += ToggleFullScreen;
        Host.Wheel += step => controls?.Wheel(step);
        Host.LayoutUpdated += (_, _) => PlaceControls();
        MouseMove += (_, _) => controls?.PointerMoved();
        DataContextChanged += (_, _) =>
        {
            Model.Player.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Player.ShowPicture)) ShowPicture(); };
            Model.Watch.PropertyChanged += OnWatchChanged;
            ShowPicture();
        };
    }

    private MainModel Model => (MainModel)DataContext;
    private MainWindow Main => (MainWindow)Window.GetWindow(this);

    public bool IsFullScreen { set => Wake(); }

    /// <summary>In the small window only the picture is left.</summary>
    public bool IsMini
    {
        get => mini;
        set { mini = value; Host.DragsWindow = value; if (value) Model.Watch.CloseTray(); ShowControls(); }
    }

    public void Wake() { if (controls is { IsVisible: true }) controls.Wake(); }
    public void ToggleInfo() => controls?.ToggleInfo();
    public void SkipIntro() => controls?.SkipTheIntro();

    /// <summary>Takes the keyboard to the floating controls, which Tab cannot reach from here.</summary>
    public void FocusControls()
    {
        if (controls is not { IsVisible: true }) return;
        controls.Activate();
        controls.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void ShowPicture() => Host.Visibility = Model.Player.ShowPicture && !Model.Player.IsLive ? Visibility.Visible : Visibility.Hidden;

    // ---- the floating controls

    private void ShowControls()
    {
        if (IsVisible && !mini && !Model.Watch.IsTrayOpen)
        {
            if (controls is null)
            {
                controls = new PlayerControls(this) { Owner = Main, Width = 800, Height = 450 };
                controls.Owner.LocationChanged += (_, _) => PlaceControls();
            }
            PlaceControls();
            controls.Show();
        }
        else if (controls is { IsVisible: true })
        {
            var wasActive = controls.IsActive;
            controls.Hide();
            Host.HidePointer = false;
            if (wasActive && Main.IsVisible) Main.Activate();
        }
    }

    public void PlaceControls()
    {
        if (controls is null || !IsVisible || PresentationSource.FromVisual(Host) is not { CompositionTarget: { } target } || Main.WindowState == WindowState.Minimized) return;
        var size = target.TransformToDevice.Transform(new Vector(Host.ActualWidth, Host.ActualHeight));
        if (size.X >= 1 && size.Y >= 1) controls.MoveTo(Host.PointToScreen(new Point()), new Size(size.X, size.Y));
    }

    // ---- the episodes

    private void OnWatchChanged(object? sender, PropertyChangedEventArgs e)
    {
        var watch = Model.Watch;
        if (e.PropertyName == nameof(WatchModel.IsTrayOpen))
        {
            Tray.Visibility = watch.IsTrayOpen ? Visibility.Visible : Visibility.Collapsed;
            shownSeason = -1;
            ShowControls();
            if (watch.IsTrayOpen) Main.Activate();
        }
        if (e.PropertyName == nameof(WatchModel.TrayCount) && watch.IsTrayOpen)
        {
            var season = watch.TraySeasons.FirstOrDefault(s => s.IsCurrent)?.Number ?? 0;
            // Stay in place when only the pictures arrived.
            if (season == shownSeason) return;
            shownSeason = season;
            var episodes = watch.TrayEpisodes.ToList();
            var playing = Math.Max(0, episodes.FindIndex(x => x.IsPlaying));
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                Scroll(Row)?.ScrollToHorizontalOffset(playing * CardWidth);
                var place = watch.TraySeasons.ToList().FindIndex(s => s.IsCurrent);
                if (place >= 0) (Seasons.ItemContainerGenerator.ContainerFromIndex(place) as FrameworkElement)?.BringIntoView();
            });
        }
    }

    private static ScrollViewer? Scroll(DependencyObject o) =>
        o as ScrollViewer ?? (VisualTreeHelper.GetChildrenCount(o) > 0 ? Scroll(VisualTreeHelper.GetChild(o, 0)) : null);

    private void OnSideways(object sender, MouseWheelEventArgs e)
    {
        if (Scroll((DependencyObject)sender) is not { } scroll) return;
        scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - Math.Sign(e.Delta) * CardWidth);
        e.Handled = true;
    }

    private void MoveRow(int direction)
    {
        if (Scroll(Row) is not { } scroll) return;
        var cards = Math.Max(1, Math.Floor(scroll.ViewportWidth / CardWidth));
        scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + direction * cards * CardWidth);
    }

    private void OnTrayLeft(object sender, RoutedEventArgs e) => MoveRow(-1);
    private void OnTrayRight(object sender, RoutedEventArgs e) => MoveRow(1);
    private void OnTrayClose(object sender, RoutedEventArgs e) => Model.Watch.CloseTray();
    private void OnSeason(object sender, RoutedEventArgs e) => Model.Watch.ShowSeason(((SeasonTab)((FrameworkElement)sender).DataContext).Number);
    private void OnEpisode(object sender, RoutedEventArgs e) => Model.Watch.PlayEpisode(((EpisodeRow)((FrameworkElement)sender).DataContext).Episode, Host);

    // ---- the window

    public void ToggleFullScreen()
    {
        if (mini) Main.IsMini = false;
        else Main.IsFullScreen = !Main.IsFullScreen;
    }

    public void GoBack()
    {
        Main.IsFullScreen = false;
        Main.IsMini = false;
        Model.Watch.Leave();
    }

    private void OnRetry(object sender, RoutedEventArgs e) => Model.Player.Retry();
}
