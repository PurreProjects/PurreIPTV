using System.Text.Json;

namespace PurreIPTV.Core;

/// <param name="Colour">A place in the app's list of profile colours.</param>
public sealed record Profile(string Id, string Name, int Colour);

/// <summary>
/// The people who use the app. Each has a folder of their own with their playlist, their list,
/// what they have watched and their settings. Only the picture cache and updates are shared.
/// </summary>
public sealed class Profiles
{
    public const int ColourCount = 6;
    public const int LongestName = 24;

    /// <summary>The files that belonged to the only person, before there were profiles.</summary>
    private static readonly string[] OldFiles = ["state.json", "state.json.damaged", "playlist2.bin", "guide.bin"];
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string root;
    private Saved saved = new();

    private Profiles(string root) => this.root = root;

    private sealed class Saved
    {
        public List<Profile> Profiles { get; set; } = [];
        public string? Last { get; set; }
    }

    public IReadOnlyList<Profile> All => saved.Profiles;
    /// <summary>The one used last time.</summary>
    public Profile? Last => Find(saved.Last ?? "") ?? saved.Profiles.FirstOrDefault();

    private string File => Path.Combine(root, "profiles.json");

    /// <summary>Opens the list. The first time, the files from before profiles move into a profile of their own.</summary>
    public static Profiles Open(string root, string firstName)
    {
        var profiles = new Profiles(root);
        try
        {
            if (System.IO.File.Exists(profiles.File))
                profiles.saved = JsonSerializer.Deserialize<Saved>(System.IO.File.ReadAllText(profiles.File)) ?? new();
        }
        catch (JsonException) { System.IO.File.Move(profiles.File, profiles.File + ".damaged", overwrite: true); }
        profiles.saved.Profiles.RemoveAll(p => p is null || p.Id.Length == 0);
        if (profiles.saved.Profiles.Count == 0)
        {
            var first = profiles.Add(firstName, settingsFrom: null);
            var folder = profiles.FolderOf(first);
            foreach (var name in OldFiles)
            {
                var old = Path.Combine(root, name);
                if (System.IO.File.Exists(old)) System.IO.File.Move(old, Path.Combine(folder, name), overwrite: true);
            }
        }
        return profiles;
    }

    public Profile? Find(string id) => saved.Profiles.FirstOrDefault(p => p.Id == id);

    public string FolderOf(Profile profile) => Path.Combine(root, "profiles", profile.Id);

    /// <param name="settingsFrom">The new person starts with these languages and settings, but nothing else.</param>
    public Profile Add(string name, UserState? settingsFrom)
    {
        var used = saved.Profiles.Select(p => p.Colour).ToHashSet();
        var colour = Enumerable.Range(0, ColourCount).FirstOrDefault(c => !used.Contains(c), saved.Profiles.Count % ColourCount);
        var profile = new Profile(Guid.NewGuid().ToString("N")[..8], Clean(name), colour);
        Directory.CreateDirectory(FolderOf(profile));
        if (settingsFrom is not null) new UserStateStore(Path.Combine(FolderOf(profile), "state.json")).Save(settingsFrom.SettingsOnly());
        saved.Profiles.Add(profile);
        saved.Last ??= profile.Id;
        Save();
        return profile;
    }

    public Profile Change(string id, string name, int colour)
    {
        var place = saved.Profiles.FindIndex(p => p.Id == id);
        var changed = saved.Profiles[place] with { Name = Clean(name), Colour = Math.Clamp(colour, 0, ColourCount - 1) };
        saved.Profiles[place] = changed;
        Save();
        return changed;
    }

    /// <summary>Deletes a profile and everything in it. The last one stays.</summary>
    public bool Remove(string id)
    {
        if (saved.Profiles.Count < 2 || Find(id) is not { } profile) return false;
        saved.Profiles.Remove(profile);
        if (saved.Last == id) saved.Last = saved.Profiles[0].Id;
        Save();
        try { Directory.Delete(FolderOf(profile), recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Gone from the list anyway. */ }
        return true;
    }

    public void Remember(Profile profile)
    {
        saved.Last = profile.Id;
        Save();
    }

    private string Clean(string name)
    {
        name = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > LongestName) name = name[..LongestName].TrimEnd();
        return name.Length > 0 ? name : $"Profile {saved.Profiles.Count + 1}";
    }

    private void Save()
    {
        Directory.CreateDirectory(root);
        System.IO.File.WriteAllText(File + ".tmp", JsonSerializer.Serialize(saved, Options));
        System.IO.File.Move(File + ".tmp", File, overwrite: true);
    }
}
