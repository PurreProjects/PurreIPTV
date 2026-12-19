using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text;

namespace PurreIPTV.Smoke;

/// <summary>A pretend IPTV provider on this computer. All names are invented.</summary>
internal sealed class TestServer : IDisposable
{
    public const string Password = "hunter2";
    public const string Link = $"http://localhost:8123/get.php?username=test&password={Password}&type=m3u_plus";
    /// <summary>This customer may not download the playlist: the server answers 884, as many do.</summary>
    public const string BlockedLink = $"http://localhost:8123/get.php?username=panel&password={Password}&type=m3u_plus";

    /// <summary>How often the app has asked for the whole playlist.</summary>
    public int Downloads;

    private readonly HttpListener listener = new() { Prefixes = { "http://localhost:8123/" } };
    private readonly byte[] video = MakeVideo(seconds: 60);

    public TestServer()
    {
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try { var context = await listener.GetContextAsync(); _ = Task.Run(() => Answer(context)); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            }
        });
    }

    public void Dispose() => listener.Close();

    private void Answer(HttpListenerContext context)
    {
        var (request, response) = (context.Request, context.Response);
        try
        {
            var path = request.Url!.AbsolutePath;
            var isPanel = request.QueryString["username"] == "panel";
            if (path == "/get.php" && isPanel) { response.StatusCode = 884; response.Close(); return; }
            if (path == "/player_api.php")
            {
                if (isPanel) Send(response, Encoding.UTF8.GetBytes(PanelAnswer(request.QueryString["action"])));
                else { response.StatusCode = 404; response.Close(); }
                return;
            }
            if (path == "/get.php") { Interlocked.Increment(ref Downloads); Send(response, Encoding.UTF8.GetBytes(Playlist())); return; }
            if (path.StartsWith("/img/")) { Send(response, MakePoster(int.Parse(Path.GetFileNameWithoutExtension(path)))); return; }
            if (path.Contains("missing")) { response.StatusCode = 404; response.Close(); return; }

            response.AddHeader("Accept-Ranges", "bytes");
            long from = 0;
            if (request.Headers["Range"] is { } range)
            {
                from = long.Parse(range["bytes=".Length..].Split('-')[0]);
                response.StatusCode = 206;
                response.AddHeader("Content-Range", $"bytes {from}-{video.Length - 1}/{video.Length}");
            }
            response.ContentLength64 = video.Length - from;
            if (request.HttpMethod != "HEAD") response.OutputStream.Write(video, (int)from, video.Length - (int)from);
            response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or InvalidOperationException) { /* The player hung up. */ }
    }

    private static void Send(HttpListenerResponse response, byte[] data)
    {
        response.ContentLength64 = data.Length;
        response.OutputStream.Write(data);
        response.Close();
    }

    private static string PanelAnswer(string? action) => action switch
    {
        null => """{"user_info":{"auth":1,"status":"Active"},"server_info":{}}""",
        "get_live_categories" => """[{"category_id":"1","category_name":"News"}]""",
        "get_live_streams" => """[{"name":"Panel News","stream_id":1,"stream_icon":"http://localhost:8123/img/901.png","category_id":"1"}]""",
        "get_vod_categories" => """[{"category_id":"2","category_name":"Adventure"}]""",
        "get_vod_streams" => """[{"name":"Salt Road (2024)","stream_id":2,"stream_icon":"http://localhost:8123/img/902.png","category_id":"2","container_extension":"avi"}]""",
        "get_series_categories" => """[{"category_id":"3","category_name":"Mystery"}]""",
        "get_series" => """[{"name":"Lantern Street","series_id":3,"cover":"http://localhost:8123/img/903.png","category_id":"3","plot":"Every house on the street keeps one light on, and nobody will say why."}]""",
        "get_series_info" => """{"episodes":{"1":[{"id":"31","episode_num":1,"title":"Lantern Street - S01E01 - The First Light","container_extension":"avi","season":1},{"id":"32","episode_num":2,"title":"Lantern Street - S01E02 - Number Nine","container_extension":"avi","season":1}]}}""",
        "get_vod_info" => """{"info":{"plot":"Two drivers, one truck and a desert that moves at night."}}""",
        _ => "[]",
    };

    private static string Playlist()
    {
        var text = new StringBuilder("#EXTM3U\n");
        var id = 0;
        void Add(string title, string group, string kind, string ending, bool picture = true)
        {
            id++;
            var logo = picture ? $"http://localhost:8123/img/{id}.png" : "";
            text.Append($"#EXTINF:-1 tvg-id=\"\" tvg-logo=\"{logo}\" group-title=\"{group}\",{title}\n");
            text.Append($"http://localhost:8123/{kind}/test/{Password}/{id}{ending}\n");
        }
        foreach (var (name, group) in new[] { ("Nord News", "News"), ("Nord Weather", "News"), ("Arena One", "Sport"), ("Arena Two", "Sport"), ("Kino Klassik", "Film"), ("Wild Earth", "Nature"), ("Pixel Kids", "Kids"), ("Loop Music", "Music"), ("Loop Jazz", "Music") })
            Add(name, group, "live", ".ts", picture: id % 3 == 1);
        Add("Off Air", "News", "live", "-missing.ts", picture: false);
        for (var i = 1; i <= 300; i++) Add($"Regional {i}", "Regional", "live", ".ts", picture: false);
        Add("Berg TV", "DE | TV", "live", ".ts", picture: false);
        Add("Der Letzte Zug (2021)", "DE | Filme", "movie", ".avi", picture: false);
        Add("SE: Kanal Norr", "SE | Allmänt", "live", ".ts", picture: false);
        foreach (var name in new[] { "The Last Ferry (2024)", "Harbour Lights (2023)", "Red Summit (2025)", "Glasshouse (2024)", "Low Tide (2021)", "Winter Road (2022)", "A Film With a Surprisingly Long Title (2020)", "Quiet Harbour (2019)", "Northbound (2018)", "Salt (2017)" })
            Add(name, "Drama", "movie", ".avi", picture: id % 4 != 0);
        foreach (var name in new[] { "Night Train (2022)", "The Map Maker (2021)", "Cold Harvest (2020)", "Blue Hour (2019)" }) Add(name, "Thriller", "movie", ".avi");
        foreach (var show in new[] { "Carousel", "Paper Kites", "Signal Lost", "Ninth Floor" })
            for (var season = 1; season <= 2; season++)
                for (var episode = 1; episode <= 6; episode++)
                    Add($"{show} S{season:00}E{episode:00}", "Series", "series", ".avi");
        return text.ToString();
    }

    private static byte[] MakePoster(int seed)
    {
        var random = new Random(seed);
        using var bitmap = new Bitmap(400, 600);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color Pick(int low, int high) => Color.FromArgb(random.Next(low, high), random.Next(low, high), random.Next(low, high));
        using var sky = new LinearGradientBrush(new Rectangle(0, 0, 400, 600), Pick(20, 130), Pick(130, 250), 90f);
        g.FillRectangle(sky, 0, 0, 400, 600);
        using var sun = new SolidBrush(Pick(200, 255));
        g.FillEllipse(sun, random.Next(60, 240), random.Next(120, 240), 130, 130);
        foreach (var top in new[] { 330, 420 })
        {
            using var hill = new SolidBrush(Pick(10, 110));
            g.FillClosedCurve(hill, [new Point(-60, 660), new Point(-40, top + 60), new Point(random.Next(60, 180), top), new Point(random.Next(220, 340), top + 70), new Point(460, top + 20), new Point(460, 660)]);
        }
        using var data = new MemoryStream();
        bitmap.Save(data, ImageFormat.Png);
        return data.ToArray();
    }

    /// <summary>An uncompressed AVI: an orange ball moving over a blue field.</summary>
    private static byte[] MakeVideo(int seconds)
    {
        const int width = 320, height = 180, rate = 5, frameSize = width * height * 3;
        var frames = seconds * rate;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Tag(string tag) => w.Write(Encoding.ASCII.GetBytes(tag));
        Tag("RIFF"); w.Write(4 + 200 + 12 + frames * (8 + frameSize) + 8 + frames * 16); Tag("AVI ");
        Tag("LIST"); w.Write(192); Tag("hdrl");
        Tag("avih"); w.Write(56);
        foreach (var v in new[] { 1000000 / rate, frameSize * rate, 0, 0x10, frames, 0, 1, frameSize, width, height, 0, 0, 0, 0 }) w.Write(v);
        Tag("LIST"); w.Write(116); Tag("strl");
        Tag("strh"); w.Write(56); Tag("vids"); w.Write(0);
        foreach (var v in new[] { 0, 0, 0, 1, rate, 0, frames, frameSize, -1, 0 }) w.Write(v);
        w.Write((short)0); w.Write((short)0); w.Write((short)width); w.Write((short)height);
        Tag("strf"); w.Write(40); w.Write(40); w.Write(width); w.Write(height); w.Write((short)1); w.Write((short)24);
        foreach (var v in new[] { 0, frameSize, 0, 0, 0, 0 }) w.Write(v);
        Tag("LIST"); w.Write(4 + frames * (8 + frameSize)); Tag("movi");
        var frame = new byte[frameSize];
        for (var f = 0; f < frames; f++)
        {
            var (cx, cy) = (40 + f * 7 % 240, 90 + (int)(40 * Math.Sin(f / 4.0)));
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var ball = (x - cx) * (x - cx) + (y - cy) * (y - cy) < 900;
                    var i = (y * width + x) * 3;
                    (frame[i], frame[i + 1], frame[i + 2]) = ball ? ((byte)40, (byte)140, (byte)250) : ((byte)200, (byte)110, (byte)40);
                }
            Tag("00db"); w.Write(frameSize); w.Write(frame);
        }
        Tag("idx1"); w.Write(frames * 16);
        for (var f = 0; f < frames; f++) { Tag("00db"); w.Write(0x10); w.Write(4 + f * (8 + frameSize)); w.Write(frameSize); }
        return stream.ToArray();
    }
}
