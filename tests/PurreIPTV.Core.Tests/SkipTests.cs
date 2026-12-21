using System.Net;
using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class CreditsTests
{
    private const double Hour = 2700;

    [Fact]
    public void Credits_come_from_chapters()
    {
        Chapter[] chapters = [new("Scene 1", 0, 100), new("Opening Credits", 100, 75), new("Scene 2", 175, 2300), new("End credits", 2475, 225)];
        Assert.True(SkipPoints.IsCredits(2480, Hour, 0, chapters));
        Assert.True(!SkipPoints.IsCredits(2400, Hour, 0, chapters));
    }

    [Fact]
    public void The_next_episode_is_offered_at_the_end_or_where_you_moved_on_before()
    {
        Assert.True(SkipPoints.IsCredits(Hour - 39, Hour, 0, []));
        Assert.True(!SkipPoints.IsCredits(Hour - 90, Hour, 0, []));
        Assert.True(SkipPoints.IsCredits(Hour - 90, Hour, 95, []));
    }

    private sealed class FakeDatabase : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath.Contains("/season/2")
                    ? """{"episodes":[{"episode_number":1,"name":"Home","overview":"Back again.","still_path":"/s.jpg","runtime":48},{"episode_number":9,"name":"Unknown"}]}"""
                    : """{"results":[{"id":5,"name":"Carousel"}]}"""),
            });
    }

    [Fact]
    public async Task Fills_in_the_episodes_of_a_season()
    {
        Episode Make(int season, string name) => new($"{season}", "s", "Carousel", season, 1, name, "", "");
        var title = new Title("s", MediaKind.Series, "Carousel", null, "", "", null, [Make(1, ""), Make(2, "")]);
        await new FilmDatabase(new HttpClient(new FakeDatabase()), "key").FillSeasonAsync(title, 2);
        Assert.Equal(("Home", "Back again.", "https://image.tmdb.org/t/p/w500/s.jpg"), (title.Episodes[1].ShownName, title.Episodes[1].Plot, title.Episodes[1].Picture));
        Assert.Equal("", title.Episodes[0].ShownName);
    }
}
