using System.Text;
using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>Separates "SVT1 FHD" into the name and the picture quality, so copies of one channel can be joined.</summary>
public static partial class Quality
{
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(8K|4K|UHD|FHD|FULL\s?HD|HD|SD|HEVC|H\.?26[45]|RAW|LQ|HQ|1080[pi]?|720p|576p|480p|50\s?FPS|60\s?FPS|HDR|ULTRA\s?HD)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex Marks();

    [GeneratedRegex(@"[\s]{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[(\[]\s*[)\]]")]
    private static partial Regex EmptyBrackets();

    public static (string Name, string Label) Split(string name)
    {
        // Some providers write HD in tiny raised letters. This turns them into ordinary ones.
        var plain = name.Normalize(NormalizationForm.FormKC);
        var marks = Marks().Matches(plain).Select(m => m.Value.ToUpperInvariant().Replace(" ", "")).Distinct().ToList();
        if (marks.Count == 0) return (name.Trim(), "");
        var rest = Spaces().Replace(EmptyBrackets().Replace(Marks().Replace(plain, " "), " "), " ").Trim(' ', '-', '|', '.');
        return rest.Length == 0 ? (name.Trim(), "") : (rest, string.Join(" ", marks));
    }

    /// <summary>Lowest is used first. Full HD comes before 4K, because 4K is heavy for many computers and lines.</summary>
    public static double Rank(string label)
    {
        var rank = label switch
        {
            _ when label.Contains("FHD") || label.Contains("FULLHD") || label.Contains("1080") => 0,
            _ when label.Contains("UHD") || label.Contains("4K") || label.Contains("8K") || label.Contains("ULTRA") => 3,
            _ when label.Contains("HD") || label.Contains("720") || label.Contains("HQ") => 1,
            _ when label.Contains("SD") || label.Contains("LQ") || label.Contains("576") || label.Contains("480") => 4,
            _ when label.Contains("RAW") => 5,
            _ => 2.0,
        };
        return label.Contains("HEVC") || label.Contains("265") ? rank + 0.5 : rank;
    }
}
