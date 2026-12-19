using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using PurreIPTV.App.Controls;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Services;

public enum PlayState { Idle, Loading, Playing, Paused, Failed }

public sealed record MediaTrack(int Id, string Name, bool IsActive);

/// <summary>
/// Wraps VLC. Stopping a stream can block for seconds, so every command runs on one background
/// thread, in order. When you flick through channels, only the last one is opened.
/// </summary>
public sealed class Player : Observable
{
    private const int MaxRetries = 4;

    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly BlockingCollection<Action> commands = [];
    private readonly Thread worker;
    private readonly DispatcherTimer clock;
    private LibVLC? vlc;
    private MediaPlayer? mp;
    private int request, retries, volume = 80;
    private double startAt, position, duration;
    private bool muted;
    private DateTime playingSince;
    private PlayState state;
    private string message = "";

    public Player()
    {
        worker = new Thread(Work) { IsBackground = true, Name = "Player" };
        worker.Start();
        clock = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => Tick(), ui);
        clock.Stop();
    }

    /// <summary>Raised when a film or episode has played to its end.</summary>
    public event Action? Finished;

    public Playable? Current { get; private set; }
    public VideoHost? Host { get; private set; }
    public bool IsLive { get; private set; }

    public PlayState State
    {
        get => state;
        private set
        {
            if (!Set(ref state, value)) return;
            Raise(nameof(IsPlaying), nameof(ShowPicture), nameof(HasFailed), nameof(IsLoading));
            // Keep the screen on while something is playing.
            SetThreadExecutionState(value == PlayState.Playing ? 0x80000003u : 0x80000000u);
            if (value is PlayState.Playing or PlayState.Paused) clock.Start(); else clock.Stop();
        }
    }

    public bool IsPlaying => State == PlayState.Playing;
    public bool IsLoading => State == PlayState.Loading;
    public bool HasFailed => State == PlayState.Failed;
    public bool ShowPicture => State is PlayState.Playing or PlayState.Paused;
    public string Message { get => message; private set => Set(ref message, value); }
    public double Position { get => position; private set { if (Set(ref position, value)) Raise(nameof(PositionText)); } }
    public double Duration { get => duration; private set { if (Set(ref duration, value)) Raise(nameof(DurationText)); } }
    public string PositionText => Clock(Position);
    public string DurationText => Clock(Duration);

    public int Volume
    {
        get => volume;
        set
        {
            if (!Set(ref volume, Math.Clamp(value, 0, 100))) return;
            if (value > 0) IsMuted = false;
            ApplyVolume();
        }
    }

    public bool IsMuted { get => muted; set { if (Set(ref muted, value)) ApplyVolume(); } }

    public void Play(Playable item, bool live, VideoHost host, double fromSeconds = 0)
    {
        Current = item;
        IsLive = live;
        Host = host;
        retries = 0;
        startAt = fromSeconds;
        Position = fromSeconds;
        Duration = 0;
        Raise(nameof(Current), nameof(IsLive));
        Open("Opening");
    }

    public void Retry()
    {
        if (Current is null) return;
        retries = 0;
        startAt = IsLive ? 0 : Position;
        Open("Opening");
    }

    public void Stop()
    {
        Interlocked.Increment(ref request);
        Current = null;
        Raise(nameof(Current));
        State = PlayState.Idle;
        commands.Add(() => mp?.Stop());
    }

    public void TogglePause()
    {
        if (State == PlayState.Playing) { State = PlayState.Paused; commands.Add(() => mp?.SetPause(true)); }
        else if (State == PlayState.Paused) { State = PlayState.Playing; commands.Add(() => mp?.SetPause(false)); }
    }

    public void Seek(double seconds)
    {
        if (IsLive || Duration <= 0 || !ShowPicture) return;
        seconds = Math.Clamp(seconds, 0, Math.Max(0, Duration - 1));
        Position = seconds;
        seekedAt = DateTime.UtcNow;
        commands.Add(() => { if (mp is not null) mp.Time = (long)(seconds * 1000); });
    }
    private DateTime seekedAt;

    public IReadOnlyList<MediaTrack> AudioTracks() => !ShowPicture || mp is null ? []
        : mp.AudioTrackDescription.Where(t => t.Id >= 0).Select(t => new MediaTrack(t.Id, t.Name, t.Id == mp.AudioTrack)).ToList();

    public IReadOnlyList<MediaTrack> Subtitles() => !ShowPicture || mp is null ? []
        : mp.SpuDescription.Select(t => new MediaTrack(t.Id, t.Id < 0 ? "Off" : t.Name, t.Id == mp.Spu)).ToList();

    public void SetAudioTrack(int id) => commands.Add(() => mp?.SetAudioTrack(id));
    public void SetSubtitle(int id) => commands.Add(() => mp?.SetSpu(id));

    /// <summary>Stops playback before the window goes away. VLC may hang on a dead stream, so this gives up after a while.</summary>
    public async Task CloseAsync()
    {
        Stop();
        commands.Add(() => { mp?.Dispose(); vlc?.Dispose(); });
        commands.CompleteAdding();
        await Task.Run(() => worker.Join(TimeSpan.FromSeconds(3)));
    }

    private void Open(string text)
    {
        var id = Interlocked.Increment(ref request);
        var (item, host, start) = (Current!, Host!, startAt);
        Message = text;
        State = PlayState.Loading;
        if (host.Handle == IntPtr.Zero)
        {
            // The view has only just been shown and its window does not exist yet.
            void WhenReady() { host.Ready -= WhenReady; if (id == request) Open(text); }
            host.Ready += WhenReady;
            return;
        }
        var window = host.Handle;
        commands.Add(() =>
        {
            if (id != Volatile.Read(ref request) || mp is null || vlc is null) return;
            mp.Stop();
            mp.Hwnd = window;
            // Set before the sound starts as well, so a muted channel doesn't blurt out first.
            mp.Volume = Level;
            using var media = new Media(vlc, item.Url, FromType.FromLocation);
            media.AddOption(":network-caching=1500");
            if (start > 0) media.AddOption(FormattableString.Invariant($":start-time={start:0.0}"));
            if (item.UserAgent is { } agent) media.AddOption(":http-user-agent=" + agent);
            if (item.Referrer is { } referrer) media.AddOption(":http-referrer=" + referrer);
            mp.Play(media);
        });
    }

    private void Work()
    {
        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            vlc = new LibVLC("--no-video-title-show", "--quiet");
            vlc.SetUserAgent("PurreIPTV", "PurreIPTV/0.2");
            mp = new MediaPlayer(vlc) { EnableMouseInput = false, EnableKeyInput = false };
            mp.Playing += (_, _) => OnUi(() =>
            {
                playingSince = DateTime.UtcNow;
                State = PlayState.Playing;
                ApplyVolume();
            });
            mp.EncounteredError += (_, _) => OnUi(Broken);
            mp.EndReached += (_, _) => OnUi(() =>
            {
                if (IsLive) Broken();
                else if (State == PlayState.Loading) Fail();
                else { State = PlayState.Idle; Finished?.Invoke(); }
            });
        }
        catch (Exception e) when (e is VLCException or DllNotFoundException)
        {
            ui.BeginInvoke(() => { Message = "The video player could not start. Try installing PurreIPTV again."; State = PlayState.Failed; });
        }
        foreach (var command in commands.GetConsumingEnumerable()) command();
    }

    /// <summary>VLC reports from its own threads. Reports about a stream we have already left are ignored.</summary>
    private void OnUi(Action action)
    {
        var id = Volatile.Read(ref request);
        ui.BeginInvoke(() => { if (id == request && Current is not null) action(); });
    }

    private async void Broken()
    {
        if (!IsLive) { Fail(); return; }
        // Live streams drop now and then. Try again a few times, waiting a little longer each time.
        if (State == PlayState.Playing && DateTime.UtcNow - playingSince > TimeSpan.FromSeconds(20)) retries = 0;
        if (retries >= MaxRetries) { Fail(); return; }
        var id = request;
        retries++;
        Message = "Reconnecting";
        State = PlayState.Loading;
        await Task.Delay(TimeSpan.FromSeconds(retries));
        if (id == request && Current is not null) Open("Reconnecting");
    }

    private void Fail()
    {
        Message = IsLive ? "This channel isn't responding. It may be off air." : "This video couldn't be played.";
        State = PlayState.Failed;
    }

    private void Tick()
    {
        if (mp is null || IsLive) return;
        // Right after a jump VLC still reports the old position for a moment.
        if (DateTime.UtcNow - seekedAt < TimeSpan.FromMilliseconds(700)) return;
        if (mp.Length > 0) Duration = mp.Length / 1000.0;
        if (mp.Time > 0) Position = mp.Time / 1000.0;
    }

    private void ApplyVolume()
    {
        if (!commands.IsAddingCompleted) commands.Add(() => { if (mp is not null) mp.Volume = Level; });
    }

    private int Level => muted ? 0 : volume;

    private static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:m\\:ss}";
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
