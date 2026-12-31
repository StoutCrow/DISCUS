using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>An answer, and where it came from when that is not MusicBrainz. <see cref="Note"/> says why.</summary>
public sealed record Sourced<T>(T Found, string Source = "", string Note = "");

// Other sources for when MusicBrainz gives no answer or knows nothing: Apple's iTunes Search API and Deezer's public API.
// Both are documented and need no key and no account. Only names or a barcode go out. They know names, albums, dates and
// covers, never who wrote or produced a song.
public sealed partial class SongInfoClient
{
    public const string ITunes = "iTunes", Deezer = "Deezer";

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

    /// <summary>As <see cref="MatchesAsync"/>, with iTunes and Deezer behind it.</summary>
    public Task<Sourced<IReadOnlyList<SongMatch>>> FindSongAsync(string title, string artist, TimeSpan length, CancellationToken ct = default) =>
        FirstOfAsync<IReadOnlyList<SongMatch>>(() => MatchesAsync(title, artist, length, ct), None, ct,
            (ITunes, () => ITunesSongsAsync(title, artist, length, ct)), (Deezer, () => DeezerSongsAsync(title, artist, length, ct)));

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

    /// <summary>As <see cref="BarcodeAsync"/>, with Deezer and iTunes behind it. Those say nothing about the format.</summary>
    public Task<Sourced<IReadOnlyList<BarcodeMatch>>> FindBarcodeAsync(string barcode, CancellationToken ct = default)
    {
        var upc = barcode.Length == 13 && barcode[0] == '0' ? barcode[1..] : barcode;
        return FirstOfAsync<IReadOnlyList<BarcodeMatch>>(() => BarcodeAsync(barcode, ct), None, ct,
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

    /// <summary>As <see cref="ArtistAsync"/>, with Deezer behind it: its albums and similar artists, but no bio.</summary>
    public Task<Sourced<ArtistDetails?>> FindArtistAsync(string name, IReadOnlyCollection<string> owned, CancellationToken ct = default) =>
        FirstOfAsync<ArtistDetails?>(() => ArtistAsync(name, owned, ct), d => d is null, ct, (Deezer, () => DeezerArtistAsync(name, ct)));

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

    /// <summary>As <see cref="LinerAsync"/>, with Deezer behind it: only the date, the label and a link.</summary>
    public Task<Sourced<LinerNotes?>> FindLinerAsync(string artist, string album, int songs, int year, CancellationToken ct = default) =>
        FirstOfAsync<LinerNotes?>(() => LinerAsync(artist, album, songs, year, ct), n => n is null, ct, (Deezer, () => DeezerLinerAsync(artist, album, songs, ct)));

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
