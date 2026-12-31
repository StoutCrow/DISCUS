using System.Windows.Threading;
using Windows.Devices.Enumeration;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace DiscusDesktop.App;

/// <summary>Plays one station, episode or video, apart from the music engine, so none of it counts as music played. Windows' own
/// player: it opens without blocking and keeps the pitch at other speeds. Each source gets a new player, so a late answer from
/// the last one is ignored. Everything here is called, and <see cref="Changed"/> raised, on the UI thread.</summary>
internal sealed class AirPlayer : IDisposable
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _patience = new() { Interval = TimeSpan.FromSeconds(25) };
    private MediaPlayer? _player;
    private double _volume = 0.8, _speed = 1;
    private DeviceInformation? _device;
    private TimeSpan _from;

    public AirPlayer() => _patience.Tick += (_, _) => Fail("It did not answer.");

    public event Action? Changed;

    /// <summary>The source played to its end, or a station stopped sending.</summary>
    public event Action? Ended;

    public string? Error { get; private set; }

    public bool Opening { get; private set; }

    public bool Playing { get; private set; }

    /// <summary>It has run dry and nothing is heard. After <see cref="_patience"/> it counts as gone.</summary>
    public bool Waiting { get; private set; }

    /// <param name="fits">Whether <paramref name="from"/> is good in a source this long; without it, it is.</param>
    /// <param name="prepare">Makes what is played from the source: a video has tracks and pictures to see to.</param>
    public bool Open(string url, TimeSpan from = default, Func<TimeSpan, bool>? fits = null, Func<MediaPlayer, MediaSource, IMediaPlaybackSource>? prepare = null)
    {
        Close();
        _from = from;
        Opening = Playing = true;
        var player = new MediaPlayer { Volume = _volume, AudioCategory = MediaPlayerAudioCategory.Media };
        try
        {
            player.CommandManager.IsEnabled = false; // the app's own overlay and keys are in charge
            if (_device is not null)
                player.AudioDevice = _device;
            player.MediaOpened += (p, _) => On(p, () =>
            {
                Opening = false;
                _patience.Stop();
                p.PlaybackSession.PlaybackRate = _speed;
                if (_from > TimeSpan.Zero && _from < p.PlaybackSession.NaturalDuration && fits?.Invoke(p.PlaybackSession.NaturalDuration) != false)
                    p.PlaybackSession.Position = _from;
                Changed?.Invoke();
            });
            player.PlaybackSession.PlaybackStateChanged += (_, _) => On(player, () =>
            {
                if (Opening)
                    return;
                Waiting = Playing && player.PlaybackSession.PlaybackState == MediaPlaybackState.Buffering;
                if (Waiting)
                    _patience.Start();
                else
                    _patience.Stop();
                Changed?.Invoke();
            });
            player.MediaFailed += (p, _) => On(p, () => Fail("It could not be played."));
            player.MediaEnded += (p, _) => On(p, () =>
            {
                Playing = false;
                Ended?.Invoke();
                Changed?.Invoke();
            });
            var source = MediaSource.CreateFromUri(new Uri(url));
            player.Source = prepare?.Invoke(player, source) ?? source;
            _player = player;
            player.Play();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UriFormatException or ArgumentException)
        {
            player.Dispose();
            _player = null;
            Fail("It could not be played.");
            return false;
        }
        _patience.Start();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Whether this is the player in use, and not one already put away.</summary>
    public bool Has(MediaPlayer player) => ReferenceEquals(player, _player);

    private void On(MediaPlayer from, Action act) => _ui.BeginInvoke(() =>
    {
        if (ReferenceEquals(from, _player))
            act();
    });

    private void Fail(string why)
    {
        Close();
        Error = why;
        Changed?.Invoke();
    }

    public void Close()
    {
        _patience.Stop();
        var old = _player;
        _player = null;
        Opening = Playing = Waiting = false;
        Error = null;
        old?.Dispose();
    }

    public void Pause()
    {
        Playing = false;
        _player?.Pause();
        Changed?.Invoke();
    }

    /// <summary>False when there is nothing to carry on with.</summary>
    public bool Resume()
    {
        if (_player is null)
            return false;
        Playing = true;
        _player.Play();
        Changed?.Invoke();
        return true;
    }

    public TimeSpan Position => _player is null ? TimeSpan.Zero : Opening ? _from : _player.PlaybackSession.Position;

    /// <summary>Zero for a live station, whose end is nowhere.</summary>
    public TimeSpan Duration =>
        _player?.PlaybackSession.NaturalDuration is { } d && d > TimeSpan.Zero && d < TimeSpan.FromDays(2) ? d : TimeSpan.Zero;

    public void Seek(TimeSpan position)
    {
        if (_player is null || Duration == TimeSpan.Zero)
            return;
        position = position < TimeSpan.Zero ? TimeSpan.Zero : position > Duration ? Duration : position;
        if (Opening)
            _from = position;
        else
            _player.PlaybackSession.Position = position;
    }

    public double Volume
    {
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            if (_player is not null)
                _player.Volume = _volume;
        }
    }

    public double Speed
    {
        set
        {
            _speed = value;
            if (_player is not null && !Opening)
                _player.PlaybackSession.PlaybackRate = value;
        }
    }

    /// <summary>The speaker chosen for the music, by its Windows audio id; null follows Windows.</summary>
    public async void UseDevice(string? id)
    {
        DeviceInformation? device = null;
        if (id is not null)
        {
            try
            {
                // {e6327cad-...} is Windows' interface class for audio outputs
                device = await DeviceInformation.CreateFromIdAsync($@"\\?\SWD#MMDEVAPI#{id}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}");
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.IO.FileNotFoundException or ArgumentException)
            {
                // the speaker has just gone: Windows' own choice
            }
        }
        _device = device;
        try
        {
            if (_player is not null && (device is not null || _player.AudioDevice is not null))
                _player.AudioDevice = device; // null: wherever Windows plays
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException)
        {
            // it left between the two calls; the next one opened uses the new choice
        }
    }

    public void Dispose() => Close();
}
