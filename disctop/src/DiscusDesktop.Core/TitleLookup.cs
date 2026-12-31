using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>A movie, game, board game or console Wikidata knows under a name.</summary>
public sealed record TitleMatch(string Id, string Title, string About, int? Year)
{
    /// <summary>Whether its description says it is a show, not a film.</summary>
    public bool Tv => About.Contains("series", StringComparison.OrdinalIgnoreCase) || About.Contains("television program", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Finds one by name on Wikidata, whose data is free to use (CC0) and needs no account. Only the typed
/// name is sent.</summary>
public static partial class TitleLookup
{
    public static async Task<IReadOnlyList<TitleMatch>> FindAsync(HttpClient http, string kind, string name, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.wikidata.org/w/api.php?action=wbsearchentities&language=en&uselang=en"
            + $"&type=item&limit=50&format=json&search={Uri.EscapeDataString(name)}");
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop/1.0 (desktop music player)"); // one without a name is refused
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(ct), kind);
    }

    /// <summary>TMDB's number for a movie (P4947) or show (P4983) as Wikidata has it, or null. Kept on this PC only, like the poster:
    /// nothing TMDB numbers goes in a shared file.</summary>
    public static async Task<int?> TmdbAsync(HttpClient http, string item, bool tv, CancellationToken ct = default)
    {
        if (!ItemShape().IsMatch(item))
            return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.wikidata.org/w/api.php?action=wbgetclaims&format=json"
            + $"&entity={item}&property={(tv ? "P4983" : "P4947")}");
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop/1.0 (desktop music player)");
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return Tmdb(await response.Content.ReadAsStringAsync(ct), tv);
    }

    public static int? Tmdb(string json, bool tv)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("claims", out var claims) || !claims.TryGetProperty(tv ? "P4983" : "P4947", out var list)
            || list.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var claim in list.EnumerateArray())
            if (claim.TryGetProperty("mainsnak", out var snak) && snak.TryGetProperty("datavalue", out var value)
                && value.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String
                && int.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                return id;
        return null;
    }

    [GeneratedRegex(@"^Q[1-9][0-9]{0,11}$")]
    private static partial Regex ItemShape();

    /// <summary>Those of this kind in an answer. Its one-line descriptions ("1984 film directed by David Lynch") say which.</summary>
    public static IReadOnlyList<TitleMatch> Parse(string json, string kind)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("search", out var found) || found.ValueKind != JsonValueKind.Array)
            return [];
        static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var (is_, not) = kind switch
        {
            OwnedTitle.Game => (Game(), NotGame()),
            OwnedTitle.BoardGame => (BoardGame(), NotBoardGame()),
            OwnedTitle.Console => (Console(), NotConsole()),
            OwnedTitle.Tech => (Device(), NotDevice()),
            _ => (Movie(), NotMovie()),
        };
        return found.EnumerateArray().Select(e => (Id: Str(e, "id"), Title: Str(e, "label"), About: Str(e, "description") ?? ""))
            .Where(e => e.Id is not null && e.Title is not null && is_.IsMatch(e.About) && !not.IsMatch(e.About))
            .Select(e => new TitleMatch(e.Id!, e.Title!, e.About,
                Year().Match(e.About) is { Success: true } y ? int.Parse(y.Value, CultureInfo.InvariantCulture) : null))
            .ToList();
    }

    [GeneratedRegex(@"\b(film|movie|miniseries|television series|TV series|television program)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Movie();

    [GeneratedRegex(@"\b(film|movie) (series|franchise|director|producer|actor|actress|festival|studio|score|soundtrack|character|company|critic)\b|\b(character|episode|season|soundtrack|album|song) (in|of|from|to|by)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotMovie();

    [GeneratedRegex(@"\bvideo games?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Game();

    [GeneratedRegex(@"\bvideo games? (series|franchise|character|developer|publisher|company|console|mod|soundtrack|designer|genre)\b|\b(character|soundtrack|album) (in|of|from|to)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotGame();

    [GeneratedRegex(@"\b(board|card|tabletop|dice|miniatures?|party|strategy) games?\b", RegexOptions.IgnoreCase)]
    private static partial Regex BoardGame();

    [GeneratedRegex(@"\bvideo games?\b|\bgames? (series|franchise|designer|publisher|company|club|convention)\b|\b(film|album|episode|character)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotBoardGame();

    [GeneratedRegex(@"\bconsole\b|\bhandheld\b", RegexOptions.IgnoreCase)]
    private static partial Regex Console();

    [GeneratedRegex(@"\bseries of\b|\b(format|service|software|emulates?|emulator|operating system|company|character)\b|\bvideo game (developed|for|by)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotConsole();

    [GeneratedRegex(@"\b(smart|mobile |cell |flip |feature |camera )?phones?\b|\b(computer|laptop|notebook|tablet|console|handheld|headphones|earphones|earbuds|headset|loudspeaker|speaker|amplifier|turntable|boombox|camera|camcorder|smartwatch|watch|printer|monitor|television|router|calculator|PDA|e-reader|game controller|gamepad|peripheral|accessory|keyboard|projector|receiver|recorder)\b|\b(media|music|audio|cassette|CD|DVD|MP3|Blu-ray|digital|portable|record|video) player\b", RegexOptions.IgnoreCase)]
    private static partial Regex Device();

    [GeneratedRegex(@"\b(series|line|family|brand|type|class) of\b|\b(company|manufacturer|corporation|software|operating system|app|application|service|emulator|format|character|film|movie|album|song|single|episode|novel|book|magazine|website|person|actor|singer|scientist|museum|store|programming language|virus|science|concept)\b|\bvideo games?\b(?! (console|controller|system|peripheral|accessory))", RegexOptions.IgnoreCase)]
    private static partial Regex NotDevice();

    [GeneratedRegex(@"\b(18[89]|19\d|20\d)\d\b")]
    private static partial Regex Year();
}
