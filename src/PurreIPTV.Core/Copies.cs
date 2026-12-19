namespace PurreIPTV.Core;

/// <summary>Finds things that are in the playlist more than once.</summary>
public static class Copies
{
    /// <summary>Joins "SVT1 HD" and "SVT1 FHD" into one channel with two qualities. The best all-round one is used first.</summary>
    public static List<Channel> Join(IEnumerable<Channel> channels)
    {
        var result = new List<Channel>();
        // Without a language the group has to match too, or "News" from two countries would be joined.
        foreach (var same in channels.Select(c => (Channel: c, Split: Quality.Split(c.Name)))
            .GroupBy(x => (x.Channel.Language, x.Channel.Language.Length > 0 ? "" : x.Channel.Group, Key(Languages.WithoutLabel(x.Split.Name)))))
        {
            var all = same.ToList();
            if (all.Count == 1 || same.Key.Item3.Length == 0)
            {
                result.AddRange(all.Select(x => x.Channel with { Quality = x.Split.Label }));
                continue;
            }
            var variants = all.Select(x => x.Channel with { Quality = x.Split.Label }).OrderBy(c => Quality.Rank(c.Quality)).ToList();
            var first = variants[0];
            result.Add(first with
            {
                Name = all[0].Split.Name,
                // The group the provider lists first, so a channel doesn't move to an odd place.
                Group = all[0].Channel.Group,
                Logo = variants.Select(v => v.Logo).FirstOrDefault(l => l.Length > 0) ?? "",
                Variants = variants,
            });
        }
        return result;
    }

    /// <summary>Tells every title about its other versions, and marks further copies in the same language.</summary>
    public static List<Title> Link(List<Title> titles)
    {
        foreach (var named in titles.GroupBy(t => Key(Quality.Split(t.Name).Name)).Where(g => g.Key.Length > 0))
        {
            var all = named.ToList();
            if (all.Count == 1) continue;
            // Providers often leave the year out. It only separates titles when it really differs.
            var years = all.Select(t => t.Year).Where(y => y is not null).Distinct().Count();
            foreach (var same in years <= 1 ? [all] : all.GroupBy(t => t.Year).Select(g => g.ToList()).ToList())
            {
                if (same.Count == 1) continue;
                foreach (var title in same) title.Versions = same;
                // Copies without a language stay visible: they may well be in different languages.
                foreach (var language in same.Where(t => t.Language.Length > 0).GroupBy(t => t.Language))
                    foreach (var copy in language.Skip(1)) copy.IsCopy = true;
            }
        }
        return titles;
    }

    private static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
