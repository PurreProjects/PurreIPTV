using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class LanguageTests
{
    [Theory]
    [InlineData("SE | Sport", "Swedish")]
    [InlineData("|SE| Film", "Swedish")]
    [InlineData("SWE Sport", "Swedish")]
    [InlineData("EU | SE | Film", "Swedish")]
    [InlineData("##### SWEDEN #####", "Swedish")]
    [InlineData("Svenska kanaler", "Swedish")]
    [InlineData("🇸🇪 Nyheter", "Swedish")]
    [InlineData("EN - Action", "English")]
    [InlineData("UK: Sky", "English")]
    [InlineData("VOD | EN | Drama", "English")]
    [InlineData("US SPORTS", "English")]
    [InlineData("🇬🇧 News", "English")]
    [InlineData("🇳🇴 Nyheter", "Norwegian")]
    [InlineData("EX-YU | Sport", "Ex-Yugoslavian")]
    [InlineData("AR | ENGLISH MOVIES", "Arabic")]
    [InlineData("IN CINEMA", "")]
    [InlineData("Action", "")]
    [InlineData("SEE TV", "")]
    public void Reads_the_language_of_a_group(string group, string expected) => Assert.Equal(expected, Languages.Of(group, ""));

    [Theory]
    [InlineData("EN - The Last Ferry", "English")]
    [InlineData("[SE] Saltvägen", "Swedish")]
    [InlineData("SE SVT1", "Swedish")]
    [InlineData("IT", "")]
    [InlineData("The English Patient", "")]
    [InlineData("Spider-Man", "")]
    [InlineData("US Marshals", "")]
    public void Reads_the_language_of_a_name(string name, string expected) => Assert.Equal(expected, Languages.Of("Drama", name));

    [Fact]
    public void The_group_wins_and_the_guide_id_comes_last()
    {
        Assert.Equal("German", Languages.Of("DE | Filme", "EN - Title", "x.se"));
        Assert.Equal("Swedish", Languages.Of("Sport", "Eurosport", "eurosport1.se"));
    }

    [Fact]
    public void Swedish_comes_first_then_english_and_the_rest_keeps_its_order()
    {
        M3uEntry Make(string name, string group) => new(name, $"http://example.com/live/u/p/{name}.ts", group);
        var library = LibraryBuilder.Build(new M3uPlaylist([Make("RTL", "DE | TV"), Make("CNN", "US | News"), Make("Other", "Mixed"), Make("SVT1", "SE | Allmänt"), Make("BBC", "UK | TV")], null, false, 0));
        Assert.Equal(["SVT1", "CNN", "BBC", "RTL", "Other"], library.Channels.Select(c => c.Name));
        Assert.Equal([1, 2, 3, 4, 5], library.Channels.Select(c => c.Number));
    }
}
