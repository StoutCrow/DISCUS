namespace DiscusDesktop.Core;

public enum ReleaseKind
{
    Album,
    EP,
    Single,
    Live,
    Compilation,
}

/// <summary>Classifies music releases using release-type metadata when present, with a track-count / duration fallback.</summary>
public static class ReleaseClassifier
{
    public static ReleaseKind Classify(string? releaseType, int trackCount, TimeSpan totalDuration, string? title = null)
    {
        if (!string.IsNullOrWhiteSpace(releaseType))
        {
            var normalized = releaseType.Trim().ToLowerInvariant();
            if (normalized.Contains("live"))
                return ReleaseKind.Live;
            if (normalized.Contains("compilation"))
                return ReleaseKind.Compilation;
            if (ContainsWord(normalized, "ep"))
                return ReleaseKind.EP;
            if (normalized.Contains("single"))
                return ReleaseKind.Single;
            if (normalized.Contains("album"))
                return ReleaseKind.Album;
        }

        if (trackCount is >= 1 and <= 2)
            return ReleaseKind.Single;
        if (trackCount is >= 3 and <= 6)
            return ReleaseKind.EP;
        if (trackCount == 0 && totalDuration > TimeSpan.Zero && totalDuration < TimeSpan.FromMinutes(30))
            return ReleaseKind.EP;
        if (trackCount >= 7)
            return ReleaseKind.Album;

        return ReleaseKind.Album;
    }

    public static string Badge(ReleaseKind kind) => kind switch
    {
        ReleaseKind.EP => "EP",
        ReleaseKind.Single => "Single",
        ReleaseKind.Live => "Live",
        ReleaseKind.Compilation => "Compilation",
        _ => "",
    };

    public static bool MatchesFilter(ReleaseKind kind, string? filter) =>
        (filter ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "all" => true,
            "album" or "albums" => kind == ReleaseKind.Album,
            "ep" or "eps" => kind == ReleaseKind.EP,
            "single" or "singles" => kind == ReleaseKind.Single,
            "live" => kind == ReleaseKind.Live,
            "compilation" or "compilations" => kind == ReleaseKind.Compilation,
            _ => true,
        };

    private static bool ContainsWord(string text, string word)
    {
        var idx = 0;
        while ((idx = text.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
        {
            var beforeOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            var afterIdx = idx + word.Length;
            var afterOk = afterIdx == text.Length || !char.IsLetterOrDigit(text[afterIdx]);
            if (beforeOk && afterOk)
                return true;
            idx = afterIdx;
        }
        return false;
    }
}
