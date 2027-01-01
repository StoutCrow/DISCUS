using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>A stretch of one song on the studio's timeline. <see cref="Start"/> is where it lies in the remix,
/// <see cref="In"/> where in the song it begins; all in seconds. The song itself is only pointed to.</summary>
public sealed record Clip(QueueStore.Entry Song, int Lane, double Start, double In, double Length,
    double Volume = 1, double FadeIn = 0, double FadeOut = 0, FadeCurve FadeCurve = FadeCurve.Smooth, double Speed = 1, int Pitch = 0, bool KeepPitch = false)
{
    public const int Lanes = 8;
    public const double Shortest = 0.2;

    [JsonIgnore]
    public double End => Start + Length;

    /// <summary>"1:02.5"; rounded first, so 59.96 s is 1:00.0 and not 0:60.0.</summary>
    public static string Time(double seconds)
    {
        var tenths = (long)Math.Round(seconds * 10);
        return $"{tenths / 600}:{tenths % 600 / 10.0:00.0}";
    }

    // <see cref="In"/> and <see cref="Length"/> count the song as heard: at this speed
    private double SongLength => Song.Seconds > 0 ? Song.Seconds / Speed : In + Length;

    /// <summary>The same stretch of the song played faster or slower, pitch and all, as a turntable does.</summary>
    public Clip WithSpeed(double speed)
    {
        speed = Math.Clamp(speed, 0.5, 2);
        var by = Speed / speed;
        return this with { Speed = speed, In = In * by, Length = Math.Max(Shortest, Length * by) };
    }

    public Clip MovedTo(int lane, double start) => this with { Lane = Math.Clamp(lane, 0, Lanes - 1), Start = Math.Max(0, start) };

    /// <summary>Drags the left edge to <paramref name="time"/> on the timeline; the sound under the rest stays where it was.</summary>
    public Clip TrimmedStart(double time)
    {
        var by = Math.Clamp(time - Start, -Math.Min(In, Start), Math.Max(0, Length - Shortest));
        return this with { Start = Start + by, In = In + by, Length = Length - by };
    }

    /// <summary>Drags the right edge to <paramref name="time"/>.</summary>
    public Clip TrimmedEnd(double time) =>
        this with { Length = Math.Clamp(time - Start, Shortest, Math.Max(Shortest, SongLength - In)) };

    /// <summary>The two halves; null when <paramref name="time"/> is not far enough inside the clip.</summary>
    public (Clip Left, Clip Right)? SplitAt(double time)
    {
        var at = time - Start;
        if (at < Shortest || Length - at < Shortest)
            return null;
        return (this with { Length = at, FadeOut = 0 }, this with { Start = time, In = In + at, Length = Length - at, FadeIn = 0 });
    }

    /// <summary>A copy straight after this one, as a loop is built.</summary>
    public Clip Repeated() => this with { Start = End };

    /// <summary><paramref name="before"/> with clip <paramref name="index"/> moved or trimmed to <paramref name="changed"/>.
    /// Where it now overlaps a neighbour on its lane the two fade into each other; fades such an overlap made earlier go away
    /// with it. Call with the clips as they were when a drag began.</summary>
    public static List<Clip> Joined(IReadOnlyList<Clip> before, int index, Clip changed)
    {
        var clips = before.ToList();
        var old = clips[index];
        for (var j = 0; j < clips.Count; j++)
        {
            if (j == index || clips[j].Lane != old.Lane || Overlap(old, clips[j]) is not ({ } oldLeft, var oldLength))
                continue;
            var other = clips[j];
            var leftIsOld = oldLeft == old;
            if (Near(leftIsOld ? old.FadeOut : other.FadeOut, oldLength) && Near(leftIsOld ? other.FadeIn : old.FadeIn, oldLength))
            {
                clips[j] = leftIsOld ? other with { FadeIn = 0 } : other with { FadeOut = 0 };
                changed = leftIsOld ? changed with { FadeOut = 0 } : changed with { FadeIn = 0 };
            }
        }
        for (var j = 0; j < clips.Count; j++)
        {
            if (j == index || clips[j].Lane != changed.Lane || Overlap(changed, clips[j]) is not ({ } left, var length))
                continue;
            if (left == changed)
                (changed, clips[j]) = (changed with { FadeOut = length }, clips[j] with { FadeIn = length });
            else
                (changed, clips[j]) = (changed with { FadeIn = length }, clips[j] with { FadeOut = length });
        }
        clips[index] = changed;
        return clips;

        static bool Near(double a, double b) => Math.Abs(a - b) < 0.001;
    }

    /// <summary>The earlier of two clips and how long they cross; none when they do not, or one lies inside the other.</summary>
    private static (Clip? Left, double Length) Overlap(Clip a, Clip b)
    {
        var (left, right) = a.Start <= b.Start ? (a, b) : (b, a);
        return left.Start < right.Start && right.Start < left.End && left.End < right.End ? (left, left.End - right.Start) : (null, 0);
    }

    /// <summary>How loud the clip is <paramref name="at"/> seconds into it, with its fades.</summary>
    public double GainAt(double at)
    {
        var gain = Volume;
        if (FadeIn > 0 && at < FadeIn)
            gain *= Curve(at / FadeIn, FadeCurve);
        if (FadeOut > 0 && Length - at < FadeOut)
            gain *= Curve((Length - at) / FadeOut, FadeCurve);
        return gain;
    }

    /// <summary>Normalized fade multiplier for <paramref name="t"/> in [0, 1].</summary>
    public static double Curve(double t, FadeCurve curve)
    {
        t = Math.Clamp(t, 0, 1);
        return curve switch
        {
            FadeCurve.Linear => t,
            FadeCurve.Sharp => t * t * t,
            _ => t * t * (3 - 2 * t),
        };
    }

    /// <summary>Snaps <paramref name="seconds"/> to the nearest beat at <paramref name="bpm"/> (0 or less = off).</summary>
    public static double SnapToBeat(double seconds, double bpm)
    {
        var clamped = Math.Max(0, seconds);
        if (bpm <= 0 || !double.IsFinite(bpm))
            return clamped;
        var beat = 60.0 / bpm;
        return Math.Round(clamped / beat) * beat;
    }

    /// <summary>Lightweight onset/energy BPM estimator in [60, 180] BPM; returns 0 when too short or silent.</summary>
    public static double EstimateBpm(float[] stereoSamples, int rate)
    {
        if (rate <= 0 || stereoSamples.Length < rate * 4)
            return 0;
        var hop = Math.Max(1, rate / 100);
        var frames = Math.Min(stereoSamples.Length / 2, rate * 60) / hop;
        if (frames < 200)
            return 0;
        var env = new double[frames];
        for (var f = 0; f < frames; f++)
        {
            double sum = 0;
            var baseIdx = f * hop * 2;
            for (var i = 0; i < hop; i++)
            {
                var mono = (stereoSamples[baseIdx + i * 2] + stereoSamples[baseIdx + i * 2 + 1]) * 0.5;
                sum += mono * mono;
            }
            env[f] = Math.Sqrt(sum / hop);
        }
        var onset = new double[frames];
        double totalOnset = 0;
        for (var f = 1; f < frames; f++)
        {
            onset[f] = Math.Max(0, env[f] - env[f - 1]);
            totalOnset += onset[f];
        }
        if (totalOnset <= 1e-6)
            return 0;
        var envRate = rate / (double)hop;
        var minLag = Math.Max(1, (int)Math.Round(envRate * 60.0 / 180.0));
        var maxLag = Math.Min(frames / 2, (int)Math.Round(envRate * 60.0 / 60.0));
        var bestLag = 0;
        double bestScore = -1;
        for (var lag = minLag; lag <= maxLag; lag++)
        {
            double score = 0;
            for (var f = 0; f < frames - lag; f++)
                score += onset[f] * onset[f + lag];
            if (score > bestScore)
                (bestScore, bestLag) = (score, lag);
        }
        return bestLag > 0 ? Math.Round(envRate * 60.0 / bestLag, 1) : 0;
    }
}

/// <summary>Which part of a clip is held.</summary>
public enum ClipPart { Body, Start, End }

/// <summary>A clip being dragged. <see cref="Grab"/> keeps what was grabbed under the pointer: taking hold of a clip
/// a few pixels in from its edge must not move that edge to the pointer.</summary>
public readonly record struct ClipDrag(Clip Clip, ClipPart Part, double Grab)
{
    public static ClipDrag From(Clip clip, ClipPart part, double time) =>
        new(clip, part, time - (part == ClipPart.End ? clip.End : clip.Start));

    /// <summary>The clip with the pointer at <paramref name="time"/>. <paramref name="snap"/> pulls a time onto a near
    /// edge, or gives it back as it is.</summary>
    public Clip To(double time, int lane, Func<double, double> snap)
    {
        var at = time - Grab;
        if (Part == ClipPart.Start)
            return Clip.TrimmedStart(snap(at));
        if (Part == ClipPart.End)
            return Clip.TrimmedEnd(snap(at));
        var byStart = snap(at); // either end of the clip catches on a neighbour
        return Clip.MovedTo(lane, byStart != at ? byStart : snap(at + Clip.Length) - Clip.Length);
    }
}

/// <summary>A remix as it is saved: which songs lie where. No sound is stored.</summary>
public static class RemixFile
{
    public const string Extension = ".discusmix";

    private sealed record Contents(int Version, List<Clip> Clips, List<TrackSettings>? Tracks = null);

    /// <summary>The mixer strips, one a lane; plain ones for a remix that has none.</summary>
    public static TrackSettings[] Tracks(string path)
    {
        List<TrackSettings>? kept = null;
        try { kept = JsonSerializer.Deserialize<Contents>(File.ReadAllText(path))?.Tracks; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return Enumerable.Range(0, Clip.Lanes).Select(i => kept?.ElementAtOrDefault(i) ?? new TrackSettings()).ToArray();
    }

    /// <summary>Returns what went wrong, or null.</summary>
    public static string? Save(string path, IReadOnlyList<Clip> clips, IReadOnlyList<TrackSettings>? tracks = null)
    {
        try
        {
            // a caller that only has the clips, such as restoring a backup, leaves the mixer as it was
            tracks ??= File.Exists(path) ? Tracks(path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(new Contents(1, clips.ToList(), tracks?.ToList())));
            File.Move(path + ".new", path, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not save the remix: {ex.Message}";
        }
    }

    /// <summary>Null when the file is not a remix or cannot be read.</summary>
    public static List<Clip>? Load(string path)
    {
        try
        {
            var clips = JsonSerializer.Deserialize<Contents>(File.ReadAllText(path))?.Clips;
            return clips?.Where(c => c is { Song: not null } && double.IsFinite(c.Start + c.In + c.Length) && c.Length > 0 && c.In >= 0)
                .Select(c => c.MovedTo(c.Lane, c.Start) with { Speed = c.Speed is >= 0.5 and <= 2 ? c.Speed : 1 }).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
