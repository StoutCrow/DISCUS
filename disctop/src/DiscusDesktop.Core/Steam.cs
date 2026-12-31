using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>A game in a Steam account. <paramref name="Minutes"/>: played in all, or null when never played or not known.</summary>
public sealed record SteamGame(long AppId, string Title, int? Minutes = null)
{
    /// <summary>The game's upright picture. Not every game has one there; its name shows then.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Cover => $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{AppId}/library_600x900.jpg";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Store => $"https://store.steampowered.com/app/{AppId}/";
}

/// <summary>What went wrong, in words for the person. Never holds the key.</summary>
public sealed class SteamException(string message) : Exception(message);

/// <summary>Reads owned games with the person's own Web API key (IPlayerService/GetOwnedGames). The key goes in a header, never in
/// an address, where it would end up in errors and logs.</summary>
public sealed partial class SteamClient(HttpClient http, string key, string root = "https://api.steampowered.com/")
{
    /// <summary>For this client only: following a redirect would hand the key to another address.</summary>
    public static HttpClient NewHttp() => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>A key is 32 letters a to f and digits.</summary>
    public static bool IsKey(string text) => KeyShape().IsMatch(text);

    /// <summary>The 64-bit Steam ID in what was typed (the number, or a profile address), or null.</summary>
    public static string? IdIn(string typed) => IdShape().Match(typed.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The Steam ID of a typed number, profile address or custom profile name.</summary>
    public async Task<string> FindIdAsync(string typed, CancellationToken ct = default)
    {
        if (IdIn(typed) is { } id)
            return id;
        var name = NameShape().Match(typed.Trim()) is { Success: true } m ? m.Groups[1].Value
            : throw new SteamException("That is not a Steam ID or a link to a Steam profile.");
        using var doc = await AskAsync($"ISteamUser/ResolveVanityURL/v1/?vanityurl={Uri.EscapeDataString(name)}", ct);
        return Response(doc).TryGetProperty("steamid", out var found) && found.ValueKind == JsonValueKind.String && IdIn(found.GetString()!) is { } known ? known
            : throw new SteamException($"Steam knows no profile called {name}.");
    }

    public async Task<IReadOnlyList<SteamGame>> GamesAsync(string steamId, CancellationToken ct = default)
    {
        using var doc = await AskAsync($"IPlayerService/GetOwnedGames/v1/?steamid={steamId}&include_appinfo=true&include_played_free_games=true", ct);
        var response = Response(doc);
        // an account whose games may not be seen gets an empty answer, not an error
        if (!response.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array)
            return response.TryGetProperty("game_count", out var count) && count.ValueKind == JsonValueKind.Number && count.GetInt32() == 0 ? []
                : throw new SteamException("Steam did not show the games of this account. Check the Steam ID, and in Steam under Edit Profile, Privacy Settings, set Game details to Public.");
        return games.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Object)
            .Select(g => (Id: g.TryGetProperty("appid", out var id) && id.TryGetInt64(out var n) ? n : 0,
                Name: g.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()!.Trim() : "",
                Minutes: g.TryGetProperty("playtime_forever", out var played) && played.ValueKind == JsonValueKind.Number && played.TryGetInt32(out var m) && m > 0 ? m : (int?)null))
            .Where(g => g.Id > 0 && g.Name.Length > 0).DistinctBy(g => g.Id).Select(g => new SteamGame(g.Id, g.Name, g.Minutes))
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static JsonElement Response(JsonDocument doc) =>
        doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.Object ? r
            : throw new SteamException("Steam answered in a way Disctop does not understand.");

    private async Task<JsonDocument> AskAsync(string path, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, root + path);
            request.Headers.Add("x-webapi-key", key);
            using var answer = await http.SendAsync(request, ct);
            if (!answer.IsSuccessStatusCode)
                throw new SteamException(answer.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Steam did not accept the key. Copy it again from Steam's key page.",
                    HttpStatusCode.TooManyRequests => "Steam says there were too many requests. Try again later.",
                    _ => $"Steam could not answer now (error {(int)answer.StatusCode}). Try again later.",
                });
            return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));
        }
        catch (HttpRequestException)
        {
            throw new SteamException("Could not reach Steam. Check your connection.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SteamException("Steam did not answer in time.");
        }
        catch (JsonException)
        {
            throw new SteamException("Steam answered in a way Disctop does not understand.");
        }
    }

    [GeneratedRegex("^[0-9A-Fa-f]{32}$")]
    private static partial Regex KeyShape();

    [GeneratedRegex(@"^(?:(?:https?://)?steamcommunity\.com/profiles/)?(7656\d{13})/?$", RegexOptions.IgnoreCase)]
    private static partial Regex IdShape();

    [GeneratedRegex(@"^(?:(?:https?://)?steamcommunity\.com/id/)?([A-Za-z0-9_-]{2,64})/?$", RegexOptions.IgnoreCase)]
    private static partial Regex NameShape();
}

/// <summary>The games last read from Steam, kept on this PC, and the list of names and minutes played the phone may show
/// (docs/owned-discs.md, "Steam games"). Neither holds the key or the Steam ID.</summary>
public sealed class SteamList
{
    private const string Type = "discus-steam";

    private sealed record Kept(long ReadAt, List<SteamGame> Games);

    private sealed record Head(string Type, int Version, string Device, string Name, long ReadAt);

    private readonly string _own, _device;
    private readonly string? _root;
    private Kept? _kept;

    public SteamList(string settingsDir, string? sharedRoot, bool share)
    {
        _own = Path.Combine(settingsDir, "steam-games.json");
        _root = string.IsNullOrWhiteSpace(sharedRoot) ? null : sharedRoot;
        _device = HistoryFiles.DeviceId(Path.Combine(settingsDir, "device-id.txt"));
        _kept = KeptJson.Read<Kept>(_own, out _);
        Share(share);
    }

    public IReadOnlyList<SteamGame> Games => _kept?.Games ?? [];

    public DateTimeOffset? ReadAt => _kept is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(_kept.ReadAt);

    private string? SharedFile => _root is null ? null : Path.Combine(HistoryFiles.FolderIn(_root, "discs"), $"steam-{_device}.jsonl");

    /// <summary>Keeps a list just read. Throws an IOException when it cannot be written.</summary>
    public void Keep(IReadOnlyList<SteamGame> games, bool share)
    {
        var kept = new Kept(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), [.. games]);
        KeptJson.Write(_own, kept);
        _kept = kept;
        Share(share);
    }

    /// <summary>Forgets the games, here and in the synced folder. False when the phone's list could not be deleted now; it is tried
    /// again whenever the list is opened.</summary>
    public bool Forget()
    {
        File.Delete(_own);
        _kept = null;
        return Share(false);
    }

    /// <summary>Writes the phone's list, or deletes it. False when that could not be done now.</summary>
    public bool Share(bool on)
    {
        if (SharedFile is not { } file)
            return true;
        try
        {
            if (!on || _kept is null)
            {
                if (!Directory.Exists(_root))
                    return false;
                if (File.Exists(file))
                    File.Delete(file);
                return true;
            }
            if (!Directory.Exists(_root))
                return false;
            var text = JsonSerializer.Serialize(new Head(Type, 1, _device, "PC", _kept.ReadAt), OwnedTitles.Json) + "\n"
                + string.Concat(_kept.Games.Select(g => JsonSerializer.Serialize(new { g.AppId, g.Title, g.Minutes }, OwnedTitles.Json) + "\n"));
            if (!File.Exists(file) || File.ReadAllText(file) != text)
                OwnedTitles.Write(file, Path.Combine(Path.GetDirectoryName(file)!, $"~syncthing~steam-{_device}.tmp"), text);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
