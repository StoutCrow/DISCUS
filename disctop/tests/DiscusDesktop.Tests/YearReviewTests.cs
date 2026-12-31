using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class YearReviewTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-year-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private PlayHistory History() => new(Path.Combine(_dir, "plays.jsonl"));

    private static Track Song(string title, string artist = "A") => new()
    {
        Id = title, Title = title, Artist = artist, Album = "B", Duration = TimeSpan.FromSeconds(200), Source = TrackSource.Local,
        PlaybackUri = title,
    };

    private static void Play(PlayHistory history, string title, DateTime at, string artist = "A") =>
        history.Add(Song(title, artist), null, at);

    [Fact]
    public void AnAlbumWithSeveralSingers_IsListedOnce()
    {
        var history = History();
        Play(history, "One", new DateTime(2026, 6, 1, 9, 0, 0));
        Play(history, "Two", new DateTime(2026, 6, 1, 10, 0, 0), "A feat. C");

        var album = Assert.Single(history.Year(2026, new DateTime(2026, 6, 2))!.Albums);
        Assert.Equal(("B", "Various artists", 2), (album.Name, album.Detail, album.Plays));
    }

    [Fact]
    public void ShortHistory_SaysSo_AndGoesDayByDay()
    {
        var history = History();
        Play(history, "One", new DateTime(2026, 12, 23, 20, 0, 0));
        Play(history, "One", new DateTime(2026, 12, 25, 9, 0, 0));
        Play(history, "Two", new DateTime(2026, 12, 25, 10, 0, 0), "C");

        var y = history.Year(2026, new DateTime(2026, 12, 25))!;

        Assert.True(y.StartedLate);
        Assert.Equal((new DateTime(2026, 12, 23), new DateTime(2026, 12, 25)), (y.From, y.To));
        Assert.Equal((3, 2, 2, 2), (y.Plays, y.SongCount, y.ArtistCount, y.DaysWithMusic));
        Assert.Equal(TimeSpan.FromSeconds(600), y.Time);
        Assert.Equal(("One", 2), (y.Songs[0].Name, y.Songs[0].Plays));
        Assert.True(y.ByDay);
        Assert.Equal(new[] { 200, 0, 400 }, y.Periods.Select(p => (int)p.Time.TotalSeconds));
    }

    [Fact]
    public void YearsDoNotMix_AndAFullYearGoesByMonth()
    {
        var history = History();
        Play(history, "Old", new DateTime(2026, 12, 31, 23, 59, 0));
        Play(history, "New", new DateTime(2027, 1, 1, 0, 0, 0));
        Play(history, "Late", new DateTime(2027, 12, 31, 23, 59, 0));

        Assert.Equal(new[] { 2027, 2026 }, history.Years());
        var y = history.Year(2027, new DateTime(2028, 1, 5))!;
        Assert.Equal(2, y.Plays);
        Assert.False(y.StartedLate);
        Assert.False(y.Unfinished);
        Assert.False(y.ByDay);
        Assert.Equal(12, y.Periods.Count);
        Assert.Null(history.Year(2025, DateTime.Today));
    }

    [Fact]
    public void PhonePlays_AreCountedWithTheSameSong()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "sync")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(root, "DiscusEdits", "history")).FullName;
        var at = new DateTime(2026, 12, 24, 12, 0, 0);
        File.WriteAllLines(Path.Combine(folder, "history-phone-1.jsonl"),
        [
            """{"type":"discus-history","version":1,"device":"phone-1","name":"Phone"}""",
            $$"""{"startedAt":{{new DateTimeOffset(at).ToUnixTimeMilliseconds()}},"playedMs":100000,"title":"one","artist":"a","album":"b","durationSec":201}""",
        ]);
        var history = History();
        Play(history, "One", at.AddHours(1));
        history.Share(new HistoryFiles(root, Path.Combine(_dir, "device-id.txt")));

        var y = history.Year(2026, at)!;
        Assert.Equal((2, 1, 1), (y.Plays, y.SongCount, y.ArtistCount));
        Assert.Equal(2, Assert.Single(y.Albums).Plays);
        history.Flush();
    }
}