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
    public Library Library { get; private set; } = Library.Empty;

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
        Watch.Load();
        Live.Load();
        if (Screen is Screen.Setup or Screen.Opening) Screen = library.Films.Count + library.Series.Count > 0 ? Screen.Watch : Screen.Live;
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
