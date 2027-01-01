using DiscusDesktop.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>A whole song decoded to 16-bit stereo at 44.1 kHz, so that splits and overlaps are exact to the sample.</summary>
internal sealed class SongAudio
{
    /// <summary>Peaks per second, for drawing.</summary>
    public const int PeakRate = 100;

    private const int LongestSeconds = 20 * 60; // 210 MB; longer files are cut off here

    public required short[] Samples { get; init; }
    public required float[] Peaks { get; init; }
    public double Seconds => Samples.Length / 2.0 / TrackSlot.Rate;

    /// <summary>Normalized [-1, 1] stereo float samples for up to <paramref name="maxSeconds"/> seconds.</summary>
    public float[] ToFloatSamples(int maxSeconds = 60)
    {
        var count = Math.Min(Samples.Length, maxSeconds * TrackSlot.Rate * 2);
        var floats = new float[count];
        for (var i = 0; i < count; i++)
            floats[i] = Samples[i] / (float)short.MaxValue;
        return floats;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(double, int, bool), SongAudio> _changed = new();

    // what a clip asks of its song; all the ways of asking for nothing are one
    private static (double Speed, int Pitch, bool Keep) Asked(Clip c) =>
        c.Speed == 1 && c.Pitch == 0 ? (1, 0, false) : (c.Speed, c.Pitch, c.KeepPitch);

    /// <summary>The song as this clip plays it; null while that has not been made.</summary>
    public SongAudio? Made(Clip c) => Asked(c) == (1, 0, false) ? this : _changed.GetValueOrDefault(Asked(c));

    /// <summary>Lets go of the versions no clip has any more; each is as big as the song.</summary>
    public void Keep(IEnumerable<Clip> used)
    {
        var wanted = used.Select(Asked).ToHashSet();
        foreach (var key in _changed.Keys.Where(k => !wanted.Contains(k)))
            _changed.TryRemove(key, out _);
    }

    /// <summary>The song as this clip plays it, made once and kept.</summary>
    public SongAudio For(Clip c) => Asked(c) == (1, 0, false) ? this : _changed.GetOrAdd(Asked(c), key =>
    {
        var samples = Dsp.Change(Samples, key.Item1, key.Item2, key.Item3);
        var peaks = new float[(int)(Peaks.Length / key.Item1)];
        for (var i = 0; i < peaks.Length; i++)
            peaks[i] = Peaks[Math.Min(Peaks.Length - 1, (int)(i * key.Item1))];
        return new SongAudio { Samples = samples, Peaks = peaks };
    });
    public static SongAudio Load(string uri)
    {
        using var slot = TrackSlot.Open(uri, 1f);
        var blocks = new List<short[]>();
        var peaks = new List<float>();
        var buffer = new float[TrackSlot.Rate * 2 / PeakRate];
        var total = 0;
        int n;
        while (total < LongestSeconds * TrackSlot.Rate * 2 && (n = slot.Read(buffer, 0, buffer.Length)) > 0)
        {
            var block = new short[n];
            var peak = 0f;
            for (var i = 0; i < n; i++)
            {
                var s = Math.Clamp(buffer[i], -1f, 1f);
                peak = Math.Max(peak, Math.Abs(s));
                block[i] = (short)(s * short.MaxValue);
            }
            blocks.Add(block);
            peaks.Add(peak);
            total += n;
        }
        var all = new short[total];
        var at = 0;
        foreach (var block in blocks)
        {
            block.CopyTo(all, at);
            at += block.Length;
        }
        return new SongAudio { Samples = all, Peaks = peaks.ToArray() };
    }
}

/// <summary>A transition played from two decoded songs, mixed the way the player mixes it (equal-power, cut to what both
/// songs have left), so it starts at once and follows the editor while it plays.</summary>
internal sealed class SplicePreview(SongAudio first, SongAudio second) : ISampleProvider
{
    private sealed record Frames(long OutAt, long InAt, long Length, long End);

    private Frames _at = new(0, 0, 0, 0);
    private long _frame;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TrackSlot.Rate, 2);

    /// <summary>Where the next read starts, in seconds of the first song.</summary>
    public double Position
    {
        get => Interlocked.Read(ref _frame) / (double)TrackSlot.Rate;
        set => Interlocked.Exchange(ref _frame, (long)(Math.Max(0, value) * TrackSlot.Rate));
    }

    /// <summary>False when a join lies past what was decoded (very long songs are cut off).</summary>
    public bool Covers(Splice splice) => splice.OutAt < first.Seconds && splice.InAt < second.Seconds;

    /// <summary>Safe while playing. <paramref name="tail"/> seconds of the second song follow the overlap.</summary>
    public void Set(Splice splice, double tail)
    {
        static long F(double seconds) => (long)Math.Round(seconds * TrackSlot.Rate);
        var (outAt, inAt) = (F(splice.OutAt), F(splice.InAt));
        var length = Math.Max(0, Math.Min(F(splice.Length), Math.Min(first.Samples.Length / 2 - outAt, second.Samples.Length / 2 - inAt)));
        _at = new(outAt, inAt, length, outAt + Math.Min(length + F(tail), Math.Max(0, second.Samples.Length / 2 - inAt)));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var at = _at;
        var from = Interlocked.Read(ref _frame);
        var frames = (int)Math.Clamp(at.End - from, 0, count / 2);
        for (var n = 0; n < frames; n++)
        {
            var f = from + n;
            var k = f - at.OutAt; // frames into the second song's part
            float wFirst = 1, wSecond = 0;
            if (k >= 0)
            {
                var t = k < at.Length ? k / (double)at.Length : 1;
                (wFirst, wSecond) = ((float)Math.Cos(t * Math.PI / 2), (float)Math.Sin(t * Math.PI / 2));
                if (k >= at.Length)
                    (wFirst, wSecond) = (0, 1);
            }
            for (var c = 0; c < 2; c++)
            {
                var a = f * 2 + c;
                var b = (at.InAt + k) * 2 + c;
                var s = (a < first.Samples.Length ? first.Samples[a] * wFirst : 0)
                        + (k >= 0 && b < second.Samples.Length ? second.Samples[b] * wSecond : 0);
                buffer[offset + n * 2 + c] = Math.Clamp(s / short.MaxValue, -1f, 1f);
            }
        }
        // a seek made while this block was being filled wins
        Interlocked.CompareExchange(ref _frame, from + frames, from);
        return frames * 2;
    }
}

/// <summary>Adds the clips up. Playback and export both read this, so they sound the same.</summary>
internal sealed class RemixRenderer : ISampleProvider
{
    /// <summary>Typical ReplayGain / Even volume attenuation (~-7 dB on modern masters), so studio playback matches regular songs.</summary>
    public const float DefaultMasterGain = 0.45f;

    private const int Edge = TrackSlot.Rate * 3 / 1000; // a cut in the middle of the sound opens and closes this fast, not at once, which clicks
    private const int Blend = TrackSlot.Rate / 100; // a change while it plays: from the old sound to the new
    private const int Ahead = TrackSlot.Rate / 200; // loud sums are turned down from here on, before the loud spot
    private const float Release = 5f / TrackSlot.Rate; // and come back within a fifth of a second

    /// <summary>Overall output scaling applied to the mix (1.0 = full scale; <see cref="DefaultMasterGain"/> matches ReplayGain-leveled playback).</summary>
    public float MasterGain { get; set; } = 1f;

    // Shift: from a frame of the remix to the frame of the song that sounds there. The halves of a split clip have the same.
    private sealed record Part(Clip Clip, short[] Samples, long Start, long End, long Shift)
    {
        public bool Opens { get; init; }
        public bool Closes { get; init; }
    }

    private sealed record Mix(Part[] Parts, long End);

    private volatile Mix _mix = new([], 0);
    private long _frame;

    // only the reading thread uses these
    private (Mix Mix, long Next)? _last;
    private (Mix Mix, long At)? _old; // what is blended out, and where in it
    private int _blended;
    private float _level = 1;
    private float[] _sum = [], _oldSum = [], _most = [];

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TrackSlot.Rate, 2);

    /// <summary>Where the next read starts, in seconds. Safe while playing.</summary>
    public double Position
    {
        get => Interlocked.Read(ref _frame) / (double)TrackSlot.Rate;
        set => Interlocked.Exchange(ref _frame, (long)(Math.Max(0, value) * TrackSlot.Rate));
    }

    /// <summary>Starts anew at <paramref name="seconds"/>: nothing of what was read before is blended in. Not while playing.</summary>
    public void Restart(double seconds)
    {
        Position = seconds;
        (_last, _old, _level) = (null, null, 1);
    }

    /// <summary>The clips to play; safe while playing. A clip whose song has no audio is silent.</summary>
    public void Set(IReadOnlyList<Clip> clips, Func<Clip, SongAudio?> audio, double? until = null)
    {
        static long F(double seconds) => (long)Math.Round(seconds * TrackSlot.Rate);
        var parts = new List<Part>();
        foreach (var clip in clips)
            if (audio(clip) is { Samples: var samples })
            {
                var shift = F(clip.In - clip.Start);
                var start = Math.Max(F(clip.Start), -shift);
                var end = Math.Min(F(clip.End), samples.Length / 2 - shift);
                if (end > start)
                    parts.Add(new(clip, samples, start, end, shift));
            }
        // no edge where the song itself begins or ends, nor where it just goes on in another clip, as after a split
        bool GoesOn(Part a, Part b) => a.End == b.Start && a.Shift == b.Shift && a.Samples == b.Samples
            && Math.Abs(a.Clip.GainAt(a.Clip.Length) - b.Clip.GainAt(0)) < 0.001;
        _mix = new(parts.Select(p => p with { Opens = p.Start + p.Shift > 0 && !parts.Any(o => GoesOn(o, p)),
            Closes = p.End + p.Shift < p.Samples.Length / 2 && !parts.Any(o => GoesOn(p, o)) }).ToArray(),
            (long)Math.Ceiling((until ?? (clips.Count == 0 ? 0 : clips.Max(c => c.End))) * TrackSlot.Rate));
    }

    /// <summary>Ends (returns 0) after the last clip.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var mix = _mix;
        var from = Interlocked.Read(ref _frame);
        var frames = (int)Math.Clamp(mix.End - from, 0, count / 2);
        if (frames == 0)
            return 0;
        var all = frames + Ahead * 2;
        if (_most.Length < all)
            (_sum, _oldSum, _most) = (new float[all * 2], new float[all * 2], new float[all]);

        var master = MasterGain;
        Sum(mix, from, all, _sum, master);
        if (_last is { } last && (last.Mix != mix || last.Next != from))
            (_old, _blended) = ((last.Mix, last.Next), 0);
        if (_old is { } old)
        {
            var n = Math.Min(Blend - _blended, all);
            Sum(old.Mix, old.At, n, _oldSum, master);
            for (var i = 0; i < n * 2; i++)
            {
                var t = (_blended + i / 2 + 1f) / (Blend + 1);
                _sum[i] = _sum[i] * t + _oldSum[i] * (1 - t);
            }
            _blended += frames;
            _old = _blended < Blend ? (old.Mix, old.At + frames) : null;
        }

        // The most each frame may be turned up to. It is down some time before a frame that is too loud and gets there in a line:
        // following the wave itself up to its top would flatten the top, which is the harsh sound this is to prevent.
        var (most, held) = (1f, 0);
        for (var i = all - 1; i >= 0; i--)
        {
            var fits = 1 / Math.Max(1, Math.Max(Math.Abs(_sum[i * 2]), Math.Abs(_sum[i * 2 + 1])));
            if (++held > Ahead)
                most = Math.Min(1, most + 1f / Ahead);
            if (fits <= most)
                (most, held) = (fits, 0);
            _most[i] = most;
        }
        // Set, never added to: the output gives the same buffer again, with the last block still in it. It is a byte[] seen as
        // float[], so Array.Clear takes the count for bytes and leaves three quarters of it.
        for (var i = 0; i < frames; i++)
        {
            _level = Math.Min(_most[i], _level + Release);
            buffer[offset + i * 2] = Math.Clamp(_sum[i * 2] * _level, -1f, 1f);
            buffer[offset + i * 2 + 1] = Math.Clamp(_sum[i * 2 + 1] * _level, -1f, 1f);
        }
        _last = (mix, from + frames);
        // a seek made while this block was being filled wins
        Interlocked.CompareExchange(ref _frame, from + frames, from);
        return frames * 2;
    }

    private static void Sum(Mix mix, long from, int frames, float[] into, float masterGain)
    {
        Array.Clear(into, 0, frames * 2);
        var scale = masterGain / (double)short.MaxValue;
        foreach (var part in mix.Parts)
            for (var f = Math.Max(from, part.Start); f < Math.Min(from + frames, part.End); f++)
            {
                var gain = part.Clip.GainAt((f - part.Start) / (double)TrackSlot.Rate) * scale;
                if (part.Opens && f - part.Start < Edge)
                    gain *= (f - part.Start + 1) / (Edge + 1d);
                if (part.Closes && part.End - f <= Edge)
                    gain *= (part.End - f) / (Edge + 1d);
                var i = (int)(f - from) * 2;
                into[i] += part.Samples[(f + part.Shift) * 2] * (float)gain;
                into[i + 1] += part.Samples[(f + part.Shift) * 2 + 1] * (float)gain;
            }
    }

    /// <summary>Writes the whole remix as a 16-bit WAV file. <paramref name="path"/> must not be one of the songs.</summary>
    /// <summary>The clips alone, with no desk: one track, plain.</summary>
    private static RemixRenderer Plain(IReadOnlyList<Clip> clips, Func<Clip, SongAudio?> audio, float masterGain)
    {
        var renderer = new RemixRenderer { MasterGain = masterGain };
        renderer.Set(clips, audio);
        return renderer;
    }

    public static void Export(string path, IReadOnlyList<Clip> clips, Func<Clip, SongAudio?> audio, float masterGain = DefaultMasterGain) =>
        Export(path, Plain(clips, audio, masterGain));

    public static void Send(MadeFile made, string name, IReadOnlyList<Clip> clips, Func<Clip, SongAudio?> audio, float masterGain = DefaultMasterGain) =>
        Send(made, name, Plain(clips, audio, masterGain));

    public static void Export(string path, ISampleProvider renderer)
    {
        var kind = System.IO.Path.GetExtension(path).ToLowerInvariant();
        var part = path + ".part" + kind; // Media Foundation picks the format by the ending
        if (kind is ".mp3" or ".m4a")
        {
            try
            {
                MediaFoundationApi.Startup();
                if (kind == ".mp3")
                    MediaFoundationEncoder.EncodeToMp3(renderer.ToWaveProvider16(), part, 256_000);
                else
                    MediaFoundationEncoder.EncodeToAac(renderer.ToWaveProvider16(), part, 256_000);
                System.IO.File.Move(part, path, true);
            }
            finally
            {
                System.IO.File.Delete(part);
            }
            return;
        }
        try
        {
            using (var writer = new WaveFileWriter(part, new WaveFormat(TrackSlot.Rate, 16, 2)))
            {
                var buffer = new float[TrackSlot.Rate];
                int n;
                while ((n = renderer.Read(buffer, 0, buffer.Length)) > 0)
                    writer.WriteSamples(buffer, 0, n);
            }
            System.IO.File.Move(part, path, true);
        }
        finally
        {
            System.IO.File.Delete(part); // nothing left when the move worked
        }
    }

    /// <summary>Makes the remix an AAC song, a tenth of the size of a WAV, and hands it to the phone's folder.</summary>
    public static void Send(MadeFile made, string name, ISampleProvider renderer)
    {
        var song = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"disctop-{Guid.NewGuid():N}.m4a");
        try
        {
            MediaFoundationApi.Startup();
            MediaFoundationEncoder.EncodeToAac(renderer.ToWaveProvider16(), song, 256_000);
            made.AddRemix(name, song);
        }
        finally
        {
            System.IO.File.Delete(song);
        }
    }
}
