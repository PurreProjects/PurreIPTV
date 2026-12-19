using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App;

public partial class MainWindow : Window
{
    private readonly MainModel model;
    private bool closing, fullScreen, previewMuted;
    private WindowState before;

    public MainWindow(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainModel.Screen)) ShowScreen();
            if (e.PropertyName is nameof(MainModel.Screen) or nameof(MainModel.Notice)) ShowNotice();
        };
        model.Player.Finished += () => model.Watch.Finished(Film.Host);
        SourceInitialized += (_, _) => PaintTitleBar();
        ShowScreen();
        ShowNotice();
    }

    public bool IsFullScreen
    {
        get => fullScreen;
        set
        {
            if (fullScreen == value) return;
            fullScreen = value;
            if (model.IsLive)
            {
                // Full screen is for watching, so it has sound. Back beside the list it is as quiet as before.
                if (value) (previewMuted, model.Player.IsMuted) = (model.Player.IsMuted, false);
                else model.Player.IsMuted |= previewMuted;
            }
            if (value)
            {
                before = WindowState;
                // Windows only covers the taskbar when the window is maximised after its frame is gone.
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
                WindowState = before;
            }
            Header.Margin = value ? new Thickness(0) : new Thickness(40, 14, 40, 14);
            Header.MaxHeight = value ? 0 : double.PositiveInfinity;
            ShowNotice();
            Live.IsFullScreen = value;
            Film.IsFullScreen = value;
        }
    }

    private void ShowScreen()
    {
        var live = model.IsLive;
        Background = (Brush)FindResource(model.IsPlayer ? "Plum" : live ? "Teal" : "Plum");
        Switch.Background = (Brush)FindResource(live ? "TealButton" : "PlumRaised");
        WatchSide.IsChecked = model.IsWatch;
        LiveSide.IsChecked = live;
        if (!live && !model.IsPlayer) IsFullScreen = false;
        if (live) Live.Start();
        PaintTitleBar();
    }

    private void ShowNotice() =>
        NoticeBar.Visibility = model.Notice.Length > 0 && model.ShowHeader && !fullScreen ? Visibility.Visible : Visibility.Collapsed;

    private void OnWatchSide(object sender, RoutedEventArgs e)
    {
        model.Player.Stop();
        model.Screen = Screen.Watch;
    }

    private void OnLiveSide(object sender, RoutedEventArgs e) => model.Screen = Screen.Live;

    private void OnMenu(object sender, RoutedEventArgs e)
    {
        var refresh = new MenuItem { Header = "Update playlist now", IsEnabled = !model.IsBusy };
        refresh.Click += async (_, _) => await model.RefreshAsync();
        var change = new MenuItem { Header = "Change playlist" };
        change.Click += (_, _) => { model.Player.Stop(); model.Screen = Screen.Setup; };
        new ContextMenu { Items = { refresh, change }, PlacementTarget = MenuButton, Placement = PlacementMode.Bottom, IsOpen = true };
    }

    private void OnLanguages(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LanguageButton, Placement = PlacementMode.Bottom };
        Add("All languages", null);
        foreach (var (language, count) in model.LanguageCounts()) Add($"{(language.Length > 0 ? language : "Not marked")} ({count:N0})", language);
        Tick();
        menu.IsOpen = true;

        void Add(string text, string? language)
        {
            // The menu stays open, so you can pick several.
            var item = new MenuItem { Header = text, Tag = language, StaysOpenOnClick = true };
            item.Click += (_, _) => { model.ToggleLanguage(language); Tick(); };
            menu.Items.Add(item);
        }
        void Tick()
        {
            foreach (MenuItem item in menu.Items)
                item.IsChecked = item.Tag is string language ? model.State.Languages.Contains(language) : model.State.Languages.Count == 0;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.OriginalSource is TextBox || Keyboard.Modifiers != ModifierKeys.None) return;
        var player = model.Player;
        var watching = model.IsPlayer || model.IsLive;
        // Space and the arrows keep their normal meaning on buttons and in lists until you are in the player.
        var free = model.IsPlayer || fullScreen;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape when fullScreen: IsFullScreen = false; break;
            case Key.Escape when model.IsPlayer: model.Watch.Leave(); break;
            case Key.Escape when model.Watch.Detail is not null: model.Watch.CloseDetail(); break;
            case Key.F or Key.F11 when watching: IsFullScreen = !IsFullScreen; break;
            case Key.M when watching: player.IsMuted = !player.IsMuted; break;
            case Key.Space when model.IsPlayer: player.TogglePause(); break;
            case Key.Home when model.IsPlayer: player.Seek(0); break;
            case Key.OemComma when model.IsPlayer: player.Speed -= 0.25; break;
            case Key.OemPeriod when model.IsPlayer: player.Speed += 0.25; break;
            case Key.I when model.IsPlayer: Film.ToggleInfo(); break;
            case Key.Left when model.IsPlayer: player.Seek(player.Position - 10); break;
            case Key.Right when model.IsPlayer: player.Seek(player.Position + 10); break;
            case Key.Up when free: player.Volume += 5; break;
            case Key.Down when free: player.Volume -= 5; break;
            case Key.PageUp when model.IsLive: Live.Step(-1); break;
            case Key.PageDown when model.IsLive: Live.Step(1); break;
            default: e.Handled = false; break;
        }
        if (e.Handled) { Film.Wake(); Live.Wake(); }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closing) return;
        // VLC has to stop before its window disappears.
        e.Cancel = true;
        closing = true;
        Hide();
        await model.CloseAsync();
        Close();
    }

    /// <summary>Colours the Windows title bar to match. Windows 10 ignores this and keeps its own colour.</summary>
    private void PaintTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var dark = 1;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        var colour = model.IsLive ? 0x27230A : 0x190E1F; // Windows wants blue, green, red.
        _ = DwmSetWindowAttribute(handle, 35, ref colour, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
