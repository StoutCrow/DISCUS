using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class DjSoundTests
{
    private const int Rate = 22050;

    /// <summary>A made-up band whose tempo and key are known: chords with overtones, a bass, a kick, a snare and a hi-hat.
    /// <paramref name="key"/> is 0 to 11 for C major up to B major, 12 to 23 for C minor up to B minor.</summary>
    internal static float[] Song(double bpm, int key, double seconds = 60, double lead = 0, double tail = 0, int seed = 1, int rate = Rate)
    {
        var rng = new Random(seed);
        var sound = new float[(int)((lead + seconds + tail) * rate)];
        var beat = 60 / bpm;
        var (root, minor) = (key % 12, key >= 12);
        // degrees in semitones, with the third of each chord
        (int Step, int Third)[][] major = [[(0, 4), (7, 4), (9, 3), (5, 4)], [(0, 4), (5, 4), (7, 4), (0, 4)], [(0, 4), (9, 3), (2, 3), (7, 4)]];
        (int Step, int Third)[][] minors = [[(0, 3), (8, 4), (3, 4), (10, 4)], [(0, 3), (5, 3), (7, 3), (0, 3)], [(0, 3), (10, 4), (8, 4), (7, 4)]];
        var chords = (minor ? minors : major)[rng.Next(3)];

        void Note(double at, double length, int midi, double level)
        {
            var hz = 440 * Math.Pow(2, (midi - 69) / 12.0);
            var from = (int)((lead + at) * rate);
            var count = (int)(length * rate);
            for (var i = 0; i < count && from + i < (int)((lead + seconds) * rate); i++)
            {
                var t = (double)i / rate;
                var shape = Math.Min(1, t / 0.01) * Math.Exp(-1.2 * t) * Math.Min(1, (length - t) / 0.02);
                double s = 0;
                for (var h = 1; h <= 5; h++)
                    s += Math.Sin(2 * Math.PI * hz * h * t) / (h * h);
                sound[from + i] += (float)(level * shape * s);
            }
        }

        void Hit(double at, double length, double level, Func<double, double> wave)
        {
            var from = (int)((lead + at) * rate);
            for (var i = 0; i < length * rate && from + i < (int)((lead + seconds) * rate); i++)
                sound[from + i] += (float)(level * Math.Exp(-6 * i / (length * rate)) * wave((double)i / rate));
        }

        for (var n = 0; n * beat < seconds; n++)
        {
            var at = n * beat;
            var (step, third) = chords[n / 4 % 4];
            if (n % 4 == 0)
                foreach (var tone in new[] { 0, third, 7 })
                    Note(at, 4 * beat, 60 + (root + step + tone) % 12, 0.12);
            Note(at, beat, 36 + (root + step) % 12, 0.2);
            Hit(at, 0.12, n % 2 == 0 ? 0.6 : 0.35, t => Math.Sin(2 * Math.PI * (50 + 60 * Math.Exp(-30 * t)) * t));
            if (n % 2 == 1)
                Hit(at, 0.15, 0.25, _ => rng.NextDouble() * 2 - 1);
            Hit(at, 0.04, 0.08, _ => rng.NextDouble() * 2 - 1);
            Hit(at + beat / 2, 0.04, 0.08, _ => rng.NextDouble() * 2 - 1);
        }
        return sound;
    }

    [Theory]
    [InlineData(84)]
    [InlineData(100.5)]
    [InlineData(121.3)]
    [InlineData(128)]
    [InlineData(140)]
    [InlineData(172)]
    public void Tempo_IsRightToATenthOfABeat(double bpm)
    {
        var heard = DjSound.Of(Song(bpm, 0), Rate)!;
        var octave = new[] { bpm / 2, bpm, bpm * 2 }.MinBy(b => Math.Abs(b - heard.Bpm));
        Assert.InRange(heard.Bpm, octave - 0.1, octave + 0.1);
        Assert.True(heard.HasBeat);
    }

    [Fact]
    public void Beats_AreWhereTheDrumsAre_AtBothEnds()
    {
        var bpm = 118.0;
        var heard = DjSound.Of(Song(bpm, 9, seconds: 90, lead: 1.5, tail: 2), Rate)!;
        var beat = 60 / bpm;
        double Off(double at) => Math.Abs((at - 1.5) / beat - Math.Round((at - 1.5) / beat)) * beat;
        Assert.InRange(Off(heard.InBeat), 0, 0.025);
        Assert.InRange(Off(heard.OutBeat), 0, 0.025);
        Assert.InRange(heard.InBeat, 1.4, 1.5 + beat);
        Assert.InRange(heard.Start, 1.2, 1.7);
        Assert.InRange(heard.End, 90, 92);
    }

    [Fact]
    public void Key_IsFoundForAll24()
    {
        var heard = Enumerable.Range(0, 24).AsParallel().AsOrdered().Select(key => DjSound.Of(Song(110, key, 20, seed: key), Rate)!.Key).ToList();
        // i VI III VII is also vi IV I V of the relative major: either answer is right, and the two mix alike
        bool Right(int h, int key) => h == key || (key >= 12 && new Random(key).Next(3) == 0 && h == (key + 3) % 12);
        var said = string.Join(", ", heard.Select((h, key) => (h, key)).Where(x => !Right(x.h, x.key))
            .Select(x => $"{DjSound.KeyName(x.key)} heard as {DjSound.KeyName(x.h)}"));
        Assert.True(said.Length == 0, said);
    }

    [Fact]
    public void Key_StandsWhenTheSongIsTunedDown()
    {
        // 30 cents flat, as an old record can be
        var song = Song(110, 7, 40, rate: (int)(Rate * Math.Pow(2, 30 / 1200.0)));
        Assert.Equal(7, DjSound.Of(song, Rate)!.Key);
    }

    [Fact]
    public void Noise_HasNoBeatAndNoKey()
    {
        var rng = new Random(3);
        var heard = DjSound.Of(Enumerable.Range(0, Rate * 40).Select(_ => (float)(rng.NextDouble() - 0.5) * 0.4f).ToArray(), Rate)!;
        Assert.False(heard.HasBeat);
        Assert.Equal(-1, heard.Key);
    }

    [Fact]
    public void Silence_AndStubs_AreNull()
    {
        Assert.Null(DjSound.Of(new float[Rate * 30], Rate));
        Assert.Null(DjSound.Of(Song(120, 0, 5), Rate));
    }

    [Fact]
    public void Energy_IsLowerForAQuietDroneThanForABand()
    {
        var drone = Enumerable.Range(0, Rate * 40).Select(i => (float)(0.05 * Math.Sin(2 * Math.PI * 220 * i / Rate))).ToArray();
        var calm = DjSound.Of(drone, Rate)!;
        var band = DjSound.Of(Song(128, 0), Rate)!;
        Assert.InRange(calm.Energy, 0, 0.35);
        Assert.True(band.Energy > calm.Energy + 0.2, $"{band.Energy} against {calm.Energy}");
    }

    [Theory]
    [InlineData(0, "C major")]
    [InlineData(10, "B\u266D major")]
    [InlineData(21, "A minor")]
    [InlineData(-1, "")]
    public void KeyNames(int key, string name) => Assert.Equal(name, DjSound.KeyName(key));

    [Theory]
    [InlineData(0, 0, KeyFit.Same)]
    [InlineData(0, 21, KeyFit.Close)] // C major and A minor
    [InlineData(0, 7, KeyFit.Close)] // up a fifth
    [InlineData(21, 14, KeyFit.Close)] // A minor and D minor
    [InlineData(0, 6, KeyFit.Clash)]
    [InlineData(0, 12, KeyFit.Clash)] // C major and C minor
    [InlineData(-1, 5, KeyFit.Unknown)]
    public void Keys_FitTheWayDjsMatchThem(int a, int b, KeyFit fit)
    {
        Assert.Equal(fit, DjSound.Fit(a, b));
        Assert.Equal(fit, DjSound.Fit(b, a));
    }
}
