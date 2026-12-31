using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Decodes a song off the screen's and the audio's threads, below normal priority, and measures it.</summary>
internal static class LoudnessReader
{
    /// <returns>Whether the whole song was read, and its loudness (null when silent or unreadable).</returns>
    public static Task<(bool Complete, Loudness? Loudness)> MeasureAsync(string uri, CancellationToken stop, TimeSpan expected = default)
    {
        var done = new TaskCompletionSource<(bool, Loudness?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                done.SetResult(Measure(uri, stop, expected));
            }
            catch (OperationCanceledException)
            {
                done.SetCanceled(stop);
            }
            catch (Exception) // any decoder error: this song stays unmeasured
            {
                done.SetResult((false, null));
            }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "loudness" }.Start();
        return done.Task;
    }

    private static (bool, Loudness?) Measure(string uri, CancellationToken stop, TimeSpan expected)
    {
        using var slot = TrackSlot.Open(uri, 1f);
        var meter = new LoudnessMeter(TrackSlot.Rate);
        var buffer = new float[TrackSlot.Rate]; // half a second
        long samples = 0;
        int n;
        while ((n = slot.Read(buffer, 0, buffer.Length)) > 0)
        {
            stop.ThrowIfCancellationRequested();
            meter.Add(buffer, n);
            samples += n;
        }
        // a failing read only ends the song early, and a stream that broke off can report the shorter length as its own,
        // so the length the server gave for the song counts too
        var length = Math.Max(slot.Reader.TotalTime.TotalSeconds, expected.TotalSeconds);
        return (samples > 0 && samples / 2.0 / TrackSlot.Rate >= length * 0.95 - 0.5, meter.Result());
    }
}
