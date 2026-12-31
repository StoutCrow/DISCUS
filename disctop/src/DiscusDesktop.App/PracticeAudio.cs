using NAudio.Dsp;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Plays higher or lower at the same speed: the tempo stage makes the song longer or shorter by as much as reading it
/// faster or slower takes back. At key 0 the samples pass through untouched.</summary>
internal sealed class KeyShift(TempoStretch tempo) : ISampleProvider
{
    public const int Most = 6;
    private const int Half = 16, Phases = 256; // frames each side of a point, and points between two frames

    private readonly float[] _table = new float[(Phases + 1) * Half * 2];
    private double _tableFor;
    private float[] _in = new float[8192];
    private int _have = Half; // the frames before the first one are silence
    private double _pos = Half;
    private volatile bool _reset;
    private volatile int _key, _ahead;
    private volatile float _speed = 1;

    public WaveFormat WaveFormat => tempo.WaveFormat;

    public int Key
    {
        get => _key;
        set => _key = Math.Clamp(value, -Most, Most);
    }

    public float Speed
    {
        get => _speed;
        set => _speed = value;
    }

    /// <summary>How many frames have been read but not handed over yet.</summary>
    public int Ahead => _ahead;

    public void Reset() => _reset = true;

    public int Read(float[] buffer, int offset, int count)
    {
        var key = _key;
        var ratio = key == 0 ? 1 : Math.Pow(2, key / 12.0);
        tempo.Speed = (float)(_speed / ratio);
        if (_reset)
        {
            _reset = false;
            Array.Clear(_in, 0, Half * 2);
            (_have, _pos) = (Half, Half);
        }
        if (key == 0)
            return Plain(buffer, offset, count);

        if (_tableFor != ratio)
            MakeTable(ratio);
        var frames = count / 2;
        var need = (int)(_pos + frames * ratio) + Half + 2;
        Grow(need);
        while (_have < need && tempo.Read(_in, _have * 2, (need - _have) * 2) is > 1 and var got)
            _have += got / 2;
        var done = 0;
        for (; done < frames && (int)_pos + Half < _have; done++, _pos += ratio)
        {
            var at = (int)_pos;
            var point = (_pos - at) * Phases;
            var row = (int)point;
            var part = (float)(point - row);
            row *= Half * 2;
            float left = 0, right = 0;
            for (int i = 0, from = (at - Half + 1) * 2; i < Half * 2; i++, from += 2)
            {
                var w = _table[row + i] + (_table[row + Half * 2 + i] - _table[row + i]) * part;
                left += _in[from] * w;
                right += _in[from + 1] * w;
            }
            buffer[offset + done * 2] = Math.Clamp(left, -1f, 1f);
            buffer[offset + done * 2 + 1] = Math.Clamp(right, -1f, 1f);
        }
        Keep((int)_pos - Half);
        _ahead = _have - (int)_pos;
        return done * 2;
    }

    /// <summary>What was read ahead plays out first, then the song itself. The last frames are kept, to start from.</summary>
    private int Plain(float[] buffer, int offset, int count)
    {
        var left = Math.Min(count, (_have - (int)_pos) * 2);
        for (var i = 0; i < left; i++)
            buffer[offset + i] = _in[(int)_pos * 2 + i];
        var n = left + (left < count ? tempo.Read(buffer, offset + left, count - left) : 0);
        _pos = (int)_pos + left / 2;
        if ((int)_pos == _have)
        {
            // the newest Half frames stay, wherever they came from
            var fresh = Math.Min(Half, (n - left) / 2);
            Grow(_have + fresh);
            for (var i = 0; i < fresh * 2; i++)
                _in[_have * 2 + i] = buffer[offset + n - fresh * 2 + i];
            _have += fresh;
            _pos = _have;
        }
        Keep((int)_pos - Half);
        _ahead = _have - (int)_pos;
        return n;
    }

    private void Grow(int frames)
    {
        if (_in.Length < frames * 2)
            Array.Resize(ref _in, frames * 4);
    }

    private void Keep(int from)
    {
        if (from <= 0)
            return;
        Array.Copy(_in, from * 2, _in, 0, (_have - from) * 2);
        _have -= from;
        _pos -= from;
    }

    /// <summary>A windowed sinc for each point between two frames; reading faster, it also takes away what would fold back.</summary>
    private void MakeTable(double ratio)
    {
        var cut = Math.Min(1, 1 / ratio);
        for (var p = 0; p <= Phases; p++)
        {
            double sum = 0;
            for (var i = 0; i < Half * 2; i++)
            {
                var x = i - Half + 1 - (double)p / Phases;
                var sinc = x == 0 ? cut : Math.Sin(Math.PI * x * cut) / (Math.PI * x);
                var w = Math.Abs(x) >= Half ? 0 : sinc * (0.5 + 0.5 * Math.Cos(Math.PI * x / Half));
                _table[p * Half * 2 + i] = (float)w;
                sum += w;
            }
            for (var i = 0; i < Half * 2; i++)
                _table[p * Half * 2 + i] /= (float)sum;
        }
        _tableFor = ratio;
    }
}

/// <summary>Takes down what both channels share, which is where the singer nearly always is, pitch by pitch, so what sits to one
/// side stays where it was. Bass is left alone. Other sounds in the middle go too, and a voice's echo stays.</summary>
internal sealed class CenterCut(ISampleProvider source) : ISampleProvider
{
    private const int Bits = 12, Size = 1 << Bits, Hop = Size / 4;
    private const double BassEnd = 110, FullFrom = 200; // Hz

    private static readonly float[] Window = Enumerable.Range(0, Size).Select(i => (float)Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size))).ToArray();

    private readonly float[] _raw = new float[Size * 2], _made = new float[Size * 2], _weight = new float[Size];
    private readonly float[] _out = new float[Size * 2];
    private readonly Complex[] _bins = new Complex[Size];
    private int _have, _outAt, _outEnd; // _have in frames, the others in samples
    private float _applied;
    private volatile bool _on, _reset;
    private volatile float _amount;
    private volatile int _ahead;

    public WaveFormat WaveFormat => source.WaveFormat;

    /// <summary>Off, the samples pass through untouched, after what had been read ahead.</summary>
    public bool On
    {
        get => _on;
        set => _on = value;
    }

    public float Amount
    {
        get => _amount;
        set => _amount = Math.Clamp(value, 0, 1);
    }

    /// <summary>How many frames have been read but not handed over yet.</summary>
    public int Ahead => _ahead;

    public void Reset() => _reset = true;

    public int Read(float[] buffer, int offset, int count)
    {
        if (_reset)
        {
            _reset = false;
            Forget();
            _outAt = _outEnd = 0;
            _applied = _amount;
        }
        var on = _on;
        var written = 0;
        while (written < count)
        {
            if (_outAt == _outEnd)
            {
                if (!on && _have == 0)
                {
                    _applied = 0;
                    written += source.Read(buffer, offset + written, count - written);
                    break;
                }
                if (!on)
                    HandOver(_have);
                else if (!Step())
                    break;
            }
            var n = Math.Min(count - written, _outEnd - _outAt);
            for (var i = 0; i < n; i++)
                buffer[offset + written + i] = _out[_outAt + i];
            _outAt += n;
            written += n;
        }
        _ahead = _have + (_outEnd - _outAt) / 2;
        return written;
    }

    private void Forget()
    {
        _have = 0;
        Array.Clear(_made);
        Array.Clear(_weight);
    }

    /// <summary>Gives the first frames. Where not every window has been over them yet, or never will, the song itself fills in, so
    /// starting and stopping never dips.</summary>
    private void HandOver(int frames)
    {
        for (var i = 0; i < frames; i++)
            for (var ch = 0; ch < 2; ch++)
                _out[i * 2 + ch] = Math.Clamp(_made[i * 2 + ch] + _raw[i * 2 + ch] * (1 - _weight[i]), -1f, 1f);
        (_outAt, _outEnd) = (0, frames * 2);
        if (frames == _have)
        {
            Forget();
            return;
        }
        Array.Copy(_raw, frames * 2, _raw, 0, (Size - frames) * 2);
        Array.Copy(_made, frames * 2, _made, 0, (Size - frames) * 2);
        Array.Copy(_weight, frames, _weight, 0, Size - frames);
        Array.Clear(_made, (Size - frames) * 2, frames * 2);
        Array.Clear(_weight, Size - frames, frames);
        _have -= frames;
    }

    private bool Step()
    {
        while (_have < Size)
        {
            var got = source.Read(_raw, _have * 2, (Size - _have) * 2);
            if (got <= 1)
                return false;
            _have += got / 2;
        }
        _applied += Math.Clamp(_amount - _applied, -0.25f, 0.25f);
        for (var i = 0; i < Size; i++)
            _bins[i] = new Complex { X = _raw[i * 2] * Window[i], Y = _raw[i * 2 + 1] * Window[i] };
        FastFourierTransform.FFT(true, Bits, _bins); // left in the real part, right in the imaginary: one transform does both
        for (var k = 1; k < Size / 2; k++)
        {
            var hz = (double)k * TrackSlot.Rate / Size;
            var take = _applied * (float)Math.Clamp((hz - BassEnd) / (FullFrom - BassEnd), 0, 1);
            if (take == 0)
                continue;
            var (a, b) = (_bins[k], _bins[Size - k]);
            var (leftX, leftY) = ((a.X + b.X) / 2, (a.Y - b.Y) / 2);
            var (rightX, rightY) = ((a.Y + b.Y) / 2, (b.X - a.X) / 2);
            var (sumX, sumY, diffX, diffY) = (leftX + rightX, leftY + rightY, leftX - rightX, leftY - rightY);
            var sum = sumX * sumX + sumY * sumY;
            if (sum <= 1e-20f)
                continue;
            // the most that can be taken from both so that what is left of the two has nothing in common
            var share = 0.5f - 0.5f * MathF.Sqrt((diffX * diffX + diffY * diffY) / sum);
            if (share <= 0)
                continue;
            var (x, y) = (sumX * share * take, sumY * share * take);
            _bins[k] = new Complex { X = a.X - x + y, Y = a.Y - y - x };
            _bins[Size - k] = new Complex { X = b.X - x - y, Y = b.Y + y - x };
        }
        FastFourierTransform.FFT(false, Bits, _bins);
        for (var i = 0; i < Size; i++)
        {
            // four windows lie over each frame, and their squares add up to two
            _made[i * 2] += _bins[i].X * Window[i] / 2;
            _made[i * 2 + 1] += _bins[i].Y * Window[i] / 2;
            _weight[i] += Window[i] * Window[i] / 2;
        }
        HandOver(Hop);
        return true;
    }
}

/// <summary>Whether a song has any stereo to take the middle out of.</summary>
internal static class StereoCheck
{
    private static readonly TimeSpan LooksAt = TimeSpan.FromMinutes(3);

    /// <summary>True at the first half second in which the two channels differ; false when they never do.</summary>
    public static bool HasSides(string uri, CancellationToken cancel)
    {
        using var slot = TrackSlot.Open(uri, 1f);
        var block = new float[TrackSlot.Rate];
        while (slot.Frame < LooksAt.TotalSeconds * TrackSlot.Rate && slot.Read(block, 0, block.Length) is > 0 and var n)
        {
            cancel.ThrowIfCancellationRequested();
            double middle = 0, side = 0;
            for (var i = 0; i + 1 < n; i += 2)
            {
                middle += Math.Pow(block[i] + block[i + 1], 2);
                side += Math.Pow(block[i] - block[i + 1], 2);
            }
            if (side > 0.01 && side > middle * 1e-4) // 40 dB down is what a lossy file makes of a mono song
                return true;
        }
        return false;
    }
}
