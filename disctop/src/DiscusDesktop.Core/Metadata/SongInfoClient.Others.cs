using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>An answer, and where it came from when that is not MusicBrainz. <see cref="Note"/> says why.</summary>
public sealed record Sourced<T>(T Found, string Source = "", string Note = "");

// Other sources for when MusicBrainz gives no answer or knows nothing: Apple's iTunes Search API and Deezer's public API.
// Both are documented and need no key and no account. Only names or a barcode go out. They know names, albums, dates and
// covers, never who wrote or produced a song.
public sealed partial class SongInfoClient
{
    public const string ITunes = "iTunes", Deezer = "Deezer", Discogs = "Discogs", TheAudioDB = "TheAudioDB", LastFm = "Last.fm";
    public static string? DiscogsToken { get; set; }
    public static string? LastFmApiKey { get; set; }

    /// <summary>MusicBrainz first, with fewer tries because someone else can answer. When it fails or finds nothing, the others.
    /// Throws MusicBrainz's own error when nobody has an answer.</summary>
    private async Task<Sourced<T>> FirstOfAsync<T>(Func<Task<T>> musicBrainz, Func<T, bool> empty, CancellationToken ct,
        params (string Name, Func<Task<T>> Ask)[] others)
    {
        Exception? failed = null;
        T? none = default;
        _tries = TriesWithAnotherSource;
        try
        {
            none = await musicBrainz();
            if (!empty(none))
                return new Sourced<T>(none);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            failed = ex;
        }
        finally
        {
            _tries = AllTries;
        }
        foreach (var (name, ask) in others)
        {
            try
            {
                var found = await ask();
                if (!empty(found))
                    return new Sourced<T>(found, name, $"{(failed is null ? "MusicBrainz knows nothing by this name." : Explain(failed))} This is from {name}.");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or JsonException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested(); // this one is away too
            }
        }
        return failed is null ? new Sourced<T>(none!) : throw failed;
    }

    private static bool None<T>(IReadOnlyList<T> list) => list.Count == 0;

    // ---- a song ----

    /// <summary>As <see cref="MatchesAsync"/>, with iTunes, Deezer and Discogs behind it.</summary>
    public Task<Sourced<IReadOnlyList<SongMatch>>> FindSongAsync(string title, string artist, TimeSpan length, CancellationToken ct = default) =>
        FirstOfAsync<IReadOnlyList<SongMatch>>(() => MatchesAsync(title, artist, length, ct), None, ct,
            (ITunes, () => ITunesSongsAsync(title, artist, length, ct)),
            (Deezer, () => DeezerSongsAsync(title, artist, length, ct)),
            (Discogs, () => DiscogsSongsAsync(title, artist, length, ct)));

    /// <summary>The details of a match from any source. The others only know a date and a cover.</summary>
    public Task<SongDetails> DetailsAsync(SongMatch match, CancellationToken ct = default) => match.Source.Length == 0
        ? DetailsAsync(match.Id, ct)
        : Task.FromResult(new SongDetails(match.FirstReleased, [],
            match.Cover is { } cover ? [new CoverOption(string.Join(", ", new[] { match.Album, match.Source }.Where(s => s is not null)), cover.Thumb, cover.Full)] : []));

    private static IReadOnlyList<SongMatch> Fitting(IEnumerable<SongMatch> found, string title, string artist, TimeSpan length)
    {
        var (t, a) = (ArtistAlbums.TitleKey(CleanTitle(title)), ArtistAlbums.Key(ArtistAlbums.FirstArtist(artist)));
        return found
            .Where(m => ArtistAlbums.TitleKey(CleanTitle(m.Title)) == t && (a.Length == 0 || ArtistAlbums.Key(m.Artist) == a || ArtistAlbums.Key(ArtistAlbums.FirstArtist(m.Artist)) == a))
            .OrderBy(m => m.Length is { } l && Math.Abs((l - length).TotalSeconds) <= 3 ? 0 : 1)
            .ThenBy(m => m.FirstReleased ?? "9999", StringComparer.Ordinal)
            .DistinctBy(m => (m.Album, m.FirstReleased))
            .Take(5).ToList();
    }

    private async Task<IReadOnlyList<SongMatch>> ITunesSongsAsync(string title, string artist, TimeSpan length, CancellationToken ct)
    {
        var words = $"{artist.Split(';')[0].Trim()} {CleanTitle(title)}".Trim();
        if (await JsonAsync($"https://itunes.apple.com/search?term={Esc(words)}&media=music&entity=song&limit=25", ct) is not { } root)
            return [];
        return Fitting(Items(root, "results").Where(r => Str(r, "trackName") is not null).Select(r =>
            new SongMatch("itunes:" + (Num(r, "trackId") ?? 0), Str(r, "trackName")!, Str(r, "artistName") ?? "", Str(r, "collectionName"),
                Day(Str(r, "releaseDate")), Num(r, "trackTimeMillis") is { } ms ? TimeSpan.FromMilliseconds(ms) : null)
            {
                Source = ITunes,
                Cover = Str(r, "artworkUrl100") is { } art ? (Https(art), Https(art).Replace("/100x100bb", "/1200x1200bb")) : null,
            }), title, artist, length);
    }

    private async Task<IReadOnlyList<SongMatch>> DeezerSongsAsync(string title, string artist, TimeSpan length, CancellationToken ct)
    {
        var words = $"{artist.Split(';')[0].Trim()} {CleanTitle(title)}".Trim();
        if (await JsonAsync($"https://api.deezer.com/search?q={Esc(words)}&limit=25", ct) is not { } root)
            return [];
        return Fitting(Items(root, "data").Where(r => Str(r, "title") is not null).Select(r =>
            new SongMatch("deezer:" + (Num(r, "id") ?? 0), Str(r, "title")!, Inside(r, "artist", "name")?.GetString() ?? "",
                Inside(r, "album", "title")?.GetString(), null, Num(r, "duration") is { } s ? TimeSpan.FromSeconds(s) : null)
            {
                Source = Deezer,
                Cover = Inside(r, "album", "cover_medium")?.GetString() is { } thumb && Inside(r, "album", "cover_xl")?.GetString() is { } full
                    ? (thumb, full) : null,
            }), title, artist, length);
    }

    /// <summary>"1965-08-06T12:00:00Z" as "1965-08-06".</summary>
    private static string? Day(string? date) => date is { Length: >= 10 } ? date[..10] : null;

    // ---- a barcode ----

    /// <summary>As <see cref="BarcodeAsync"/>, with Discogs, Deezer and iTunes behind it.</summary>
    public Task<Sourced<IReadOnlyList<BarcodeMatch>>> FindBarcodeAsync(string barcode, CancellationToken ct = default)
    {
        var upc = barcode.Length == 13 && barcode[0] == '0' ? barcode[1..] : barcode;
        return FirstOfAsync<IReadOnlyList<BarcodeMatch>>(() => BarcodeAsync(barcode, ct), None, ct,
            (Discogs, () => DiscogsBarcodeAsync(barcode, ct)),
            (Deezer, async () =>
            {
                if (await JsonAsync($"https://api.deezer.com/album/upc:{upc}", ct) is not { } a || Str(a, "title") is not { } title)
                    return [];
                return [Release(Inside(a, "artist", "name")?.GetString(), title, Str(a, "release_date"), Str(a, "label"), Deezer)];
            }),
            (ITunes, async () => await JsonAsync($"https://itunes.apple.com/lookup?upc={upc}", ct) is not { } root ? []
                : Items(root, "results").Where(r => Str(r, "collectionName") is not null)
                    .Select(r => Release(Str(r, "artistName"), Str(r, "collectionName")!, Str(r, "releaseDate"), null, ITunes)).Take(5).ToList()));

        static BarcodeMatch Release(string? artist, string album, string? date, string? label, string source) =>
            new("", artist ?? "", album, null, null, null, null,
                string.Join(" \u00b7 ", new[] { "Format not given", date is { Length: >= 4 } ? date[..4] : null, label, "from " + source }.Where(s => !string.IsNullOrEmpty(s))))
            { Source = source };
    }

    // ---- an artist ----

    /// <summary>As <see cref="ArtistAsync"/>, with Deezer and TheAudioDB behind it.</summary>
    public Task<Sourced<ArtistDetails?>> FindArtistAsync(string name, IReadOnlyCollection<string> owned, CancellationToken ct = default) =>
        FirstOfAsync<ArtistDetails?>(() => ArtistAsync(name, owned, ct), d => d is null, ct,
            (Deezer, () => DeezerArtistAsync(name, ct)),
            (TheAudioDB, () => AudioDbArtistAsync(name, ct)));

    private async Task<ArtistDetails?> DeezerArtistAsync(string name, CancellationToken ct)
    {
        var form = ArtistAlbums.FirstArtist(name);
        var key = ArtistAlbums.Key(form);
        if (key.Length == 0 || await JsonAsync($"https://api.deezer.com/search/artist?q={Esc(form)}&limit=10", ct) is not { } root)
            return null;
        // several share a name: the one most people follow
        var artist = Items(root, "data").Where(a => ArtistAlbums.Key(Str(a, "name") ?? "") == key).OrderByDescending(a => Num(a, "nb_fan") ?? 0).FirstOrDefault();
        if (artist.ValueKind != JsonValueKind.Object || Num(artist, "id") is not { } id)
            return null;
        var albums = await JsonAsync($"https://api.deezer.com/artist/{id}/albums?limit=200", ct) is { } list
            ? Items(list, "data").Where(a => Str(a, "record_type") == "album" && Str(a, "title") is { Length: > 0 })
                .Select(a => new ArtistAlbum(Str(a, "title")!, Str(a, "release_date") ?? ""))
                .GroupBy(a => ArtistAlbums.TitleKey(a.Title)).Select(g => g.MinBy(a => a.Released)!) // one of several editions
                .ToList()
            : [];
        return new ArtistDetails(new ArtistMatch(DeezerId + id, Str(artist, "name")!, ""), albums);
    }

    private const string DeezerId = "deezer:";

    private async Task<IReadOnlyList<string>> DeezerSimilarAsync(string id, int count, CancellationToken ct) =>
        await JsonAsync($"https://api.deezer.com/artist/{Esc(id)}/related?limit={count}", ct) is { } root
            ? Items(root, "data").Select(a => Str(a, "name")).OfType<string>().Where(n => n.Length > 0).Distinct().Take(count).ToList()
            : [];

    // ---- liner notes ----

    /// <summary>As <see cref="LinerAsync"/>, with Discogs and Deezer behind it.</summary>
    public Task<Sourced<LinerNotes?>> FindLinerAsync(string artist, string album, int songs, int year, CancellationToken ct = default) =>
        FirstOfAsync<LinerNotes?>(() => LinerAsync(artist, album, songs, year, ct), n => n is null, ct,
            (Discogs, () => DiscogsLinerAsync(artist, album, ct)),
            (Deezer, () => DeezerLinerAsync(artist, album, songs, ct)));

    private async Task<JsonElement?> DiscogsJsonAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.discogs.com/" + path);
        req.Headers.UserAgent.ParseAdd(Agent);
        if (!string.IsNullOrWhiteSpace(DiscogsToken))
            req.Headers.TryAddWithoutValidation("Authorization", "Discogs token=" + DiscogsToken.Trim());
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
            return null;
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }

    private async Task<IReadOnlyList<SongMatch>> DiscogsSongsAsync(string title, string artist, TimeSpan length, CancellationToken ct)
    {
        var q = $"{artist.Split(';')[0].Trim()} {CleanTitle(title)}".Trim();
        if (await DiscogsJsonAsync($"database/search?q={Esc(q)}&type=release&per_page=10", ct) is not { } root)
            return [];
        var found = Items(root, "results").Where(r => Str(r, "title") is not null).Select(r =>
        {
            var fullTitle = Str(r, "title")!;
            var split = fullTitle.Split(" - ", 2);
            var (a, alb) = split.Length == 2 ? (split[0].Trim(), split[1].Trim()) : (artist, fullTitle);
            var thumb = Str(r, "thumb");
            var cover = Str(r, "cover_image") ?? thumb;
            return new SongMatch("discogs:" + (Num(r, "id") ?? 0), CleanTitle(title), a, alb, Str(r, "year"), null)
            {
                Source = Discogs,
                Cover = thumb is not null && cover is not null ? (Https(thumb), Https(cover)) : null,
            };
        }).ToList();
        return found.Take(5).ToList();
    }

    private async Task<IReadOnlyList<BarcodeMatch>> DiscogsBarcodeAsync(string barcode, CancellationToken ct)
    {
        if (await DiscogsJsonAsync($"database/search?barcode={Esc(barcode)}&type=release&per_page=10", ct) is not { } root)
            return [];
        return Items(root, "results").Where(r => Str(r, "title") is not null).Select(r =>
        {
            var fullTitle = Str(r, "title")!;
            var split = fullTitle.Split(" - ", 2);
            var (a, alb) = split.Length == 2 ? (split[0].Trim(), split[1].Trim()) : ("", fullTitle);
            var formats = Items(r, "format").Select(f => f.GetString()).OfType<string>().ToList();
            var medium = formats.FirstOrDefault();
            var fmt = medium is null ? null
                : medium.Contains("Vinyl", StringComparison.OrdinalIgnoreCase) ? "record"
                : medium.Contains("Cassette", StringComparison.OrdinalIgnoreCase) ? "tape"
                : medium.Contains("CD", StringComparison.OrdinalIgnoreCase) ? "cd" : null;
            var label = Items(r, "label").Select(l => l.GetString()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
            var catno = Str(r, "catno");
            var year = Str(r, "year");
            var country = Str(r, "country");
            return new BarcodeMatch("discogs:" + (Num(r, "id") ?? 0), a, alb, fmt, country, medium, null,
                string.Join(" \u00b7 ", new[] { medium ?? "Format not given", year, country, string.Join(" ", new[] { label, catno }.Where(s => !string.IsNullOrEmpty(s))), "from " + Discogs }.Where(s => !string.IsNullOrEmpty(s))))
            { Source = Discogs };
        }).ToList();
    }

    private async Task<LinerNotes?> DiscogsLinerAsync(string artist, string album, CancellationToken ct)
    {
        var q = $"{ArtistAlbums.FirstArtist(artist)} {ArtistAlbums.BareTitle(album)}".Trim();
        if (await DiscogsJsonAsync($"database/search?q={Esc(q)}&type=release&per_page=5", ct) is not { } root)
            return null;
        var hit = Items(root, "results").FirstOrDefault();
        if (hit.ValueKind != JsonValueKind.Object || Num(hit, "id") is not { } id)
            return null;
        var label = Items(hit, "label").Select(l => l.GetString()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
        return new LinerNotes
        {
            Source = Discogs,
            Url = $"https://www.discogs.com/release/{id}",
            Edition = string.Join(" · ", new[] { Str(hit, "year"), Str(hit, "country"), Str(hit, "catno") }.Where(s => !string.IsNullOrEmpty(s))),
            Labels = label is not null ? [label] : [],
        };
    }

    private const string AudioDbId = "audiodb:";

    private async Task<ArtistDetails?> AudioDbArtistAsync(string name, CancellationToken ct)
    {
        var form = ArtistAlbums.FirstArtist(name);
        if (string.IsNullOrWhiteSpace(form) || await JsonAsync($"https://www.theaudiodb.com/api/v1/json/2/search.php?s={Esc(form)}", ct) is not { } root)
            return null;
        var artist = Items(root, "artists").FirstOrDefault();
        if (artist.ValueKind != JsonValueKind.Object || Str(artist, "idArtist") is not { } id || Str(artist, "strArtist") is not { } artistName)
            return null;
        var albums = await JsonAsync($"https://www.theaudiodb.com/api/v1/json/2/discography.php?s={Esc(form)}", ct) is { } discRoot
            ? Items(discRoot, "album").Where(a => Str(a, "strAlbum") is { Length: > 0 })
                .Select(a => new ArtistAlbum(Str(a, "strAlbum")!, Str(a, "intYearReleased") ?? ""))
                .ToList()
            : [];
        return new ArtistDetails(new ArtistMatch(AudioDbId + id, artistName, Str(artist, "strGenre") ?? ""), albums);
    }

    /// <summary>Fallback artist bio from TheAudioDB or Last.fm when Wikidata has none.</summary>
    public async Task<ArtistBio?> FallbackBioAsync(string artistName, CancellationToken ct = default)
    {
        if (await JsonAsync($"https://www.theaudiodb.com/api/v1/json/2/search.php?s={Esc(ArtistAlbums.FirstArtist(artistName))}", ct) is { } root)
        {
            var a = Items(root, "artists").FirstOrDefault();
            if (a.ValueKind == JsonValueKind.Object && Str(a, "strBiographyEN") is { Length: > 0 } bio)
            {
                var firstPara = string.Join("\n\n", bio.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2));
                var site = Str(a, "strWebsite");
                return new ArtistBio(firstPara, !string.IsNullOrWhiteSpace(site) ? Https(site) : "https://www.theaudiodb.com/");
            }
        }
        if (!string.IsNullOrWhiteSpace(LastFmApiKey) && await JsonAsync(
                $"https://ws.audioscrobbler.com/2.0/?method=artist.getinfo&artist={Esc(ArtistAlbums.FirstArtist(artistName))}&api_key={Esc(LastFmApiKey)}&format=json", ct) is { } lfm)
        {
            var bio = Inside(lfm, "artist", "bio");
            if (bio is { } b && Str(b, "summary") is { Length: > 0 } summary)
                return new ArtistBio(summary, Str(Inside(lfm, "artist")!.Value, "url") ?? "https://www.last.fm/");
        }
        return null;
    }

    /// <summary>What has been written about an album, from TheAudioDB or else Last.fm. Only an answer naming this artist and
    /// this album counts; null when there is none.</summary>
    public async Task<ArtistBio?> AlbumAboutAsync(string artist, string album, CancellationToken ct = default)
    {
        var (first, title) = (ArtistAlbums.FirstArtist(artist), ArtistAlbums.TitleKey(album));
        if (first.Length == 0 || title.Length == 0)
            return null;
        bool Same(string? by, string? name) =>
            ArtistAlbums.Key(by ?? "") == ArtistAlbums.Key(first) && ArtistAlbums.TitleKey(name ?? "") == title;
        var asked = Esc(ArtistAlbums.BareTitle(album));
        if (await JsonAsync($"https://www.theaudiodb.com/api/v1/json/2/searchalbum.php?s={Esc(first)}&a={asked}", ct) is { } root
            && Items(root, "album").FirstOrDefault(a => Same(Str(a, "strArtist"), Str(a, "strAlbum"))) is { ValueKind: JsonValueKind.Object } found
            && Str(found, "strDescriptionEN") is { Length: > 0 } about)
            return new ArtistBio(about.Replace("\r", "").Trim(), $"https://www.theaudiodb.com/album/{Str(found, "idAlbum")}");
        if (!string.IsNullOrWhiteSpace(LastFmApiKey) && await JsonAsync(
                $"https://ws.audioscrobbler.com/2.0/?method=album.getinfo&artist={Esc(first)}&album={asked}&api_key={Esc(LastFmApiKey)}&format=json", ct) is { } lfm
            && Inside(lfm, "album") is { } l && Same(Str(l, "artist"), Str(l, "name"))
            && Inside(l, "wiki") is { } wiki && Str(wiki, "summary") is { Length: > 0 } summary)
        {
            var link = summary.IndexOf("<a ", StringComparison.Ordinal);
            var text = (link < 0 ? summary : summary[..link]).Trim();
            return text.Length > 0 ? new ArtistBio(text, Str(l, "url") ?? "https://www.last.fm/") : null;
        }
        return null;
    }

    private async Task<LinerNotes?> DeezerLinerAsync(string artist, string album, int songs, CancellationToken ct)
    {
        var (first, title) = (ArtistAlbums.FirstArtist(artist), ArtistAlbums.TitleKey(album));
        if (await JsonAsync($"https://api.deezer.com/search/album?q={Esc($"{first} {ArtistAlbums.BareTitle(album)}")}&limit=25", ct) is not { } root)
            return null;
        var found = Items(root, "data")
            .Where(a => ArtistAlbums.TitleKey(Str(a, "title") ?? "") == title && ArtistAlbums.Key(Inside(a, "artist", "name")?.GetString() ?? "") == ArtistAlbums.Key(first))
            .OrderBy(a => Math.Abs((Num(a, "nb_tracks") ?? 0) - songs)).FirstOrDefault();
        if (found.ValueKind != JsonValueKind.Object || Num(found, "id") is not { } id
            || await JsonAsync($"https://api.deezer.com/album/{id}", ct) is not { } a || Str(a, "title") is null)
            return null;
        return new LinerNotes
        {
            Source = Deezer,
            Url = $"https://www.deezer.com/album/{id}",
            Edition = Str(a, "release_date") ?? "",
            Labels = Str(a, "label") is { Length: > 0 } label ? [label] : [],
        };
    }
}
