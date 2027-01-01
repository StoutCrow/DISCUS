using System.Numerics;
using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>Looks for what a lossy copy leaves in a lossless file: sound that stops sharply, as if cut with a knife, well
/// below what the file could hold. Old recordings and tapes lose their highs gently, so a slope does not count. It is a sign,
/// not a proof.</summary>
public static class LossyTrace
{
    private const int Size = 4096;
    private const double From = 13_000, To = 19_800; // where MP3 and AAC encoders cut
    private const double Drop = 25; // dB lost within a few hundred hertz

    /// <summary>The frequency the sound stops at, or null when it does not stop sharply.</summary>
    /// <param name="read">Fills the buffer with mono samples and returns how many, 0 at the end.</param>
    public static int? Cutoff(Func<float[], int> read, int sampleRate)
    {
        if (sampleRate < 40_000)
            return null;
        var power = new double[Size / 2];
        var block = new float[Size];
        var data = new Complex[Size];
        var used = 0;
        for (var n = 0; ; n++)
        {
            var got = 0;
            while (got < Size)
            {
                var part = new float[Size - got];
                var count = read(part);
                if (count <= 0)
                    break;
                Array.Copy(part, 0, block, got, count);
                got += count;
            }
            if (got < Size)
                break;
            if (n % 4 != 0) // a quarter of the file says as much as all of it
                continue;
            if (block.All(v => Math.Abs(v) < 0.001f))
                continue;
            for (var i = 0; i < Size; i++)
                data[i] = block[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1)));
            Transform(data);
            for (var i = 0; i < power.Length; i++)
                power[i] += data[i].Real * data[i].Real + data[i].Imaginary * data[i].Imaginary;
            used++;
        }
        if (used < 10) // about four seconds of sound
            return null;

        var hz = (double)sampleRate / Size;
        var level = power.Select(p => 10 * Math.Log10(p / used + 1e-12)).ToArray();
        double Mean(double low, double high) => level[(int)(low / hz)..(int)(high / hz)].Average();
        var loudest = Mean(1_000, 8_000);
        var top = Math.Min(To + 2_000, sampleRate / 2.0 - 100);
        for (var f = From; f <= To && f + 700 < top; f += 100)
        {
            var below = Mean(f - 800, f - 100);
            // there was sound up to here, then nothing all the way up
            if (below > loudest - 45 && below - Mean(f + 300, f + 700) > Drop && below - Mean(f + 700, top) > Drop)
                return (int)f;
        }
        return null;
    }

    /// <summary>Radix 2 FFT in place.</summary>
    private static void Transform(Complex[] data)
    {
        var n = data.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
                (data[i], data[j]) = (data[j], data[i]);
        }
        for (var length = 2; length <= n; length <<= 1)
        {
            var step = Complex.FromPolarCoordinates(1, -2 * Math.PI / length);
            for (var i = 0; i < n; i += length)
            {
                var w = Complex.One;
                for (var j = 0; j < length / 2; j++, w *= step)
                {
                    var (u, v) = (data[i + j], data[i + j + length / 2] * w);
                    (data[i + j], data[i + j + length / 2]) = (u + v, u - v);
                }
            }
        }
    }

    /// <summary><see cref="Cutoff"/> of each file, remembered until the file changes. The files are only read.</summary>
    /// <param name="cutoff">Asked only for files not seen in this state before.</param>
    public static IReadOnlyList<(string Path, int Hz)> Check(string store, IReadOnlyList<string> files,
        Func<string, int?> cutoff, CancellationToken ct = default)
    {
        var known = KeptJson.Read<Dictionary<string, Seen>>(store, out _) ?? [];
        var now = new Dictionary<string, Seen>(known);
        var found = new List<(string, int)>();
        try
        {
            foreach (var path in files)
            {
                ct.ThrowIfCancellationRequested();
                var info = new FileInfo(path);
                if (!info.Exists)
                    continue;
                if (!known.TryGetValue(path, out var seen) || seen.Size != info.Length || seen.Changed != info.LastWriteTimeUtc.Ticks)
                    now[path] = seen = new(info.Length, info.LastWriteTimeUtc.Ticks, cutoff(path));
                if (seen.Hz is { } hz)
                    found.Add((path, hz));
            }
        }
        finally
        {
            Directory.CreateDirectory(Path.GetDirectoryName(store)!);
            File.WriteAllText(store + ".tmp", JsonSerializer.Serialize(now));
            File.Move(store + ".tmp", store, overwrite: true);
        }
        return found;
    }

    private sealed record Seen(long Size, long Changed, int? Hz);
}