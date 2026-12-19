using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

public sealed record ParsedTitle(string Name, int? Year, int? Season, int? Episode, string EpisodeName);

/// <summary>Splits names such as "EN - Carousel (2023) S01E05 - The Ticket" into their parts.</summary>
public static partial class TitleParser
{
    [GeneratedRegex(@"^(?<name>.*?)[\s._\-|(\[]*\bS(?<s>\d{1,3})[\s._\-]*E(?<e>\d{1,4})\b[)\]]?(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonEpisode();

    [GeneratedRegex(@"^(?<name>.+?)[\s._\-]+(?<s>\d{1,2})x(?<e>\d{2,3})\b(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex CrossStyle();

    [GeneratedRegex(@"[(\[](?<y>(?:19|20)\d{2})[)\]]")]
    private static partial Regex BracketYear();

    // "EN - Title", "[EN] Title" and "|EN| Title": the language tag providers put first.
    [GeneratedRegex(@"^(?:\|\s*[A-Z]{2,3}\s*\||\[[A-Z]{2,3}\]|[A-Z]{2,3}\s+-\s)\s*")]
    private static partial Regex LanguageTag();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    public static ParsedTitle Parse(string title)
    {
        var name = title.Trim();
        int? season = null, episode = null;
        var rest = "";

        var match = SeasonEpisode().Match(name);
        if (!match.Success) match = CrossStyle().Match(name);
        if (match.Success)
        {
            season = int.Parse(match.Groups["s"].ValueSpan);
            episode = int.Parse(match.Groups["e"].ValueSpan);
            name = match.Groups["name"].Value;
            rest = match.Groups["rest"].Value.Trim(' ', '-', '.', '_', ':', '|');
        }

        int? year = null;
        var yearMatch = BracketYear().Match(name);
        if (yearMatch.Success)
        {
            year = int.Parse(yearMatch.Groups["y"].ValueSpan);
            name = name.Remove(yearMatch.Index, yearMatch.Length);
        }

        name = Spaces().Replace(LanguageTag().Replace(name, ""), " ").Trim(' ', '-', '.', '_', '|');
        if (name.Length == 0) name = title.Trim();
        return new ParsedTitle(name, year, season, episode, rest);
    }
}
