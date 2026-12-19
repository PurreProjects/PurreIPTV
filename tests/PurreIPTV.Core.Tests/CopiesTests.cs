using System.Net;
using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class CopiesTests
{
    private static Library Build(params (string Name, string Group, string File)[] entries) => LibraryBuilder.Build(new M3uPlaylist(
        entries.Select(e => new M3uEntry(e.Name, "http://example.com/" + e.File, e.Group)).ToList(), null, false, 0));

    [Theory]
    [InlineData("SVT1 FHD", "SVT1", "FHD")]
    [InlineData("SE: SVT1 (4K) HEVC", "SE: SVT1", "4K HEVC")]
    [InlineData("TV4 ᴴᴰ", "TV4", "HD")]
    [InlineData("HDTV", "HDTV", "")]
    [InlineData("HD", "HD", "")]
    public void Splits_the_quality_from_the_name(string name, string rest, string label) => Assert.Equal((rest, label), Quality.Split(name));

    [Fact]
    public void Joins_one_channel_in_several_qualities()
    {
        var library = Build(("SE: SVT1 4K", "SE | TV", "live/1.ts"), ("SE: SVT1 HD", "SE | TV", "live/2.ts"), ("SVT1 FHD", "SE | Sport", "live/3.ts"), ("News HD", "A", "live/4.ts"), ("News", "B", "live/5.ts"));
        var svt = library.Channels[0];
        Assert.Equal(("SE: SVT1", "SE | TV", 3), (svt.Name, svt.Group, svt.Variants.Count));
        Assert.Equal(["FHD", "HD", "4K"], svt.Variants.Select(v => v.Quality));
        Assert.Equal("http://example.com/live/3.ts", svt.Url);
        Assert.True(svt.Includes(svt.Variants[2].Id));
        Assert.Equal(3, library.Channels.Count);
    }

    [Fact]
    public void Links_versions_and_marks_copies_in_the_same_language()
    {
        var library = Build(("Suits (2011)", "EN | Drama", "movie/1.mkv"), ("Suits 4K", "EN | 4K", "movie/2.mkv"), ("Suits", "SE | Drama", "movie/3.mkv"), ("Suits", "Mixed", "movie/4.mkv"), ("Salt", "EN | Drama", "movie/5.mkv"));
        var suits = library.Films.Where(f => f.Name.StartsWith("Suits")).ToList();
        Assert.Equal([4, 4, 4, 4], suits.Select(s => s.Versions.Count));
        Assert.Equal(["Swedish", "English", "English", ""], suits.Select(s => s.Language));
        Assert.Equal([false, false, true, false], suits.Select(s => s.IsCopy));
    }

    [Fact]
    public void Different_years_are_different_films()
    {
        var library = Build(("Dune (1984)", "EN", "movie/1.mkv"), ("Dune (2021)", "EN", "movie/2.mkv"));
        Assert.Equal([0, 0], library.Films.Select(f => f.Versions.Count));
    }

    [Theory]
    [InlineData("NETFLIX SE", "Suits", "Swedish")]
    [InlineData("Drama", "Suits [SWE SUB]", "Swedish")]
    [InlineData("Drama", "Suits SWE", "Swedish")]
    [InlineData("Drama", "Suits", "")]
    [InlineData("Drama", "SUITS", "")]
    public void Reads_more_kinds_of_labels(string group, string name, string expected) => Assert.Equal(expected, Languages.Of(group, name));

    [Theory]
    [InlineData("swe", "Swedish")]
    [InlineData("en", "English")]
    [InlineData("und", "")]
    [InlineData("", "")]
    public void Reads_the_language_of_the_sound(string code, string expected) => Assert.Equal(expected, Languages.OfSound(code));

    [Fact]
    public void Groups_can_be_hidden_and_moved()
    {
        var state = new UserState { HiddenGroups = ["live:B"], GroupOrder = ["live:D", "film:A"] };
        Assert.Equal(["D", "A", "C"], state.Arrange("live:", ["A", "B", "C", "D"]));
    }

    private sealed class FakeDatabase : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath.Contains("/search/")
                    ? """{"results":[{"id":1,"title":"Salt Lake","poster_path":"/a.jpg"},{"id":2,"title":"Salt","poster_path":"/b.jpg"}]}"""
                    : """{"overview":"A spy.","vote_average":6.4,"runtime":100,"genres":[{"name":"Action"}],"credits":{"cast":[{"name":"A B"}],"crew":[{"job":"Director","name":"C D"}]},"videos":{"results":[{"site":"YouTube","type":"Trailer","key":"abcdefghijk"}]}}"""),
            });
    }

    [Fact]
    public async Task Fills_in_what_is_missing_from_the_film_database()
    {
        var database = new FilmDatabase(new HttpClient(new FakeDatabase()), "key");
        Assert.Equal("https://image.tmdb.org/t/p/w500/b.jpg", await database.PosterAsync(false, "Salt", 2010));
        var film = new Title("1", MediaKind.Film, "Salt", 2010, "Action", "", null, []) { Genre = "Thriller" };
        await database.FillAsync(film);
        Assert.Equal(("A spy.", "Thriller", "A B", "C D", "abcdefghijk"), (film.Plot, film.Genre, film.Cast, film.Director, film.Trailer));
        Assert.Equal(100, film.Minutes!.Value);
    }
}
