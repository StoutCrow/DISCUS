using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class DuplicateFinderTests
{
    private static Track LocalTrack(
        string id,
        string title,
        string? artist,
        string format,
        long size,
        TimeSpan duration,
        TrackSource source = TrackSource.Local) =>
        new()
        {
            Id = id,
            Title = title,
            Artist = artist,
            Format = format,
            Size = size,
            Duration = duration,
            Source = source,
            PlaybackUri = $@"C:\Music\{id}"
        };

    [Fact]
    public void FlacBeats128KbpsMp3()
    {
        var mp3 = LocalTrack("song.mp3", "Midnight City", "M83", "MP3 128", 3_800_000, TimeSpan.FromSeconds(243));
        var mp3High = LocalTrack("song-320.mp3", "midnight  city", "m83", "MP3 320", 9_600_000, TimeSpan.FromSeconds(244));
        var flac = LocalTrack("song.flac", "Midnight City", "M83", "FLAC 16/44.1", 28_000_000, TimeSpan.FromSeconds(243));

        var groups = DuplicateFinder.Find([mp3, mp3High, flac]);

        var group = Assert.Single(groups);
        Assert.Equal("m83|midnight city", group.Key);
        Assert.Same(flac, group.Best);
        Assert.Equal([mp3High, mp3], group.LowerCopies);
    }

    [Fact]
    public void DurationMismatchStaysSeparate()
    {
        var shortEdit = LocalTrack("edit.mp3", "Blue Monday", "New Order", "MP3 320", 8_000_000, TimeSpan.FromSeconds(210));
        var fullVersion = LocalTrack("full.flac", "Blue Monday", "New Order", "FLAC 16/44.1", 45_000_000, TimeSpan.FromSeconds(449));

        var groups = DuplicateFinder.Find([shortEdit, fullVersion]);

        Assert.Empty(groups);
    }

    [Fact]
    public void WithinFourSecondsGroupsTogether()
    {
        var a = LocalTrack("a.mp3", "Track One", "Artist", "MP3 192", 5_000_000, TimeSpan.FromSeconds(180));
        var b = LocalTrack("b.mp3", "Track One", "Artist", "MP3 320", 8_000_000, TimeSpan.FromSeconds(183.5));

        var group = Assert.Single(DuplicateFinder.Find([a, b]));
        Assert.Same(b, group.Best);
        Assert.Equal([a], group.LowerCopies);
    }

    [Fact]
    public void LargerFileSizeBreaksTie()
    {
        var smaller = LocalTrack("a.flac", "Same", "Artist", "FLAC 16/44.1", 20_000_000, TimeSpan.FromSeconds(200));
        var larger = LocalTrack("b.flac", "Same", "Artist", "FLAC 24/96", 60_000_000, TimeSpan.FromSeconds(200));

        var group = Assert.Single(DuplicateFinder.Find([smaller, larger]));
        Assert.Same(larger, group.Best);
        Assert.Equal([smaller], group.LowerCopies);
    }

    [Fact]
    public void EmptyAndSingleTracksAreNotFlagged()
    {
        var noTitle = LocalTrack("1.mp3", "", "Artist", "MP3 128", 1_000_000, TimeSpan.FromSeconds(120));
        var noTitle2 = LocalTrack("2.mp3", "   ", "Artist", "MP3 320", 2_000_000, TimeSpan.FromSeconds(120));
        var noArtist = LocalTrack("3.mp3", "Untitled", null, "MP3 128", 1_000_000, TimeSpan.FromSeconds(120));
        var noArtist2 = LocalTrack("4.mp3", "Untitled", "", "MP3 320", 2_000_000, TimeSpan.FromSeconds(120));
        var single = LocalTrack("5.flac", "Unique Song", "Solo", "FLAC 16/44.1", 25_000_000, TimeSpan.FromSeconds(200));
        var serverCopy = LocalTrack("6", "Unique Song", "Solo", "MP3 128", 3_000_000, TimeSpan.FromSeconds(200), TrackSource.Server);

        var groups = DuplicateFinder.Find([noTitle, noTitle2, noArtist, noArtist2, single, serverCopy]);

        Assert.Empty(groups);
    }
}
