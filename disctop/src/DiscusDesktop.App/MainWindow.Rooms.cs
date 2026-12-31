using System.Text.Json.Nodes;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.App;

// Playing in several rooms: what plays here also plays, in step, on paired devices picked under the speaker button.
// This PC leads and never adjusts itself; the devices follow (docs/rooms.md).
public partial class MainWindow
{
    private readonly DispatcherTimer _roomTick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly List<FlickPhone> _rooms = []; // picked, also while one is out of reach
    private readonly Dictionary<string, RoomState> _roomStates = []; // by device; none until it has answered
    private readonly RoomPacer _roomPacer = new();
    private string _room = "";
    private long _roomSeq;
    private float _speedBefore = 1;
    private Track? _roomLacks; // said once per song

    /// <summary>A room joined, left or said how it is doing.</summary>
    internal event Action? RoomsChanged;

    internal IReadOnlyList<FlickPhone> RoomsPicked => _rooms;

    private void InitRooms()
    {
        _roomTick.Tick += (_, _) => TellRooms();
        _playback.Changed += TellRooms;
        FlickChanged += RoomsConnectionChanged;
        Closing += (_, e) =>
        {
            if (!e.Cancel)
                CloseRooms();
        };
    }

    /// <summary>The part of the speaker menu about other devices.</summary>
    private void AddRooms(List<(string Text, Action Run)> items)
    {
        var here = PhonesHere;
        foreach (var phone in _rooms.Concat(here.Where(p => p.Rooms && _rooms.All(r => r.Device != p.Device))).ToList())
        {
            var on = _rooms.Any(r => r.Device == phone.Device);
            items.Add((Ticked(on, $"Also on {phone.Name}"), () =>
            {
                if (_rooms.Any(r => r.Device == phone.Device))
                    LeaveRoom(phone.Device);
                else
                    JoinRoom(phone);
            }));
        }
        if (_rooms.Count > 0)
            items.Add((Ticked(false, "Line up the rooms..."), () => new RoomsWindow(this).ShowDialog()));
        else if (here.All(p => !p.Rooms))
            items.Add((Ticked(false, "Play in other rooms too..."), () => ShowFlick(here.Count == 0 ? NoPhone
                : $"{here[0].Name} needs a newer Discus to play along with this PC.")));
    }

    private void JoinRoom(FlickPhone phone)
    {
        if (_rooms.Count == 0)
        {
            ClosePractice(); // the devices play the song as it is
            _room = Guid.NewGuid().ToString();
            _speedBefore = _player.Speed;
            SetSpeed(1); // first: the count of what has been heard only holds at 1x
            _playback.Plain = true;
            try
            {
                _player.SetExact(true);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException
                                           or NAudio.MmException or ArgumentException)
            {
                HoldForSpeaker($"Paused: the speaker could not be opened ({ex.Message.TrimEnd('.')}).");
            }
            _roomTick.Start();
        }
        _rooms.Add(phone);
        _roomPacer.Again();
        TellRooms();
        RoomsMoved();
    }

    private void LeaveRoom(string device)
    {
        if (_rooms.RemoveAll(r => r.Device == device) == 0)
            return;
        _roomStates.Remove(device);
        _flick?.SendRoom(device, Core.Flick.Rooms.End(_room));
        if (_rooms.Count == 0)
        {
            _roomTick.Stop();
            _player.SetExact(false);
            _playback.Plain = false;
            SetSpeed(_speedBefore);
        }
        RoomsMoved();
    }

    private void CloseRooms()
    {
        foreach (var room in _rooms.ToList())
            LeaveRoom(room.Device);
    }

    private void RoomsMoved()
    {
        RefreshSpeaker(); // its tooltip names the rooms
        RoomsChanged?.Invoke();
    }

    /// <summary>Added to "Playing on ..." under the speaker button.</summary>
    private string RoomNames => string.Concat(_rooms.Select(r => $", {r.Name}"));

    private void RoomsConnectionChanged()
    {
        if (_rooms.Count == 0)
            return;
        if (!App.Settings.FlickEnabled)
        {
            CloseRooms();
            return;
        }
        var paired = PairedPhones().Select(p => p.Device).ToHashSet();
        foreach (var gone in _rooms.Where(r => !paired.Contains(r.Device)).ToList())
            LeaveRoom(gone.Device);
        foreach (var away in _rooms.Where(r => PhonesHere.All(p => p.Device != r.Device)))
            _roomStates.Remove(away.Device);
        _roomPacer.Again(); // one that is back has missed something
        TellRooms();
        RoomsChanged?.Invoke();
    }

    /// <summary>Looks at what is heard here and tells the rooms when they need to know.</summary>
    private void TellRooms()
    {
        // while a song opens, the one before is still heard: say nothing until it is settled
        if (_rooms.Count == 0 || _flick is not { } flick || _playback.Opening)
            return;
        double? zero = null;
        if (_playback.State == PlaybackState.Playing)
        {
            if (_player.ZeroAt() is not { } heard || heard.Uri != _playback.PlayingUri)
                return;
            zero = Core.Flick.Rooms.At(heard.At);
        }
        var song = _playback.Current;
        var next = _playback.UpNext;
        // paused, the place counts too: it can be moved
        var what = (song, _playback.Index, next, zero is null ? _playback.Position : TimeSpan.Zero);
        var (tell, zeroAt) = _roomPacer.Look(what, zero, Core.Flick.Rooms.Now);
        if (!tell)
            return;
        var length = _playback.Duration;
        var scene = new RoomScene(song is null ? null : FlickSongs.ToSend(song), zeroAt, _playback.Position,
            next is null ? null : FlickSongs.ToSend(next), length > TimeSpan.Zero ? zeroAt + length.TotalMilliseconds : null);
        _roomSeq++;
        foreach (var room in _rooms)
            flick.SendRoom(room.Device, Core.Flick.Rooms.Play(_room, _roomSeq, scene, TrimOf(room.Device) - TrimOf(_speaker)));
    }

    private static int TrimOf(string? place) => place is not null && App.Settings.RoomTrims.TryGetValue(place, out var ms) ? ms : 0;

    // ---- what a device says ----

    private void OnRoomSaid(FlickPhone phone, JsonObject message)
    {
        var id = FlickMessages.Text(message, "id");
        var picked = _rooms.Any(r => r.Device == phone.Device) && id == _room;
        if (id is not null && Core.Flick.Rooms.ReadState(message) is { State: "left" })
        {
            // always answered: until then the device ignores this room, or a message on its way would pull it back in
            if (picked)
            {
                LeaveRoom(phone.Device);
                SayInList($"{phone.Name} stopped playing along.");
            }
            else
                _flick?.SendRoom(phone.Device, Core.Flick.Rooms.End(id));
            return;
        }
        if (!picked)
            return;
        if (FlickMessages.Text(message, "type") == "room-do")
        {
            if (Core.Flick.Rooms.ReadRequest(message) is { } request && !AirActive)
                DoForRoom(request);
            return;
        }
        if (Core.Flick.Rooms.ReadState(message) is not { } state)
            return;
        _roomStates[phone.Device] = state;
        if (state.State == "no-song" && _playback.Current is { } song && !ReferenceEquals(song, _roomLacks))
        {
            _roomLacks = song;
            SayInList($"{phone.Name} does not have {song.Title}, so it is quiet until the next song.");
        }
        RoomsChanged?.Invoke();
    }

    private void DoForRoom(RoomRequest request)
    {
        switch (request.Action)
        {
            case "play" when _playback.State != PlaybackState.Playing:
                TogglePlayPause();
                break;
            case "pause":
                _playback.Pause();
                break;
            case "next":
                RunAsync(_playback.NextAsync);
                break;
            case "previous":
                RunAsync(PreviousAsync);
                break;
            case "seek":
                _playback.Seek(request.Position);
                break;
        }
    }

    // ---- for the Line up window ----

    /// <summary>This PC's speaker, then the devices: what the trim is kept under, a name and how it is doing.</summary>
    internal IReadOnlyList<(string Place, string Name, string Doing)> RoomPlaces()
    {
        var speaker = ListOutputs()?.Present.FirstOrDefault(o => o.Id == _speaker)?.Name;
        var places = new List<(string, string, string)>();
        if (_speaker is not null)
            places.Add((_speaker, "This PC", speaker ?? ""));
        foreach (var room in _rooms)
            places.Add((room.Device, room.Name, PhonesHere.All(p => p.Device != room.Device) ? "Not connected"
                : !_roomStates.TryGetValue(room.Device, out var state) ? "Joining..."
                : state.State switch
                {
                    "playing" => state.OffMs is { } off && Math.Abs(off) > 40 ? "Catching up" : "In step",
                    "paused" => "Paused",
                    "no-song" => "Does not have this song",
                    "error" => "Could not play this song",
                    _ => "Getting ready",
                }));
        return places;
    }

    internal static int RoomTrim(string place) => TrimOf(place);

    internal void SaveRoomTrims()
    {
        if (App.SaveSettings() is { } error)
            SayInList(error);
    }

    internal void SetRoomTrim(string place, int laterMs)
    {
        App.Settings.RoomTrims[place] = laterMs;
        _roomPacer.Again();
        TellRooms();
    }
}
