using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) Link.Focus(); };
    }

    private MainModel Model => (MainModel)DataContext;

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        Add.IsEnabled = false;
        await Model.AddAsync();
        Add.IsEnabled = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Add.IsEnabled) OnAdd(sender, e);
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open a playlist", Filter = "M3U playlists|*.m3u;*.m3u8|All files|*.*" };
        if (dialog.ShowDialog() != true) return;
        Model.Source = dialog.FileName;
        OnAdd(sender, e);
    }

    private void OnSwitch(object sender, RoutedEventArgs e) => ((MainWindow)Window.GetWindow(this)).ManageProfiles();

    private void OnCancel(object sender, RoutedEventArgs e) =>
        Model.Screen = Model.Library.Films.Count + Model.Library.Series.Count > 0 ? Screen.Watch : Screen.Live;
}
