using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class SongMixTests
{
    private static Track T(string title, string? artist = null, string? genre = null, int year = 0, string? album = null,
        TrackSource source = TrackSource.Server) => new()
    {
        Id = $"{source}-{artist}-{title}-{album}",
        Title = title,
        Artist = artist,
        Album = album,
        Genre = genre,
        Year = year,
        Source = source,
        PlaybackUri = title,
    };

    private static IReadOnlyList<MixPick> Mix(MixRequest r, params Track[] candidates) => SongMix.Build(r, candidates, new Random(1));

    [Fact]
    public void Genre_WordsCount_AndAnUnrelatedOrUntaggedSongStaysOut()
    {
        var seed = T("seed", "A", "Indie Rock", 2015);
        var titles = Mix(new MixRequest([seed]),
            T("exact", "B", "Indie Rock"), T("half", "C", "Rock"), T("other", "D", "Choral", 2015), T("untagged", "E", null, 2015))
            .Select(p => p.Track.Title).ToList();
        Assert.Equal(["exact", "half"], titles); // the year alone never lets a song in
    }

    [Fact]
    public void UntaggedSeed_DoesNotMatchUntaggedSongs()
    {
        var picks = Mix(new MixRequest([T("seed", "A")]), T("same artist", "A"), T("stranger", "B"));
        Assert.Equal(["same artist"], picks.Select(p => p.Track.Title));
        Assert.Equal("Same artist", picks[0].Why);
    }

    [Fact]
    public void OneSongOnce_ServerCopyFirst_WhateverTheAlbum_AndExcludedOnesNever()
    {
        var seed = T("seed", "A", "Pop");
        var picks = Mix(new MixRequest([seed]) { Exclude = new HashSet<string> { SongMix.SongKey(seed) } },
            seed, T("Song", "B", "Pop", album: "Single"), T("song", "b", "Pop", album: "Album", source: TrackSource.Local));
        Assert.Equal(TrackSource.Server, Assert.Single(picks).Track.Source);
    }

    [Fact]
    public void ArtistsAreSpacedAndCapped()
    {
        var songs = Enumerable.Range(0, 30).Select(i => T($"s{i}", $"Artist {i % 5}", "Pop")).ToArray();
        var picks = Mix(new MixRequest([T("seed", "Z", "Pop")]), songs);
        Assert.Equal(20, picks.Count); // four each, and no loosening once there are twenty
        for (var i = 2; i < 15; i++)
            Assert.Equal(3, new[] { picks[i].Track.Artist, picks[i - 1].Track.Artist, picks[i - 2].Track.Artist }.Distinct().Count());
    }

    [Fact]
    public void RecentlyHeardComesLater_PlayedTogetherCounts_DislikedDrops()
    {
        var seed = T("seed", "A", "Pop");
        var heard = T("heard", "B", "Pop");
        var fresh = T("fresh", "C", "Pop");
        Assert.Equal("fresh", Mix(new MixRequest([seed]) { HeardToday = t => t == heard }, heard, fresh)[0].Track.Title);

        var friend = T("friend", "D", "Jazz");
        Assert.Equal("Played together", Assert.Single(Mix(new MixRequest([seed]) { PlayedWith = t => t == friend ? 1 : 0 }, friend)).Why);

        var no = T("no", "B", "Pop");
        Assert.Equal("fresh", Mix(new MixRequest([seed]) { Disliked = [no] }, no, heard, fresh)[0].Track.Title);
        Assert.DoesNotContain(Mix(new MixRequest([seed]) { Disliked = [no] }, no, fresh), p => p.Track == no);
    }

    [Fact]
    public void ReplaceUpcoming_KeepsTheCurrentSongAndHandQueuedOnes()
    {
        var c = new PlaybackController(new PlaybackTests.FakePlayer());
        var (now, mixed, mine, fresh) = (T("now"), T("mixed"), T("mine"), T("fresh"));
        c.PlayFromAsync([now, mixed], 0);
        mixed.Why = "Same artist";
        c.Enqueue(mine);
        c.Shuffle = true;
        c.ReplaceUpcoming(t => t.Why.Length > 0, [fresh]);
        Assert.Equal(["now", "mine", "fresh"], c.Queue.Select(t => t.Title));
        c.Shuffle = false;
        Assert.Equal(["now", "mine", "fresh"], c.Queue.Select(t => t.Title));
        c.PlayFromAsync([mixed], 0);
        Assert.Empty(mixed.Why); // a new queue starts with no reasons
    }

    [Fact]
    public void ShortMixes_LetAnArtistPastTheCap_AndAnUntaggedSeedBorrowsItsArtistsGenre()
    {
        var one = Enumerable.Range(0, 9).Select(i => T($"s{i}", "B", "Pop")).ToArray();
        Assert.Equal(9, Mix(new MixRequest([T("seed", "A", "Pop")]), one).Count);
        var picks = Mix(new MixRequest([T("seed", "A")]), T("own", "A", "Jazz"), T("other", "C", "Jazz"));
        Assert.Contains(picks, p => p.Track.Title == "other");
    }

    [Fact]
    public void SeveralSeeds_OneOfAKindIsEnough_AndTheirOwnSongsCanBeLeftOut()
    {
        Track[] seeds = [T("a", "A", "Pop"), T("b", "B", "Pop"), T("c", "C", "Pop"), T("d", "D", "Jazz")];
        var picks = Mix(new MixRequest(seeds) { Exclude = seeds.Select(SongMix.SongKey).ToHashSet() },
            [.. seeds, T("half", "E", "Acid Jazz")]);
        Assert.Equal("half", Assert.Single(picks).Track.Title);
    }

    [Fact]
    public void OldReasons_DoNotFollowASongIntoALaterQueue()
    {
        var c = new PlaybackController(new PlaybackTests.FakePlayer());
        var (now, old, album) = (T("now"), T("old"), T("album"));
        c.PlayFromAsync([now, old], 0);
        old.Why = "Same artist";
        c.PlayFromAsync([album], 0);
        Assert.Empty(old.Why);
        old.Why = "Same artist";
        c.Enqueue(old);
        Assert.Empty(old.Why);
    }

    [Fact]
    public void PlayedWith_CountsSharedSittingsOnly()
    {
        var path = Path.Combine(Path.GetTempPath(), "discus-mix-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            var history = new PlayHistory(path);
            var (seed, friend, other) = (T("seed", "A"), T("friend", "B"), T("other", "C"));
            var day = new DateTime(2026, 1, 1, 12, 0, 0);
            for (var i = 0; i < 3; i++)
            {
                history.Add(seed, "s", day.AddDays(i));
                history.Add(friend, "s", day.AddDays(i).AddMinutes(5));
                history.Add(other, "s", day.AddDays(i).AddHours(3)); // another sitting
            }
            var with = history.PlayedWith([seed]);
            Assert.Equal(1, with(friend));
            Assert.Equal(0, with(other));
            Assert.Equal(0, with(seed));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
