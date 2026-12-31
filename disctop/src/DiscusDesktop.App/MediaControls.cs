using System.IO;
using DiscusDesktop.Core;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace DiscusDesktop.App;

/// <summary>Windows media overlay (SMTC) and global media keys, through a silent MediaPlayer whose own command handling is off.
/// Button presses arrive on a worker thread; <see cref="Pressed"/> is raised there.</summary>
internal sealed class MediaControls : IDisposable
{
    private readonly MediaPlayer _player = new();
    private readonly SystemMediaTransportControls _smtc;

    public event Action<SystemMediaTransportControlsButton>? Pressed;
    public event Action<TimeSpan>? SeekRequested;

    private RandomAccessStreamReference? _cover;
    private TimeSpan _told; // the last position given to Windows, and when
    private DateTime _toldAt;

    /// <summary>How fast the song moves, so Windows' own bar keeps up.</summary>
    public double Speed
    {
        get => _smtc.PlaybackRate;
        set => _smtc.PlaybackRate = value;
    }

    public MediaControls()
    {
        _player.CommandManager.IsEnabled = false;
        _smtc = _player.SystemMediaTransportControls;
        _smtc.IsEnabled = true;
        _smtc.PlaybackRate = 1;
        _smtc.IsPlayEnabled = _smtc.IsPauseEnabled = _smtc.IsNextEnabled = _smtc.IsPreviousEnabled = _smtc.IsStopEnabled = true;
        _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
        _smtc.ButtonPressed += (_, e) => Pressed?.Invoke(e.Button);
        _smtc.PlaybackPositionChangeRequested += (_, e) => SeekRequested?.Invoke(e.RequestedPlaybackPosition);
    }

    /// <summary>The picture in the overlay, from the cover already on screen: local and kept songs have one too,
    /// and Windows is never handed a server address.</summary>
    public void SetCover(byte[]? png)
    {
        _cover = null;
        if (png is not null)
        {
            var stream = new InMemoryRandomAccessStream();
            var writer = stream.AsStreamForWrite();
            writer.Write(png);
            writer.Flush();
            stream.Seek(0);
            _cover = RandomAccessStreamReference.CreateFromStream(stream);
        }
        _smtc.DisplayUpdater.Thumbnail = _cover;
        _smtc.DisplayUpdater.Update();
    }

    public void Update(Track? track, PlaybackState state)
    {
        _smtc.PlaybackStatus = track is null ? MediaPlaybackStatus.Closed : state switch
        {
            PlaybackState.Playing => MediaPlaybackStatus.Playing,
            PlaybackState.Paused => MediaPlaybackStatus.Paused,
            _ => MediaPlaybackStatus.Stopped,
        };
        var display = _smtc.DisplayUpdater;
        display.ClearAll();
        if (track is not null)
        {
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = track.Title;
            display.MusicProperties.Artist = track.Artist ?? "";
            display.MusicProperties.AlbumTitle = track.Album ?? "";
            display.Thumbnail = _cover;
        }
        display.Update();
    }

    /// <summary>A station or an episode, which is not a track.</summary>
    public void ShowText(string title, string artist, bool playing, bool live)
    {
        if (live)
        {
            _toldAt = default; // the last song's bar goes, and the next one is told at once
            _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties());
        }
        _smtc.PlaybackStatus = playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        var display = _smtc.DisplayUpdater;
        display.ClearAll();
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = title;
        display.MusicProperties.Artist = artist;
        display.Update();
    }

    /// <summary>Windows moves the bar itself while playing, so between state changes it only needs telling after a seek.</summary>
    public void KeepTimeline(TimeSpan position, TimeSpan duration, bool playing)
    {
        var expected = _told + (playing ? (DateTime.UtcNow - _toldAt) * Speed : TimeSpan.Zero);
        if ((position - expected).Duration() > TimeSpan.FromSeconds(2))
            UpdateTimeline(position, duration, playing);
    }

    public void UpdateTimeline(TimeSpan position, TimeSpan duration, bool playing)
    {
        if (duration <= TimeSpan.Zero)
            return;
        _told = position;
        _toldAt = DateTime.UtcNow;
        position = position > duration ? duration : position < TimeSpan.Zero ? TimeSpan.Zero : position;
        _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, Position = position, MaxSeekTime = duration, EndTime = duration,
        });
    }

    public void Dispose()
    {
        _smtc.IsEnabled = false;
        _player.Dispose();
    }
}
