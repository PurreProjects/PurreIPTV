using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class ProfileTests
{
    private static string Root() => Directory.CreateTempSubdirectory("profiles").FullName;

    [Fact]
    public void The_files_from_before_profiles_move_into_the_first_one()
    {
        var root = Root();
        File.WriteAllText(Path.Combine(root, "state.json"), "{}");
        File.WriteAllText(Path.Combine(root, "playlist2.bin"), "x");
        Directory.CreateDirectory(Path.Combine(root, "images"));

        var profiles = Profiles.Open(root, "Patrik");
        var first = Assert.Single(profiles.All);
        Assert.Equal("Patrik", first.Name);
        Assert.True(File.Exists(Path.Combine(profiles.FolderOf(first), "state.json")));
        Assert.True(File.Exists(Path.Combine(profiles.FolderOf(first), "playlist2.bin")));
        Assert.True(!File.Exists(Path.Combine(root, "state.json")));
        Assert.True(Directory.Exists(Path.Combine(root, "images")));

        // Opening again changes nothing.
        Assert.Equal(first, Assert.Single(Profiles.Open(root, "Someone else").All));
    }

    [Fact]
    public void A_new_profile_gets_the_settings_but_not_the_playlist_or_list()
    {
        var root = Root();
        var profiles = Profiles.Open(root, "Patrik");
        var mine = new UserState { ProtectedSource = "secret", SubtitleLanguage = "Swedish", MyList = ["film"], ProtectedFilmKey = "key" };
        var kids = profiles.Add("  Kids   room ", mine);

        Assert.Equal("Kids room", kids.Name);
        Assert.True(profiles.All[0].Colour != kids.Colour);
        var state = new UserStateStore(Path.Combine(profiles.FolderOf(kids), "state.json")).Load();
        Assert.Equal(("Swedish", "key"), (state.SubtitleLanguage, state.ProtectedFilmKey));
        Assert.Null(state.ProtectedSource);
        Assert.Empty(state.MyList);
    }

    [Fact]
    public void Profiles_can_be_renamed_remembered_and_removed_but_not_the_last()
    {
        var root = Root();
        var profiles = Profiles.Open(root, "Patrik");
        var other = profiles.Add("", null);
        Assert.Equal("Profile 2", other.Name);
        profiles.Change(other.Id, "Anna", 3);
        profiles.Remember(profiles.Find(other.Id)!);

        var again = Profiles.Open(root, "x");
        Assert.Equal(("Anna", 3), (again.Last!.Name, again.Last.Colour));
        Assert.True(again.Remove(other.Id));
        Assert.True(!Directory.Exists(again.FolderOf(other)));
        Assert.Equal("Patrik", again.Last!.Name);
        Assert.True(!again.Remove(again.All[0].Id));
    }
}
