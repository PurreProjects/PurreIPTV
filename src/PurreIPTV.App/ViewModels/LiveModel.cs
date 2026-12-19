using PurreIPTV.App.Controls;
using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

public sealed record ChannelGroup(string Name, int Count, bool IsAll = false, bool IsFavourites = false);

public sealed class LiveModel(MainModel main) : Observable
{
    private IReadOnlyList<ChannelGroup> groups = [];
    private IReadOnlyList<Channel> channels = [];
    private ChannelGroup? group;
    private string query = "";
    private Channel? current;

    private UserState State => main.State;

    public IReadOnlyList<ChannelGroup> Groups { get => groups; private set => Set(ref groups, value); }
    public IReadOnlyList<Channel> Channels { get => channels; private set { if (Set(ref channels, value)) Raise(nameof(EmptyText)); } }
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
    public Channel? Current { get => current; private set { if (Set(ref current, value)) Raise(nameof(HasCurrent), nameof(IsFavourite), nameof(FavouriteLabel)); } }
    public bool HasCurrent => Current is not null;
    public bool IsFavourite => Current is not null && State.Favourites.Contains(Current.Id);
    public string FavouriteLabel => IsFavourite ? "Remove favourite" : "Add favourite";
    public string EmptyText => Channels.Count > 0 ? "" : main.Library.Channels.Count == 0 ? "Your playlist has no live channels."
        : main.Shown.Channels.Count == 0 ? "No channels in the languages you chose. Change them at the top right."
        : Query.Length > 0 ? "No channels match that search." : "Nothing here yet. Open a channel and choose Add favourite.";

    public void Load()
    {
        Current = main.Library.Channels.FirstOrDefault(c => c.Id == (Current?.Id ?? State.LastChannelId)) ?? main.Shown.Channels.FirstOrDefault();
        var wanted = Group;
        BuildGroups();
        group = Groups.FirstOrDefault(g => wanted is not null && g.Name == wanted.Name) ?? Groups[0];
        Raise(nameof(Group));
        Filter();
    }

    private void BuildGroups()
    {
        var all = main.Shown.Channels;
        Groups =
        [
            new ChannelGroup("All channels", all.Count, IsAll: true),
            new ChannelGroup("Favourites", main.Library.Channels.Count(c => State.Favourites.Contains(c.Id)), IsFavourites: true),
            .. all.GroupBy(c => c.Group).Select(g => new ChannelGroup(g.Key, g.Count())),
        ];
    }

    private void Filter()
    {
        var words = Query.Trim();
        IEnumerable<Channel> result = main.Shown.Channels;
        // A search looks through every group.
        if (words.Length > 0)
            result = result.Where(c => c.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase) || c.Number.ToString() == words);
        else if (Group is { IsFavourites: true }) result = main.Library.Channels.Where(c => State.Favourites.Contains(c.Id));
        else if (Group is { IsAll: false } g) result = result.Where(c => c.Group == g.Name);
        Channels = result.ToList();
    }

    public void Play(Channel channel, VideoHost host)
    {
        if (main.Player.IsLive && main.Player.Current?.Id == channel.Id && !main.Player.HasFailed) return;
        Current = channel;
        State.LastChannelId = channel.Id;
        main.Player.Play(channel, live: true, host);
    }

    /// <summary>Moves up or down in the list as it is shown now.</summary>
    public Channel? Neighbour(int step)
    {
        if (Channels.Count == 0) return null;
        var index = Channels.ToList().FindIndex(c => c.Id == Current?.Id);
        return index < 0 ? Channels[0] : Channels[(index + step + Channels.Count) % Channels.Count];
    }

    public void ToggleFavourite()
    {
        if (Current is null) return;
        if (!State.Favourites.Remove(Current.Id)) State.Favourites.Add(Current.Id);
        Raise(nameof(IsFavourite), nameof(FavouriteLabel));
        var wanted = Group;
        BuildGroups();
        group = Groups.FirstOrDefault(g => g.Name == wanted?.Name) ?? Groups[0];
        Raise(nameof(Group));
        Filter();
        main.Save();
    }
}
