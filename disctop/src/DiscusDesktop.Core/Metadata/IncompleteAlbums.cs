using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>One track from an official release tracklist (e.g. MusicBrainz).</summary>
public sealed record OfficialTrack(int Disc, int Number, string Title, TimeSpan? Duration);

/// <summary>One official track paired with whether the library already owns a matching song.</summary>
public sealed record AlbumTrackItem(OfficialTrack Official, bool Have, Track? OwnedTrack = null)
{
    public string Status => Have ? "Have" : "Missing";
}

/// <summary>Comparison between an album's owned tracks and its official release tracklist.</summary>
public sealed record AlbumCompletionReport(
    string Album,
    string Artist,
    int OwnedCount,
    int TotalCount,
    bool IsComplete,
    IReadOnlyList<AlbumTrackItem> Items)
{
    public int MissingCount => Math.Max(0, TotalCount - OwnedCount);

    public string Summary => TotalCount == 0
        ? "No official tracklist found"
        : IsComplete
            ? $"All {TotalCount} tracks owned"
            : $"{OwnedCount} of {TotalCount} tracks owned \u00B7 {MissingCount} missing";
}

/// <summary>Compares owned album tracks against an official release tracklist and guides users to high-quality replacements.</summary>
public static partial class IncompleteAlbums
{
    /// <summary>Matches <paramref name="owned"/> tracks against <paramref name="official"/> tracks in Disc then Number order.</summary>
    public static AlbumCompletionReport Compare(
        string album,
        string artist,
        IReadOnlyList<Track> owned,
        IReadOnlyList<OfficialTrack> official)
    {
        var orderedOfficial = official
            .OrderBy(t => t.Disc)
            .ThenBy(t => t.Number)
            .ToList();

        var ownedNorms = owned.Select(t => NormalizeTitle(t.Title)).ToArray();
        var usedOwned = new bool[owned.Count];
        var matched = new Track?[orderedOfficial.Count];

        // Pass 1: exact normalized title match so unambiguous hits are claimed first.
        for (var i = 0; i < orderedOfficial.Count; i++)
        {
            var target = NormalizeTitle(orderedOfficial[i].Title);
            if (target.Length == 0)
                continue;

            for (var j = 0; j < owned.Count; j++)
            {
                if (usedOwned[j])
                    continue;
                if (ownedNorms[j] == target)
                {
                    usedOwned[j] = true;
                    matched[i] = owned[j];
                    break;
                }
            }
        }

        // Pass 2: fuzzy title match for remaining tracks (minor punctuation/typo/subtitle differences).
        for (var i = 0; i < orderedOfficial.Count; i++)
        {
            if (matched[i] is not null)
                continue;

            var target = NormalizeTitle(orderedOfficial[i].Title);
            if (target.Length == 0)
                continue;

            var bestIdx = -1;
            var bestScore = int.MaxValue;
            for (var j = 0; j < owned.Count; j++)
            {
                if (usedOwned[j])
                    continue;
                if (IsFuzzyMatch(target, ownedNorms[j], out var distance) && distance < bestScore)
                {
                    bestScore = distance;
                    bestIdx = j;
                }
            }

            if (bestIdx >= 0)
            {
                usedOwned[bestIdx] = true;
                matched[i] = owned[bestIdx];
            }
        }

        var items = new List<AlbumTrackItem>(orderedOfficial.Count);
        for (var i = 0; i < orderedOfficial.Count; i++)
            items.Add(new AlbumTrackItem(orderedOfficial[i], matched[i] is not null, matched[i]));

        var ownedCount = items.Count(i => i.Have);
        var totalCount = items.Count;
        return new AlbumCompletionReport(
            album,
            artist,
            ownedCount,
            totalCount,
            IsComplete: totalCount > 0 && ownedCount == totalCount,
            Items: items);
    }

    /// <summary>Converts a MusicBrainz <see cref="Pressing"/> into ordered <see cref="OfficialTrack"/> entries.</summary>
    public static IReadOnlyList<OfficialTrack> FromPressing(Pressing pressing)
    {
        var result = new List<OfficialTrack>(pressing.Songs.Count);
        var currentDisc = -1;
        var trackNum = 0;

        foreach (var song in pressing.Songs)
        {
            var disc = Math.Max(1, song.Side + 1);
            if (disc != currentDisc)
            {
                currentDisc = disc;
                trackNum = 1;
            }
            else
            {
                trackNum++;
            }

            TimeSpan? duration = song.Seconds > 0 ? TimeSpan.FromSeconds(song.Seconds) : null;
            result.Add(new OfficialTrack(disc, trackNum, song.Title, duration));
        }

        return result;
    }

    /// <summary>Normalizes a track title for comparison by stripping edition/featuring noise, folding diacritics, and keeping letters/digits.</summary>
    public static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return "";

        var cleaned = SongInfoClient.CleanTitle(title);
        cleaned = TitleNoise().Replace(cleaned, " ");
        cleaned = TrailingEdition().Replace(cleaned, "");
        cleaned = cleaned.Replace("&", " and ");

        var decomposed = cleaned.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.Length > 0 ? sb.ToString() : title.Trim().ToLowerInvariant();
    }

    /// <summary>Guidance on where to obtain missing tracks in lossless or highest-available quality.</summary>
    public static string HighQualitySourcesGuide(bool hasGetMusic = false)
    {
        var lines = new List<string>
        {
            "Where to find missing tracks in highest quality (lossless FLAC / ALAC / WAV):",
            "",
            "\u2022 Qobuz \u2014 DRM-free 16-bit/44.1 kHz CD-quality and up to 24-bit/192 kHz Hi-Res FLAC downloads.",
            "\u2022 Tidal \u2014 Lossless FLAC and HiRes FLAC catalog.",
            "\u2022 Bandcamp \u2014 Artist-direct lossless FLAC, ALAC, WAV, and AIFF downloads.",
            "\u2022 7digital \u2014 DRM-free 16-bit and 24-bit FLAC digital store.",
            "\u2022 CD rip \u2014 Rip the physical CD to FLAC with Exact Audio Copy or dBpoweramp (AccurateRip verified).",
        };

        if (hasGetMusic)
            lines.Add("\u2022 Get music \u2014 Installed in Disctop; use \"Fetch missing...\" to search directly.");
        else
            lines.Add("\u2022 Get music \u2014 If you install the Get music add-on, Disctop can also search directly from here.");

        return string.Join(Environment.NewLine, lines);
    }

    private static bool IsFuzzyMatch(string a, string b, out int distance)
    {
        distance = int.MaxValue;
        if (a.Length == 0 || b.Length == 0)
            return false;
        if (a == b)
        {
            distance = 0;
            return true;
        }

        var minLen = Math.Min(a.Length, b.Length);
        if (minLen < 5)
            return false;

        var maxAllowed = minLen >= 10 ? 2 : 1;
        if (Math.Abs(a.Length - b.Length) > maxAllowed)
            return false;

        distance = Levenshtein(a, b, maxAllowed);
        return distance <= maxAllowed;
    }

    private static int Levenshtein(string a, string b, int maxAllowed)
    {
        var n = a.Length;
        var m = b.Length;
        var prev = new int[m + 1];
        var curr = new int[m + 1];

        for (var j = 0; j <= m; j++)
            prev[j] = j;

        for (var i = 1; i <= n; i++)
        {
            curr[0] = i;
            var rowMin = curr[0];
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(prev[j] + 1, curr[j - 1] + 1),
                    prev[j - 1] + cost);
                if (curr[j] < rowMin)
                    rowMin = curr[j];
            }

            if (rowMin > maxAllowed)
                return maxAllowed + 1;

            (prev, curr) = (curr, prev);
        }

        return prev[m];
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*\b(feat\.?|ft\.?|featuring|with|explicit|clean|bonus(\s+track)?|album\s+version|single\s+version|radio\s+edit|deluxe|mono|stereo|remaster(ed)?(\s+\d{4})?)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex TitleNoise();

    [GeneratedRegex(@"\s+-\s+(remaster(ed)?(\s+\d{4})?|bonus\s+track|explicit|clean|mono|stereo|radio\s+edit).*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingEdition();
}
