using DiscusDesktop.Core;
using static DiscusDesktop.Tests.PlaybackTests;

namespace DiscusDesktop.Tests;

public class QueueTests
{
    private static Track[] Songs(params string[] names) =>
        names.Select(n => new Track { Id = n, Title = n, Source = TrackSource.Server, PlaybackUri = n }).ToArray();

    private static string Order(PlaybackController c) => string.Concat(c.Queue.Select(t => t.Id));

    private static async Task<(FakePlayer, PlaybackController)> Playing(int start = 0)
    {
        var player = new FakePlayer();
        var c = new PlaybackController(player, new Random(1));
        await c.PlayFromAsync(Songs("a", "b", "c", "d", "e"), start);
        return (player, c);
    }

    [Fact]
    public async Task RepeatAll_WrapsByItselfAndOnNext()
    {
        var (player, c) = await Playing(4);
        c.Repeat = RepeatMode.All;
        Assert.Equal("a", player.Preloads[^1].Uri);
        c.NotifyAdvanced("a");
        Assert.Equal(0, c.Index);
        await c.PlayAtAsync(4);
        await c.NextAsync();
        Assert.Equal(0, c.Index);
    }

    [Fact]
    public async Task RepeatOne_RepeatsByItself_ButNextMovesOn()
    {
        var (player, c) = await Playing();
        var restarts = 0;
        c.Restarted += () => restarts++;
        c.Repeat = RepeatMode.One;
        c.NotifyAdvanced("a");
        Assert.Equal((0, 1), (c.Index, restarts));
        await c.NotifyEndedAsync();
        Assert.Equal(0, c.Index);
        await c.NextAsync();
        Assert.Equal(1, c.Index);
    }

    [Fact]
    public async Task SleepAtEndOfSong_BeatsRepeat()
    {
        var (player, c) = await Playing();
        c.Repeat = RepeatMode.One;
        c.StopAfterCurrent = true;
        Assert.Null(player.Preloads[^1].Uri);
        await c.NotifyEndedAsync();
        Assert.Equal(PlaybackState.Stopped, c.State);
    }

    [Fact]
    public async Task RepeatAll_WithNothingPlayable_StopsAfterOnePass()
    {
        var player = new FakePlayer();
        var c = new PlaybackController(player);
        var songs = new[] { "a", "b" }.Select(n => new Track { Id = n, Title = n, Source = TrackSource.Local, PlaybackUri = n }).ToArray();
        await c.PlayFromAsync(songs, 0);
        c.Repeat = RepeatMode.All;
        player.Failing.UnionWith(["a", "b"]);
        await c.NextAsync();
        Assert.Equal(PlaybackState.Stopped, c.State);
    }

    [Fact]
    public async Task Shuffle_KeepsCurrentAndRestoresOrder()
    {
        var (_, c) = await Playing(1);
        c.Shuffle = true;
        Assert.Equal("ab", Order(c)[..2]);
        Assert.Equal("abcde", string.Concat(Order(c).Order()));
        await c.NextAsync();
        var on = c.Current!.Id;
        c.Shuffle = false;
        Assert.Equal("abcde", Order(c));
        Assert.Equal(on, c.Current!.Id);
    }

    [Fact]
    public async Task ShuffleOff_WithASongQueuedTwice_ReturnsToTheCopyThatPlays()
    {
        var s = Songs("a", "b", "c", "d");
        for (var seed = 0; seed < 30; seed++)
        {
            var c = new PlaybackController(new FakePlayer(), new Random(seed)) { Shuffle = true };
            await c.PlayFromAsync([s[0], s[1], s[0], s[2]], 2); // the second a was chosen
            c.Shuffle = false;
            Assert.Equal(("abac", 2), (Order(c), c.Index));

            c.Shuffle = true;
            c.Enqueue(s[1]);
            c.PlayNext([s[3]]);
            c.Move(3, 4);
            await c.RemoveAtAsync(c.Queue.ToList().LastIndexOf(s[3]));
            c.Shuffle = false;
            Assert.Equal(("abacb", 2), (Order(c), c.Index));
        }
    }

    [Fact]
    public async Task ShuffleOff_AfterRemovingTheSecondCopy_KeepsTheFirstInItsPlace()
    {
        var s = Songs("a", "b", "c");
        var c = new PlaybackController(new FakePlayer(), new Random(1));
        await c.PlayFromAsync([s[0], s[1], s[0], s[2]], 2);
        c.Shuffle = true;
        await c.RemoveAtAsync(2);
        c.Shuffle = false;
        Assert.Equal("abc", Order(c));
    }

    [Fact]
    public async Task ShuffleOn_PlayingAList_StartsWithTheChosenSong()
    {
        var c = new PlaybackController(new FakePlayer(), new Random(1)) { Shuffle = true };
        await c.PlayFromAsync(Songs("a", "b", "c"), 2);
        Assert.Equal((0, "c"), (c.Index, c.Current!.Id));
        c.Shuffle = false;
        Assert.Equal(("abc", 2), (Order(c), c.Index));
    }

    [Fact]
    public async Task PlayNext_Move_Remove_KeepTheCurrentSong()
    {
        var (player, c) = await Playing(1);
        c.PlayNext(Songs("x"));
        Assert.Equal(("abxcde", "x"), (Order(c), player.Preloads[^1].Uri));
        c.Move(0, 3);
        Assert.Equal(("bxcade", "b"), (Order(c), c.Current!.Id));
        await c.RemoveAtAsync(1);
        Assert.Equal(("bcade", "c"), (Order(c), player.Preloads[^1].Uri));
    }

    [Fact]
    public async Task Move_WithTheSameSongTwice_StaysOnThePlayingCopy()
    {
        var (_, c) = await Playing(2);
        c.PlayNext([c.Queue[0]]);
        Assert.Equal("abcade", Order(c));
        c.Move(3, 0);
        Assert.Equal(("aabcde", 3), (Order(c), c.Index));
    }

    [Fact]
    public async Task SavedQueue_HoldsNoAddresses_AndPlayCarriesOn()
    {
        var path = Path.Combine(Path.GetTempPath(), $"discus-queue-{Guid.NewGuid():N}.json");
        try
        {
            var server = new Track { Id = "s1", Title = "S", Source = TrackSource.Server, PlaybackUri = "http://x/stream?t=SECRET" };
            var local = new Track { Id = @"C:\m\l.mp3", Title = "L", Source = TrackSource.Local, PlaybackUri = @"C:\m\l.mp3", Starred = true, Rating = 3 };
            QueueStore.Save(path, "http://x", [server, local], 1, TimeSpan.FromSeconds(42));
            Assert.DoesNotContain("SECRET", File.ReadAllText(path));
            Assert.Single(QueueStore.Load(path, "http://other")!.Tracks); // another server: local songs only

            var saved = QueueStore.Load(path, "http://x")!;
            Assert.Equal((1, "", local.Id), (saved.Index, saved.Tracks[0].PlaybackUri, saved.Tracks[1].PlaybackUri));
            var player = new FakePlayer();
            var c = new PlaybackController(player);
            c.Restore(saved.Tracks, saved.Index, saved.Position);
            Assert.Equal((true, 3), (saved.Tracks[1].Starred, saved.Tracks[1].Rating));
            Assert.Equal((PlaybackState.Stopped, 42.0), (c.State, c.Position.TotalSeconds));
            await Assert.ThrowsAsync<InvalidOperationException>(() => c.PlayAtAsync(0)); // no address yet
            c = new PlaybackController(player);
            c.Restore(saved.Tracks, saved.Index, saved.Position);
            await c.PlayAtAsync(c.Index);
            Assert.Contains("seek 42", player.Calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task GaplessChange_FollowsWhatWasPreloaded_EvenIfTheAddressWouldNowDiffer()
    {
        var player = new FakePlayer();
        var c = new PlaybackController(player) { ResolveUri = t => t.PlaybackUri };
        await c.PlayFromAsync(Songs("a", "b"), 0);
        c.ResolveUri = t => "moved/" + t.PlaybackUri;
        c.NotifyAdvanced("b");
        Assert.Equal(1, c.Index);
    }

    [Fact]
    public async Task RemovingTheCurrentSong_PlaysTheOneThatTookItsPlace()
    {
        var (_, c) = await Playing(1);
        await c.RemoveAtAsync(1);
        Assert.Equal(("c", PlaybackState.Playing), (c.Current!.Id, c.State));
        await c.PlayAtAsync(3);
        await c.RemoveAtAsync(3);
        Assert.Equal((PlaybackState.Stopped, "d"), (c.State, c.Current!.Id));
    }
}