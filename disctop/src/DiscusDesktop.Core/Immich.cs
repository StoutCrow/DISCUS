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

    /// <summary>The server's address from what was typed ("192.168.1.5:2283", with or without http or /api), or null.</summary>
    public static Uri? Address(string typed)
    {
        var text = typed.Trim().TrimEnd('/');
        if (text.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
            text = text[..^4];
        if (text.Length > 0 && !text.Contains("://"))
            text = "http://" + text;
        return Uri.TryCreate(text + "/", UriKind.Absolute, out var address) && address.Scheme is "http" or "https" && address.UserInfo.Length == 0
            ? address : null;
    }

    /// <summary>Newest first, a page at a time (from 1): all, of one album, or taken between two times. More says there is a next
    /// page.</summary>
    public async Task<(IReadOnlyList<ImmichItem> Items, bool More)> Search(int page, string? album = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null, CancellationToken ct = default)
    {
        var ask = new Dictionary<string, object> { ["page"] = page, ["size"] = PageSize, ["order"] = "desc" };
        if (album is not null)
            ask["albumIds"] = new[] { album };
        if (from is { } after)
            ask["takenAfter"] = after.UtcDateTime.ToString("O");
        if (to is { } before)
            ask["takenBefore"] = before.UtcDateTime.ToString("O");
        using var reply = await _http.PostAsJsonAsync("api/search/metadata", ask, ct);
        Check(reply);
        using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct));
        var assets = json.RootElement.GetProperty("assets");
        var items = assets.GetProperty("items").EnumerateArray()
            .Where(a => Text(a, "type") is "IMAGE" or "VIDEO")
            .Select(a => new ImmichItem(Id(Text(a, "id")), Text(a, "type") == "VIDEO", Text(a, "originalFileName") ?? "",
                DateTimeOffset.TryParse(Text(a, "fileCreatedAt"), System.Globalization.CultureInfo.InvariantCulture, default, out var at) ? at : null))
            .ToList();
        var more = assets.TryGetProperty("nextPage", out var next) && next.ValueKind != JsonValueKind.Null;
        return (items, more);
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
