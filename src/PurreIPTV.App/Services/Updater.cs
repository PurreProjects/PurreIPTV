using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace PurreIPTV.App.Services;

public sealed record Update(Version Version, Uri Download, string Sha256);

/// <summary>
/// Looks for a newer release on GitHub and installs it. A running program can't replace itself,
/// so the new version is started from a temporary folder and copies itself over the old one.
/// </summary>
public sealed class Updater(HttpClient http, string folder)
{
    private const string FinishArgument = "--finish-update";
    // PURREIPTV_UPDATES points somewhere else for testing.
    private static readonly string Source = Environment.GetEnvironmentVariable("PURREIPTV_UPDATES") is { Length: > 0 } custom ? custom
        : "https://api.github.com/repos/PurreProjects/PurreIPTV/releases/latest";

    public static Version Current { get; } = Trim(Assembly.GetExecutingAssembly().GetName().Version!);

    /// <summary>Returns null when there is nothing newer. Throws when the releases can't be read.</summary>
    public async Task<Update?> CheckAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Source);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        var root = json.RootElement;
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || Trim(version) <= Current) return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != "PurreIPTV-windows.zip") continue;
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            // Without a checksum there is no way to tell whether the download is whole.
            if (!digest.StartsWith("sha256:")) return null;
            return new Update(Trim(version), new Uri(asset.GetProperty("browser_download_url").GetString()!), digest["sha256:".Length..]);
        }
        return null;
    }

    /// <summary>Downloads and unpacks the update. The app has to close right after <see cref="Start"/>.</summary>
    public async Task<string> PrepareAsync(Update update, IProgress<int> progress)
    {
        var place = Path.Combine(folder, "update");
        if (Directory.Exists(place)) Directory.Delete(place, recursive: true);
        Directory.CreateDirectory(place);
        var zip = Path.Combine(place, "update.zip");
        using (var response = await http.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var from = await response.Content.ReadAsStreamAsync();
            await using var to = File.Create(zip);
            var chunk = new byte[1 << 17];
            long done = 0;
            for (int read; (read = await from.ReadAsync(chunk)) > 0;)
            {
                await to.WriteAsync(chunk.AsMemory(0, read));
                done += read;
                if (total > 0) progress.Report((int)(done * 100 / total));
            }
        }
        await using (var file = File.OpenRead(zip))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(file)).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download is damaged.");
        var files = Path.Combine(place, "new");
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, files));
        File.Delete(zip);
        // The program may lie in a folder of its own inside the zip.
        return Directory.GetFiles(files, "PurreIPTV.exe", SearchOption.AllDirectories).FirstOrDefault() ?? throw new InvalidDataException("The download has no program in it.");
    }

    public static void Start(string newProgram) => Process.Start(new ProcessStartInfo(newProgram)
    {
        ArgumentList = { FinishArgument, AppContext.BaseDirectory.TrimEnd('\\'), Environment.ProcessId.ToString() },
        WorkingDirectory = Path.GetDirectoryName(newProgram),
    });

    /// <summary>Runs in the new version: waits for the old one to close, takes its place and starts it. Returns false for a normal start.</summary>
    public static bool FinishIfAsked(string[] args)
    {
        if (args.Length != 3 || args[0] != FinishArgument) return false;
        var target = args[1];
        var program = Path.Combine(target, "PurreIPTV.exe");
        // Only ever write over an existing copy of this app.
        if (!File.Exists(program)) return true;
        try
        {
            if (int.TryParse(args[2], out var id))
                try { Process.GetProcessById(id).WaitForExit(30000); } catch (ArgumentException) { /* Already closed. */ }
            CopyAll(AppContext.BaseDirectory, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Windows.MessageBox.Show($"The update couldn't be installed in {target}. Close other copies of PurreIPTV and try again, or move the app to a folder of your own.\n\n{e.Message}", "PurreIPTV");
        }
        Process.Start(new ProcessStartInfo(program) { WorkingDirectory = target });
        return true;
    }

    private static void CopyAll(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var place = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            for (var attempt = 0; ; attempt++)
            {
                try { File.Copy(file, place, overwrite: true); break; }
                // Windows can hold on to a file for a moment after its program has closed.
                catch (IOException) when (attempt < 20) { Thread.Sleep(250); }
            }
        }
    }

    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
