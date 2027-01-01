namespace DiscusDesktop.Core;

/// <summary>A studio track's mixer strip. Every default leaves the sound as it is.</summary>
public sealed record TrackSettings(double Volume = 1, double Pan = 0, bool Mute = false, bool Solo = false,
    double Bass = 0, double Mid = 0, double Treble = 0, double Compress = 0, double Echo = 0, double Reverb = 0)
{
    public bool HasTail => Echo > 0 || Reverb > 0;
}

/// <summary>Sound math on interleaved stereo.</summary>
public static class Dsp
{
    /// <summary>The song at another speed and pitch. The result is always frames / speed long, so clip times hold.
    /// With <paramref name="keepPitch"/> off, the pitch moves with the speed, as on a turntable.</summary>
    public static short[] Change(short[] samples, double speed, int semitones, bool keepPitch)
    {
        var frames = samples.Length / 2;
        var length = (int)(frames / speed);
        var pitch = (keepPitch ? 1 : speed) * Math.Pow(2, semitones / 12.0);
        var tuned = pitch == 1 ? samples : Resample(samples, pitch);
        if (tuned.Length / 2 == length)
            return tuned;
        return Math.Abs(tuned.Length / 2 - length) <= 1 ? Fit(tuned, length) : Stretch(tuned, length);
    }

    private static short[] Fit(short[] samples, int frames)
    {
        var fitted = new short[frames * 2];
        Array.Copy(samples, fitted, Math.Min(samples.Length, fitted.Length));
        return fitted;
    }

    private static short[] Resample(short[] samples, double step)
    {
        var last = samples.Length / 2 - 1;
        var result = new short[(int)((last + 1) / step) * 2];
        for (var f = 0; f < result.Length / 2; f++)
        {
            var at = f * step;
            var a = Math.Min((int)at, last);
            var b = Math.Min(a + 1, last);
            var part = at - a;
            for (var side = 0; side < 2; side++)
                result[f * 2 + side] = (short)(samples[a * 2 + side] * (1 - part) + samples[b * 2 + side] * part);
        }
        return result;
    }

    // WSOLA: overlapping grains, each taken where it best continues the one before, so the pitch stays
    private static short[] Stretch(short[] samples, int length)
    {
        const int Grain = 2048, Hop = Grain / 2, Reach = 512;
        var frames = samples.Length / 2;
        var sum = new float[length * 2];
        var weight = new float[length];
        var window = new float[Grain];
        for (var i = 0; i < Grain; i++)
            window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / Grain));
        var taken = 0;
        for (var to = 0; to < length; to += Hop)
        {
            var nominal = (int)((long)to * frames / Math.Max(1, length));
            var from = nominal;
            if (to > 0)
            {
                var follow = taken + Hop; // what would come next if nothing were stretched
                var best = double.MinValue;
                for (var offset = -Reach; offset <= Reach; offset += 4)
                {
                    var at = nominal + offset;
                    if (at < 0 || at + Hop >= frames || follow + Hop >= frames)
                        continue;
                    double score = 0, energy = 1;
                    for (var i = 0; i < Hop; i += 8)
                    {
                        double x = samples[(at + i) * 2] + samples[(at + i) * 2 + 1];
                        score += x * (samples[(follow + i) * 2] + samples[(follow + i) * 2 + 1]);
                        energy += x * x;
                    }
                    score /= Math.Sqrt(energy);
                    if (score > best)
                        (best, from) = (score, at);
                }
            }
            taken = from;
            for (var i = 0; i < Grain && to + i < length && from + i < frames; i++)
            {
                sum[(to + i) * 2] += samples[(from + i) * 2] * window[i];
                sum[(to + i) * 2 + 1] += samples[(from + i) * 2 + 1] * window[i];
                weight[to + i] += window[i];
            }
        }
        var result = new short[length * 2];
        for (var i = 0; i < result.Length; i++)
            result[i] = (short)Math.Clamp(sum[i] / Math.Max(0.001f, weight[i / 2]), short.MinValue, short.MaxValue);
        return result;
    }
}

/// <summary>One track's effects: three-band EQ, compressor, echo, reverb, volume and pan. It remembers what went
/// before, so each track has its own and it is fed in order.</summary>
public sealed class TrackEffects
{
    private readonly int _rate;
    private readonly Biquad[] _bands = [new(), new(), new()];
    private readonly float[] _echo;
    private readonly Comb[] _combs;
    private int _echoAt;
    private double _loud;
    private TrackSettings _settings = new();
    private double _echoSeconds = 0.375;

    private sealed class Comb(int length)
    {
        private readonly float[] _line = new float[length];
        private int _at;
        private float _damp;

        public float Next(float input)
        {
            var output = _line[_at];
            _damp = output * 0.7f + _damp * 0.3f;
            _line[_at] = input + _damp * 0.8f;
            _at = (_at + 1) % _line.Length;
            return output;
        }

        public void Clear() => (_damp, _at) = (0, Clean());
        private int Clean() { Array.Clear(_line); return 0; }
    }

    private sealed class Biquad
    {
        private double _b0 = 1, _b1, _b2, _a1, _a2;
        private readonly double[] _z1 = new double[2], _z2 = new double[2];

        /// <summary>A low shelf, peak or high shelf (the Audio EQ Cookbook).</summary>
        public void Set(int kind, double hertz, double decibels, int rate)
        {
            var a = Math.Pow(10, decibels / 40);
            var w = 2 * Math.PI * hertz / rate;
            var (cos, alpha) = (Math.Cos(w), Math.Sin(w) / Math.Sqrt(2));
            var k = 2 * Math.Sqrt(a) * alpha;
            var (b0, b1, b2, a0, a1, a2) = kind switch
            {
                0 => (a * (a + 1 - (a - 1) * cos + k), 2 * a * (a - 1 - (a + 1) * cos), a * (a + 1 - (a - 1) * cos - k),
                    a + 1 + (a - 1) * cos + k, -2 * (a - 1 + (a + 1) * cos), a + 1 + (a - 1) * cos - k),
                2 => (a * (a + 1 + (a - 1) * cos + k), -2 * a * (a - 1 + (a + 1) * cos), a * (a + 1 + (a - 1) * cos - k),
                    a + 1 - (a - 1) * cos + k, 2 * (a - 1 - (a + 1) * cos), a + 1 - (a - 1) * cos - k),
                _ => (1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a),
            };
            (_b0, _b1, _b2, _a1, _a2) = (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
        }

        public float Next(float x, int side)
        {
            var y = _b0 * x + _z1[side];
            _z1[side] = _b1 * x - _a1 * y + _z2[side];
            _z2[side] = _b2 * x - _a2 * y;
            return (float)y;
        }

        public void Clear() { Array.Clear(_z1); Array.Clear(_z2); }
    }

    public TrackEffects(int rate)
    {
        _rate = rate;
        _echo = new float[rate * 4]; // two seconds of stereo
        _combs = new[] { 1116, 1188, 1277, 1356, 1139, 1211, 1300, 1379 }.Select(n => new Comb(n * rate / 44100)).ToArray();
    }

    public void Set(TrackSettings settings, double echoSeconds)
    {
        _settings = settings;
        _echoSeconds = Math.Clamp(echoSeconds, 0.05, 1.9);
        _bands[0].Set(0, 200, settings.Bass, _rate);
        _bands[1].Set(1, 1000, settings.Mid, _rate);
        _bands[2].Set(2, 4000, settings.Treble, _rate);
    }

    public void Clear()
    {
        foreach (var band in _bands) band.Clear();
        foreach (var comb in _combs) comb.Clear();
        Array.Clear(_echo);
        (_echoAt, _loud) = (0, 0);
    }

    public void Process(float[] buffer, int offset, int frames)
    {
        var s = _settings;
        var eq = s.Bass != 0 || s.Mid != 0 || s.Treble != 0;
        var delay = (int)(_echoSeconds * _rate) * 2;
        var left = (float)(s.Volume * Math.Min(1, 1 - s.Pan));
        var right = (float)(s.Volume * Math.Min(1, 1 + s.Pan));
        var (threshold, attack, release) = (1 - 0.85 * s.Compress, 1 - Math.Exp(-1 / (0.005 * _rate)), 1 - Math.Exp(-1 / (0.15 * _rate)));
        for (var i = offset; i < offset + frames * 2; i += 2)
        {
            float l = buffer[i], r = buffer[i + 1];
            if (eq)
                foreach (var band in _bands)
                    (l, r) = (band.Next(l, 0), band.Next(r, 1));
            if (s.Compress > 0)
            {
                var peak = Math.Max(Math.Abs(l), Math.Abs(r));
                _loud += (peak - _loud) * (peak > _loud ? attack : release);
                var gain = (float)((_loud > threshold ? (threshold + (_loud - threshold) / 4) / _loud : 1) * (1 + 0.5 * s.Compress));
                (l, r) = (l * gain, r * gain);
            }
            if (s.Echo > 0)
            {
                var from = (_echoAt - delay + _echo.Length) % _echo.Length;
                float el = _echo[from], er = _echo[from + 1];
                (_echo[_echoAt], _echo[_echoAt + 1]) = (l + el * 0.4f, r + er * 0.4f);
                _echoAt = (_echoAt + 2) % _echo.Length;
                (l, r) = (l + el * (float)s.Echo, r + er * (float)s.Echo);
            }
            if (s.Reverb > 0)
            {
                var into = (l + r) * 0.015f;
                float wl = 0, wr = 0;
                for (var c = 0; c < 4; c++)
                {
                    wl += _combs[c].Next(into);
                    wr += _combs[c + 4].Next(into);
                }
                (l, r) = (l + wl * (float)s.Reverb * 2, r + wr * (float)s.Reverb * 2);
            }
            (buffer[i], buffer[i + 1]) = (l * left, r * right);
        }
    }
}
