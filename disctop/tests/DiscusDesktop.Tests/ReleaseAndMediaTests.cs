using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class ReleaseAndMediaTests
{
    [Theory]
    [InlineData("EP", 8, 45, ReleaseKind.EP)]
    [InlineData("Single", 4, 20, ReleaseKind.Single)]
    [InlineData("Album, Live", 10, 50, ReleaseKind.Live)]
    [InlineData("Compilation", 12, 60, ReleaseKind.Compilation)]
    [InlineData("Album", 5, 25, ReleaseKind.Album)]
    public void ReleaseClassifier_UsesMetadataWhenPresent(string releaseType, int tracks, int minutes, ReleaseKind expected)
    {
        Assert.Equal(expected, ReleaseClassifier.Classify(releaseType, tracks, TimeSpan.FromMinutes(minutes)));
    }

    [Theory]
    [InlineData(1, 4, ReleaseKind.Single)]
    [InlineData(2, 8, ReleaseKind.Single)]
    [InlineData(3, 12, ReleaseKind.EP)]
    [InlineData(6, 25, ReleaseKind.EP)]
    [InlineData(0, 22, ReleaseKind.Unknown)] // how many songs it has is not known
    [InlineData(7, 32, ReleaseKind.Album)]
    [InlineData(12, 48, ReleaseKind.Album)]
    public void ReleaseClassifier_FallbackHeuristic(int tracks, int minutes, ReleaseKind expected)
    {
        Assert.Equal(expected, ReleaseClassifier.Classify(null, tracks, TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void ReleaseClassifier_FilterAndBadges()
    {
        Assert.Equal("EP", ReleaseClassifier.Badge(ReleaseKind.EP));
        Assert.Equal("Single", ReleaseClassifier.Badge(ReleaseKind.Single));
        Assert.Equal("Album", ReleaseClassifier.Badge(ReleaseKind.Album));

        Assert.True(ReleaseClassifier.MatchesFilter(ReleaseKind.Album, "all"));
        Assert.True(ReleaseClassifier.MatchesFilter(ReleaseKind.EP, "eps"));
        Assert.False(ReleaseClassifier.MatchesFilter(ReleaseKind.Album, "eps"));
        Assert.True(ReleaseClassifier.MatchesFilter(ReleaseKind.Single, "singles"));
        Assert.False(ReleaseClassifier.MatchesFilter(ReleaseKind.EP, "singles"));
    }

    [Theory]
    [InlineData(null, ProgressState.NotStarted, "Not started")]
    [InlineData("", ProgressState.NotStarted, "Not started")]
    [InlineData("planned", ProgressState.NotStarted, "Not started")]
    [InlineData("stopped", ProgressState.NotStarted, "Not started")]
    [InlineData("started", ProgressState.InProgress, "In progress")]
    [InlineData("finished", ProgressState.Finished, "Finished")]
    public void ProgressTracker_NormalizesStatuses(string? status, ProgressState expected, string label)
    {
        var state = ProgressTracker.FromStatus(status);
        Assert.Equal(expected, state);
        Assert.Equal(label, ProgressTracker.Label(state));
    }

    [Fact]
    public void ProgressTracker_FilterAndRoundTrip()
    {
        Assert.Equal("planned", ProgressTracker.ToStatus(ProgressState.NotStarted));
        Assert.Equal("started", ProgressTracker.ToStatus(ProgressState.InProgress));
        Assert.Equal("finished", ProgressTracker.ToStatus(ProgressState.Finished));

        Assert.True(ProgressTracker.MatchesFilter("planned", "not_started"));
        Assert.True(ProgressTracker.MatchesFilter(null, "not_started"));
        Assert.True(ProgressTracker.MatchesFilter("started", "in_progress"));
        Assert.True(ProgressTracker.MatchesFilter("finished", "finished"));
        Assert.False(ProgressTracker.MatchesFilter("finished", "in_progress"));

        Assert.True(ProgressTracker.SupportsProgress(OwnedTitle.Movie));
        Assert.True(ProgressTracker.SupportsProgress(OwnedTitle.Game));
        Assert.True(ProgressTracker.SupportsProgress(OwnedTitle.Book));
        Assert.True(ProgressTracker.SupportsProgress(OwnedTitle.BoardGame));
        Assert.False(ProgressTracker.SupportsProgress(OwnedTitle.Tech));
    }

    [Fact]
    public void Games_PlaytimeBreakdownAggregatesSourcesWithoutDoubleCounting()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var notes = new TitleNotes(dir.FullName);
            var titles = new OwnedTitles(dir.FullName);
            var game = new OwnedTitle(OwnedTitle.Game, "PC", "Hades", 2020);
            titles.Add(game);

            var steam = new[] { new SteamGame(1145360, "Hades", 600) }; // 10 h Steam
            var book = new TitleBook(titles.All(), steam, notes);
            var work = book.Of(game);

            notes.Set(work,
            [
                TitleNote.Time("Xbox", 240),               // 4 h Xbox
                TitleNote.Time("Epic Games", 120),         // 2 h Epic
                TitleNote.Time("Switch", 300),             // 5 h manual
            ]);

            var updated = new TitleBook(titles.All(), steam, notes).Of(game);
            var breakdown = updated.PlaytimeBreakdown();

            Assert.Equal(600, breakdown.SteamMinutes);
            Assert.Equal(240, breakdown.XboxMinutes);
            Assert.Equal(120, breakdown.EpicMinutes);
            Assert.Equal(300, breakdown.ManualMinutes);
            Assert.Equal(1260, breakdown.TotalMinutes);
            Assert.Contains("Steam 10 h", breakdown.SummaryText);
            Assert.Contains("Xbox 4 h", breakdown.SummaryText);
            Assert.Contains("Epic 2 h", breakdown.SummaryText);
            Assert.Contains("Manual 5 h", breakdown.SummaryText);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Devices_PairedToWarrantyAndIconCategoryRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var titles = new OwnedTitles(dir.FullName);
            var device = new OwnedTitle(
                OwnedTitle.Tech,
                "audio",
                "Sony WH-1000XM5",
                2022,
                Battery: "92%",
                Warranty: "Until 2027-01",
                PairedTo: "ThinkPad X1",
                IconCategory: "audio");
            titles.Add(device);

            var loaded = Assert.Single(titles.All());
            Assert.Equal("ThinkPad X1", loaded.PairedTo);
            Assert.Equal("Until 2027-01", loaded.Warranty);
            Assert.Equal("audio", loaded.IconCategory);
            Assert.Contains("paired: ThinkPad X1", loaded.DeviceFacts);
            Assert.Contains("warranty Until 2027-01", loaded.DeviceFacts);
            Assert.True(loaded.Matches("ThinkPad"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void YearInMedia_CombinesMoviesGamesBooksAndMusic()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var titles = new OwnedTitles(dir.FullName);
            var notes = new TitleNotes(dir.FullName);
            var movie = new OwnedTitle(OwnedTitle.Movie, "bluray", "Arrival", 2016);
            var game = new OwnedTitle(OwnedTitle.Game, "PC", "Portal 2", 2011);
            var book = new OwnedTitle(OwnedTitle.Book, "paperback", "Dune", 1965);
            titles.Add(movie);
            titles.Add(game);
            titles.Add(book);

            var initial = new TitleBook(titles.All(), [], notes);
            var day = new DateOnly(2026, 5, 10);
            notes.Set(initial.Of(movie), [TitleNote.Status("finished", day)]);
            notes.Set(initial.Of(game), [TitleNote.Status("finished", day)]);
            notes.Set(initial.Of(book), [TitleNote.Status("finished", day)]);

            var shelf = CollectionStats.Shelf(titles.All(), [], new TitleBook(titles.All(), [], notes));
            var history = new PlayHistory(Path.Combine(dir.FullName, "history.jsonl"));
            var track = new Track { Id = "1", Title = "Track 1", Artist = "Artist", Album = "Album", Duration = TimeSpan.FromMinutes(4), Source = TrackSource.Local, PlaybackUri = "a.mp3" };
            history.Add(track, null, new DateTime(2026, 5, 10, 12, 0, 0));

            var months = new PlayMonths(dir.FullName, null);
            var summary = CollectionStats.YearInMedia(history, shelf, months, 2026, new DateTime(2026, 12, 31));

            Assert.Equal(2026, summary.Year);
            Assert.Equal(1, summary.MoviesFinished);
            Assert.Equal(1, summary.GamesFinished);
            Assert.Equal(1, summary.BooksFinished);
            Assert.Equal(1, summary.MusicPlays);
            Assert.Equal(TimeSpan.FromMinutes(4), summary.MusicTime);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
