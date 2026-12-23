using System.IO;
using System.Windows;
using PurreIPTV.App.Dialogs;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Services.Updater.FinishIfAsked(e.Args)) { Shutdown(); return; }
        // PURREIPTV_DATA moves the data folder, for a portable copy or for testing.
        var root = Environment.GetEnvironmentVariable("PURREIPTV_DATA") is { Length: > 0 } custom ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PurreIPTV");

        // Switching profile starts the app again with --profile, so nothing of one profile stays in the other.
        var args = e.Args.ToList();
        var place = args.IndexOf("--profile");
        string? wanted = null;
        if (place >= 0 && place + 1 < args.Count) { wanted = args[place + 1]; args.RemoveRange(place, 2); }
        var maximized = args.Remove("--maximized");

        Profiles profiles;
        try { profiles = Profiles.Open(root, FirstName()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("PurreIPTV couldn't open its folder. Check that the disk isn't full.", "PurreIPTV");
            Shutdown();
            return;
        }

        var chosen = wanted is null ? null : profiles.Find(wanted);
        if (chosen is null && profiles.All.Count == 1) chosen = profiles.All[0];
        if (chosen is null)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var picker = new ProfilesWindow(profiles, null);
            picker.ShowDialog();
            if (picker.Chosen is not { } picked) { Shutdown(); return; }
            chosen = picked;
        }
        profiles.Remember(chosen);

        var model = new MainModel(profiles.FolderOf(chosen), root, profiles, chosen);
        var window = new MainWindow(model);
        if (maximized) window.WindowState = WindowState.Maximized;
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        // Started first, so a saved playlist never shows the setup page on its way in.
        _ = model.StartAsync(args.FirstOrDefault());
        window.Show();
    }

    /// <summary>The first profile is named after the person signed in to Windows.</summary>
    private static string FirstName()
    {
        var name = Environment.UserName.Split('.', '_', ' ')[0];
        return name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : "Me";
    }
}
