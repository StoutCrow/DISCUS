using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.App;

// The phone as a remote: a paired phone sees what plays here and can control it (docs/remote.md).
// Off until turned on in Settings. Songs go out as in a handoff: never a file path, a server address or an error's text.
public partial class MainWindow
{
    private readonly DispatcherTimer _remoteTick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<string, string> _remotes = []; // phones that watch: device, and the id of its "open"
    private readonly RemotePacer _remotePacer = new();
    private readonly string _remoteRun = Guid.NewGuid().ToString("N")[..8]; // the queue's count starts over with the app
    private long _remoteSeq;
    private ImageSource? _remoteCover;
    private int _remoteCovers;

    private void InitRemote()
    {
        // looking now and then instead of listening: a jump in a song and the radio raise no event of the queue
        _remoteTick.Tick += (_, _) => TellRemotes();
        FlickChanged += () =>
        {
            var here = PhonesHere.Select(p => p.Device).ToHashSet();
            foreach (var gone in _remotes.Keys.Where(d => !here.Contains(d)).ToList())
                _remotes.Remove(gone);
            _remoteTick.IsEnabled = _remotes.Count > 0;
        };
        Closed += (_, _) => _remoteTick.Stop();
    }

    internal void SetRemote(bool on)
    {
        App.Settings.RemoteEnabled = on;
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
        if (on)
            return;
        foreach (var (device, id) in _remotes)
            _flick?.Send(device, Remote.Off(id));
        _remotes.Clear();
        _remoteTick.Stop();
    }

    private void OnRemoteSaid(FlickPhone phone, JsonObject message)
    {
        if (_flick is not { } flick || FlickMessages.Text(message, "id") is not { } id)
            return;
        var type = FlickMessages.Text(message, "type");
        if (type == "remote-close")
        {
            if (_remotes.GetValueOrDefault(phone.Device) == id)
                _remotes.Remove(phone.Device);
            _remoteTick.IsEnabled = _remotes.Count > 0;
            return;
        }
        if (!App.Settings.RemoteEnabled)
        {
            flick.Send(phone.Device, Remote.Off(id));
            return;
        }
        switch (type)
        {
            case "remote-open":
                _remotes[phone.Device] = id;
                flick.Send(phone.Device, Remote.State(id, ++_remoteSeq, RemoteScene(), RemotePosition));
                _remoteTick.Start();
                break;
            case "remote-list":
                flick.Send(phone.Device, Remote.Songs(message, id, _playback.Queue, RemoteQueue));
                break;
            case "remote-cover" when FlickMessages.Text(message, "cover") is { } cover:
                flick.Send(phone.Device, Remote.Picture(id, cover, cover == RemoteCover() ? Png(CoverImage.Source, 300) : null));
                break;
            case "remote-do":
                flick.Send(phone.Device, Remote.Done(id, Remote.ReadRequest(message) is { } request ? DoForRemote(request) : "error"));
                break; // the next look, a quarter of a second away at most, tells what came of it: a dragged slider must not flood the phone
        }
    }

    private void TellRemotes()
    {
        if (_remotes.Count == 0 || _flick is not { } flick)
            return;
        var (scene, position) = (RemoteScene(), RemotePosition);
        if (!_remotePacer.Look(scene, position, _wall.Elapsed))
            return;
        _remoteSeq++;
        foreach (var (device, id) in _remotes)
            flick.Send(device, Remote.State(id, _remoteSeq, scene, position));
    }

    private string RemoteQueue => $"{_remoteRun}-{_playback.QueueVersion}";

    private TimeSpan RemotePosition => AirActive ? AirSeekable ? AirAt : TimeSpan.Zero : _playback.Position;

    private string? RemoteCover()
    {
        if (!ReferenceEquals(_remoteCover, CoverImage.Source))
            (_remoteCover, _remoteCovers) = (CoverImage.Source, _remoteCovers + 1);
        return AirActive || _playback.Current is null || _remoteCover is null ? null : $"{_remoteRun}-{_remoteCovers}";
    }

    private RemoteScene RemoteScene()
    {
        var (kind, song, playing, opening, problem, length, speed) = ("nothing", (FlickSong?)null, false, false, false, TimeSpan.Zero, 1.0);
        if (_onStation is { } station)
            (kind, song) = ("radio", new FlickSong(null, null, station.Name, _airSong ?? "", "", 0));
        else if (_onEpisode is { } on)
        {
            length = _air?.Duration ?? TimeSpan.Zero;
            (kind, song, speed) = ("podcast", new FlickSong(null, null, on.Episode.Title, on.Show.Title, "", length.TotalSeconds), _airSpeed);
        }
        else if (_onBook is { } book)
        {
            length = AirLength; // the same buttons as a podcast, which is what the phone knows
            (kind, song, speed) = ("podcast", new FlickSong(null, null, book.Title, book.By ?? "", "", length.TotalSeconds), _airSpeed);
        }
        else if (_playback.Current is { } current)
        {
            (kind, song, length, speed) = ("song", FlickSongs.ToSend(current), _playback.Duration, _player.Speed);
            (playing, opening) = (_playback.State == PlaybackState.Playing, _playback.Opening);
            problem = _playback.State == PlaybackState.Stopped && !opening && PlaybackStatus.Visibility == Visibility.Visible;
        }
        if (AirActive)
            (playing, opening, problem) = (AirPlaying, _air is { } air && (air.Opening || air.Waiting), _air?.Error is not null);
        return new(kind, song, playing, opening, problem, length, speed, (int)Math.Round(VolumeSlider.Value * 100),
            _playback.Shuffle, _playback.Repeat, _playback.Index, RemoteQueue, _playback.Queue.Count, RemoteCover());
    }

    /// <summary>Does what was asked for on a phone; null when it was taken on, else why not.</summary>
    private string? DoForRemote(RemoteRequest request)
    {
        var any = AirActive || _playback.Queue.Count > 0;
        switch (request.Action)
        {
            case "play" when any:
                if (AirActive ? !AirPlaying : !_playback.Opening && _playback.State != PlaybackState.Playing)
                    TogglePlayPause();
                return null;
            case "pause":
                if (AirActive)
                    AirHold();
                else
                    HushMusic(); // also a song that is still being opened
                return null;
            case "next" when any && _onStation is null:
                StepAhead();
                return null;
            case "previous" when any && _onStation is null:
                StepBack();
                return null;
            case "seek" when AirSeekable || !AirActive && _playback.State != PlaybackState.Stopped:
                SeekTo(request.Position);
                UpdateProgress();
                return null;
            case "volume":
                VolumeSlider.Value = request.Level / 100.0;
                return null;
            case "shuffle":
                if (_playback.Shuffle != request.On)
                    ShuffleModeButton_Click(this, new RoutedEventArgs());
                return null;
            case "repeat":
                _playback.Repeat = App.Settings.Repeat = request.Repeat;
                SavePlayModes();
                return null;
            case "jump" or "remove" or "move":
                if (request.Queue != RemoteQueue)
                    return "queue-changed";
                if (request.Index >= _playback.Queue.Count || request.To >= _playback.Queue.Count)
                    return "error";
                if (request.Action == "jump")
                    RunAsync(() => _playback.PlayAtAsync(request.Index));
                else if (request.Action == "remove")
                    RunAsync(() => _playback.RemoveAtAsync(request.Index));
                else
                    _playback.Move(request.Index, request.To);
                return null;
            default:
                return "nothing";
        }
    }
}
