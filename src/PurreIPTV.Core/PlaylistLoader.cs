using System.Net;
using System.Text;

namespace PurreIPTV.Core;

/// <summary>A problem with a message that can be shown as it is.</summary>
public sealed class PlaylistException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Downloads or opens a playlist and turns it into a library.</summary>
public sealed class PlaylistLoader(HttpClient http)
{
    public const long MaxBytes = 400L * 1024 * 1024;

    public static bool IsWebLink(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0;

    /// <summary>
    /// Fetches everything in one piece. A link with a login in it goes through the provider's
    /// player interface first, because that has posters and descriptions and is rarely blocked.
    /// </summary>
    public async Task<byte[]> FetchAsync(string source, CancellationToken cancel = default)
    {
        source = source.Trim();
        if (!IsWebLink(source)) return await OpenFileAsync(source, cancel);

        var login = XtreamLogin.FromLink(source);
        if (login is not null)
        {
            try { if (await FetchXtreamAsync(login, cancel) is { } packed) return packed; }
            catch (DownloadException) { /* The playlist itself may still work. */ }
        }

        try { return await DownloadAsync(source, cancel); }
        catch (DownloadException e)
        {
            // A short link can lead to a link with a login in it.
            if (login is null && e.FinalLink is not null && XtreamLogin.FromLink(e.FinalLink) is { } found)
            {
                try { if (await FetchXtreamAsync(found, cancel) is { } packed) return packed; }
                catch (DownloadException second) { throw second.ForUser(); }
            }
            throw e.ForUser();
        }
    }

    public static Library Read(byte[] content, string source, CancellationToken cancel = default)
    {
        if (Xtream.IsPacked(content))
        {
            var library = Xtream.Read(content, cancel);
            return library.IsEmpty ? throw new PlaylistException("Your provider accepted the login but sent no channels or films.") : library;
        }

        source = source.Trim();
        var baseUri = IsWebLink(source) ? new Uri(source) : new Uri(Path.GetFullPath(source));
        using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var playlist = M3uParser.Parse(reader, baseUri, cancel);

        if (playlist.IsSingleStream)
        {
            var name = Path.GetFileNameWithoutExtension(baseUri.AbsolutePath);
            playlist = new M3uPlaylist([new M3uEntry(name, baseUri.AbsoluteUri, "Streams")], null, true, 0);
        }
        if (playlist.Entries.Count == 0)
            throw new PlaylistException("No channels or films were found. Check that the link is for an M3U playlist.");
        return LibraryBuilder.Build(playlist, cancel);
    }

    /// <summary>Fills in what the provider only tells when asked about one title: its description and episodes.</summary>
    public async Task LoadDetailsAsync(Title title, XtreamLogin login, CancellationToken cancel = default)
    {
        var id = Uri.EscapeDataString(title.RemoteId!);
        try
        {
            var answer = await DownloadAsync(title.IsSeries ? login.Api("get_series_info", "&series_id=" + id) : login.Api("get_vod_info", "&vod_id=" + id), cancel);
            Xtream.ReadDetails(title, answer, login);
            title.HasDetails = true;
        }
        catch (DownloadException e) { throw e.ForUser(); }
    }

    /// <summary>Downloads the guide and reads the channels you have.</summary>
    public async Task<Guide> LoadGuideAsync(string link, IReadOnlyCollection<Channel> channels, CancellationToken cancel = default)
    {
        try
        {
            var data = IsWebLink(link) ? await DownloadAsync(link, cancel) : await OpenFileAsync(link, cancel);
            return await Task.Run(() => Guide.Read(new MemoryStream(data), channels, DateTimeOffset.Now, cancel), cancel);
        }
        catch (DownloadException e) { throw e.ForUser(); }
    }

    /// <summary>Asks about one channel only, for providers without a full guide.</summary>
    public async Task<IReadOnlyList<Programme>> LoadProgrammesAsync(Channel channel, XtreamLogin login, CancellationToken cancel = default)
    {
        try { return Xtream.ReadProgrammes(await DownloadAsync(login.Api("get_simple_data_table", "&stream_id=" + Uri.EscapeDataString(channel.RemoteId!)), cancel)); }
        catch (DownloadException) { return []; }
    }

    /// <summary>Returns null when the server has no player interface.</summary>
    private async Task<byte[]?> FetchXtreamAsync(XtreamLogin login, CancellationToken cancel)
    {
        var account = await DownloadAsync(login.Api(), cancel);
        if (!Xtream.CheckLogin(account)) return null;

        var answers = new Dictionary<string, byte[]> { ["account"] = account };
        foreach (var (action, _) in Xtream.Lists)
        {
            // One list that fails should not cost you the others. Library.Missing tells which it was.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var answer = await DownloadAsync(login.Api(action), cancel);
                    if (!Xtream.IsList(answer)) continue;
                    answers[action] = answer;
                    break;
                }
                catch (DownloadException) { }
            }
        }
        return answers.Count > 1 ? Xtream.Pack(login, answers) : null;
    }

    private static async Task<byte[]> OpenFileAsync(string path, CancellationToken cancel)
    {
        try
        {
            if (!File.Exists(path)) throw new PlaylistException("That isn't a web link or a file on this computer.");
            return await File.ReadAllBytesAsync(path, cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PlaylistException("Windows couldn't open that file. Check that it isn't in use by another program.", e);
        }
    }

    private async Task<byte[]> DownloadAsync(string link, CancellationToken cancel)
    {
        try
        {
            using var response = await http.GetAsync(link, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (!response.IsSuccessStatusCode)
                throw new DownloadException(Explain(response.StatusCode)) { FinalLink = response.RequestMessage?.RequestUri?.AbsoluteUri };

            await using var body = await response.Content.ReadAsStreamAsync(cancel);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            for (int read; (read = await body.ReadAsync(chunk, cancel)) > 0;)
            {
                if (buffer.Length + read > MaxBytes) throw new DownloadException("The playlist is too large to load.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        catch (HttpRequestException e)
        {
            throw new DownloadException("Couldn't reach the server. Check the link and your internet connection.", e);
        }
        catch (TaskCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new DownloadException("The server took too long to answer. Try again in a moment.", e);
        }
        catch (IOException e)
        {
            throw new DownloadException("The download stopped before it was finished. Try again.", e);
        }
    }

    private sealed class DownloadException(string message, Exception? inner = null) : Exception(message, inner)
    {
        public string? FinalLink { get; init; }
        public PlaylistException ForUser() => new(Message, this);
    }

    private static string Explain(HttpStatusCode status) => (int)status switch
    {
        401 or 403 => "The server refused the link. Your subscription may have ended, or the link may be wrong.",
        404 => "There is no playlist at that link.",
        429 => "The server is asking you to wait before trying again.",
        // Not a standard code. IPTV servers send it when they refuse to hand out the list.
        884 => "Your provider refused to send the list (error 884). Ask them for your Xtream login, or whether they block VPNs or new apps.",
        _ => $"The server answered with an error ({(int)status}). Try again later.",
    };
}
