using System.Text.Json;

namespace PurreIPTV.Core;

/// <param name="SeriesId">For an episode, the series it belongs to, since episodes may not be loaded yet.</param>
public sealed record Progress(double Seconds, double Duration, DateTimeOffset Updated, string? SeriesId = null, int Season = 0, int Episode = 0)
{
    public double Fraction => Duration > 0 ? Math.Clamp(Seconds / Duration, 0, 1) : 0;
}

/// <summary>What is remembered between runs. Links are encrypted before they get here.</summary>
public sealed class UserState
{
    public string? ProtectedSource { get; set; }
    public string? LastChannelId { get; set; }
    public int Volume { get; set; } = 80;
    /// <summary>The languages shown in the lists. Empty means all of them.</summary>
    public HashSet<string> Languages { get; set; } = [Core.Languages.Swedish, Core.Languages.English, Core.Languages.Unmarked];
    public HashSet<string> Favourites { get; set; } = [];
    /// <summary>Groups you have hidden, and the order you want. Names start with "live:", "film:" or "series:".</summary>
    public HashSet<string> HiddenGroups { get; set; } = [];
    public List<string> GroupOrder { get; set; } = [];
    /// <summary>The quality picked for a channel, by the id of the channel.</summary>
    public Dictionary<string, string> Variants { get; set; } = [];
    /// <summary>Empty lets the film decide.</summary>
    public string SubtitleLanguage { get; set; } = "";
    public string SoundLanguage { get; set; } = "";
    public bool PlayNextEpisode { get; set; } = true;
    public string? ProtectedFilmKey { get; set; }
    public string? ProtectedGuideLink { get; set; }
    public DateTimeOffset LastUpdateCheck { get; set; }
    public HashSet<string> MyList { get; set; } = [];
    public Dictionary<string, Progress> Progress { get; set; } = [];

    /// <summary>Episodes seen to the end.</summary>
    public HashSet<string> Watched { get; set; } = [];
    /// <summary>How many seconds before the end the credits of a season start.</summary>
    public Dictionary<string, double> Credits { get; set; } = [];

    /// <summary>A copy with the settings only, for a new profile.</summary>
    public UserState SettingsOnly() => new()
    {
        Volume = Volume,
        Languages = [.. Languages],
        SubtitleLanguage = SubtitleLanguage,
        SoundLanguage = SoundLanguage,
        PlayNextEpisode = PlayNextEpisode,
        ProtectedFilmKey = ProtectedFilmKey,
    };

    public static string SeasonKey(Episode episode) => $"{episode.SeriesId}|{episode.Season}";

    /// <summary>Remembers a position. Nearly finished counts as watched and is dropped.</summary>
    public void SaveProgress(Playable item, double seconds, double duration, DateTimeOffset now)
    {
        if (duration <= 0 || seconds < 10) return;
        if (seconds / duration >= 0.95) Progress.Remove(item.Id);
        else Progress[item.Id] = At(item, seconds, duration, now);
    }

    /// <summary>Your own order first, then the provider's, without the hidden ones.</summary>
    public IEnumerable<string> Arrange(string kind, IEnumerable<string> groups)
    {
        var places = GroupOrder.Index().ToDictionary(x => x.Item, x => x.Index);
        return groups.Where(g => !HiddenGroups.Contains(kind + g)).OrderBy(g => places.GetValueOrDefault(kind + g, int.MaxValue));
    }

    /// <summary>Puts an episode in line as the next one to watch.</summary>
    public void Queue(Episode episode, DateTimeOffset now) => Progress.TryAdd(episode.Id, At(episode, 0, 0, now));

    private static Progress At(Playable item, double seconds, double duration, DateTimeOffset now) => item is Episode e
        ? new Progress(seconds, duration, now, e.SeriesId, e.Season, e.Number) : new Progress(seconds, duration, now);

    /// <summary>Where you are in a series: the episode watched last.</summary>
    public KeyValuePair<string, Progress>? LastIn(string seriesId) =>
        Progress.Where(p => p.Value.SeriesId == seriesId).OrderByDescending(p => p.Value.Updated)
            .Select(p => (KeyValuePair<string, Progress>?)p).FirstOrDefault();
}

public sealed class UserStateStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public UserState Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<UserState>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (JsonException)
        {
            // Keep the damaged file so nothing is lost for good, and start fresh.
            File.Move(path, path + ".damaged", overwrite: true);
            return new();
        }
    }

    public void Save(UserState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write beside the real file first, so a crash cannot leave it half written.
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
        File.Move(temp, path, overwrite: true);
    }
}
