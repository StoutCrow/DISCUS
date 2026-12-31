using System.Diagnostics;
using DiscusDesktop.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Cue = DiscusDesktop.Core.Cue;

namespace DiscusDesktop.App;

/// <summary>NAudio-backed player: Media Foundation decodes http(s) streams and local files; <see cref="GaplessEngine"/> joins tracks
/// without a gap (or crossfades them) and <see cref="Equalizer"/> shapes the result.</summary>
public sealed class NAudioPlayer : IAudioPlayer
{
    private readonly GaplessEngine _engine = new();
    private readonly TempoStretch _tempo;
    private readonly KeyShift _key;
    private readonly CenterCut _center;
    private readonly Equalizer _eq;
    private SoundOutput? _output;
    private float _volume = 0.8f;
    private bool _playing;
    private string? _device = DefaultDevice;
    private int _generation;
    private int _preloadGeneration;
    private (string Uri, float Gain, TimeSpan Fade, Cue? Cue)? _wanted;
    private readonly object _seekLock = new();
    private int _seekGeneration;
    private TimeSpan? _seekTarget;

    public NAudioPlayer()
    {
        _tempo = new TempoStretch(_engine);
        _key = new KeyShift(_tempo);
        _center = new CenterCut(_key);
        _eq = new Equalizer(_center);
        _engine.Advanced += uri =>
        {
            _wanted = null;
            Advanced?.Invoke(uri);
        };
        _engine.Ended += () => Ended?.Invoke();
    }

    /// <summary>Raised when the current track ends with nothing preloaded, or fails (not on Stop or when replaced by Play).</summary>
    public event Action? Ended;

    /// <summary>Raised on the audio thread when playback moved on by itself to the preloaded track.</summary>
    public event Action<string>? Advanced;

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = value;
            try
            {
                _output?.SetVolume(value);
            }
            catch (Exception ex) when (IsDeviceError(ex))
            {
                // the speaker is on its way out; the next one gets the volume when it opens
            }
        }
    }

    /// <summary>The output new players, and the remix studio, play on.</summary>
    public static string? DefaultDevice { get; set; }

    /// <summary>Opens an output; tests put a pretend one here.</summary>
    internal Func<string?, SoundOutput> OpenOutput = id => SoundOutput.Open(id);

    /// <summary>Raised when the output stops working under a song, or cannot be opened to carry on.</summary>
    public event Action? OutputLost;

    private static bool IsDeviceError(Exception ex) => ex is System.Runtime.InteropServices.COMException
        or InvalidOperationException or NAudio.MmException or ArgumentException;

    /// <summary>Moves to another output, keeping the place in the song: playing carries on, paused stays paused.</summary>
    public void UseDevice(string? id, float volume)
    {
        var moved = id != _device;
        _device = id;
        if (!moved || _output is null)
        {
            Volume = volume;
            return;
        }
        Drop(); // first, so the new volume is never set on the old speaker
        _volume = volume;
        Reopen();
    }

    private void Reopen()
    {
        try
        {
            EnsureOutput();
            if (_playing)
                _output!.Player.Play();
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            _playing = false;
            Drop();
            throw;
        }
    }

    private void Drop()
    {
        var output = _output;
        _output = null;
        try
        {
            output?.Player.Dispose();
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            // already gone
        }
    }

    public float FadeLevel
    {
        get => _engine.FadeLevel;
        set => _engine.FadeLevel = Math.Clamp(value, 0f, 1f);
    }

    public void SetCurrentGain(float gain)
    {
        if (_engine.Current is { } slot)
            slot.Gain = gain;
    }

    /// <summary>How fast songs play, 0.5 to 2; the pitch stays. Positions and lengths stay the song's own.</summary>
    public float Speed
    {
        get => _key.Speed;
        set => _key.Speed = Math.Clamp(value, 0.5f, 2f);
    }

    /// <summary>Sing and practice: the stage that takes the vocals down is on, and <see cref="Position"/> allows for what it and
    /// the speed and key stages have read ahead, so the words stay with the voice.</summary>
    public bool Practice
    {
        get => _center.On;
        set => _center.On = value;
    }

    /// <summary>How much of what both channels share is taken out, 0 to 1, while <see cref="Practice"/> is on.</summary>
    public float VocalsDown
    {
        get => _center.Amount;
        set => _center.Amount = value;
    }

    /// <summary>Half tones up or down; the speed stays.</summary>
    public int Key
    {
        get => _key.Key;
        set => _key.Key = value;
    }

    /// <summary>The part that is repeated; null when none is.</summary>
    public (TimeSpan From, TimeSpan To)? Loop => _engine.Current?.Loop;

    private int _loopGeneration;

    /// <summary>Repeats a part of the song that is on. Reading it takes up to about a second, a stream longer. False when there is
    /// nothing there, or something else was asked for meanwhile.</summary>
    public async Task<bool> RepeatAsync(TimeSpan from, TimeSpan to)
    {
        if (_engine.Current is not { } slot)
            return false;
        var generation = ++_loopGeneration;
        var part = await Task.Run(() => TrackSlot.OpenLoop(slot.Uri, slot.Gain, from, to));
        if (part is null)
            return false;
        if (generation == _loopGeneration && _engine.Repeat(slot, part))
            return true;
        part.Dispose();
        return false;
    }

    /// <summary>The song goes on past the end of the part.</summary>
    public void StopRepeating()
    {
        _loopGeneration++;
        _engine.Current?.Release();
    }

    private void ResetStages()
    {
        _tempo.Reset();
        _key.Reset();
        _center.Reset();
    }

    /// <summary>Turns the equaliser on or off and sets its ten gains (dB).</summary>
    public void SetEqualizer(bool enabled, IReadOnlyList<double>? gains) => _eq.Set(enabled, gains);

    /// <summary>Where a seek in progress is heading, so the slider does not jump back while a network stream repositions.</summary>
    public TimeSpan Position => _seekTarget ?? Heard(_engine.Current);

    private TimeSpan Heard(TrackSlot? slot)
    {
        if (slot is null)
            return TimeSpan.Zero;
        var at = slot.Elapsed;
        if (!Practice)
            return at;
        at -= TimeSpan.FromSeconds((_tempo.Ahead + _key.Ahead * _tempo.Speed + _center.Ahead * Speed) / (double)TrackSlot.Rate);
        if (slot.Loop is { } part && at < part.From)
            at += part.To - part.From; // the end of the round before is still on its way out
        return at < TimeSpan.Zero ? TimeSpan.Zero : at;
    }

    public TimeSpan Duration => Safe(() => _engine.Current?.Reader.TotalTime);

    private static TimeSpan Safe(Func<TimeSpan?> read)
    {
        try
        {
            return read() ?? TimeSpan.Zero;
        }
        catch (ObjectDisposedException)
        {
            return TimeSpan.Zero;
        }
    }

    /// <summary>Opens the source on a worker thread (a stream can take seconds), so the caller's thread never blocks.</summary>
    public async Task<bool> PlayAsync(string uri, float gain = 1f)
    {
        var generation = ++_generation;
        _preloadGeneration++;
        _wanted = null;
        Interlocked.Increment(ref _seekGeneration);
        _seekTarget = null;
        var slot = await Task.Run(() => TrackSlot.Open(uri, gain));
        if (generation != _generation)
        {
            slot.Dispose(); // a later Play or Stop replaced this one
            return false;
        }
        try
        {
            EnsureOutput();
        }
        catch
        {
            slot.Dispose();
            throw;
        }
        _engine.SetCurrent(slot);
        ResetStages();
        _output!.Player.Play();
        _playing = true;
        return true;
    }

    /// <summary>For playing in step with other devices: every place in a song is right to the frame. Seeking then reads up to
    /// the spot instead of jumping near it, so it takes longer. Speed has to be 1.</summary>
    public bool Exact { get; private set; }

    private static readonly TimeSpan SongEnd = TimeSpan.FromMilliseconds(100);

    public void SetExact(bool on)
    {
        if (Exact == on)
            return;
        Exact = on;
        if (!on)
            return;
        if (_output is not null)
        {
            Drop(); // what the tempo stage had read ahead is not in the count: start both from zero
            ResetStages();
            Reopen();
        }
        if (_engine.Current is { Exact: false })
            Seek(Position);
    }

    /// <summary>When the start of the song that is playing comes out of the speaker, or would have (as a
    /// <see cref="Stopwatch"/> timestamp). Null while that is not known: paused, opening, seeking, or not <see cref="Exact"/>.</summary>
    public (string Uri, long At)? ZeroAt()
    {
        if (!Exact || !_playing || _seekTarget is not null || _output?.Player is not IWavePosition clock || _engine.Lead is not { } lead)
            return null;
        try
        {
            var bytes = clock.GetPosition();
            var now = Stopwatch.GetTimestamp();
            if (bytes <= 0)
                return null; // nothing has come out yet
            var ahead = lead.Zero / (double)TrackSlot.Rate - bytes / (double)clock.OutputWaveFormat.AverageBytesPerSecond;
            return (lead.Uri, now + (long)(ahead * Stopwatch.Frequency));
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            return null; // the speaker is on its way out
        }
    }

    private void EnsureOutput()
    {
        if (_output is not null)
            return;
        _engine.OutputOpened();
        var output = OpenOutput(_device);
        try
        {
            output.SetVolume(_volume);
            output.Player.Init(new SampleToWaveProvider(_eq));
        }
        catch
        {
            output.Player.Dispose();
            throw;
        }
        output.Player.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is null || _output != output)
                return;
            _playing = false;
            Drop();
            OutputLost?.Invoke(); // not Ended: the song has not finished
        };
        _output = output;
    }

    /// <summary>Opens the next track in the background and hands it to the engine; a newer request or a Play drops this one.</summary>
    public async Task PreloadAsync(string? uri, float gain, TimeSpan fade, Cue? cue = null)
    {
        if (uri is null)
        {
            _preloadGeneration++;
            _wanted = null;
            _engine.SetNext(null, TimeSpan.Zero);
            return;
        }
        if (_wanted is { } w && (w.Uri, w.Fade, w.Cue) == (uri, fade, cue))
        {
            if (w.Gain != gain)
            {
                _wanted = (uri, gain, fade, cue);
                _engine.SetNextGain(gain); // still opening: taken from _wanted below
            }
            return;
        }
        _wanted = (uri, gain, fade, cue);
        var token = ++_preloadGeneration;
        TrackSlot slot;
        try
        {
            slot = await Task.Run(() => TrackSlot.Open(uri, gain, cue?.InAt ?? default));
        }
        catch
        {
            if (token == _preloadGeneration)
                _wanted = null;
            throw;
        }
        if (token != _preloadGeneration)
        {
            slot.Dispose();
            return;
        }
        slot.Gain = _wanted?.Gain ?? gain;
        _engine.SetNext(slot, fade, cue?.OutAt, cue?.Speed ?? 1);
    }

    /// <summary>Plays <paramref name="from"/> from <paramref name="start"/> into <paramref name="to"/> by the cue, for
    /// hearing a transition while it is being made.</summary>
    public async Task PreviewAsync(string from, TimeSpan start, string to, TimeSpan fade, Cue cue)
    {
        Stop();
        var generation = _generation;
        var (a, b) = await Task.Run(() =>
        {
            var first = TrackSlot.Open(from, 1f, start);
            try
            {
                return (first, TrackSlot.Open(to, 1f, cue.InAt));
            }
            catch
            {
                first.Dispose();
                throw;
            }
        });
        if (generation != _generation)
        {
            a.Dispose();
            b.Dispose();
            return;
        }
        try
        {
            EnsureOutput();
        }
        catch
        {
            a.Dispose();
            b.Dispose();
            throw;
        }
        _engine.SetCurrent(a);
        _engine.SetNext(b, fade, cue.OutAt);
        _output!.Player.Play();
        _playing = true;
    }

    public void Pause()
    {
        _playing = false;
        try
        {
            _output?.Player.Pause();
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            Drop();
        }
    }

    public void Resume()
    {
        if (_engine.Current is null)
            return;
        try
        {
            EnsureOutput(); // a lost output is opened again, on the speaker chosen since
            _output!.Player.Play();
            _playing = true;
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            Drop();
            OutputLost?.Invoke();
        }
    }

    /// <summary>Repositions on a worker thread: on a network stream the reader has to fetch data and can take seconds.
    /// The newest request wins; an older one that has not started is dropped.</summary>
    public void Seek(TimeSpan position)
    {
        if (_engine.Current is not { } slot)
            return;
        var reader = slot.Reader;
        var target = position > reader.TotalTime ? reader.TotalTime : position;
        if (Exact && target == reader.TotalTime && target > SongEnd)
            target -= SongEnd; // opening at the very end would start the song over
        var generation = Interlocked.Increment(ref _seekGeneration);
        _seekTarget = target;
        _ = Task.Run(() =>
        {
            try
            {
                lock (_seekLock)
                {
                    if (generation != _seekGeneration)
                        return;
                    if (Exact)
                    {
                        var there = TrackSlot.Open(slot.Uri, slot.Gain, target, exact: true);
                        if (generation != _seekGeneration || !_engine.Replace(slot, there))
                            there.Dispose();
                    }
                    else if (slot.GoTo((long)(target.TotalSeconds * TrackSlot.Rate)))
                        ResetStages();
                    else
                    {
                        reader.CurrentTime = target;
                        slot.DropPart();
                        slot.Jumped(target);
                        ResetStages();
                    }
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or System.IO.IOException
                                           or System.Runtime.InteropServices.COMException or System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                // the track was stopped or replaced meanwhile, or the stream dropped: nothing to move
            }
            finally
            {
                if (generation == _seekGeneration)
                    _seekTarget = null;
            }
        });
    }

    public void Stop()
    {
        _generation++;
        _preloadGeneration++;
        _wanted = null;
        Interlocked.Increment(ref _seekGeneration);
        _seekTarget = null;
        _playing = false;
        Drop();
        _engine.Clear();
        ResetStages();
    }

    public void Dispose() => Stop();
}
