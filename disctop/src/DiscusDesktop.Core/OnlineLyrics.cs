using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Core;

/// <summary>Lyrics looked up on free lyric sites: lrc.red, LRCLIB, Unison and LyricsPlus. The song's title, artist, album and length are
/// sent. Words with their own times are preferred, when the site's song is surely this one. What comes back is kept as one small file per
/// song in the app's own folder, so a song is asked about once; without word times it is asked about again after a month.
/// Nothing is written to the server or into music files.</summary>
public sealed partial class OnlineLyrics(string folder, HttpClient http, Func<DateTime>? now = null)
{
    private const string Red = "lrc.red", Lrclib = "lrclib.net", Unison = "unison.boidu.dev", Plus = "lyricsplus.binimum.org";
    private const string Mark = "[source:", None = "none", Own = "own", Unsure = "[unsure:yes]";
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromDays(30), SiteLimit = TimeSpan.FromSeconds(8);
    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);
    private readonly SemaphoreSlim _one = new(1); // one song at a time, whoever asks
    private readonly Dictionary<string, DateTime> _pausedUntil = []; // sites that asked for a pause

    /// <summary>Where the files with sure word times are copied to for the phone app, which looks for the same names. Null: nowhere.</summary>
    public string? ShareFolder { get; set; }

    /// <summary>Copies what was found before there was a folder to share it in.</summary>
    public void ShareKept()
    {
        try
        {
            if (ShareFolder is not null && Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFiles(folder, "*.lrc"))
                    if (Saved(file) is { } text)
                        Share(file, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tried again the next time the app starts
        }
    }

    // only when it differs, so the folder is not sent to the phone again and again
    private void Share(string file, string text)
    {
        if (ShareFolder is not { } share || !WordTag().IsMatch(text) || text.Contains(Unsure))
            return;
        try
        {
            var copy = Path.Combine(share, Path.GetFileName(file));
            if (Saved(copy) == text || HandLyrics.IsHand(copy)) // what the user timed stays
                return;
            Directory.CreateDirectory(share);
            File.WriteAllText(copy, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // the lyrics still show here; copied at a later start
        }
    }

    private sealed record Found(Lyrics Lyrics, string Credit, bool Sure)
    {
        public int Rank => Lyrics.HasWords && Sure ? 4 : Lyrics.Synced && Sure ? 3 : Lyrics.HasWords ? 2 : Lyrics.Synced ? 1 : 0;
    }

    /// <summary>How long the two main sites want to be left alone.</summary>
    public TimeSpan Busy
    {
        get
        {
            lock (_pausedUntil)
                return new[] { Red, Lrclib }.Select(s => _pausedUntil.GetValueOrDefault(s) - _now()).Append(TimeSpan.Zero).Max();
        }
    }

    /// <summary>Whether this song need not be asked about now, and whether its words have times.</summary>
    public (bool Settled, bool Words) Look(Track track) =>
        CanAsk(track) ? FileOf(track) is var file && Saved(file) is { } kept && IsSettled(kept, file) ? (true, HasWords(kept)) : (false, false) : (true, false);

    /// <summary>The song has its own word times, from the server or the file: it is never asked about.</summary>
    public void KeepOwn(Track track) => Keep(FileOf(track), $"{Mark}{Own}]");

    /// <summary>Null when there are none. Throws <see cref="HttpRequestException"/> when the sites could not be asked, and nothing is
    /// kept then.</summary>
    public async Task<Lyrics?> FindAsync(Track track, CancellationToken ct = default)
    {
        if (!CanAsk(track))
            return null;
        var file = FileOf(track);
        if (Saved(file) is { } settled && !settled.StartsWith($"{Mark}{Own}]", StringComparison.Ordinal) && IsSettled(settled, file))
            return Read(settled);
        await _one.WaitAsync(ct);
        try
        {
            var kept = Saved(file); // may have been asked about while this waited
            if (kept is not null && !kept.StartsWith($"{Mark}{Own}]", StringComparison.Ordinal) && IsSettled(kept, file))
                return Read(kept);
            var (best, answered, complete) = await AskAsync(track, ct);
            if (!answered && best is null)
                return kept is { Length: > 0 } && Read(kept) is { } old ? old : throw new HttpRequestException("The lyric sites could not be asked.");
            var text = best is null ? $"{Mark}{None}]" : $"{Mark}{best.Credit}]\n{(best.Sure ? "" : Unsure + "\n")}{best.Lyrics.ToLrc()}";
            if (complete || best is { Rank: 4 })
                Keep(file, text);
            return Read(text);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>What was found for the song before; never asks a site.</summary>
    public Lyrics? Kept(Track track) => Saved(FileOf(track)) is { } text ? Read(text) : null;

    private static bool CanAsk(Track track) => !string.IsNullOrWhiteSpace(track.Title) && !string.IsNullOrWhiteSpace(track.Artist);

    // files from before there were several sites have no mark: asked about once more
    private bool IsSettled(string kept, string file) =>
        kept.StartsWith(Mark, StringComparison.Ordinal) && (HasWords(kept) && !kept.Contains(Unsure) || _now() - File.GetLastWriteTimeUtc(file) < AskAgainAfter);

    private static bool HasWords(string kept) => kept.StartsWith($"{Mark}{Own}]", StringComparison.Ordinal) || WordTag().IsMatch(kept);

    [GeneratedRegex(@"<\d+:\d\d\.\d+>")]
    private static partial Regex WordTag();

    private static Lyrics? Read(string kept)
    {
        var credit = kept.StartsWith(Mark, StringComparison.Ordinal) && kept.IndexOf(']') is > 0 and var end ? kept[Mark.Length..end] : null;
        return LrcParser.Parse(kept) is { } lyrics && lyrics.Lines.Any(l => l.Text.Length > 0) ? lyrics with { Credit = credit, Unsure = kept.Contains(Unsure) } : null;
    }

    private async Task<(Found? Best, bool Answered, bool Complete)> AskAsync(Track track, CancellationToken ct)
    {
        Found? best = null;
        string? isrc = null;
        async Task<bool> Ask(string site, Func<CancellationToken, Task<Found?>> ask)
        {
            lock (_pausedUntil)
                if (_pausedUntil.GetValueOrDefault(site) > _now())
                    return false;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(SiteLimit);
            try
            {
                if (await ask(limit.Token) is { } found && (best is null || found.Rank > best.Rank))
                    best = found;
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or XmlException or InvalidOperationException or IOException
                || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                return false;
            }
        }

        var red = await Ask(Red, async c =>
        {
            (isrc, var found) = await RedAsync(track, c);
            return found;
        });
        if (best is { Rank: 4 })
            return (best, true, true);
        var lrclib = await Ask(Lrclib, c => LrclibAsync(track, c));
        await Ask(Unison, c => UnisonAsync(track, isrc, c));
        if (best is null or { Rank: < 2 })
            await Ask(Plus, c => PlusAsync(track, c));
        return (best, red || lrclib, red && lrclib);
    }

    private async Task<JsonDocument?> JsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if ((int)response.StatusCode is 429 or 503 or 402 or 403)
            lock (_pausedUntil)
                _pausedUntil[new Uri(url).Host] = _now() + (response.Headers.RetryAfter?.Delta
                    ?? ((int)response.StatusCode is 402 or 403 ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(5)));
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    private static string Query(Track track, string title) =>
        $"{title}={Uri.EscapeDataString(SongInfoClient.CleanTitle(track.Title))}&artist={Uri.EscapeDataString(track.Artist!)}"
        + (string.IsNullOrWhiteSpace(track.Album) ? "" : $"&album={Uri.EscapeDataString(track.Album)}")
        + (track.Duration > TimeSpan.Zero ? $"&duration={Math.Round(track.Duration.TotalSeconds)}" : "");

    // ---- the sites ----

    private async Task<(string? Isrc, Found? Found)> RedAsync(Track track, CancellationToken ct)
    {
        using var match = await JsonAsync($"https://{Red}/match.json?{Query(track, "track")}", ct);
        if (match is null || LyricSites.Items(match.RootElement, "hits").Take(8).FirstOrDefault(h => IsSame(track, h)) is not { ValueKind: JsonValueKind.Object } hit
            || LyricSites.Str(hit, "isrc") is not { } isrc || !isrc.All(char.IsAsciiLetterOrDigit))
            return default;
        using var song = await JsonAsync($"https://{Red}/s/{isrc}.song.json", ct);
        if (song is null || LyricSites.FromRed(song.RootElement) is not { } lyrics)
            return (isrc, null);
        var byModel = song.RootElement.TryGetProperty("byModel", out var m) && m.ValueKind == JsonValueKind.True;
        return (isrc, new Found(lyrics, Red, !byModel)); // times set by a program can be seconds off
    }

    private async Task<Found?> LrclibAsync(Track track, CancellationToken ct)
    {
        using var list = await JsonAsync($"https://{Lrclib}/api/search?track_name={Uri.EscapeDataString(SongInfoClient.CleanTitle(track.Title))}&artist_name={Uri.EscapeDataString(track.Artist!)}", ct);
        if (list is null || Pick(list.RootElement, track.Duration.TotalSeconds) is not { } text || LrcParser.Parse(text) is not { } lyrics)
            return null;
        return new Found(lyrics, "LRCLIB", true);
    }

    private async Task<Found?> UnisonAsync(Track track, string? isrc, CancellationToken ct)
    {
        using var answer = await JsonAsync($"https://{Unison}/lyrics?{Query(track, "song")}", ct);
        if (answer is null || !answer.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !SameName(track, LyricSites.Str(data, "song"), LyricSites.Str(data, "artist")) || LyricSites.Str(data, "lyrics") is not { } text)
            return null;
        var lyrics = LyricSites.Str(data, "format") == "ttml" ? LyricSites.FromTtml(text) : LrcParser.Parse(text);
        if (lyrics is null || !Fits(lyrics, track))
            return null;
        var by = data.TryGetProperty("submitter", out var s) && s.ValueKind == JsonValueKind.Object ? LyricSites.Str(s, "displayName") : null;
        by = by is null ? "" : string.Concat(by.Where(c => !char.IsControl(c) && c is not ('[' or ']'))).Trim();
        // the site gives no length: only the same recording is sure
        return new Found(lyrics, by.Length > 0 ? $"Unison, by {by}" : "Unison", isrc is not null && isrc == LyricSites.Str(data, "isrc"));
    }

    private async Task<Found?> PlusAsync(Track track, CancellationToken ct)
    {
        using var answer = await JsonAsync($"https://{Plus}/v2/lyrics/get?{Query(track, "title")}", ct);
        return answer is not null && LyricSites.FromPlus(answer.RootElement) is { } lyrics && Fits(lyrics, track) ? new Found(lyrics, "LyricsPlus", false) : null; // it does not say which song it found
    }

    // ---- is it this song? ----

    private static bool IsSame(Track track, JsonElement hit)
    {
        var apart = Math.Abs((LyricSites.Num(hit, "duration") ?? -999) - track.Duration.TotalSeconds);
        var album = Bare(LyricSites.Str(hit, "album"));
        var mine = Bare(track.Album);
        var sameAlbum = album.Length > 0 && mine.Length > 0 && (album.Contains(mine) || mine.Contains(album));
        return SameName(track, LyricSites.Str(hit, "title"), LyricSites.Str(hit, "artist")) && apart <= (sameAlbum ? 2 : 1);
    }

    private static bool SameName(Track track, string? title, string? artist)
    {
        if (title is null || artist is null || Bare(title) != Bare(track.Title))
            return false;
        var names = Names().Split(track.Artist!).Select(Bare).Where(n => n.Length > 0).ToHashSet();
        return Bare(artist) == Bare(track.Artist) || Names().Split(artist).Select(Bare).Any(names.Contains);
    }

    /// <summary>Letters and digits only, without "(feat. ...)", "- Remastered 2011" and the like. "(Live)" and "(Video Version)" stay: they are other recordings.</summary>
    private static string Bare(string? name) =>
        string.Concat(Extra().Replace(name ?? "", "").ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit));

    [GeneratedRegex(@"\s*[\(\[]((feat|ft|with)\b[^\)\]]*|[^\)\]]*\b(official|remaster(ed)?|lyrics?|HD|4K)\b[^\)\]]*|(music )?(video|audio|visuali[sz]er))[\)\]]|\s+(feat|ft)\.\s.*$|\s+-\s+[^-]*\bremaster(ed)?\b[^-]*$", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();

    [GeneratedRegex(@"\s*[;,/&]\s*|\s+(?:feat|ft)\.?\s+|\s+and\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Names();

    private static bool Fits(Lyrics lyrics, Track track) =>
        !lyrics.Synced || track.Duration <= TimeSpan.Zero || lyrics.Lines.Max(l => l.Time ?? TimeSpan.Zero) is var last && last <= track.Duration && last >= track.Duration * 0.4;

    /// <summary>Only a version of the same length: another edit's times would drift. Synced first; without a known length, plain only.</summary>
    private static string? Pick(JsonElement list, double seconds)
    {
        if (list.ValueKind != JsonValueKind.Array)
            return null;
        var fits = list.EnumerateArray().Where(e => seconds <= 0 || Math.Abs((LyricSites.Num(e, "duration") ?? -999) - seconds) <= 2).ToList();
        string? First(string name) => fits.Select(e => LyricSites.Str(e, name)).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        return (seconds > 0 ? First("syncedLyrics") : null) ?? First("plainLyrics");
    }

    // ---- the files ----

    private void Keep(string file, string text)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // shown this time, asked again next time
        }
        Share(file, text);
    }

    private static string? Saved(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // by what the song is called, so the same song from the server and from this PC share one
    private string FileOf(Track t)
    {
        string Named(Track x) => Path.Combine(folder, NameOf(x, (int)x.Duration.TotalSeconds));
        var file = Named(t);
        return t.Copy is { } copy && !File.Exists(file) && Named(copy) is var other && File.Exists(other) ? other : file;
    }

    public static string NameOf(Track t, int seconds) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{t.Artist}\n{t.Title}\n{t.Album}\n{seconds}"))) + ".lrc";
}
