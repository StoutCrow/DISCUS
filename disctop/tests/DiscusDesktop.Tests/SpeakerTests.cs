using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;
using PlaybackState = NAudio.Wave.PlaybackState;

namespace DiscusDesktop.Tests;

/// <summary>Speakers coming and going, with pretend outputs: nothing here makes a sound.</summary>
public class SpeakerTests
{
    private static readonly AudioOutput Laptop = new("laptop", "Laptop"), Blue = new("blue", "Bluetooth speaker");

    [Theory]
    // nothing chosen: follow Windows
    [InlineData(true, "blue", null, "laptop", "blue", false)]
    // the speaker in use disconnects
    [InlineData(false, "laptop", null, "blue", "laptop", true)]
    [InlineData(false, "laptop", "blue", "blue", "laptop", true)]
    // the chosen speaker comes back
    [InlineData(true, "laptop", "blue", "laptop", "blue", false)]
    // a chosen speaker stays when Windows' default changes
    [InlineData(true, "laptop", "blue", "blue", "blue", false)]
    public void Plan_PicksTheSpeaker_AndSaysWhenTheOneInUseWasLost(bool blueThere, string main, string? chosen, string current,
        string expected, bool lost)
    {
        var present = blueThere ? new[] { Laptop, Blue } : new[] { Laptop };
        Assert.Equal(new OutputPlan(expected, lost), AudioOutputs.Plan(present, main, chosen, current));
    }

    private sealed class Pretend : IWavePlayer
    {
        public string? Id;
        public IWaveProvider? Source;
        public PlaybackState PlaybackState { get; private set; }
        public bool Disposed;
        public float Level;
        public float Volume { get; set; }
        public WaveFormat OutputWaveFormat => Source!.WaveFormat;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public void Init(IWaveProvider source) => Source = source;
        public void Play() => PlaybackState = PlaybackState.Playing;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Stop() => PlaybackState = PlaybackState.Stopped;
        public void Dispose() => Disposed = true;
        public void Fail() => PlaybackStopped?.Invoke(this, new StoppedEventArgs(new InvalidOperationException("gone")));
    }

    private static (NAudioPlayer Player, List<Pretend> Opened) Make()
    {
        var opened = new List<Pretend>();
        var player = new NAudioPlayer();
        player.OpenOutput = id =>
        {
            var p = new Pretend { Id = id };
            opened.Add(p);
            return new SoundOutput(p, v => p.Level = v);
        };
        player.UseDevice("laptop", 0.5f);
        return (player, opened);
    }

    private static string Tone() => Path.Combine(AppContext.BaseDirectory, "Assets", "tone.opus");

    private static void Listen(Pretend output)
    {
        var quarterSecond = new byte[output.Source!.WaveFormat.AverageBytesPerSecond / 4];
        output.Source.Read(quarterSecond, 0, quarterSecond.Length);
    }

    [Fact]
    public async Task Switching_KeepsThePlace_AndCarriesOnPlaying()
    {
        var (player, opened) = Make();
        using var _ = player;
        await player.PlayAsync(Tone());
        Listen(opened[0]);
        var at = player.Position;

        player.UseDevice("blue", 0.3f);

        Assert.True(opened[0].Disposed);
        Assert.Equal(("blue", PlaybackState.Playing, 0.3f), (opened[1].Id, opened[1].PlaybackState, opened[1].Level));
        Assert.Equal(at, player.Position);
        Assert.True(at > TimeSpan.Zero);
        Assert.Equal(0.5f, opened[0].Level); // the new volume never reached the old speaker
    }

    [Fact]
    public async Task SwitchingWhilePaused_StaysSilent_UntilResume()
    {
        var (player, opened) = Make();
        using var _ = player;
        await player.PlayAsync(Tone());
        player.Pause();

        player.UseDevice("blue", 0.5f);
        Assert.Equal(PlaybackState.Stopped, opened[1].PlaybackState);

        player.Resume();
        Assert.Equal(PlaybackState.Playing, opened[1].PlaybackState);
    }

    [Fact]
    public async Task AFailedOutput_SaysSo_WithoutEndingTheSong_AndResumeOpensItAgain()
    {
        var (player, opened) = Make();
        using var _ = player;
        int lost = 0, ended = 0;
        player.OutputLost += () => lost++;
        player.Ended += () => ended++;
        await player.PlayAsync(Tone());
        Listen(opened[0]);
        var at = player.Position;

        opened[0].Fail();
        Assert.Equal((1, 0, true), (lost, ended, opened[0].Disposed));
        Assert.Equal(at, player.Position);

        player.Resume();
        Assert.Equal(PlaybackState.Playing, opened[1].PlaybackState);
    }

    [Fact]
    public void SpeakerSounds_AreSaved_AndKeptInRange()
    {
        var path = Path.Combine(Path.GetTempPath(), $"discus-speakers-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings { OutputDevice = "blue" };
            settings.Speakers["blue"] = new SpeakerSound(7, true, [1, 2, 3]);
            settings.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal("blue", back.OutputDevice);
            Assert.Equal(new SpeakerSound(1, true, null), back.Speakers["blue"]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
