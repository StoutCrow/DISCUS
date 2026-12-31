using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class AnalogDeckTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>How far the needle is from the middle of the record.</summary>
    private static double Groove(double progress)
    {
        var (sin, cos) = Math.SinCos(AnalogDecks.NeedleAngle(progress) * Math.PI / 180);
        var x = AnalogDecks.PivotX - AnalogDecks.ArmLength * sin - AnalogDecks.RecordX;
        var y = AnalogDecks.PivotY + AnalogDecks.ArmLength * cos - AnalogDecks.RecordY;
        return Math.Sqrt(x * x + y * y);
    }

    [Theory]
    [InlineData(0, AnalogDecks.FirstGroove)]
    [InlineData(0.5, (AnalogDecks.FirstGroove + AnalogDecks.LastGroove) / 2)]
    [InlineData(1, AnalogDecks.LastGroove)]
    [InlineData(-1, AnalogDecks.FirstGroove)]
    [InlineData(7, AnalogDecks.LastGroove)]
    public void Needle_SitsOnTheGrooveForThePosition(double progress, double groove) => Assert.Equal(groove, Groove(progress), 6);

    [Fact]
    public void Needle_StaysOnTheRecordAndOffTheLabel()
    {
        Assert.InRange(AnalogDecks.FirstGroove, 0, AnalogDecks.RecordRadius);
        Assert.True(AnalogDecks.LastGroove > AnalogDecks.LabelRadius);
    }

    [Fact]
    public void Tape_WindsFromLeftToRight_AndNoneIsLost()
    {
        Assert.Equal((AnalogDecks.FullReel, AnalogDecks.EmptyReel), AnalogDecks.Reels(0));
        Assert.Equal((AnalogDecks.EmptyReel, AnalogDecks.FullReel), AnalogDecks.Reels(1));
        var (l, r) = AnalogDecks.Reels(0.3);
        Assert.True(l > r);
        var all = AnalogDecks.FullReel * AnalogDecks.FullReel + AnalogDecks.EmptyReel * AnalogDecks.EmptyReel;
        Assert.Equal(all, l * l + r * r, 6);
    }

    [Fact]
    public void Progress_IsZeroWithoutALength_AndNeverPastTheEnd()
    {
        Assert.Equal(0, AnalogDecks.Progress(S(20), TimeSpan.Zero));
        Assert.Equal(0.25, AnalogDecks.Progress(S(50), S(200)), 6);
        Assert.Equal(1, AnalogDecks.Progress(S(201), S(200)));
    }

    [Fact]
    public void Controls_ShowOnAMove_NotOnTheFirstPlaceOrANudge()
    {
        var s = new ScreenControls();
        s.Pointer(100, 100, S(0));
        Assert.False(s.Shown);
        s.Pointer(102, 101, S(1));
        Assert.False(s.Shown);
        s.Pointer(120, 100, S(2));
        Assert.True(s.Shown);
    }

    [Fact]
    public void Controls_HideFiveSecondsAfterTheLastMove()
    {
        var s = new ScreenControls();
        s.Pointer(0, 0, S(0));
        s.Pointer(50, 0, S(1));
        s.Pointer(51, 0, S(3)); // any move counts while they show
        Assert.False(s.Tick(S(7.9)));
        s.Pointer(51, 0, S(7.9)); // the same place is not a move
        Assert.True(s.Tick(S(8)));
        Assert.False(s.Shown);
        Assert.False(s.Tick(S(9)));
    }

    [Fact]
    public void Controls_StayLongerWhenOneIsUsed()
    {
        var s = new ScreenControls();
        s.Show(S(0));
        s.Show(S(2));
        Assert.False(s.Tick(S(6.9)));
        Assert.False(s.Tick(S(20), held: true)); // the progress line is being dragged
        Assert.False(s.Tick(S(24.9)));
        Assert.True(s.Tick(S(25)));
    }

    private static Track Song(string? album = null, int year = 0, string? genre = null, int rating = 0) => new()
    {
        Id = "1", Title = "One", Artist = "Someone", Album = album, Year = year, Genre = genre, Rating = rating,
        Source = TrackSource.Local, PlaybackUri = "x",
    };

    [Fact]
    public void Facts_LeaveOutWhatIsNotKnown()
    {
        Assert.Equal("Songs · 2019 · Rock", SongFacts.Album(Song("Songs", 2019, "Rock")));
        Assert.Equal("Songs", SongFacts.Album(Song("Songs")));
        Assert.Equal("", SongFacts.Album(Song()));
        Assert.Equal("FLAC 16/44.1 · Local · ★★★☆☆", SongFacts.Quality(Song(rating: 3), "FLAC 16/44.1"));
        Assert.Equal("Local", SongFacts.Quality(Song(), null));
        Assert.Equal("12 of 568", SongFacts.Place(11, 568));
        Assert.Equal("", SongFacts.Place(0, 1));
    }

    [Fact]
    public void Times_AddUpToTheLength()
    {
        Assert.Equal(("1:05", "\u22122:25"), SongFacts.Times(S(65.9), S(210.4)));
        Assert.Equal(("1:00:00", "\u22120:00"), SongFacts.Times(S(4000), S(3600)));
        Assert.Equal(("0:05", ""), SongFacts.Times(S(5), TimeSpan.Zero));
    }

    [Fact]
    public void Pictures_AreTheSizeAskedFor_AndSeeThroughWhereTheyShouldBe()
    {
        var shell = AnalogPaint.CassetteShell(2);
        Assert.Equal((580, 500, 580 * 500 * 4), (shell.PixelWidth, shell.PixelHeight, shell.Bgra.Length));
        byte Alpha(double x, double y) => shell.Bgra[((int)(y * 2) * shell.PixelWidth + (int)(x * 2)) * 4 + 3];
        Assert.Equal(0, Alpha(145, 123)); // the window
        Assert.InRange(Alpha(145, 86), 0, 60); // the label's colour shows through
        Assert.Equal(255, Alpha(8, 125)); // the shell
        Assert.Equal((int)(238 * AnalogPaint.MaxScale), AnalogPaint.CdWell(50).PixelWidth); // no bigger than can be seen
    }

    [Theory]
    [InlineData(AnalogLook.Cover)]
    [InlineData(AnalogLook.Vinyl)]
    [InlineData(AnalogLook.Cd)]
    [InlineData(AnalogLook.Cassette)]
    public void Machine_PartsStandClear_AndAreBigEnoughToPress(AnalogLook look)
    {
        var at = AnalogMachine.LayoutOf(look);
        Place[] keys = [at.Power, .. look == AnalogLook.Cover ? [] : at.Looks, at.Previous, at.Play, at.Next, at.Volume, at.Exit];
        Place[] all = [at.Display, .. keys];
        for (var i = 0; i < all.Length; i++)
        {
            Assert.True(all[i].X >= 6 && all[i].Y >= 4 && all[i].X + all[i].Width <= 474 && all[i].Y + all[i].Height <= 260);
            for (var j = i + 1; j < all.Length; j++)
                Assert.False(all[i].X < all[j].X + all[j].Width && all[j].X < all[i].X + all[i].Width
                    && all[i].Y < all[j].Y + all[j].Height && all[j].Y < all[i].Y + all[i].Height, $"{i} lies over {j}");
        }
        Assert.All(keys, k => Assert.True(Math.Min(k.Width, k.Height) * 4 >= 48)); // pixels on a full HD screen
    }

    [Fact]
    public void Meter_LeansEvenlyBothWays()
    {
        Assert.Equal(0, AnalogMachine.MeterAngle(0.5), 6);
        Assert.Equal(-AnalogMachine.MeterAngle(1), AnalogMachine.MeterAngle(-3), 6);
    }
}
