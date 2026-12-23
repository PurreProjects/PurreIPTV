using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Automation;

namespace PurreIPTV.Smoke;

/// <summary>Uses the finished app the way a person would. Arguments: the program, and a folder for screenshots.</summary>
internal static class Program
{
    private static AutomationElement window = null!;
    private static string shots = "";

    private static int Main(string[] args)
    {
        shots = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(shots);
        var data = Directory.CreateTempSubdirectory("purreiptv").FullName;
        using var server = new TestServer();
        // The pretend provider has no update until the last step.
        Environment.SetEnvironmentVariable("PURREIPTV_UPDATES", "http://localhost:8123/latest");
        Process? app = null;
        try
        {
            app = Start(args[0], data);
            Shot("1-setup");
            ((ValuePattern)Find("Playlist link or file").GetCurrentPattern(ValuePattern.Pattern)).SetValue(TestServer.Link);
            Click("Add playlist");

            Step("The loading screen shows while the playlist is read");
            ById("LoadingStep", 3);
            Thread.Sleep(700);
            Shot("1b-loading");

            Step("The films side opens");
            Find("Home", 20);
            Thread.Sleep(2500);
            Shot("2-films");

            Step("A film has details and can go on my list");
            Click("Harbour Lights");
            Click("Add to my list");
            Find("Remove from my list");
            Thread.Sleep(800);
            Shot("3-film-details");
            Click("Close details");

            Step("Search finds a series, and an episode plays");
            ((ValuePattern)Find("Search titles").GetCurrentPattern(ValuePattern.Pattern)).SetValue("carou");
            Click("Carousel");
            Thread.Sleep(800);
            Shot("4-series-details");
            Click("Episode 2");
            WaitForVideo();
            Find("Next episode");
            Find("Mute");
            Shot("5-player");

            Step("It plays at normal speed");
            var normal = MeasureSpeed();
            Console.WriteLine($"  measured {normal:0.00}x");
            Check(normal is > 0.85 and < 1.15, $"the speed is {normal:0.00}");

            Step("Speed, picture and stream info work");
            Choose("Speed", "2x");
            Thread.Sleep(1500);
            var fast = MeasureSpeed();
            Check(fast is > 1.6 and < 2.4, $"double speed is {fast:0.00}");
            Choose("Speed", "Normal");
            Choose("More player settings", "Fill the window");
            Thread.Sleep(800);
            Choose("More player settings", "Stream info");
            Thread.Sleep(17000);
            WaitForVideo();
            var info = ById("StreamInfo").Current.Name;
            Console.WriteLine("  " + info.Replace("\n", "\n  "));
            Check(info.Contains("320 x 180"), "the stream info shows the picture size");
            var real = double.Parse(info.Split("really ")[1].TrimEnd('x'), System.Globalization.CultureInfo.InvariantCulture);
            Check(real is > 0.9 and < 1.1, $"the stream info measures {real} at normal speed");
            Shot("5b-player-tools");
            Click("Close stream info");
            Choose("More player settings", "Whole picture");

            Step("Jumping ahead works");
            ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(30);
            Thread.Sleep(4000);
            WaitForVideo();
            var at = ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
            Check(at is > 30 and < 45, $"the position after jumping to 30 is {at:0.0}");

            Step("A click on the picture never pauses, and the pause button does");
            var before = Position();
            ClickAt(0.3, 0.35);
            Thread.Sleep(3000);
            Check(Position() > before + 1.5, "it plays on after a click on the picture");
            Click("Play or pause");
            Thread.Sleep(1000);
            before = Position();
            Thread.Sleep(2000);
            Check(Math.Abs(Position() - before) < 0.5, "the pause button pauses");
            Shot("5c-paused");
            ClickAt(0.5, 0.5);
            Thread.Sleep(2500);
            Check(Position() > before + 0.5, "a real click on the play button plays");

            Step("Full screen hides the controls and comes back");
            Click("Full screen");
            Thread.Sleep(4500);
            WaitForVideo();
            Shot("6-full-screen");
            using (var screen = Capture())
            {
                var middle = screen.GetPixel(screen.Width / 2 + 25, screen.Height / 2 - 25);
                Check(middle.R + middle.G + middle.B < 600, "the controls are gone, with the pointer still in the middle");
            }
            Keys("{ESC}");
            Thread.Sleep(800);
            Click("Back");

            Step("The episode is under Continue watching");
            ((ValuePattern)Find("Search titles").GetCurrentPattern(ValuePattern.Pattern)).SetValue("");
            Find("Continue Carousel");
            Find("Continue S1 E2");
            Thread.Sleep(800);
            Shot("7-continue-watching");

            Step("Live TV plays, and changing channel works");
            Select("Live TV");
            WaitForVideo();
            Check(Find("Channel list").FindFirst(TreeScope.Children, Condition.TrueCondition).Current.Name == "SE: Kanal Norr", "the Swedish channel comes first");

            Step("Choosing a group clears an old search");
            ((ValuePattern)Find("Search channels").GetCurrentPattern(ValuePattern.Pattern)).SetValue("no such channel");
            Thread.Sleep(800);
            Select("Sport");
            Find("Arena One");
            Select("All channels");
            Select("Arena One");
            Thread.Sleep(1500);
            WaitForVideo();
            Click("Add favourite");
            Shot("8-live");

            Step("The live picture is silent beside the list and has sound in full screen");
            Find("Turn on sound");
            Click("Full screen");
            Find("Mute", 2);
            Thread.Sleep(500);
            Keys("{ESC}");
            Find("Turn on sound");
            Click("Turn on sound");
            Select("Arena Two");
            Thread.Sleep(1500);
            WaitForVideo();
            Find("Mute");

            Step("A dead channel ends with a clear message");
            Select("News");
            Select("Off Air");
            Find("Try again", 40);
            Shot("9-dead-channel");

            Step("Other languages are hidden until you choose them");
            Check(!Exists("DE | TV"), "the German group is hidden");
            Click("Languages");
            Thread.Sleep(700);
            Shot("9b-languages");
            Click(FindInMenu("German"));
            Find("DE | TV");
            Keys("{ESC}");
            Thread.Sleep(500);

            Step("Closing is quick, and no password is saved in plain text");
            ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
            Check(app.WaitForExit(10000), "the app closes within ten seconds");
            Check(app.ExitCode == 0, $"the exit code is {app.ExitCode}");
            foreach (var file in Directory.GetFiles(data))
                Check(!File.ReadAllText(file).Contains(TestServer.Password), $"{Path.GetFileName(file)} holds no password");

            Step("The next start remembers the playlist, without asking or downloading again");
            app = Start(args[0], data);
            Check(!Exists("Playlist link or file"), "the setup page stays away");
            Find("Continue Carousel", 20);
            Check(server.Downloads == 1, $"the playlist was downloaded {server.Downloads} time(s)");
            app.Kill();
            app.WaitForExit();

            Step("A provider that refuses the playlist with 884 works too");
            var second = Directory.CreateTempSubdirectory("purreiptv").FullName;
            app = Start(args[0], second);
            ((ValuePattern)Find("Playlist link or file").GetCurrentPattern(ValuePattern.Pattern)).SetValue(TestServer.BlockedLink);
            Click("Add playlist");
            Find("Home", 20);
            Thread.Sleep(2000);
            Shot("10-panel-home");

            Step("A search shows the language of every copy, and looks it up when it isn't marked");
            ((ValuePattern)Find("Search titles").GetCurrentPattern(ValuePattern.Pattern)).SetValue("salt road");
            Thread.Sleep(1500);
            var copies = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, "Salt Road"), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            string[] languages = [];
            for (var i = 0; i < 50 && languages.Length != 3 || languages.Contains("Language not marked"); i++, Thread.Sleep(200))
            {
                languages = window.FindAll(TreeScope.Descendants, copies).Cast<AutomationElement>().Select(x => x.Current.HelpText).ToArray();
                if (i > 60) break;
            }
            Check(string.Join(", ", languages.Order()) == "English, Swedish, Swedish", "the languages are " + string.Join(", ", languages));
            Thread.Sleep(800);
            Shot("10b-search-languages");
            Click("Salt Road");
            Find("English, EN | Adventure");
            Find("Trailer");
            Thread.Sleep(800);
            Shot("10c-film-versions");
            Click("English, EN | Adventure");
            Thread.Sleep(300);
            Click("Close details");

            Step("Films can be sorted");
            ((ValuePattern)Find("Search titles").GetCurrentPattern(ValuePattern.Pattern)).SetValue("");
            Select("Films");
            Choose("Sort", "Best rated");
            Thread.Sleep(1200);
            Shot("10d-best-rated");
            Select("Home");
            Click("Lantern Street");
            Find("1. The First Light");
            Thread.Sleep(800);
            Shot("11-panel-series");
            Click("1. The First Light");
            WaitForVideo();

            Step("The episodes are a row of pictures, with every season");
            Click("Episodes");
            Find("2. Number Nine");
            Thread.Sleep(2500);
            Shot("11d-episodes");
            Click("Season 2");
            Find("1. A New Key");
            Thread.Sleep(1200);
            Shot("11e-season-2");
            Click("Season 1");
            Click("2. Number Nine");
            Thread.Sleep(1500);
            WaitForVideo();
            Click("Episodes");
            Click("1. The First Light");
            Thread.Sleep(1500);
            WaitForVideo();

            Step("The next episode is offered near the end");
            ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(52);
            ById("NextNow", 15);
            Thread.Sleep(600);
            Shot("11b-next-episode");
            Click(ById("NextNow"));
            Thread.Sleep(1500);
            WaitForVideo();
            ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(30);
            Thread.Sleep(3000);
            Click("Back");
            Find("Continue S1 E2");

            Step("After a restart the episode continues, although its series has to be fetched again");
            ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
            Check(app.WaitForExit(10000), "the app closes within ten seconds");
            foreach (var file in Directory.GetFiles(second))
                Check(!File.ReadAllText(file).Contains(TestServer.Password), $"{Path.GetFileName(file)} holds no password");
            app = Start(args[0], second);
            Click("Continue Lantern Street", 20);
            WaitForVideo();
            Thread.Sleep(1500);
            var resumed = ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
            Check(resumed > 25, $"the episode continues at {resumed:0.0}");
            Click("Back");
            Select("Live TV");
            WaitForVideo();

            Step("One channel in two qualities, with what is on now");
            Find("SE: Panel News");
            Choose("Quality", "HD");
            Thread.Sleep(1500);
            WaitForVideo();
            Shot("12-live-guide-info");

            Step("The guide, and starting a programme over");
            Select("Guide");
            Thread.Sleep(1500);
            Shot("12b-guide");
            Click("Start over");
            WaitForVideo();
            Check(server.Recordings > 0, "the recording came from the archive");
            Thread.Sleep(500);
            Shot("12c-start-over");
            Click("Back");
            WaitForVideo();
            Select("Channels");

            Step("The small window");
            Choose("More channel options", "Small window on top");
            Thread.Sleep(1200);
            Check(window.Current.BoundingRectangle.Width < 700, "the window is small");
            WaitForVideo();
            Shot("13-small-window");
            Click("Back to the app");
            Thread.Sleep(800);
            Check(window.Current.BoundingRectangle.Width > 900, "the window is back to its size");

            Step("Two channels at once");
            Choose("More channel options", "Several channels at once");
            WaitForVideo();
            Click("Add a channel");
            ((SelectionItemPattern)FindAnywhere("Panel Sport", ControlType.ListItem).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(3500);
            Shot("14-two-channels");
            Click("Sound for Panel Sport");
            Thread.Sleep(2500);
            WaitForVideo();
            Click("Back to Live TV");
            WaitForVideo();

            Step("Groups and settings");
            Click("Main menu");
            FindInMenu("Settings");
            Thread.Sleep(500);
            Shot("15a-menu");
            Keys("{ESC}");
            Thread.Sleep(300);
            Choose("Main menu", "Edit groups");
            var save = FindAnywhere("Save groups", ControlType.Button);
            ShotScreen("15-groups");
            Click(save);
            Thread.Sleep(500);
            Choose("Main menu", "Settings");
            FindAnywhere("Check for updates", ControlType.Button);
            ShotScreen("16-settings");
            Keys("{ESC}");
            Thread.Sleep(500);

            Step("A new profile opens with no playlist, and the app then asks who's watching");
            Click(ById("ProfileButton"));
            FindInMenu("Add profile");
            Thread.Sleep(500);
            Shot("18-profile-menu");
            Click(FindInMenu("Add profile"));
            ((ValuePattern)FindAnywhere("Profile name", ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).SetValue("Kids");
            Click(FindAnywhere("Pink", ControlType.Button));
            Thread.Sleep(400);
            ShotScreen("18b-new-profile");
            Click(FindAnywhere("Create profile", ControlType.Button));
            Check(app.WaitForExit(30000), "the app closes to open the new profile");
            app = Attach(app.Id);
            Find("Playlist link or file", 20);
            Check(Exists("Kids"), "the new profile is named on the setup page");
            Thread.Sleep(800);
            Shot("18c-kids-setup");
            app.Kill();
            app.WaitForExit();
            app = Start(args[0], second);
            Find("Who's watching?", 15);
            Thread.Sleep(800);
            Shot("19-who-is-watching");
            Click("Manage profiles");
            Thread.Sleep(600);
            Shot("19b-manage");
            Click("Edit Kids");
            Click(FindAnywhere("Delete profile", ControlType.Button));
            Thread.Sleep(300);
            Click(FindAnywhere("Delete profile", ControlType.Button));
            Thread.Sleep(600);
            Check(!Exists("Edit Kids"), "the profile is deleted");
            Click("Done");
            Click(Button("Runneradmin"));
            for (var i = 0; i < 50 && !Exists("Films and series"); i++) { Thread.Sleep(300); app.Refresh(); if (app.MainWindowHandle != IntPtr.Zero) window = AutomationElement.FromHandle(app.MainWindowHandle); }
            Check(Exists("Films and series"), "the picked profile opens with its playlist");
            app.Kill();
            app.WaitForExit();

            Step("An update installs itself");
            var installed = Directory.CreateTempSubdirectory("installed").FullName;
            var published = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
            foreach (var file in Directory.GetFiles(published, "*", SearchOption.AllDirectories))
            {
                var place = Path.Combine(installed, Path.GetRelativePath(published, file));
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.Copy(file, place);
            }
            using (var pack = new MemoryStream())
            {
                using (var zip = new System.IO.Compression.ZipArchive(pack, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var file in Directory.GetFiles(published, "*", SearchOption.AllDirectories))
                        System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, file, Path.GetRelativePath(published, file).Replace('\\', '/'), System.IO.Compression.CompressionLevel.NoCompression);
                    using var note = new StreamWriter(zip.CreateEntry("updated.txt").Open());
                    note.Write("new");
                }
                server.UpdateZip = pack.ToArray();
            }
            app = Start(Path.Combine(installed, "PurreIPTV.exe"), second);
            Find("Update now", 20);
            Thread.Sleep(1200);
            Shot("17-update");
            Click("Update now");
            Check(app.WaitForExit(60000), "the old version closes");
            for (var i = 0; i < 120 && !File.Exists(Path.Combine(installed, "updated.txt")); i++) Thread.Sleep(500);
            Check(File.Exists(Path.Combine(installed, "updated.txt")), "the new files are in place");
            Process? again = null;
            for (var i = 0; i < 60 && again is null; i++, Thread.Sleep(500))
                again = Process.GetProcessesByName("PurreIPTV").FirstOrDefault(p => { try { return p.MainModule!.FileName.StartsWith(installed, StringComparison.OrdinalIgnoreCase); } catch (Exception) { return false; } });
            Check(again is not null, "the new version starts by itself");
            again!.Kill();
            Console.WriteLine("Everything passed.");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED: " + e);
            try { Shot("failed"); } catch (Exception shot) { Console.WriteLine(shot.Message); }
            return 1;
        }
        finally
        {
            if (app is { HasExited: false }) app.Kill();
        }
    }

    private static AutomationElement Button(string name) => Windows().Select(w => w.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))).First(e => e is not null);

    /// <summary>Follows the app when it starts again by itself, as when switching profile.</summary>
    private static Process Attach(int before)
    {
        for (var i = 0; i < 150; i++, Thread.Sleep(200))
            foreach (var found in Process.GetProcessesByName("PurreIPTV"))
            {
                if (found.Id == before) continue;
                found.Refresh();
                if (found.MainWindowHandle == IntPtr.Zero) continue;
                window = AutomationElement.FromHandle(found.MainWindowHandle);
                Thread.Sleep(1500);
                return found;
            }
        throw new Exception("The app didn't start again.");
    }

    private static Process Start(string program, string data)
    {
        var app = Process.Start(new ProcessStartInfo(Path.GetFullPath(program)) { Environment = { ["PURREIPTV_DATA"] = data }, RedirectStandardError = true })!;
        app.ErrorDataReceived += (_, e) => { if (e.Data is not null) Console.WriteLine("  app: " + e.Data); };
        app.BeginErrorReadLine();
        for (var i = 0; i < 100; i++)
        {
            if (app.HasExited) throw new Exception($"The app stopped with code {app.ExitCode}.");
            app.Refresh();
            if (app.MainWindowHandle != IntPtr.Zero)
            {
                window = AutomationElement.FromHandle(app.MainWindowHandle);
                Thread.Sleep(1500);
                return app;
            }
            Thread.Sleep(200);
        }
        throw new Exception("No window appeared.");
    }

    private static void Step(string text) => Console.WriteLine("- " + text);

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("Not true: " + what);
    }

    private static AutomationElement Find(string name, int seconds = 10)
    {
        var condition = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new NotCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)));
        for (var until = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < until; Thread.Sleep(200))
            // The controls over a film are a window of their own.
            foreach (var top in Windows())
                if (top.FindFirst(TreeScope.Descendants, condition) is { } found) return found;
        throw new Exception($"\"{name}\" did not appear.");
    }

    private static IEnumerable<AutomationElement> Windows()
    {
        yield return window;
        var mine = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, window.Current.ProcessId), new PropertyCondition(AutomationElement.NameProperty, "Player controls"));
        if (AutomationElement.RootElement.FindFirst(TreeScope.Children, mine) is { } controls) yield return controls;
        // Windows that belong to another one can also be listed under it.
        if (window.FindFirst(TreeScope.Children, mine) is { } inside) yield return inside;
    }

    private static AutomationElement ById(string id, int seconds = 10)
    {
        for (var until = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < until; Thread.Sleep(200))
            foreach (var top in Windows())
                if (top.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)) is { } found) return found;
        throw new Exception($"\"{id}\" did not appear.");
    }

    private static double Position() => ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;

    /// <summary>A real click with the mouse, at a place in the window given as fractions.</summary>
    private static void ClickAt(double x, double y)
    {
        var area = window.Current.BoundingRectangle;
        System.Windows.Forms.Cursor.Position = new Point((int)(area.X + area.Width * x), (int)(area.Y + area.Height * y));
        Thread.Sleep(200);
        mouse_event(2, 0, 0, 0, 0);
        mouse_event(4, 0, 0, 0, 0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(int what, int x, int y, int data, IntPtr extra);

    private static void Click(string name, int seconds = 10) => ((InvokePattern)Find(name, seconds).GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static void Click(AutomationElement element) => ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static bool Exists(string name) => Windows().Any(top => top.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))) is not null);

    private static void Choose(string button, string item)
    {
        Click(button);
        Click(FindInMenu(item));
        Thread.Sleep(300);
    }

    /// <summary>Menus are small windows of their own, so they are found by the program they belong to.</summary>
    private static AutomationElement FindInMenu(string name)
    {
        var mine = new PropertyCondition(AutomationElement.ProcessIdProperty, window.Current.ProcessId);
        var item = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem));
        for (var i = 0; i < 40; i++, Thread.Sleep(150))
            foreach (AutomationElement top in AutomationElement.RootElement.FindAll(TreeScope.Children, mine))
                if (top.FindFirst(TreeScope.Descendants, item) is { } found) return found;
        throw new Exception($"The menu has no \"{name}\".");
    }

    private static AutomationElement FindAnywhere(string name, ControlType type)
    {
        var mine = new PropertyCondition(AutomationElement.ProcessIdProperty, window.Current.ProcessId);
        var item = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, type));
        for (var i = 0; i < 50; i++, Thread.Sleep(200))
            foreach (AutomationElement top in AutomationElement.RootElement.FindAll(TreeScope.Children, mine))
                if (top.FindFirst(TreeScope.Descendants, item) is { } found) return found;
        throw new Exception($"\"{name}\" did not appear in any window.");
    }

    /// <summary>Takes in the small windows on top as well.</summary>
    private static void ShotScreen(string name)
    {
        Thread.Sleep(700);
        Shot(name);
    }

    private static double MeasureSpeed()
    {
        double At() => ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
        // VLC reports the position in steps of up to 1.5 seconds, so this measures from one step to another.
        double Next(double old)
        {
            for (var i = 0; i < 100; i++, Thread.Sleep(50))
                if (At() is var now && now != old) return now;
            throw new Exception("The position stands still.");
        }
        var from = Next(At());
        var clock = Stopwatch.StartNew();
        Thread.Sleep(6000);
        var to = Next(At());
        return (to - from) / clock.Elapsed.TotalSeconds;
    }

    private static void Select(string name)
    {
        ((SelectionItemPattern)Find(name).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        // Selecting a radio button through automation does not click it, so press it as well.
        if (Find(name).Current.ControlType == ControlType.RadioButton) { Find(name).SetFocus(); Keys(" "); }
    }

    private static void Keys(string keys) => System.Windows.Forms.SendKeys.SendWait(keys);

    private static Bitmap Capture()
    {
        var area = window.Current.BoundingRectangle;
        var picture = new Bitmap((int)area.Width, (int)area.Height);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen((int)area.X, (int)area.Y, 0, 0, picture.Size);
        return picture;
    }

    private static void Shot(string name)
    {
        using var picture = Capture();
        picture.Save(Path.Combine(shots, name + ".png"), ImageFormat.Png);
    }

    /// <summary>Waits until the blue field of the test video is really on the screen.</summary>
    private static void WaitForVideo()
    {
        for (var i = 0; i < 60; i++)
        {
            using var picture = Capture();
            int blue = 0, all = 0;
            for (var y = 0; y < picture.Height; y += 8)
                for (var x = 0; x < picture.Width; x += 8)
                {
                    var c = picture.GetPixel(x, y);
                    all++;
                    if (Math.Abs(c.R - 40) < 25 && Math.Abs(c.G - 110) < 25 && Math.Abs(c.B - 200) < 25) blue++;
                }
            if (blue > all / 6) return;
            Thread.Sleep(250);
        }
        throw new Exception("No moving picture appeared.");
    }
}
