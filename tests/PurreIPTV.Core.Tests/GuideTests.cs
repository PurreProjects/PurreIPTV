using System.IO.Compression;
using System.Text;
using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class GuideTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 20, 30, 0, TimeSpan.FromHours(1));

    private const string Xml = """
        <?xml version="1.0" encoding="UTF-8"?><!DOCTYPE tv SYSTEM "xmltv.dtd">
        <tv><channel id="SVT1.se"><display-name>SVT1</display-name></channel><channel id="n2"><display-name lang="sv">SVT 2</display-name><icon src="x"/></channel>
        <programme start="20261220200000 +0100" stop="20261220210000 +0100" channel="SVT1.se"><title lang="sv">Nyheter &amp; väder</title><desc>Dagen.</desc><category>News</category></programme>
        <programme start="20261220190000 +0000" stop="20261220203000 +0000" channel="n2"><title>Film</title></programme>
        <programme start="20261220210000 +0100" stop="20261220220000 +0100" channel="SVT1.se"><title>Debatt</title></programme>
        <programme start="20261220210000 +0100" stop="20261220220000 +0100" channel="unknown"><title>Other</title></programme>
        <programme start="20270120210000 +0100" stop="20270120220000 +0100" channel="SVT1.se"><title>Far away</title></programme></tv>
        """;

    private static Channel Make(string name, string guide = "", int days = 0) => new(name, 1, name, "SE", "http://example.com/live/1", "", guide) { ArchiveDays = days };
    private static Guide Read(string xml, params Channel[] channels) => Guide.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), channels, Now);

    [Fact]
    public void Finds_programmes_by_id_and_by_name()
    {
        Channel one = Make("SE: SVT1 HD", "svt1.SE"), two = Make("SE: SVT2 FHD"), none = Make("CNN");
        var guide = Read(Xml, one, two, none);
        Assert.Equal("Nyheter & väder", guide.Now(one, Now)!.Title);
        Assert.Equal(0.5, guide.Now(one, Now)!.Fraction(Now));
        Assert.Equal(["Debatt"], guide.After(one, Now).Select(p => p.Title));
        Assert.Equal("Film", guide.Now(two, Now)!.Title);
        Assert.Empty(guide.For(none));
    }

    [Fact]
    public void Reads_packed_and_broken_guides_and_survives_saving()
    {
        var packed = new MemoryStream();
        using (var zip = new GZipStream(packed, CompressionMode.Compress, leaveOpen: true)) zip.Write(Encoding.UTF8.GetBytes(Xml));
        packed.Position = 0;
        var channel = Make("SVT1", "SVT1.se");
        var guide = Guide.Read(packed, [channel], Now);
        Assert.Equal(2, guide.For(channel).Count);
        Assert.Equal(2, Read(Xml[..Xml.IndexOf("channel=\"unknown\"")], channel).For(channel).Count);

        var saved = new MemoryStream();
        guide.Save(saved);
        Assert.Equal("Debatt", Guide.Load(new MemoryStream(saved.ToArray()))!.For(channel)[1].Title);
        Assert.Null(Guide.Load(new MemoryStream([1, 2, 3])));
    }

    [Fact]
    public void Builds_links_to_recordings()
    {
        var programme = new Programme(Now.AddHours(-2), Now.AddHours(-1), "Nyheter", "");
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var library = Library.Empty with { Login = new XtreamLogin("http://example.com", "u", "p", "ts"), ServerZone = zone };
        var panel = Make("SVT1", days: 3) with { RemoteId = "7" };
        Assert.Equal("http://example.com/timeshift/u/p/60/2026-12-20:17-30/7.ts", Catchup.Find(panel, programme, Now, library)!.Url);
        Assert.Null(Catchup.Find(panel with { ArchiveDays = 0 }, programme, Now, library));
        Assert.Null(Catchup.Find(panel, new Programme(Now.AddHours(1), Now.AddHours(2), "Later", ""), Now, library));
        Assert.Null(Catchup.Find(panel, new Programme(Now.AddDays(-5), Now.AddDays(-5).AddHours(1), "Old", ""), Now, library));

        var start = programme.Start.ToUnixTimeSeconds();
        var list = Make("SVT1", days: 2) with { CatchupType = "append", CatchupSource = "?utc=${start}&d={duration}" };
        Assert.Equal($"http://example.com/live/1?utc={start}&d=3600", Catchup.Find(list, programme, Now, Library.Empty)!.Url);
        Assert.Equal("http://example.com/r/20261220-1730.ts", Catchup.Find(list with { CatchupType = "default", CatchupSource = "http://example.com/r/{utc:Ymd-HM}.ts" }, programme, Now, Library.Empty)!.Url);
        Assert.Equal($"http://example.com/live/1?utc={start}&lutc={Now.ToUnixTimeSeconds()}", Catchup.Find(list with { CatchupType = "shift" }, programme, Now, Library.Empty)!.Url);
    }
}
