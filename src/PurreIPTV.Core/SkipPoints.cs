using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>A part of a video that its maker has named.</summary>
public sealed record Chapter(string Name, double Start, double Length);

/// <summary>
/// Finds the credits. IPTV streams carry no such marks, unlike the big streaming services, so this
/// uses the chapters of the file when it has them, and otherwise where you moved on before.
/// </summary>
public static partial class SkipPoints
{
    [GeneratedRegex(@"\b(credits?|ending|outro|ed|eftertexter)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CreditsName();

    /// <summary>The last seconds in which the next episode is offered.</summary>
    /// <param name="learned">How long the credits were when you moved on by hand.</param>
    public static bool IsCredits(double position, double duration, double learned, IReadOnlyList<Chapter> chapters)
    {
        if (duration <= 0) return false;
        var chapter = chapters.LastOrDefault(c => CreditsName().IsMatch(c.Name) && c.Start > duration / 2);
        return duration - position <= Math.Max(Countdown(duration), learned) || chapter is not null && position >= chapter.Start;
    }

    /// <summary>The seconds before the end in which a countdown runs.</summary>
    public static double Countdown(double duration) => Math.Min(40, duration * 0.15);
}
