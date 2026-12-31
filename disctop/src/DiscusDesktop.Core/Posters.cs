using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>What went wrong, in words for the person. Never holds the token. <paramref name="refused"/>: TMDB did not take it.</summary>
public sealed class PosterException(string message, bool refused = false) : Exception(message)
{
    public bool Refused => refused;
}

/// <summary>Finds posters on TMDB with the person's own API Read Access Token. The token goes in a header, never in an address.
/// Only titles and years are sent.</summary>
public sealed partial class PosterClient(HttpClient http, string token, string root = PosterClient.Api)
{
    public const string Api = "https://api.themoviedb.org/", Pictures = "https://image.tmdb.org/";

    /// <summary>The long token, not the short key beside it, which could only go in an address.</summary>
    public static bool IsToken(string text) => TokenShape().IsMatch(text);

    /// <summary>Throws a <see cref="PosterException"/> when TMDB does not take the token.</summary>
    public async Task CheckAsync(CancellationToken ct = default) => (await AskAsync("3/configuration", ct)).Dispose();

    /// <summary>The path of the poster at TMDB, or null when it has none that is surely this one's.</summary>
    /// <param name="tmdb">TMDB's own number for it, from Wikidata: then the name need not match, which the edition or a typo may
    /// keep it from doing.</param>
    public async Task<string?> FindAsync(OwnedTitle title, CancellationToken ct = default, int? tmdb = null)
    {
        var tv = title.Tv == true;
        if (tmdb is > 0)
        {
            using var known = await AskAsync($"3/{(tv ? "tv" : "movie")}/{tmdb}", ct, missingIsNone: true);
            if (known.RootElement.ValueKind == JsonValueKind.Object && known.RootElement.TryGetProperty("poster_path", out var p)
                && p.ValueKind == JsonValueKind.String && IsPath(p.GetString()!))
                return p.GetString();
        }
        // the name as typed, then the other one it goes by
        foreach (var called in new[] { title.Title, title.Aka }.OfType<string>().Where(n => n.Trim().Length > 0))
            if (await FindByNameAsync(called, title.Year, tv, ct) is { } found)
                return found;
        return null;
    }

    private async Task<string?> FindByNameAsync(string title, int? year, bool tv, CancellationToken ct)
    {
        // the disc of a season is named after it, but TMDB lists the show, from its first year on
        var name = tv ? Season().Replace(title, "") is { Length: > 0 } show ? show : title : title;
        var search = $"3/search/{(tv ? "tv" : "movie")}?include_adult=false&query={Uri.EscapeDataString(name)}";
        if (!tv && year is { } y)
        {
            using var dated = await AskAsync($"{search}&year={y}", ct);
            if (Pick(dated, name, year, tv) is { } found)
                return found;
        }
        using var any = await AskAsync(search, ct);
        return Pick(any, name, year, tv);
    }

    private static string? Pick(JsonDocument answer, string name, int? year, bool tv)
    {
        if (answer.RootElement.ValueKind != JsonValueKind.Object || !answer.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
            throw new PosterException("TMDB answered in a way Disctop does not understand.");
        static string Str(JsonElement e, string field) => e.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var wanted = OwnedTitle.Plain(name);
        // a wrong poster is worse than none, so the name has to be the same
        var same = results.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
            .Where(e => new[] { "title", "original_title", "name", "original_name" }.Any(f => Str(e, f) is { Length: > 0 } n && OwnedTitle.Plain(n) == wanted))
            .Select(e => (Path: Str(e, "poster_path"), Year: Str(e, tv ? "first_air_date" : "release_date") is { Length: >= 4 } d
                && int.TryParse(d[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : (int?)null))
            .Where(e => IsPath(e.Path)).ToList();
        return year is not { } about ? same.FirstOrDefault().Path
            : tv ? same.Where(e => e.Year is null || e.Year <= about).OrderByDescending(e => e.Year).FirstOrDefault().Path // the newest show that had begun
            : same.Where(e => e.Year is { } y && Math.Abs(y - about) <= 1).OrderBy(e => Math.Abs(e.Year!.Value - about)).FirstOrDefault().Path; // countries differ by a year
    }

    internal static bool IsPath(string path) => PathShape().IsMatch(path);

    /// <param name="missingIsNone">A number TMDB does not know (404) answers an empty object rather than failing.</param>
    private async Task<JsonDocument> AskAsync(string path, CancellationToken ct, bool missingIsNone = false)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, root + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var answer = await http.SendAsync(request, ct);
            if (missingIsNone && answer.StatusCode == HttpStatusCode.NotFound)
                return JsonDocument.Parse("{}");
            if (!answer.IsSuccessStatusCode)
                throw answer.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new PosterException("TMDB did not accept the token. Copy it again from TMDB's API page.", refused: true),
                    HttpStatusCode.TooManyRequests => new PosterException("TMDB says there were too many requests. Try again later."),
                    _ => new PosterException($"TMDB could not answer now (error {(int)answer.StatusCode}). Try again later."),
                };
            return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));
        }
        catch (HttpRequestException)
        {
            throw new PosterException("Could not reach TMDB. Check your connection.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PosterException("TMDB did not answer in time.");
        }
        catch (JsonException)
        {
            throw new PosterException("TMDB answered in a way Disctop does not understand.");
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{20,}$")]
    private static partial Regex TokenShape();

    [GeneratedRegex(@"^/[A-Za-z0-9_-]+\.(jpg|jpeg|png)$", RegexOptions.IgnoreCase)]
    private static partial Regex PathShape();

    [GeneratedRegex(@"[\s,:(\-]*\b(the )?((complete|entire|first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|eleventh|twelfth|final) )*(seasons?|series)\b\s*(one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|[\d\s,&\-]*)\)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Season();
}

/// <summary>Where the posters are at TMDB, on this PC only. Its terms allow keeping what it says for six months at most, so older
/// lines are thrown away and asked for again. The pictures themselves are not saved.</summary>
public sealed class PosterList
{
    private sealed record Line(string? Path, DateTime At);

    private static readonly TimeSpan Keep = TimeSpan.FromDays(150), AskAgain = TimeSpan.FromDays(30);

    private readonly string _file;
    private readonly Func<DateTime> _now;
    private readonly Dictionary<string, Line> _lines;
    private readonly bool _unreadable;

    public PosterList(string settingsDir, Func<DateTime>? now = null)
    {
        _file = Path.Combine(settingsDir, "posters.json");
        _now = now ?? (() => DateTime.UtcNow);
        _lines = KeptJson.Read<Dictionary<string, Line>>(_file, out _unreadable) ?? [];
        Expire();
    }

    private static string Key(OwnedTitle t) => $"{(t.Tv == true ? "tv" : "movie")}|{OwnedTitle.Plain(t.Title)}|{t.Year}";

    /// <summary>The picture's path at TMDB, or null.</summary>
    public string? Of(OwnedTitle t) => _lines.GetValueOrDefault(Key(t))?.Path;

    /// <summary>Whether TMDB should be asked about it: never asked, too long ago, or it had none a month ago.</summary>
    public bool Needs(OwnedTitle t) => !_lines.TryGetValue(Key(t), out var line) || line.Path is null && _now() - line.At > AskAgain;

    public void Set(OwnedTitle t, string? path) => _lines[Key(t)] = new Line(path, _now());

    /// <summary>Throws an IOException when it cannot be written; the posters then still show until Disctop is closed.</summary>
    public void Save()
    {
        if (!_unreadable)
            KeptJson.Write(_file, _lines);
    }

    /// <summary>Forgets everything TMDB said.</summary>
    public void Forget()
    {
        _lines.Clear();
        File.Delete(_file);
        File.Delete(_file + ".bad");
    }

    /// <summary>Throws away what was kept too long. Also done when the list is opened.</summary>
    public void Expire()
    {
        // a clock that was wrong when a line was written must not keep it for longer
        var old = _lines.Where(l => l.Value is null || _now() - l.Value.At > Keep || l.Value.At > _now().AddDays(1) || l.Value.Path is { } p && !PosterClient.IsPath(p))
            .Select(l => l.Key).ToList();
        if (old.Count == 0)
            return;
        foreach (var key in old)
            _lines.Remove(key);
        try
        {
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // written with the next one found
        }
    }
}
