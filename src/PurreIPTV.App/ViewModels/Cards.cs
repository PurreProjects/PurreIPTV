using PurreIPTV.Core;

namespace PurreIPTV.App.ViewModels;

/// <summary>One film or series as a poster.</summary>
public sealed class Card(Title title, double fraction = 0, string left = "") : Observable
{
    /// <summary>On when a film database is set up, so missing posters can be looked up.</summary>
    public static bool CanFindPosters { get; set; }

    public Title Title { get; } = title;
    public double Fraction { get; } = fraction;
    public string Left { get; } = left;
    public string Name => Title.Name;
    public string Poster => !CanFindPosters ? Title.Poster
        : (Title.Poster.Length > 0 ? Title.Poster + "\n" : "") + $"tmdb:{(Title.IsSeries ? "tv" : "film")}|{Title.Year}|{Title.Name}";

    /// <summary>Such as "Swedish". Empty when nobody has said.</summary>
    public string Language => LanguageOf(Title);
    public string LanguageLine => Language.Length > 0 ? Language : "Language not marked";
    public string GroupLine => string.Join(", ", new[] { Title.Year?.ToString(), Title.Quality, Title.Group }.Where(x => !string.IsNullOrEmpty(x)));
    public string Spoken => $"{Name}, {LanguageLine}";

    public string Meta => string.Join(", ", new[]
    {
        Title.IsSeries ? "Series" : "Film",
        Title.Year?.ToString(),
        Title.Minutes is { } m ? m >= 60 ? $"{m / 60} h {m % 60} min" : $"{m} min" : null,
        !Title.IsSeries || Title.Episodes.Count == 0 ? null : Title.Episodes.Count == 1 ? "1 episode" : $"{Title.Episodes.Count} episodes",
        Title.Genre.Length > 0 ? Title.Genre : Title.Group,
        Title.Rating is { } r ? $"rated {r:0.0}" : null,
    }.Where(x => x is not null).Distinct());

    public static string LanguageOf(Title title) => title.Language.Length > 0 ? title.Language : title.SoundLanguage;

    public void Refresh() => Raise(nameof(Language), nameof(LanguageLine), nameof(Spoken), nameof(Meta));
}

public sealed record SeasonTab(int Number, bool IsCurrent)
{
    public string Label => $"Season {Number}";
}

public sealed record Hero(Card Card, string PlayLabel);
/// <param name="Key">Which group this is, such as "film:Drama". Empty for rows that aren't a group.</param>
public sealed record Shelf(string Name, IReadOnlyList<Card> Cards, bool IsWide = false, string Key = "");
/// <summary>One line of posters in a wall of posters.</summary>
public sealed record CardRow(IReadOnlyList<Card> Cards);
public sealed record Heading(string Text);
public sealed record Note(string Text);
/// <summary>The buttons for sorting and choosing a group.</summary>
public sealed record BrowseBar(string Sort, string Only);

public sealed record EpisodeRow(Episode Episode, double Fraction, string Poster = "", bool IsPlaying = false, bool IsWatched = false)
{
    public string Label => Episode.ShownName.Length > 0 ? $"{Episode.Number}. {Episode.ShownName}" : $"Episode {Episode.Number}";
    /// <summary>The poster of the series stands in for an episode without a picture.</summary>
    public string Picture => string.Join("\n", new[] { Episode.Picture, Poster }.Where(p => p.Length > 0));
    public string Plot => Episode.Plot;
    public string Length => Episode.Minutes is { } m ? $"{m} min" : "";
    public double Seen => IsWatched && Fraction == 0 ? 1 : Fraction;
    public string Mark => IsPlaying ? "Playing now" : IsWatched && Fraction == 0 ? "Watched" : "";
}

/// <summary>The same title in another language, group or quality.</summary>
public sealed record Version(Title Title, bool IsCurrent)
{
    public string Label => string.Join(", ", new[] { Card.LanguageOf(Title) is { Length: > 0 } l ? l : "Not marked", Title.Quality, Title.Group }.Where(x => x.Length > 0));
}
