using System.Diagnostics;
using System.Text.Json.Nodes;

namespace DiscusDesktop.Core.Flick;

/// <summary>What the other rooms are told: this song, on or not, and when its start is (or was) heard here.</summary>
/// <param name="ZeroAt">On <see cref="Rooms.Now"/>'s clock; null when it is not playing, and then <paramref name="Position"/> counts.</param>
public sealed record RoomScene(FlickSong? Song, double? ZeroAt, TimeSpan Position, FlickSong? Next = null, double? NextZeroAt = null);

/// <summary>What a device says about itself: playing, waiting, paused, no-song, error or left, and how far off it is by its own measure.</summary>
public sealed record RoomState(string State, double? OffMs);

/// <summary>What someone pressed on a device that plays along.</summary>
public sealed record RoomRequest(string Action, TimeSpan Position);

/// <summary>Playing in several rooms: this PC leads and the devices follow, over the connection they already have for flicking.
/// The whole format, and what a follower has to do, is in docs/rooms.md.</summary>
public static class Rooms
{
    public const int Version = 1;
    public const int MaxTrimMs = 500;

    /// <summary>This PC's clock for the rooms, in milliseconds. It never jumps and means nothing outside this PC.</summary>
    public static double Now => At(Stopwatch.GetTimestamp());

    public static double At(long timestamp) => timestamp * 1000.0 / Stopwatch.Frequency;

    /// <param name="laterMs">How much later than this PC reckons the device has to play, to sound together with it.</param>
    public static JsonObject Play(string room, long seq, RoomScene scene, double laterMs)
    {
        var message = new JsonObject { ["type"] = "room-play", ["v"] = Version, ["id"] = room, ["seq"] = seq, ["playing"] = scene.ZeroAt is not null };
        if (scene.Song is { } song)
            message["song"] = FlickMessages.Song(song);
        if (scene.ZeroAt is { } zero)
            message["zeroAtMs"] = Math.Round(zero + laterMs, 2);
        else
            message["positionMs"] = (long)scene.Position.TotalMilliseconds;
        if (scene.Next is { } next)
        {
            message["next"] = FlickMessages.Song(next);
            if (scene.NextZeroAt is { } nextZero)
                message["nextZeroAtMs"] = Math.Round(nextZero + laterMs, 2);
        }
        return message;
    }

    public static JsonObject End(string room) => new() { ["type"] = "room-end", ["v"] = Version, ["id"] = room };

    /// <summary>The answer to a device's "clock": its own time back, and when it arrived and left here.</summary>
    public static JsonObject? Clock(JsonObject asked, string id, double arrived) => FlickMessages.Number(asked, "t0") is { } t0
        ? new() { ["type"] = "clock", ["v"] = Version, ["id"] = id, ["t0"] = t0, ["t1"] = Math.Round(arrived, 3), ["t2"] = Math.Round(Now, 3) }
        : null;

    public static RoomState? ReadState(JsonObject m) =>
        FlickMessages.Text(m, "state") is "playing" or "waiting" or "paused" or "no-song" or "error" or "left"
            ? new RoomState(FlickMessages.Text(m, "state")!, FlickMessages.Number(m, "offMs")) : null;

    public static RoomRequest? ReadRequest(JsonObject m) => FlickMessages.Text(m, "action") switch
    {
        "play" or "pause" or "next" or "previous" => new(FlickMessages.Text(m, "action")!, TimeSpan.Zero),
        "seek" when FlickMessages.Number(m, "positionMs") is >= 0 and < 1e10 and var at => new("seek", TimeSpan.FromMilliseconds(at)),
        _ => null,
    };
}

/// <summary>Decides when the rooms need to hear something: at once when the song or its state changes, when the sound here has
/// moved against the clock, and every few seconds otherwise.</summary>
public sealed class RoomPacer
{
    public const double MovedMs = 8, EveryMs = 5000;

    private readonly List<double> _recent = [];
    private object? _what;
    private double? _told;
    private double _toldAt = double.MinValue;

    /// <summary>Forgets what was told, so the next look tells it again (a device joined, or its trim changed).</summary>
    public void Again() => _toldAt = double.MinValue;

    /// <param name="what">Anything that is equal as long as there is nothing new to tell.</param>
    /// <param name="zeroAt">When the song's start is heard, or null while nothing plays.</param>
    /// <returns>Whether to tell the rooms now, and the time to give them.</returns>
    public (bool Tell, double? ZeroAt) Look(object what, double? zeroAt, double now)
    {
        if (!what.Equals(_what) || zeroAt is null != _told is null)
        {
            _recent.Clear();
            _toldAt = double.MinValue;
        }
        _what = what;
        if (zeroAt is { } zero)
        {
            // one reading can be off (a busy PC between asking the speaker and asking the clock): the middle of a few is not
            _recent.Add(zero);
            if (_recent.Count > 5)
                _recent.RemoveAt(0);
            zeroAt = _recent.Order().ElementAt((_recent.Count - 1) / 2);
        }
        if (now - _toldAt < EveryMs && (zeroAt is null || Math.Abs(zeroAt.Value - _told!.Value) <= MovedMs))
            return (false, zeroAt);
        _told = zeroAt;
        _toldAt = now;
        return (true, zeroAt);
    }
}
