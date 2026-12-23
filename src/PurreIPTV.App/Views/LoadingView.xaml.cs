using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

/// <summary>Shown while a playlist is read and there is nothing saved to show yet.</summary>
public partial class LoadingView : UserControl
{
    private static readonly string[] Tips =
    [
        "Tip: press E during a series to see every episode",
        "Tip: press I during a film to see how well it plays",
        "Tip: double-click the picture for full screen",
        "Tip: the wheel over the picture changes the volume",
        "Tip: choose a language for sound and subtitles in Settings",
    ];

    public LoadingView()
    {
        InitializeComponent();
        var alive = (Storyboard)Resources["Alive"];
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { alive.Stop(this); return; }
            Tip.Text = Tips[Random.Shared.Next(Tips.Length)];
            alive.Begin(this, true);
        };
    }

    private void OnCancel(object sender, RoutedEventArgs e) => ((MainModel)DataContext).CancelLoading();
}
