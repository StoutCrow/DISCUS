using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>Goes through the library once, slowly, so the lyrics are there before a song is played: one song at a time with a pause
/// between, longer when the sites are busy. Songs whose words already have times are skipped. The kept files are its memory, so it
/// goes on where it was after a restart.</summary>
public sealed class LyricsRun(OnlineLyrics online, Func<Track, CancellationToken, Task<Lyrics?>> own, Func<bool> mayRun,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(4), LongestWait = TimeSpan.FromMinutes(30);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public int Total { get; private set; }
    public int Done { get; private set; }
    /// <summary>How many of those have word times.</summary>
    public int Words { get; private set; }
    public bool Finished { get; private set; }
    /// <summary>The sites are left alone for a while.</summary>
    public bool Waiting { get; private set; }

    public async Task RunAsync(IReadOnlyList<Track> tracks, CancellationToken ct)
    {
        Total = tracks.Count;
        var failures = 0;
        foreach (var track in tracks)
        {
            var (settled, words) = online.Look(track);
            if (!settled)
            {
                while (!mayRun())
                    await _delay(TimeSpan.FromSeconds(10), ct);
                if (await own(track, ct) is { HasWords: true })
                {
                    online.KeepOwn(track);
                    words = true;
                }
                else
                {
                    await WaitAsync(online.Busy, ct);
                    try
                    {
                        words = await online.FindAsync(track, ct) is { HasWords: true };
                        failures = 0;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
                    {
                        await WaitAsync(TimeSpan.FromMinutes(Math.Pow(2, Math.Min(failures++, 5))), ct); // this song is left for the next run
                    }
                    await _delay(Between, ct);
                }
            }
            Done++;
            if (words)
                Words++;
        }
        Finished = true;
    }

    private async Task WaitAsync(TimeSpan time, CancellationToken ct)
    {
        if (time <= TimeSpan.Zero)
            return;
        Waiting = true;
        try
        {
            await _delay(time < LongestWait ? time : LongestWait, ct);
        }
        finally
        {
            Waiting = false;
        }
    }
}
