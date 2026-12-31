using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.Dsp;

namespace DiscusDesktop.App;

/// <summary>One decoded track, normalised to 44.1 kHz stereo float, with its ReplayGain factor applied as it is read.</summary>
internal sealed class TrackSlot : IDisposable
{
    public const int Rate = 44100;

    private readonly ISampleProvider _samples;

    private TrackSlot(string uri, WaveStream reader, ISampleProvider samples, float gain)
    {
        Uri = uri;
        Reader = reader;
        _samples = samples;
        _gain = _applied = gain;
    }

    public string Uri { get; }
    public WaveStream Reader { get; }
    private volatile float _gain;
    private float _applied; // follows _gain over some 50 ms, so a change does not click
    private const float GainStep = 1f / (Rate / 20 * 2);

    /// <summary>How long a repeat blends its end into its start, in frames.</summary>
    public const int Seam = Rate / 66;

    // a part of the song kept in memory, played round and round; the reader waits behind it, at its end
    private readonly object _partLock = new();
    private float[]? _part;
    private float[] _end = []; // the last frames as the song has them, for going on past the end
    private long _partFrom;
    private int _partAt;
    private bool _round, _wrapping;

    public float Gain
    {
        get => _gain;
        set => _gain = value;
    }

    // a jump can land up to a sixth of a second off (Media Foundation, FLAC); near the start, reading up to the spot is exact
    private static readonly TimeSpan ReadUpTo = TimeSpan.FromSeconds(20);

    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private static byte[] FetchBytes(string uri) =>
        Task.Run(async () => await Http.GetByteArrayAsync(uri).ConfigureAwait(false)).GetAwaiter().GetResult();

    /// <summary>The song frame the next read starts at (at <see cref="Rate"/>).</summary>
    public long Frame { get; private set; }

    /// <summary>Whether <see cref="Frame"/> is right to the frame: until something jumps inside the reader.</summary>
    public bool Exact { get; private set; } = true;

    /// <summary>The reader was sent to <paramref name="position"/>, and may have landed somewhat beside it.</summary>
    public void Jumped(TimeSpan position) => (Frame, Exact) = ((long)(position.TotalSeconds * Rate), false);

    /// <summary>The part that is repeated; null when none is.</summary>
    public (TimeSpan From, TimeSpan To)? Loop
    {
        get
        {
            lock (_partLock)
                return _part is not null && _round ? (TimeAt(_partFrom), TimeAt(_partFrom + _part.Length / 2)) : null;
        }
    }

    private static TimeSpan TimeAt(long frame) => TimeSpan.FromSeconds((double)frame / Rate);

    /// <summary>Opens a song with the part between the two times in memory, to be repeated to the frame. Null when there is
    /// nothing there.</summary>
    public static TrackSlot? OpenLoop(string uri, float gain, TimeSpan from, TimeSpan to)
    {
        var (first, last) = ((long)(from.TotalSeconds * Rate), (long)(to.TotalSeconds * Rate));
        var slot = Open(uri, gain, TimeAt(Math.Max(0, first - Seam)), exact: true, whole: true);
        try
        {
            // the sound just before the part: its end is blended into that, and so runs on into its start
            var before = new float[Seam * 2];
            var lead = first - slot.Frame;
            if (lead > Seam + 2)
            {
                slot.Dispose(); // the song is over before the part starts
                return null;
            }
            for (; lead > Seam; lead--) // a time is not always a whole frame, so the reader can stand one early
                slot.Fill(before, 0, 2);
            slot.Fill(before, (int)(Seam - lead) * 2, (int)lead * 2);
            var part = new float[(int)(last - first) * 2];
            var got = slot.Fill(part, 0, part.Length) / 2;
            if (got < Seam * 2)
            {
                slot.Dispose();
                return null;
            }
            if (got * 2 < part.Length)
                Array.Resize(ref part, got * 2);
            slot._end = part[^(Seam * 2)..];
            for (var i = 0; i < Seam * 2; i++)
            {
                var t = (i / 2 + 1f) / (Seam + 1);
                part[part.Length - Seam * 2 + i] = slot._end[i] * (1 - t) + before[i] * t;
            }
            (slot._part, slot._partFrom, slot._round) = (part, first, true);
            slot.Frame = first;
            return slot;
        }
        catch
        {
            slot.Dispose();
            throw;
        }
    }

    private int Fill(float[] buffer, int offset, int count)
    {
        var read = 0;
        while (read < count && Raw(buffer, offset + read, count - read) is > 0 and var n)
            read += n;
        return read;
    }

    /// <summary>Goes to a frame inside the repeated part; false when it is not in there.</summary>
    public bool GoTo(long frame)
    {
        lock (_partLock)
        {
            var at = frame - _partFrom;
            if (_part is null || at < 0 || at >= _part.Length / 2)
                return false;
            (_partAt, _wrapping) = ((int)at, _round);
            Frame = frame;
            return true;
        }
    }

    /// <summary>Repeats no more: the part plays to its end and the song goes on from there.</summary>
    public void Release()
    {
        lock (_partLock)
            _round = false;
    }

    /// <summary>Forgets the part: the reader has been sent somewhere else.</summary>
    public void DropPart()
    {
        lock (_partLock)
            _part = null;
    }

    /// <summary>The song before its gain: from the part in memory while there is one.</summary>
    private int Raw(float[] buffer, int offset, int count)
    {
        lock (_partLock)
            if (_part is { } part)
            {
                var seam = part.Length / 2 - Seam;
                if (_partAt == seam)
                    _wrapping = _round;
                var blended = _partAt >= seam;
                var n = Math.Min(count / 2, (blended ? part.Length / 2 : seam) - _partAt);
                var (from, at) = blended && !_wrapping ? (_end, _partAt - seam) : (part, _partAt);
                // sample by sample: the output's buffer is a byte[] seen as float[], which Array.Copy refuses
                for (var i = 0; i < n * 2; i++)
                    buffer[offset + i] = from[at * 2 + i];
                _partAt += n;
                Frame += n;
                if (_partAt == part.Length / 2)
                {
                    if (_wrapping)
                    {
                        _partAt = 0;
                        Frame = _partFrom;
                    }
                    else
                        _part = null;
                    _wrapping = false;
                }
                return n * 2;
            }
        var read = _samples.Read(buffer, offset, count);
        Frame += read / 2;
        return read;
    }

    /// <summary>Opens <paramref name="uri"/>, from <paramref name="start"/> when that lies inside the song. With
    /// <paramref name="exact"/> it reads up to the spot however far that is (about a second for four minutes).
    /// <paramref name="whole"/> fetches a stream first, so that it cannot drop out later.</summary>
    public static TrackSlot Open(string uri, float gain, TimeSpan start = default, bool exact = false, bool whole = false)
    {
        // Media Foundation cannot open Ogg Opus, so local .opus files use their own decoder
        WaveStream reader = uri.EndsWith(".opus", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(uri)
            ? new OpusWaveStream(uri)
            : (whole || exact && start > ReadUpTo) && uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                // reading far into a stream takes Media Foundation about ten seconds, so the song is fetched whole first
                ? new StreamMediaFoundationReader(new System.IO.MemoryStream(FetchBytes(uri)))
            : new MediaFoundationReader(uri);
        try
        {
            var hasLength = reader.TotalTime > TimeSpan.Zero;
            var pastEnd = hasLength && start >= reader.TotalTime;
            var inside = hasLength && start > TimeSpan.Zero && !pastEnd;
            var jump = pastEnd || (inside && start > ReadUpTo && !exact);
            var target = pastEnd ? reader.TotalTime : start;
            if (jump)
                reader.CurrentTime = target;
            ISampleProvider sp = reader.ToSampleProvider();
            if (sp.WaveFormat.Channels == 1)
                sp = new MonoToStereoSampleProvider(sp);
            else if (sp.WaveFormat.Channels > 2)
            {
                var mux = new MultiplexingSampleProvider([sp], 2);
                mux.ConnectInputToOutput(0, 0);
                mux.ConnectInputToOutput(1, 1);
                sp = mux;
            }
            if (sp.WaveFormat.SampleRate != Rate)
                sp = new WdlResamplingSampleProvider(sp, Rate);
            var slot = new TrackSlot(uri, reader, sp, gain);
            if (jump)
                slot.Jumped(target);
            else if (inside)
            {
                var skipped = new float[Rate * 2 / 10];
                for (var left = (long)(start.TotalSeconds * Rate) * 2; left > 0;)
                {
                    var n = slot.Read(skipped, 0, (int)Math.Min(left, skipped.Length));
                    if (n <= 0)
                        break;
                    left -= n;
                }
            }
            return slot;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    /// <summary>Time left in the source; effectively unlimited when its length is unknown.</summary>
    public TimeSpan Remaining
    {
        get
        {
            try
            {
                return Reader.TotalTime <= TimeSpan.Zero ? TimeSpan.MaxValue : Reader.TotalTime - Elapsed;
            }
            catch (ObjectDisposedException)
            {
                return TimeSpan.Zero;
            }
        }
    }

    /// <summary>Where the source is now.</summary>
    public TimeSpan Elapsed
    {
        get
        {
            try
            {
                lock (_partLock)
                    if (_part is not null)
                        return TimeAt(Frame);
                return Reader.CurrentTime;
            }
            catch (ObjectDisposedException)
            {
                return TimeSpan.Zero;
            }
        }
    }

    /// <summary>Fills up to <paramref name="count"/> samples; fewer only at the end of the track.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var read = 0;
        try
        {
            while (read < count)
            {
                var n = Raw(buffer, offset + read, count - read);
                if (n <= 0)
                    break;
                read += n;
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // a failing stream ends the track
        }
        var gain = Gain;
        if (gain != 1f || _applied != 1f)
            for (var i = 0; i < read; i++)
            {
                if (_applied != gain)
                    _applied = _applied < gain ? Math.Min(gain, _applied + GainStep) : Math.Max(gain, _applied - GainStep);
                buffer[offset + i] *= _applied;
            }
        return read;
    }

    public void Dispose() => Reader.Dispose();
}

/// <summary>Plays one track and continues into a preloaded next one with no gap, or overlapped (crossfade) when asked to.
/// Runs on the audio thread; <see cref="Advanced"/> and <see cref="Ended"/> are raised there.</summary>
internal sealed class GaplessEngine : ISampleProvider
{
    private sealed record LeadMark(TrackSlot Slot, long Zero);

    private readonly object _lock = new();
    private volatile TrackSlot? _cur;
    private TrackSlot? _next, _old;
    private TimeSpan _nextFade;
    private TimeSpan? _nextOut; // a custom transition: where in the current song the next one comes in
    private bool _cueHeld; // the out point came while the last fade was still running
    private double _nextSpeed = 1; // how fast the current song plays while the two overlap, so that the beats stay together
    private TempoStretch? _oldStretch;
    private int _fadeTotal, _fadePos;
    private bool _fadeEven; // both sides may be the same sound, which an equal-power fade would make louder
    private bool _endedRaised;
    private float[] _scratch = new float[0];
    private long _out; // frames handed over since the output opened
    private volatile LeadMark? _lead;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TrackSlot.Rate, 2);

    public event Action<string>? Advanced;
    public event Action? Ended;

    /// <summary>0..1 multiplier on everything (sleep-timer fade).</summary>
    public float FadeLevel { get; set; } = 1f;

    public TrackSlot? Current => _cur;

    /// <summary>The song read last, and the output frame its first frame went out at, or would have. Null before the current
    /// song has been read, and after a jump that may have landed beside its mark.</summary>
    public (string Uri, long Zero)? Lead =>
        _lead is { } lead && lead.Slot == _cur && lead.Slot.Exact ? (lead.Slot.Uri, lead.Zero) : null;

    /// <summary>Counts from here: a new output starts at its own zero.</summary>
    public void OutputOpened()
    {
        lock (_lock)
        {
            _out = 0;
            _lead = null;
        }
    }

    /// <summary>Puts the same song, opened at another place, where <paramref name="old"/> was; false when that is not on any more.</summary>
    public bool Replace(TrackSlot old, TrackSlot slot)
    {
        lock (_lock)
        {
            if (_cur != old)
                return false;
            Drop(_cur);
            Drop(_old);
            _old = null;
            _cur = slot;
            _endedRaised = false;
            return true;
        }
    }

    /// <summary>Puts the same song with a part to repeat in the place of <paramref name="old"/>, carrying on where it is, or from the
    /// start of the part when that is somewhere else. False when <paramref name="old"/> is not on any more.</summary>
    public bool Repeat(TrackSlot old, TrackSlot part)
    {
        lock (_lock)
        {
            if (_cur != old)
                return false;
            Drop(_old);
            part.GoTo(old.Frame);
            part.Gain = old.Gain;
            (_old, _oldStretch, _cur) = (old, null, part);
            (_fadeTotal, _fadePos, _fadeEven) = (TrackSlot.Seam, 0, true);
            _endedRaised = false;
            return true;
        }
    }

    public void SetCurrent(TrackSlot slot)
    {
        lock (_lock)
        {
            Drop(_cur);
            Drop(_next);
            Drop(_old);
            _next = _old = null;
            _cur = slot;
            _nextOut = null;
            _cueHeld = false;
            _endedRaised = false;
        }
    }

    /// <summary>The song to follow. With <paramref name="outAt"/> it comes in at that point of the current song
    /// (overlapped by <paramref name="fade"/>, zero being a cut), the current song playing at <paramref name="speed"/>
    /// meanwhile; without, <paramref name="fade"/> before the end.</summary>
    public void SetNext(TrackSlot? slot, TimeSpan fade, TimeSpan? outAt = null, double speed = 1)
    {
        lock (_lock)
        {
            if (_cur is null)
            {
                Drop(slot);
                return;
            }
            Drop(_next);
            _next = slot;
            _nextFade = fade;
            _nextOut = outAt;
            _nextSpeed = speed;
            _cueHeld = false;
        }
    }

    /// <summary>A new gain for the song waiting to follow, without opening it again.</summary>
    public void SetNextGain(float gain)
    {
        lock (_lock)
            if (_next is not null)
                _next.Gain = gain;
    }

    public void Clear()
    {
        lock (_lock)
        {
            Drop(_cur);
            Drop(_next);
            Drop(_old);
            _cur = _next = _old = null;
        }
    }

    private static void Drop(TrackSlot? slot)
    {
        if (slot is not null)
            Task.Run(slot.Dispose);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        List<string>? advanced = null;
        var ended = false;
        lock (_lock)
        {
            var written = 0;
            while (written < count && _cur is { } cur)
            {
                var want = count - written;
                if (_next is not null && _nextOut is { } outAt)
                {
                    var until = outAt - cur.Elapsed;
                    if (until > TimeSpan.Zero)
                        want = (int)Math.Min(want, Math.Max(2, (long)(until.TotalSeconds * TrackSlot.Rate) * 2));
                    else if (_old is not null && _nextFade > TimeSpan.Zero)
                        _cueHeld = true;
                    else if (_cueHeld || until > -DiscusDesktop.Core.Cue.Grace) // long passed (a seek, a slow stream): the song ends as usual
                    {
                        var nextUri = StartCue();
                        if (nextUri is not null)
                            (advanced ??= []).Add(nextUri);
                        cur = _cur!;
                    }
                }
                else if (_old is null && _next is not null && _nextFade > TimeSpan.Zero)
                {
                    var remaining = cur.Remaining;
                    if (remaining <= _nextFade)
                    {
                        var nextUri = BeginCrossfade(Math.Max(2, (int)((_nextFade < remaining ? _nextFade : remaining).TotalSeconds * TrackSlot.Rate)));
                        (advanced ??= []).Add(nextUri);
                        cur = _cur!;
                    }
                    else if (remaining != TimeSpan.MaxValue)
                    {
                        var frames = (long)((remaining - _nextFade).TotalSeconds * TrackSlot.Rate) + 1;
                        want = (int)Math.Min(want, Math.Max(2, frames * 2));
                    }
                }
                want &= ~1;
                if (want < 2)
                    break;
                _lead = new LeadMark(cur, _out + written / 2 - cur.Frame);
                var n = cur.Read(buffer, offset + written, want);
                if (_old is not null)
                    MixOld(buffer, offset + written, n);
                written += n;
                if (n >= want)
                    continue;
                if (_next is not null)
                {
                    var finished = _cur;
                    _cur = _next;
                    _next = null;
                    _nextFade = TimeSpan.Zero;
                    _nextOut = null;
                    _cueHeld = false;
                    Drop(finished);
                    (advanced ??= []).Add(_cur.Uri);
                }
                else
                {
                    if (!_endedRaised)
                    {
                        _endedRaised = true;
                        ended = true;
                    }
                    break;
                }
            }
            // one by one: the output's buffer is a byte[] seen as float[], of which Array.Clear would leave three quarters
            for (var i = written; i < count; i++)
                buffer[offset + i] = 0;
            _out += count / 2;
            var level = FadeLevel;
            for (var i = 0; i < count; i++)
            {
                var s = buffer[offset + i] * level;
                buffer[offset + i] = s > 1f ? 1f : s < -1f ? -1f : s;
            }
            if (AudioLevels.Enabled)
                AudioLevels.Feed(buffer, offset, count); // the Complex mode's visuals
        }
        if (advanced is not null)
            foreach (var uri in advanced)
                Advanced?.Invoke(uri);
        if (ended)
            Ended?.Invoke();
        return count;
    }

    /// <summary>The out point is here: overlap as long as both songs have that much left, or cut.</summary>
    private string StartCue()
    {
        var length = _nextFade;
        foreach (var left in new[] { _cur!.Remaining == TimeSpan.MaxValue ? TimeSpan.MaxValue : _cur.Remaining / _nextSpeed, _next!.Remaining })
            if (left < length)
                length = left;
        var frames = (int)(length.TotalSeconds * TrackSlot.Rate);
        if (frames >= 2)
            return BeginCrossfade(frames, _nextSpeed);
        Drop(_old);
        _old = null;
        _oldStretch = null;
        Drop(_cur);
        _cur = _next;
        _next = null;
        _nextFade = TimeSpan.Zero;
        _nextOut = null;
        _cueHeld = false;
        return _cur!.Uri;
    }

    private string BeginCrossfade(int frames, double speed = 1)
    {
        Drop(_old);
        _old = _cur;
        _oldStretch = speed == 1 ? null : new TempoStretch(new SlotSource(_old!)) { Speed = (float)speed };
        _cur = _next;
        _next = null;
        _nextFade = TimeSpan.Zero;
        _nextOut = null;
        _cueHeld = false;
        _fadeTotal = frames;
        _fadePos = 0;
        _fadeEven = false;
        return _cur!.Uri;
    }

    /// <summary>Blends the fading-out track into the samples just read of the new one (equal-power curves).</summary>
    private void MixOld(float[] buffer, int offset, int samples)
    {
        if (_scratch.Length < samples)
            _scratch = new float[samples];
        var got = _oldStretch?.Read(_scratch, 0, samples) ?? _old!.Read(_scratch, 0, samples);
        for (var i = 0; i < samples; i += 2)
        {
            var t = Math.Min(1.0, (_fadePos + i / 2) / (double)_fadeTotal);
            var wNew = (float)(_fadeEven ? t : Math.Sin(t * Math.PI / 2));
            var wOld = (float)(_fadeEven ? 1 - t : Math.Cos(t * Math.PI / 2));
            var oldL = i < got ? _scratch[i] : 0f;
            var oldR = i + 1 < got ? _scratch[i + 1] : 0f;
            buffer[offset + i] = buffer[offset + i] * wNew + oldL * wOld;
            buffer[offset + i + 1] = buffer[offset + i + 1] * wNew + oldR * wOld;
        }
        _fadePos += samples / 2;
        if (_fadePos >= _fadeTotal || got < samples)
        {
            Drop(_old);
            _old = null;
        }
    }
}

/// <summary>A slot as a stream, for <see cref="TempoStretch"/>.</summary>
internal sealed class SlotSource(TrackSlot slot) : ISampleProvider
{
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TrackSlot.Rate, 2);

    public int Read(float[] buffer, int offset, int count) => slot.Read(buffer, offset, count);
}

/// <summary>Plays a stereo float stream faster or slower at the same pitch (WSOLA: overlapping pieces, each moved a little to
/// where it continues the last one best). At 1x the samples pass through untouched.</summary>
internal sealed class TempoStretch(ISampleProvider source) : ISampleProvider
{
    private const int Hop = 1024, Seek = 512, Size = Hop * 2; // frames

    private static readonly float[] Window = Enumerable.Range(0, Size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size))).ToArray();

    private float[] _in = new float[Size * 8];
    private readonly float[] _tail = new float[Hop * 2], _out = new float[Hop * 2];
    private int _have, _prev, _outAt = Hop * 2; // _have and _prev in frames
    private double _pos; // where the next piece would be taken without the adjustment
    private float[] _rest = []; // read ahead when the speed went back to 1: played before anything new
    private int _restAt;
    private volatile int _ahead;
    private bool _first = true;
    private volatile bool _reset;
    private volatile float _speed = 1f;

    public WaveFormat WaveFormat => source.WaveFormat;

    public float Speed
    {
        get => _speed;
        set => _speed = Math.Clamp(value, 0.3f, 3f); // half speed at a higher key asks for less than half
    }

    /// <summary>How many frames of the song have been read but not handed over yet.</summary>
    public int Ahead => _ahead;

    /// <summary>Forgets what was read ahead: after a seek, a stop or another song.</summary>
    public void Reset() => _reset = true;

    public int Read(float[] buffer, int offset, int count)
    {
        var speed = _speed;
        var reset = _reset;
        if (reset)
            (_rest, _restAt) = ([], 0);
        else if (speed == 1f && !_first)
        {
            // what is left of this piece, then the song from where the next one would have carried on
            var next = (_prev + Hop) * 2;
            _rest = [.. _out[_outAt..], .. _in[next..(_have * 2)], .. _rest[_restAt..]];
            _restAt = 0;
        }
        if (reset || speed == 1f)
        {
            if (reset)
                _reset = false;
            _have = _prev = 0;
            _pos = 0;
            _first = true;
            _outAt = _out.Length;
            Array.Clear(_tail);
        }
        if (speed == 1f)
        {
            var done = Pull(buffer, offset, count);
            if (done < count && done > 0)
                done += Pull(buffer, offset + done, count - done);
            _ahead = (_rest.Length - _restAt) / 2;
            return done;
        }
        var written = 0;
        while (written < count)
        {
            if (_outAt == _out.Length && !Step(speed))
                break;
            var n = Math.Min(count - written, _out.Length - _outAt);
            // sample by sample: the output's buffer is a byte[] seen as float[], which Array.Copy refuses
            for (var i = 0; i < n; i++)
                buffer[offset + written + i] = _out[_outAt + i];
            _outAt += n;
            written += n;
        }
        _ahead = Math.Max(0, _have - _prev - Hop) + (int)((_out.Length - _outAt) / 2 * speed) + (_rest.Length - _restAt) / 2;
        return written;
    }

    /// <summary>Reads what is left over first, then the source.</summary>
    private int Pull(float[] buffer, int offset, int count)
    {
        if (_restAt == _rest.Length)
            return source.Read(buffer, offset, count);
        var n = Math.Min(count, _rest.Length - _restAt);
        for (var i = 0; i < n; i++)
            buffer[offset + i] = _rest[_restAt + i];
        _restAt += n;
        return n;
    }

    /// <summary>Makes the next <see cref="Hop"/> frames; false when the source has run out.</summary>
    private bool Step(float speed)
    {
        var nominal = (int)_pos;
        var need = Math.Max(nominal + Seek + Size, _prev + Size);
        while (_have < need)
        {
            var want = (need - _have) * 2;
            if (_in.Length < _have * 2 + want)
                Array.Resize(ref _in, (_have * 2 + want) * 2);
            var got = Pull(_in, _have * 2, want);
            if (got <= 1)
                return false;
            _have += got / 2;
        }
        var best = _first ? nominal : Match(nominal, _prev + Hop);
        for (var i = 0; i < Hop * 2; i++)
        {
            _out[i] = _first ? _in[best * 2 + i] : _tail[i] + _in[best * 2 + i] * Window[i / 2]; // starts at full level: it carries on from the plain sound
            _tail[i] = _in[(best + Hop) * 2 + i] * Window[Hop + i / 2];
        }
        _outAt = 0;
        _first = false;
        _prev = best;
        _pos += Hop * (double)speed;
        var drop = Math.Min(_prev + Hop, (int)_pos - Seek);
        if (drop > 0)
        {
            Array.Copy(_in, drop * 2, _in, 0, (_have - drop) * 2);
            _have -= drop;
            _prev -= drop;
            _pos -= drop;
        }
        return true;
    }

    /// <summary>The start near <paramref name="nominal"/> that sounds most like what would have followed at <paramref name="target"/>.</summary>
    private int Match(int nominal, int target)
    {
        var best = nominal;
        var bestScore = double.MinValue;
        for (var at = Math.Max(0, nominal - Seek); at <= nominal + Seek; at++)
        {
            double sum = 0, power = 1e-9;
            for (var i = 0; i < Hop; i += 4)
            {
                var a = _in[(at + i) * 2] + _in[(at + i) * 2 + 1];
                var b = _in[(target + i) * 2] + _in[(target + i) * 2 + 1];
                sum += a * b;
                power += a * a;
            }
            var score = sum / Math.Sqrt(power);
            if (score > bestScore)
                (best, bestScore) = (at, score);
        }
        return best;
    }
}

/// <summary>Ten-band graphic equaliser (peaking filters) over a stereo float stream; passes the audio through untouched when off or flat.</summary>
internal sealed class Equalizer : ISampleProvider
{
    private static readonly double[] Freqs = DiscusDesktop.Core.EqPresets.Bands;

    private readonly ISampleProvider _source;
    private readonly object _lock = new();
    private readonly BiQuadFilter?[][] _filters = [new BiQuadFilter?[10], new BiQuadFilter?[10]];
    private double[] _gains = new double[10];
    private bool _enabled, _dirty = true;

    public Equalizer(ISampleProvider source) => _source = source;

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>Turns the equaliser on or off and sets the ten gains in dB.</summary>
    public void Set(bool enabled, IReadOnlyList<double>? gains)
    {
        lock (_lock)
        {
            _enabled = enabled;
            for (var i = 0; i < 10; i++)
                _gains[i] = gains is { Count: 10 } ? Math.Clamp(gains[i], -DiscusDesktop.Core.EqPresets.MaxDb, DiscusDesktop.Core.EqPresets.MaxDb) : 0;
            _dirty = true;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var n = _source.Read(buffer, offset, count);
        lock (_lock)
        {
            if (!_enabled || _gains.All(g => Math.Abs(g) < 0.05))
                return n;
            if (_dirty)
            {
                for (var b = 0; b < 10; b++)
                    for (var ch = 0; ch < 2; ch++)
                        if (Math.Abs(_gains[b]) < 0.05)
                            _filters[ch][b] = null;
                        else if (_filters[ch][b] is { } filter) // a new one would start from silence, which clicks
                            filter.SetPeakingEq(TrackSlot.Rate, (float)Freqs[b], 1.41f, (float)_gains[b]);
                        else
                            _filters[ch][b] = BiQuadFilter.PeakingEQ(TrackSlot.Rate, (float)Freqs[b], 1.41f, (float)_gains[b]);
                _dirty = false;
            }
            for (var i = 0; i < n; i++)
            {
                var s = buffer[offset + i];
                foreach (var f in _filters[i & 1])
                    if (f is not null)
                        s = f.Transform(s);
                buffer[offset + i] = s > 1f ? 1f : s < -1f ? -1f : s;
            }
        }
        return n;
    }
}

