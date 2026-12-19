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
        Process? app = null;
        try
        {
            app = Start(args[0], data);
            Shot("1-setup");
            ((ValuePattern)Find("Playlist link or file").GetCurrentPattern(ValuePattern.Pattern)).SetValue(TestServer.Link);
            Click("Add playlist");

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
            Thread.Sleep(10500);
            WaitForVideo();
            var info = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "StreamInfo")).Current.Name;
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

            Step("Full screen hides the controls and comes back");
            Click("Full screen");
            Thread.Sleep(4500);
            WaitForVideo();
            Shot("6-full-screen");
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
            Check(Find("Channels").FindFirst(TreeScope.Children, Condition.TrueCondition).Current.Name == "SE: Kanal Norr", "the Swedish channel comes first");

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
            Click(FindInMenu("German (2)"));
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
            Click("Salt Road", 20);
            Thread.Sleep(1500);
            Shot("10-panel-film");
            Click("Close details");
            Click("Lantern Street");
            Find("1. The First Light");
            Thread.Sleep(800);
            Shot("11-panel-series");
            Click("2. Number Nine");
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
            if (window.FindFirst(TreeScope.Descendants, condition) is { } found) return found;
        throw new Exception($"\"{name}\" did not appear.");
    }

    private static void Click(string name, int seconds = 10) => ((InvokePattern)Find(name, seconds).GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static void Click(AutomationElement element) => ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static bool Exists(string name) => window.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))) is not null;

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

    private static double MeasureSpeed()
    {
        double At() => ((RangeValuePattern)Find("Position").GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
        var (clock, from) = (Stopwatch.StartNew(), At());
        Thread.Sleep(6000);
        var to = At();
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
