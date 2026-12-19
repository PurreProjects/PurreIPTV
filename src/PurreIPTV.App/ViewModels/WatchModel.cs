using PurreIPTV.App.Controls;
using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

public enum WatchTab { Home, Films, Series, MyList }

/// <summary>One film or series as a card.</summary>
public sealed record Card(Title Title, double Fraction = 0, string Left = "")
{
    public string Name => Title.Name;
    public string Poster => Title.Poster;
    public string Meta => string.Join(", ", new[]
    {
        Title.IsSeries ? "Series" : "Film",
        Title.Year?.ToString(),
        !Title.IsSeries || Title.Episodes.Count == 0 ? null : Title.Episodes.Count == 1 ? "1 episode" : $"{Title.Episodes.Count} episodes",
        Title.Group,
    }.Where(x => x is not null).Distinct());
}

public sealed record Hero(Card Card, string PlayLabel);
public sealed record Shelf(string Name, IReadOnlyList<Card> Cards, bool IsWide = false);
public sealed record Note(string Text);
public sealed record EpisodeRow(Episode Episode, double Fraction)
{
    public string Label => Episode.Name.Length > 0 ? $"{Episode.Number}. {Episode.Name}" : $"Episode {Episode.Number}";
}

/// <summary>The window that opens when you click a poster.</summary>
public sealed class Detail : Observable
{
    private readonly UserState state;
    private readonly Func<Title, Task>? fetch;
    private int season;
    private string message = "";

    /// <param name="fetch">Asks the provider for more about this title. Null when there is nothing more to ask.</param>
    public Detail(Title title, UserState state, Func<Title, Task>? fetch)
    {
        this.state = state;
        this.fetch = title.HasDetails ? null : fetch;
        Card = new Card(title);
        season = WatchModel.NextEpisode(title, state)?.Season ?? 1;
        Ready = LoadAsync();
    }

    public Card Card { get; }
    /// <summary>Done when the episodes are there, or could not be fetched.</summary>
    public Task Ready { get; private set; }
    public IReadOnlyList<int> Seasons => Card.Title.Episodes.Select(e => e.Season).Distinct().ToList();
    public string Meta => Card.Meta;
    public string Plot => Card.Title.Plot;
    public string Message { get => message; private set => Set(ref message, value); }
    public bool CanPlay => !Card.Title.IsSeries || Card.Title.Episodes.Count > 0;
    public bool CanRetry { get; private set; }

    public void Retry() => Ready = LoadAsync();

    private async Task LoadAsync()
    {
        if (fetch is null || Card.Title.HasDetails) return;
        var isSeries = Card.Title.IsSeries;
        CanRetry = false;
        Message = isSeries ? "Loading episodes" : "";
        Raise(nameof(CanRetry));
        try
        {
            await fetch(Card.Title);
            Message = isSeries && Card.Title.Episodes.Count == 0 ? "Your provider lists no episodes for this series." : "";
        }
        catch (PlaylistException e)
        {
            // A film plays fine without its description.
            Message = isSeries ? "The episodes couldn't be loaded. " + e.Message : "";
            CanRetry = isSeries;
        }
        season = WatchModel.NextEpisode(Card.Title, state)?.Season ?? 1;
        Raise(nameof(Seasons), nameof(Season), nameof(Episodes), nameof(Meta), nameof(Plot), nameof(CanPlay), nameof(CanRetry), nameof(PlayLabel));
    }

    public string PlayLabel => WatchModel.PlayLabel(Card.Title, state);
    public bool IsInMyList => state.MyList.Contains(Card.Title.Id);
    public string MyListLabel => IsInMyList ? "Remove from my list" : "Add to my list";
    public int Season { get => season; set { if (Set(ref season, value)) Raise(nameof(Episodes)); } }
    public IReadOnlyList<EpisodeRow> Episodes => Card.Title.Episodes.Where(e => e.Season == season)
        .Select(e => new EpisodeRow(e, state.Progress.GetValueOrDefault(e.Id)?.Fraction ?? 0)).ToList();

    public void ToggleMyList()
    {
        if (!state.MyList.Remove(Card.Title.Id)) state.MyList.Add(Card.Title.Id);
        Raise(nameof(IsInMyList), nameof(MyListLabel));
    }
}

public sealed class WatchModel(MainModel main) : Observable
{
    private const int MaxSearchResults = 200;

    private WatchTab tab;
    private string query = "";
    private IReadOnlyList<object> sections = [];
    private Detail? detail;
    private Dictionary<string, Title> byId = [];
    private Title? playing;

    private UserState State => main.State;

    public WatchTab Tab { get => tab; set { if (Set(ref tab, value)) { Raise(nameof(IsHome), nameof(IsFilms), nameof(IsSeries), nameof(IsMyList)); query = ""; Raise(nameof(Query)); Rebuild(); } } }
    public bool IsHome { get => Tab == WatchTab.Home; set { if (value) Tab = WatchTab.Home; } }
    public bool IsFilms { get => Tab == WatchTab.Films; set { if (value) Tab = WatchTab.Films; } }
    public bool IsSeries { get => Tab == WatchTab.Series; set { if (value) Tab = WatchTab.Series; } }
    public bool IsMyList { get => Tab == WatchTab.MyList; set { if (value) Tab = WatchTab.MyList; } }
    public string Query { get => query; set { if (Set(ref query, value)) Rebuild(); } }
    public IReadOnlyList<object> Sections { get => sections; private set => Set(ref sections, value); }
    public Detail? Detail { get => detail; private set => Set(ref detail, value); }

    /// <summary>What the film player shows as its title.</summary>
    public string PlayingTitle => main.Player.Current switch
    {
        Episode e => e.SeriesName,
        { } item => item.Name,
        null => "",
    };
    public string PlayingSubtitle => main.Player.Current is Episode e
        ? $"Season {e.Season}, episode {e.Number}" + (e.Name.Length > 0 ? $": {e.Name}" : "") : "";
    public bool HasNext => Following() is not null;
    /// <summary>The episodes of the season that is playing.</summary>
    public IReadOnlyList<Episode> Season => playing is not null && main.Player.Current is Episode now
        ? playing.Episodes.Where(e => e.Season == now.Season).ToList() : [];
    public bool HasSeason => Season.Count > 1;

    public void PlayEpisode(Episode episode, VideoHost host)
    {
        if (playing is not null && episode.Id != main.Player.Current?.Id) Play(playing, host, episode);
    }

    public void Load()
    {
        byId = main.Library.Films.Concat(main.Library.Series).ToDictionary(t => t.Id);
        Detail = null;
        Rebuild();
    }

    public void Reload() => Rebuild();

    private void Rebuild()
    {
        var list = new List<object>();
        var (films, series) = (main.Shown.Films, main.Shown.Series);

        if (Query.Trim() is { Length: > 0 } words)
        {
            AddShelf(list, "Films", Find(films, words));
            AddShelf(list, "Series", Find(series, words));
            if (list.Count == 0) list.Add(new Note($"Nothing in your playlist matches \"{words}\"."));
        }
        else if (films.Count + series.Count == 0)
        {
            list.Add(new Note(main.Library.Films.Count + main.Library.Series.Count > 0
                ? "Nothing here in the languages you chose. Change them at the top right."
                : "Your playlist has no films or series. Your channels are under Live TV."));
        }
        else if (Tab == WatchTab.MyList)
        {
            AddShelf(list, "My list", State.MyList.Select(id => byId.GetValueOrDefault(id)).OfType<Title>());
            if (list.Count == 0) list.Add(new Note("Your list is empty. Open a title and choose Add to my list."));
        }
        else if (Tab == WatchTab.Home)
        {
            var going = ContinueWatching();
            var featured = going.FirstOrDefault()?.Title
                ?? films.FirstOrDefault(f => f.Poster.Length > 0) ?? films.FirstOrDefault() ?? series[0];
            list.Add(new Hero(new Card(featured), PlayLabel(featured, State)));
            if (going.Count > 0) list.Add(new Shelf("Continue watching", going, IsWide: true));
            AddShelf(list, "My list", State.MyList.Select(id => byId.GetValueOrDefault(id)).OfType<Title>());
            // Film and series groups take turns, so neither ends up far down the page.
            var filmGroups = films.GroupBy(f => f.Group).ToList();
            var seriesGroups = series.GroupBy(f => f.Group).ToList();
            for (var i = 0; i < Math.Max(filmGroups.Count, seriesGroups.Count); i++)
            {
                if (i < filmGroups.Count) AddShelf(list, filmGroups[i].Key, filmGroups[i]);
                if (i < seriesGroups.Count) AddShelf(list, seriesGroups[i].Key, seriesGroups[i]);
            }
        }
        else
        {
            foreach (var group in (Tab == WatchTab.Films ? films : series).GroupBy(t => t.Group)) AddShelf(list, group.Key, group);
            if (list.Count == 0) list.Add(new Note(Tab == WatchTab.Films ? "There are no films in these languages." : "There are no series in these languages."));
        }
        Sections = list;
    }

    private static void AddShelf(List<object> list, string name, IEnumerable<Title> titles)
    {
        var cards = titles.Select(t => new Card(t)).ToList();
        if (cards.Count > 0) list.Add(new Shelf(name, cards));
    }

    private static IEnumerable<Title> Find(IEnumerable<Title> titles, string words) =>
        titles.Where(t => t.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(t => t.Name.StartsWith(words, StringComparison.CurrentCultureIgnoreCase)).Take(MaxSearchResults);

    private List<Card> ContinueWatching()
    {
        var cards = new List<Card>();
        var seen = new HashSet<string>();
        foreach (var (id, progress) in State.Progress.OrderByDescending(p => p.Value.Updated))
        {
            if (!byId.TryGetValue(progress.SeriesId ?? id, out var title) || !seen.Add(title.Id)) continue;
            var minutes = Math.Max(1, (int)Math.Round((progress.Duration - progress.Seconds) / 60));
            cards.Add(new Card(title, progress.Fraction, progress.SeriesId is null ? $"{minutes} min left" : $"S{progress.Season} E{progress.Episode}"));
            if (cards.Count == 20) break;
        }
        return cards;
    }

    /// <summary>The episode you were last watching, otherwise the first one.</summary>
    public static Episode? NextEpisode(Title title, UserState state) =>
        title.Episodes.FirstOrDefault(e => e.Id == state.LastIn(title.Id)?.Key) ?? title.Episodes.FirstOrDefault();

    public static string PlayLabel(Title title, UserState state)
    {
        if (!title.IsSeries) return state.Progress.ContainsKey(title.Id) ? "Continue" : "Play";
        if (state.LastIn(title.Id) is { } last) return $"Continue S{last.Value.Season} E{last.Value.Episode}";
        return title.Episodes.FirstOrDefault() is { } first ? $"Play S{first.Season} E{first.Number}" : "Play";
    }

    public void Open(Title title)
    {
        var login = main.Library.Login;
        Detail = new Detail(title, State, login is null || title.RemoteId is null ? null : t => main.LoadDetailsAsync(t, login));
    }

    public void CloseDetail() => Detail = null;

    public void ToggleMyList()
    {
        Detail?.ToggleMyList();
        main.Save();
        Rebuild();
    }

    /// <param name="episode">Leave out to continue where you were.</param>
    public async void Play(Title title, VideoHost host, Episode? episode = null)
    {
        if (title.IsSeries && title.Episodes.Count == 0)
        {
            // The episodes have to be fetched first. Show that, and go on if you are still here when they arrive.
            if (Detail?.Card.Title != title) Open(title);
            var waiting = Detail!;
            await waiting.Ready;
            if (Detail != waiting || title.Episodes.Count == 0) return;
        }
        KeepPosition();
        Playable? item = title.IsSeries ? episode ?? NextEpisode(title, State) : title.Film;
        if (item is null) return;
        playing = title;
        Detail = null;
        main.Screen = Screen.Player;
        main.Player.Play(item, live: false, host, State.Progress.GetValueOrDefault(item.Id)?.Seconds ?? 0);
        Raise(nameof(PlayingTitle), nameof(PlayingSubtitle), nameof(HasNext), nameof(HasSeason));
    }

    public void PlayNext(VideoHost host)
    {
        if (playing is not null && Following() is { } next) Play(playing, host, next);
    }

    private Episode? Following()
    {
        if (playing is null || main.Player.Current is not Episode current) return null;
        return playing.Episodes.SkipWhile(e => e.Id != current.Id).Skip(1).FirstOrDefault();
    }

    /// <summary>Called when the film or episode has reached its end.</summary>
    public void Finished(VideoHost host)
    {
        if (main.Player.Current is { } item) MarkWatched(item);
        if (Following() is { } next && playing is not null) Play(playing, host, next);
        else Leave();
    }

    public void KeepPosition()
    {
        if (main.Player.IsLive || main.Player.Current is not { } item) return;
        var (position, duration) = (main.Player.Position, main.Player.Duration);
        State.SaveProgress(item, position, duration, DateTimeOffset.UtcNow);
        if (duration > 0 && !State.Progress.ContainsKey(item.Id) && position / duration >= 0.95) MarkWatched(item);
    }

    /// <summary>Forgets the position, and for a series puts the next episode in line.</summary>
    private void MarkWatched(Playable item)
    {
        State.Progress.Remove(item.Id);
        if (Following() is { } next) State.Queue(next, DateTimeOffset.UtcNow);
    }

    /// <summary>Back from the player to the posters.</summary>
    public void Leave()
    {
        KeepPosition();
        main.Player.Stop();
        main.Save();
        playing = null;
        main.Screen = Screen.Watch;
        Rebuild();
    }
}
