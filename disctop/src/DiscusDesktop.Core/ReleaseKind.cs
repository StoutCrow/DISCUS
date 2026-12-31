namespace DiscusDesktop.Core;

public enum ReleaseKind
{
    Album,
    EP,
    Single,
    Live,
    Compilation,
    Soundtrack,
    Remix,
    Demo,
    Mixtape,
    Unknown, // nothing says what it is
}

/// <summary>What sort of release something is, how that is written, and the filters. The rules are in <see cref="ReleaseLabels"/>.</summary>
public static class ReleaseClassifier
{
    /// <param name="trackCount">Songs on the whole release, not how many of them are in the library; 0 when not known.</param>
    public static ReleaseKind Classify(string? releaseType, int trackCount, TimeSpan totalDuration, string? title = null) =>
        ReleaseLabels.Release(title, releaseType, trackCount, totalDuration).Kind;

    public static string Badge(ReleaseKind kind) => kind switch
    {
        ReleaseKind.EP => "EP",
        ReleaseKind.Single => "Single",
        ReleaseKind.Live => "Live",
        ReleaseKind.Compilation => "Compilation",
        ReleaseKind.Soundtrack => "Soundtrack",
        ReleaseKind.Remix => "Remix",
        ReleaseKind.Demo => "Demo",
        ReleaseKind.Mixtape => "Mixtape",
        ReleaseKind.Album => "Album",
        _ => "",
    };

    public static bool MatchesFilter(ReleaseKind kind, string? filter) =>
        (filter ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "all" => true,
            "album" or "albums" => kind is not (ReleaseKind.EP or ReleaseKind.Single), // live albums, soundtracks and what nothing is known of too
            "ep" or "eps" => kind == ReleaseKind.EP,
            "single" or "singles" => kind == ReleaseKind.Single,
            "live" => kind == ReleaseKind.Live,
            "compilation" or "compilations" => kind == ReleaseKind.Compilation,
            _ => true,
        };
}
