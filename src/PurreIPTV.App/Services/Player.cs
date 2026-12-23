using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using PurreIPTV.App.Controls;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Services;

public enum PlayState { Idle, Loading, Playing, Paused, Failed }

public enum PictureSize { Fit, Fill, Wide, Classic }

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
    private double speed = 1, subtitleDelay, audioDelay;
    private PictureSize picture;
    private (DateTime At, double Position) measured;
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
    /// <summary>The named parts of the file, when it has any.</summary>
    public IReadOnlyList<Chapter> Chapters { get; private set; } = [];
    private bool askedChapters;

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

    /// <summary>1 is normal speed.</summary>
    public double Speed
    {
        get => speed;
        set
        {
            if (!Set(ref speed, Math.Clamp(Math.Round(value * 4) / 4, 0.5, 2))) return;
            Raise(nameof(SpeedText));
            measured = default;
            ApplyPicture();
        }
    }
    public string SpeedText => FormattableString.Invariant($"{Speed:0.##}x");

    /// <summary>How fast the picture really moves, measured against the clock. 0 when not known yet.</summary>
    public double RealSpeed { get; private set; }

    public PictureSize Picture { get => picture; set { if (Set(ref picture, value)) ApplyPicture(); } }
    /// <summary>In seconds. Above zero shows subtitles later.</summary>
    public double SubtitleDelay { get => subtitleDelay; set { if (Set(ref subtitleDelay, Math.Round(value, 2))) ApplyPicture(); } }
    /// <summary>In seconds. Above zero plays the sound later.</summary>
    public double AudioDelay { get => audioDelay; set { if (Set(ref audioDelay, Math.Round(value, 2))) ApplyPicture(); } }

    /// <summary>The languages to choose by itself, such as "Swedish". Empty lets the film decide.</summary>
    public string SubtitleLanguage { get; set; } = "";
    public string SoundLanguage { get; set; } = "";

    /// <summary>
    /// Plays the picture only. Used when several channels are on at once: Windows has one volume
    /// for the whole app, so muting one of them would silence all.
    /// </summary>
    public bool PictureOnly
    {
        get => pictureOnly;
        set { if (Set(ref pictureOnly, value) && Current is not null) Open("Opening"); }
    }
    private bool pictureOnly;

    public bool IsMuted { get => muted; set { if (Set(ref muted, value)) ApplyVolume(); } }

    public void Play(Playable item, bool live, VideoHost host, double fromSeconds = 0)
    {
        // Speed and timing belong to what you are watching, so only the next episode keeps them.
        if (live || Current is not Episode old || item is not Episode next || old.SeriesId != next.SeriesId)
        {
            Speed = 1;
            SubtitleDelay = AudioDelay = 0;
            Picture = PictureSize.Fit;
        }
        if (Host != host)
        {
            if (Host is not null) Host.SizeChanged -= OnResized;
            host.SizeChanged += OnResized;
        }
        Current = item;
        IsLive = live;
        Host = host;
        retries = 0;
        Chapters = [];
        askedChapters = false;
        startAt = fromSeconds;
        Position = fromSeconds;
        Duration = 0;
        Raise(nameof(Current), nameof(IsLive));
        Open("Opening");
    }

    private void OnResized(object sender, System.Windows.SizeChangedEventArgs e) { if (Picture == PictureSize.Fill) ApplyPicture(); }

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
        measured = default;
        commands.Add(() => { if (mp is not null) mp.Time = (long)(seconds * 1000); });
    }
    private DateTime seekedAt;

    public IReadOnlyList<MediaTrack> AudioTracks() => !ShowPicture || mp is null ? []
        : mp.AudioTrackDescription.Where(t => t.Id >= 0).Select(t => new MediaTrack(t.Id, t.Name, t.Id == mp.AudioTrack)).ToList();

    public IReadOnlyList<MediaTrack> Subtitles() => !ShowPicture || mp is null ? []
        : mp.SpuDescription.Select(t => new MediaTrack(t.Id, t.Id < 0 ? "Off" : t.Name, t.Id == mp.Spu)).ToList();

    public void SetAudioTrack(int id) => commands.Add(() => mp?.SetAudioTrack(id));
    public void SetSubtitle(int id) => commands.Add(() => mp?.SetSpu(id));

    public void AddSubtitleFile(string path) =>
        commands.Add(() => mp?.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true));

    /// <summary>Facts about the stream, to find out why something plays badly.</summary>
    public string Describe()
    {
        if (mp is null || !ShowPicture) return "Nothing is playing.";
        var lines = new List<string>();
        uint width = 0, height = 0;
        if (mp.Size(0, ref width, ref height)) lines.Add($"Picture: {width} x {height}" + (mp.Fps > 0 ? $", {mp.Fps:0.##} frames a second" : ""));
        using var media = mp.Media;
        if (media is not null)
        {
            foreach (var track in media.Tracks.Where(t => t.TrackType is TrackType.Video or TrackType.Audio).DistinctBy(t => t.TrackType))
                lines.Add($"{(track.TrackType == TrackType.Video ? "Video" : "Sound")} format: {Code(track.Codec)}");
            var stats = media.Statistics;
            lines.Add($"Frames shown: {stats.DisplayedPictures:N0}, dropped: {stats.LostPictures:N0}");
            lines.Add($"Arriving at: {stats.InputBitrate * 8:0.0} Mbit/s");
        }
        lines.Add(FormattableString.Invariant($"Speed: set to {Speed:0.##}x, really {(RealSpeed > 0 ? RealSpeed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "x" : "measuring")}"));
        return string.Join("\n", lines);

        static string Code(uint codec) => new string([.. BitConverter.GetBytes(codec).Select(b => b is >= 32 and < 127 ? (char)b : ' ')]).Trim();
    }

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
        var (live, silent, subtitles, sound) = (IsLive, PictureOnly, SubtitleLanguage, SoundLanguage);
        measured = default;
        RealSpeed = 0;
        commands.Add(() =>
        {
            if (id != Volatile.Read(ref request) || mp is null || vlc is null) return;
            mp.Stop();
            mp.Hwnd = window;
            // Set before the sound starts as well, so a muted channel doesn't blurt out first.
            if (!silent) mp.Volume = Level;
            using var media = new Media(vlc, item.Url, FromType.FromLocation);
            // Films may wait a little longer at the start, so a slow server doesn't make them stutter.
            media.AddOption(live ? ":network-caching=1500" : ":network-caching=4000");
            if (silent) media.AddOption(":no-audio");
            if (subtitles.Length > 0 && !live) media.AddOption(":sub-language=" + Languages.TrackCodes(subtitles));
            if (sound.Length > 0) media.AddOption(":audio-language=" + Languages.TrackCodes(sound));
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
            vlc.SetUserAgent("PurreIPTV", "PurreIPTV/0.8");
            mp = new MediaPlayer(vlc) { EnableMouseInput = false, EnableKeyInput = false, EnableHardwareDecoding = true };
            mp.Playing += (_, _) => OnUi(() =>
            {
                playingSince = DateTime.UtcNow;
                State = PlayState.Playing;
                ApplyVolume();
                ApplyPicture();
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
        if (!askedChapters && ShowPicture && DateTime.UtcNow - playingSince > TimeSpan.FromSeconds(1)) AskChapters();
        if (mp.Length > 0) Duration = mp.Length / 1000.0;
        var before = Position;
        if (mp.Time > 0) Position = mp.Time / 1000.0;
        // VLC reports the position in steps, so this measures from the start of one step to the start of another.
        // VLC needs a moment to settle after a start, a jump or a new speed, so that part isn't counted.
        if (State != PlayState.Playing) measured = default;
        else if (measured.At == default) { measured = (DateTime.UtcNow.AddSeconds(4), -1); RealSpeed = 0; }
        else if (measured.Position < 0) { if (DateTime.UtcNow >= measured.At && Position != before) measured = (DateTime.UtcNow, Position); }
        else if ((DateTime.UtcNow - measured.At).TotalSeconds is >= 6 and var passed && (Position != before || passed > 10))
        {
            RealSpeed = (Position - measured.Position) / passed;
            measured = (DateTime.UtcNow, Position);
        }
    }

    private void ApplyPicture()
    {
        if (commands.IsAddingCompleted) return;
        var (rate, size, text, sound) = (IsLive ? 1 : Speed, Picture, SubtitleDelay, AudioDelay);
        var shape = Host is { ActualWidth: > 0, ActualHeight: > 0 } h ? $"{(int)h.ActualWidth}:{(int)h.ActualHeight}" : null;
        commands.Add(() =>
        {
            if (mp is null) return;
            mp.SetRate((float)rate);
            mp.AspectRatio = size switch { PictureSize.Wide => "16:9", PictureSize.Classic => "4:3", _ => null };
            mp.CropGeometry = size == PictureSize.Fill ? shape : null;
            mp.SetSpuDelay((long)(text * 1_000_000));
            mp.SetAudioDelay((long)(sound * 1_000_000));
        });
    }

    private void AskChapters()
    {
        askedChapters = true;
        var id = request;
        commands.Add(() =>
        {
            var found = mp?.FullChapterDescriptions(-1).Select(c => new Chapter(c.Name ?? "", c.TimeOffset / 1000.0, c.Duration / 1000.0)).ToList() ?? [];
            ui.BeginInvoke(() => { if (id == request) Chapters = found; });
        });
    }

    private void ApplyVolume()
    {
        if (!commands.IsAddingCompleted && !PictureOnly) commands.Add(() => { if (mp is not null) mp.Volume = Level; });
    }

    private int Level => muted ? 0 : volume;

    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:m\\:ss}";
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
