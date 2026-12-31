using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Measures how the songs on this PC sound, one at a time on a low-priority thread, for mixes and Auto DJ. Files are
/// only read, and nothing leaves the PC. It waits while the PC runs on its battery.</summary>
internal static class SoundAnalysis
{
    private const int Seconds = 60;
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(15); // beyond this it is a set or a recording, not a song to mix

    public static void Start(IReadOnlyList<Track> songs, SoundCache cache, CancellationToken stop)
    {
        var thread = new Thread(() =>
        {
            var measured = 0;
            foreach (var song in songs)
            {
                if (stop.IsCancellationRequested)
                    break;
                try
                {
                    if (cache.Has(song.PlaybackUri))
                        continue;
                    while (System.Windows.SystemParameters.PowerLineStatus == System.Windows.PowerLineStatus.Offline)
                        if (stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)))
                            return;
                    var (sound, dj) = Measure(song.PlaybackUri, stop);
                    cache.Put(song.PlaybackUri, sound, dj);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception) // a file no decoder can open: remembered, so it is not tried at every start
                {
                    cache.Put(song.PlaybackUri, null);
                }
                if (++measured % 25 == 0)
                    cache.Save();
            }
            if (measured > 0)
                cache.Save();
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest,
        };
        thread.Start();
    }

    /// <summary>The rough measures come from a minute in the middle of the song, as intros and endings say little about it;
    /// what Auto DJ needs comes from the whole song. <paramref name="path"/> can also be a stream's address.</summary>
    internal static (SoundTraits? Sound, DjSound? Dj) Measure(string path, CancellationToken stop)
    {
        using WaveStream reader = path.EndsWith(".opus", StringComparison.OrdinalIgnoreCase)
            ? new OpusWaveStream(path)
            : new MediaFoundationReader(path);
        var middle = reader.TotalTime > TimeSpan.FromSeconds(Seconds) ? (reader.TotalTime - TimeSpan.FromSeconds(Seconds)) / 2 : TimeSpan.Zero;
        var whole = reader.TotalTime <= Longest;
        if (!whole)
            (reader.CurrentTime, middle) = (middle, TimeSpan.Zero);
        var samples = reader.ToSampleProvider();
        var (channels, rate) = (samples.WaveFormat.Channels, samples.WaveFormat.SampleRate);
        var listener = whole ? new DjListener(rate) : null;
        var minute = new float[rate * Seconds];
        var block = new float[rate / 10 * channels];
        var mono = new float[rate / 10];
        int filled = 0, read;
        var before = (long)(middle.TotalSeconds * rate); // samples until the middle minute
        while ((whole || filled < minute.Length) && (read = samples.Read(block, 0, block.Length)) > 0)
        {
            stop.ThrowIfCancellationRequested();
            var count = read / channels;
            for (var i = 0; i < count; i++)
            {
                float sum = 0;
                for (var c = 0; c < channels; c++)
                    sum += block[i * channels + c];
                mono[i] = sum / channels;
                if (before-- <= 0 && filled < minute.Length)
                    minute[filled++] = mono[i];
            }
            listener?.Add(mono.AsSpan(0, count));
        }
        return (SoundTraits.Of(minute.AsSpan(0, filled), rate), listener?.Finish());
    }
}
