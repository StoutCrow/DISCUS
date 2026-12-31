using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>A song as printed on a disc. <see cref="Seconds"/> is 0 when nobody wrote its length down; sides count from 0.</summary>
public sealed record PressedSong(string Title, string Artist, double Seconds, string? Mbid, int Side);

/// <summary>One release of an album. <see cref="SidesKnown"/> is false for a record or tape whose track numbers have no letters.</summary>
public sealed record Pressing(string ReleaseId, IReadOnlyList<PressedSong> Songs, bool SidesKnown);

/// <summary>One track returned by a MusicBrainz DiscID lookup.</summary>
public sealed record DiscLookupTrack(int Number, string Title, string? Artist, TimeSpan? Length);

/// <summary>Release metadata returned by a MusicBrainz DiscID lookup.</summary>
public sealed record DiscLookupResult(
    string DiscId,
    string ReleaseId,
    string Title,
    string Artist,
    int? Year,
    IReadOnlyList<DiscLookupTrack> Tracks);

public sealed partial class SongInfoClient
{
    /// <summary>Looks up release title, artist, year, and track titles on MusicBrainz by DiscID.</summary>
    public async Task<DiscLookupResult?> LookupByDiscIdAsync(string discId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(discId))
            return null;
        if (await MbAsync($"discid/{Esc(discId)}?inc=recordings+artists&fmt=json", ct) is not { } root)
            return null;

        var release = Items(root, "releases")
            .Where(r => Str(r, "id") is not null)
            .OrderByDescending(r => Str(r, "status") == "Official")
            .ThenBy(r => Str(r, "date") is { Length: > 0 } d ? d : "9999", StringComparer.Ordinal)
            .FirstOrDefault();
        if (release.ValueKind != JsonValueKind.Object)
            return null;

        var mediaList = Items(release, "media").ToList();
        var medium = mediaList.FirstOrDefault(m => Items(m, "discs").Any(d => Str(d, "id") == discId));
        if (medium.ValueKind != JsonValueKind.Object)
            medium = mediaList.FirstOrDefault(m => Items(m, "tracks").Any());
        if (medium.ValueKind != JsonValueKind.Object)
            return null;

        var tracks = Items(medium, "tracks").Select((t, i) =>
        {
            t.TryGetProperty("recording", out var recording);
            var hasRecording = recording.ValueKind == JsonValueKind.Object;
            var number = Num(t, "position") is { } pos ? (int)pos
                : int.TryParse(Str(t, "number"), out var parsed) ? parsed : i + 1;
            var title = Str(t, "title") ?? (hasRecording ? Str(recording, "title") : null) ?? $"Track {i + 1}";
            var artist = ArtistCredit(t) ?? (hasRecording ? ArtistCredit(recording) : null);
            var lengthMs = Num(t, "length") ?? (hasRecording ? Num(recording, "length") : null);
            return new DiscLookupTrack(number, title, artist, lengthMs is > 0 ? TimeSpan.FromMilliseconds(lengthMs.Value) : null);
        }).ToList();

        var date = Str(release, "date");
        int? year = date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), out var y) ? y : null;

        return new DiscLookupResult(
            discId,
            Str(release, "id")!,
            Str(release, "title") ?? "",
            ArtistCredit(release) ?? "",
            year,
            tracks);
    }

    /// <summary>The songs and sides of a disc: of its own release when the id is known, else of the release that fits best.
    /// Null when MusicBrainz has none.</summary>
    public async Task<Pressing?> PressingAsync(OwnedDisc disc, int songs, CancellationToken ct = default)
    {
        if (disc.ReleaseId is { Length: > 0 } known && await PressingAsync(known, disc, ct) is { } exact)
            return exact;

        var first = ArtistAlbums.FirstArtist(disc.Artist);
        var query = $"release:\"{Lucene(ArtistAlbums.BareTitle(disc.Album))}\"" + (first.Length > 0 ? $" AND artist:\"{Lucene(first)}\"" : "");
        if (await MbAsync($"release?query={Esc(query)}&limit=100&fmt=json", ct) is not { } found)
            return null;
        var title = ArtistAlbums.TitleKey(disc.Album);
        var names = new[] { ArtistAlbums.Key(disc.Artist), ArtistAlbums.Key(first) };
        var best = Items(found, "releases")
            .Where(r => Str(r, "id") is not null && ArtistAlbums.TitleKey(Str(r, "title") ?? "") == title
                && (first.Length == 0 || names.Contains(ArtistAlbums.Key(ArtistCredit(r) ?? ""))
                    || Items(r, "artist-credit").Any(a => Str(a, "name") is { } n && names.Contains(ArtistAlbums.Key(n))))
                && Items(r, "media").Any() && Items(r, "media").All(m => FormatOf(Str(m, "format")) == disc.Format))
            .OrderByDescending(r => Str(r, "status") == "Official")
            .ThenBy(r => songs > 0 ? Math.Abs((Num(r, "track-count") ?? 0) - songs) : 0)
            .ThenBy(r => Str(r, "date") is { Length: > 0 } d ? d : "9999", StringComparer.Ordinal)
            .FirstOrDefault();
        return best.ValueKind == JsonValueKind.Object ? await PressingAsync(Str(best, "id")!, disc, ct) : null;
    }

    private async Task<Pressing?> PressingAsync(string releaseId, OwnedDisc disc, CancellationToken ct)
    {
        if (await MbAsync($"release/{Esc(releaseId)}?inc=recordings+artist-credits&fmt=json", ct) is not { } release)
            return null;
        // a box may hold a CD beside the record; a medium that does not say what it is stays in
        var media = Items(release, "media").Where(m => FormatOf(Str(m, "format")) is not { } f || f == disc.Format).ToList();
        var tracks = media.SelectMany((m, i) => Items(m, "tracks").Select(t => (Track: t, Medium: i,
            Letter: SideLetter().Match(Str(t, "number") ?? "").Value.ToUpperInvariant()))).ToList();
        if (tracks.Count == 0)
            return null;
        var lettered = disc.Format != "cd" && tracks.All(t => t.Letter.Length > 0);
        var sides = tracks.Select(t => lettered ? (t.Medium, t.Letter) : disc.Format == "cd" ? (t.Medium, "") : (0, "")).ToList();
        var order = sides.Distinct().ToList();
        return new Pressing(releaseId, tracks.Select((t, i) =>
        {
            t.Track.TryGetProperty("recording", out var recording);
            var has = recording.ValueKind == JsonValueKind.Object;
            return new PressedSong(Str(t.Track, "title") ?? (has ? Str(recording, "title") : null) ?? $"Song {i + 1}",
                ArtistCredit(t.Track) ?? (has ? ArtistCredit(recording) : null) ?? "",
                (Num(t.Track, "length") ?? (has ? Num(recording, "length") : null) ?? 0) / 1000,
                has ? Str(recording, "id") : null, order.IndexOf(sides[i]));
        }).ToList(), lettered || disc.Format == "cd");
    }

    // "A1", "B", "AA2"; not the "Side" of a number written out
    [GeneratedRegex(@"^[A-Za-z]{1,2}(?=\d|$|[-. ])")]
    private static partial Regex SideLetter();
}
