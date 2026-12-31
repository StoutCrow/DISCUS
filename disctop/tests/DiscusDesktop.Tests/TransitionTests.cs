using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class TransitionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-transitions-" + Guid.NewGuid().ToString("N"));
    private string File1 => Path.Combine(_dir, "transitions.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static Track Song(string name, double seconds = 200) => new()
    {
        Id = name, Title = name, Artist = "x", Source = TrackSource.Server, PlaybackUri = name,
        Duration = TimeSpan.FromSeconds(seconds),
    };

    private static Transition Join(Track a, Track b, bool always = true) =>
        new(QueueStore.Entry.From(a), QueueStore.Entry.From(b), 100, 10, 8, always);

    [Fact]
    public void Saved_AndReadBack_ForThePairInThatOrderOnly()
    {
        var (a, b) = (Song("a"), Song("b"));
        Assert.Null(new TransitionStore(File1).Put(Join(a, b)));

        var store = new TransitionStore(File1);

        Assert.Equal(new Cue(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(10)), store.Find(a, b)!.Cue);
        Assert.Null(store.Find(b, a));
    }

    [Fact]
    public void AnotherRecording_OfADifferentLength_DoesNotMatch()
    {
        var store = new TransitionStore(File1);
        store.Put(Join(Song("a"), Song("b")));
        var live = new Track { Id = "other", Title = "a", Artist = "x", Source = TrackSource.Server, PlaybackUri = "o", Duration = TimeSpan.FromSeconds(260) };

        Assert.Null(store.Find(live, Song("b")));
    }

    [Fact]
    public void OneAlwaysFollowerForASong_TheNewestWins()
    {
        var (a, b, c) = (Song("a"), Song("b"), Song("c"));
        var store = new TransitionStore(File1);
        store.Put(Join(a, b));
        store.Put(Join(a, c));

        Assert.False(store.Find(a, b)!.Always);
        Assert.True(store.Find(a, c)!.Always);
    }

    [Fact]
    public void ADamagedFile_IsKeptAside()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File1, "not json");

        Assert.Empty(new TransitionStore(File1).Items);
        Assert.Equal("not json", File.ReadAllText(File1 + ".bad"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Shuffle_PutsAnAlwaysPairTogether(int seed)
    {
        Track[] songs = [.. "abcdefgh".Select(c => Song(c.ToString()))];
        var store = new TransitionStore(File1);
        store.Put(Join(songs[2], songs[5]));
        store.Put(Join(songs[5], songs[1]));
        store.Put(Join(songs[1], songs[2])); // a circle must not hang or repeat a song
        var player = new PlaybackTests.FakePlayer();
        var controller = new PlaybackController(player, new Random(seed)) { Shuffle = true, Transitions = store };

        await controller.PlayFromAsync(songs, 2);

        Assert.Equal(["c", "f", "b"], controller.Queue.Take(3).Select(t => t.Id));
        Assert.Equal(8, controller.Queue.Distinct().Count());
        Assert.Equal(new Cue(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(10)), player.Cues[^1]);
    }

    [Fact]
    public async Task Shuffle_AddsAnAlwaysFollowerThatWasNotQueued_AndKeepsItWhenShuffleGoesOff()
    {
        var (a, b, z) = (Song("a"), Song("b"), Song("z"));
        var store = new TransitionStore(File1);
        store.Put(Join(a, z));
        var controller = new PlaybackController(new PlaybackTests.FakePlayer()) { Shuffle = true, Transitions = store };

        await controller.PlayFromAsync([a, b], 0);
        Assert.Equal(["a", "z", "b"], controller.Queue.Select(t => t.Id));
        controller.Shuffle = false;

        Assert.Equal(["a", "z", "b"], controller.Queue.Select(t => t.Id));
        Assert.Equal(0, controller.Index);
    }

    [Fact]
    public async Task Shuffle_JoinsAPairWhereverTheMixPutItsSongs()
    {
        Track[] songs = [.. "abcdefgh".Select(c => Song(c.ToString()))];
        var store = new TransitionStore(File1);
        store.Put(Join(songs[2], songs[5]));
        store.Put(Join(songs[3], songs[5], always: false)); // must never take f from c
        for (var seed = 0; seed < 50; seed++)
        {
            var controller = new PlaybackController(new PlaybackTests.FakePlayer(), new Random(seed)) { Shuffle = true, Transitions = store };
            await controller.PlayFromAsync(songs, 0);

            var ids = controller.Queue.Select(t => t.Id).ToList();
            Assert.Equal(ids.IndexOf("c") + 1, ids.IndexOf("f"));
            Assert.Equal(("a", 8), (ids[0], ids.Distinct().Count()));
        }
    }

    [Fact]
    public async Task APairSavedDuringShuffle_JoinsTheSongsStillToCome()
    {
        Track[] songs = [.. "abcdefgh".Select(c => Song(c.ToString()))];
        var store = new TransitionStore(File1);
        var controller = new PlaybackController(new PlaybackTests.FakePlayer(), new Random(1)) { Shuffle = true, Transitions = store };
        await controller.PlayFromAsync(songs, 0);
        var (early, late) = (controller.Queue[2], controller.Queue[6]);

        store.Put(Join(late, early));
        controller.TransitionsChanged();

        var ids = controller.Queue.Select(t => t.Id).ToList();
        Assert.Equal(ids.IndexOf(late.Id) + 1, ids.IndexOf(early.Id));
        Assert.Equal(("a", 8), (ids[0], ids.Distinct().Count()));
    }

    [Fact]
    public async Task Shuffle_KeepsEveryCopy_WhenThePairedSongsAreQueuedTwice()
    {
        var (a, b, c, d) = (Song("a"), Song("b"), Song("c"), Song("d"));
        var store = new TransitionStore(File1);
        store.Put(Join(a, b));
        for (var seed = 0; seed < 50; seed++)
        {
            var controller = new PlaybackController(new PlaybackTests.FakePlayer(), new Random(seed)) { Shuffle = true, Transitions = store };
            await controller.PlayFromAsync([c, a, b, a, b, d], 0);

            var ids = string.Concat(controller.Queue.Select(t => t.Id));
            Assert.Equal("aabbcd", string.Concat(ids.Order()));
            Assert.Equal(2, ids.Split("ab").Length - 1);
        }
    }

    [Fact]
    public async Task AJumpPastTheOutPoint_StartsTheNextSongAtItsBeginning_AndAJumpBackBringsTheTransitionBack()
    {
        var (a, b) = (Song("a"), Song("b"));
        var store = new TransitionStore(File1);
        store.Put(Join(a, b)); // out at 100, in at 10
        var player = new PlaybackTests.FakePlayer();
        var controller = new PlaybackController(player) { Transitions = store, CrossfadeSeconds = 3 };
        await controller.PlayFromAsync([a, b], 0);
        Assert.NotNull(player.Cues[^1]);

        controller.Seek(TimeSpan.FromSeconds(150));
        Assert.Null(player.Cues[^1]);
        Assert.Equal(("b", TimeSpan.FromSeconds(3)), (player.Preloads[^1].Uri, player.Preloads[^1].Fade));

        controller.Seek(TimeSpan.FromSeconds(50));
        Assert.Equal(TimeSpan.FromSeconds(10), player.Cues[^1]!.Value.InAt);
    }

    [Fact]
    public async Task WithoutShuffle_TheQueueIsLeftAlone_ButTheTransitionStillPlays()
    {
        var (a, b, c) = (Song("a"), Song("b"), Song("c"));
        var store = new TransitionStore(File1);
        store.Put(Join(a, c));
        var player = new PlaybackTests.FakePlayer();
        var controller = new PlaybackController(player) { Transitions = store };

        await controller.PlayFromAsync([a, b, c], 0);

        Assert.Equal(["a", "b", "c"], controller.Queue.Select(t => t.Id));
        Assert.Null(player.Cues[^1]);
    }

    [Fact]
    public async Task PlainMode_AndRepeatOne_SkipCustomTransitions()
    {
        var (a, b) = (Song("a"), Song("b"));
        var store = new TransitionStore(File1);
        store.Put(Join(a, b));
        var player = new PlaybackTests.FakePlayer();
        var controller = new PlaybackController(player) { Transitions = store, CrossfadeSeconds = 5 };

        await controller.PlayFromAsync([a, b], 0);
        Assert.NotNull(player.Cues[^1]);

        controller.Plain = true;
        Assert.Null(player.Cues[^1]);
        Assert.Equal(TimeSpan.Zero, player.Preloads[^1].Fade);

        controller.Plain = false;
        Assert.NotNull(player.Cues[^1]);

        controller.Repeat = RepeatMode.One;
        Assert.Null(player.Cues[^1]);
    }

    [Fact]
    public void Put_RejectsNonFiniteTimes_AndLoadClampsNegativeValues()
    {
        var (a, b) = (Song("a"), Song("b"));
        var store = new TransitionStore(File1);

        Assert.NotNull(store.Put(new Transition(QueueStore.Entry.From(a), QueueStore.Entry.From(b), double.NaN, 0, 5, true)));
        Assert.Empty(store.Items);

        Assert.Null(store.Put(new Transition(QueueStore.Entry.From(a), QueueStore.Entry.From(b), -5, -2, -1, true)));
        var loaded = new TransitionStore(File1).Find(a, b)!;
        Assert.Equal((0, 0, 0), (loaded.OutAt, loaded.InAt, loaded.Length));
    }

    [Fact]
    public void Splice_Dragged_HandlesZeroAndShortDurations()
    {
        var zero = new Splice(0, 0, 0).Dragged(SplicePart.Second, 2, 0, 0);
        Assert.Equal(new Splice(0, 0, 0), zero);

        var trimmed = new Splice(2, 1, 5).Dragged(SplicePart.SecondStart, 10, 4, 4);
        Assert.True(trimmed.Length >= 0);
        Assert.InRange(trimmed.OutAt, 0, 4);
        Assert.InRange(trimmed.InAt, 0, 4);
    }
}
