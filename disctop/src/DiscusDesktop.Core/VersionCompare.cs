using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

public enum VersionKind
{
    Original,
    Remaster,
    Live,
    VinylRip,
    Acoustic,
    Demo,
    Deluxe,
    Alternate,
}

public sealed record SongVersion(
    Track Track,
    VersionKind Kind,
    string Label,
    double? Lufs,
    double? Peak,
    double? GainDb,
    string HeadroomSummary);

/// <summary>Groups alternate masters/versions of a song, ranks original/earliest masters, and computes level-matched A/B headroom.</summary>
public static partial class VersionCompare
{
    [GeneratedRegex(@"\s*[\(\[](?:[^)\]]*(?:remaster|reissue|anniversary|deluxe|expanded|bonus|live|vinyl|rip|needledrop|acoustic|demo|mono|stereo|mix|edit|version|edition)[^)\]]*)[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex BracketVersionTag();

    [GeneratedRegex(@"\s+-\s+(?:\d{4}\s+)?(?:remaster(?:ed)?|reissue|live(?:\s+at\s+.*)?|vinyl\s+rip|acoustic|demo|deluxe(?:\s+edition)?|mono|stereo\s+mix|radio\s+edit).*$", RegexOptions.IgnoreCase)]
    private static partial Regex DashVersionTag();

    /// <summary>Normalizes a track title by stripping version/remaster/live qualifiers and folding for grouping.</summary>
    public static string NormalizeBaseTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return "";
        var stripped = BracketVersionTag().Replace(title, "");
        stripped = DashVersionTag().Replace(stripped, "");
        var folded = UnifiedLibrary.Fold(stripped);
        return folded.Length > 0 ? folded : UnifiedLibrary.Fold(title);
    }

    public static VersionKind Classify(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (ContainsAny($"{track.Title} {track.Album} {track.PlaybackUri}", "vinyl rip", "needledrop", "lp rip"))
            return VersionKind.VinylRip;
        // the same words the labels go by, so "Demon Days" is no demo
        var labels = ReleaseLabels.Versions(track.Title).Concat(ReleaseLabels.Release(track.Album).Labels).ToHashSet();
        return labels.Contains("Live") ? VersionKind.Live
            : labels.Contains("Acoustic") ? VersionKind.Acoustic
            : labels.Contains("Demo") ? VersionKind.Demo
            : labels.Contains("Remaster") || labels.Contains("Reissue") || labels.Contains("Anniversary") ? VersionKind.Remaster
            : labels.Contains("Deluxe") || labels.Contains("Expanded") || labels.Contains("Special edition") ? VersionKind.Deluxe
            : labels.Overlaps(["Remix", "Radio edit", "Single version", "Extended", "Mono", "Alternate version", "Re-recorded", "Sped up", "Slowed", "Lo-fi", "Instrumental", "Karaoke", "Cover"]) ? VersionKind.Alternate
            : VersionKind.Original;
    }

    public static string KindLabel(VersionKind kind) => kind switch
    {
        VersionKind.Original => "Original",
        VersionKind.Remaster => "Remaster",
        VersionKind.Live => "Live",
        VersionKind.VinylRip => "Vinyl Rip",
        VersionKind.Acoustic => "Acoustic",
        VersionKind.Demo => "Demo",
        VersionKind.Deluxe => "Deluxe",
        VersionKind.Alternate => "Alternate",
        _ => "Original",
    };

    /// <summary>Lower score means closer to the original/earliest release master.</summary>
    public static int MasterPriorityScore(Track track)
    {
        var kind = Classify(track);
        return kind switch
        {
            VersionKind.Original => 0,
            VersionKind.Deluxe => 1,
            VersionKind.VinylRip => 2,
            VersionKind.Remaster => 3,
            VersionKind.Alternate => 4,
            VersionKind.Acoustic => 5,
            VersionKind.Demo => 6,
            VersionKind.Live => 7,
            _ => 4,
        };
    }

    /// <summary>Orders two versions so the original/earliest release master comes first.</summary>
    public static int CompareMasterOrder(Track a, Track b)
    {
        var kindCmp = MasterPriorityScore(a).CompareTo(MasterPriorityScore(b));
        if (kindCmp != 0)
            return kindCmp;
        var yearA = a.Year > 0 ? a.Year : int.MaxValue;
        var yearB = b.Year > 0 ? b.Year : int.MaxValue;
        var yearCmp = yearA.CompareTo(yearB);
        if (yearCmp != 0)
            return yearCmp;
        return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns the preferred original/earliest master between two copies of a song.</summary>
    public static Track PreferOriginalMaster(Track a, Track b) => CompareMasterOrder(a, b) <= 0 ? a : b;

    /// <summary>Finds all versions/masters of <paramref name="target"/> in <paramref name="library"/> (always including <paramref name="target"/>), ordered original-first.</summary>
    public static IReadOnlyList<Track> GroupVersions(Track target, IEnumerable<Track> library)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(library);

        var targetArtist = UnifiedLibrary.Fold(UnifiedLibrary.Known(target.Artist));
        var targetTitle = NormalizeBaseTitle(target.Title);

        var matches = new List<Track> { target };
        var seen = new HashSet<string>(StringComparer.Ordinal) { UnifiedLibrary.DedupeKey(target) + "|" + target.Source + "|" + target.Id };

        foreach (var candidate in library)
        {
            if (ReferenceEquals(candidate, target))
                continue;
            var key = UnifiedLibrary.DedupeKey(candidate) + "|" + candidate.Source + "|" + candidate.Id;
            if (!seen.Add(key))
                continue;

            var artist = UnifiedLibrary.Fold(UnifiedLibrary.Known(candidate.Artist));
            if (targetArtist.Length > 0 && artist.Length > 0 && artist != targetArtist)
                continue;

            if (NormalizeBaseTitle(candidate.Title) == targetTitle)
                matches.Add(candidate);
        }

        matches.Sort(CompareMasterOrder);
        return matches;
    }

    public static (double? Lufs, double? Peak, double? GainDb) MetricsOf(Track track, Loudness? measured)
    {
        var lufs = measured?.Lufs
            ?? (Finite(track.Gain?.TrackGain) is { } tg ? Levelling.Reference - tg
                : Finite(track.Gain?.AlbumGain) is { } ag ? Levelling.Reference - ag : (double?)null);
        var peak = Finite(measured?.Peak) ?? Finite(track.Gain?.TrackPeak) ?? Finite(track.Gain?.AlbumPeak);
        var gainDb = lufs is { } l ? Levelling.Reference - l : (Finite(track.Gain?.TrackGain) ?? Finite(track.Gain?.AlbumGain));
        return (lufs, peak, gainDb);
    }

    public static float LevelMatchedGain(Track track, Loudness? measured) =>
        Levelling.Track(track, measured, Levelling.UnknownDb);

    public static double? PeakDbfs(double? peak) =>
        peak is > 0 and var p && double.IsFinite(p) ? 20.0 * Math.Log10(p) : null;

    public static SongVersion Describe(Track track, Loudness? measured)
    {
        var kind = Classify(track);
        var (lufs, peak, gainDb) = MetricsOf(track, measured);
        var yearPart = track.Year > 0 ? $" · {track.Year}" : "";
        var fmtPart = !string.IsNullOrWhiteSpace(track.Format) ? $" · {track.Format}" : "";
        var lufsPart = lufs is { } l ? $" · {l:0.0} LUFS" : "";
        var label = $"{KindLabel(kind)}{yearPart}{fmtPart}{lufsPart} — {track.Title}";

        var peakDb = PeakDbfs(peak);
        var headroom = (lufs, peakDb) switch
        {
            ({ } lu, { } pk) => $"{lu:0.0} LUFS · Peak {pk:0.0} dBFS · Headroom {-pk:0.0} dB",
            ({ } lu, null) => $"{lu:0.0} LUFS · Peak unknown",
            (null, { } pk) => $"Loudness unmeasured · Peak {pk:0.0} dBFS",
            _ => "Loudness and peak not yet measured",
        };
        return new SongVersion(track, kind, label, lufs, peak, gainDb, headroom);
    }

    public static string CompareSummary(SongVersion a, SongVersion b)
    {
        var parts = new List<string>();
        if (a.Lufs is { } la && b.Lufs is { } lb)
        {
            var diff = lb - la;
            if (Math.Abs(diff) < 0.2)
                parts.Add("Loudness is nearly identical");
            else if (diff > 0)
                parts.Add($"B is {diff:+0.0;-0.0} dB louder than A (level-matched on preview)");
            else
                parts.Add($"A is {-diff:+0.0;-0.0} dB louder than B (level-matched on preview)");
        }
        else
        {
            parts.Add("Measure loudness for full LUFS comparison");
        }

        if (PeakDbfs(a.Peak) is { } pa && PeakDbfs(b.Peak) is { } pb)
        {
            var headroomDiff = (-pa) - (-pb);
            if (Math.Abs(headroomDiff) >= 0.2)
                parts.Add(headroomDiff > 0
                    ? $"A has +{headroomDiff:0.0} dB more peak headroom"
                    : $"B has +{-headroomDiff:0.0} dB more peak headroom");
            else
                parts.Add("Similar peak headroom");
        }
        return string.Join(" · ", parts);
    }

    private static double? Finite(double? v) => v is { } d && double.IsFinite(d) ? d : null;

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
            if (haystack.Contains(n, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
