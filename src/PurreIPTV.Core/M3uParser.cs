using System.Globalization;

namespace PurreIPTV.Core;

/// <summary>
/// Reads extended M3U playlists. Real playlists are messy, so a broken line is skipped
/// and never stops the rest from loading.
/// </summary>
public static class M3uParser
{
    private static readonly HashSet<string> NetworkSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "rtsp", "rtmp", "rtmps", "udp", "rtp", "mms", "srt",
    };

    /// <param name="baseUri">Where the playlist came from, used for relative links.</param>
    public static M3uPlaylist Parse(TextReader reader, Uri? baseUri = null, CancellationToken cancel = default)
    {
        var entries = new List<M3uEntry>();
        string? guide = null, group = null, userAgent = null, referrer = null;
        ExtInf? info = null;
        var skipped = 0;

        while (reader.ReadLine() is { } raw)
        {
            cancel.ThrowIfCancellationRequested();
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;

            if (line[0] != '#')
            {
                // A bare word counts as a relative link only where a link is expected. Otherwise an
                // error page sent instead of a playlist would turn into a list of channels.
                var expected = info is not null || baseUri?.IsFile == true || line.Contains("://", StringComparison.Ordinal);
                var url = expected && line[0] != '<' ? ResolveUrl(line, baseUri) : null;
                if (url is null)
                {
                    skipped++;
                }
                else
                {
                    var title = info?.Title is { Length: > 0 } t ? t : NameFromUrl(url);
                    entries.Add(new M3uEntry(title, url,
                        info?.Get("group-title") ?? group ?? "",
                        info?.Get("tvg-logo") ?? "",
                        info?.Get("tvg-id") ?? "",
                        info?.Duration ?? -1,
                        userAgent ?? info?.Get("user-agent"),
                        referrer,
                        info?.Get("catchup") ?? info?.Get("catchup-type") ?? "",
                        info?.Get("catchup-source") ?? "",
                        int.TryParse(info?.Get("catchup-days") ?? info?.Get("timeshift") ?? info?.Get("tvg-rec"), out var days) ? Math.Clamp(days, 0, 30)
                            : info?.Get("catchup") is not null ? 1 : 0));
                }
                info = null;
                group = userAgent = referrer = null;
            }
            else if (StartsWith(line, "#EXTINF:"))
            {
                info = ParseExtInf(line["#EXTINF:".Length..]);
            }
            else if (StartsWith(line, "#EXTM3U"))
            {
                var header = ReadAttributes(line, "#EXTM3U".Length, out _);
                guide ??= First(header, "url-tvg") ?? First(header, "x-tvg-url");
                // Some providers list several guides, separated by commas.
                guide = guide?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            }
            else if (StartsWith(line, "#EXTGRP:"))
            {
                group = line["#EXTGRP:".Length..].Trim();
            }
            else if (StartsWith(line, "#EXTVLCOPT:http-user-agent="))
            {
                userAgent = line["#EXTVLCOPT:http-user-agent=".Length..].Trim();
            }
            else if (StartsWith(line, "#EXTVLCOPT:http-referrer="))
            {
                referrer = line["#EXTVLCOPT:http-referrer=".Length..].Trim();
            }
            else if (StartsWith(line, "#EXT-X-TARGETDURATION") || StartsWith(line, "#EXT-X-STREAM-INF"))
            {
                // This file is one video stream (HLS), not a list of channels.
                return new M3uPlaylist([], null, IsSingleStream: true, 0);
            }
        }

        return new M3uPlaylist(entries, guide, IsSingleStream: false, skipped);
    }

    private sealed record ExtInf(double Duration, string Title, Dictionary<string, string> Attributes)
    {
        public string? Get(string key) => First(Attributes, key);
    }

    private static string? First(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

    private static ExtInf ParseExtInf(string text)
    {
        var i = 0;
        while (i < text.Length && (char.IsDigit(text[i]) || text[i] is '-' or '.' or '+')) i++;
        if (!double.TryParse(text.AsSpan(0, i), NumberStyles.Float, CultureInfo.InvariantCulture, out var duration))
            duration = -1;

        var attributes = ReadAttributes(text, i, out var end);
        // The title starts after the first comma that is not inside quotes.
        var comma = end < text.Length ? text.IndexOf(',', end) : -1;
        if (comma < 0) comma = text.LastIndexOf(',');
        var title = comma >= 0 ? text[(comma + 1)..].Trim() : "";
        if (title.Length == 0) title = First(attributes, "tvg-name") ?? "";
        return new ExtInf(duration, title, attributes);
    }

    /// <summary>Reads key="value" pairs and stops at the first comma outside quotes.</summary>
    private static Dictionary<string, string> ReadAttributes(string text, int start, out int end)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = start;
        while (i < text.Length && text[i] != ',')
        {
            if (char.IsWhiteSpace(text[i])) { i++; continue; }

            var keyStart = i;
            while (i < text.Length && text[i] != '=' && text[i] != ',' && !char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] != '=') continue;

            var key = text[keyStart..i++];
            string value;
            if (i < text.Length && text[i] == '"')
            {
                var close = text.IndexOf('"', i + 1);
                if (close < 0) break; // Unclosed quote: the caller falls back to the last comma.
                value = text[(i + 1)..close];
                i = close + 1;
            }
            else
            {
                var valueStart = i;
                while (i < text.Length && text[i] != ',' && !char.IsWhiteSpace(text[i])) i++;
                value = text[valueStart..i];
            }
            result[key] = value.Trim();
        }
        end = i < text.Length && text[i] == ',' ? i : text.Length;
        return result;
    }

    private static string? ResolveUrl(string line, Uri? baseUri)
    {
        if (line.Contains("://", StringComparison.Ordinal))
        {
            var scheme = line[..line.IndexOf("://", StringComparison.Ordinal)];
            return NetworkSchemes.Contains(scheme) && Uri.TryCreate(line, UriKind.Absolute, out _) ? line : null;
        }
        if (baseUri is null || !Uri.TryCreate(baseUri, line, out var resolved)) return null;
        // A playlist from the internet must not be able to open files on this computer.
        return resolved.IsFile && !baseUri.IsFile ? null
            : resolved.IsFile || NetworkSchemes.Contains(resolved.Scheme) ? resolved.AbsoluteUri : null;
    }

    private static string NameFromUrl(string url)
    {
        var name = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(new Uri(url).AbsolutePath));
        return name.Length > 0 ? name : "Untitled";
    }

    private static bool StartsWith(string line, string prefix) =>
        line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
}
