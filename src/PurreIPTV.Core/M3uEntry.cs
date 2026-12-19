namespace PurreIPTV.Core;

/// <summary>One stream exactly as the playlist describes it.</summary>
public sealed record M3uEntry(
    string Title,
    string Url,
    string Group = "",
    string Logo = "",
    string TvgId = "",
    double DurationSeconds = -1,
    string? UserAgent = null,
    string? Referrer = null,
    string CatchupType = "",
    string CatchupSource = "",
    int CatchupDays = 0);

public sealed record M3uPlaylist(
    IReadOnlyList<M3uEntry> Entries,
    string? GuideUrl,
    bool IsSingleStream,
    int SkippedCount);
