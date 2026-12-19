using System.IO;
using System.Windows;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Services.Updater.FinishIfAsked(e.Args)) { Shutdown(); return; }
        // PURREIPTV_DATA moves the data folder, for a portable copy or for testing.
        var folder = Environment.GetEnvironmentVariable("PURREIPTV_DATA") is { Length: > 0 } custom ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PurreIPTV");
        var model = new MainModel(folder);
        var window = new MainWindow(model);
        // Started first, so a saved playlist never shows the setup page on its way in.
        _ = model.StartAsync(e.Args.FirstOrDefault());
        window.Show();
    }
}
