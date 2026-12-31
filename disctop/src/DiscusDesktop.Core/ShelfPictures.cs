using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>Pictures of things on the shelves from free places that need no account: Wikimedia Commons, for what has a Wikidata number, and
/// the Cover Art Archive, for a disc whose release is known. Kept on this PC with who made each, which Commons asks to be shown.
/// Not for use from several threads.</summary>
public sealed partial class ShelfPictures
{
    /// <param name="Page">Where it is from, to open. <paramref name="Credit"/>: who made it and its license.</param>
    /// <param name="AskedAt">When it was asked for, ms since 1970 UTC; with none found it is asked again after two months.</param>
    public sealed record About(string? Page, string? Credit, long AskedAt);

    private const long Again = 60L * 24 * 3600 * 1000;

    private readonly string _folder, _file;
    private readonly Dictionary<string, About> _known;

    public ShelfPictures(string settingsDir)
    {
        _folder = Path.Combine(settingsDir, "shelf-pictures");
        _file = Path.Combine(_folder, "about.json");
        _known = KeptJson.Read<Dictionary<string, About>>(_file, out _) ?? [];
    }

    [GeneratedRegex("^(Q[1-9][0-9]{0,11}|release-[0-9a-f-]{36})$")]
    private static partial Regex Shape();

    /// <summary>What a disc's picture is kept under.</summary>
    public static string? Release(string? id) => id is null ? null : $"release-{id.ToLowerInvariant()}";

    /// <summary>The file, or null.</summary>
    public string? Of(string? key) => key is not null && Shape().IsMatch(key) && Path.Combine(_folder, key + ".jpg") is var path && File.Exists(path) ? path : null;

    public About? Source(string? key) => Of(key) is null ? null : _known.GetValueOrDefault(key!);

    public bool Needs(string? key) => key is not null && Shape().IsMatch(key) && Of(key) is null
        && !(_known.TryGetValue(key, out var a) && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - a.AskedAt < Again);

    /// <summary>Looks for the picture of a Wikidata item or a release. Throws an HttpRequestException when the place cannot be reached, so it
    /// is asked again.</summary>
    /// <param name="shrink">Makes the small copy to keep from a file, or null when it is no picture.</param>
    public async Task<bool> FindAsync(HttpClient http, string key, Func<string, byte[]?> shrink, CancellationToken ct = default)
    {
        if (!Shape().IsMatch(key))
            return false;
        string? url, page = null, credit = null;
        if (key.StartsWith("release-", StringComparison.Ordinal))
            (url, page, credit) = ($"https://coverartarchive.org/release/{key[8..]}/front-500", $"https://musicbrainz.org/release/{key[8..]}", "Cover Art Archive");
        else
        {
            var image = (await TitleLookup.FactsAsync(http, key, OwnedTitle.Tech, ct)).Image;
            (url, page, credit) = image is null ? (null, null, null) : Commons(await TitleLookup.AskAsync(http, "https://commons.wikimedia.org/w/api.php?action=query&format=json"
                + "&prop=imageinfo&iiprop=url%7Cextmetadata&iiurlwidth=500&iiextmetadatafilter=Artist%7CLicenseShortName&titles=" + Uri.EscapeDataString("File:" + image), ct));
        }
        var made = url is null ? null : await GetAsync(http, url, shrink, ct);
        Directory.CreateDirectory(_folder);
        if (made is not null)
            await File.WriteAllBytesAsync(Path.Combine(_folder, key + ".jpg"), made, ct);
        _known[key] = new About(made is null ? null : page, made is null ? null : credit, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        OwnedTitles.Write(_file, _file + ".tmp", JsonSerializer.Serialize(_known));
        return made is not null;
    }

    private async Task<byte[]?> GetAsync(HttpClient http, string url, Func<string, byte[]?> shrink, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop/1.0 (desktop music player)");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        Directory.CreateDirectory(_folder);
        var raw = Path.Combine(_folder, "new.tmp");
        await File.WriteAllBytesAsync(raw, await response.Content.ReadAsByteArrayAsync(ct), ct);
        try
        {
            return await Task.Run(() => shrink(raw), ct);
        }
        finally
        {
            File.Delete(raw);
        }
    }

    /// <summary>The address, page and credit in an answer of Commons; nothing without a license, since it could not be shown rightly.</summary>
    public static (string? Url, string? Page, string? Credit) Commons(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (TitleLookup.Path(doc.RootElement, "query", "pages") is not { ValueKind: JsonValueKind.Object } pages)
            return default;
        foreach (var file in pages.EnumerateObject())
        {
            if (TitleLookup.Path(file.Value, "imageinfo") is not { ValueKind: JsonValueKind.Array } infos || infos.GetArrayLength() == 0)
                continue;
            string? Text(params string[] path) => TitleLookup.Path(infos[0], path) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
            if (Text("thumburl") is not { } url || !url.StartsWith("https://", StringComparison.Ordinal) || Text("extmetadata", "LicenseShortName", "value") is not { Length: > 0 } license)
                continue;
            var artist = Plain(Text("extmetadata", "Artist", "value"));
            return (url, Text("descriptionurl"), $"Picture: {(artist.Length > 0 ? artist : "unknown author")}, {Plain(license)}, Wikimedia Commons");
        }
        return default;
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex("\\s+")]
    private static partial Regex Space();

    private static string Plain(string? html) => Space().Replace(WebUtility.HtmlDecode(Tag().Replace(html ?? "", " ")), " ").Trim() is var text && text.Length > 80 ? text[..80] + "\u2026" : text;
}
