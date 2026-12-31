using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

// Liner notes: MusicBrainz (the release, its label and credits), the Cover Art Archive (back cover and booklet) and
// Wikipedia by way of Wikidata (the album's story). Only the artist and album names go out, then the public ids that
// came back for them. Nothing here is ever written to a music file.
public sealed partial class SongInfoClient
{
    private const int MostInner = 3;

    /// <summary>The notes of an album, or null when MusicBrainz has no release with exactly this artist and name.
    /// <paramref name="songs"/> and <paramref name="year"/> only choose between editions. Throws when a service could
    /// not be asked, so a half answer is never taken for the whole one.</summary>
    public async Task<LinerNotes?> LinerAsync(string artist, string album, int songs, int year, CancellationToken ct = default)
    {
        var bare = ArtistAlbums.BareTitle(album);
        var first = ArtistAlbums.FirstArtist(artist);
        var query = $"release:\"{Lucene(bare)}\" AND artist:\"{Lucene(first)}\"";
        if (await MbAsync($"release?query={Esc(query)}&limit=50&fmt=json", ct) is not { } found)
            return null;

        var title = ArtistAlbums.TitleKey(album);
        var names = new[] { ArtistAlbums.Key(artist), ArtistAlbums.Key(first) };
        var best = Items(found, "releases")
            .Where(r => Str(r, "id") is not null && ArtistAlbums.TitleKey(Str(r, "title") ?? "") == title
                && (Items(r, "artist-credit").Any(a => Str(a, "name") is { } n && names.Contains(ArtistAlbums.Key(n)))
                    || names.Contains(ArtistAlbums.Key(ArtistCredit(r) ?? ""))))
            .OrderByDescending(r => Inside(r, "release-group", "primary-type") is { } t && t.GetString() == "Album")
            .ThenBy(r => Inside(r, "release-group") is { } g && Items(g, "secondary-types").Any())
            .ThenByDescending(r => Str(r, "status") == "Official")
            .ThenBy(r => songs <= (Num(r, "track-count") ?? 0) ? 0 : 1)
            .ThenBy(r => Math.Abs((Num(r, "track-count") ?? 0) - songs))
            .ThenBy(r => year > 0 && Str(r, "date")?.StartsWith(year.ToString(), StringComparison.Ordinal) == true ? 0 : 1)
            .ThenBy(r => Str(r, "date") is { Length: > 0 } d ? d : "9999", StringComparer.Ordinal)
            .FirstOrDefault();
        if (best.ValueKind != JsonValueKind.Object)
            return null;

        var id = Str(best, "id")!;
        var url = $"release/{Esc(id)}?inc=recordings+artist-credits+labels+release-groups+artist-rels+recording-level-rels+work-rels+work-level-rels&fmt=json";
        if (await MbAsync(url, ct) is not { } release)
            return null;

        var notes = new LinerNotes
        {
            Url = "https://musicbrainz.org/release/" + id,
            Edition = string.Join(", ", new[] { Str(release, "date"), Country(Str(release, "country")),
                Items(release, "media").Select(m => Str(m, "format")).FirstOrDefault(f => f is not null), Str(release, "disambiguation") }
                .Where(s => !string.IsNullOrEmpty(s))),
            Labels = Items(release, "label-info")
                .Select(l => string.Join(" ", new[] { Inside(l, "label", "name")?.GetString(), Str(l, "catalog-number") }.Where(s => !string.IsNullOrEmpty(s))))
                .Where(s => s.Length > 0).Distinct().ToList(),
            Credits = LinerCredits.Group(CreditsOf(release), TrackCount(release)),
        };

        var groupId = Inside(release, "release-group", "id")?.GetString();
        if (Inside(release, "release-group", "first-release-date")?.GetString() is { Length: > 0 } released)
            notes.FirstReleased = released;
        await AddImagesAsync(notes, id, release, groupId, ct);
        if (groupId is not null)
            await AddStoryAsync(notes, groupId, ct);
        return notes;
    }

    private static int TrackCount(JsonElement release) => Items(release, "media").Sum(m => Items(m, "tracks").Count());

    /// <summary>Every artist relation of the release, its recordings and their works; track 0 is the whole album.</summary>
    private static IEnumerable<(string Role, string Name, int Track)> CreditsOf(JsonElement release)
    {
        foreach (var rel in Items(release, "relations"))
            if (LinerRole(rel) is { } c)
                yield return (c.Role, c.Name, 0);
        var number = 0;
        foreach (var track in Items(release, "media").SelectMany(m => Items(m, "tracks")))
        {
            number++;
            if (!track.TryGetProperty("recording", out var recording))
                continue;
            foreach (var rel in Items(recording, "relations"))
            {
                if (LinerRole(rel) is { } c)
                    yield return (c.Role, c.Name, number);
                if (rel.TryGetProperty("work", out var work))
                    foreach (var w in Items(work, "relations"))
                        if (LinerRole(w) is { } wc)
                            yield return (wc.Role, wc.Name, number);
            }
        }
    }

    // not AddCredit: that list is what Album info saves into the files
    private static (string Role, string Name)? LinerRole(JsonElement rel)
    {
        if (!rel.TryGetProperty("artist", out var artist) || Str(artist, "name") is not { } name)
            return null;
        var detail = string.Join(", ", Items(rel, "attributes").Select(a => a.GetString()));
        var role = Str(rel, "type") switch
        {
            "composer" or "writer" => "Written by",
            "lyricist" => "Lyrics",
            "arranger" or "instrument arranger" or "vocal arranger" or "orchestrator" => "Arranged by",
            "producer" => "Produced by",
            "engineer" or "recording" or "audio" or "sound" => "Recorded by",
            "mix" => "Mixed by",
            "mastering" => "Mastered by",
            "vocal" => "Vocals",
            "instrument" => detail.Length > 0 ? char.ToUpperInvariant(detail[0]) + detail[1..] : "Instruments",
            "performer" or "performing orchestra" or "orchestra" => "Performed by",
            "conductor" => "Conducted by",
            "programming" => "Programming",
            "design/illustration" or "design" or "graphic design" or "illustration" => "Design and illustration",
            "art direction" => "Art direction",
            "photography" => "Photography",
            "liner notes" => "Sleeve notes",
            _ => null,
        };
        return role is null ? null : (role, name);
    }

    /// <summary>The back and the inside pictures of this release, or else the back of another edition of the album.</summary>
    private async Task AddImagesAsync(LinerNotes notes, string releaseId, JsonElement release, string? groupId, CancellationToken ct)
    {
        var from = releaseId;
        var edition = "";
        var hasBack = Inside(release, "cover-art-archive", "back") is { ValueKind: JsonValueKind.True };
        var hasArt = Inside(release, "cover-art-archive", "artwork") is { ValueKind: JsonValueKind.True };
        if (!hasBack && groupId is not null
            && await MbAsync($"release?release-group={Esc(groupId)}&status=official&limit=100&fmt=json", ct) is { } group)
        {
            var other = Items(group, "releases")
                .Where(r => Inside(r, "cover-art-archive", "back") is { ValueKind: JsonValueKind.True })
                .OrderBy(r => Str(r, "date") is { Length: > 0 } d ? d : "9999", StringComparer.Ordinal)
                .FirstOrDefault();
            if (other.ValueKind == JsonValueKind.Object && Str(other, "id") is { } otherId)
            {
                (from, hasArt) = (otherId, true);
                edition = string.Join(", ", new[] { Str(other, "date") is { Length: >= 4 } y ? y[..4] : null, Country(Str(other, "country")) }.Where(s => !string.IsNullOrEmpty(s)));
            }
        }
        if (!hasArt || await JsonAsync($"https://coverartarchive.org/release/{Esc(from)}", ct) is not { } art)
            return;
        var inner = 0;
        foreach (var image in Items(art, "images"))
        {
            var types = Items(image, "types").Select(t => t.GetString()).ToList();
            var caption = types.Contains("Back") ? "Back cover" : types.Contains("Booklet") ? "Booklet"
                : types.Contains("Medium") ? "Disc" : null;
            if (caption is null || (caption != "Back cover" && inner++ >= MostInner)
                || !image.TryGetProperty("thumbnails", out var thumbs) || (Str(thumbs, "500") ?? Str(thumbs, "large")) is not { } link)
                continue;
            if (edition.Length > 0 && caption == "Back cover")
                caption = $"Back cover ({edition} edition)";
            else if (edition.Length > 0)
                continue; // the inside of another edition would pass for this one's
            notes.Images.Add(new LinerImage { Caption = caption, Url = Https(link) });
        }
        notes.Images = notes.Images.OrderBy(i => i.Caption.StartsWith("Back", StringComparison.Ordinal) ? 0 : 1).ToList();
    }

    private static readonly string[] StorySections = ["background", "recording", "production", "composition", "artwork", "packaging", "title"];

    private async Task AddStoryAsync(LinerNotes notes, string groupId, CancellationToken ct)
    {
        if (await MbAsync($"release-group/{Esc(groupId)}?inc=url-rels&fmt=json", ct) is not { } group)
            return;
        var link = Items(group, "relations").Where(r => Str(r, "type") == "wikidata")
            .Select(r => Inside(r, "url", "resource")?.GetString()).FirstOrDefault(u => u is not null);
        var id = WikidataId().Match(link ?? "").Value;
        if (id.Length == 0 || await ArticleAsync(id, introOnly: false, ct) is not { } article)
            return;
        notes.StoryUrl = article.Url;

        // the intro, then the parts that tell how the record came to be
        var heading = "";
        var paragraphs = new List<string>();
        void Close(int most)
        {
            if (paragraphs.Count > 0 && (heading.Length == 0 || StorySections.Any(s => heading.Contains(s, StringComparison.OrdinalIgnoreCase))))
                notes.Story.Add(new LinerStory { Heading = heading, Text = string.Join("\n\n", paragraphs.Take(most)) });
            paragraphs.Clear();
        }
        foreach (var line in article.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('='))
            {
                Close(heading.Length == 0 ? 4 : 3);
                heading = line.Trim('=', ' ');
            }
            else
                paragraphs.Add(line);
        }
        Close(heading.Length == 0 ? 4 : 3);
        if (notes.Story.Count > 4)
            notes.Story.RemoveRange(4, notes.Story.Count - 4);
    }

    private static string? Country(string? code) => code switch { "XW" => "worldwide", "XE" => "Europe", _ => code };
}
