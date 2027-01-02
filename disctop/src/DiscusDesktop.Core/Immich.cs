using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>A photo or video on an Immich server.</summary>
public sealed record ImmichItem(string Id, bool Video, string Name, DateTimeOffset? Taken);

public sealed record ImmichAlbum(string Id, string Name, int Count);

/// <summary>Reads from the person's own Immich server (https://immich.app) with an API key that needs asset.read, asset.view
/// and album.read. Nothing is uploaded, changed or deleted.</summary>
public sealed class ImmichClient : IDisposable
{
    public const int PageSize = 100;
    private readonly HttpClient _http;

    public ImmichClient(Uri server, string key, HttpMessageHandler? handler = null)
    {
        // no redirects: .NET would take the key along to wherever one points
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = server, Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.Add("x-api-key", key);
    }

    /// <summary>The server's address from what was typed or pasted ("192.168.1.5:2283", or a page of its web app), or null.
    /// Immich is always at the root of its address, so any path is a page and is dropped.</summary>
    public static Uri? Address(string typed)
    {
        var text = typed.Trim();
        if (text.Length > 0 && !text.Contains("://"))
            text = "http://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" && address.UserInfo.Length == 0
            ? new Uri(address.GetLeftPart(UriPartial.Authority) + "/") : null;
    }

    /// <summary>Newest first, a page at a time: all, of one album, or taken between two times. Next is what to pass for the page
    /// after, null at the end. Needs Immich 3.2 or newer.</summary>
    public async Task<(IReadOnlyList<ImmichItem> Items, string? Next)> Search(string? cursor = null, string? album = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null, CancellationToken ct = default)
    {
        var filter = new Dictionary<string, object>();
        if (album is not null)
            filter["albumIds"] = new { any = new[] { album } };
        var taken = new Dictionary<string, string>();
        if (from is { } after)
            taken["gte"] = Moment(after);
        if (to is { } before)
            taken["lt"] = Moment(before);
        if (taken.Count > 0)
            filter["takenAt"] = taken;
        var ask = new Dictionary<string, object> { ["size"] = PageSize, ["orderBy"] = new { field = "fileCreatedAt", direction = "desc" } };
        if (filter.Count > 0)
            ask["filter"] = filter;
        if (cursor is not null)
            ask["cursor"] = cursor;
        using var reply = await _http.PostAsJsonAsync("api/search/metadata", ask, ct);
        Check(reply);
        using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct));
        var assets = json.RootElement.GetProperty("assets");
        var items = assets.GetProperty("items").EnumerateArray()
            // not the binned, the locked, or the moving half of a live photo
            .Where(a => Text(a, "type") is "IMAGE" or "VIDEO" && Text(a, "visibility") is not ("hidden" or "locked")
                        && !(a.TryGetProperty("isTrashed", out var binned) && binned.ValueKind == JsonValueKind.True))
            .Select(a => new ImmichItem(Id(Text(a, "id")), Text(a, "type") == "VIDEO", Text(a, "originalFileName") ?? "",
                DateTimeOffset.TryParse(Text(a, "fileCreatedAt"), System.Globalization.CultureInfo.InvariantCulture, default, out var at) ? at : null))
            .ToList();
        return (items, Text(assets, "nextCursor"));

        static string Moment(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<ImmichAlbum>> Albums(CancellationToken ct = default)
    {
        using var reply = await _http.GetAsync("api/albums", ct);
        Check(reply);
        using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct));
        return [.. json.RootElement.EnumerateArray()
            .Select(a => new ImmichAlbum(Id(Text(a, "id")), Text(a, "albumName") ?? "",
                a.TryGetProperty("assetCount", out var n) && n.TryGetInt32(out var count) ? count : 0))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>A small copy, or with <paramref name="large"/> one the size of a screen.</summary>
    public async Task<byte[]> Picture(string id, bool large, CancellationToken ct = default)
    {
        using var reply = await _http.GetAsync($"api/assets/{Id(id)}/thumbnail?size={(large ? "preview" : "thumbnail")}", ct);
        Check(reply);
        return await reply.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task Video(string id, string into, CancellationToken ct = default)
    {
        using var reply = await _http.GetAsync($"api/assets/{Id(id)}/video/playback", HttpCompletionOption.ResponseHeadersRead, ct);
        Check(reply);
        await using var file = File.Create(into);
        await reply.Content.CopyToAsync(file, ct);
    }

    private static string? Text(JsonElement at, string name) =>
        at.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // an id becomes part of an address, so only the shape Immich gives
    private static string Id(string? id) => Guid.TryParse(id, out var guid) ? guid.ToString() : throw new InvalidDataException("Not an Immich id.");

    private static void Check(HttpResponseMessage reply)
    {
        if (reply.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new HttpRequestException("Immich refused the API key, or the key lacks a permission (asset.read, asset.view, album.read).");
        reply.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();
}
