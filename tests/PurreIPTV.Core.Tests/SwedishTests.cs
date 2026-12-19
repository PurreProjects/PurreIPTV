using PurreIPTV.Core;

namespace PurreIPTV.Core.Tests;

public class SwedishTests
{
    [Theory]
    [InlineData("SE | Sport", true)]
    [InlineData("SE: SVT1 HD", true)]
    [InlineData("|SE| SVT1", true)]
    [InlineData("[SWE] Kanal 5", true)]
    [InlineData("EU | SE | Film", true)]
    [InlineData("##### SWEDEN #####", true)]
    [InlineData("Svenska kanaler", true)]
    [InlineData("🇸🇪 Nyheter", true)]
    [InlineData("SEE TV", false)]
    [InlineData("Se og Hør", false)]
    [InlineData("US | Sport", false)]
    [InlineData("SE7EN", false)]
    [InlineData("🇳🇴 Nyheter", false)]
    public void Recognises_swedish_names(string name, bool expected) => Assert.Equal(expected, Swedish.IsMarked(name));

    [Fact]
    public void Swedish_groups_come_first_and_the_rest_keeps_its_order()
    {
        Channel Make(string name, string group, string guide = "") => new(name, 0, name, group, "", "", guide);
        var sorted = Swedish.First([Make("CNN", "US"), Make("Eurosport", "Sport", "eurosport1.se"), Make("ESPN", "Sport"), Make("SVT1", "SE | Allmänt"), Make("TV4", "SE | Allmänt")]);
        Assert.Equal(["SVT1", "TV4", "Eurosport", "CNN", "ESPN"], sorted.Select(c => c.Name));
        Assert.Equal([1, 2, 3, 4, 5], sorted.Select(c => c.Number));
    }
}
