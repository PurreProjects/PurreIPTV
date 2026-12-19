using System.Text.Json;

namespace PurreIPTV.Core;

public sealed record Progress(double Seconds, double Duration, DateTimeOffset Updated)
{
    public double Fraction => Duration > 0 ? Math.Clamp(Seconds / Duration, 0, 1) : 0;
}

/// <summary>What is remembered between runs. Links are encrypted before they get here.</summary>
public sealed class UserState
{
    public string? ProtectedSource { get; set; }
    public string? LastChannelId { get; set; }
    public int Volume { get; set; } = 80;
    public HashSet<string> Favourites { get; set; } = [];
    public HashSet<string> MyList { get; set; } = [];
    public Dictionary<string, Progress> Progress { get; set; } = [];

    /// <summary>Remembers a position. Nearly finished counts as watched and is dropped.</summary>
    public void SaveProgress(string id, double seconds, double duration, DateTimeOffset now)
    {
        if (duration <= 0 || seconds < 10) return;
        if (seconds / duration >= 0.95) Progress.Remove(id);
        else Progress[id] = new Progress(seconds, duration, now);
    }
}

public sealed class UserStateStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public UserState Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<UserState>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (JsonException)
        {
            // Keep the damaged file so nothing is lost for good, and start fresh.
            File.Move(path, path + ".damaged", overwrite: true);
            return new();
        }
    }

    public void Save(UserState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write beside the real file first, so a crash cannot leave it half written.
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
        File.Move(temp, path, overwrite: true);
    }
}
