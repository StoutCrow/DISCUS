using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class IncompleteAlbumsTests
{
    private static Track MakeTrack(string title, string? artist = "The Band", double seconds = 180) => new()
    {
        Id = title,
        Title = title,
        Artist = artist,
        Album = "Test Album",
        Source = TrackSource.Local,
        PlaybackUri = $@"C:\music\{title}.flac",
        Duration = TimeSpan.FromSeconds(seconds),
    };

    [Fact]
    public void Compare_NormalizedAndFuzzyMatching_MatchesVariants()
    {
        var owned = new[]
        {
            MakeTrack("Rock & Roll (2020 Remaster)"),
            MakeTrack("Café Bleu [Explicit]"),
            MakeTrack("Midnight City (feat. Guest)"),
            MakeTrack("Electric Avenuee"), // 1-char typo -> fuzzy match
        };

        var official = new[]
        {
            new OfficialTrack(1, 1, "Rock and Roll", TimeSpan.FromSeconds(210)),
            new OfficialTrack(1, 2, "Cafe Bleu", TimeSpan.FromSeconds(195)),
            new OfficialTrack(1, 3, "Midnight City", TimeSpan.FromSeconds(240)),
            new OfficialTrack(1, 4, "Electric Avenue", TimeSpan.FromSeconds(220)),
        };

        var report = IncompleteAlbums.Compare("Test Album", "The Band", owned, official);

        Assert.True(report.IsComplete);
        Assert.Equal(4, report.OwnedCount);
        Assert.Equal(4, report.TotalCount);
        Assert.Equal(0, report.MissingCount);
        Assert.All(report.Items, item =>
        {
            Assert.True(item.Have);
            Assert.Equal("Have", item.Status);
            Assert.NotNull(item.OwnedTrack);
        });
    }

    [Fact]
    public void Compare_DetectsMissingTracksAndSetsCounts()
    {
        var owned = new[]
        {
            MakeTrack("Opening"),
            MakeTrack("Finale"),
        };

        var official = new[]
        {
            new OfficialTrack(1, 1, "Opening", TimeSpan.FromSeconds(120)),
            new OfficialTrack(1, 2, "Middle Part", TimeSpan.FromSeconds(200)),
            new OfficialTrack(1, 3, "Interlude", TimeSpan.FromSeconds(90)),
            new OfficialTrack(1, 4, "Finale", TimeSpan.FromSeconds(300)),
        };

        var report = IncompleteAlbums.Compare("Test Album", "The Band", owned, official);

        Assert.False(report.IsComplete);
        Assert.Equal(2, report.OwnedCount);
        Assert.Equal(4, report.TotalCount);
        Assert.Equal(2, report.MissingCount);
        Assert.Equal("2 of 4 tracks owned \u00B7 2 missing", report.Summary);

        Assert.True(report.Items[0].Have);
        Assert.False(report.Items[1].Have);
        Assert.Equal("Missing", report.Items[1].Status);
        Assert.Null(report.Items[1].OwnedTrack);
        Assert.False(report.Items[2].Have);
        Assert.True(report.Items[3].Have);
    }

    [Fact]
    public void Compare_OrdersItemsByDiscThenTrackNumber()
    {
        var owned = new[]
        {
            MakeTrack("Disc 2 Track 1"),
            MakeTrack("Disc 1 Track 2"),
        };

        var officialUnsorted = new[]
        {
            new OfficialTrack(2, 2, "Disc 2 Track 2", null),
            new OfficialTrack(1, 2, "Disc 1 Track 2", null),
            new OfficialTrack(2, 1, "Disc 2 Track 1", null),
            new OfficialTrack(1, 1, "Disc 1 Track 1", null),
        };

        var report = IncompleteAlbums.Compare("Double Album", "The Band", owned, officialUnsorted);

        Assert.Equal(
            [(1, 1), (1, 2), (2, 1), (2, 2)],
            report.Items.Select(i => (i.Official.Disc, i.Official.Number)).ToList());

        Assert.False(report.Items[0].Have);
        Assert.True(report.Items[1].Have);
        Assert.True(report.Items[2].Have);
        Assert.False(report.Items[3].Have);
    }

    [Fact]
    public void Compare_EmptyOfficialTracklist_IsNotComplete()
    {
        var report = IncompleteAlbums.Compare("Test Album", "The Band", [MakeTrack("Only Track")], []);

        Assert.False(report.IsComplete);
        Assert.Equal(0, report.OwnedCount);
        Assert.Equal(0, report.TotalCount);
        Assert.Empty(report.Items);
    }

    [Fact]
    public void FromPressing_SplitsMultiDiscSidesIntoDiscAndTrackNumbers()
    {
        var pressing = new Pressing("rel-123",
        [
            new PressedSong("Intro", "Artist", 90, null, Side: 0),
            new PressedSong("Track Two", "Artist", 210, null, Side: 0),
            new PressedSong("Bonus Disc Opener", "Artist", 180, null, Side: 1),
        ], SidesKnown: true);

        var official = IncompleteAlbums.FromPressing(pressing);

        Assert.Equal(3, official.Count);
        Assert.Equal((1, 1, "Intro"), (official[0].Disc, official[0].Number, official[0].Title));
        Assert.Equal((1, 2, "Track Two"), (official[1].Disc, official[1].Number, official[1].Title));
        Assert.Equal((2, 1, "Bonus Disc Opener"), (official[2].Disc, official[2].Number, official[2].Title));
    }

    [Fact]
    public void HighQualitySourcesGuide_MentionsRecommendedLosslessSources()
    {
        var guide = IncompleteAlbums.HighQualitySourcesGuide(hasGetMusic: true);

        Assert.Contains("Qobuz", guide);
        Assert.Contains("Tidal", guide);
        Assert.Contains("Bandcamp", guide);
        Assert.Contains("7digital", guide);
        Assert.Contains("CD rip", guide);
        Assert.Contains("Get music", guide);
    }
}
