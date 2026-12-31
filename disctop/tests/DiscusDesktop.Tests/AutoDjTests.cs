using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class AutoDjTests
{
    private static Track T(string title, string? artist = null, int seconds = 200) => new()
    {
        Id = title, Title = title, Artist = artist ?? "by " + title, Source = TrackSource.Local, PlaybackUri = title,
        Duration = TimeSpan.FromSeconds(seconds),
    };

    private static DjSound S(double bpm, int key = 0, double energy = 0.5, double inBeat = 0.5, double outBeat = 195) =>
        new(bpm, 4, key, energy, 0.4, 195.2, bpm, inBeat, bpm, outBeat);

    private static List<DjPick> Run(AutoDj dj, Track from, Dictionary<Track, DjSound> sounds, int count) =>
        dj.Choose(from, sounds.Keys.Where(t => t != from).Select(t => new MixPick(t, "Also Pop")).ToList(), sounds.GetValueOrDefault, count).ToList();

    [Fact]
    public void Picks_TheSongThatFitsInTempoAndKey()
    {
        var from = T("from");
        var sounds = new Dictionary<Track, DjSound>
        {
            [from] = S(120), [T("other tempo")] = S(97), [T("other key")] = S(120, 6), [T("fits")] = S(121, 7), [T("neither")] = S(140, 1),
        };
        var pick = Run(new AutoDj(new Random(1)), from, sounds, 1).Single();
        Assert.Equal("fits", pick.Track.Title);
        Assert.Equal("Matching key \u00B7 1 BPM faster \u00B7 Also Pop", pick.Why);
    }

    [Fact]
    public void HalfTime_CountsAsTheSameTempo()
    {
        var from = T("from");
        var sounds = new Dictionary<Track, DjSound> { [from] = S(140), [T("half")] = S(70), [T("near")] = S(155) };
        var pick = Run(new AutoDj(new Random(1)), from, sounds, 1).Single();
        Assert.Equal("half", pick.Track.Title);
        Assert.StartsWith("Same key \u00B7 Same tempo", pick.Why);
    }

    [Theory]
    [InlineData(DjAim.CalmDown)]
    [InlineData(DjAim.Keep)]
    [InlineData(DjAim.BuildUp)]
    public void Aim_SteersTheMood(DjAim aim)
    {
        var from = T("from");
        var sounds = new Dictionary<Track, DjSound> { [from] = S(120) };
        for (var e = 0; e <= 20; e++)
            sounds[T($"e{e}")] = S(120, 0, e / 20.0);
        var moods = Run(new AutoDj(new Random(2)) { Aim = aim }, from, sounds, 6).Select(p => sounds[p.Track].Energy).ToList();
        var drift = moods.Skip(3).Average() - 0.5;
        if (aim == DjAim.Keep)
            Assert.InRange(drift, -0.13, 0.13);
        else
            Assert.True(aim == DjAim.BuildUp ? drift > 0.15 : drift < -0.15, $"{aim}: {drift}");
    }

    [Fact]
    public void AnArtist_IsNotPlayedTwiceRunning_WhereThereIsAChoice()
    {
        var from = T("from", "A");
        var sounds = new Dictionary<Track, DjSound> { [from] = S(120) };
        foreach (var n in Enumerable.Range(0, 4))
        {
            sounds[T("a" + n, "A")] = S(120);
            sounds[T("b" + n, "B" + n)] = S(122, 7);
        }
        var artists = new[] { "A" }.Concat(Run(new AutoDj(new Random(3)), from, sounds, 4).Select(p => p.Track.Artist!)).ToList();
        Assert.DoesNotContain(artists.Zip(artists.Skip(1)), x => x.First == x.Second);
    }

    [Fact]
    public void ASongNotMeasuredYet_ComesAfterOneThatFits_AndSaysSo()
    {
        var from = T("from");
        var (known, unknown) = (T("known"), T("unknown"));
        var pool = new[] { new MixPick(unknown, "Same artist"), new MixPick(known, "") };
        var sounds = new Dictionary<Track, DjSound> { [from] = S(120), [known] = S(120) };
        var picks = new AutoDj(new Random(1)).Choose(from, pool, sounds.GetValueOrDefault, 5);
        Assert.Equal([known, unknown], picks.Select(p => p.Track));
        Assert.Equal("Same key \u00B7 Same tempo", picks[0].Why);
        Assert.Equal("Tempo and key not known yet \u00B7 Same artist", picks[1].Why);
    }

    [Fact]
    public void YourOwnTransition_ComesFirst()
    {
        var from = T("from");
        var mine = T("mine");
        var sounds = new Dictionary<Track, DjSound> { [from] = S(120), [T("fits")] = S(120), [mine] = S(90, 6) };
        var dj = new AutoDj(new Random(1)) { Follower = t => t == from ? mine : null };
        var picks = Run(dj, from, sounds, 2);
        Assert.Equal("mine", picks[0].Track.Title);
        Assert.Equal("Your transition", picks[0].Why);
        Assert.Equal("fits", picks[1].Track.Title);
    }

    // ---- blends ----

    [Fact]
    public void Blend_PutsBeatOnBeat_AndMatchesTheTempo()
    {
        var (a, b) = (S(120, outBeat: 195), S(123, inBeat: 0.7));
        var blend = DjBlend.Plan(a, b, TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(200), 5);

        Assert.Equal(16, blend.Beats);
        Assert.Equal(1.025, blend.Cue.Speed, 4);
        Assert.Equal(0.7, blend.Cue.InAt.TotalSeconds, 3);
        Assert.Equal(16 * 60 / 123.0, blend.Fade.TotalSeconds, 3);
        // the first song leaves on one of its beats, and its part of the overlap ends before its sound does
        var beats = (195 - blend.Cue.OutAt.TotalSeconds) / 0.5;
        Assert.Equal(Math.Round(beats), beats, 3);
        Assert.InRange(blend.Cue.OutAt.TotalSeconds + blend.Fade.TotalSeconds * blend.Cue.Speed, 193, 195.2);
    }

    [Fact]
    public void Blend_OfHalfTime_KeepsBothTempos()
    {
        var blend = DjBlend.Plan(S(140), S(70), TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(200), 5);
        Assert.Equal(1, blend.Cue.Speed, 6);
        Assert.True(blend.Beats > 0);
        Assert.InRange(blend.Fade.TotalSeconds, 4, 12.5);
    }

    [Fact]
    public void Blend_WithoutMatchingTempos_IsAPlainFade()
    {
        var blend = DjBlend.Plan(S(120), S(98), TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(200), 0);
        Assert.Equal(0, blend.Beats);
        Assert.Equal(1, blend.Cue.Speed);
        Assert.InRange(blend.Fade.TotalSeconds, 2, 6);
        Assert.InRange(blend.Cue.OutAt.TotalSeconds + blend.Fade.TotalSeconds, 194, 195.3);
        Assert.Equal(0.4, blend.Cue.InAt.TotalSeconds, 3);
    }

    [Fact]
    public void Blend_WithAnUnmeasuredSong_UsesTheirLengths()
    {
        var blend = DjBlend.Plan(null, S(98), TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(200), 8);
        Assert.Equal(8, blend.Fade.TotalSeconds, 3);
        Assert.Equal(92, blend.Cue.OutAt.TotalSeconds, 3);
    }

    [Fact]
    public void Blend_NeverTakesMoreThanAQuarterOfAShortSong()
    {
        var shorty = new DjSound(120, 4, 0, 0.5, 0, 16, 120, 0, 120, 16);
        var blend = DjBlend.Plan(shorty, S(120), TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(200), 12);
        Assert.InRange(blend.Fade.TotalSeconds, 0, 4);
        Assert.True(blend.Cue.OutAt >= TimeSpan.FromSeconds(11));
    }

    [Fact]
    public void Empty_pool_and_duplicates_of_seed_are_handled_safely()
    {
        var from = T("from", "A");
        var other = T("other", "B");
        var dj = new AutoDj(new Random(1)) { Follower = t => t == from ? from : null };
        Assert.Empty(dj.Choose(from, [], _ => null, 5));
        Assert.Empty(dj.Choose(from, [new MixPick(other, "")], _ => null, 0));

        var picks = dj.Choose(from, [new MixPick(from, ""), new MixPick(other, ""), new MixPick(other, "")], _ => S(120), 5);
        Assert.Equal([other], picks.Select(p => p.Track));
    }

    [Fact]
    public void Empty_artist_does_not_evict_artist_cooldown()
    {
        var from = T("from", "A");
        var blank = T("blank", "");
        var a2 = T("a2", "A");
        var b = T("b", "B");
        var sounds = new Dictionary<Track, DjSound>
        {
            [from] = S(120),
            [blank] = S(120),
            [a2] = S(120),
            [b] = S(121, 7),
        };
        var dj = new AutoDj(new Random(4)) { Follower = t => t == from ? blank : null };
        var picks = dj.Choose(from, [new MixPick(a2, ""), new MixPick(b, "")], sounds.GetValueOrDefault, 2);
        Assert.Equal([blank, b], picks.Select(p => p.Track));
    }
}
