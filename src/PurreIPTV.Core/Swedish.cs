using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>Puts Swedish channels first. Providers mark them in many ways: "SE | Sport", "|SE| SVT1", "Sweden", a flag.</summary>
public static partial class Swedish
{
    // The code counts in capitals at the start, or on its own between bars or brackets.
    [GeneratedRegex(@"^[^\p{L}\p{N}]*(?:SE|SWE)(?![\p{L}\p{N}])|[|\[(]\s*(?:SE|SWE)\s*(?:[|\])]|$)")]
    private static partial Regex Code();

    [GeneratedRegex(@"\b(?:sweden|swedish|sverige|svensk|svenska)\b|🇸🇪", RegexOptions.IgnoreCase)]
    private static partial Regex Word();

    public static bool IsMarked(string name) => Code().IsMatch(name) || Word().IsMatch(name);

    /// <summary>Swedish groups come first, then Swedish channels in other groups, then the rest. Otherwise the order is kept.</summary>
    public static List<Channel> First(IEnumerable<Channel> channels)
    {
        var groups = new Dictionary<string, bool>();
        int Rank(Channel channel)
        {
            if (!groups.TryGetValue(channel.Group, out var swedish)) groups[channel.Group] = swedish = IsMarked(channel.Group);
            return swedish ? 0 : IsMarked(channel.Name) || channel.TvgId.EndsWith(".se", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        }
        return channels.OrderBy(Rank).Select((channel, index) => channel with { Number = index + 1 }).ToList();
    }
}
