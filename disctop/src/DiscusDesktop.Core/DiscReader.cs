using System.Security.Cryptography;
using System.Text;

namespace DiscusDesktop.Core;

/// <summary>One audio track entry from a CD Table of Contents.</summary>
public sealed record CdTrackEntry(int Number, int StartLba, int LengthSectors, TimeSpan Duration);

/// <summary>Table of Contents for an audio CD.</summary>
public sealed record CdToc(int FirstTrack, int LastTrack, int LeadOutLba, IReadOnlyList<CdTrackEntry> Tracks);

/// <summary>CD TOC helpers and MusicBrainz DiscID calculation.</summary>
public static class DiscReader
{
    public const int PregapSectors = 150;
    public const int SectorsPerSecond = 75;
    public const int RawSectorBytes = 2352;

    /// <summary>Converts a CD sector count (75 sectors/second) to a <see cref="TimeSpan"/>.</summary>
    public static TimeSpan DurationFromSectors(int sectors) =>
        sectors > 0 ? TimeSpan.FromSeconds(sectors / (double)SectorsPerSecond) : TimeSpan.Zero;

    /// <summary>
    /// Computes the exact MusicBrainz DiscID for a CD TOC:
    /// SHA-1 of uppercase hex firstTrack(2) + lastTrack(2) + leadOutOffset(8) + 99 * trackOffset(8)
    /// (with +150 pregap offset on active tracks and lead-out), encoded as MusicBrainz URL-safe Base64.
    /// </summary>
    public static string ComputeMusicBrainzDiscId(CdToc toc)
    {
        ArgumentNullException.ThrowIfNull(toc);
        if (toc.FirstTrack is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(toc), "FirstTrack must be between 1 and 99.");
        if (toc.LastTrack < toc.FirstTrack || toc.LastTrack > 99)
            throw new ArgumentOutOfRangeException(nameof(toc), "LastTrack must be between FirstTrack and 99.");

        var offsets = new Dictionary<int, int>(toc.Tracks.Count);
        foreach (var track in toc.Tracks)
            offsets[track.Number] = track.StartLba;

        var sb = new StringBuilder(804);
        sb.Append(toc.FirstTrack.ToString("X2"));
        sb.Append(toc.LastTrack.ToString("X2"));
        sb.Append((toc.LeadOutLba + PregapSectors).ToString("X8"));

        for (var trackNum = 1; trackNum <= 99; trackNum++)
        {
            var offset = offsets.TryGetValue(trackNum, out var startLba) ? startLba + PregapSectors : 0;
            sb.Append(offset.ToString("X8"));
        }

        var hash = SHA1.HashData(Encoding.ASCII.GetBytes(sb.ToString()));
        return Convert.ToBase64String(hash)
            .Replace('+', '.')
            .Replace('/', '_')
            .Replace('=', '-');
    }
}
