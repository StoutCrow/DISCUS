using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class LyricTimingTests
{
    private static readonly Track Song = new()
    {
        Id = "1", Title = "Tune", Artist = "Band", Album = "Album",
        Duration = TimeSpan.FromSeconds(100), Source = TrackSource.Local, PlaybackUri = "",
    };

    private static string Folder() => Path.Combine(Path.GetTempPath(), "discus-timing-" + Guid.NewGuid().ToString("N"));

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void TappedWords_AreTheTimes_AndSurviveAWriteAndRead()
    {
        var timing = new LyricTiming(LrcParser.Parse("[00:10.00]one two\n[00:20.00]three")!);
        timing.Tap(0, 9000);
        timing.Tap(1, 9500);
        timing.Release(1, 11000); // held
        timing.Tap(2, 12000);
        var read = LrcParser.Parse(timing.Build().ToLrc())!;
        var pieces = LyricPieces.Cut(read.Lines[0], read.Lines[1].Time).Where(p => read.Lines[0].Text[p.Start..p.End].Trim().Length > 0).ToList();
        Assert.Equal([9000, 9500], pieces.Select(p => p.From));
        Assert.Equal(11000, pieces[1].To);
        Assert.Equal(Ms(12000), read.Lines[1].Time);
    }

    [Fact]
    public void UntouchedLines_KeepTheirSyllables_AndUndoRestores()
    {
        var lyrics = LrcParser.Parse("[00:10.00]<00:10.00>fan<00:10.40>ta <00:11.00>sy<00:11.50>\n[00:20.00]<00:20.00>next<00:21.00>")!;
        var timing = new LyricTiming(lyrics);
        timing.Nudge(2, 50);
        Assert.Same(lyrics.Lines[0], timing.Build().Lines[0]);
        Assert.Equal(Ms(20050), timing.Build().Lines[1].Time);
        timing.Undo();
        Assert.Same(lyrics.Lines[1], timing.Build().Lines[1]);
        Assert.False(timing.Changed);
    }

    [Fact]
    public void ATapBeforeEarlierTimes_Wins_AndLaterOnesDoNotComeBeforeIt()
    {
        var timing = new LyricTiming(LrcParser.Parse("[00:10.00]one\n[00:11.00]two\n[00:12.00]three\n[00:13.00]four")!);
        timing.Tap(1, 9000);
        Assert.Equal(9000, timing.Words[0].From);
        timing.Tap(1, 15000);
        var built = timing.Build();
        Assert.Equal(Ms(15000), built.Lines[1].Time);
        Assert.Equal(Ms(15000), built.Lines[2].Time);
        Assert.Equal(Ms(16000), built.Lines[3].Time); // moved on with it, not on top of it
    }

    [Fact]
    public void RetappingPastLaterLines_KeepsTheWordsInOrder()
    {
        var timing = new LyricTiming(LrcParser.Parse("[00:10.00]one\n[00:11.00]two\n[00:12.00]three")!);
        for (var i = 0; i < 3; i++)
            timing.Tap(i, 10000 + i * 1000);
        timing.Tap(0, 15000);
        Assert.Equal(["one", "two", "three"], LrcParser.Parse(timing.Build().ToLrc())!.Lines.Select(l => l.Text));
        timing.Undo();
        timing.Nudge(0, 5000);
        Assert.Equal(["one", "two", "three"], LrcParser.Parse(timing.Build().ToLrc())!.Lines.Select(l => l.Text));
    }

    [Fact]
    public void PlainWords_AreLeftOutUntilTapped_AndALineTapTimesThemAll()
    {
        var timing = new LyricTiming(Lyrics.FromPlain("one two\nthree")!);
        Assert.False(timing.Complete);
        timing.TapLine(0, 5000);
        Assert.Single(timing.Build().Lines);
        timing.TapLine(1, 8000);
        Assert.True(timing.Complete);
        Assert.True(timing.Build().HasWords);
    }

    [Fact]
    public void HandTiming_IsSharedOnce_StaysOverFoundOnes_AndCanBeRemoved()
    {
        var root = Folder();
        var share = Path.Combine(root, "share");
        var online = new OnlineLyrics(Path.Combine(root, "found"), new HttpClient()) { ShareFolder = share };
        var hand = new HandLyrics(Path.Combine(root, "mine")) { ShareFolder = share };
        hand.Save(Song, new LyricTiming(LrcParser.Parse("[00:10.00]mine")!).Build());
        var copy = Assert.Single(Directory.GetFiles(share));

        // a lyric site's words arrive for the same song
        Directory.CreateDirectory(Path.Combine(root, "found"));
        File.WriteAllText(Path.Combine(root, "found", Path.GetFileName(copy)), "[source:lrc.red]\n[00:01.00]<00:01.00>theirs\n");
        online.ShareKept();
        Assert.StartsWith(HandLyrics.Mark, File.ReadAllText(copy));
        online.KeepOwn(Song);
        Assert.Equal("mine", hand.Load(Song)!.Lines[0].Text);
        Assert.NotNull(hand.Load(new Track { Id = "2", Title = "Tune", Artist = "Band", Album = "Album", Duration = TimeSpan.FromSeconds(101), Source = TrackSource.Server, PlaybackUri = "" }));
        Assert.True(hand.Load(Song)!.HasWords); // the phone only takes word times

        hand.Remove(Song);
        Assert.Null(hand.Load(Song));
        Assert.False(File.Exists(copy));
    }
}
