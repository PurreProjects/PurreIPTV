using System.IO;
using System.Net;
using System.Net.Http;
using PurreIPTV.App.Services;
using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

public enum Screen { Setup, Opening, Watch, Live, Player }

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
    private CancellationTokenSource? loading;

    public MainModel(string folder)
    {
        this.folder = folder;
        http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PurreIPTV/0.2");
        loader = new PlaylistLoader(http);
        store = new UserStateStore(Path.Combine(folder, "state.json"));
        State = store.Load();

        RemoteImage.Http = http;
        RemoteImage.Folder = Path.Combine(folder, "images");
        _ = Task.Run(RemoteImage.TrimDisk);

        Player = new Player { Volume = State.Volume };
        Watch = new WatchModel(this);
        Live = new LiveModel(this);
    }

    public UserState State { get; }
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
            if (value == Screen.Player) Player.IsMuted = filmMuted;
            Raise(nameof(IsSetup), nameof(IsOpening), nameof(IsWatch), nameof(IsLive), nameof(IsPlayer), nameof(ShowHeader));
        }
    }

    public bool IsSetup => Screen == Screen.Setup;
    /// <summary>The saved playlist is being opened at the start.</summary>
    public bool IsOpening => Screen == Screen.Opening;
    public bool IsWatch => Screen == Screen.Watch;
    public bool IsLive => Screen == Screen.Live;
    public bool IsPlayer => Screen == Screen.Player;
    public bool ShowHeader => IsWatch || IsLive;
    public bool HasLibrary => !Library.IsEmpty;

    /// <summary>The link or file in the text box of the setup screen.</summary>
    public string Source { get => source; set => Set(ref source, value); }
    public string SetupError { get => setupError; private set => Set(ref setupError, value); }
    public bool IsBusy { get => busy; private set => Set(ref busy, value); }
    /// <summary>A short message above the library, for example when an update failed.</summary>
    public string Notice { get => notice; set => Set(ref notice, value); }

    private string CacheFile => Path.Combine(folder, "playlist.bin");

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

    public Task LoadDetailsAsync(Title title, XtreamLogin login) => loader.LoadDetailsAsync(title, login);

    private async Task<Library> LoadAsync(string from)
    {
        loading?.Cancel();
        var mine = loading = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            var content = await loader.FetchAsync(from, mine.Token);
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
