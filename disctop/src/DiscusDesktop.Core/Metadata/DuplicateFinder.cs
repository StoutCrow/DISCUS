using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>Local copies of the same song, ranked from highest quality to lowest.</summary>
public sealed record DuplicateGroup(string Key, Track Best, IReadOnlyList<Track> LowerCopies);

/// <summary>Finds duplicate or lower-quality local tracks that share the same artist, title, and (when known) duration.</summary>
public static partial class DuplicateFinder
{
    private const double MaxDurationDiffSeconds = 4.0;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>Groups local <see cref="Track"/>s by normalized <c>artist|title</c> and duration within 4s when known,
    /// ranking each copy by quality score (lossless format &gt; higher bitrate &gt; larger file size).</summary>
    public static IReadOnlyList<DuplicateGroup> Find(IEnumerable<Track> tracks)
    {
        var byKey = new Dictionary<string, List<Track>>(StringComparer.Ordinal);
        foreach (var track in tracks)
        {
            if (track.Source != TrackSource.Local)
                continue;
            var artist = Normalize(track.Artist);
            var title = Normalize(track.Title);
            if (artist.Length == 0 || title.Length == 0)
                continue;
            var key = $"{artist}|{title}";
            if (!byKey.TryGetValue(key, out var list))
                byKey[key] = list = [];
            list.Add(track);
        }

        var groups = new List<DuplicateGroup>();
        foreach (var (key, bucket) in byKey)
        {
            if (bucket.Count < 2)
                continue;

            var ranked = bucket
                .OrderByDescending(t => IsLossless(t))
                .ThenByDescending(BitrateKbps)
                .ThenByDescending(t => t.Size)
                .ThenBy(t => t.PlaybackUri, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var clusters = new List<List<Track>>();
            foreach (var track in ranked)
            {
                var joined = false;
                foreach (var cluster in clusters)
                {
                    if (DurationMatches(cluster[0].Duration, track.Duration))
                    {
                        cluster.Add(track);
                        joined = true;
                        break;
                    }
                }
                if (!joined)
                    clusters.Add([track]);
            }

            foreach (var cluster in clusters)
            {
                if (cluster.Count > 1)
                    groups.Add(new DuplicateGroup(key, cluster[0], cluster.Skip(1).ToList()));
            }
        }

        return groups
            .OrderBy(g => g.Best.Artist, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Best.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsLossless(Track track)
    {
        if (!string.IsNullOrWhiteSpace(track.Format))
        {
            var token = track.Format.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            if (token.Equals("FLAC", StringComparison.OrdinalIgnoreCase)
                || token.Equals("ALAC", StringComparison.OrdinalIgnoreCase)
                || token.Equals("WAV", StringComparison.OrdinalIgnoreCase)
                || token.Equals("AIFF", StringComparison.OrdinalIgnoreCase)
                || token.Equals("AIF", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        var ext = Path.GetExtension(track.PlaybackUri);
        return ext.Equals(".flac", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".alac", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".wav", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".aiff", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".aif", StringComparison.OrdinalIgnoreCase);
    }

    public static int BitrateKbps(Track track)
    {
        if (string.IsNullOrWhiteSpace(track.Format))
            return 0;
        var parts = track.Format.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[^1], out var kbps) ? kbps : 0;
    }

    private static bool DurationMatches(TimeSpan a, TimeSpan b) =>
        a <= TimeSpan.Zero || b <= TimeSpan.Zero || Math.Abs((a - b).TotalSeconds) <= MaxDurationDiffSeconds;

    private static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : Whitespace().Replace(value.Trim(), " ").ToLowerInvariant();
}
