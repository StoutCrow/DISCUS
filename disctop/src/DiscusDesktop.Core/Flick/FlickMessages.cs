using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiscusDesktop.Core.Flick;

/// <summary>One song of a queue sent between phone and PC. Nothing in it says where the file or the server is.</summary>
public sealed record FlickSong(string? TrackId, string? Mbid, string Title, string Artist, string Album, double DurationSec);

/// <summary>A queue sent from one device to the other, in play order, with the place in it.</summary>
public sealed record FlickHandoff(string Id, int Index, long PositionMs, bool Playing, RepeatMode Repeat, IReadOnlyList<FlickSong> Songs);

/// <summary>The receiver's answer: Ok only once it plays (or is loaded), else why not.</summary>
public sealed record FlickResult(bool Ok, int Skipped = 0, string? Reason = null)
{
    public static FlickResult Failed(string reason) => new(false, 0, reason);
}

public static class FlickMessages
{
    public const int MaxBytes = 1024 * 1024;
    public const int MaxSongs = 1000;
    private const int MaxText = 500; // characters of one title, artist, album or id

    public static JsonObject Handoff(FlickHandoff h) => new()
    {
        ["type"] = "handoff", ["v"] = 1, ["id"] = h.Id, ["index"] = h.Index, ["positionMs"] = h.PositionMs, ["playing"] = h.Playing,
        ["repeat"] = h.Repeat.ToString().ToLowerInvariant(),
        ["songs"] = new JsonArray([.. h.Songs.Select(s => (JsonNode)Song(s))]),
    };

    public static JsonObject Song(FlickSong s)
    {
        var song = new JsonObject { ["title"] = s.Title, ["artist"] = s.Artist, ["album"] = s.Album, ["durationSec"] = Math.Round(s.DurationSec) };
        if (!string.IsNullOrEmpty(s.TrackId))
            song["trackId"] = s.TrackId;
        if (!string.IsNullOrEmpty(s.Mbid))
            song["mbid"] = s.Mbid;
        return song;
    }

    public static JsonObject Result(string id, FlickResult r)
    {
        var message = new JsonObject { ["type"] = "handoff-result", ["id"] = id, ["ok"] = r.Ok };
        if (r.Ok)
            message["skipped"] = r.Skipped;
        else
            message["reason"] = r.Reason ?? "error";
        return message;
    }

    /// <summary>Null when the message is not a usable handoff (no songs, too many, or a place outside them).</summary>
    public static FlickHandoff? ReadHandoff(JsonObject m)
    {
        if (Text(m, "id") is not { Length: > 0 } id || m["songs"] is not JsonArray { Count: > 0 and <= MaxSongs } list)
            return null;
        var songs = new List<FlickSong>(list.Count);
        foreach (var node in list)
        {
            if (node is not JsonObject s || Text(s, "title") is not { } title)
                return null;
            songs.Add(new FlickSong(Text(s, "trackId"), Text(s, "mbid"), title, Text(s, "artist") ?? "", Text(s, "album") ?? "",
                Number(s, "durationSec") is { } seconds && seconds is >= 0 and < 1e7 ? seconds : 0));
        }
        var index = Number(m, "index") ?? 0;
        var position = Number(m, "positionMs") ?? 0;
        if (index < 0 || index >= songs.Count || position is < 0 or > 1e10)
            return null;
        var repeat = Text(m, "repeat") switch { "all" => RepeatMode.All, "one" => RepeatMode.One, _ => RepeatMode.Off };
        return new FlickHandoff(id, (int)index, (long)position, Flag(m, "playing"), repeat, songs);
    }

    public static FlickResult ReadResult(JsonObject m) => Flag(m, "ok")
        ? new FlickResult(true, (int)Math.Clamp(Number(m, "skipped") ?? 0, 0, MaxSongs))
        : FlickResult.Failed(Text(m, "reason") is "song-not-found" or "busy" ? Text(m, "reason")! : "error");

    public static JsonObject? Parse(ReadOnlySpan<byte> utf8)
    {
        try
        {
            return JsonNode.Parse(utf8) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static string? Text(JsonObject m, string name)
    {
        try
        {
            return m[name] is JsonValue v && v.TryGetValue(out string? text) && text.Length <= MaxText ? text : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return null; // broken text, or the same name twice
        }
    }

    public static double? Number(JsonObject m, string name) =>
        m[name] is JsonValue v && v.TryGetValue(out double number) && double.IsFinite(number) ? number : null;

    private static bool Flag(JsonObject m, string name) => m[name] is JsonValue v && v.TryGetValue(out bool on) && on;
}
