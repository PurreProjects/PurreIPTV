using System.Net;
using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class XtreamTests
{
    private const string Link = "http://example.com:8080/get.php?username=u%40x&password=p+1&type=m3u_plus&output=ts";

    /// <summary>Answers by the "action" in the link. The playlist itself is refused with 884.</summary>
    private sealed class Panel : HttpMessageHandler
    {
        public string Login = """{"user_info":{"auth":1,"status":"Active"},"server_info":{}}""";
        public bool HasApi = true;
        public string? Playlist, Broken;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var link = request.RequestUri!;
            (int, string) answer = (884, "");
            if (link.AbsolutePath == "/short") { request.RequestUri = new Uri(Link); }
            else if (link.AbsolutePath == "/get.php" && Playlist is not null) answer = (200, Playlist);
            else if (link.AbsolutePath == "/player_api.php" && HasApi)
            {
                var action = link.Query.Split("action=").ElementAtOrDefault(1)?.Split('&')[0] ?? "";
                answer = action == Broken ? (500, "") : (200, action switch
                {
                    "" => Login,
                    "get_live_categories" => """[{"category_id":"2","category_name":"Sport"},{"category_id":"1","category_name":"News"}]""",
                    "get_live_streams" => """[{"num":1,"name":"Nord News","stream_id":10,"stream_icon":null,"category_id":"1"},{"name":"Arena One","stream_id":"11","category_id":2},{"name":"No id"},null]""",
                    "get_vod_categories" => """[{"category_id":"5","category_name":"Drama"}]""",
                    "get_vod_streams" => """{"0":{"name":"EN - The Last Ferry (2024)","stream_id":20,"stream_icon":"http://example.com/p.jpg","category_id":"5","container_extension":"mkv"},"1":{"name":"Low Tide","stream_id":21,"category_id":"99","container_extension":"../x"}}""",
                    "get_series_categories" => "[]",
                    "get_series" => """[{"name":"Carousel","series_id":30,"cover":"http://example.com/c.jpg","plot":"A fair returns.","releaseDate":"2023-05-01","category_id":null}]""",
                    "get_series_info" => """{"info":{"plot":"Longer text."},"episodes":{"2":[{"id":"303","episode_num":1,"title":"Carousel - S02E01 - Home","container_extension":"mkv","season":2}],"1":[{"id":302,"episode_num":"2","title":"Carousel"},{"id":301,"episode_num":1,"title":"The Ticket"}]}}""",
                    "get_vod_info" => """{"info":{"plot":"One night."},"movie_data":{}}""",
                    _ => "false",
                });
            }
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)answer.Item1) { Content = new StringContent(answer.Item2), RequestMessage = request });
        }
    }

    private static async Task<Library> Load(Panel panel, string link = Link) =>
        PlaylistLoader.Read(await new PlaylistLoader(new HttpClient(panel)).FetchAsync(link), link);

    [Fact]
    public void Finds_the_login_in_a_link()
    {
        Assert.Equal(new XtreamLogin("http://example.com:8080", "u@x", "p 1", "ts"), XtreamLogin.FromLink(Link));
        Assert.Equal(new XtreamLogin("http://example.com", "u", "p", "m3u8"), XtreamLogin.FromLink("http://example.com/playlist/u/p/hls"));
        Assert.Equal(new XtreamLogin("http://example.com/tv", "u", "p", "m3u8"), XtreamLogin.FromLink("http://example.com/tv/get.php?username=u&password=p&output=m3u8"));
        Assert.Null(XtreamLogin.FromLink("http://example.com/list.m3u"));
        Assert.Null(XtreamLogin.FromLink("http://example.com/get.php?username=u"));
    }

    [Fact]
    public async Task Loads_everything_when_the_playlist_is_refused_with_884()
    {
        var library = await Load(new Panel());
        Assert.Equal([("Arena One", "Sport"), ("Nord News", "News")], library.Channels.Select(c => (c.Name, c.Group)));
        Assert.Equal("http://example.com:8080/live/u%40x/p%201/11.ts", library.Channels[0].Url);
        Assert.Equal([("The Last Ferry", "Drama"), ("Low Tide", "Other")], library.Films.Select(f => (f.Name, f.Group)));
        Assert.Equal("http://example.com:8080/movie/u%40x/p%201/20.mkv", library.Films[0].Film!.Url);
        Assert.Equal("http://example.com:8080/movie/u%40x/p%201/21.mp4", library.Films[1].Film!.Url);
        var series = Assert.Single(library.Series);
        Assert.Equal(("Carousel", "A fair returns."), (series.Name, series.Plot));
        Assert.Equal(2023, series.Year!.Value);
        Assert.Empty(library.Missing);
    }

    [Fact]
    public async Task Fetches_episodes_and_descriptions_on_request()
    {
        var panel = new Panel();
        var library = await Load(panel);
        var loader = new PlaylistLoader(new HttpClient(panel));
        await loader.LoadDetailsAsync(library.Series[0], library.Login!);
        Assert.Equal([(1, 1, "The Ticket"), (1, 2, ""), (2, 1, "Home")], library.Series[0].Episodes.Select(e => (e.Season, e.Number, e.Name)));
        Assert.Equal("http://example.com:8080/series/u%40x/p%201/303.mkv", library.Series[0].Episodes[2].Url);
        Assert.Equal("Longer text.", library.Series[0].Plot);
        await loader.LoadDetailsAsync(library.Films[0], library.Login!);
        Assert.Equal("One night.", library.Films[0].Plot);
    }

    [Fact]
    public async Task Follows_a_short_link_to_the_login() =>
        Assert.Equal(2, (await Load(new Panel(), "http://example.com/short")).Channels.Count);

    [Fact]
    public async Task Uses_the_playlist_when_there_is_no_player_interface() =>
        Assert.Single((await Load(new Panel { HasApi = false, Playlist = "#EXTM3U\n#EXTINF:-1,News\nhttp://example.com/1.ts" })).Channels);

    [Fact]
    public async Task One_broken_list_does_not_lose_the_rest()
    {
        var library = await Load(new Panel { Broken = "get_vod_streams" });
        Assert.Equal((2, 0, 1), (library.Channels.Count, library.Films.Count, library.Series.Count));
        Assert.Equal("films", Assert.Single(library.Missing));
    }

    [Theory]
    [InlineData("""{"user_info":{"auth":0}}""", "username or password")]
    [InlineData("""{"user_info":{"auth":1,"status":"Expired"}}""", "has ended")]
    [InlineData("<html>", "884")]
    public async Task Explains_what_is_wrong(string login, string expected)
    {
        var error = await Assert.ThrowsAsync<PlaylistException>(() => Load(new Panel { Login = login }));
        Assert.True(error.Message.Contains(expected));
        Assert.DoesNotContain("p+1", error.Message);
    }

    [Fact]
    public void Remembers_the_last_episode_of_a_series()
    {
        var state = new UserState();
        Episode Make(int n) => new("e" + n, "s", "Carousel", 1, n, "", "", "");
        state.SaveProgress(Make(1), 100, 1000, DateTimeOffset.UnixEpoch);
        state.Queue(Make(2), DateTimeOffset.UnixEpoch.AddHours(1));
        Assert.Equal(2, state.LastIn("s")!.Value.Value.Episode);
    }
}
