using System.IO;
using System.Net;
using System.Net.Http;
using PurreIPTV.App.Services;
using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

public enum Screen { Setup, Opening, Watch, Live, Player, Several }

public sealed class MainModel : Observable
{
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(12);

    private readonly string folder;
    private readonly HttpClient http;
    private readonly PlaylistLoader loader;
    private readonly UserStateStore store;
    private Screen screen = Screen.Setup;
    private string source = "", setupError = "", notice = "";
    private bool busy, filmMuted;
    private CancellationTokenSource? loading, guideLoading;
    private FilmDatabase? database;
    private bool isGuideLoading;
    private Update? update;

    /// <param name="folder">The profile's own folder.</param>
    /// <param name="shared">Where the pictures and updates go, for every profile.</param>
    public MainModel(string folder, string shared, Profiles profiles, Profile profile)
    {
        this.folder = folder;
        Profiles = profiles;
        Profile = profile;
        http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PurreIPTV/0.8");
        loader = new PlaylistLoader(http);
        store = new UserStateStore(Path.Combine(folder, "state.json"));
        State = store.Load();

        RemoteImage.Http = http;
        RemoteImage.Folder = Path.Combine(shared, "images");
        _ = Task.Run(RemoteImage.TrimDisk);

        Player = new Player { Volume = State.Volume };
        Watch = new WatchModel(this);
        Live = new LiveModel(this);
        Updater = new Updater(http, shared);
        ApplySettings();
    }

    public UserState State { get; }
    public Profiles Profiles { get; }
    public Profile Profile { get; private set; }
    public bool HasProfiles => Profiles.All.Count > 1;

    /// <summary>After profiles were added, renamed or deleted.</summary>
    public void ProfilesChanged()
    {
        Profile = Profiles.Find(Profile.Id) ?? Profile;
        Raise(nameof(Profile), nameof(HasProfiles));
    }
    public Updater Updater { get; }
    public Guide Guide { get; private set; } = Guide.Empty;
    public Player Player { get; }
    public WatchModel Watch { get; }
    public LiveModel Live { get; }
    /// <summary>Everything in the playlist.</summary>
    public Library Library { get; private set; } = Library.Empty;
    /// <summary>The part in the languages you chose. The lists and searches use this.</summary>
    public Library Shown { get; private set; } = Library.Empty;
    public string LanguageLabel { get; private set; } = "";

    public Screen Screen
    {
        get => screen;
        set
        {
            var before = screen;
            if (!Set(ref screen, value)) return;
            // The live picture beside the channel list starts silent. Films keep their own setting.
            if (before == Screen.Player) filmMuted = Player.IsMuted;
            if (value == Screen.Live) Player.IsMuted = true;
            if (value == Screen.Several) Player.Stop();
            if (value == Screen.Player) Player.IsMuted = filmMuted;
            Raise(nameof(IsSetup), nameof(IsOpening), nameof(IsWatch), nameof(IsLive), nameof(IsPlayer), nameof(IsSeveral), nameof(ShowHeader), nameof(ShowLoading));
        }
    }

    public bool IsSetup => Screen == Screen.Setup;
    /// <summary>The saved playlist is being opened at the start.</summary>
    public bool IsOpening => Screen == Screen.Opening;
    public bool IsWatch => Screen == Screen.Watch;
    public bool IsLive => Screen == Screen.Live;
    public bool IsPlayer => Screen == Screen.Player;
    /// <summary>Several channels at once.</summary>
    public bool IsSeveral => Screen == Screen.Several;
    public bool ShowHeader => IsWatch || IsLive;
    public bool HasLibrary => !Library.IsEmpty;

    /// <summary>The link or file in the text box of the setup screen.</summary>
    public string Source { get => source; set => Set(ref source, value); }
    public string SetupError { get => setupError; private set => Set(ref setupError, value); }
    public bool IsBusy { get => busy; private set { Set(ref busy, value); Raise(nameof(ShowLoading)); } }

    /// <summary>The loading screen, while there is nothing else to show.</summary>
    public bool ShowLoading => IsOpening || IsSetup && IsBusy;

    private string loadingStep = "Opening your playlist";
    public string LoadingStep { get => loadingStep; private set => Set(ref loadingStep, value); }

    public void CancelLoading()
    {
        loading?.Cancel();
        if (Screen == Screen.Opening) Screen = Screen.Setup;
    }
    /// <summary>A short message above the library, for example when an update failed.</summary>
    public string Notice { get => notice; set => Set(ref notice, value); }

    private string CacheFile => Path.Combine(folder, "playlist2.bin");

    public async Task StartAsync(string? open)
    {
        if (open is not null)
        {
            Source = open;
            await AddAsync();
            return;
        }
        if (State.ProtectedSource is null || Secret.Unprotect(State.ProtectedSource) is not { } saved) return;
        Source = saved;
        Screen = Screen.Opening;

        // Show the saved copy at once and fetch a newer one only when it is old.
        var cached = await ReadCacheAsync(saved);
        if (cached is not null) Show(cached);
        if (cached is null || DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile) > RefreshAfter) await RefreshAsync();
    }

    /// <summary>Loads what is in the text box and makes it the playlist in use.</summary>
    public async Task AddAsync()
    {
        var wanted = Source.Trim().Trim('"');
        if (wanted.Length == 0) { SetupError = "Paste a link or choose a file first."; return; }
        SetupError = "";
        try
        {
            var library = await LoadAsync(wanted);
            // A guide from another provider would put the wrong programmes on these channels.
            if (Secret.Unprotect(State.ProtectedSource ?? "") != wanted) { File.Delete(GuideFile); Guide = Guide.Empty; }
            State.ProtectedSource = Secret.Protect(wanted);
            Save();
            Player.Stop();
            Show(library);
            Screen = library.Films.Count + library.Series.Count > 0 ? Screen.Watch : Screen.Live;
        }
        catch (PlaylistException e) { SetupError = e.Message; }
        catch (OperationCanceledException) { }
    }

    public async Task RefreshAsync()
    {
        if (State.ProtectedSource is null || Secret.Unprotect(State.ProtectedSource) is not { } saved) return;
        Notice = "Updating your playlist";
        try
        {
            Show(await LoadAsync(saved));
        }
        catch (PlaylistException e)
        {
            Notice = HasLibrary ? "Your playlist wasn't updated. " + e.Message : "";
            SetupError = HasLibrary ? "" : e.Message;
            if (Screen == Screen.Opening) Screen = Screen.Setup;
        }
        catch (OperationCanceledException) { Notice = ""; }
    }

    public bool CanLoadDetails(Title title) => !title.HasDetails && (database is not null || Library.Login is not null && title.RemoteId is not null);

    /// <summary>Asks the provider first, then fills the gaps from the film database.</summary>
    public async Task LoadDetailsAsync(Title title, XtreamLogin? login, CancellationToken cancel)
    {
        if (login is not null && title.RemoteId is not null) await loader.LoadDetailsAsync(title, login, cancel);
        if (database is not null) await database.FillAsync(title, cancel);
        title.HasDetails = true;
    }

    /// <summary>Adds pictures and descriptions to a season. Returns false when there is nowhere to ask.</summary>
    public async Task<bool> LoadSeasonAsync(Title title, int season)
    {
        if (database is null) return false;
        await database.FillSeasonAsync(title, season);
        return true;
    }

    // ---- TV guide

    public bool IsGuideLoading { get => isGuideLoading; private set => Set(ref isGuideLoading, value); }
    private string GuideFile => Path.Combine(folder, "guide.bin");

    /// <summary>Shows the saved guide at once, and fetches a new one when it is old or not for this playlist.</summary>
    public async Task LoadGuideAsync(bool fresh)
    {
        guideLoading?.Cancel();
        var mine = guideLoading = new CancellationTokenSource();
        var link = GuideLink.Length > 0 ? GuideLink : Library.Login?.GuideLink ?? Library.GuideUrl;
        if (link is null || Library.Channels.Count == 0) { IsGuideLoading = false; Live.Refresh(); return; }
        IsGuideLoading = true;
        try
        {
            if (!fresh && File.Exists(GuideFile) && await Task.Run(() => { using var file = File.OpenRead(GuideFile); return Guide.Load(file); }, mine.Token) is { IsEmpty: false } saved)
            {
                Guide = saved;
                Live.Refresh();
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(GuideFile) < RefreshAfter) return;
            }
            var guide = await loader.LoadGuideAsync(link, Library.Channels, mine.Token);
            if (guide.IsEmpty) return;
            Guide = guide;
            await Task.Run(() =>
            {
                using (var file = File.Create(GuideFile + ".tmp")) guide.Save(file);
                File.Move(GuideFile + ".tmp", GuideFile, overwrite: true);
            }, mine.Token);
        }
        // Television works without a guide, so a failure only means an emptier screen.
        catch (Exception e) when (e is PlaylistException or IOException or UnauthorizedAccessException or OperationCanceledException) { }
        finally
        {
            if (guideLoading == mine) { IsGuideLoading = false; Live.Refresh(); }
        }
    }

    public async Task<bool> LoadProgrammesAsync(Channel channel)
    {
        if (Library.Login is not { } login || channel.RemoteId is null) return false;
        var programmes = await loader.LoadProgrammesAsync(channel, login);
        if (programmes.Count == 0) return false;
        Guide = Guide.With(channel, programmes);
        return true;
    }

    // ---- groups

    public void HideGroup(string key)
    {
        State.HiddenGroups.Add(key);
        GroupsChanged();
    }

    public void MoveGroupFirst(string key)
    {
        State.GroupOrder.Remove(key);
        State.GroupOrder.Insert(0, key);
        GroupsChanged();
    }

    /// <summary>All groups of one kind in your order, hidden ones too.</summary>
    public IReadOnlyList<(string Name, bool IsShown)> GroupsOf(string kind)
    {
        var names = (kind == "live:" ? Shown.Channels.Select(c => c.Group) : (kind == "film:" ? Shown.Films : Shown.Series).Select(t => t.Group)).Distinct().ToList();
        var places = State.GroupOrder.Index().ToDictionary(x => x.Item, x => x.Index);
        return names.OrderBy(n => places.GetValueOrDefault(kind + n, int.MaxValue)).Select(n => (n, !State.HiddenGroups.Contains(kind + n))).ToList();
    }

    public void SetGroups(string kind, IReadOnlyList<(string Name, bool IsShown)> groups)
    {
        foreach (var (name, shown) in groups)
            if (shown) State.HiddenGroups.Remove(kind + name); else State.HiddenGroups.Add(kind + name);
        State.GroupOrder.RemoveAll(k => k.StartsWith(kind));
        // Only remember an order when it differs from the provider's.
        var given = (kind == "live:" ? Shown.Channels.Select(c => c.Group) : (kind == "film:" ? Shown.Films : Shown.Series).Select(t => t.Group)).Distinct();
        if (!given.SequenceEqual(groups.Select(g => g.Name))) State.GroupOrder.AddRange(groups.Select(g => kind + g.Name));
        GroupsChanged();
    }

    private void GroupsChanged()
    {
        Save();
        Watch.Reload();
        Live.Rearrange();
    }

    // ---- settings

    public string FilmKey
    {
        get => State.ProtectedFilmKey is { } p ? Secret.Unprotect(p) ?? "" : "";
        set { State.ProtectedFilmKey = value.Trim().Length > 0 ? Secret.Protect(value.Trim()) : null; ApplySettings(); Save(); Watch.Reload(); }
    }

    /// <summary>A guide of your own, used in place of the provider's.</summary>
    public string GuideLink
    {
        get => State.ProtectedGuideLink is { } p ? Secret.Unprotect(p) ?? "" : "";
        set { State.ProtectedGuideLink = value.Trim().Length > 0 ? Secret.Protect(value.Trim()) : null; Save(); _ = LoadGuideAsync(fresh: true); }
    }

    public void ApplySettings()
    {
        Player.SubtitleLanguage = State.SubtitleLanguage;
        Player.SoundLanguage = State.SoundLanguage;
        database = FilmKey.Length > 0 ? new FilmDatabase(http, FilmKey) : null;
        Card.CanFindPosters = database is not null;
        RemoteImage.Find = database is not { } db ? null : async link =>
        {
            var parts = link["tmdb:".Length..].Split('|', 3);
            return await db.PosterAsync(parts[0] == "tv", parts[2], int.TryParse(parts[1], out var year) ? year : null);
        };
    }

    // ---- updates

    /// <summary>A newer version that can be installed now.</summary>
    public Update? Update { get => update; private set { if (Set(ref update, value)) Raise(nameof(UpdateLabel)); } }
    public void DismissUpdate() => Update = null;
    public string UpdateLabel => Update is null ? "" : $"PurreIPTV {Update.Version} is ready";

    /// <summary>Looks once a day by itself. Returns what to say when you asked for it.</summary>
    public async Task<string> CheckForUpdateAsync(bool asked)
    {
        if (!asked && DateTimeOffset.Now - State.LastUpdateCheck < TimeSpan.FromHours(20)) return "";
        try
        {
            Update = await Updater.CheckAsync();
            State.LastUpdateCheck = DateTimeOffset.Now;
            Save();
            return Update is null ? $"You have the newest version, {Updater.Current}." : "";
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return "No releases can be seen from here. The GitHub project has to be public for updates to work.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            return "Couldn't look for updates. Check your internet connection.";
        }
    }

    private async Task<Library> LoadAsync(string from)
    {
        loading?.Cancel();
        var mine = loading = new CancellationTokenSource();
        LoadingStep = "Opening your playlist";
        IsBusy = true;
        try
        {
            var content = await loader.FetchAsync(from, mine.Token);
            LoadingStep = "Reading films, series and channels";
            var library = await Task.Run(() => PlaylistLoader.Read(content, from, mine.Token), mine.Token);
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                Secret.WriteFile(CacheFile, content);
            });
            return library;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PlaylistException("The playlist couldn't be saved on this computer. Check that the disk isn't full.", e);
        }
        finally
        {
            if (loading == mine) IsBusy = false;
        }
    }

    private async Task<Library?> ReadCacheAsync(string from)
    {
        try
        {
            return File.Exists(CacheFile)
                ? await Task.Run(() => Secret.ReadFile(CacheFile) is { } data ? PlaylistLoader.Read(data, from) : null)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlaylistException or System.Text.Json.JsonException) { return null; }
    }

    private void Show(Library library)
    {
        Library = library;
        Notice = library.Missing.Count == 0 ? ""
            : $"Your provider didn't send its {string.Join(" or ", library.Missing)}. Open the menu and choose Update playlist now to try again.";
        Raise(nameof(HasLibrary));
        Filter();
        Watch.Load();
        Live.Load();
        _ = LoadGuideAsync(fresh: false);
        if (Screen is Screen.Setup or Screen.Opening) Screen = library.Films.Count + library.Series.Count > 0 ? Screen.Watch : Screen.Live;
    }

    private void Filter()
    {
        bool Has(Library l) => l.Channels.Any(c => c.Language.Length > 0) || l.Films.Concat(l.Series).Any(t => t.Language.Length > 0);
        var wanted = State.Languages;
        var part = wanted.Count == 0 ? Library : Library with
        {
            Channels = Library.Channels.Where(c => wanted.Contains(c.Language)).ToList(),
            Films = Library.Films.Where(t => wanted.Contains(t.Language)).ToList(),
            Series = Library.Series.Where(t => wanted.Contains(t.Language)).ToList(),
        };
        // A playlist without anything in your languages should not look empty.
        Shown = part.IsEmpty ? Library : part;
        var names = wanted.Where(l => l.Length > 0).OrderBy(Languages.Rank).ThenBy(l => l).ToList();
        LanguageLabel = !Has(Library) ? "" : Shown == Library && wanted.Count == 0 || part.IsEmpty ? "All languages"
            : names.Count is 1 or 2 ? string.Join(", ", names) : names.Count == 0 ? "Not marked" : $"{names.Count} languages";
        Raise(nameof(LanguageLabel));
    }

    /// <summary>The languages in the playlist and how much there is in each, your own first.</summary>
    public IReadOnlyList<(string Language, int Count)> LanguageCounts() =>
        Library.Channels.Select(c => c.Language).Concat(Library.Films.Concat(Library.Series).Select(t => t.Language))
            .CountBy(l => l).OrderBy(x => x.Key.Length == 0).ThenBy(x => Languages.Rank(x.Key)).ThenByDescending(x => x.Value)
            .Select(x => (x.Key, x.Value)).ToList();

    /// <summary>Turns one language on or off. Null shows everything.</summary>
    public void ToggleLanguage(string? language)
    {
        if (language is null) State.Languages.Clear();
        else if (!State.Languages.Remove(language)) State.Languages.Add(language);
        Save();
        Filter();
        Watch.Reload();
        Live.Load();
    }

    public void Save()
    {
        State.Volume = Player.Volume;
        try { store.Save(State); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice = "Your changes couldn't be saved. Check that the disk isn't full.";
        }
    }

    public async Task CloseAsync()
    {
        Watch.KeepPosition();
        Save();
        await Player.CloseAsync();
    }
}
