using System.Text.Json.Nodes;

namespace DiscusDesktop.Core.Flick;

/// <summary>What a phone used as a remote is shown, all but the place in the song.</summary>
/// <param name="Kind">song, radio, podcast or nothing.</param>
/// <param name="Queue">Names this content and order of the queue.</param>
/// <param name="Cover">Names the picture; null when there is none.</param>
public sealed record RemoteScene(string Kind, FlickSong? Song, bool Playing, bool Opening, bool Problem, TimeSpan Length, double Speed,
    int Volume, bool Shuffle, RepeatMode Repeat, int Index, string Queue, int Total, string? Cover);

/// <summary>One thing asked for on the phone. Only what <paramref name="Action"/> needs is filled in.</summary>
public sealed record RemoteRequest(string Action, TimeSpan Position = default, int Level = 0, bool On = false, RepeatMode Repeat = default,
    string Queue = "", int Index = 0, int To = 0);

/// <summary>The phone as a remote for this PC, over the connection it already has for flicking. The whole format, and what
/// the phone has to do, is in docs/remote.md.</summary>
public static class Remote
{
    public const int Version = 1;
    public const int MostSongs = 200; // in one answer
    private const int MostText = 900_000; // of songs or a picture: the phone drops the connection over a longer message than FlickMessages.MaxBytes

    public static JsonObject State(string id, long seq, RemoteScene scene, TimeSpan position)
    {
        var message = Message("remote-state", id);
        message["seq"] = seq;
        message["kind"] = scene.Kind;
        if (scene.Song is { } song)
            message["song"] = FlickMessages.Song(song);
        message["playing"] = scene.Playing;
        message["opening"] = scene.Opening;
        if (scene.Problem)
            message["problem"] = true;
        message["positionMs"] = (long)position.TotalMilliseconds;
        message["durationMs"] = (long)scene.Length.TotalMilliseconds;
        message["speed"] = Math.Round(scene.Speed, 2);
        message["volume"] = scene.Volume;
        message["shuffle"] = scene.Shuffle;
        message["repeat"] = scene.Repeat.ToString().ToLowerInvariant();
        message["index"] = scene.Index;
        message["queue"] = scene.Queue;
        message["total"] = scene.Total;
        if (scene.Cover is not null)
            message["cover"] = scene.Cover;
        return message;
    }

    public static JsonObject Off(string id) => Message("remote-off", id);

    /// <param name="reason">Null when it was done, else queue-changed, nothing or error.</param>
    public static JsonObject Done(string id, string? reason)
    {
        var message = Message("remote-done", id);
        message["ok"] = reason is null;
        if (reason is not null)
            message["reason"] = reason;
        return message;
    }

    /// <summary>The part of the queue a "remote-list" asks for, or as much of it as fits in one message.</summary>
    public static JsonObject Songs(JsonObject asked, string id, IReadOnlyList<Track> queue, string name)
    {
        var from = Math.Min(Whole(asked, "from") ?? 0, queue.Count);
        var count = Math.Min(Whole(asked, "count") ?? MostSongs, MostSongs);
        var message = Message("remote-queue", id);
        message["queue"] = name;
        message["total"] = queue.Count;
        message["from"] = from;
        var songs = new JsonArray();
        var length = 0;
        foreach (var track in queue.Skip(from).Take(count))
        {
            var song = FlickMessages.Song(FlickSongs.ToSend(track));
            if ((length += song.ToJsonString().Length + 1) > MostText)
                break;
            songs.Add((JsonNode)song);
        }
        message["songs"] = songs;
        return message;
    }

    /// <param name="png">Null when the cover asked for is not the current one any more. One too big to send is left out too.</param>
    public static JsonObject Picture(string id, string cover, byte[]? png)
    {
        var message = Message("remote-picture", id);
        message["cover"] = cover;
        if (png is not null && png.Length / 3 * 4 < MostText)
        {
            message["mime"] = "image/png";
            message["data"] = Convert.ToBase64String(png);
        }
        return message;
    }

    /// <summary>Null when it is not one of the things a remote may do, or something it needs is missing or impossible.</summary>
    public static RemoteRequest? ReadRequest(JsonObject m)
    {
        var action = FlickMessages.Text(m, "action");
        switch (action)
        {
            case "play" or "pause" or "next" or "previous":
                return new(action);
            case "seek" when FlickMessages.Number(m, "positionMs") is >= 0 and < 1e10 and var at:
                return new(action, Position: TimeSpan.FromMilliseconds(at));
            case "volume" when FlickMessages.Number(m, "level") is >= 0 and <= 100 and var level:
                return new(action, Level: (int)Math.Round(level));
            case "shuffle" when m["on"] is JsonValue v && v.TryGetValue(out bool on):
                return new(action, On: on);
            case "repeat" when FlickMessages.Text(m, "mode") is "off" or "all" or "one":
                return new(action, Repeat: FlickMessages.Text(m, "mode") switch { "all" => RepeatMode.All, "one" => RepeatMode.One, _ => RepeatMode.Off });
            case "jump" or "remove" when FlickMessages.Text(m, "queue") is { } queue && Whole(m, "index") is { } index:
                return new(action, Queue: queue, Index: index);
            case "move" when FlickMessages.Text(m, "queue") is { } queue && Whole(m, "index") is { } index && Whole(m, "to") is { } to:
                return new(action, Queue: queue, Index: index, To: to);
            default:
                return null;
        }
    }

    private static int? Whole(JsonObject m, string name) =>
        FlickMessages.Number(m, name) is >= 0 and <= int.MaxValue and var n && n == Math.Floor(n) ? (int)n : null;

    private static JsonObject Message(string type, string id) => new() { ["type"] = type, ["v"] = Version, ["id"] = id };
}

/// <summary>Decides when the remotes need a new state: when anything in it changed, when the place is not where counting on
/// from the last one would put it (a jump), and every few seconds.</summary>
public sealed class RemotePacer
{
    private static readonly TimeSpan Jumped = TimeSpan.FromSeconds(1), Every = TimeSpan.FromSeconds(5);

    private RemoteScene? _told;
    private TimeSpan _position, _at;

    /// <param name="now">On any clock that only goes forward.</param>
    public bool Look(RemoteScene scene, TimeSpan position, TimeSpan now)
    {
        var expected = _position + (_told is { Playing: true, Opening: false, Kind: not "radio" } ? (now - _at) * _told.Speed : TimeSpan.Zero);
        if (scene.Equals(_told) && (position - expected).Duration() < Jumped && now - _at < Every)
            return false;
        (_told, _position, _at) = (scene, position, now);
        return true;
    }
}
