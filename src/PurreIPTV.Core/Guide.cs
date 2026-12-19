using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PurreIPTV.Core;

public sealed record Programme(DateTimeOffset Start, DateTimeOffset Stop, string Title, string Description)
{
    public double Fraction(DateTimeOffset now) => Stop > Start ? Math.Clamp((now - Start) / (Stop - Start), 0, 1) : 0;
    public bool IsOn(DateTimeOffset now) => Start <= now && now < Stop;
}

/// <summary>What is on each channel. Read from XMLTV, the format nearly every provider uses.</summary>
public sealed class Guide
{
    private const int MaxDescription = 600;
    private readonly Dictionary<string, List<Programme>> byId;
    private readonly Dictionary<string, string> idByName;

    private Guide(Dictionary<string, List<Programme>> byId, Dictionary<string, string> idByName) => (this.byId, this.idByName) = (byId, idByName);

    public static Guide Empty { get; } = new([], []);
    public bool IsEmpty => byId.Count == 0;

    public IReadOnlyList<Programme> For(Channel channel)
    {
        foreach (var one in channel.Variants.Count > 0 ? channel.Variants : [channel])
        {
            if (one.TvgId.Length > 0 && byId.TryGetValue(one.TvgId.ToLowerInvariant(), out var list)) return list;
            if (idByName.TryGetValue(NameKey(one.Name), out var id) && byId.TryGetValue(id, out list)) return list;
        }
        return [];
    }

    public Programme? Now(Channel channel, DateTimeOffset now) => For(channel).FirstOrDefault(p => p.IsOn(now));
    public IEnumerable<Programme> After(Channel channel, DateTimeOffset now) => For(channel).Where(p => p.Start > now);

    /// <summary>Adds programmes that were fetched for one channel on its own.</summary>
    public Guide With(Channel channel, IEnumerable<Programme> programmes)
    {
        var id = channel.TvgId.Length > 0 ? channel.TvgId.ToLowerInvariant() : "channel " + channel.Id;
        var names = channel.TvgId.Length > 0 ? idByName : new Dictionary<string, string>(idByName) { [NameKey(channel.Name)] = id };
        return new Guide(new Dictionary<string, List<Programme>>(byId) { [id] = Tidy(programmes) }, names);
    }

    /// <summary>
    /// Reads only the channels in the playlist and the days that matter, because a full guide
    /// can hold thousands of channels.
    /// </summary>
    public static Guide Read(Stream stream, IReadOnlyCollection<Channel> channels, DateTimeOffset now, CancellationToken cancel = default)
    {
        var all = channels.SelectMany(c => c.Variants.Count > 0 ? c.Variants : [c]).ToList();
        var wanted = all.Where(c => c.TvgId.Length > 0).Select(c => c.TvgId.ToLowerInvariant()).ToHashSet();
        var names = all.Select(c => NameKey(c.Name)).Where(n => n.Length > 0).ToHashSet();
        var archive = all.Count > 0 ? all.Max(c => c.ArchiveDays) : 0;
        var (from, to) = (now.AddHours(-4).AddDays(-Math.Min(archive, 7)), now.AddDays(3));

        var found = new Dictionary<string, List<Programme>>();
        var idByName = new Dictionary<string, string>();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true, IgnoreComments = true };
        using var xml = XmlReader.Create(Unpack(stream), settings);
        try
        {
            xml.MoveToContent();
            xml.Read();
            while (!xml.EOF)
            {
                cancel.ThrowIfCancellationRequested();
                if (xml.NodeType != XmlNodeType.Element) { xml.Read(); continue; }
                if (xml.Name == "channel")
                {
                    var id = (xml.GetAttribute("id") ?? "").ToLowerInvariant();
                    foreach (var name in ReadTexts(xml, "display-name").Select(NameKey).Where(names.Contains))
                    {
                        idByName.TryAdd(name, id);
                        wanted.Add(id);
                    }
                }
                else if (xml.Name == "programme")
                {
                    var id = (xml.GetAttribute("channel") ?? "").ToLowerInvariant();
                    if (!wanted.Contains(id) || Time(xml.GetAttribute("start")) is not { } start || Time(xml.GetAttribute("stop")) is not { } stop
                        || stop <= from || start >= to) { xml.Skip(); continue; }
                    string title = "", text = "";
                    using (var inner = xml.ReadSubtree())
                    {
                        inner.Read();
                        inner.Read();
                        while (!inner.EOF)
                        {
                            if (inner.NodeType == XmlNodeType.Element && inner.Name == "title" && title.Length == 0) title = inner.ReadElementContentAsString().Trim();
                            else if (inner.NodeType == XmlNodeType.Element && inner.Name == "desc" && text.Length == 0) text = inner.ReadElementContentAsString().Trim();
                            else if (inner.NodeType == XmlNodeType.Element) inner.Skip();
                            else inner.Read();
                        }
                    }
                    if (title.Length > 0)
                    {
                        if (!found.TryGetValue(id, out var list)) found[id] = list = [];
                        list.Add(new Programme(start, stop, string.Intern(title), text.Length > MaxDescription ? text[..MaxDescription] : text));
                    }
                    xml.Read();
                }
                else xml.Skip();
            }
        }
        catch (XmlException) { /* A guide that breaks off halfway is still useful up to there. */ }
        foreach (var id in found.Keys.ToList()) found[id] = Tidy(found[id]);
        return new Guide(found, idByName);
    }

    public void Save(Stream stream)
    {
        using var zip = new GZipStream(stream, CompressionLevel.Fastest);
        using var writer = new BinaryWriter(zip);
        writer.Write(1);
        writer.Write(idByName.Count);
        foreach (var (name, id) in idByName) { writer.Write(name); writer.Write(id); }
        writer.Write(byId.Count);
        foreach (var (id, list) in byId)
        {
            writer.Write(id);
            writer.Write(list.Count);
            foreach (var p in list)
            {
                writer.Write(p.Start.ToUnixTimeSeconds());
                writer.Write(p.Stop.ToUnixTimeSeconds());
                writer.Write(p.Title);
                writer.Write(p.Description);
            }
        }
    }

    /// <summary>Returns null when the file is damaged or from another version.</summary>
    public static Guide? Load(Stream stream)
    {
        try
        {
            using var reader = new BinaryReader(new GZipStream(stream, CompressionMode.Decompress));
            if (reader.ReadInt32() != 1) return null;
            var names = new Dictionary<string, string>();
            for (var n = reader.ReadInt32(); n > 0; n--) names[reader.ReadString()] = reader.ReadString();
            var byId = new Dictionary<string, List<Programme>>();
            for (var n = reader.ReadInt32(); n > 0; n--)
            {
                var id = reader.ReadString();
                var list = new List<Programme>();
                for (var k = reader.ReadInt32(); k > 0; k--)
                    list.Add(new Programme(DateTimeOffset.FromUnixTimeSeconds(reader.ReadInt64()), DateTimeOffset.FromUnixTimeSeconds(reader.ReadInt64()), reader.ReadString(), reader.ReadString()));
                byId[id] = list;
            }
            return new Guide(byId, names);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException) { return null; }
    }

    private static List<Programme> Tidy(IEnumerable<Programme> list) => list.Where(p => p.Stop > p.Start).OrderBy(p => p.Start).DistinctBy(p => p.Start).ToList();

    private static List<string> ReadTexts(XmlReader xml, string element)
    {
        var texts = new List<string>();
        if (xml.IsEmptyElement) { xml.Read(); return texts; }
        using (var inner = xml.ReadSubtree())
        {
            inner.Read();
            inner.Read();
            while (!inner.EOF)
            {
                if (inner.NodeType == XmlNodeType.Element && inner.Name == element) texts.Add(inner.ReadElementContentAsString());
                else if (inner.NodeType == XmlNodeType.Element) inner.Skip();
                else inner.Read();
            }
        }
        xml.Read();
        return texts;
    }

    /// <summary>Guides are often packed without saying so.</summary>
    private static Stream Unpack(Stream stream)
    {
        var buffered = new BufferedStream(stream, 65536);
        if (!buffered.CanSeek) { var copy = new MemoryStream(); buffered.CopyTo(copy); copy.Position = 0; return UnpackSeekable(copy); }
        return UnpackSeekable(buffered);

        static Stream UnpackSeekable(Stream s)
        {
            var packed = s.ReadByte() == 0x1F && s.ReadByte() == 0x8B;
            s.Position = 0;
            return packed ? new GZipStream(s, CompressionMode.Decompress) : s;
        }
    }

    /// <summary>"20261220203000 +0100". Without a zone it is UTC.</summary>
    internal static DateTimeOffset? Time(string? text)
    {
        if (text is null) return null;
        text = text.Trim();
        var split = text.IndexOf(' ');
        var digits = split < 0 ? text : text[..split];
        if (!DateTime.TryParseExact(digits.PadRight(14, '0')[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var zone = split < 0 ? "" : text[(split + 1)..].Trim().Replace(":", "");
        var offset = zone.Length == 5 && zone[0] is '+' or '-' && int.TryParse(zone[1..], out var n) ? new TimeSpan(n / 100, n % 100, 0) * (zone[0] == '-' ? -1 : 1) : TimeSpan.Zero;
        return Math.Abs(offset.TotalHours) <= 14 ? new DateTimeOffset(time, offset) : null;
    }

    /// <summary>Compares "SE: SVT1 HD" and "SVT 1" as the same name.</summary>
    internal static string NameKey(string name)
    {
        var key = new StringBuilder();
        foreach (var c in Languages.WithoutLabel(Quality.Split(name).Name)) if (char.IsLetterOrDigit(c)) key.Append(char.ToUpperInvariant(c));
        return key.ToString();
    }
}
