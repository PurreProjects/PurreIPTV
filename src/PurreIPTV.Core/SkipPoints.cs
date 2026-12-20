using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>A part of a video that its maker has named.</summary>
public sealed record Chapter(string Name, double Start, double Length);

/// <summary>Where the intro began when you taught the app, and how long it is.</summary>
public sealed record IntroMark(double Start, double Length);

/// <param name="Target">Where to jump to, in seconds.</param>
/// <param name="IsSure">False for a guess, which is only offered while the controls are up and can be adjusted.</param>
public sealed record SkipOffer(double Target, bool IsSure);

/// <summary>
/// Finds intros and credits. IPTV streams carry no such marks, unlike the big streaming services.
/// So this uses the chapters of the file when it has them, then what you taught it for this
/// season, and otherwise the length most intros have.
/// </summary>
public static partial class SkipPoints
{
    private const double UsualIntro = 85;

    [GeneratedRegex(@"\b(intro|opening|op|title sequence|main titles?|vinjett)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IntroName();

    [GeneratedRegex(@"\b(credits?|ending|outro|ed|eftertexter)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CreditsName();

    public static SkipOffer? Intro(double position, double duration, IntroMark? learned, IReadOnlyList<Chapter> chapters)
    {
        if (duration <= 0) return null;
        var chapter = chapters.FirstOrDefault(c => IntroName().IsMatch(c.Name) && c.Start < duration / 2 && c.Length is > 3 and < 300);
        if (chapter is not null)
            return position >= chapter.Start - 1 && position < chapter.Start + chapter.Length - 3 ? new(chapter.Start + chapter.Length, true) : null;

        if (learned is not null && position >= learned.Start - 6 && position < learned.Start + learned.Length - 3)
            return new(learned.Start + learned.Length, true);

        // The intro often comes after a first scene of any length, so it can be skipped from anywhere near the start.
        if (position > Math.Min(600, duration * 0.35)) return null;
        var length = learned?.Length ?? Math.Min(UsualIntro, duration * 0.1);
        return position + length < duration ? new(position + length, false) : null;
    }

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
