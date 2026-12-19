using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>
/// Works out which language something is in from how providers label it: "SE | Sport",
/// "[EN] Title", "Svenska kanaler", a flag, or a guide id that ends in ".se".
/// </summary>
public static partial class Languages
{
    public const string Swedish = "Swedish", English = "English";
    /// <summary>Used when there is no label to go by.</summary>
    public const string Unmarked = "";

    private static readonly Dictionary<string, string> Codes = Table(
        (Swedish, "SE SWE SV SWESUB"), (English, "EN ENG UK GB US USA CA AU IE NZ"), ("Norwegian", "NO NOR"), ("Danish", "DK DEN DAN DNK"),
        ("Finnish", "FI FIN"), ("Icelandic", "IS ISL"), ("German", "DE GER DEU AT CH"), ("Dutch", "NL NLD BE"), ("French", "FR FRA"),
        ("Spanish", "ES ESP LAT LATAM MX"), ("Italian", "IT ITA"), ("Portuguese", "PT POR BR BRA"), ("Polish", "PL POL"), ("Turkish", "TR TUR"),
        ("Greek", "GR GRE EL"), ("Romanian", "RO ROM"), ("Hungarian", "HU HUN"), ("Czech and Slovak", "CZ CZE SK SVK"), ("Russian", "RU RUS"),
        ("Ukrainian", "UA UKR"), ("Bulgarian", "BG BUL"), ("Albanian", "AL ALB"), ("Ex-Yugoslavian", "EXYU YU HR CRO RS SRB SR BA BIH SI SLO MK ME"),
        ("Arabic", "AR ARA ARAB"), ("Persian", "IR FA PER"), ("Kurdish", "KU KURD"), ("Hebrew", "IL HE"), ("Indian", "IN IND HI PK"),
        ("Chinese", "CN CHN"), ("Japanese", "JP JPN"), ("Korean", "KR KOR"), ("Filipino", "PH PHL"), ("Vietnamese", "VN"), ("Thai", "TH THA"), ("Somali", "SO SOM"));

    private static readonly Dictionary<string, string> Words = Table(
        (Swedish, "SWEDEN SWEDISH SVERIGE SVENSK SVENSKA"), (English, "ENGLISH ENGLAND BRITAIN USA AMERICAN"), ("Norwegian", "NORWAY NORWEGIAN NORGE NORSK NORSKE"),
        ("Danish", "DENMARK DANISH DANMARK DANSK DANSKE"), ("Finnish", "FINLAND FINNISH SUOMI"), ("Icelandic", "ICELAND ICELANDIC"),
        ("German", "GERMANY GERMAN DEUTSCH DEUTSCHE DEUTSCHLAND AUSTRIA SWITZERLAND"), ("Dutch", "NETHERLANDS DUTCH NEDERLAND NEDERLANDS BELGIUM"),
        ("French", "FRANCE FRENCH FRANÇAIS"), ("Spanish", "SPAIN SPANISH ESPAÑA ESPAÑOL LATINO"), ("Italian", "ITALY ITALIAN ITALIA"),
        ("Portuguese", "PORTUGAL PORTUGUESE BRAZIL BRASIL"), ("Polish", "POLAND POLISH POLSKA"), ("Turkish", "TURKEY TURKISH TÜRKIYE TÜRK"), ("Greek", "GREECE GREEK"),
        ("Romanian", "ROMANIA ROMANIAN"), ("Hungarian", "HUNGARY HUNGARIAN"), ("Russian", "RUSSIA RUSSIAN"), ("Ukrainian", "UKRAINE UKRAINIAN"), ("Bulgarian", "BULGARIA BULGARIAN"),
        ("Albanian", "ALBANIA ALBANIAN SHQIP"), ("Ex-Yugoslavian", "CROATIA SERBIA BOSNIA SLOVENIA"), ("Arabic", "ARABIC ARAB"), ("Persian", "IRAN PERSIAN"),
        ("Kurdish", "KURDISH KURDISTAN"), ("Hebrew", "ISRAEL"), ("Indian", "INDIA INDIAN HINDI PAKISTAN"), ("Chinese", "CHINA CHINESE"), ("Japanese", "JAPAN JAPANESE"), ("Korean", "KOREA KOREAN"));

    // Codes that are also common English words only count with a bar, dash or bracket beside them.
    private static readonly HashSet<string> AlsoWords = ["IN", "IT", "IS", "AT", "SO", "BE", "HE", "AL", "NO", "SI", "ME", "HI", "LAT"];

    [GeneratedRegex(@"[|:\-–—\[\](){}┃│•★✦/\\#]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Letters();

    [GeneratedRegex(@"\uD83C([\uDDE6-\uDDFF])\uD83C([\uDDE6-\uDDFF])")]
    private static partial Regex Flag();

    private static Dictionary<string, string> Table(params (string Language, string Keys)[] rows) =>
        rows.SelectMany(r => r.Keys.Split(' '), (r, key) => (key, r.Language)).ToDictionary(x => x.key, x => x.Language, StringComparer.Ordinal);

    /// <summary>The group decides. The name and the guide id only count when the group says nothing.</summary>
    public static string Of(string group, string name, string guideId = "")
    {
        if (InGroup(group) is { } byGroup) return byGroup;
        if (InName(name) is { } byName) return byName;
        var dot = guideId.LastIndexOf('.');
        return dot >= 0 && Codes.TryGetValue(guideId[(dot + 1)..].ToUpperInvariant(), out var byGuide) ? byGuide : Unmarked;
    }

    private static string? InGroup(string text)
    {
        if (InLabels(text, alone: true) is { } label) return label;
        var words = Letters().Matches(text).Select(m => m.Value).ToList();
        // "SWE Sport" and "NETFLIX SE": the code is the first or the last word.
        if (words.Count > 0 && Codes.TryGetValue(words[0], out var first) && !AlsoWords.Contains(words[0])) return first;
        if (words.Count > 1 && Codes.TryGetValue(words[^1], out var last) && !AlsoWords.Contains(words[^1])) return last;
        return words.Select(w => Words.GetValueOrDefault(w.ToUpperInvariant())).FirstOrDefault(w => w is not null);
    }

    private static string? InName(string text) =>
        // Full words don't count in names: "The English Patient" is not a label.
        InLabels(text, alone: false) ?? (text.StartsWith("SE ", StringComparison.Ordinal) ? Swedish : null) ?? AtEnd(text);

    /// <summary>"Suits SWE": a code of three letters or more after a name that isn't all capitals.</summary>
    private static string? AtEnd(string text)
    {
        var space = text.TrimEnd().LastIndexOf(' ');
        return space > 0 && text.TrimEnd()[(space + 1)..] is { Length: >= 3 } word && !AlsoWords.Contains(word) && text.Any(char.IsLower) ? Codes.GetValueOrDefault(word) : null;
    }

    /// <param name="alone">Whether a code may be the whole text. A film can be called "IT".</param>
    private static string? InLabels(string text, bool alone)
    {
        if (Flag().Match(text) is { Success: true } flag)
        {
            char Letter(int i) => (char)(flag.Groups[i].Value[0] - 0xDDE6 + 'A');
            if (Codes.TryGetValue($"{Letter(1)}{Letter(2)}", out var byFlag)) return byFlag;
        }
        var parts = Separators().Split(text.Replace("EX-YU", "EXYU")).Select(p => p.Trim()).ToList();
        if (parts.Count < 2 && !alone) return null;
        return parts.Select(Label).FirstOrDefault(p => p is not null);
    }

    /// <summary>"SWE", or "SWE SUB" and the like.</summary>
    private static string? Label(string part) => Codes.GetValueOrDefault(part) ?? (Extra().Match(part) is { Success: true } m ? Codes.GetValueOrDefault(m.Groups[1].Value) : null);

    [GeneratedRegex(@"^([A-Z]{2,4})\s?(?:SUBS?|DUB|DUBBED|AUDIO|TAL|TEXT)$")]
    private static partial Regex Extra();

    /// <summary>"SE: SVT1" becomes "SVT1".</summary>
    internal static string WithoutLabel(string name)
    {
        var rest = string.Join(" ", Separators().Split(name).Select(p => p.Trim()).Where(p => p.Length > 0 && Label(p) is null));
        if (rest.StartsWith("SE ", StringComparison.Ordinal)) rest = rest[3..];
        return rest.Length > 0 ? rest : name;
    }

    private static readonly Dictionary<string, string> SoundCodes = new()
    {
        ["FRE"] = "French", ["DUT"] = "Dutch", ["RON"] = "Romanian", ["RUM"] = "Romanian", ["ELL"] = "Greek", ["CES"] = "Czech and Slovak", ["SLK"] = "Czech and Slovak",
        ["SPA"] = "Spanish", ["HIN"] = "Indian", ["TAM"] = "Indian", ["TEL"] = "Indian", ["HEB"] = "Hebrew", ["ZHO"] = "Chinese", ["CHI"] = "Chinese", ["ICE"] = "Icelandic", ["SLV"] = "Ex-Yugoslavian",
    };

    /// <summary>The language of a sound track marked "swe" or "en". Empty when it isn't known.</summary>
    public static string OfSound(string code)
    {
        code = code.Trim().ToUpperInvariant();
        return code.Length is 2 or 3 ? Codes.GetValueOrDefault(code) ?? SoundCodes.GetValueOrDefault(code) ?? "" : "";
    }

    /// <summary>Every way a stream may write this language, for the player.</summary>
    public static string TrackCodes(string language) => string.Join(",",
        Codes.Concat(SoundCodes).Where(c => c.Value == language && c.Key.Length is 2 or 3).Select(c => c.Key.ToLowerInvariant()).Distinct().Append(language));

    /// <summary>The languages you can choose for sound and subtitles.</summary>
    public static IReadOnlyList<string> All { get; } = Codes.Values.Distinct().OrderBy(Rank).ThenBy(l => l).ToList();

    /// <summary>Swedish first, then English, then the rest. Otherwise the provider's order is kept.</summary>
    public static int Rank(string language) => language switch { Swedish => 0, English => 1, _ => 2 };
}
