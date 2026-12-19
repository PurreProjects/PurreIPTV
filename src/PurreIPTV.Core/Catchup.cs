using System.Globalization;
using System.Text.RegularExpressions;

namespace PurreIPTV.Core;

/// <summary>A programme that has already started or ended, played from the provider's recording.</summary>
public sealed record Recording(string Id, string Name, string Url, string Logo, Channel Channel, Programme Programme)
    : Playable(Id, Name, Url, Logo, Channel.UserAgent, Channel.Referrer);

/// <summary>Builds the link to a programme in the provider's archive. Returns null when there is none.</summary>
public static partial class Catchup
{
    [GeneratedRegex(@"\$?\{(?<name>[A-Za-z]+)(?::(?<format>[^}]+))?\}")]
    private static partial Regex Placeholder();

    public static bool IsAvailable(Channel channel, Programme programme, DateTimeOffset now) =>
        programme.Start < now && Source(channel, programme, now) is not null;

    public static Recording? Find(Channel channel, Programme programme, DateTimeOffset now, Library library)
    {
        if (programme.Start >= now || Source(channel, programme, now) is not { } source || Link(source, programme, now, library) is not { } url) return null;
        return new Recording(LibraryBuilder.Hash($"recording\n{source.Id}\n{programme.Start.ToUnixTimeSeconds()}"), programme.Title, url, source.Logo, source, programme);
    }

    private static Channel? Source(Channel channel, Programme programme, DateTimeOffset now) =>
        (channel.Variants.Count > 0 ? channel.Variants.Prepend(channel) : [channel]).FirstOrDefault(c => c.ArchiveDays > 0 && programme.Start > now.AddDays(-c.ArchiveDays));

    private static string? Link(Channel channel, Programme p, DateTimeOffset now, Library library)
    {
        var length = (int)Math.Ceiling((p.Stop - p.Start).TotalMinutes);
        if (library.Login is { } login && channel.RemoteId is { } id)
        {
            // The server wants the start in its own time zone.
            var local = TimeZoneInfo.ConvertTime(p.Start, library.ServerZone);
            return login.Stream("timeshift", $"{length}/{local.ToString("yyyy-MM-dd:HH-mm", CultureInfo.InvariantCulture)}", id, "ts");
        }
        string Fill(string text) => Placeholder().Replace(text, m => m.Groups["name"].Value switch
        {
            "utc" or "start" when m.Groups["format"].Success => Format(p.Start, m.Groups["format"].Value),
            "end" or "utcend" when m.Groups["format"].Success => Format(p.Stop, m.Groups["format"].Value),
            "utc" or "start" => p.Start.ToUnixTimeSeconds().ToString(),
            "utcend" or "end" => p.Stop.ToUnixTimeSeconds().ToString(),
            "lutc" or "now" or "timestamp" => now.ToUnixTimeSeconds().ToString(),
            "duration" => ((int)(p.Stop - p.Start).TotalSeconds).ToString(),
            "offset" => ((int)(now - p.Start).TotalSeconds).ToString(),
            "Y" => p.Start.UtcDateTime.ToString("yyyy"), "m" => p.Start.UtcDateTime.ToString("MM"), "d" => p.Start.UtcDateTime.ToString("dd"),
            "H" => p.Start.UtcDateTime.ToString("HH"), "M" => p.Start.UtcDateTime.ToString("mm"), "S" => p.Start.UtcDateTime.ToString("ss"),
            _ => m.Value,
        });
        switch (channel.CatchupType.ToLowerInvariant())
        {
            case "default" when PlaylistLoader.IsWebLink(Fill(channel.CatchupSource)): return Fill(channel.CatchupSource);
            case "append" when channel.CatchupSource.Length > 0: return channel.Url + Fill(channel.CatchupSource);
            case "shift" or "timeshift":
                return $"{channel.Url}{(channel.Url.Contains('?') ? '&' : '?')}utc={p.Start.ToUnixTimeSeconds()}&lutc={now.ToUnixTimeSeconds()}";
            default: return null;
        }
    }

    /// <summary>Fills in a pattern such as "YmdHMS".</summary>
    private static string Format(DateTimeOffset time, string pattern) => string.Concat(pattern.Select(c => c switch
    {
        'Y' => time.UtcDateTime.ToString("yyyy"), 'm' => time.UtcDateTime.ToString("MM"), 'd' => time.UtcDateTime.ToString("dd"),
        'H' => time.UtcDateTime.ToString("HH"), 'M' => time.UtcDateTime.ToString("mm"), 'S' => time.UtcDateTime.ToString("ss"),
        _ => c.ToString(),
    }));
}
