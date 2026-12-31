using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>A MusicBrainz recording that may be the song.</summary>
public sealed record SongMatch(string Id, string Title, string Artist, string? Album, string? FirstReleased, TimeSpan? Length)
{
    public string Label => string.Join(" · ", new[]
    {
        Title, Artist, Album, FirstReleased, Length is { } l ? $"{(int)l.TotalMinutes}:{l.Seconds:00}" : null,
        Source.Length > 0 ? "from " + Source : null,
    }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>Empty for MusicBrainz, else who said it.</summary>
    public string Source { get; init; } = "";

    /// <summary>The cover, where the source gives it with the match.</summary>
    public (string Thumb, string Full)? Cover { get; init; }
}

/// <summary>One contributor: role is composer, lyricist, producer, engineer, mixer or performer.</summary>
public sealed record Credit(string Role, string Name, string? Detail = null)
{
    public override string ToString() => Detail is null ? Name : $"{Name} ({Detail})";
}

public sealed record CoverOption(string Caption, string ThumbUrl, string ImageUrl);

public sealed record SongDetails(string? FirstReleased, IReadOnlyList<Credit> Credits, IReadOnlyList<CoverOption> Covers);

public sealed record FoundLyrics(string Text, bool Synced);


/// <summary>Looks a song up on LRCLIB (lyrics), MusicBrainz (dates, credits) and the Cover Art Archive (covers).
/// Only the song's title, artist, album and length are sent.</summary>
public sealed partial class SongInfoClient(HttpClient http)
{

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*(official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|\bHD\b|\b4K\b)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Noise();

    /// <summary>The title without "(Official Video)" and the like.</summary>
    public static string CleanTitle(string title) => Noise().Replace(title, "").Trim() is { Length: > 0 } t ? t : title;

    // ---- lyrics ----

    public async Task<FoundLyrics?> LyricsAsync(string title, string artist, string? album, TimeSpan length, CancellationToken ct = default)
    {
        var q = $"track_name={Esc(CleanTitle(title))}" + (string.IsNullOrWhiteSpace(artist) ? "" : $"&artist_name={Esc(artist)}");
        var seconds = (int)Math.Round(length.TotalSeconds);
        var exact = $"https://lrclib.net/api/get?{q}&duration={seconds}" + (string.IsNullOrWhiteSpace(album) ? "" : $"&album_name={Esc(album)}");
        if (seconds > 0 && !string.IsNullOrWhiteSpace(artist) && await JsonAsync(exact, ct) is { } hit && LyricsOf(hit) is { Synced: true } found)
            return found;
        if (await JsonAsync($"https://lrclib.net/api/search?{q}", ct) is not { ValueKind: JsonValueKind.Array } list)
            return null;
        // only versions of the same length: another edit's timestamps would drift
        return list.EnumerateArray()
            .Where(e => seconds <= 0 || Math.Abs((Num(e, "duration") ?? -999) - seconds) <= 2)
            .Select(LyricsOf)
            .OfType<FoundLyrics>()
            .OrderByDescending(l => l.Synced && seconds > 0)
            .FirstOrDefault();
    }

    private static FoundLyrics? LyricsOf(JsonElement e) =>
        Str(e, "syncedLyrics") is { Length: > 0 } s ? new FoundLyrics(s, true)
        : Str(e, "plainLyrics") is { Length: > 0 } p ? new FoundLyrics(p, false)
        : null;

    // ---- MusicBrainz ----

    /// <summary>Up to five recordings by this artist with this title, closest length first.</summary>
    public async Task<IReadOnlyList<SongMatch>> MatchesAsync(string title, string artist, TimeSpan length, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title))
            return [];
        // "A; B" artist lists: the first name is enough
        var query = $"recording:\"{Lucene(CleanTitle(title))}\""
            + (string.IsNullOrWhiteSpace(artist) ? "" : $" AND artist:\"{Lucene(artist.Split(';')[0].Trim())}\"");
        if (await MbAsync($"recording?query={Esc(query)}&limit=25&fmt=json", ct) is not { } root || !root.TryGetProperty("recordings", out var list))
            return [];
        return list.EnumerateArray()
            .Where(r => (Num(r, "score") ?? 0) >= 85 && Str(r, "id") is not null)
            .Select(r => new SongMatch(
                Str(r, "id")!,
                Str(r, "title") ?? title,
                ArtistCredit(r) ?? artist,
                Items(r, "releases").Select(x => Str(x, "title")).FirstOrDefault(),
                Str(r, "first-release-date") is { Length: > 0 } d ? d : null,
                Num(r, "length") is { } ms ? TimeSpan.FromMilliseconds(ms) : null))
            .OrderBy(m => m.Length is { } l && Math.Abs((l - length).TotalSeconds) <= 3 ? 0 : 1)
            .ThenBy(m => m.FirstReleased is null ? 1 : 0)
            .ThenBy(m => m.FirstReleased, StringComparer.Ordinal)
            .Take(5)
            .ToList();
    }

    /// <summary>Release date, contributors and cover choices for one recording.</summary>
    public async Task<SongDetails> DetailsAsync(string recordingId, CancellationToken ct = default, bool withCovers = true)
    {
        if (string.IsNullOrWhiteSpace(recordingId))
            return new SongDetails(null, [], []);
        var url = $"recording/{Uri.EscapeDataString(recordingId)}?inc=artist-credits+releases+release-groups+artist-rels+work-rels+work-level-rels&fmt=json";
        if (await MbAsync(url, ct) is not { } r)
            return new SongDetails(null, [], []);

        var credits = new List<Credit>();
        foreach (var rel in Items(r, "relations"))
        {
            AddCredit(credits, rel);
            if (rel.TryGetProperty("work", out var work))
                foreach (var w in Items(work, "relations"))
                    AddCredit(credits, w);
        }

        var covers = new List<CoverOption>();
        // one release per release group, oldest first: these are the different sleeves the song came out in
        var groups = Items(r, "releases")
            .Where(x => withCovers && x.TryGetProperty("release-group", out _))
            .OrderBy(x => Str(x, "date") is { Length: > 0 } d ? d : "9999", StringComparer.Ordinal)
            .GroupBy(x => Str(x.GetProperty("release-group"), "id"))
            .Where(g => g.Key is not null)
            .Take(8);
        foreach (var g in groups)
        {
            var group = g.First().GetProperty("release-group");
            if (await JsonAsync($"https://coverartarchive.org/release-group/{Esc(g.Key!)}", ct) is not { } art)
                continue;
            var front = Items(art, "images").FirstOrDefault(i => i.TryGetProperty("front", out var f) && f.ValueKind == JsonValueKind.True);
            if (front.ValueKind != JsonValueKind.Object || !front.TryGetProperty("thumbnails", out var thumbs))
                continue;
            var thumb = Str(thumbs, "250") ?? Str(thumbs, "small");
            var full = Str(thumbs, "1200") ?? Str(thumbs, "500") ?? Str(front, "image");
            if (thumb is null || full is null)
                continue;
            var year = Str(group, "first-release-date") is { Length: >= 4 } d ? d[..4] : null;
            covers.Add(new CoverOption(string.Join(", ", new[] { Str(group, "title"), year }.Where(s => s is not null)), Https(thumb), Https(full)));
        }

        var date = Str(r, "first-release-date") is { Length: > 0 } first ? first : null;
        return new SongDetails(date, credits.Distinct().ToList(), covers);
    }

    private static void AddCredit(List<Credit> credits, JsonElement rel)
    {
        if (!rel.TryGetProperty("artist", out var artist) || Str(artist, "name") is not { } name)
            return;
        var type = Str(rel, "type");
        var detail = string.Join(", ", Items(rel, "attributes").Select(a => a.GetString()));
        Credit? credit = type switch
        {
            "composer" or "writer" => new Credit("composer", name),
            "lyricist" => new Credit("lyricist", name),
            "producer" => new Credit("producer", name),
            "engineer" or "recording" or "audio" or "sound" => new Credit("engineer", name),
            "mix" => new Credit("mixer", name),
            "vocal" => new Credit("performer", name, detail.Length > 0 ? detail : "vocals"),
            "instrument" => new Credit("performer", name, detail.Length > 0 ? detail : null),
            "performer" => new Credit("performer", name),
            _ => null,
        };
        if (credit is not null)
            credits.Add(credit);
    }

    public async Task<byte[]> ImageAsync(string url, CancellationToken ct = default)
    {
        using var response = await SendAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    // ---- plumbing ----


    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", Agent);
        return await http.SendAsync(request, ct);
    }

    /// <summary>Null for "not found"; other failures throw.</summary>
    private async Task<JsonElement?> JsonAsync(string url, CancellationToken ct)
    {
        using var response = await SendAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.Clone();
    }

    private static string Esc(string s) => Uri.EscapeDataString(s);

    private static string Lucene(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Https(string url) => url.StartsWith("http://", StringComparison.Ordinal) ? "https://" + url[7..] : url;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string? ArtistCredit(JsonElement e) =>
        string.Concat(Items(e, "artist-credit").Select(a => Str(a, "name") + Str(a, "joinphrase"))) is { Length: > 0 } s ? s : null;
}
