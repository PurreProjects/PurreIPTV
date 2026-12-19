using System.Net;
using System.Text;
using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class PlaylistTests
{
    private static M3uPlaylist Parse(string text, string? from = null) =>
        M3uParser.Parse(new StringReader(text), from is null ? null : new Uri(from));

    private static M3uEntry Entry(string title, string url, string group = "", double duration = -1) =>
        new(title, url, group, DurationSeconds: duration);

    [Fact]
    public void Reads_attributes_title_and_guide()
    {
        var list = Parse("\uFEFF#EXTM3U url-tvg=\"https://example.com/guide.xml\"\r\n" +
            "#EXTINF:-1 tvg-id=\"news1\" tvg-logo=\"https://example.com/a,b.png\" group-title=\"News, World\",News One, HD\r\n" +
            "https://example.com/live/1.ts\r\n");
        var entry = Assert.Single(list.Entries);
        Assert.Equal("News One, HD", entry.Title);
        Assert.Equal("News, World", entry.Group);
        Assert.Equal("https://example.com/a,b.png", entry.Logo);
        Assert.Equal("news1", entry.TvgId);
        Assert.Equal("https://example.com/guide.xml", list.GuideUrl);
    }

    [Fact]
    public void Survives_broken_lines()
    {
        var list = Parse("#EXTINF:-1 group-title=\"Broken,Still Here\nhttp://example.com/1\n" +
            "#EXTINF:garbage\nnot a link\n#EXTINF:-1,Fine\n\nhttp://example.com/2\nhttp://example.com/no-info.mp4");
        Assert.Equal(["Still Here", "Fine", "no-info"], list.Entries.Select(e => e.Title));
        Assert.Equal(1, list.SkippedCount);
    }

    [Fact]
    public void Group_and_headers_on_their_own_lines_apply_to_one_entry_only()
    {
        var list = Parse("#EXTINF:-1,A\n#EXTGRP:Sport\n#EXTVLCOPT:http-user-agent=Box/1\n#EXTVLCOPT:http-referrer=https://example.com\nhttp://example.com/1\n#EXTINF:-1,B\nhttp://example.com/2");
        Assert.Equal(("Sport", "Box/1", "https://example.com"), (list.Entries[0].Group, list.Entries[0].UserAgent, list.Entries[0].Referrer));
        Assert.Equal(("", null), (list.Entries[1].Group, list.Entries[1].UserAgent));
    }

    [Fact]
    public void Playlist_from_the_internet_cannot_open_local_files()
    {
        var text = "#EXTINF:-1,A\nfile:///C:/secret.mp4\n#EXTINF:-1,B\nclip.mp4";
        var entry = Assert.Single(Parse(text, "https://example.com/lists/all.m3u").Entries);
        Assert.Equal("https://example.com/lists/clip.mp4", entry.Url);
    }

    [Theory]
    [InlineData("#EXT-X-TARGETDURATION:6")]
    [InlineData("#EXT-X-STREAM-INF:BANDWIDTH=1000")]
    public void Recognises_a_single_video_stream(string tag) =>
        Assert.True(Parse($"#EXTM3U\n{tag}\nsegment1.ts", "https://example.com/live.m3u8").IsSingleStream);

    [Theory]
    [InlineData("News One", "http://example.com/live/u/p/1.ts", "", MediaKind.Live)]
    [InlineData("News One", "http://example.com/u/p/1", "", MediaKind.Live)]
    [InlineData("Film Channel", "http://example.com/u/p/2.m3u8", "Movies HD", MediaKind.Live)]
    [InlineData("The Last Ferry", "http://example.com/movie/u/p/3.mkv", "", MediaKind.Film)]
    [InlineData("The Last Ferry", "http://example.com/files/ferry.mp4?x=1", "", MediaKind.Film)]
    [InlineData("The Last Ferry", "http://example.com/watch/3", "VOD | Drama", MediaKind.Film)]
    [InlineData("Carousel S01E05", "http://example.com/files/c5.mp4", "", MediaKind.Series)]
    [InlineData("Carousel", "http://example.com/series/u/p/9.mkv", "", MediaKind.Series)]
    public void Sorts_streams_into_the_right_side(string title, string url, string group, MediaKind expected) =>
        Assert.Equal(expected, LibraryBuilder.Classify(Entry(title, url, group)));

    [Theory]
    [InlineData("EN - Carousel (2023) S01 E05 - The Ticket", "Carousel", 2023, 1, 5, "The Ticket")]
    [InlineData("Carousel.S02E10", "Carousel", null, 2, 10, "")]
    [InlineData("Carousel 1x05", "Carousel", null, 1, 5, "")]
    [InlineData("[SE] The Last Ferry (2024)", "The Last Ferry", 2024, null, null, "")]
    [InlineData("1917 (2019)", "1917", 2019, null, null, "")]
    [InlineData("(2019)", "(2019)", 2019, null, null, "")]
    public void Splits_titles(string title, string name, int? year, int? season, int? episode, string episodeName) =>
        Assert.Equal(new ParsedTitle(name, year, season, episode, episodeName), TitleParser.Parse(title));

    [Fact]
    public void Groups_episodes_into_one_series_in_order()
    {
        var library = LibraryBuilder.Build(new M3uPlaylist([
            Entry("Carousel S02E01", "http://example.com/series/u/p/3.mkv", "Crime"),
            Entry("Carousel S01E02", "http://example.com/series/u/p/2.mkv", "Crime"),
            Entry("Carousel S01E01", "http://example.com/series/u/p/1.mkv", "Crime"),
            Entry("Low Tide", "http://example.com/movie/u/p/4.mkv", "Mystery"),
            Entry("News One", "http://example.com/live/u/p/5.ts"),
            Entry("News One", "http://example.com/live/u/p/5.ts"),
        ], null, false, 0));
        var series = Assert.Single(library.Series);
        Assert.Equal([(1, 1), (1, 2), (2, 1)], series.Episodes.Select(e => (e.Season, e.Number)));
        Assert.Single(library.Films);
        Assert.Equal("Other", Assert.Single(library.Channels).Group);
    }

    [Fact]
    public void Ids_survive_a_changed_login()
    {
        string Id(string login) => LibraryBuilder.Build(new M3uPlaylist(
            [Entry("News One", $"http://example.com/live/{login}/5.ts")], null, false, 0)).Channels[0].Id;
        Assert.Equal(Id("old/one"), Id("new/two"));
    }

    [Fact]
    public void Progress_is_kept_until_nearly_finished()
    {
        var state = new UserState();
        var film = new FilmStream("a", "A", "", "");
        state.SaveProgress(film, 5, 1000, DateTimeOffset.UnixEpoch);
        Assert.Empty(state.Progress);
        state.SaveProgress(film, 500, 1000, DateTimeOffset.UnixEpoch);
        Assert.Equal(0.5, state.Progress["a"].Fraction);
        state.SaveProgress(film, 960, 1000, DateTimeOffset.UnixEpoch);
        Assert.Empty(state.Progress);
    }

    [Fact]
    public void State_is_saved_and_a_damaged_file_is_set_aside()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(folder, "state.json");
        var store = new UserStateStore(path);
        store.Save(new UserState { Volume = 35, Favourites = ["x"] });
        Assert.Equal((35, true), (store.Load().Volume, store.Load().Favourites.Contains("x")));
        File.WriteAllText(path, "{ broken");
        Assert.Equal(80, store.Load().Volume);
        Assert.True(File.Exists(path + ".damaged"));
        Directory.Delete(folder, true);
    }

    private sealed class FakeServer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    [Fact]
    public async Task Loads_from_a_link()
    {
        const string link = "https://example.com/get.php?username=u&password=p";
        var loader = new PlaylistLoader(new HttpClient(new FakeServer(HttpStatusCode.OK, "#EXTM3U\n#EXTINF:-1,News\nhttp://example.com/1.ts")));
        Assert.Single(PlaylistLoader.Read(await loader.FetchAsync(link), link).Channels);
    }

    [Fact]
    public async Task Errors_never_repeat_the_link()
    {
        const string link = "https://example.com/get.php?username=u&password=hunter2";
        var loader = new PlaylistLoader(new HttpClient(new FakeServer(HttpStatusCode.Forbidden, "")));
        var error = await Assert.ThrowsAsync<PlaylistException>(() => loader.FetchAsync(link));
        Assert.DoesNotContain("hunter2", error.Message);
        Assert.Throws<PlaylistException>(() => { PlaylistLoader.Read(Encoding.UTF8.GetBytes("<html>"), link); });
    }
}
