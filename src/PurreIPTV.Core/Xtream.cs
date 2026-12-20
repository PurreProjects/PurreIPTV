using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>
/// The login inside a link such as http://server/get.php?username=u&amp;password=p. Many providers
/// no longer hand out the M3U file itself (they answer with error 884), but give the same content
/// to players through player_api.php.
/// </summary>
public sealed record XtreamLogin(string Server, string Username, string Password, string LiveFormat)
{
    public static XtreamLogin? FromLink(string link)
    {
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var root = uri.GetLeftPart(UriPartial.Authority);

        // The newer style: http://server/playlist/user/password/m3u_plus
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && parts[0].Equals("playlist", StringComparison.OrdinalIgnoreCase))
            return new XtreamLogin(root, Uri.UnescapeDataString(parts[1]), Uri.UnescapeDataString(parts[2]), Format(parts[^1]));

        if (parts.Length == 0 || parts[^1].ToLowerInvariant() is not ("get.php" or "player_api.php")) return null;
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = pair.Split('=', 2);
            query[split[0]] = split.Length > 1 ? Uri.UnescapeDataString(split[1].Replace('+', ' ')) : "";
        }
        if (query.GetValueOrDefault("username") is not { Length: > 0 } user || query.GetValueOrDefault("password") is not { Length: > 0 } password) return null;
        var folder = string.Concat(parts[..^1].Select(p => "/" + p));
        return new XtreamLogin(root + folder, user, password, Format(query.GetValueOrDefault("output") ?? ""));
    }

    private static string Format(string output) => output.ToLowerInvariant() is "m3u8" or "hls" ? "m3u8" : "ts";

    public string Api(string action = "", string extra = "") =>
        $"{Server}/player_api.php?username={Uri.EscapeDataString(Username)}&password={Uri.EscapeDataString(Password)}"
        + (action.Length > 0 ? "&action=" + action : "") + extra;

    public string GuideLink => $"{Server}/xmltv.php?username={Uri.EscapeDataString(Username)}&password={Uri.EscapeDataString(Password)}";

    public string Stream(string kind, string middle, string id, string ending) =>
        $"{Server}/{kind}/{Uri.EscapeDataString(Username)}/{Uri.EscapeDataString(Password)}/{middle}/{Uri.EscapeDataString(id)}.{ending}";

    public string Stream(string kind, string id, string ending) =>
        $"{Server}/{kind}/{Uri.EscapeDataString(Username)}/{Uri.EscapeDataString(Password)}/{Uri.EscapeDataString(id)}.{ending}";
}

/// <summary>
/// Turns the answers of the Xtream API into a library. Servers differ a lot: numbers arrive as
/// text, lists as objects, and fields go missing. Anything unreadable is skipped.
/// </summary>
public static partial class Xtream
{
    /// <summary>The lists that make up a library, with the name used when one of them is missing.</summary>
    public static readonly (string Action, string Name)[] Lists =
    [
        ("get_live_categories", ""), ("get_live_streams", "channels"),
        ("get_vod_categories", ""), ("get_vod_streams", "films"),
        ("get_series_categories", ""), ("get_series", "series"),
    ];

    [GeneratedRegex("^[A-Za-z0-9]{1,5}$")]
    private static partial Regex Ending();

    /// <summary>Checks the answer to a login. Returns false when this isn't an Xtream server at all.</summary>
    public static bool CheckLogin(byte[] answer)
    {
        using var document = TryParse(answer);
        if (document is null || document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("user_info", out var user) || user.ValueKind != JsonValueKind.Object) return false;
        if (Text(user, "auth") is "0" or "false") throw new PlaylistException("Your provider didn't accept the username or password in the link.");
        var status = Text(user, "status");
        if (status.Equals("Expired", StringComparison.OrdinalIgnoreCase)) throw new PlaylistException("Your provider says this subscription has ended.");
        if (status.ToLowerInvariant() is "banned" or "disabled") throw new PlaylistException("Your provider has closed this account. Contact them to find out why.");
        return true;
    }

    public static bool IsList(byte[] answer)
    {
        using var document = TryParse(answer);
        return document?.RootElement.ValueKind is JsonValueKind.Array or JsonValueKind.Object;
    }

    /// <summary>Packs all answers into one file, so a library is saved and opened the same way as an M3U.</summary>
    public static byte[] Pack(XtreamLogin login, IReadOnlyDictionary<string, byte[]> answers)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WritePropertyName("xtream");
            JsonSerializer.Serialize(json, login);
            foreach (var (action, answer) in answers)
            {
                json.WritePropertyName(action);
                json.WriteRawValue(answer.AsSpan().TrimStart("\uFEFF"u8));
            }
            json.WriteEndObject();
        }
        return stream.ToArray();
    }

    public static bool IsPacked(byte[] content) => content.AsSpan().StartsWith("{\"xtream\":"u8);

    public static Library Read(byte[] content, CancellationToken cancel = default)
    {
        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        var login = root.GetProperty("xtream").Deserialize<XtreamLogin>()!;
        var seen = new HashSet<string>();

        var channels = new List<Channel>();
        foreach (var (item, group) in Grouped(root, "get_live_streams", "get_live_categories", cancel))
        {
            if (Text(item, "stream_id") is not { Length: > 0 } id || Text(item, "name") is not { Length: > 0 } name) continue;
            var url = login.Stream("live", id, login.LiveFormat);
            var key = LibraryBuilder.StableId("live", name, url);
            if (seen.Add(key)) channels.Add(new Channel(key, channels.Count + 1, name, group, url, Text(item, "stream_icon"), Text(item, "epg_channel_id"))
                {
                    Language = Languages.Of(group, name, Text(item, "epg_channel_id")), RemoteId = id,
                    ArchiveDays = Text(item, "tv_archive") == "1" ? Math.Clamp(Number(Text(item, "tv_archive_duration")) ?? 1, 1, 30) : 0,
                });
        }

        var films = new List<Title>();
        foreach (var (item, group) in Grouped(root, "get_vod_streams", "get_vod_categories", cancel))
        {
            if (Text(item, "stream_id") is not { Length: > 0 } id || Text(item, "name") is not { Length: > 0 } name) continue;
            var url = login.Stream("movie", id, EndingOf(item));
            var key = LibraryBuilder.StableId("film", name, url);
            if (!seen.Add(key)) continue;
            var parsed = TitleParser.Parse(Quality.Split(name).Name);
            var poster = Text(item, "stream_icon");
            films.Add(new Title(key, MediaKind.Film, parsed.Name, parsed.Year ?? Year(Text(item, "year")), group, poster,
                new FilmStream(key, parsed.Name, url, poster), [])
            {
                RemoteId = id, Plot = Text(item, "plot"), Language = Languages.Of(group, name), Quality = Quality.Split(name).Label,
                Rating = Rating(Text(item, "rating")), Genre = Text(item, "genre"), Added = Moment(Text(item, "added")),
            });
        }

        var series = new List<Title>();
        foreach (var (item, group) in Grouped(root, "get_series", "get_series_categories", cancel))
        {
            if (Text(item, "series_id") is not { Length: > 0 } id || Text(item, "name") is not { Length: > 0 } name) continue;
            var key = LibraryBuilder.Hash("xtream series\n" + id);
            if (!seen.Add(key)) continue;
            var parsed = TitleParser.Parse(Quality.Split(name).Name);
            var year = parsed.Year ?? Year(Text(item, "releaseDate")) ?? Year(Text(item, "release_date"));
            series.Add(new Title(key, MediaKind.Series, parsed.Name, year, group, Text(item, "cover"), null, [])
            {
                RemoteId = id, Plot = Text(item, "plot"), Language = Languages.Of(group, name), Quality = Quality.Split(name).Label,
                Rating = Rating(Text(item, "rating")), Genre = Text(item, "genre"), Cast = People(Text(item, "cast")), Director = People(Text(item, "director")),
                Trailer = YouTubeId(Text(item, "youtube_trailer")) ?? "", Added = Moment(Text(item, "last_modified")),
            });
        }

        var missing = Lists.Where(l => l.Name.Length > 0 && !root.TryGetProperty(l.Action, out _)).Select(l => l.Name).ToList();
        return Library.Sorted(channels, films, series, null) with { Login = login, Missing = missing, ServerZone = Zone(root), MaxStreams = Streams(root) };
    }

    /// <summary>Adds the description, and for a series its episodes, from the answer to a question about one title.</summary>
    public static void ReadDetails(Title title, byte[] answer, XtreamLogin login)
    {
        using var document = TryParse(answer);
        if (document is null || document.RootElement.ValueKind != JsonValueKind.Object) return;
        var root = document.RootElement;
        if (root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            var plot = Text(info, "plot") is { Length: > 0 } p ? p : Text(info, "description");
            if (plot.Length > 0) title.Plot = plot;
            if (Text(info, "genre") is { Length: > 0 } genre) title.Genre = genre;
            if (Text(info, "cast") is { Length: > 0 } cast || (cast = Text(info, "actors")).Length > 0) title.Cast = People(cast);
            if (Text(info, "director") is { Length: > 0 } director) title.Director = People(director);
            if (Rating(Text(info, "rating")) is { } rating) title.Rating = rating;
            if (Number(Text(info, "duration_secs")) is > 60 and var seconds) title.Minutes = seconds / 60;
            if (YouTubeId(Text(info, "youtube_trailer")) is { } trailer) title.Trailer = trailer;
            title.SoundLanguage = Sound(info);
        }
        if (!title.IsSeries || !root.TryGetProperty("episodes", out var seasons)) return;

        var episodes = new List<Episode>();
        var seen = new HashSet<string>();
        foreach (var (seasonName, list) in Children(seasons))
            foreach (var (_, item) in Children(list))
            {
                if (Text(item, "id") is not { Length: > 0 } id) continue;
                var season = Number(Text(item, "season")) ?? Number(seasonName) ?? 1;
                var number = Number(Text(item, "episode_num")) ?? episodes.Count(e => e.Season == season) + 1;
                var name = Text(item, "title");
                var parsed = TitleParser.Parse(name);
                if (parsed.Episode is not null) name = parsed.EpisodeName;
                else if (parsed.Name.Equals(title.Name, StringComparison.OrdinalIgnoreCase)) name = "";
                var key = LibraryBuilder.Hash("xtream episode\n" + id);
                if (title.SoundLanguage.Length == 0 && item.ValueKind == JsonValueKind.Object && item.TryGetProperty("info", out var about)) title.SoundLanguage = Sound(about);
                if (!seen.Add(key)) continue;
                var more = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("info", out var i) ? i : default;
                episodes.Add(new Episode(key, title.Id, title.Name, season, number, name, login.Stream("series", id, EndingOf(item)), title.Poster)
                {
                    Picture = Text(more, "movie_image"),
                    Plot = Text(more, "plot") is { Length: > 0 } plot ? plot : Text(more, "overview"),
                    Minutes = Number(Text(more, "duration_secs")) is > 60 and var seconds ? seconds / 60 : null,
                });
            }
        title.Episodes = episodes.OrderBy(e => e.Season).ThenBy(e => e.Number).ToList();
    }

    /// <summary>The items of a list with their group name, in the order the provider lists its groups.</summary>
    private static List<(JsonElement Item, string Group)> Grouped(JsonElement root, string list, string categories, CancellationToken cancel)
    {
        var groups = new Dictionary<string, (string Name, int Order)>();
        if (root.TryGetProperty(categories, out var names))
            foreach (var (_, c) in Children(names))
                if (Text(c, "category_id") is { Length: > 0 } id && Text(c, "category_name") is { Length: > 0 } name)
                    groups.TryAdd(id, (name, groups.Count));
        if (!root.TryGetProperty(list, out var items)) return [];

        var result = new List<(JsonElement Item, string Group, int Order)>();
        foreach (var (_, item) in Children(items))
        {
            cancel.ThrowIfCancellationRequested();
            var group = groups.GetValueOrDefault(Text(item, "category_id"), ("Other", int.MaxValue));
            result.Add((item, group.Item1, group.Item2));
        }
        return result.OrderBy(r => r.Order).Select(r => (r.Item, r.Group)).ToList();
    }

    private static IEnumerable<(string Name, JsonElement Value)> Children(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray().Select(e => ("", e)),
        JsonValueKind.Object => element.EnumerateObject().Select(p => (p.Name, p.Value)),
        _ => [],
    };

    private static string Text(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => "",
        };
    }

    /// <summary>The answer about one channel. Titles arrive in base64.</summary>
    public static IReadOnlyList<Programme> ReadProgrammes(byte[] answer)
    {
        using var document = TryParse(answer);
        if (document is null || document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("epg_listings", out var list)) return [];
        var result = new List<Programme>();
        foreach (var (_, item) in Children(list))
            if (Moment(Text(item, "start_timestamp")) is { } start && Moment(Text(item, "stop_timestamp")) is { } stop && Decode(Text(item, "title")) is { Length: > 0 } title)
                result.Add(new Programme(start, stop, title, Decode(Text(item, "description"))));
        return result;
    }

    private static string Decode(string text)
    {
        var bytes = new byte[text.Length];
        return Convert.TryFromBase64String(text, bytes, out var n) ? Encoding.UTF8.GetString(bytes, 0, n).Trim() : text;
    }

    private static string Sound(JsonElement info) =>
        info.ValueKind == JsonValueKind.Object && info.TryGetProperty("audio", out var audio) && audio.ValueKind == JsonValueKind.Object
        && audio.TryGetProperty("tags", out var tags) ? Languages.OfSound(Text(tags, "language")) : "";

    private static TimeZoneInfo Zone(JsonElement root)
    {
        if (root.TryGetProperty("account", out var account) && account.ValueKind == JsonValueKind.Object && account.TryGetProperty("server_info", out var server)
            && TimeZoneInfo.TryFindSystemTimeZoneById(Text(server, "timezone"), out var zone)) return zone;
        return TimeZoneInfo.Utc;
    }

    private static int Streams(JsonElement root) =>
        root.TryGetProperty("account", out var account) && account.ValueKind == JsonValueKind.Object && account.TryGetProperty("user_info", out var user)
            ? Math.Max(0, Number(Text(user, "max_connections")) ?? 0) : 0;

    private static double? Rating(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 10 ? n : null;

    private static DateTimeOffset? Moment(string text) =>
        long.TryParse(text, out var n) && n is > 0 and < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(n) : null;

    private static string People(string text) => string.Join(", ", text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(5));

    [GeneratedRegex(@"^(?:https?://(?:www\.)?(?:youtube\.com/watch\?v=|youtu\.be/))?([A-Za-z0-9_-]{11})$")]
    private static partial Regex YouTube();

    internal static string? YouTubeId(string text) => YouTube().Match(text) is { Success: true } m ? m.Groups[1].Value : null;

    private static string EndingOf(JsonElement item) => Text(item, "container_extension") is var e && Ending().IsMatch(e) ? e : "mp4";

    private static int? Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static int? Year(string text) => text.Length >= 4 && Number(text[..4]) is >= 1900 and <= 2100 and var y ? y : null;

    private static JsonDocument? TryParse(byte[] answer)
    {
        try { return JsonDocument.Parse(answer.AsMemory(answer.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0)); }
        catch (JsonException) { return null; }
    }
}
