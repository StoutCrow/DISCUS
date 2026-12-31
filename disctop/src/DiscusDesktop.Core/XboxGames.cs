using System.Globalization;
using System.Net;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>A game from Xbox Live (OpenXBL <c>player/titleHistory</c>).</summary>
public sealed record XboxGame(
    string TitleId,
    string? ModernTitleId,
    string Title,
    string Device,
    DateTimeOffset? LastTimePlayed = null,
    int? Minutes = null);

/// <summary>What went wrong talking to OpenXBL, in words for the person. Never holds the API key.</summary>
public sealed class XboxException(string message) : Exception(message);

/// <summary>Reads Xbox Live title history using the person's own OpenXBL API key (<c>X-Authorization</c>).</summary>
public sealed class XboxClient(HttpClient http, string apiKey, string root = "https://xbl.io/api/v2/")
{
    private readonly string _root = root.EndsWith('/') ? root : root + "/";

    /// <summary>For this client only: following a redirect would hand the API key to another host.</summary>
    public static HttpClient NewHttp() => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<IReadOnlyList<XboxGame>> TitleHistoryAsync(CancellationToken ct = default)
    {
        using var doc = await AskAsync("player/titleHistory", ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("titles", out var titles)
            || titles.ValueKind != JsonValueKind.Array)
            throw new XboxException("OpenXBL answered in a way Disctop does not understand.");

        var byId = new Dictionary<string, XboxGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in titles.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString()?.Trim() ?? ""
                : "";
            if (name.Length == 0)
                continue;

            var titleId = ReadId(item, "titleId") ?? OwnedTitle.Plain(name);
            var modernTitleId = ReadId(item, "modernTitleId");
            var device = MapDevices(item);
            var lastPlayed = ReadLastPlayed(item);
            var minutes = ReadMinutes(item);

            byId.TryAdd(titleId, new XboxGame(titleId, modernTitleId, name, device, lastPlayed, minutes));
        }

        return byId.Values
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    internal static string MapDevice(string? device) => device?.Trim().ToLowerInvariant() switch
    {
        "xboxseries" or "xbox series" or "xbox series x" or "xbox series s" or "scarlett" => "Xbox Series X",
        "xboxone" or "xbox one" or "durango" => "Xbox One",
        "xbox360" or "xbox 360" or "xenon" => "Xbox 360",
        "pc" or "win32" or "windows" => "PC",
        "xbox" => "Xbox",
        _ => "Xbox",
    };

    private static string MapDevices(JsonElement item)
    {
        if (!item.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
            return "Xbox";

        var mapped = devices.EnumerateArray()
            .Where(d => d.ValueKind == JsonValueKind.String)
            .Select(d => MapDevice(d.GetString()))
            .ToList();
        if (mapped.Count == 0)
            return "Xbox";

        foreach (var preferred in new[] { "Xbox Series X", "Xbox One", "Xbox 360", "PC", "Xbox" })
            if (mapped.Contains(preferred, StringComparer.Ordinal))
                return preferred;
        return mapped[0];
    }

    private static string? ReadId(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
            return null;
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString()?.Trim() is { Length: > 0 } s ? s : null,
            JsonValueKind.Number => prop.GetRawText(),
            _ => null,
        };
    }

    private static DateTimeOffset? ReadLastPlayed(JsonElement item) =>
        item.TryGetProperty("titleHistory", out var hist) && hist.ValueKind == JsonValueKind.Object
            && hist.TryGetProperty("lastTimePlayed", out var ltp) && ltp.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(ltp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : null;

    private static int? ReadMinutes(JsonElement item)
    {
        if (TryInt(item, "minutesPlayed", out var top) && top > 0)
            return top;
        if (item.TryGetProperty("stats", out var stats))
        {
            if (stats.ValueKind == JsonValueKind.Object)
            {
                if ((TryInt(stats, "MinutesPlayed", out var m) || TryInt(stats, "minutesPlayed", out m)) && m > 0)
                    return m;
            }
            else if (stats.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in stats.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                        continue;
                    var statName = entry.TryGetProperty("name", out var sn) && sn.ValueKind == JsonValueKind.String ? sn.GetString()
                        : entry.TryGetProperty("statName", out var sn2) && sn2.ValueKind == JsonValueKind.String ? sn2.GetString() : null;
                    if (string.Equals(statName, "MinutesPlayed", StringComparison.OrdinalIgnoreCase)
                        && TryInt(entry, "value", out var v) && v > 0)
                        return v;
                }
            }
        }
        return null;
    }

    private static bool TryInt(JsonElement obj, string propName, out int value)
    {
        value = 0;
        if (!obj.TryGetProperty(propName, out var prop))
            return false;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value))
            return true;
        if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;
        return false;
    }

    private async Task<JsonDocument> AskAsync(string path, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _root + path);
            request.Headers.Add("X-Authorization", apiKey);
            request.Headers.Add("Accept", "application/json");
            using var answer = await http.SendAsync(request, ct);
            if (!answer.IsSuccessStatusCode)
                throw new XboxException(answer.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Xbox Live (OpenXBL) did not accept the API key.",
                    HttpStatusCode.TooManyRequests => "OpenXBL says there were too many requests. Try again later.",
                    _ => $"OpenXBL could not answer now (error {(int)answer.StatusCode}). Try again later.",
                });
            return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));
        }
        catch (HttpRequestException)
        {
            throw new XboxException("Could not reach OpenXBL. Check your connection.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new XboxException("OpenXBL did not answer in time.");
        }
        catch (JsonException)
        {
            throw new XboxException("OpenXBL answered in a way Disctop does not understand.");
        }
    }
}

/// <summary>Merges Xbox Live games and play minutes into <see cref="OwnedTitles"/> and <see cref="TitleNotes"/>.</summary>
public static class XboxSync
{
    public static (int Added, int TimesUpdated, int Total) Sync(IReadOnlyList<XboxGame> games, OwnedTitles titles, TitleNotes notes)
    {
        var existing = titles.All()
            .Where(t => t.Kind == OwnedTitle.Game)
            .Select(t => (Format: OwnedTitle.Plain(t.Format), Title: OwnedTitle.Plain(t.Title)))
            .ToHashSet();

        var added = 0;
        foreach (var game in games)
        {
            var key = (OwnedTitle.Plain(game.Device), OwnedTitle.Plain(game.Title));
            if (existing.Add(key))
            {
                titles.Add(new OwnedTitle(OwnedTitle.Game, game.Device, game.Title));
                added++;
            }
        }

        var timesUpdated = 0;
        if (games.Any(g => g.Minutes is > 0))
        {
            var book = new TitleBook(titles.All(), [], notes);
            foreach (var game in games.Where(g => g.Minutes is > 0))
            {
                var work = book.Of(new OwnedTitle(OwnedTitle.Game, game.Device, game.Title));
                var current = work.Times.FirstOrDefault(t => OwnedTitle.Plain(t.Name) == "xbox")?.Minutes;
                if (current != game.Minutes)
                {
                    notes.Set(work, [TitleNote.Time("Xbox", game.Minutes!.Value)]);
                    timesUpdated++;
                }
            }
        }

        return (added, timesUpdated, games.Count);
    }
}
