using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Reads a file's loudness envelope on a low-priority thread with the player's own decoder. Results are kept for the
/// session; a newer request cancels the one before. UI thread only.</summary>
internal static class WaveformReader
{
    private const int BlockSamples = 8192; // interleaved stereo: about 93 ms
    private static readonly Dictionary<string, float[]> Known = [];
    private static CancellationTokenSource? _cts;

    public static async Task<float[]?> ReadAsync(string path)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        if (Known.TryGetValue(path, out var known))
            return known;
        var done = new TaskCompletionSource<float[]?>();
        new Thread(() => done.SetResult(Read(path, cts.Token))) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        var bars = await done.Task;
        if (cts.IsCancellationRequested)
            return null;
        if (bars is not null)
            Known[path] = bars;
        return bars;
    }

    private static float[]? Read(string path, CancellationToken ct)
    {
        try
        {
            using var slot = TrackSlot.Open(path, 1f);
            var buffer = new float[BlockSamples];
            var blocks = new List<float>();
            int n;
            while (!ct.IsCancellationRequested && (n = slot.Read(buffer, 0, buffer.Length)) > 0 && blocks.Count < 200_000)
            {
                double sum = 0;
                for (var i = 0; i < n; i++)
                    sum += buffer[i] * buffer[i];
                blocks.Add((float)Math.Sqrt(sum / n));
            }
            return ct.IsCancellationRequested ? null : Waveforms.Envelope(blocks);
        }
        catch (Exception)
        {
            return null; // any decoder can fail on a damaged file: the bar keeps its placeholder shape
        }
    }
}
