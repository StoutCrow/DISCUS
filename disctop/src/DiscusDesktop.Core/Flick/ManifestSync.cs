using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core.Flick;

/// <summary>Portable snapshot of user manifests (mixtapes, diary events, and optional music video payloads)
/// exchanged over LAN or Tailscale via <c>/sync/manifests</c>.</summary>
public sealed record ManifestBundle(
    int Version = 1,
    long ExportedAt = 0,
    IReadOnlyList<Mixtape>? Mixtapes = null,
    IReadOnlyList<DiaryEvent>? DiaryEvents = null,
    IReadOnlyList<JsonObject>? MusicVideos = null);

/// <summary>Serialization and conflict-free merge helpers for <see cref="ManifestBundle"/>.</summary>
public static class ManifestSync
{
    public const string Endpoint = "/sync/manifests";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize(ManifestBundle bundle) => JsonSerializer.Serialize(bundle, Json);

    public static byte[] SerializeBytes(ManifestBundle bundle) => JsonSerializer.SerializeToUtf8Bytes(bundle, Json);

    public static ManifestBundle? Deserialize(string json) => JsonSerializer.Deserialize<ManifestBundle>(json, Json);

    public static ManifestBundle? Deserialize(ReadOnlySpan<byte> utf8) => JsonSerializer.Deserialize<ManifestBundle>(utf8, Json);

    /// <summary>Merges <paramref name="incoming"/> into <paramref name="current"/>, deduplicating by ID/key and keeping
    /// the newer entry on conflict.</summary>
    public static ManifestBundle Merge(ManifestBundle current, ManifestBundle incoming, long? nowMs = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(incoming);
        return new ManifestBundle(
            Version: Math.Max(current.Version, incoming.Version),
            ExportedAt: nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Mixtapes: MergeMixtapes(current.Mixtapes, incoming.Mixtapes),
            DiaryEvents: MergeDiaryEvents(current.DiaryEvents, incoming.DiaryEvents),
            MusicVideos: MergeMusicVideos(current.MusicVideos, incoming.MusicVideos));
    }

    public static List<Mixtape> MergeMixtapes(IEnumerable<Mixtape>? current, IEnumerable<Mixtape>? incoming)
    {
        var byId = new Dictionary<string, Mixtape>(StringComparer.Ordinal);
        foreach (var tape in current ?? [])
        {
            if (string.IsNullOrWhiteSpace(tape.Id))
                continue;
            if (!byId.TryGetValue(tape.Id, out var existing) || tape.ChangedAt > existing.ChangedAt)
                byId[tape.Id] = tape;
        }
        foreach (var tape in incoming ?? [])
        {
            if (string.IsNullOrWhiteSpace(tape.Id))
                continue;
            if (!byId.TryGetValue(tape.Id, out var existing) || tape.ChangedAt > existing.ChangedAt)
                byId[tape.Id] = tape;
        }
        return [.. byId.Values.OrderByDescending(t => t.ChangedAt).ThenBy(t => t.Id, StringComparer.Ordinal)];
    }

    public static List<DiaryEvent> MergeDiaryEvents(IEnumerable<DiaryEvent>? current, IEnumerable<DiaryEvent>? incoming)
    {
        var byId = new Dictionary<string, DiaryEvent>(StringComparer.Ordinal);
        foreach (var ev in current ?? [])
            Put(ev);
        foreach (var ev in incoming ?? [])
            Put(ev);
        return [.. byId.Values
            .OrderByDescending(e => e.Info.Date ?? "", StringComparer.Ordinal)
            .ThenByDescending(e => e.Info.AddedAt ?? 0)
            .ThenBy(e => e.Id, StringComparer.Ordinal)];

        void Put(DiaryEvent ev)
        {
            if (string.IsNullOrWhiteSpace(ev.Id))
                return;
            if (!byId.TryGetValue(ev.Id, out var existing))
            {
                byId[ev.Id] = ev;
                return;
            }
            var newer = ev.Info.ChangedAt > existing.Info.ChangedAt ? ev : existing;
            var pictures = MergePictures(existing.Pictures, ev.Pictures);
            byId[ev.Id] = newer with { Pictures = pictures };
        }
    }

    private static List<DiaryLine> MergePictures(IReadOnlyList<DiaryLine> current, IReadOnlyList<DiaryLine> incoming)
    {
        var byKey = new Dictionary<string, DiaryLine>(StringComparer.Ordinal);
        foreach (var pic in current)
            if (!string.IsNullOrWhiteSpace(pic.Key) && (!byKey.TryGetValue(pic.Key, out var existing) || pic.ChangedAt > existing.ChangedAt))
                byKey[pic.Key] = pic;
        foreach (var pic in incoming)
            if (!string.IsNullOrWhiteSpace(pic.Key) && (!byKey.TryGetValue(pic.Key, out var existing) || pic.ChangedAt > existing.ChangedAt))
                byKey[pic.Key] = pic;
        return [.. byKey.Values.OrderBy(p => p.AddedAt ?? 0).ThenBy(p => p.Picture, StringComparer.Ordinal)];
    }

    public static List<JsonObject>? MergeMusicVideos(IEnumerable<JsonObject>? current, IEnumerable<JsonObject>? incoming)
    {
        if (current is null && incoming is null)
            return null;
        var byKey = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var item in current ?? [])
            Put(item);
        foreach (var item in incoming ?? [])
            Put(item);
        return [.. byKey.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => (JsonObject)byKey[k].DeepClone())];

        void Put(JsonObject item)
        {
            var key = VideoKey(item);
            if (!byKey.TryGetValue(key, out var existing) || VideoTimestamp(item) > VideoTimestamp(existing))
                byKey[key] = item;
        }
    }

    private static string VideoKey(JsonObject item)
    {
        foreach (var name in new[] { "id", "songKey", "key", "trackKey", "url" })
            if (TryGetString(item, name) is { Length: > 0 } value)
                return $"{name}:{value}";
        return item.ToJsonString();
    }

    private static long VideoTimestamp(JsonObject item)
    {
        foreach (var name in new[] { "changedAt", "updatedAt", "addedAt" })
            if (TryGetInt64(item, name) is { } value)
                return value;
        return 0;
    }

    private static string? TryGetString(JsonObject obj, string name)
    {
        foreach (var kv in obj)
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)
                && kv.Value is JsonValue v && v.TryGetValue<string>(out var s))
                return s;
        return null;
    }

    private static long? TryGetInt64(JsonObject obj, string name)
    {
        foreach (var kv in obj)
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase) && kv.Value is JsonValue v)
            {
                if (v.TryGetValue<long>(out var n))
                    return n;
                if (v.TryGetValue<int>(out var i))
                    return i;
            }
        return null;
    }
}
