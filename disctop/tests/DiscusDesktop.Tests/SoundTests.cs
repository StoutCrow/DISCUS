using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class SoundTests
{
    private const int Rate = 8000;

    private static float[] Tone(double hz, double level, double bpm = 0, int seconds = 20) =>
        Enumerable.Range(0, Rate * seconds).Select(i =>
        {
            var t = (double)i / Rate;
            var beat = bpm == 0 ? 1 : t * bpm / 60 % 1 < 0.1 ? 1 : 0.05;
            return (float)(level * beat * Math.Sin(2 * Math.PI * hz * t));
        }).ToArray();

    [Theory]
    [InlineData(75)]
    [InlineData(120)]
    [InlineData(150)]
    public void Tempo_OfAClickTrack(int bpm)
    {
        var sound = SoundTraits.Of(Tone(500, 0.8, bpm), Rate)!;
        var ratio = sound.Tempo / bpm;
        Assert.True(new[] { 0.5, 1, 2 }.Any(r => Math.Abs(ratio - r) < r * 0.03), $"got {sound.Tempo}");
    }

    [Fact]
    public void Loudness_Brightness_AndLikeness()
    {
        var soft = SoundTraits.Of(Tone(200, 0.05), Rate)!;
        var softToo = SoundTraits.Of(Tone(220, 0.06), Rate)!;
        var harsh = SoundTraits.Of(Tone(2500, 0.8, 140), Rate)!;
        Assert.True(harsh.Loudness > soft.Loudness);
        Assert.True(harsh.Brightness > soft.Brightness + 2);
        Assert.Equal(0, soft.Tempo);
        Assert.True(soft.LikenessTo(softToo) > 0.85);
        Assert.True(soft.LikenessTo(harsh) < 0.5);
        Assert.Null(SoundTraits.Of(new float[Rate * 10], Rate)); // silence
        Assert.Null(SoundTraits.Of(Tone(200, 0.5, seconds: 2), Rate)); // too short
    }

    [Fact]
    public void Mix_LetsSoundInOnlyWhereAGenreIsMissing()
    {
        var sound = SoundTraits.Of(Tone(200, 0.1), Rate)!;
        static Track T(string title, string? genre) => new()
        {
            Id = title, Title = title, Artist = title, Genre = genre, Source = TrackSource.Server, PlaybackUri = title,
        };
        var request = new MixRequest([T("seed", "Pop")]) { Sound = _ => sound, Count = 1 };
        var picks = SongMix.Build(request, [T("other genre", "Choral"), T("untagged", null)], new Random(1));
        Assert.Equal("untagged", Assert.Single(picks).Track.Title);
        Assert.Equal("Sounds alike", picks[0].Why);
        // another genre comes in only to fill out a short mix, after the rest
        var filled = SongMix.Build(request with { Count = 5 }, [T("other genre", "Choral"), T("untagged", null)], new Random(1));
        Assert.Equal(["untagged", "other genre"], filled.Select(p => p.Track.Title));
    }

    [Fact]
    public void Cache_MeasuresAgainWhatWasMeasuredBeforeAutoDj()
    {
        var dir = Directory.CreateTempSubdirectory("discus-sound-").FullName;
        try
        {
            var song = Path.Combine(dir, "a.mp3");
            File.WriteAllText(song, "one");
            var info = new FileInfo(song);
            File.WriteAllText(Path.Combine(dir, "sounds.json"), System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [song] = new { Size = info.Length, Modified = info.LastWriteTimeUtc.Ticks, Sound = new { Loudness = -10.0, Brightness = 9.0, Tempo = 118.0, Punch = 0.5 } },
            }));
            var cache = new SoundCache(Path.Combine(dir, "sounds.json"));
            Assert.Equal(118, cache.Get(song)!.Tempo); // mixes go on using it meanwhile
            Assert.False(cache.Has(song));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Cache_RemembersUntilTheFileChanges()
    {
        var dir = Directory.CreateTempSubdirectory("discus-sound-").FullName;
        try
        {
            var song = Path.Combine(dir, "a.mp3");
            File.WriteAllText(song, "one");
            var cache = new SoundCache(Path.Combine(dir, "sounds.json"));
            Assert.False(cache.Has(song));
            cache.Put(song, new SoundTraits(-10, 9, 120, 0.5));
            cache.Save();
            var again = new SoundCache(Path.Combine(dir, "sounds.json"));
            Assert.True(again.Has(song));
            Assert.Equal(120, again.Get(song)!.Tempo);
            Assert.Null(again.Dj(song));
            Assert.False(again.Unreadable(song));
            var dj = new DjSound(121.3, 4, 21, 0.6, 0.1, 180, 121.3, 0.2, 121.3, 179.5);
            again.Put(song, new SoundTraits(-10, 9, 120, 0.5), dj);
            again.Put(SoundCache.ServerKey("7"), null); // on the server only, and unreadable
            again.Save();
            again = new SoundCache(Path.Combine(dir, "sounds.json"));
            Assert.Equal(dj, again.Dj(song));
            Assert.True(again.Has(SoundCache.ServerKey("7")) && again.Unreadable(SoundCache.ServerKey("7")));
            Assert.False(again.Has(SoundCache.ServerKey("8")));
            File.WriteAllText(song, "changed");
            Assert.False(again.Has(song));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
