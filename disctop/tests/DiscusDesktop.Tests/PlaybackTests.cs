using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class PlaybackTests
{
    internal sealed class FakePlayer : IAudioPlayer
    {
        public List<string> Calls { get; } = [];
        public HashSet<string> Failing { get; } = [];
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(100);
        public float Volume { get; set; } = 1;

        public List<(string? Uri, float Gain, TimeSpan Fade)> Preloads { get; } = [];
        public float Gain { get; private set; } = 1;
        public float FadeLevel { get; set; } = 1;
#pragma warning disable CS0067
        public event Action<string>? Advanced;
        public event Action? Ended;
#pragma warning restore CS0067

        public List<Cue?> Cues { get; } = [];

        public Task PreloadAsync(string? uri, float gain, TimeSpan fade, Cue? cue = null)
        {
            Cues.Add(cue);
            Preloads.Add((uri, gain, fade));
            return Task.CompletedTask;
        }

        public List<float> LiveGains { get; } = [];

        public void SetCurrentGain(float gain) => LiveGains.Add(gain);

        public Task<bool> PlayAsync(string uri, float gain = 1f)
        {
            Gain = gain;
            if (Failing.Contains(uri))
                throw new InvalidOperationException("cannot decode " + uri);
            Calls.Add($"play {uri}");
            return Task.FromResult(true);
        }

        public void Pause() => Calls.Add("pause");
        public void Resume() => Calls.Add("resume");
        public void Stop() => Calls.Add("stop");
        public void Seek(TimeSpan position) { Calls.Add($"seek {position.TotalSeconds}"); Position = position; }
        public void Dispose() { }
    }

    private static Track MakeTrack(string uri, string? id = null) =>
        new() { Id = id ?? uri, Title = uri, Source = TrackSource.Server, PlaybackUri = uri };

    [Fact]
    public async Task Continue_TakesTheQueueInItsOwnOrder_EvenWithShuffleOn()
    {
        var controller = new PlaybackController(new FakePlayer()) { Shuffle = true };
        Track[] tracks = [MakeTrack("a"), MakeTrack("b"), MakeTrack("c"), MakeTrack("d")];

        await controller.ContinueAsync(tracks, 2, TimeSpan.FromSeconds(30));

        Assert.Equal(tracks, controller.Queue);
        Assert.Equal((2, PlaybackState.Playing), (controller.Index, controller.State));
    }

    [Fact]
    public async Task PlayPauseResumeStop_DrivesPlayerAndState()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        var track = MakeTrack("http://x/stream");

        await controller.PlayAsync(track);
        Assert.Equal(PlaybackState.Playing, controller.State);
        controller.Pause();
        Assert.Equal(PlaybackState.Paused, controller.State);
        await controller.PlayAsync(track);
        controller.Stop();

        Assert.Equal(["play http://x/stream", "pause", "resume", "stop"], player.Calls);
        Assert.Equal(PlaybackState.Stopped, controller.State);
    }

    [Fact]
    public void Pause_WhenStopped_DoesNothing()
    {
        var player = new FakePlayer();
        new PlaybackController(player).Pause();
        Assert.Empty(player.Calls);
    }

    [Fact]
    public async Task PlayNewTrack_WhilePaused_StartsItInsteadOfResuming()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        await controller.PlayAsync(MakeTrack("a"));
        controller.Pause();

        await controller.PlayAsync(MakeTrack("b"));

        Assert.Equal(["play a", "pause", "play b"], player.Calls);
        Assert.Equal("b", controller.Current!.Id);
        Assert.Equal(PlaybackState.Playing, controller.State);
    }

    [Fact]
    public async Task Play_SameTrackAsNewInstance_WhilePaused_Resumes()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        await controller.PlayAsync(MakeTrack("a", "id1"));
        controller.Pause();
        await controller.PlayAsync(MakeTrack("a", "id1"));
        Assert.Equal(["play a", "pause", "resume"], player.Calls);
    }

    [Fact]
    public async Task PlayFailure_WhilePaused_LeavesStoppedNotStuckPaused()
    {
        var player = new FakePlayer();
        player.Failing.Add("bad");
        var controller = new PlaybackController(player);
        await controller.PlayAsync(MakeTrack("a"));
        controller.Pause();

        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.PlayAsync(MakeTrack("bad")));

        Assert.Equal(PlaybackState.Stopped, controller.State);
    }

    [Fact]
    public async Task NotifyEnded_AutoAdvancesThroughQueue_ThenStops()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        await controller.PlayFromAsync([MakeTrack("a"), MakeTrack("b"), MakeTrack("c")], 0);

        await controller.NotifyEndedAsync();
        Assert.Equal("b", controller.Current!.Id);
        await controller.NotifyEndedAsync();
        Assert.Equal("c", controller.Current!.Id);
        await controller.NotifyEndedAsync();

        Assert.Equal(PlaybackState.Stopped, controller.State);
        Assert.Equal(["play a", "play b", "play c", "stop"], player.Calls);
    }

    [Fact]
    public async Task Next_SkipsLocalFilesThatFail_ButStopsAfterOneServerFailure()
    {
        var player = new FakePlayer();
        player.Failing.Add("b");
        var local = new Track { Id = "b", Title = "b", Source = TrackSource.Local, PlaybackUri = "b" };
        var controller = new PlaybackController(player);
        await controller.PlayFromAsync([MakeTrack("a"), local, MakeTrack("c")], 0);
        await controller.NextAsync();
        Assert.Equal("c", controller.Current!.Id);
        Assert.Equal(PlaybackState.Playing, controller.State);

        player.Failing.Add("y");
        await controller.PlayFromAsync([MakeTrack("x"), MakeTrack("y"), MakeTrack("z")], 0);
        await controller.NextAsync();
        Assert.Equal(PlaybackState.Stopped, controller.State);
        Assert.Contains("cannot decode y", controller.LastError);
        Assert.DoesNotContain("play z", player.Calls);
    }

    [Fact]
    public async Task LaterPlay_ReplacesAnOpenStillInProgress()
    {
        var player = new SlowPlayer();
        var controller = new PlaybackController(player);
        var first = controller.PlayFromAsync([MakeTrack("a"), MakeTrack("b")], 0);
        Assert.True(controller.Opening);
        var second = controller.PlayAtAsync(1);
        player.Release("a", fail: true); // the replaced open fails: no error any more
        player.Release("b");
        await first;
        await second;
        Assert.Equal("b", controller.Current!.Id);
        Assert.Equal(PlaybackState.Playing, controller.State);
        Assert.Null(controller.LastError);
        Assert.False(controller.Opening);
    }

    private sealed class SlowPlayer : IAudioPlayer
    {
        private readonly Dictionary<string, TaskCompletionSource<bool>> _pending = [];
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.Zero;
        public float Volume { get; set; }

        public float FadeLevel { get; set; } = 1;
#pragma warning disable CS0067
        public event Action<string>? Advanced;
        public event Action? Ended;
#pragma warning restore CS0067
        public Task PreloadAsync(string? uri, float gain, TimeSpan fade, Cue? cue = null) => Task.CompletedTask;

        public void SetCurrentGain(float gain)
        {
        }
        public Task<bool> PlayAsync(string uri, float gain = 1f) => (_pending[uri] = new TaskCompletionSource<bool>()).Task;

        public void Release(string uri, bool fail = false)
        {
            if (fail)
                _pending[uri].SetException(new InvalidOperationException("network"));
            else
                _pending[uri].SetResult(true);
        }

        public void Pause() { }
        public void Resume() { }
        public void Stop() { }
        public void Seek(TimeSpan position) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task ClearQueue_WhileASongIsOpening_KeepsThatSong()
    {
        var player = new SlowPlayer();
        var controller = new PlaybackController(player);
        var play = controller.PlayFromAsync([MakeTrack("a"), MakeTrack("b")], 0);
        controller.ClearQueue();
        player.Release("a");
        await play;
        Assert.Equal("a", controller.Current?.Id); // else it plays with nothing shown as playing
        Assert.Single(controller.Queue);
    }

    [Fact]
    public async Task Previous_RestartsAfter3Seconds_OtherwiseGoesBack()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        await controller.PlayFromAsync([MakeTrack("a"), MakeTrack("b")], 1);

        player.Position = TimeSpan.FromSeconds(10);
        await controller.PreviousAsync();
        Assert.Equal("b", controller.Current!.Id);
        Assert.Contains("seek 0", player.Calls);

        player.Position = TimeSpan.FromSeconds(1);
        await controller.PreviousAsync();
        Assert.Equal("a", controller.Current!.Id);
    }

    [Fact]
    public async Task Seek_And_Volume_ReachPlayer_AndAreClamped()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        controller.Seek(TimeSpan.FromSeconds(5)); // stopped: ignored
        Assert.Empty(player.Calls);

        await controller.PlayAsync(MakeTrack("a"));
        controller.Seek(TimeSpan.FromSeconds(30));
        controller.Volume = 3;

        Assert.Equal(TimeSpan.FromSeconds(30), controller.Position);
        Assert.Equal(1f, player.Volume);
        controller.Volume = -1;
        Assert.Equal(0f, player.Volume);
    }

    [Fact]
    public async Task Queue_Enqueue_AndClearKeepsCurrent()
    {
        var player = new FakePlayer();
        var controller = new PlaybackController(player);
        await controller.PlayFromAsync([MakeTrack("a"), MakeTrack("b")], 1);
        controller.Enqueue(MakeTrack("c"));
        Assert.Equal(3, controller.Queue.Count);

        controller.ClearQueue();

        Assert.Equal(["b"], controller.Queue.Select(t => t.Id));
        Assert.Equal(0, controller.Index);
        controller.Stop();
        controller.ClearQueue();
        Assert.Empty(controller.Queue);
    }

    [Fact]
    public async Task ShuffleAndUnshuffle_WithTaste_RestoresOriginalOrderAndCurrentIndex()
    {
        var player = new FakePlayer();
        var tracks = new[] { "a", "b", "c", "d", "e" }.Select(id => MakeTrack(id)).ToArray();
        var controller = new PlaybackController(player, new Random(42))
        {
            Taste = () => t => t.Id == "e" ? LibraryService.Hearted : t.Id == "b" ? LibraryService.Never : LibraryService.Plain,
        };
        await controller.PlayFromAsync(tracks, 0); // a

        controller.Shuffle = true;
        Assert.Equal("a", controller.Current!.Id);
        Assert.Equal("b", controller.Queue[^1].Id);

        controller.Shuffle = false;
        Assert.Equal(tracks.Select(t => t.Id), controller.Queue.Select(t => t.Id));
        Assert.Equal(0, controller.Index);
        Assert.Equal("a", controller.Current!.Id);
    }

    [Fact]
    public async Task Shuffle_AvoidsBackToBackRepeatsOnSmallQueueWithDuplicates()
    {
        var a = MakeTrack("a");
        var b = MakeTrack("b");
        var c = MakeTrack("c");
        for (var seed = 0; seed < 40; seed++)
        {
            var controller = new PlaybackController(new FakePlayer(), new Random(seed)) { Shuffle = true };
            await controller.PlayFromAsync([a, b, a, c], 0);
            for (var i = 1; i < controller.Queue.Count; i++)
                Assert.False(PlaybackController.Same(controller.Queue[i], controller.Queue[i - 1]));
        }
    }

    [Fact]
    public void Shuffle_WhenStopped_PairsAlwaysFollowerEvenAtFirstSlot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "discus-pb-pair-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TransitionStore(Path.Combine(dir, "transitions.json"));
            var a = MakeTrack("a");
            var b = MakeTrack("b");
            var c = MakeTrack("c");
            store.Put(new Transition(QueueStore.Entry.From(a), QueueStore.Entry.From(b), 10, 2, 3, true));
            var controller = new PlaybackController(new FakePlayer(), new Random(1)) { Transitions = store };
            controller.Load([c, b, a], 0, TimeSpan.Zero);

            controller.Shuffle = true;
            var ids = controller.Queue.Select(t => t.Id).ToList();
            Assert.Equal(ids.IndexOf("a") + 1, ids.IndexOf("b"));

            controller.Shuffle = false;
            Assert.Equal(["c", "b", "a"], controller.Queue.Select(t => t.Id));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
