using System.Diagnostics;
using DiscusDesktop.Core;
using NAudio.Dsp;

namespace DiscusDesktop.App;

/// <summary>A tap on the audio the player is playing: the audio thread drops mono samples into a ring, the UI thread reads them back
/// (a little late, to match what the speakers play) for the spectrum and beat the Complex mode reacts to. Costs one add and one store
/// per sample on the audio thread, and nothing is read while the Complex mode is off.</summary>
internal static class AudioLevels
{
    private const int RingSize = 32768; // 0.74 s at 44.1 kHz; a power of two
    private static readonly float[] Ring = new float[RingSize];
    private static readonly float[] Side = new float[RingSize]; // left less right, for the stereo scope
    private static int _write, _block;
    private static double _fedAt;
    private static readonly object Mark = new();

    /// <summary>Seconds on a steady clock; the tests put their own here.</summary>
    internal static Func<double> Clock = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Off unless the Complex mode is on; the audio thread does no extra work then.</summary>
    public static volatile bool Enabled;

    /// <summary>The audio device buffers about this much, so what is heard now was read from the engine this long ago.</summary>
    public const double LatencySeconds = 0.22;

    /// <summary>Called on the audio thread with interleaved stereo float samples.</summary>
    public static void Feed(float[] buffer, int offset, int count)
    {
        var w = _write;
        for (var i = 0; i + 1 < count; i += 2)
        {
            Ring[w] = (buffer[offset + i] + buffer[offset + i + 1]) * 0.5f;
            Side[w] = (buffer[offset + i] - buffer[offset + i + 1]) * 0.5f;
            w = (w + 1) & (RingSize - 1);
        }
        lock (Mark)
            (_write, _block, _fedAt) = (w, count / 2, Clock());
    }

    /// <summary>Copies the <paramref name="dest"/>.Length samples being heard now, oldest first. The sound card takes the audio in
    /// big blocks (150 ms), so the reading point moves on with the clock between them instead of jumping once a block: when a
    /// block is handed over, the one before it has just started to play.</summary>
    /// <param name="side">Takes half of left less right for the same moments; as long as <paramref name="dest"/>.</param>
    public static void Snapshot(float[] dest, float[]? side = null)
    {
        int write, block;
        double fedAt;
        lock (Mark)
            (write, block, fedAt) = (_write, _block, _fedAt);
        var since = (int)(Math.Clamp(Clock() - fedAt, 0, 1) * TrackSlot.Rate);
        var end = write - 2 * block + Math.Min(since, block * 3 / 2);
        var start = end - dest.Length;
        for (var i = 0; i < dest.Length; i++)
        {
            dest[i] = Ring[(start + i) & (RingSize - 1)];
            if (side is not null)
                side[i] = Side[(start + i) & (RingSize - 1)];
        }
    }
}

/// <summary>Turns the tapped samples into 48 smoothed log-spaced band levels (0 to 1), three broad bands and a beat pulse. UI thread only.</summary>
internal sealed class SpectrumAnalyzer
{
    public const int Bands = 48;
    private const int M = 11;
    private const int N = 1 << M;
    private const double MinHz = 40, MaxHz = 16000;

    private readonly Complex[] _fft = new Complex[N];
    private readonly float[] _window = new float[N];
    private readonly float[] _samples = new float[N];
    private readonly int[] _lo = new int[Bands];
    private readonly int[] _hi = new int[Bands];
    private readonly float[] _tilt = new float[Bands];
    // Automatic gain: the loudest band of the last few seconds counts as full, so a quiet song moves as much as a loud one.
    private const double Loudest = -10, Quietest = -42, Silence = -66, Release = 5; // dB, dB, dB, seconds
    private readonly double[] _db = new double[Bands];
    private double _reference = Loudest;

    private readonly BeatDetector _beats = new();
    private readonly double[] _lows = new double[8]; // the bins up to about 150 Hz, as they were last frame

    public float[] Levels { get; } = new float[Bands];
    public float Bass { get; private set; }
    public float Mid { get; private set; }
    public float High { get; private set; }

    /// <summary>What Settings, Customize, Reactivity makes of the levels (see <see cref="VisualizerPresets.Gain"/>).</summary>
    public static float Gain { get; set; } = 1;

    /// <summary>1 on a kick, falling back to 0 in about 0.3 s.</summary>
    public float Beat { get; private set; }

    public SpectrumAnalyzer()
    {
        for (var i = 0; i < N; i++)
            _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1)));
        var ratio = Math.Pow(MaxHz / MinHz, 1.0 / Bands);
        for (var b = 0; b < Bands; b++)
        {
            var f0 = MinHz * Math.Pow(ratio, b);
            var f1 = f0 * ratio;
            _lo[b] = Math.Clamp((int)(f0 * N / TrackSlot.Rate), 1, N / 2 - 2);
            _hi[b] = Math.Clamp(Math.Max((int)(f1 * N / TrackSlot.Rate), _lo[b] + 1), _lo[b] + 1, N / 2 - 1);
            _tilt[b] = (float)(4.5 * Math.Log2(Math.Sqrt(f0 * f1) / 1000.0)); // dB: highs are quieter in music, lift them
        }
    }

    public void Update(double dt, bool playing)
    {
        dt = Math.Clamp(dt, 0.001, 0.1);
        var rise = 1f - MathF.Exp(-(float)dt * 28f);
        var fall = 1f - MathF.Exp(-(float)dt * (playing ? 7.5f : 12f));
        if (playing)
        {
            AudioLevels.Snapshot(_samples);
            for (var i = 0; i < N; i++)
            {
                _fft[i].X = _samples[i] * _window[i];
                _fft[i].Y = 0;
            }
            FastFourierTransform.FFT(true, M, _fft);
        }

        var loudest = -200.0;
        for (var b = 0; playing && b < Bands; b++)
        {
            double peak = 0;
            for (var k = _lo[b]; k <= _hi[b]; k++)
                peak = Math.Max(peak, Math.Sqrt(_fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y));
            var amplitude = 4 * peak; // NAudio's forward FFT already divides by N; with the window a full-scale tone gives 1
            _db[b] = 20 * Math.Log10(amplitude + 1e-9) + _tilt[b];
            loudest = Math.Max(loudest, _db[b]);
        }
        if (playing && loudest > Silence) // follows a louder passage at once, a quieter one over some seconds; silence leaves it
            _reference = Math.Max(Quietest, loudest > _reference ? loudest : _reference + (loudest - _reference) * Math.Min(1, dt / Release));

        double bass = 0, mid = 0, high = 0;
        double bassPeak = 0, midPeak = 0, highPeak = 0;
        int nb = 0, nm = 0, nh = 0;
        for (var b = 0; b < Bands; b++)
        {
            var target = 0f;
            if (playing && loudest > Silence)
                target = (float)Math.Clamp((_db[b] - _reference + 44) / 48 * Gain, 0, 1);
            var cur = Levels[b];
            Levels[b] = cur + (target - cur) * (target > cur ? rise : fall);
            var hz = MinHz * Math.Pow(MaxHz / MinHz, (b + 0.5) / Bands);
            if (hz < 150) { bass += Levels[b]; bassPeak = Math.Max(bassPeak, Levels[b]); nb++; }
            else if (hz < 2000) { mid += Levels[b]; midPeak = Math.Max(midPeak, Levels[b]); nm++; }
            else { high += Levels[b]; highPeak = Math.Max(highPeak, Levels[b]); nh++; }
        }
        Bass = nb == 0 ? 0 : (float)(0.65 * (bass / nb) + 0.35 * bassPeak);
        Mid = nm == 0 ? 0 : (float)(0.65 * (mid / nm) + 0.35 * midPeak);
        High = nh == 0 ? 0 : (float)(0.65 * (high / nh) + 0.35 * highPeak);

        Beat *= MathF.Exp(-(float)dt * 6.5f);
        if (Beat < 0.002f)
            Beat = 0;
        if (!playing)
            return;
        double rise2 = 0, level = 0; // on the plain magnitudes: the levels above are in dB and flatten out on loud music
        for (var k = 1; k < _lows.Length; k++)
        {
            var amplitude = 4 * Math.Sqrt(_fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y);
            rise2 += Math.Max(0, amplitude - _lows[k]);
            _lows[k] = amplitude;
            level += amplitude;
        }
        var gain = Math.Pow(10, Math.Clamp(Loudest - _reference, 0, 32) / 20); // the detector's floor suits loud music
        if (loudest > Silence && _beats.Add(dt, rise2 * gain, level * gain))
            Beat = Math.Min(1, Gain);
    }
}
