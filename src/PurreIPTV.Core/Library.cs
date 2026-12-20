using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

public enum MediaKind { Live, Film, Series }

/// <summary>Something that can be sent to the player.</summary>
public abstract record Playable(string Id, string Name, string Url, string Logo, string? UserAgent, string? Referrer);

public sealed record Channel(string Id, int Number, string Name, string Group, string Url, string Logo, string TvgId,
    string? UserAgent = null, string? Referrer = null) : Playable(Id, Name, Url, Logo, UserAgent, Referrer)
{
    public string Language { get; init; } = Languages.Unmarked;
    /// <summary>The provider's own number for this channel.</summary>
    public string? RemoteId { get; init; }
    /// <summary>How many days back the provider keeps recordings. 0 means none.</summary>
    public int ArchiveDays { get; init; }
    public string CatchupType { get; init; } = "";
    public string CatchupSource { get; init; } = "";
    /// <summary>Such as "FHD". Empty when the name doesn't say.</summary>
    public string Quality { get; init; } = "";
    /// <summary>The same channel in other qualities, this one included. Empty when there is only one.</summary>
    public IReadOnlyList<Channel> Variants { get; init; } = [];
    public bool Includes(string? id) => Id == id || Variants.Any(v => v.Id == id);
}

public sealed record Episode(string Id, string SeriesId, string SeriesName, int Season, int Number, string Name, string Url, string Logo,
    string? UserAgent = null, string? Referrer = null) : Playable(Id, Name, Url, Logo, UserAgent, Referrer)
{
    /// <summary>A picture from the episode. Empty when nobody has one.</summary>
    public string Picture { get; set; } = "";
    public string Plot { get; set; } = "";
    public int? Minutes { get; set; }
    /// <summary>The name from the film database, for playlists that only give numbers.</summary>
    public string FoundName { get; set; } = "";
    public string ShownName => Name.Length > 0 ? Name : FoundName;
}

public sealed record FilmStream(string Id, string Name, string Url, string Logo,
    string? UserAgent = null, string? Referrer = null) : Playable(Id, Name, Url, Logo, UserAgent, Referrer);

/// <summary>A film or series, shown as one poster.</summary>
public sealed record Title(string Id, MediaKind Kind, string Name, int? Year, string Group, string Poster,
    FilmStream? Film, IReadOnlyList<Episode> Episodes)
{
    public IReadOnlyList<Episode> Episodes { get; set; } = Episodes;
    public string Plot { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Cast { get; set; } = "";
    public string Director { get; set; } = "";
    /// <summary>Out of 10.</summary>
    public double? Rating { get; set; }
    public int? Minutes { get; set; }
    /// <summary>The YouTube id of the trailer.</summary>
    public string Trailer { get; set; } = "";
    public DateTimeOffset? Added { get; init; }
    public string Quality { get; init; } = "";
    /// <summary>The language of the sound, once the provider has been asked about this title.</summary>
    public string SoundLanguage { get; set; } = "";
    /// <summary>The same film or series from other groups or in other languages, this one included.</summary>
    public IReadOnlyList<Title> Versions { get; set; } = [];
    /// <summary>True for a further copy in the same language. Searches show only the first.</summary>
    public bool IsCopy { get; set; }
    public string Language { get; init; } = Languages.Unmarked;
    /// <summary>The provider's own number, when it can tell more about this title on request.</summary>
    public string? RemoteId { get; init; }
    public bool HasDetails { get; set; }
    /// <summary>The number in the film database, once it has been found.</summary>
    public string? DatabaseId { get; set; }
    public bool IsSeries => Kind == MediaKind.Series;
}

public sealed record Library(IReadOnlyList<Channel> Channels, IReadOnlyList<Title> Films, IReadOnlyList<Title> Series, string? GuideUrl)
{
    /// <summary>Puts Swedish and English first, and numbers the channels in that order.</summary>
    public static Library Sorted(IEnumerable<Channel> channels, IEnumerable<Title> films, IEnumerable<Title> series, string? guideUrl) => new(
        Copies.Join(channels).OrderBy(c => Languages.Rank(c.Language)).Select((c, i) => c with { Number = i + 1 }).ToList(),
        Copies.Link(films.OrderBy(t => Languages.Rank(t.Language)).ToList()), Copies.Link(series.OrderBy(t => Languages.Rank(t.Language)).ToList()), guideUrl);

    public static Library Empty { get; } = new([], [], [], null);
    /// <summary>Set when the library came through the provider's player interface.</summary>
    public XtreamLogin? Login { get; init; }
    /// <summary>The parts the provider failed to send, such as "films".</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
    /// <summary>The time zone the provider's server runs in, needed for recordings.</summary>
    public TimeZoneInfo ServerZone { get; init; } = TimeZoneInfo.Utc;
    /// <summary>How many streams the subscription allows at once. 0 when the provider doesn't say.</summary>
    public int MaxStreams { get; init; }
    public bool IsEmpty => Channels.Count + Films.Count + Series.Count == 0;
}

public static partial class LibraryBuilder
{
    private static readonly HashSet<string> VideoFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".m4v", ".webm", ".flv", ".mpg", ".mpeg", ".divx", ".ogv",
    };

    [GeneratedRegex(@"\bVOD\b", RegexOptions.IgnoreCase)]
    private static partial Regex VodGroup();

    /// <summary>
    /// The link decides first, because providers are consistent there. The title and the group
    /// name only count when the link says nothing. A group called "Movies" is not enough, since
    /// live film channels use that name too.
    /// </summary>
    public static MediaKind Classify(M3uEntry entry)
    {
        var path = Uri.TryCreate(entry.Url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : entry.Url;
        if (path.Contains("/series/", StringComparison.OrdinalIgnoreCase)) return MediaKind.Series;
        if (path.Contains("/movie/", StringComparison.OrdinalIgnoreCase)) return MediaKind.Film;
        if (path.Contains("/live/", StringComparison.OrdinalIgnoreCase)) return MediaKind.Live;

        var extension = Path.GetExtension(path);
        if (extension.Equals(".ts", StringComparison.OrdinalIgnoreCase)) return MediaKind.Live;

        var onDemand = VideoFiles.Contains(extension) || entry.DurationSeconds > 0 || VodGroup().IsMatch(entry.Group);
        if (!onDemand) return MediaKind.Live;
        return TitleParser.Parse(entry.Title).Episode is null ? MediaKind.Film : MediaKind.Series;
    }

    public static Library Build(M3uPlaylist playlist, CancellationToken cancel = default)
    {
        var channels = new List<Channel>();
        var films = new List<Title>();
        var seen = new HashSet<string>();
        var series = new Dictionary<string, SeriesDraft>();

        foreach (var entry in playlist.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            var group = entry.Group.Length > 0 ? entry.Group : "Other";
            switch (Classify(entry))
            {
                case MediaKind.Live:
                    var channelId = StableId("live", entry.Title, entry.Url);
                    if (!seen.Add(channelId)) break;
                    channels.Add(new Channel(channelId, channels.Count + 1, entry.Title, group, entry.Url, entry.Logo,
                        entry.TvgId, entry.UserAgent, entry.Referrer) 
                    {
                        Language = Languages.Of(group, entry.Title, entry.TvgId),
                        CatchupType = entry.CatchupType, CatchupSource = entry.CatchupSource, ArchiveDays = entry.CatchupDays,
                    });
                    break;

                case MediaKind.Film:
                    var filmId = StableId("film", entry.Title, entry.Url);
                    if (!seen.Add(filmId)) break;
                    var film = TitleParser.Parse(entry.Title);
                    var filmName = Quality.Split(film.Name).Name;
                    films.Add(new Title(filmId, MediaKind.Film, filmName, film.Year, group, entry.Logo,
                        new FilmStream(filmId, filmName, entry.Url, entry.Logo, entry.UserAgent, entry.Referrer), []) { Language = Languages.Of(group, entry.Title), Quality = Quality.Split(entry.Title).Label });
                    break;

                case MediaKind.Series:
                    var episodeId = StableId("episode", entry.Title, entry.Url);
                    if (!seen.Add(episodeId)) break;
                    var parsed = TitleParser.Parse(entry.Title);
                    var key = $"{group}\n{parsed.Name}".ToUpperInvariant();
                    if (!series.TryGetValue(key, out var draft))
                        series[key] = draft = new SeriesDraft(Hash("series\n" + key), parsed.Name, parsed.Year, group, entry.Logo, Languages.Of(group, entry.Title));
                    var season = parsed.Season ?? 1;
                    var number = parsed.Episode ?? draft.Episodes.Count + 1;
                    draft.Episodes.Add(new Episode(episodeId, draft.Id, draft.Name, season, number, parsed.EpisodeName,
                        entry.Url, entry.Logo, entry.UserAgent, entry.Referrer));
                    break;
            }
        }

        var shows = series.Values.Select(d => new Title(d.Id, MediaKind.Series, d.Name, d.Year, d.Group, d.Poster, null,
            d.Episodes.OrderBy(e => e.Season).ThenBy(e => e.Number).ToList()) { Language = d.Language }).ToList();
        return Library.Sorted(channels, films, shows, playlist.GuideUrl);
    }

    private sealed record SeriesDraft(string Id, string Name, int? Year, string Group, string Poster, string Language)
    {
        public List<Episode> Episodes { get; } = [];
    }

    /// <summary>
    /// Favourites and progress are saved under this id. It leaves out the server and the login,
    /// so they survive a changed password and no secret ends up in the saved file.
    /// </summary>
    internal static string StableId(string kind, string title, string url)
    {
        var file = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Segments[^1] : "";
        return Hash($"{kind}\n{title}\n{file}");
    }

    internal static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 10);
}
