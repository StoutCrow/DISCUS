using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>The studio's desk: each track adds up its own clips (<see cref="RemixRenderer"/>), goes through its effects,
/// and the tracks are added together. Playback, export and send-to-phone all read this.</summary>
internal sealed class StudioMixer : ISampleProvider
{
    private sealed record Plan(bool[] Used, bool[] Heard, long End, double Beat);

    private readonly RemixRenderer[] _lanes = Enumerable.Range(0, Core.Clip.Lanes).Select(_ => new RemixRenderer()).ToArray();
    private readonly TrackEffects[] _effects = Enumerable.Range(0, Core.Clip.Lanes).Select(_ => new TrackEffects(TrackSlot.Rate)).ToArray();
    private readonly Lock _gate = new(); // settings change on the window's thread while the sound is read
    private Plan _plan = new(new bool[Core.Clip.Lanes], new bool[Core.Clip.Lanes], 0, 0.5);
    private long _frame;
    private float _gain = 1;
    private float[] _lane = [];

    public float MasterGain { get; set; } = 1;
    /// <summary>A click on every beat, for playing along. Never set for an export.</summary>
    public bool Metronome { get; set; }
    /// <summary>Played round and round while set; seconds.</summary>
    public (double From, double To)? Loop { get; set; }

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TrackSlot.Rate, 2);

    public double Position
    {
        get => Interlocked.Read(ref _frame) / (double)TrackSlot.Rate;
        set { lock (_gate) Go(value, clear: true); }
    }

    public void Restart(double seconds)
    {
        lock (_gate)
        {
            foreach (var lane in _lanes) lane.Restart(seconds);
            Go(seconds, clear: true);
        }
    }

    private void Go(double seconds, bool clear)
    {
        _frame = (long)(Math.Max(0, seconds) * TrackSlot.Rate);
        foreach (var lane in _lanes) lane.Position = seconds;
        if (!clear) return;
        foreach (var effect in _effects) effect.Clear();
        _gain = 1;
    }

    public void Set(IReadOnlyList<Clip> clips, Func<Clip, SongAudio?> audio, IReadOnlyList<TrackSettings> tracks, double bpm)
    {
        var solo = tracks.Any(t => t.Solo);
        var beat = bpm > 0 ? 60 / bpm : 0.5;
        var last = clips.Count == 0 ? 0 : clips.Max(c => c.End);
        var heard = tracks.Select(t => solo ? t.Solo : !t.Mute).ToArray();
        var end = last + (last > 0 && tracks.Any(t => t.HasTail) ? 3 : 0); // echo and reverb ring out
        lock (_gate)
        {
            var used = new bool[Core.Clip.Lanes];
            for (var i = 0; i < Core.Clip.Lanes; i++)
            {
                var mine = clips.Where(c => c.Lane == i).ToList();
                used[i] = mine.Count > 0;
                _lanes[i].Set(mine, audio, end);
                if (used[i] && !_plan.Used[i]) // an empty track was not being read: bring it to where the others are
                {
                    _lanes[i].Position = _frame / (double)TrackSlot.Rate;
                    _effects[i].Clear();
                }
                _effects[i].Set(tracks[i], beat * 0.75);
            }
            _plan = new(used, heard, (long)Math.Ceiling(end * TrackSlot.Rate), beat);
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var done = 0;
        while (done < count) // a loop goes round inside one read, so no gap is heard
        {
            var read = Fill(buffer, offset + done, count - done);
            if (read == 0)
                break;
            done += read;
        }
        return done;
    }

    private int Fill(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            var plan = _plan;
            (long From, long To)? loop = Loop is { } l && l.To > l.From ? ((long)(l.From * TrackSlot.Rate), (long)(l.To * TrackSlot.Rate)) : null;
            if (loop is { } round && _frame >= round.To)
                Go(round.From / (double)TrackSlot.Rate, clear: false);
            var frames = (int)Math.Clamp((loop?.To ?? plan.End) - _frame, 0, count / 2);
            if (frames == 0)
                return 0;
            if (_lane.Length < frames * 2)
                _lane = new float[frames * 2];
            Array.Clear(buffer, offset, frames * 2);
            for (var i = 0; i < Core.Clip.Lanes; i++)
            {
                if (!plan.Used[i])
                    continue;
                for (var s = 0; s < frames * 2; s++) _lane[s] = 0;
                _lanes[i].Read(_lane, 0, frames * 2);
                _effects[i].Process(_lane, 0, frames);
                if (plan.Heard[i])
                    for (var s = 0; s < frames * 2; s++)
                        buffer[offset + s] += _lane[s];
            }
            for (var f = 0; f < frames; f++)
            {
                var at = offset + f * 2;
                float left = buffer[at] * MasterGain, right = buffer[at + 1] * MasterGain;
                // turned down at once where it would clip, and back up slowly
                var peak = Math.Max(Math.Abs(left), Math.Abs(right));
                _gain = Math.Min(peak > 1 ? 1 / peak : 1, _gain + 5f / TrackSlot.Rate);
                (left, right) = (left * _gain, right * _gain);
                if (Metronome)
                {
                    var into = (_frame + f) / (double)TrackSlot.Rate % plan.Beat;
                    if (into < 0.03)
                    {
                        var tick = (float)(0.25 * (1 - into / 0.03) * Math.Sin(2 * Math.PI * 1500 * into));
                        (left, right) = (left + tick, right + tick);
                    }
                }
                (buffer[at], buffer[at + 1]) = (left, right);
            }
            _frame += frames;
            return frames * 2;
        }
    }
}
