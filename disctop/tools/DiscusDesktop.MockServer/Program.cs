using System.IO.Compression;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.ValueCountLimit = 100_000); // a long play queue, as Navidrome takes it
builder.Services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, FormPostFilter>(); // POST support, ahead of routing
var app = builder.Build();
app.UsePathBase("/music"); // Navidrome lives under /music; both /rest/... and /music/rest/... work here

// u=baduser answers every call with a Subsonic "failed" reply, for error-handling tests.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Query["u"] == "baduser")
    {
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsJsonAsync(Envelope(new { status = "failed", error = new { code = 40, message = "Wrong username or password" } }));
        return;
    }
    await next();
});

// Fixture: two artists, two albums, three songs. Each song streams a real, decodable WAV of its stated length.
var songs = new[]
{
    new Song("sg-1", "Mock Song One", "Test Artist", "ar-1", "Test Album", "al-1", "Rock", 4, true, "cv-1"),
    new Song("sg-2", "Mock Song Two", "Test Artist", "ar-1", "Test Album", "al-1", "Rock", 6, false, "cv-1"),
    new Song("sg-3", "Third Song", "Second Artist", "ar-2", "Second Album", "al-2", "Jazz", 3, false, "cv-2"),
};

// u=bulk gets 1,200 one-song albums instead, to test paging (50 songs and 500 albums a page).
var bulk = Enumerable.Range(0, 1200).Select(i =>
    new Song($"bk-{i:D4}", $"Bulk Song {i:D4}", $"Bulk Artist {i % 5}", $"bar-{i % 5}", $"Bulk Album {i:D4}", $"bal-{i:D4}", new[] { "Rock", "Jazz", "Pop", "Electronic", "" }[i % 5], 2, false, "cv-2")).ToArray();
// u=long gets the same three songs at 90 s each, so a lyrics view has time to play.
var longSongs = songs.Select(s => s with { Seconds = 90 }).ToArray();
// u=twins gets two albums that share their artist and name, as self-titled albums do.
Song[] twins =
[
    new("tw-1", "Blue One", "Twin", "ar-t", "Twin", "al-t1", "Rock", 3, false, "cv-1"),
    new("tw-2", "Green One", "Twin", "ar-t", "Twin", "al-t2", "Rock", 3, false, "cv-2"),
];
Song[] Songs(HttpContext c) => c.Request.Query["u"] == "twins" ? twins : c.Request.Query["u"] == "bulk" ? bulk : c.Request.Query["u"] is var u && (u == "long" || u == "words") ? longSongs : songs;

// MOCK_STREAM_DELAY_MS slows every stream request, to prove a seek over a slow network does not freeze the app.
var streamDelay = int.TryParse(Environment.GetEnvironmentVariable("MOCK_STREAM_DELAY_MS"), out var delay) ? delay : 0;

// userRating per song, album or artist id (setRating.view); MusicBrainz ids are stable fake GUIDs
var ratings = new Dictionary<string, int>();
string Mbid(string id) => new Guid(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes("mbid:" + id))).ToString();
object? Rating(string id) => ratings.TryGetValue(id, out var r) ? r : null;

var starred = songs.Where(s => s.Starred).Select(s => s.Id).ToHashSet(); // star.view / unstar.view change it

// Every reply carries the fields OpenSubsonic requires (status, version, type, serverVersion, openSubsonic);
// a body only has to say what is different (status defaults to "ok").
Dictionary<string, object> Envelope(object body)
{
    var fields = System.Text.Json.JsonSerializer.SerializeToElement(body).EnumerateObject()
        .ToDictionary(p => p.Name, p => (object)p.Value.Clone());
    var full = new Dictionary<string, object>
    {
        ["status"] = "ok", ["version"] = "1.16.1", ["type"] = "discus-mock", ["serverVersion"] = "1.0.0", ["openSubsonic"] = true,
    };
    foreach (var (k, v) in fields)
        full[k] = v;
    return new Dictionary<string, object> { ["subsonic-response"] = full };
}

object SongJson(Song s) => new
{
    id = s.Id, title = s.Title, artist = s.Artist, album = s.Album, genre = s.Genre,
    duration = s.Seconds, coverArt = s.Cover, starred = starred.Contains(s.Id) ? "2026-01-01T00:00:00Z" : null,
    artistId = s.ArtistId, albumId = s.AlbumId,
    musicBrainzId = Mbid(s.Id), userRating = Rating(s.Id),
    albumArtists = new[] { new { id = s.ArtistId, name = s.Artist, musicBrainzId = Mbid(s.ArtistId) } },
    replayGain = s.Id == "sg-1" ? new { trackGain = -6.0, albumGain = -4.0, trackPeak = 0.8, albumPeak = 0.9 } : null,
};

// ---- lyrics: sg-1 synced, sg-2 unsynced, sg-3 none ----
string[] syncedWords = ["Walking down the quiet road", "Streetlights hum a low refrain", "Every window holds a story", "Every story knows my name", "Carry me through the evening", "Carry me back again", "Hold the last note a little longer", "Before the morning rain"];
// u=words: sg-1 with a time for every word (songLyrics version 2, sent only when asked with enhanced), its last word of line one held
(int Start, string Text, int[] Words, int End)[] timed =
[
    (5000, "Carry me back home", [5000, 5500, 6000, 6500], 9500),
    (9500, "Over the second line", [9500, 10100, 10700, 11500], 13000),
    (13000, "Then the quiet road again", [13000, 13500, 14000, 14600, 15200], 16500),
    (16500, "Every window holds a story", [16500, 17100, 17900, 18500, 18900], 20500),
    (20500, "Every story knows my name", [20500, 21100, 21800, 22500, 23000], 24500),
    (24500, "Hold the last note a little longer", [24500, 25000, 25400, 25900, 26800, 27100, 27900], 29500),
    (29500, "Before the morning rain", [29500, 30200, 30600, 31500], 33000),
];
object TimedLyrics(bool words) => new
{
    lang = "en", offset = 0, synced = true, kind = "main",
    line = timed.Select(l => new { start = l.Start, value = l.Text }).ToArray(),
    cueLine = !words ? null : timed.Select((l, i) => new
    {
        index = i,
        value = l.Text,
        cue = l.Words.Select((start, w) => new
        {
            start,
            end = w + 1 < l.Words.Length ? l.Words[w + 1] : l.End,
            byteStart = l.Text.Split(' ').Take(w).Sum(x => x.Length + 1),
        }).ToArray(),
    }).ToArray(),
};
app.MapGet("/rest/getLyricsBySongId.view", (HttpContext c, string id) =>
{
    var step = c.Request.Query["u"] == "long" ? 10000 : 1000;
    object[] list = id switch
    {
        "sg-1" when c.Request.Query["u"] == "words" => [TimedLyrics(c.Request.Query["enhanced"] == "true")],
        "sg-1" => [new { displayArtist = "Test Artist", displayTitle = "Mock Song One", lang = "en", offset = 0, synced = true,
            line = syncedWords.Select((w, i) => new { start = i * step, value = w }).ToArray() }],
        "sg-2" => [new { displayArtist = "Test Artist", displayTitle = "Mock Song Two", lang = "en", offset = 0, synced = false,
            line = new[] { new { value = "A plain verse, no timing" }, new { value = "Second line of the verse" }, new { value = "" }, new { value = "The chorus comes back" } } }],
        _ => [],
    };
    return Results.Json(Envelope(new { status = "ok", version = "1.16.1", lyricsList = new { structuredLyrics = list } }));
});
app.MapGet("/rest/getLyrics.view", () => Results.Json(Envelope(new { status = "ok", version = "1.16.1", lyrics = new { value = "" } })));

// ---- playlists (in memory) ----
var playlists = new List<(string Id, string Name, List<string> Ids)> { ("pl-1", "Mock Mix", ["sg-1", "sg-3"]) };
var nextPlaylist = 2;
object PlaylistBody(HttpContext c, (string Id, string Name, List<string> Ids) p) =>
    new { id = p.Id, name = p.Name, songCount = p.Ids.Count, entry = p.Ids.Select(i => Songs(c).FirstOrDefault(s => s.Id == i)).Where(s => s is not null).Select(s => SongJson(s!)).ToArray() };
object Ok() => Envelope(new { status = "ok", version = "1.16.1" });
List<string> Known(HttpContext c, IEnumerable<string> ids) => ids.Where(i => Songs(c).Any(s => s.Id == i)).ToList();
object NoPlaylist() => Envelope(new { status = "failed", version = "1.16.1", error = new { code = 70, message = "Playlist not found" } });

app.MapGet("/rest/getPlaylists.view", () => Results.Json(Envelope(new
{
    status = "ok",
    playlists = new { playlist = playlists.Select(p => new { id = p.Id, name = p.Name, songCount = p.Ids.Count, coverArt = songs.FirstOrDefault(s => p.Ids.Contains(s.Id))?.Cover }).ToArray() },
})));
app.MapGet("/rest/getPlaylist.view", (HttpContext c, string id) => // "id", as the spec and Navidrome require
    playlists.FindIndex(p => p.Id == id) is var i && i >= 0
        ? Results.Json(Envelope(new { status = "ok", playlist = PlaylistBody(c, playlists[i]) })) : Results.Json(NoPlaylist()));
app.MapGet("/rest/createPlaylist.view", (HttpContext c, string? name, string? playlistId, string[]? songId) =>
{
    if (playlistId is not null)
    {
        var at = playlists.FindIndex(x => x.Id == playlistId);
        if (at < 0)
            return Results.Json(NoPlaylist());
        // as Navidrome: no songId at all leaves the songs as they were, and unknown ids are dropped
        playlists[at] = (playlistId, name ?? playlists[at].Name, songId is { Length: > 0 } ? Known(c, songId) : playlists[at].Ids);
        return Results.Json(Envelope(new { status = "ok", playlist = PlaylistBody(c, playlists[at]) }));
    }
    if (name is null) // the spec requires a name to make one
        return Results.BadRequest();
    var p = ($"pl-{nextPlaylist++}", name, Known(c, songId ?? []));
    playlists.Add(p);
    return Results.Json(Envelope(new { status = "ok", playlist = PlaylistBody(c, p) }));
});
app.MapGet("/rest/updatePlaylist.view", (HttpContext c, string playlistId, string? name, string[]? songIdToAdd, int[]? songIndexToRemove) =>
{
    var i = playlists.FindIndex(p => p.Id == playlistId);
    if (i < 0)
        return Results.Json(NoPlaylist());
    var p = playlists[i];
    if (name is not null)
        p.Name = name;
    foreach (var r in (songIndexToRemove ?? []).OrderDescending())
        if (r >= 0 && r < p.Ids.Count)
            p.Ids.RemoveAt(r);
    if (songIdToAdd is not null)
        p.Ids.AddRange(Known(c, songIdToAdd));
    playlists[i] = p;
    return Results.Json(Ok());
});
app.MapGet("/rest/deletePlaylist.view", (string id) =>
{
    var n = playlists.RemoveAll(p => p.Id == id);
    return Results.Json(n > 0 ? Ok() : NoPlaylist());
});

// ---- play queue: one per user, as Navidrome keeps it ----
var queues = new System.Collections.Concurrent.ConcurrentDictionary<string, (string[] Ids, int Index, long Position, string ChangedBy, DateTime Changed)>();
app.MapGet("/rest/savePlayQueue.view", (HttpContext c, string[]? id, string? current, long? position) =>
{
    var user = c.Request.Query["u"].ToString();
    if (id is null || id.Length == 0)
        queues.TryRemove(user, out _);
    else
        queues[user] = (id, Math.Max(0, Array.IndexOf(id, current)), position ?? 0, c.Request.Query["c"].ToString(), DateTime.UtcNow);
    return Results.Json(Ok());
});
app.MapGet("/rest/getPlayQueue.view", (HttpContext c) =>
{
    var user = c.Request.Query["u"].ToString();
    object body = queues.TryGetValue(user, out var q)
        ? new
        {
            entry = q.Ids.Select(i => Songs(c).FirstOrDefault(s => s.Id == i)).Where(s => s is not null).Select(s => SongJson(s!)).ToArray(),
            current = q.Ids[q.Index], position = q.Position, username = user, changed = q.Changed.ToString("o"), changedBy = q.ChangedBy,
        }
        : new { username = user };
    return Results.Json(Envelope(new { playQueue = body }));
});

app.MapGet("/rest/savePlayQueueByIndex.view", (HttpContext c, string[]? id, int? currentIndex, long? position) =>
{
    var user = c.Request.Query["u"].ToString();
    if (id is null || id.Length == 0)
        queues.TryRemove(user, out _);
    else if (currentIndex is not { } at || at < 0 || at >= id.Length)
        return Results.Json(Envelope(new { status = "failed", error = new { code = 10, message = "missing parameter index" } }));
    else
        queues[user] = (id, at, position ?? 0, c.Request.Query["c"].ToString(), DateTime.UtcNow);
    return Results.Json(Ok());
});
app.MapGet("/rest/getPlayQueueByIndex.view", (HttpContext c) =>
{
    var user = c.Request.Query["u"].ToString();
    object body = queues.TryGetValue(user, out var q)
        ? new
        {
            entry = q.Ids.Select(i => Songs(c).FirstOrDefault(s => s.Id == i)).Where(s => s is not null).Select(s => SongJson(s!)).ToArray(),
            currentIndex = q.Index, position = q.Position, username = user, changed = q.Changed.ToString("o"), changedBy = q.ChangedBy,
        }
        : new { username = user };
    return Results.Json(Envelope(new { playQueueByIndex = body }));
});

// ---- scrobble, radio, download ----
var scrobbles = new List<object>();
app.MapGet("/rest/scrobble.view", (string id, bool? submission, long? time) =>
{
    scrobbles.Add(new { id, submission = submission ?? true, time });
    return Results.Json(Ok());
});
app.MapGet("/test/scrobbles", () => Results.Json(scrobbles)); // test hook: what the app has sent
app.MapGet("/rest/getSimilarSongs2.view", (HttpContext c, string id, int? count) => Results.Json(Envelope(new
{
    status = "ok",
    similarSongs2 = new { song = Page(Songs(c).Where(s => s.ArtistId != id), 0, count ?? 50) },
})));
app.MapGet("/rest/getTopSongs.view", (HttpContext c, string artist, int? count) => Results.Json(Envelope(new
{
    status = "ok",
    topSongs = new { song = Page(Songs(c).Where(s => s.Artist.Equals(artist, StringComparison.OrdinalIgnoreCase)), 0, count ?? 50) },
})));
app.MapGet("/rest/download.view", (HttpContext c, string id) =>
    Songs(c).FirstOrDefault(s => s.Id == id) is { } s ? Results.Bytes(MakeWav(s.Seconds), "audio/wav") : Results.NotFound());

// A web page where an API is expected (what a server without the right base path often answers).
app.MapGet("/html/rest/{**rest}", () => Results.Content("<!doctype html><html><body>Web app</body></html>", "text/html"));

object StarReply(string id, bool on)
{
    if (songs.All(s => s.Id != id))
        return Envelope(new { status = "ok", version = "1.16.1" }); // Navidrome accepts an unknown id
    if (on)
        starred.Add(id);
    else
        starred.Remove(id);
    return Envelope(new { status = "ok", version = "1.16.1" });
}

var starredGroups = new HashSet<string>(); // album and artist ids

object Star(string? id, string? albumId, string? artistId, bool on)
{
    if (id is not null)
        return StarReply(id, on);
    var group = albumId ?? artistId ?? "";
    if (!songs.Any(s => s.AlbumId == albumId || s.ArtistId == artistId))
        return Envelope(new { status = "ok", version = "1.16.1" }); // Navidrome accepts an unknown id
    if (on)
        starredGroups.Add(group);
    else
        starredGroups.Remove(group);
    return Envelope(new { status = "ok", version = "1.16.1" });
}

app.MapGet("/rest/star.view", (string? id, string? albumId, string? artistId) => Results.Json(Star(id, albumId, artistId, true)));
app.MapGet("/rest/unstar.view", (string? id, string? albumId, string? artistId) => Results.Json(Star(id, albumId, artistId, false)));

app.MapGet("/rest/getAlbumList2.view", (HttpContext c, string? type, int? size, int? offset) =>
    Results.Json(Envelope(new
    {
        status = "ok",
        albumList2 = new
        {
            album = Songs(c).Select(s => (s.AlbumId, s.Album, s.Artist)).Distinct().Where(a => type != "starred" || starredGroups.Contains(a.AlbumId)).OrderBy(a => a.Album)
                .Skip(offset ?? 0).Take(size ?? 10).Select(a => new { id = a.AlbumId, name = a.Album, artist = a.Artist, genre = Songs(c).FirstOrDefault(s => s.AlbumId == a.AlbumId)?.Genre, year = MockYear(a.AlbumId), coverArt = Songs(c).FirstOrDefault(s => s.AlbumId == a.AlbumId)?.Cover, musicBrainzId = Mbid(a.AlbumId), userRating = Rating(a.AlbumId), starred = starredGroups.Contains(a.AlbumId) ? "2026-01-01T00:00:00Z" : null }).ToArray(),
        },
    })));

app.MapGet("/rest/ping.view", () =>
    Results.Json(Envelope(new { status = "ok", version = "1.16.1" })));

app.MapGet("/rest/getArtists.view", (HttpContext c) =>
    Results.Json(Envelope(new
    {
        status = "ok",
        artists = new
        {
            index = new[]
            {
                new
                {
                    artist = Songs(c).Select(s => (s.ArtistId, s.Artist)).Distinct()
                        .Select(a => new { id = a.ArtistId, name = a.Artist, musicBrainzId = Mbid(a.ArtistId), userRating = Rating(a.ArtistId), starred = starredGroups.Contains(a.ArtistId) ? "2026-01-01T00:00:00Z" : null }).ToArray(),
                },
            },
        },
    })));

object Missing(string what) => Envelope(new { status = "failed", error = new { code = 70, message = $"{what} not found" } });
app.MapGet("/rest/getArtist.view", (HttpContext c, string id) =>
    Results.Json(!Songs(c).Any(s => s.ArtistId == id) ? Missing("Artist") : Envelope(new
    {
        status = "ok",
        artist = new
        {
            id, musicBrainzId = Mbid(id), userRating = Rating(id),
            name = Songs(c).FirstOrDefault(s => s.ArtistId == id)?.Artist,
            album = Songs(c).Where(s => s.ArtistId == id).Select(s => (s.AlbumId, s.Album, s.Artist)).Distinct()
                .Select(a => new { id = a.AlbumId, name = a.Album, artist = a.Artist, coverArt = Songs(c).FirstOrDefault(s => s.AlbumId == a.AlbumId)?.Cover, musicBrainzId = Mbid(a.AlbumId), userRating = Rating(a.AlbumId) }).ToArray(),
        },
    })));

app.MapGet("/rest/setRating.view", (HttpContext c, string id, int rating) =>
{
    if (rating is < 0 or > 5)
        return Results.Json(Envelope(new { status = "failed", error = new { code = 0, message = $"Invalid rating: {rating}. Must be between 0 and 5" } }));
    if (!Songs(c).Any(s => s.Id == id || s.AlbumId == id || s.ArtistId == id))
        return Results.Json(Envelope(new { status = "failed", error = new { code = 70, message = "data not found" } }));
    if (rating == 0)
        ratings.Remove(id);
    else
        ratings[id] = rating;
    return Results.Json(Ok());
});

app.MapGet("/rest/getOpenSubsonicExtensions.view", () => Results.Json(Envelope(new
{
    openSubsonicExtensions = new[]
    {
        new { name = "songLyrics", versions = new[] { 1 } },
        new { name = "formPost", versions = new[] { 1 } },
        new { name = "indexBasedQueue", versions = new[] { 1 } },
    },
})));

app.MapGet("/rest/getAlbum.view", (HttpContext c, string id) =>
    Results.Json(!Songs(c).Any(s => s.AlbumId == id) ? Missing("Album") : Envelope(new
    {
        status = "ok",
        album = new
        {
            id, musicBrainzId = Mbid(id), userRating = Rating(id),
            name = Songs(c).FirstOrDefault(s => s.AlbumId == id)?.Album,
            song = Songs(c).Where(s => s.AlbumId == id).Select(SongJson).ToArray(),
        },
    })));

object Page(IEnumerable<Song> source, int offset, int count) =>
    source.Skip(offset).Take(count).Select(SongJson).ToArray();

app.MapGet("/rest/getRandomSongs.view", (HttpContext c, int? size) =>
    Results.Json(Envelope(new { status = "ok", randomSongs = new { song = Page(Songs(c).OrderBy(_ => Random.Shared.Next()), 0, size ?? 10) } })));

app.MapGet("/rest/search3.view", (HttpContext c, string? query, int? songCount, int? songOffset) =>
    Results.Json(Envelope(new
    {
        status = "ok",
        searchResult3 = new
        {
            song = Page(Songs(c).Where(s => $"{s.Title} {s.Artist} {s.Album}".Contains(query ?? "", StringComparison.OrdinalIgnoreCase)), songOffset ?? 0, songCount ?? 20),
        },
    })));

app.MapGet("/rest/getSongsByGenre.view", (HttpContext c, string genre, int? count, int? offset) =>
    Results.Json(Envelope(new
    {
        status = "ok",
        songsByGenre = new { song = Page(Songs(c).Where(s => s.Genre.Equals(genre, StringComparison.OrdinalIgnoreCase)), offset ?? 0, count ?? 10) },
    })));

app.MapGet("/rest/getSong.view", (HttpContext c, string id) =>
    Songs(c).FirstOrDefault(s => s.Id == id) is { } found
        ? Results.Json(Envelope(new { status = "ok", song = SongJson(found) }))
        : Results.Json(Envelope(new { status = "failed", error = new { code = 70, message = "Song not found" } })));
app.MapGet("/rest/getStarred2.view", () =>
    Results.Json(Envelope(new { status = "ok", starred2 = new { song = Page(songs.Where(s => starred.Contains(s.Id)), 0, 500) } })));

app.MapGet("/rest/getGenres.view", (HttpContext c) =>
    Results.Json(Envelope(new
    {
        status = "ok",
        genres = new { genre = Songs(c).GroupBy(s => s.Genre).Select(g => new { value = g.Key, songCount = g.Count(), albumCount = 1 }).ToArray() },
    })));

app.MapGet("/rest/stream.view", async (HttpContext c, string id) =>
{
    if (streamDelay > 0)
        await Task.Delay(streamDelay);
    return Songs(c).FirstOrDefault(s => s.Id == id) is { } s
        ? Results.Bytes(MakeWav(s.Seconds), "audio/wav", enableRangeProcessing: true)
        : Results.NotFound();
});

app.MapGet("/rest/getCoverArt.view", (string id) =>
    Results.Bytes(MakePng(id == "cv-1" ? (200, 60, 40) : (40, 120, 200)), "image/png"));

app.Run();

// 8 kHz mono 16-bit PCM sine, with a standard 44-byte RIFF header.
static byte[] MakeWav(int seconds)
{
    const int rate = 8000;
    var n = rate * seconds;
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8);
    w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
    w.Write("data"u8); w.Write(n * 2);
    for (var i = 0; i < n; i++)
        w.Write((short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000));
    return ms.ToArray();
}

// 64x64 solid-colour RGB PNG.
static byte[] MakePng((int r, int g, int b) c)
{
    const int size = 64;
    var raw = new MemoryStream();
    for (var y = 0; y < size; y++)
    {
        raw.WriteByte(0);
        for (var x = 0; x < size; x++) { raw.WriteByte((byte)c.r); raw.WriteByte((byte)c.g); raw.WriteByte((byte)c.b); }
    }
    var z = new MemoryStream();
    using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true)) zs.Write(raw.ToArray());

    var png = new MemoryStream();
    png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    var ihdr = new byte[13];
    ihdr[3] = size; ihdr[7] = size; ihdr[8] = 8; ihdr[9] = 2;
    Chunk(png, "IHDR", ihdr);
    Chunk(png, "IDAT", z.ToArray());
    Chunk(png, "IEND", []);
    return png.ToArray();

    static void Chunk(Stream s, string type, byte[] data)
    {
        var t = Encoding.ASCII.GetBytes(type);
        var len = BitConverter.GetBytes(data.Length); Array.Reverse(len);
        s.Write(len); s.Write(t); s.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (var b in t.Concat(data))
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        var c = BitConverter.GetBytes(~crc); Array.Reverse(c);
        s.Write(c);
    }
}

// every fifth album or so has no year, as real libraries do
static int? MockYear(string id) => id.Sum(ch => ch) is var n && n % 5 == 0 ? null : 1965 + n * 7 % 60;

record Song(string Id, string Title, string Artist, string ArtistId, string Album, string AlbumId, string Genre, int Seconds, bool Starred, string Cover);

// formPost (OpenSubsonic): a POST with form-encoded parameters is the same call as a GET with a query string.
// The fields are merged into the query and the request is handled as a GET, before routing picks an endpoint,
// so every endpoint answers both verbs.
sealed class FormPostFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (ctx, nextMiddleware) =>
        {
            if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.Value?.Contains("/rest/") == true)
            {
                var merged = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(ctx.Request.QueryString.Value);
                if (ctx.Request.HasFormContentType)
                    foreach (var (key, values) in await ctx.Request.ReadFormAsync())
                        merged[key] = Microsoft.Extensions.Primitives.StringValues.Concat(merged.TryGetValue(key, out var old) ? old : default, values);
                ctx.Request.QueryString = new QueryString(Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString("",
                    merged.SelectMany(kv => kv.Value.Select(v => new KeyValuePair<string, string?>(kv.Key, v)))));
                ctx.Request.Method = HttpMethods.Get;
            }
            await nextMiddleware();
        });
        next(app);
    };
}