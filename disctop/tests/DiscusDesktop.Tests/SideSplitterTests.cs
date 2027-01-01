using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class SideSplitterTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(100);

    // seconds and level of each stretch: hiss is 0.01, music 0.3
    private static List<float> Side(params (int Seconds, float Level)[] parts) =>
        parts.SelectMany(p => Enumerable.Repeat(p.Level, p.Seconds * 10)).ToList();

    private static readonly List<float> Two = Side((3, 0.01f), (60, 0.3f), (3, 0.01f), (50, 0.3f), (2, 0.01f), (40, 0.3f), (5, 0.01f));

    [Fact]
    public void Finds_the_songs_between_the_gaps()
    {
        var songs = SideSplitter.Split(Two, Window);

        Assert.Equal([2.7, 65.7, 117.7], songs.Select(s => Math.Round(s.Start.TotalSeconds, 1)));
        Assert.Equal(158.3, songs[^1].End.TotalSeconds, 1);
    }

    [Fact]
    public void A_count_takes_the_longest_gaps()
    {
        var songs = SideSplitter.Split(Two, Window, songs: 2);

        Assert.Equal([2.7, 65.7], songs.Select(s => Math.Round(s.Start.TotalSeconds, 1)));
    }

    [Fact]
    public void Silence_has_no_songs() => Assert.Empty(SideSplitter.Split(Side((10, 0f)), Window));

    [Theory]
    [InlineData("A1. Speak to Me (1:07)", "Speak to Me")]
    [InlineData("B2. Song (Live) (3:10)", "Song (Live)")]
    [InlineData("A3 On the Run", "On the Run")]
    [InlineData("1999", "1999")]
    [InlineData("99 Red Balloons", "99 Red Balloons")]
    public void Titles_lose_the_side_and_time(string line, string title) => Assert.Equal(title, SideSplitter.Title(line));

    [Fact]
    public void Names_become_file_names() => Assert.Equal("AC_DC_ Why_", SideSplitter.FileName("AC/DC: Why?"));
}