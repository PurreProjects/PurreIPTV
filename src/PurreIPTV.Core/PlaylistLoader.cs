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

    public async Task<byte[]> FetchAsync(string source, CancellationToken cancel = default)
    {
        source = source.Trim();
        try
        {
            if (!IsWebLink(source))
            {
                if (!File.Exists(source)) throw new PlaylistException("That isn't a web link or a file on this computer.");
                return await File.ReadAllBytesAsync(source, cancel);
            }

            using var response = await http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (!response.IsSuccessStatusCode) throw new PlaylistException(Explain(response.StatusCode));

            await using var body = await response.Content.ReadAsStreamAsync(cancel);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            for (int read; (read = await body.ReadAsync(chunk, cancel)) > 0;)
            {
                if (buffer.Length + read > MaxBytes) throw new PlaylistException("The playlist is too large to load.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        catch (HttpRequestException e)
        {
            throw new PlaylistException("Couldn't reach the server. Check the link and your internet connection.", e);
        }
        catch (TaskCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new PlaylistException("The server took too long to answer. Try again in a moment.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PlaylistException(IsWebLink(source)
                ? "The download stopped before it was finished. Try again."
                : "Windows couldn't open that file. Check that it isn't in use by another program.", e);
        }
    }

    public static Library Read(byte[] content, string source, CancellationToken cancel = default)
    {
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

    private static string Explain(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "The server refused the link. Your subscription may have ended, or the link may be wrong.",
        HttpStatusCode.NotFound => "There is no playlist at that link.",
        HttpStatusCode.TooManyRequests => "The server is asking you to wait before trying again.",
        _ => $"The server answered with an error ({(int)status}). Try again later.",
    };
}
