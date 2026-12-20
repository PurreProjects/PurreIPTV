using PurreIPTV.App.Controls;
using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

public enum WatchTab { Home, Films, Series, MyList }

/// <summary>How the wall of posters is ordered. Groups shows a row for each group instead.</summary>
public enum SortBy { Groups, Newest, Rating, Name, Year }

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
        this.fetch = fetch;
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
    public string People => string.Join("\n", new[]
    {
        Card.Title.Director.Length > 0 ? "Directed by " + Card.Title.Director : "",
        Card.Title.Cast.Length > 0 ? "With " + Card.Title.Cast : "",
    }.Where(x => x.Length > 0));
    public bool HasTrailer => Card.Title.Trailer.Length > 0;
    public IReadOnlyList<Version> Versions => Card.Title.Versions.Select(t => new Version(t, t.Id == Card.Title.Id)).ToList();
    public bool HasVersions => Card.Title.Versions.Count > 1;
    public string Message { get => message; private set => Set(ref message, value); }
    public bool CanPlay => !Card.Title.IsSeries || Card.Title.Episodes.Count > 0;
    public bool CanRetry { get; private set; }

    public void Retry() => Ready = LoadAsync();

    private async Task LoadAsync()
    {
        if (fetch is null || Card.Title.HasDetails) return;
        // Series from an M3U have their episodes already and only wait for extra facts.
        var isSeries = Card.Title.IsSeries && Card.Title.Episodes.Count == 0;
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
        Card.Refresh();
        Raise(nameof(Seasons), nameof(Season), nameof(Episodes), nameof(Meta), nameof(Plot), nameof(People), nameof(HasTrailer), nameof(Versions), nameof(CanPlay), nameof(CanRetry), nameof(PlayLabel));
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
    private const int MaxSearchResults = 200, MaxLookups = 18;

    private WatchTab tab;
    private string query = "";
    private IReadOnlyList<object> sections = [];
    private Detail? detail;
    private Dictionary<string, Title> byId = [];
    private Title? playing;
    private SortBy sort;
    private string only = "";
    private int columns = 6;
    private bool nextCancelled;
    private Screen cameFrom = Screen.Watch;
    private CancellationTokenSource? lookup;

    private UserState State => main.State;

    public WatchTab Tab { get => tab; set { if (Set(ref tab, value)) { Raise(nameof(IsHome), nameof(IsFilms), nameof(IsSeries), nameof(IsMyList)); query = ""; sort = SortBy.Groups; only = ""; Raise(nameof(Query)); Rebuild(); } } }
    public bool IsHome { get => Tab == WatchTab.Home; set { if (value) Tab = WatchTab.Home; } }
    public bool IsFilms { get => Tab == WatchTab.Films; set { if (value) Tab = WatchTab.Films; } }
    public bool IsSeries { get => Tab == WatchTab.Series; set { if (value) Tab = WatchTab.Series; } }
    public bool IsMyList { get => Tab == WatchTab.MyList; set { if (value) Tab = WatchTab.MyList; } }
    public string Query { get => query; set { if (Set(ref query, value)) Rebuild(); } }
    public IReadOnlyList<object> Sections { get => sections; private set => Set(ref sections, value); }
    public Detail? Detail { get => detail; private set => Set(ref detail, value); }

    public SortBy Sort { get => sort; set { if (Set(ref sort, value)) Rebuild(); } }
    /// <summary>Only this group, such as "film:Drama", or this genre, such as "genre:Crime". Empty for everything.</summary>
    public string Only { get => only; set { if (Set(ref only, value)) Rebuild(); } }
    /// <summary>How many posters fit beside each other. The view keeps this up to date.</summary>
    public int Columns { get => columns; set { if (Set(ref columns, Math.Max(1, value)) && Sections.Any(x => x is CardRow)) Rebuild(); } }

    /// <summary>What the film player shows as its title.</summary>
    public string PlayingTitle => main.Player.Current switch
    {
        Episode e => e.SeriesName,
        Recording rec => rec.Programme.Title,
        { } item => item.Name,
        null => "",
    };
    public string PlayingSubtitle => main.Player.Current switch
    {
        Episode e => $"Season {e.Season}, episode {e.Number}" + (e.ShownName.Length > 0 ? $": {e.ShownName}" : ""),
        Recording rec => $"{rec.Channel.Name}, {rec.Programme.Start.LocalDateTime:ddd d MMM HH:mm}",
        _ => "",
    };
    public bool HasNext => Following() is not null;
    /// <summary>It is a series with more than one episode.</summary>
    public bool HasSeason => playing is { Episodes.Count: > 1 } && main.Player.Current is Episode;

    // ---- the row of episodes in the player

    private bool isTrayOpen;
    private int traySeason = 1;

    public bool IsTrayOpen { get => isTrayOpen; private set => Set(ref isTrayOpen, value); }
    public IReadOnlyList<SeasonTab> TraySeasons => playing is null ? [] : playing.Episodes.Select(e => e.Season).Distinct().Select(n => new SeasonTab(n, n == traySeason)).ToList();
    public IReadOnlyList<EpisodeRow> TrayEpisodes => playing is not { } title ? [] : title.Episodes.Where(e => e.Season == traySeason)
        .Select(e => new EpisodeRow(e, State.Progress.GetValueOrDefault(e.Id)?.Fraction ?? 0, title.Poster, e.Id == main.Player.Current?.Id, State.Watched.Contains(e.Id))).ToList();
    public string TrayCount => TrayEpisodes.Count == 1 ? "1 episode" : $"{TrayEpisodes.Count} episodes";

    public void OpenTray()
    {
        if (!HasSeason || main.Player.Current is not Episode now) return;
        KeepPosition();
        IsTrayOpen = true;
        ShowSeason(now.Season);
    }

    public void CloseTray() => IsTrayOpen = false;

    public async void ShowSeason(int season)
    {
        traySeason = season;
        RaiseTray();
        if (playing is not { } title) return;
        // Pictures and descriptions may still have to be looked up. The row is there in the meantime.
        if (await main.LoadSeasonAsync(title, season) && playing == title && traySeason == season) RaiseTray();
    }

    private void RaiseTray() => Raise(nameof(TraySeasons), nameof(TrayEpisodes), nameof(TrayCount));

    // ---- skipping the intro

    private (double From, double To)? skipped;

    private IntroMark? Learned => main.Player.Current is Episode e ? State.Intros.GetValueOrDefault(UserState.SeasonKey(e)) : null;

    /// <summary>Set while the intro can be skipped from here.</summary>
    public SkipOffer? Intro
    {
        get
        {
            if (main.Player.Current is not Episode || skipped is not null) return null;
            var offer = SkipPoints.Intro(main.Player.Position, main.Player.Duration, Learned, main.Player.Chapters);
            // One intro in an episode, so there is nothing left to guess after it.
            return introDone && offer is { IsSure: false } ? null : offer;
        }
    }
    private bool introDone;

    /// <summary>After a guess: how far it jumped, so it can be corrected and remembered. Otherwise empty.</summary>
    public string SkippedText => skipped is { } s ? $"Skipped {Services.Player.Clock(s.To - s.From)}" : "";

    public void SkipIntro()
    {
        if (Intro is not { } offer) return;
        introDone = true;
        if (!offer.IsSure) skipped = (main.Player.Position, offer.Target);
        main.Player.Seek(offer.Target);
        Raise(nameof(Intro), nameof(SkippedText));
    }

    public void AdjustSkip(double seconds)
    {
        if (skipped is not { } s) return;
        skipped = (s.From, Math.Max(s.From + 1, s.To + seconds));
        main.Player.Seek(skipped.Value.To);
        Raise(nameof(SkippedText));
    }

    /// <param name="remember">From now on the button comes up by itself in this season.</param>
    public void FinishSkip(bool remember)
    {
        if (remember && skipped is { } s && main.Player.Current is Episode e)
        {
            State.Intros[UserState.SeasonKey(e)] = new IntroMark(s.From, s.To - s.From);
            main.Save();
        }
        skipped = null;
        Raise(nameof(Intro), nameof(SkippedText));
    }

    public void PlayEpisode(Episode episode, VideoHost host)
    {
        IsTrayOpen = false;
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

        lookup?.Cancel();
        if (Query.Trim() is { Length: > 0 } words)
        {
            var (foundFilms, foundSeries) = (Find(films, words), Find(series, words));
            AddWall(list, "Films", foundFilms);
            AddWall(list, "Series", foundSeries);
            if (list.Count == 0) list.Add(new Note($"Nothing in your playlist matches \"{words}\"."));
            LookUpLanguages(list.OfType<CardRow>().SelectMany(r => r.Cards));
        }
        else if (films.Count + series.Count == 0)
        {
            list.Add(new Note(main.Library.Films.Count + main.Library.Series.Count > 0
                ? "Nothing here in the languages you chose. Change them at the top right."
                : "Your playlist has no films or series. Your channels are under Live TV."));
        }
        else if (Tab == WatchTab.MyList)
        {
            AddWall(list, "", State.MyList.Select(id => byId.GetValueOrDefault(id)).OfType<Title>().ToList());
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
            AddShelf(list, "Recently added", films.Concat(series).Where(t => t.Added is not null && !t.IsCopy).OrderByDescending(t => t.Added).Take(40));
            // Film and series groups take turns, so neither ends up far down the page.
            var (filmGroups, seriesGroups) = (Groups(films, "film:"), Groups(series, "series:"));
            for (var i = 0; i < Math.Max(filmGroups.Count, seriesGroups.Count); i++)
            {
                if (i < filmGroups.Count) list.Add(filmGroups[i]);
                if (i < seriesGroups.Count) list.Add(seriesGroups[i]);
            }
        }
        else
        {
            var kind = Tab == WatchTab.Films ? "film:" : "series:";
            var all = Tab == WatchTab.Films ? films : series;
            if (all.Count == 0) list.Add(new Note(Tab == WatchTab.Films ? "There are no films in these languages." : "There are no series in these languages."));
            else
            {
                list.Add(new BrowseBar(SortLabel(Sort), Only.Length == 0 ? "All groups" : Only[(Only.IndexOf(':') + 1)..]));
                if (Sort == SortBy.Groups && Only.Length == 0) list.AddRange(Groups(all, kind));
                else AddWall(list, "", Sorted(all.Where(IsWanted)).ToList());
            }
        }
        Sections = list;
    }

    private bool IsWanted(Title title) => Only.Length == 0 ? !title.IsCopy
        : Only.StartsWith("genre:") ? !title.IsCopy && Genres(title).Contains(Only["genre:".Length..]) : title.Group == Only[(Only.IndexOf(':') + 1)..];

    private static IEnumerable<string> Genres(Title title) => title.Genre.Split([',', '/', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private IEnumerable<Title> Sorted(IEnumerable<Title> titles) => Sort switch
    {
        SortBy.Newest => titles.OrderByDescending(t => t.Added ?? DateTimeOffset.MinValue).ThenByDescending(t => t.Year),
        SortBy.Rating => titles.OrderByDescending(t => t.Rating ?? 0),
        SortBy.Name => titles.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase),
        SortBy.Year => titles.OrderByDescending(t => t.Year ?? 0),
        _ => titles,
    };

    public static string SortLabel(SortBy sort) => sort switch
    {
        SortBy.Newest => "Recently added", SortBy.Rating => "Best rated", SortBy.Name => "A to Z", SortBy.Year => "Newest year", _ => "By group",
    };

    /// <summary>What the group menu offers for the tab you are on.</summary>
    public (IReadOnlyList<string> Groups, IReadOnlyList<string> Genres) Choices()
    {
        var all = Tab == WatchTab.Films ? main.Shown.Films : main.Shown.Series;
        var kind = Tab == WatchTab.Films ? "film:" : "series:";
        return (State.Arrange(kind, all.Select(t => t.Group).Distinct()).Select(g => kind + g).ToList(),
            all.SelectMany(Genres).CountBy(g => g).Where(g => g.Value > 1).OrderBy(g => g.Key).Select(g => "genre:" + g.Key).ToList());
    }

    private List<Shelf> Groups(IReadOnlyList<Title> titles, string kind)
    {
        var groups = titles.GroupBy(t => t.Group).ToDictionary(g => g.Key);
        return State.Arrange(kind, titles.Select(t => t.Group).Distinct()).Select(g => new Shelf(g, groups[g].Select(t => new Card(t)).ToList(), Key: kind + g)).ToList();
    }

    private static void AddShelf(List<object> list, string name, IEnumerable<Title> titles)
    {
        var cards = titles.Select(t => new Card(t)).ToList();
        if (cards.Count > 0) list.Add(new Shelf(name, cards));
    }

    private void AddWall(List<object> list, string heading, IReadOnlyList<Title> titles)
    {
        if (titles.Count == 0) return;
        if (heading.Length > 0) list.Add(new Heading(heading));
        list.AddRange(titles.Select(t => new Card(t)).Chunk(Columns).Select(row => new CardRow(row)));
    }

    private static List<Title> Find(IEnumerable<Title> titles, string words) =>
        titles.Where(t => !t.IsCopy && t.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(t => t.Name.Equals(words, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(t => t.Name.StartsWith(words, StringComparison.CurrentCultureIgnoreCase)).Take(MaxSearchResults).ToList();

    /// <summary>
    /// When the playlist doesn't say which language something is in, the provider often knows the
    /// language of the sound. Only the first results are asked about, a few at a time.
    /// </summary>
    private async void LookUpLanguages(IEnumerable<Card> cards)
    {
        if (main.Library.Login is not { } login) return;
        var mine = lookup = new CancellationTokenSource();
        var unknown = cards.Where(c => c.Language.Length == 0 && c.Title is { RemoteId: not null, HasDetails: false }).Take(MaxLookups).ToList();
        try
        {
            await Task.Delay(400, mine.Token);
            await Parallel.ForEachAsync(unknown, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = mine.Token }, async (card, cancel) =>
            {
                try { await main.LoadDetailsAsync(card.Title, login, cancel); }
                catch (PlaylistException) { return; }
                _ = System.Windows.Application.Current.Dispatcher.BeginInvoke(card.Refresh);
            });
        }
        catch (OperationCanceledException) { }
    }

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
        Detail = new Detail(title, State, main.CanLoadDetails(title) ? t => main.LoadDetailsAsync(t, main.Library.Login, default) : null);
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
        nextCancelled = false;
        skipped = null;
        introDone = false;
        IsTrayOpen = false;
        cameFrom = Screen.Watch;
        Detail = null;
        main.Screen = Screen.Player;
        main.Player.Play(item, live: false, host, State.Progress.GetValueOrDefault(item.Id)?.Seconds ?? 0);
        Raise(nameof(PlayingTitle), nameof(PlayingSubtitle), nameof(HasNext), nameof(HasSeason), nameof(SkippedText));
    }

    /// <summary>Plays something from the archive of a channel.</summary>
    public void Play(Recording recording, VideoHost host)
    {
        KeepPosition();
        playing = null;
        skipped = null;
        introDone = false;
        IsTrayOpen = false;
        cameFrom = Screen.Live;
        main.Screen = Screen.Player;
        main.Player.Play(recording, live: false, host);
        Raise(nameof(PlayingTitle), nameof(PlayingSubtitle), nameof(HasNext), nameof(HasSeason), nameof(SkippedText));
    }

    /// <summary>The credits are running, so the next episode is offered.</summary>
    public bool OffersNext => !nextCancelled && main.Player.Current is Episode e && HasNext
        && SkipPoints.IsCredits(main.Player.Position, main.Player.Duration, State.Credits.GetValueOrDefault(UserState.SeasonKey(e)), main.Player.Chapters);

    /// <summary>The seconds until the next episode starts by itself. Null when it won't, or not yet.</summary>
    public int? Countdown
    {
        get
        {
            var left = main.Player.Duration - main.Player.Position;
            return OffersNext && State.PlayNextEpisode && left <= SkipPoints.Countdown(main.Player.Duration) ? Math.Max(0, (int)left) : null;
        }
    }

    /// <summary>Lets the credits run. The app goes back to the posters when they end.</summary>
    public void CancelNext() => nextCancelled = true;

    public void PlayNext(VideoHost host)
    {
        if (playing is null || Following() is not { } next || main.Player.Current is not Episode now) return;
        var (position, duration) = (main.Player.Position, main.Player.Duration);
        var left = duration - position;
        if (duration > 0 && left <= Math.Min(240, duration * 0.2))
        {
            // Moving on this late means the credits had started. Next time the button comes up from here.
            if (left > SkipPoints.Countdown(duration)) State.Credits[UserState.SeasonKey(now)] = left + 1;
            MarkWatched(now);
            isDone = true;
        }
        Play(playing, host, next);
        isDone = false;
    }
    private bool isDone;

    private Episode? Following()
    {
        if (playing is null || main.Player.Current is not Episode current) return null;
        return playing.Episodes.SkipWhile(e => e.Id != current.Id).Skip(1).FirstOrDefault();
    }

    /// <summary>Called when the film or episode has reached its end.</summary>
    public void Finished(VideoHost host)
    {
        if (main.Player.Current is { } item) MarkWatched(item);
        if (State.PlayNextEpisode && !nextCancelled && Following() is { } next && playing is not null) Play(playing, host, next);
        else Leave();
    }

    public void KeepPosition()
    {
        if (isDone || main.Player.IsLive || main.Player.Current is not { } item || item is Recording) return;
        var (position, duration) = (main.Player.Position, main.Player.Duration);
        State.SaveProgress(item, position, duration, DateTimeOffset.UtcNow);
        if (duration > 0 && !State.Progress.ContainsKey(item.Id) && position / duration >= 0.95) MarkWatched(item);
    }

    /// <summary>Forgets the position, and for a series puts the next episode in line.</summary>
    private void MarkWatched(Playable item)
    {
        State.Progress.Remove(item.Id);
        State.Watched.Add(item.Id);
        if (Following() is { } next) State.Queue(next, DateTimeOffset.UtcNow);
    }

    /// <summary>Back from the player to the posters.</summary>
    public void Leave()
    {
        KeepPosition();
        main.Player.Stop();
        main.Save();
        playing = null;
        IsTrayOpen = false;
        main.Screen = cameFrom;
        if (cameFrom == Screen.Watch) Rebuild();
    }
}
