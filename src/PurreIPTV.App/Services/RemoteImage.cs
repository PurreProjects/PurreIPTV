using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PurreIPTV.App.Services;

/// <summary>
/// Paints a border with a picture from the web. Pictures are kept on disk, few are fetched at
/// once, and a picture that has scrolled out of view before its turn is never fetched.
/// </summary>
public static class RemoteImage
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private const int KeepInMemory = 400;
    private const long KeepOnDisk = 500L * 1024 * 1024;

    private static readonly SemaphoreSlim Slots = new(6);
    private static readonly ConcurrentDictionary<string, BitmapSource?> Memory = new();
    private static readonly ConcurrentQueue<string> Order = new();
    private static readonly Dictionary<string, Task<BitmapSource?>> Loading = [];

    public static HttpClient? Http { get; set; }
    public static string? Folder { get; set; }
    /// <summary>Turns "tmdb:..." into the link of a poster. Null when no film database is set up.</summary>
    public static Func<string, Task<string?>>? Find { get; set; }

    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(RemoteImage), new PropertyMetadata(null, OnUrlChanged));

    public static readonly DependencyProperty StretchProperty = DependencyProperty.RegisterAttached(
        "Stretch", typeof(Stretch), typeof(RemoteImage), new PropertyMetadata(Stretch.UniformToFill));

    public static string? GetUrl(DependencyObject o) => (string?)o.GetValue(UrlProperty);
    public static void SetUrl(DependencyObject o, string? value) => o.SetValue(UrlProperty, value);
    public static Stretch GetStretch(DependencyObject o) => (Stretch)o.GetValue(StretchProperty);
    public static void SetStretch(DependencyObject o, Stretch value) => o.SetValue(StretchProperty, value);

    private static async void OnUrlChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var border = (Border)o;
        border.Background = null;
        if (e.NewValue is not string { Length: > 0 } url) return;

        if (!Memory.TryGetValue(url, out var picture))
        {
            await Slots.WaitAsync();
            try
            {
                if (GetUrl(border) != url) return;
                // The same picture is often wanted in two places at once. The second one waits for the first.
                // This runs on the window's own thread, so nothing can come in between.
                if (!Memory.TryGetValue(url, out picture))
                {
                    if (!Loading.TryGetValue(url, out var task)) Loading[url] = task = Task.Run(() => LoadFirstAsync(url));
                    picture = await task;
                    Loading.Remove(url);
                }
            }
            finally { Slots.Release(); }
            Remember(url, picture);
        }
        if (picture is not null && GetUrl(border) == url)
            border.Background = new ImageBrush(picture) { Stretch = GetStretch(border) };
    }

    /// <summary>Several links, one on each line: the first that works is used.</summary>
    private static async Task<BitmapSource?> LoadFirstAsync(string links)
    {
        foreach (var link in links.Split('\n'))
            if (await LoadAsync(link) is { } picture) return picture;
        return null;
    }

    private static void Remember(string url, BitmapSource? picture)
    {
        // A missing picture is remembered too, so it isn't asked for again and again.
        if (Memory.TryAdd(url, picture)) Order.Enqueue(url);
        while (Order.Count > KeepInMemory && Order.TryDequeue(out var oldest)) Memory.TryRemove(oldest, out _);
    }

    private static async Task<BitmapSource?> LoadAsync(string url)
    {
        try
        {
            var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)), 0, 16);
            var file = Folder is null ? null : Path.Combine(Folder, name);
            if (file is not null && File.Exists(file))
            {
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
                return Decode(await File.ReadAllBytesAsync(file));
            }

            if (url.StartsWith("tmdb:", StringComparison.Ordinal))
            {
                if (Find is null || await Find(url) is not { } found) return null;
                url = found;
            }
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http!.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes) return null;
            await response.Content.LoadIntoBufferAsync(MaxBytes, timeout.Token);
            var data = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            var picture = Decode(data);
            if (file is not null)
            {
                Directory.CreateDirectory(Folder!);
                // Under another name first, so a half-written picture is never read.
                var half = file + "." + Guid.NewGuid().ToString("N");
                await File.WriteAllBytesAsync(half, data);
                File.Move(half, file, overwrite: true);
            }
            return picture;
        }
        catch (Exception)
        {
            // A poster is decoration: whatever is wrong with it, the coloured title card stays.
            return null;
        }
    }

    private static BitmapSource Decode(byte[] data)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelWidth = 400;
        image.StreamSource = new MemoryStream(data);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Deletes the pictures that were used longest ago once the folder gets large.</summary>
    public static void TrimDisk()
    {
        try
        {
            if (Folder is null || !Directory.Exists(Folder)) return;
            long total = 0;
            foreach (var file in new DirectoryInfo(Folder).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc))
            {
                total += file.Length;
                if (total > KeepOnDisk) file.Delete();
            }
        }
        catch (IOException) { /* Tried again at the next start. */ }
    }
}
