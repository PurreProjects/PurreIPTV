using System.Globalization;
using System.Text.Json;

namespace PurreIPTV.Core;

/// <summary>Looks up posters and facts at The Movie Database, with the user's own free key.</summary>
public sealed class FilmDatabase(HttpClient http, string key)
{
    private const string Api = "https://api.themoviedb.org/3/", Images = "https://image.tmdb.org/t/p/w500";

    public async Task<string?> PosterAsync(bool isSeries, string name, int? year, CancellationToken cancel = default)
    {
        using var found = await SearchAsync(isSeries, name, year, cancel);
        return Best(found, isSeries, name) is { } hit && Text(hit, "poster_path") is { Length: > 1 } path ? Images + path : null;
    }

    /// <summary>Fills in only what the provider left out.</summary>
    public async Task FillAsync(Title title, CancellationToken cancel = default)
    {
        using var found = await SearchAsync(title.IsSeries, title.Name, title.Year, cancel);
        if (Best(found, title.IsSeries, title.Name) is not { } hit || Text(hit, "id") is not { Length: > 0 } id) return;
        title.DatabaseId = id;
        using var answer = await GetAsync($"{(title.IsSeries ? "tv" : "movie")}/{id}?append_to_response=credits,videos", cancel);
        if (answer is null) return;
        var root = answer.RootElement;
        if (title.Plot.Length == 0) title.Plot = Text(root, "overview");
        if (title.Rating is null && double.TryParse(Text(root, "vote_average"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rating) && rating > 0) title.Rating = rating;
        if (title.Genre.Length == 0) title.Genre = string.Join(", ", List(root, "genres").Select(g => Text(g, "name")).Take(3));
        if (title.Minutes is null && int.TryParse(Text(root, "runtime"), out var minutes) && minutes > 0) title.Minutes = minutes;
        if (root.TryGetProperty("credits", out var credits))
        {
            if (title.Cast.Length == 0) title.Cast = string.Join(", ", List(credits, "cast").Select(c => Text(c, "name")).Take(5));
            if (title.Director.Length == 0) title.Director = string.Join(", ", List(credits, "crew").Where(c => Text(c, "job") == "Director").Select(c => Text(c, "name")).Take(2));
        }
        if (title.Trailer.Length == 0 && root.TryGetProperty("videos", out var videos))
            title.Trailer = List(videos, "results").Where(v => Text(v, "site") == "YouTube" && Text(v, "type") == "Trailer").Select(v => Xtream.YouTubeId(Text(v, "key"))).FirstOrDefault() ?? "";
    }

    /// <summary>Adds names, pictures and descriptions to the episodes of one season, where they are missing.</summary>
    public async Task FillSeasonAsync(Title title, int season, CancellationToken cancel = default)
    {
        if (title.DatabaseId is null)
        {
            using var found = await SearchAsync(true, title.Name, title.Year, cancel);
            if (Best(found, true, title.Name) is not { } hit || Text(hit, "id") is not { Length: > 0 } id) return;
            title.DatabaseId = id;
        }
        using var answer = await GetAsync($"tv/{title.DatabaseId}/season/{season}", cancel);
        if (answer is null) return;
        foreach (var item in List(answer.RootElement, "episodes"))
        {
            if (!int.TryParse(Text(item, "episode_number"), out var number) || title.Episodes.FirstOrDefault(e => e.Season == season && e.Number == number) is not { } episode) continue;
            if (episode.FoundName.Length == 0) episode.FoundName = Text(item, "name");
            if (episode.Plot.Length == 0) episode.Plot = Text(item, "overview");
            if (episode.Picture.Length == 0 && Text(item, "still_path") is { Length: > 1 } path) episode.Picture = Images + path;
            if (episode.Minutes is null && int.TryParse(Text(item, "runtime"), out var minutes) && minutes > 0) episode.Minutes = minutes;
        }
    }

    private Task<JsonDocument?> SearchAsync(bool isSeries, string name, int? year, CancellationToken cancel) => GetAsync(
        $"search/{(isSeries ? "tv" : "movie")}?query={Uri.EscapeDataString(Quality.Split(name).Name)}" + (year is null ? "" : isSeries ? $"&first_air_date_year={year}" : $"&year={year}"), cancel);

    /// <summary>The exact name wins. Otherwise the first answer, which is the best known one.</summary>
    private static JsonElement? Best(JsonDocument? found, bool isSeries, string name)
    {
        if (found is null) return null;
        var hits = List(found.RootElement, "results").ToList();
        if (hits.Count == 0) return null;
        var field = isSeries ? "name" : "title";
        var exact = hits.FindIndex(h => Text(h, field).Equals(name, StringComparison.OrdinalIgnoreCase) || Text(h, "original_" + field).Equals(name, StringComparison.OrdinalIgnoreCase));
        return hits[Math.Max(exact, 0)];
    }

    private async Task<JsonDocument?> GetAsync(string path, CancellationToken cancel)
    {
        try
        {
            // TMDB hands out a short key and a long token. Either works.
            var isToken = key.Contains('.');
            using var request = new HttpRequestMessage(HttpMethod.Get, Api + path + (isToken ? "" : (path.Contains('?') ? "&" : "?") + "api_key=" + Uri.EscapeDataString(key)));
            if (isToken) request.Headers.Authorization = new("Bearer", key);
            using var response = await http.SendAsync(request, cancel);
            return response.IsSuccessStatusCode ? JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel)) : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException || e is TaskCanceledException && !cancel.IsCancellationRequested) { return null; }
    }

    private static IEnumerable<JsonElement> List(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
        ? v.ValueKind switch { JsonValueKind.String => v.GetString()!, JsonValueKind.Number => v.GetRawText(), _ => "" } : "";
}
