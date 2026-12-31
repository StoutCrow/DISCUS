using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>An artist on MusicBrainz. <see cref="About"/> tells artists with the same name apart.</summary>
public sealed record ArtistMatch(string Id, string Name, string About);

/// <summary><see cref="Released"/> is a date, a year or empty.</summary>
public sealed record ArtistAlbum(string Title, string Released, ReleaseKind Kind = ReleaseKind.Album)
{
    public string Year => Released.Length >= 4 ? Released[..4] : "";
}

public sealed record ArtistBio(string Text, string Url);

public sealed record ArtistDetails(ArtistMatch Artist, IReadOnlyList<ArtistAlbum> Albums);

// Artist pages: MusicBrainz (who it is, albums), Wikipedia by way of Wikidata (bio) and ListenBrainz (similar artists).
// Only the artist's name goes out, then the public ids that came back for it. No key and no account.
public sealed partial class SongInfoClient
{
    private const string SimilarBy = "session_based_days_7500_session_300_contribution_5_threshold_10_limit_100_filter_True_skip_30";
    private const int AlbumsPerRequest = 100, MostAlbumRequests = 5, MostNamesakes = 3;

    /// <summary>The artist of this name and their albums (soundtracks too, not live albums, compilations or remixes). When
    /// several share the name, the one with an album in <paramref name="owned"/>. Null when MusicBrainz has none.</summary>
    public async Task<ArtistDetails?> ArtistAsync(string name, IReadOnlyCollection<string> owned, CancellationToken ct = default)
    {
        var mine = owned.Select(ArtistAlbums.TitleKey).ToHashSet();
        ArtistDetails? first = null;
        foreach (var artist in (await ArtistsNamedAsync(name, ct)).Take(MostNamesakes))
        {
            var found = new ArtistDetails(artist, await AlbumsAsync(artist.Id, ct));
            if (mine.Count == 0 || found.Albums.Any(a => mine.Contains(ArtistAlbums.TitleKey(a.Title))))
                return found;
            first ??= found;
        }
        return first;
    }

    private async Task<IReadOnlyList<ArtistMatch>> ArtistsNamedAsync(string name, CancellationToken ct)
    {
        foreach (var form in new[] { name.Trim(), ArtistAlbums.FirstArtist(name) }.Distinct())
        {
            var key = ArtistAlbums.Key(form);
            var query = $"artist:\"{Lucene(form)}\" OR alias:\"{Lucene(form)}\"";
            if (key.Length == 0 || await MbAsync($"artist?query={Esc(query)}&limit=25&fmt=json", ct) is not { } root)
                continue;
            var found = Items(root, "artists")
                .Where(a => Str(a, "id") is not null && Str(a, "name") is not null)
                .Select(a => (Artist: a, Same: ArtistAlbums.Key(Str(a, "name")!) == key,
                    Alias: Items(a, "aliases").Any(x => Str(x, "name") is { } alias && ArtistAlbums.Key(alias) == key)))
                .Where(x => x.Same || x.Alias)
                .OrderByDescending(x => x.Same) // MusicBrainz's own order otherwise
                .Select(x => new ArtistMatch(Str(x.Artist, "id")!, Str(x.Artist, "name")!, AboutOf(x.Artist)))
                .ToList();
            if (found.Count > 0)
                return found;
        }
        return [];
    }

    private static string AboutOf(JsonElement artist)
    {
        var area = artist.TryGetProperty("area", out var a) ? Str(a, "name") : null;
        string? years = null;
        if (artist.TryGetProperty("life-span", out var life) && Str(life, "begin") is { Length: >= 4 } begin)
            years = begin[..4] + (Str(life, "end") is { Length: >= 4 } end ? " to " + end[..4] : "");
        return string.Join(" · ", new[] { Str(artist, "disambiguation"), area, years }.Where(s => !string.IsNullOrEmpty(s)));
    }

    private async Task<IReadOnlyList<ArtistAlbum>> AlbumsAsync(string artistId, CancellationToken ct)
    {
        var albums = new List<ArtistAlbum>();
        for (var page = 0; page < MostAlbumRequests; page++)
        {
            // "website-default" leaves out what only ever came out as a bootleg
            var url = $"release-group?artist={Esc(artistId)}&type=album|ep|single&release-group-status=website-default&limit={AlbumsPerRequest}&offset={page * AlbumsPerRequest}&fmt=json";
            if (await MbAsync(url, ct) is not { } root)
                break;
            var groups = Items(root, "release-groups").ToList();
            albums.AddRange(groups
                .Where(g => Str(g, "title") is { Length: > 0 } && Items(g, "secondary-types").All(t => t.GetString() == "Soundtrack"))
                .Select(g =>
                {
                    var primary = Str(g, "primary-type");
                    var secondary = string.Join(", ", Items(g, "secondary-types").Select(t => t.GetString()).OfType<string>());
                    var kind = ReleaseClassifier.Classify(string.Join(", ", new[] { primary, secondary }.Where(s => !string.IsNullOrWhiteSpace(s))), 0, TimeSpan.Zero, Str(g, "title"));
                    return new ArtistAlbum(Str(g, "title")!, Str(g, "first-release-date") ?? "", kind);
                }));
            if (groups.Count < AlbumsPerRequest)
                break;
        }
        return albums;
    }

    /// <summary>The start of the artist's English Wikipedia article; null when there is none.</summary>
    public async Task<ArtistBio?> BioAsync(string artistId, CancellationToken ct = default)
    {
        // ListenBrainz passes on MusicBrainz's links, and is not "busy" half the time
        if (await JsonAsync($"https://api.listenbrainz.org/1/metadata/artist/?artist_mbids={Esc(artistId)}", ct)
                is not { ValueKind: JsonValueKind.Array } artists || artists.GetArrayLength() == 0)
            return null;
        var id = Inside(artists[0], "rels") is { } links ? WikidataId().Match(Str(links, "wikidata") ?? "").Value : "";
        if (id.Length == 0 || await ArticleAsync(id, introOnly: true, ct) is not { } article)
            return null;
        return new ArtistBio(
            string.Join("\n\n", article.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2)),
            article.Url);
    }

    /// <summary>The English Wikipedia article a Wikidata item links to, as plain text ("== Heading ==" between parts).</summary>
    private async Task<(string Text, string Url)?> ArticleAsync(string wikidataId, bool introOnly, CancellationToken ct)
    {
        if (await JsonAsync($"https://www.wikidata.org/w/api.php?action=wbgetentities&ids={wikidataId}&props=sitelinks&sitefilter=enwiki&format=json", ct) is not { } data
            || Inside(data, "entities", wikidataId, "sitelinks", "enwiki") is not { } link || Str(link, "title") is not { Length: > 0 } title)
            return null;
        var article = await JsonAsync("https://en.wikipedia.org/w/api.php?action=query&prop=extracts&explaintext=1&redirects=1"
            + (introOnly ? "&exintro=1" : "&exsectionformat=wiki")
            + $"&titles={Esc(title)}&format=json&formatversion=2", ct);
        if (article is not { } found || Inside(found, "query") is not { } query)
            return null;
        var text = Items(query, "pages").Select(p => Str(p, "extract")).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        return text is null ? null : (text, "https://en.wikipedia.org/wiki/" + Esc(title.Replace(' ', '_')));
    }

    /// <summary>Artists played by the same people, closest first.</summary>
    public async Task<IReadOnlyList<string>> SimilarArtistsAsync(string artistId, int count = 20, CancellationToken ct = default) =>
        artistId.StartsWith(DeezerId, StringComparison.Ordinal) ? await DeezerSimilarAsync(artistId[DeezerId.Length..], count, ct)
        : await JsonAsync($"https://labs.api.listenbrainz.org/similar-artists/json?artist_mbids={Esc(artistId)}&algorithm={SimilarBy}", ct)
            is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Select(a => Str(a, "name")).OfType<string>().Where(n => n.Length > 0).Distinct().Take(count).ToList()
            : [];

    private static JsonElement? Inside(JsonElement e, params string[] path)
    {
        foreach (var name in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e))
                return null;
        return e;
    }

    [GeneratedRegex(@"\bQ\d+$")]
    private static partial Regex WikidataId();
}

/// <summary>Which of an artist's albums the library does not have.</summary>
public static partial class ArtistAlbums
{
    /// <summary>For comparing names: letters and digits only, or the text itself for a name without any ("!!!").</summary>
    public static string Key(string text) =>
        UnifiedLibrary.Normalize(text.Replace("&", "and")) is { Length: > 0 } key ? key : text.Trim();

    /// <summary>An album's key without its edition: "Discovery (Deluxe Edition)" is Discovery, "Human After All (Remixes)"
    /// is another album.</summary>
    public static string TitleKey(string title) => Key(BareTitle(title));

    /// <summary>The album name without its edition.</summary>
    public static string BareTitle(string title) => Edition().Replace(title, "").Trim() is { Length: > 0 } bare ? bare : title.Trim();

    /// <summary>The first of several artists in one tag: "A; B" and "A feat. B" are A.</summary>
    public static string FirstArtist(string artist) => Guests().Split(artist)[0].Trim() is { Length: > 0 } first ? first : artist.Trim();

    /// <summary>Newest first, undated last. An album that is not out yet is left out.</summary>
    public static IReadOnlyList<ArtistAlbum> Missing(IEnumerable<ArtistAlbum> all, IEnumerable<string> owned, DateTime today)
    {
        var have = owned.Select(TitleKey).ToHashSet();
        var now = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return all.Where(a => string.CompareOrdinal(a.Released, now) <= 0 && !have.Contains(TitleKey(a.Title)))
            .DistinctBy(a => (TitleKey(a.Title), a.Year)) // self-titled albums differ only in the year
            .OrderByDescending(a => a.Released, StringComparer.Ordinal)
            .ToList();
    }

    [GeneratedRegex(@"(\s*[\(\[][^\(\)\[\]]*\b(deluxe|expanded|remaster(ed)?|edition|anniversary|version|bonus|explicit|clean|reissue|mono|stereo|disc|cd ?\d)\b[^\(\)\[\]]*[\)\]]"
        + @"|\s+-\s+[^-]*\b(deluxe|expanded|remaster(ed)?|edition|anniversary|version|reissue)\b.*)+\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Edition();

    [GeneratedRegex(@"\s*;\s*|\s+[\(\[]?(?:feat\.?|ft\.?|featuring)\s", RegexOptions.IgnoreCase)]
    private static partial Regex Guests();
}
