using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>How well two keys go together, the way DJs match them on the Camelot wheel.</summary>
public enum KeyFit { Unknown, Clash, Close, Same }

/// <summary>What Auto DJ needs to know about a song, measured from the whole of it. Times are in seconds.</summary>
/// <param name="Bpm">Beats a minute; can be half or double what a listener would count.</param>
/// <param name="BeatClear">How far the beats stand out: about 1 for noise, above <see cref="ClearBeat"/> for a steady beat.</param>
/// <param name="Key">0 to 11 for C major up to B major, 12 to 23 for C minor up to B minor, -1 when none stands out.</param>
/// <param name="Energy">0 (calm) to 1 (intense): loudness, brightness and how much happens.</param>
/// <param name="Start">Where the sound begins.</param>
/// <param name="End">Where the song has faded away.</param>
/// <param name="InBpm">The tempo near the start, with the first beat at <paramref name="InBeat"/>; 0 without a steady beat there.</param>
/// <param name="OutBpm">The tempo near the end, with the last beat at <paramref name="OutBeat"/>; 0 without a steady beat there.</param>
public sealed record DjSound(double Bpm, double BeatClear, int Key, double Energy, double Start, double End,
    double InBpm, double InBeat, double OutBpm, double OutBeat)
{
    public const double ClearBeat = 1.9;

    [JsonIgnore]
    public bool HasBeat => BeatClear >= ClearBeat;

    private static readonly string[] Notes = ["C", "D\u266D", "D", "E\u266D", "E", "F", "F\u266F", "G", "A\u266D", "A", "B\u266D", "B"];

    /// <summary>"A minor"; empty for an unknown key.</summary>
    public static string KeyName(int key) => key is < 0 or > 23 ? "" : $"{Notes[key % 12]} {(key < 12 ? "major" : "minor")}";

    /// <summary>Same key; one step round the wheel (a fifth up or down) or the relative major or minor; or a clash.</summary>
    public static KeyFit Fit(int a, int b)
    {
        if (a < 0 || b < 0)
            return KeyFit.Unknown;
        if (a == b)
            return KeyFit.Same;
        // place on the wheel in fifths, a minor key sitting with its relative major
        static int Place(int key) => (key < 12 ? key : key - 12 + 3) * 7 % 12;
        var apart = Math.Abs(Place(a) - Place(b));
        apart = Math.Min(apart, 12 - apart);
        return (a < 12 == b < 12 ? apart == 1 : apart == 0) ? KeyFit.Close : KeyFit.Clash;
    }

    [JsonIgnore]
    public string Mood => Energy switch { < 0.4 => "Calm", < 0.6 => "Easy", < 0.75 => "Lively", _ => "Intense" };

    /// <summary>Measures a whole song given at once; null when it is silent or under ten seconds.</summary>
    public static DjSound? Of(ReadOnlySpan<float> mono, int rate)
    {
        var listener = new DjListener(rate);
        listener.Add(mono);
        return listener.Finish();
    }
}

/// <summary>Takes a song in pieces, keeps it at about 11 kHz, and measures it at the end.</summary>
public sealed class DjListener
{
    private const int Window = 512, Hop = 128, KeyWindow = 8192, KeyHop = 4096, Bands = 24, Segment = 40;
    private const double AttackAt = 0.7; // where in its window an attack makes the level rise most

    // how much each note belongs to a key, from its first note up (Temperley's figures)
    private static readonly double[] MajorShape = [0.748, 0.06, 0.488, 0.082, 0.67, 0.46, 0.096, 0.715, 0.104, 0.366, 0.057, 0.4];
    private static readonly double[] MinorShape = [0.712, 0.084, 0.474, 0.618, 0.049, 0.46, 0.105, 0.747, 0.404, 0.067, 0.133, 0.33];

    private readonly int _step;
    private readonly double _rate;
    private readonly float[] _filter;
    private readonly List<float> _kept = [];
    private float[] _in = [];
    private int _have;

    public DjListener(int rate)
    {
        _step = Math.Max(1, (int)Math.Round(rate / 11025.0));
        _rate = (double)rate / _step;
        // a low-pass, so that what is above the new rate does not fold down into it
        var half = _step == 1 ? 0 : 8 * _step;
        var filter = Enumerable.Range(-half, 2 * half + 1).Select(i =>
        {
            var x = Math.PI * i * 0.9 / _step;
            return (i == 0 ? 1 : Math.Sin(x) / x) * (0.5 + 0.5 * Math.Cos(Math.PI * i / (half + 1)));
        }).ToArray();
        var sum = filter.Sum();
        _filter = filter.Select(v => (float)(v / sum)).ToArray();
        _in = new float[_filter.Length / 2]; // so that the first kept sample is the song's first
        _have = _in.Length;
    }

    public void Add(ReadOnlySpan<float> mono)
    {
        if (_in.Length < _have + mono.Length)
            Array.Resize(ref _in, _have + mono.Length);
        mono.CopyTo(_in.AsSpan(_have));
        _have += mono.Length;
        var at = 0;
        for (; at + _filter.Length <= _have; at += _step)
        {
            float sum = 0;
            for (var i = 0; i < _filter.Length; i++)
                sum += _in[at + i] * _filter[i];
            _kept.Add(sum);
        }
        var left = Math.Max(0, _have - at);
        Array.Copy(_in, at, _in, 0, left);
        _have = left;
    }

    public DjSound? Finish()
    {
        var x = _kept.ToArray();
        if (x.Length < 10 * _rate)
            return null;
        var power = x.Sum(v => (double)v * v) / x.Length;
        if (power < 1e-8)
            return null;

        var (start, end) = Edges(x);
        var (beats, flux) = Attacks(x);
        var perSecond = _rate / Hop;
        double At(double frame) => (frame * Hop + AttackAt * Window) / _rate;
        double FrameAt(double seconds) => (seconds * _rate - AttackAt * Window) / Hop;

        var guess = Tempo(beats, perSecond);
        var length = (int)(Segment * perSecond);
        var (first, last) = (Math.Max(0, (int)FrameAt(start)), Math.Min(beats.Length, (int)FrameAt(end) + 1));
        var middle = Beat(beats, Math.Max(first, (first + last - length) / 2), length, last, guess, perSecond);
        var intro = Beat(beats, first, length, last, middle.Bpm, perSecond);
        var outro = Beat(beats, Math.Max(first, last - length), length, last, middle.Bpm, perSecond);

        double inBpm = 0, inBeat = start, outBpm = 0, outBeat = end;
        if (intro.Clear >= DjSound.ClearBeat)
        {
            inBpm = intro.Bpm;
            var beat = 60 / inBpm;
            inBeat = At(intro.Phase);
            inBeat -= Math.Floor((inBeat - (start - 0.03)) / beat) * beat;
        }
        if (outro.Clear >= DjSound.ClearBeat)
        {
            outBpm = outro.Bpm;
            var beat = 60 / outBpm;
            outBeat = At(outro.Phase);
            outBeat += Math.Floor((end - outBeat) / beat) * beat;
        }

        double change = 0;
        for (var i = 1; i < x.Length; i++)
            change += (x[i] - (double)x[i - 1]) * (x[i] - (double)x[i - 1]);
        var bright = Math.Log2(Math.Max(20, Math.Sqrt(change / x.Length / power) * _rate / (2 * Math.PI)));
        static double Part(double v, double low, double high) => Math.Clamp((v - low) / (high - low), 0, 1);
        var energy = 0.4 * Part(10 * Math.Log10(power), -32, -10) + 0.25 * Part(bright, 8.5, 11) + 0.35 * Part(flux, 0.02, 0.16);

        static double Tidy(double v) => Math.Round(v, 3);
        return new DjSound(Tidy(middle.Bpm), Tidy(middle.Clear), Key(x), Tidy(energy), Tidy(start), Tidy(end),
            Tidy(inBpm), Tidy(inBeat), Tidy(outBpm), Tidy(outBeat));
    }

    /// <summary>Where the song comes up out of silence and where it is gone again, against its own usual level.</summary>
    private (double Start, double End) Edges(float[] x)
    {
        var block = (int)(_rate / 20);
        var levels = new double[x.Length / block];
        for (var b = 0; b < levels.Length; b++)
            for (var i = b * block; i < (b + 1) * block; i++)
                levels[b] += (double)x[i] * x[i] / block;
        var usual = levels.Order().ElementAt(levels.Length * 3 / 4);
        var first = Array.FindIndex(levels, v => v > usual * 0.0025); // 26 dB down: a soft intro still counts
        var last = Array.FindLastIndex(levels, v => v > usual * 0.01);
        return (first * block / _rate, (last + 1) * block / _rate);
    }

    /// <summary>How suddenly the sound rises at each moment, over many bands, so that a soft hi-hat counts beside a bass.
    /// Also how much of it there is on average.</summary>
    private (double[] Beats, double Flux) Attacks(float[] x)
    {
        var hann = Hann(Window);
        var edges = Enumerable.Range(0, Bands + 1)
            .Select(b => Math.Max(b + 1, (int)Math.Round(40 * Math.Pow(5000.0 / 40, (double)b / Bands) * Window / _rate))).ToArray();
        for (var b = 1; b < edges.Length; b++)
            edges[b] = Math.Min(Window / 2, Math.Max(edges[b], edges[b - 1] + 1));
        var frames = (x.Length - Window) / Hop + 1;
        var rise = new double[frames];
        double[] re = new double[Window], im = new double[Window];
        double[] level = new double[Bands], before = new double[Bands], older = new double[Bands];
        for (var f = 0; f < frames; f++)
        {
            for (var i = 0; i < Window; i++)
                (re[i], im[i]) = (x[f * Hop + i] * hann[i], 0);
            Fft(re, im);
            double sum = 0;
            for (var b = 0; b < Bands; b++)
            {
                double p = 0;
                for (var k = edges[b]; k < edges[b + 1]; k++)
                    p += re[k] * re[k] + im[k] * im[k];
                level[b] = Math.Log(1 + 200 * Math.Sqrt(p) * 4 / Window);
                if (f > 1)
                    sum += Math.Max(0, level[b] - older[b]);
            }
            rise[f] = sum / Bands;
            (older, before, level) = (before, level, older);
        }
        // against what is usual around that moment, then spread a little
        var near = (int)(0.4 * _rate / Hop);
        var total = new double[frames + 1];
        for (var f = 0; f < frames; f++)
            total[f + 1] = total[f] + rise[f];
        var sharp = new double[frames];
        for (var f = 0; f < frames; f++)
        {
            var (a, b) = (Math.Max(0, f - near), Math.Min(frames, f + near + 1));
            sharp[f] = Math.Max(0, rise[f] - (total[b] - total[a]) / (b - a));
        }
        var beats = new double[frames];
        for (var f = 1; f + 1 < frames; f++)
            beats[f] = (sharp[f - 1] + 2 * sharp[f] + sharp[f + 1]) / 4;
        return (beats, total[frames] / frames);
    }

    /// <summary>The tempo, 60 to 200, whose beats and the next few after them line up best with the attacks. Where half and
    /// double fit as well, the one nearer to 120 wins.</summary>
    private static double Tempo(double[] beats, double perSecond)
    {
        var mean = beats.Average();
        var match = new double[Math.Min(beats.Length / 2, (int)(4 * perSecond) + 3)];
        for (var lag = 0; lag < match.Length; lag++)
        {
            for (var i = lag; i < beats.Length; i++)
                match[lag] += (beats[i] - mean) * (beats[i - lag] - mean);
            match[lag] /= beats.Length - lag;
        }
        double Match(double lag)
        {
            var i = (int)lag;
            return i + 1 >= match.Length ? 0 : match[i] + (lag - i) * (match[i + 1] - match[i]);
        }
        double best = double.MinValue, tempo = 120;
        for (var bpm = 60.0; bpm <= 200; bpm += 0.5)
        {
            var lag = 60 * perSecond / bpm;
            var octaves = Math.Log2(bpm / 120) / 0.8;
            var score = Enumerable.Range(1, 4).Sum(n => Match(n * lag) / n) * Math.Exp(-0.5 * octaves * octaves);
            if (score > best)
                (best, tempo) = (score, bpm);
        }
        return tempo;
    }

    /// <summary>The exact tempo near <paramref name="guess"/> in a stretch, the frame of one of its beats, and how far the
    /// beats stand out from the rest.</summary>
    private static (double Bpm, double Phase, double Clear) Beat(double[] beats, int from, int length, int end, double guess, double perSecond)
    {
        var to = Math.Min(end, from + length);
        if (to - from < 5 * perSecond)
            return (guess, from, 0);

        double Strength(double bpm)
        {
            double sum = 0;
            foreach (var harmonic in new[] { 1, 2, 4 })
            {
                var turn = 2 * Math.PI * harmonic * bpm / 60 / perSecond;
                double c = 1, s = 0, re = 0, im = 0;
                var (dc, ds) = (Math.Cos(turn), Math.Sin(turn));
                for (var i = from; i < to; i++)
                {
                    re += beats[i] * c;
                    im += beats[i] * s;
                    (c, s) = (c * dc - s * ds, c * ds + s * dc);
                }
                sum += Math.Sqrt(re * re + im * im) / Math.Sqrt(harmonic);
            }
            return sum;
        }
        var bpm = guess;
        foreach (var (reach, step) in new[] { (0.04 * guess, 0.1), (0.1, 0.01) })
        {
            var centre = bpm;
            var best = double.MinValue;
            for (var b = centre - reach; b <= centre + reach; b += step)
                if (Strength(b) is var s && s > best)
                    (best, bpm) = (s, b);
        }

        var beat = 60 * perSecond / bpm;
        double AtBeats(double phase)
        {
            double sum = 0;
            var n = 0;
            for (var at = from + phase; at < to - 1; at += beat, n++)
                sum += beats[(int)at] + (at - (int)at) * (beats[(int)at + 1] - beats[(int)at]);
            return sum / Math.Max(1, n);
        }
        double most = -1, found = 0;
        for (var phase = 0.0; phase < beat; phase += 0.25)
            if (AtBeats(phase) is var v && v > most)
                (most, found) = (v, phase);
        double mean = 0;
        for (var i = from; i < to; i++)
            mean += beats[i];
        mean /= to - from;
        return (bpm, from + found, mean > 0 ? most / mean : 0);
    }

    /// <summary>Adds up how much of each note there is, allowing for a song that is tuned a little high or low, and compares
    /// that with the 24 keys.</summary>
    private int Key(float[] x)
    {
        var chroma = Notes(x);
        var mean = chroma.Average();
        var spread = Math.Sqrt(chroma.Average(v => (v - mean) * (v - mean)));
        if (mean <= 0 || spread / mean < 0.12)
            return -1; // every note about as much, or none: noise, drums alone
        var (best, key) = (0.45, -1);
        for (var k = 0; k < 24; k++)
            if (Likeness(chroma, k < 12 ? MajorShape : MinorShape, k % 12) is var r && r > best)
                (best, key) = (r, k);
        return key;
    }

    private double[] Notes(float[] x)
    {
        const int Fine = 10, Octaves = 11; // steps per semitone
        var notes = new double[12 * Fine * Octaves];
        var hann = Hann(KeyWindow);
        double[] re = new double[KeyWindow], im = new double[KeyWindow], size = new double[KeyWindow / 2], sums = new double[KeyWindow / 2 + 1];
        var (low, high) = ((int)(55 * KeyWindow / _rate), (int)(1500 * KeyWindow / _rate));
        int frames = 0, tuned = 0;
        for (var from = 0; from + KeyWindow <= x.Length; from += KeyHop, frames++)
        {
            for (var i = 0; i < KeyWindow; i++)
                (re[i], im[i]) = (x[from + i] * hann[i], 0);
            Fft(re, im);
            double max = 0;
            for (var k = 0; k < size.Length; k++)
            {
                size[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                sums[k + 1] = sums[k] + size[k];
                if (k >= low && k <= high)
                    max = Math.Max(max, size[k]);
            }
            if (max < 0.5)
                continue;
            var found = new List<(int At, double Much)>();
            for (var k = low; k <= high; k++)
            {
                if (size[k] < 0.02 * max || size[k] < size[k - 1] || size[k] <= size[k + 1])
                    continue;
                // a held note stands far above what is around it; a drum's noise does not
                var near = Math.Max(8, k * 8 / 100);
                var (left, right) = (Math.Max(0, k - near), Math.Min(size.Length, k + near + 1));
                if (size[k] < 4 * (sums[right] - sums[left]) / (right - left))
                    continue;
                var (a, b, c) = (Math.Log(size[k - 1] + 1e-9), Math.Log(size[k]), Math.Log(size[k + 1] + 1e-9));
                var peak = k + 0.5 * (a - c) / Math.Min(-1e-9, a - 2 * b + c);
                found.Add(((int)Math.Round((12 * Math.Log2(peak * _rate / KeyWindow / 440) + 69) * Fine), Math.Sqrt(size[k])));
            }
            var sum = found.Sum(f => f.Much);
            foreach (var (at, much) in found)
                notes[at] += much / sum;
            tuned += found.Count > 0 ? 1 : 0;
        }
        var chroma = new double[12];
        if (tuned * 10 < frames)
            return chroma;
        double tuneX = 0, tuneY = 0;
        for (var i = 0; i < notes.Length; i++)
        {
            tuneX += notes[i] * Math.Cos(2 * Math.PI * i / Fine);
            tuneY += notes[i] * Math.Sin(2 * Math.PI * i / Fine);
        }
        var tune = Math.Atan2(tuneY, tuneX) / (2 * Math.PI);
        for (var i = 0; i < notes.Length; i++)
        {
            if (notes[i] == 0)
                continue;
            var note = (int)Math.Round((double)i / Fine - tune);
            // a sound at this pitch may be an overtone of a note an octave, a fifth or two octaves further down
            var share = notes[i];
            foreach (var below in new[] { 0, 12, 19, 24 })
            {
                if (note - below >= 24)
                    chroma[(note - below) % 12] += share;
                share *= 0.6;
            }
        }
        return chroma;
    }

    private static double Likeness(double[] chroma, double[] shape, int root)
    {
        var (ma, mb) = (chroma.Average(), shape.Average());
        double ab = 0, aa = 0, bb = 0;
        for (var i = 0; i < 12; i++)
        {
            var (a, b) = (chroma[(i + root) % 12] - ma, shape[i] - mb);
            ab += a * b;
            aa += a * a;
            bb += b * b;
        }
        return ab / Math.Sqrt(aa * bb);
    }

    private static double[] Hann(int size) => Enumerable.Range(0, size).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size)).ToArray();

    /// <summary>In place; the length is a power of two.</summary>
    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
                (re[i], re[j], im[i], im[j]) = (re[j], re[i], im[j], im[i]);
        }
        for (var size = 2; size <= n; size <<= 1)
        {
            var (half, turn) = (size / 2, -2 * Math.PI / size);
            var (dc, ds) = (Math.Cos(turn), Math.Sin(turn));
            for (var at = 0; at < n; at += size)
            {
                double c = 1, s = 0;
                for (var k = at; k < at + half; k++)
                {
                    var (xr, xi) = (re[k + half] * c - im[k + half] * s, re[k + half] * s + im[k + half] * c);
                    (re[k + half], im[k + half]) = (re[k] - xr, im[k] - xi);
                    (re[k], im[k]) = (re[k] + xr, im[k] + xi);
                    (c, s) = (c * dc - s * ds, c * ds + s * dc);
                }
            }
        }
    }
}
