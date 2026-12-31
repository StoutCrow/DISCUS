using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>A book Open Library knows. <paramref name="Year"/> is when the work first came out, not the edition.</summary>
public sealed record BookMatch(string Title, string By, int? Year, int? Cover, int? Pages)
{
    public string About => string.Join(" · ", new[] { By, Year?.ToString() }.Where(s => !string.IsNullOrEmpty(s)));
}

/// <summary>Finds a book by its ISBN or title on Open Library, which is free and needs no account. Only that is sent.</summary>
public static class BookLookup
{
    public const string Api = "https://openlibrary.org/", Pictures = "https://covers.openlibrary.org/";

    /// <summary>The 13 digits of an ISBN as typed or scanned, or null when it is not one. A 5-digit price code after it is dropped.</summary>
    public static string? Isbn(string typed)
    {
        var text = new string(typed.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        if (text.Length == 18)
            text = text[..13];
        if (text.Length == 10 && text[..9].All(char.IsAsciiDigit) && (char.IsAsciiDigit(text[9]) || text[9] == 'X'))
        {
            var sum = text.Select((c, i) => (c == 'X' ? 10 : c - '0') * (10 - i)).Sum();
            return sum % 11 == 0 ? "978" + text[..9] + Check("978" + text[..9]) : null;
        }
        // 9790 is printed music, which is not a book
        return text.Length == 13 && text.All(char.IsAsciiDigit) && (text.StartsWith("978", StringComparison.Ordinal)
            || text.StartsWith("979", StringComparison.Ordinal) && text[3] != '0') && text[12] == Check(text[..12]) ? text : null;
    }

    private static char Check(string twelve) => (char)('0' + (10 - twelve.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10) % 10);

    /// <summary>The books with this ISBN, or by this title.</summary>
    public static async Task<IReadOnlyList<BookMatch>> FindAsync(HttpClient http, string asked, CancellationToken ct = default, string api = Api)
    {
        var isbn = Isbn(asked);
        var found = Parse(await GetAsync(http, $"{api}search.json?q={Uri.EscapeDataString(isbn is null ? asked : "isbn:" + isbn)}"
            + "&limit=10&fields=key,title,author_name,first_publish_year,cover_i,number_of_pages_median", ct) ?? "{}");
        if (isbn is null || found.Count == 0)
            return found;
        try
        {
            // the edition in hand has its own number of pages
            if (await GetAsync(http, $"{api}isbn/{isbn}.json", ct) is { } text)
            {
                using var edition = JsonDocument.Parse(text);
                if (Number(edition.RootElement, "number_of_pages") is { } pages)
                    return found.Select(b => b with { Pages = pages }).ToList();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            // extra: the usual number of pages stays
        }
        return found;
    }

    /// <summary>Null when there is no such page.</summary>
    private static async Task<string?> GetAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop/1.0 (desktop music player)");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public static IReadOnlyList<BookMatch> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
            return [];
        return docs.EnumerateArray()
            .Where(d => d.ValueKind == JsonValueKind.Object && d.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
            .Select(d => new BookMatch(d.GetProperty("title").GetString()!,
                d.TryGetProperty("author_name", out var names) && names.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", names.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()).Distinct().Take(4)) : "",
                Number(d, "first_publish_year"), Number(d, "cover_i"), Number(d, "number_of_pages_median")))
            .ToList();
    }

    private static int? Number(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n > 0 ? n : null;
}

/// <summary>The pictures of books, kept in a folder: Open Library's by its number, an audiobook's own by the audiobook.</summary>
public sealed class BookCovers(string folder)
{
    private readonly HashSet<int> _none = []; // asked for in this run and not there

    private string Path_(string name) => Path.Combine(folder, name + ".jpg");

    public string? Of(int? cover) => cover is { } n && File.Exists(Path_($"{n}")) ? Path_($"{n}") : null;

    public bool Needs(int? cover) => cover is { } n && !_none.Contains(n) && Of(cover) is null;

    /// <summary>False when there is no picture. Throws what the network or the disk throws.</summary>
    public async Task<bool> GetAsync(HttpClient http, int cover, CancellationToken ct = default, string pictures = BookLookup.Pictures)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{pictures}b/id/{cover}-M.jpg?default=false");
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop/1.0 (desktop music player)");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _none.Add(cover);
            return false;
        }
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(6 * 1024 * 1024, ct);
        Keep($"{cover}", await response.Content.ReadAsByteArrayAsync(ct));
        return true;
    }

    /// <summary>Where the picture went.</summary>
    public string Keep(string name, byte[] picture)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path_(name) + ".tmp", picture);
        File.Move(Path_(name) + ".tmp", Path_(name), overwrite: true);
        return Path_(name);
    }

    public string? Kept(string name) => File.Exists(Path_(name)) ? Path_(name) : null;
}