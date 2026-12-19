using PurreIPTV.App.Controls;
using PurreIPTV.App.Services;
using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

public sealed record ChannelGroup(string Name, int Count, bool IsAll = false, bool IsFavourites = false);

/// <summary>A channel in the list, with what is on now.</summary>
public sealed class ChannelRow(Channel channel, MainModel main) : Observable
{
    public Channel Channel { get; } = channel;
    public string Name => Channel.Name;
    public string Logo => Channel.Logo;
    public int Number => Channel.Number;
    public string Language => Channel.Language;
    private Programme? Now => main.Guide.Now(Channel, DateTimeOffset.Now);
    /// <summary>The programme, or the group when there is no guide for this channel.</summary>
    public string Line => Now?.Title ?? Channel.Group;
    public string Until => Now is { } p ? $"until {p.Stop.LocalDateTime:HH:mm}" : "";
    public double Fraction => Now?.Fraction(DateTimeOffset.Now) ?? 0;
    public bool HasNow => Now is not null;

    public IReadOnlyList<GuideBlock> Blocks
    {
        get
        {
            var (start, end, now) = (main.Live.GuideStart, main.Live.GuideStart + LiveModel.GuideLength, DateTimeOffset.Now);
            double Place(DateTimeOffset t) => Math.Clamp((t - start) / LiveModel.GuideLength, 0, 1);
            return main.Guide.For(Channel).Where(p => p.Stop > start && p.Start < end)
                .Select(p => new GuideBlock(this, p, Place(p.Start), Place(p.Stop), p.IsOn(now), p.Stop <= now && Catchup.IsAvailable(Channel, p, now))).ToList();
        }
    }

    public void Refresh() => Raise(nameof(Line), nameof(Until), nameof(Fraction), nameof(HasNow), nameof(Blocks));
}

/// <summary>One programme in the guide. From and To are places on the line, from 0 to 1.</summary>
public sealed record GuideBlock(ChannelRow Row, Programme Programme, double From, double To, bool IsOn, bool CanReplay)
{
    public string Title => Programme.Title;
    public string Time => $"{Programme.Start.LocalDateTime:HH:mm}" + (CanReplay ? ", watch again" : "");
    public string Spoken => $"{Programme.Title}, {Programme.Start.LocalDateTime:HH:mm} to {Programme.Stop.LocalDateTime:HH:mm}, {Row.Name}";
}

public sealed record Later(string Time, string Title);

public sealed class LiveModel(MainModel main) : Observable
{
    public static readonly TimeSpan GuideLength = TimeSpan.FromHours(3);

    private IReadOnlyList<ChannelGroup> groups = [];
    private IReadOnlyList<ChannelRow> channels = [];
    private readonly Dictionary<string, ChannelRow> rows = [];
    private readonly HashSet<string> asked = [];
    private ChannelGroup? group;
    private string query = "";
    private Channel? current;
    private bool isGuide;
    private DateTimeOffset guideStart = HalfHour(DateTimeOffset.Now);
    private GuideBlock? picked;

    private UserState State => main.State;

    public IReadOnlyList<ChannelGroup> Groups { get => groups; private set => Set(ref groups, value); }
    public IReadOnlyList<ChannelRow> Channels { get => channels; private set { if (Set(ref channels, value)) Raise(nameof(EmptyText)); } }
    public ChannelGroup? Group
    {
        get => group;
        set
        {
            if (value is null || !Set(ref group, value)) return;
            // A search covers every group, so a leftover search would make the chosen group look empty.
            Set(ref query, "", nameof(Query));
            Filter();
        }
    }
    public string Query { get => query; set { if (Set(ref query, value)) Filter(); } }
    public Channel? Current
    {
        get => current;
        private set
        {
            if (!Set(ref current, value)) return;
            picked = null;
            Raise(nameof(HasCurrent), nameof(IsFavourite), nameof(FavouriteLabel), nameof(QualityLabel), nameof(Picked));
            RefreshInfo();
        }
    }
    public bool HasCurrent => Current is not null;
    public bool IsFavourite => Current is not null && IsFavoured(Current);
    public string FavouriteLabel => IsFavourite ? "Remove favourite" : "Add favourite";
    public string EmptyText => Channels.Count > 0 ? "" : main.Library.Channels.Count == 0 ? "Your playlist has no live channels."
        : main.Shown.Channels.Count == 0 ? "No channels in the languages you chose. Change them at the top right."
        : Query.Length > 0 ? "No channels match that search." : "Nothing here yet. Open a channel and choose Add favourite.";

    // ---- what is on

    private Programme? Shown => Picked?.Programme ?? (Current is null ? null : main.Guide.Now(Current, DateTimeOffset.Now));
    private Channel? ShownChannel => Picked?.Row.Channel ?? Current;
    public string InfoTop => ShownChannel is not { } c ? "" : string.Join(", ", new[]
    {
        Shown is null ? c.Group : c.Name,
        Shown is { } p ? $"{p.Start.LocalDateTime:HH:mm} to {p.Stop.LocalDateTime:HH:mm}" : "",
        c.Language,
    }.Where(x => x.Length > 0));
    public string InfoTitle => Shown?.Title ?? ShownChannel?.Name ?? "";
    public string InfoText => Shown?.Description ?? "";
    public IReadOnlyList<Later> Next => Current is null ? [] : main.Guide.After(Current, DateTimeOffset.Now).Take(4).Select(p => new Later($"{p.Start.LocalDateTime:HH:mm}", p.Title)).ToList();
    public string NextHeading => Next.Count > 0 ? $"Later on {Current!.Name}" : "";
    /// <summary>The programme shown can be played from its beginning.</summary>
    public bool CanStartOver => ShownChannel is { } c && Shown is { } p && Catchup.IsAvailable(c, p, DateTimeOffset.Now);
    public string StartOverLabel => Shown?.IsOn(DateTimeOffset.Now) == false ? "Watch again" : "Start over";
    /// <summary>A programme was chosen on another channel than the one that is playing.</summary>
    public bool CanSwitch => Picked is { } b && b.IsOn && b.Row.Channel.Id != Current?.Id;
    public bool HasArchive => Earlier().Count > 0;

    public Recording? StartOver() => ShownChannel is { } c && Shown is { } p ? Catchup.Find(c, p, DateTimeOffset.Now, main.Library) : null;

    /// <summary>The latest programmes on this channel that the provider has kept.</summary>
    public IReadOnlyList<Programme> Earlier() => Current is null ? []
        : main.Guide.For(Current).Where(p => p.Stop <= DateTimeOffset.Now && Catchup.IsAvailable(Current, p, DateTimeOffset.Now)).Reverse().Take(30).ToList();

    public Recording? Find(Programme programme) => Current is null ? null : Catchup.Find(Current, programme, DateTimeOffset.Now, main.Library);

    // ---- the guide

    public bool IsGuide { get => isGuide; set { if (Set(ref isGuide, value)) { Picked = null; if (value) GoToNow(); } } }
    public DateTimeOffset GuideStart { get => guideStart; private set { if (Set(ref guideStart, value)) { Raise(nameof(GuideDay), nameof(GuideTimes)); foreach (var row in Channels) row.Refresh(); } } }
    public string GuideDay => $"{GuideStart.LocalDateTime:ddd d MMM}";
    public IReadOnlyList<string> GuideTimes => Enumerable.Range(0, 6).Select(i => $"{GuideStart.AddMinutes(30 * i).LocalDateTime:HH:mm}").ToList();
    public GuideBlock? Picked { get => picked; set { if (Set(ref picked, value)) RefreshInfo(); } }
    public string GuideNotice => !main.Guide.IsEmpty ? "" : main.IsGuideLoading ? "Loading the TV guide" : "Your provider didn't send a TV guide. You can add a guide link of your own in Settings.";

    public void MoveGuide(double hours) => GuideStart = GuideStart.AddHours(hours);
    public void GoToNow() => GuideStart = HalfHour(DateTimeOffset.Now.AddMinutes(-30));

    private static DateTimeOffset HalfHour(DateTimeOffset t) => new(t.Ticks - t.Ticks % TimeSpan.FromMinutes(30).Ticks, t.Offset);

    /// <summary>Called every half minute and when a new guide has arrived.</summary>
    public void Refresh()
    {
        foreach (var row in Channels) row.Refresh();
        RefreshInfo();
        Raise(nameof(GuideNotice));
    }

    private void RefreshInfo() => Raise(nameof(InfoTop), nameof(InfoTitle), nameof(InfoText), nameof(Next), nameof(NextHeading), nameof(CanStartOver), nameof(StartOverLabel), nameof(CanSwitch), nameof(HasArchive));

    // ---- channels

    public void Load()
    {
        rows.Clear();
        asked.Clear();
        var wantedId = Current?.Id ?? State.LastChannelId;
        Current = main.Library.Channels.FirstOrDefault(c => c.Includes(wantedId)) ?? main.Shown.Channels.FirstOrDefault();
        var wanted = Group;
        BuildGroups();
        group = Groups.FirstOrDefault(g => wanted is not null && g.Name == wanted.Name) ?? Groups[0];
        Raise(nameof(Group));
        Filter();
    }

    private bool IsFavoured(Channel channel) => State.Favourites.Contains(channel.Id) || channel.Variants.Any(v => State.Favourites.Contains(v.Id));

    private void BuildGroups()
    {
        var counts = main.Shown.Channels.CountBy(c => c.Group).ToDictionary();
        var visible = State.Arrange("live:", counts.Keys).ToList();
        Groups =
        [
            new ChannelGroup("All channels", visible.Sum(g => counts[g]), IsAll: true),
            new ChannelGroup("Favourites", main.Library.Channels.Count(IsFavoured), IsFavourites: true),
            .. visible.Select(g => new ChannelGroup(g, counts[g])),
        ];
    }

    private void Filter()
    {
        var words = Query.Trim();
        IEnumerable<Channel> result = main.Shown.Channels;
        // A search looks through every group, and at what is on now.
        if (words.Length > 0)
            result = result.Where(c => c.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase) || c.Number.ToString() == words
                || main.Guide.Now(c, DateTimeOffset.Now)?.Title.Contains(words, StringComparison.CurrentCultureIgnoreCase) == true);
        else if (Group is { IsFavourites: true }) result = main.Library.Channels.Where(IsFavoured);
        else if (Group is { IsAll: false } g) result = result.Where(c => c.Group == g.Name);
        else
        {
            var places = State.Arrange("live:", result.Select(c => c.Group).Distinct()).Index().ToDictionary(x => x.Item, x => x.Index);
            result = result.Where(c => places.ContainsKey(c.Group));
            if (State.GroupOrder.Any(o => o.StartsWith("live:"))) result = result.OrderBy(c => places[c.Group]);
        }
        Channels = result.Select(Row).ToList();
    }

    private ChannelRow Row(Channel channel)
    {
        if (!rows.TryGetValue(channel.Id, out var row)) rows[channel.Id] = row = new ChannelRow(channel, main);
        return row;
    }

    /// <summary>The stream to use: the quality you picked, otherwise the best all-round one.</summary>
    private Channel Stream(Channel channel) =>
        State.Variants.TryGetValue(channel.Id, out var id) && channel.Variants.FirstOrDefault(v => v.Id == id) is { } variant ? variant : channel;

    public string QualityLabel => Current is { Variants.Count: > 1 } c ? Label(Stream(c)) : "";
    public static string Label(Channel variant) => variant.Quality.Length > 0 ? variant.Quality : "Standard";

    public void PickQuality(Channel variant, VideoHost host)
    {
        if (Current is null) return;
        State.Variants[Current.Id] = variant.Id;
        main.Save();
        Raise(nameof(QualityLabel));
        main.Player.Play(variant, live: true, host);
    }

    public void Play(Channel channel, VideoHost host)
    {
        if (main.Player.IsLive && main.Player.Current is Channel now && channel.Includes(now.Id) && !main.Player.HasFailed) return;
        Current = channel;
        State.LastChannelId = channel.Id;
        main.Player.Play(Stream(channel), live: true, host);
        AskAbout(channel);
    }

    /// <summary>Makes this the channel that starts when Live TV opens.</summary>
    public void Choose(Channel channel)
    {
        Current = channel;
        State.LastChannelId = channel.Id;
    }

    /// <summary>Without a full guide, the provider can usually still tell about one channel.</summary>
    private async void AskAbout(Channel channel)
    {
        if (main.IsGuideLoading || main.Guide.For(channel).Count > 0 || !asked.Add(channel.Id)) return;
        if (await main.LoadProgrammesAsync(channel)) Refresh();
    }

    /// <summary>Moves up or down in the list as it is shown now.</summary>
    public Channel? Neighbour(int step)
    {
        if (Channels.Count == 0) return null;
        var index = Channels.ToList().FindIndex(c => c.Channel.Id == Current?.Id);
        return index < 0 ? Channels[0].Channel : Channels[(index + step + Channels.Count) % Channels.Count].Channel;
    }

    public void ToggleFavourite()
    {
        if (Current is not { } channel) return;
        if (IsFavoured(channel))
        {
            State.Favourites.Remove(channel.Id);
            State.Favourites.ExceptWith(channel.Variants.Select(v => v.Id));
        }
        else State.Favourites.Add(channel.Id);
        Raise(nameof(IsFavourite), nameof(FavouriteLabel));
        Rearrange();
        main.Save();
    }

    /// <summary>Builds the groups and the list again, and stays in the same group.</summary>
    public void Rearrange()
    {
        var wanted = Group;
        BuildGroups();
        group = Groups.FirstOrDefault(g => g.Name == wanted?.Name) ?? Groups[0];
        Raise(nameof(Group));
        Filter();
    }
}
