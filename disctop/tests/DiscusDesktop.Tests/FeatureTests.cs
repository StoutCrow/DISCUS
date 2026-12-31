using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

/// <summary>Pure logic of the round-2 features: lyrics, ReplayGain, crossfade, sleep timer, scrobbling, playlists, radio, preloading.</summary>
public class FeatureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static Track T(string id, string? album = "A", string? artist = "X", double seconds = 200, TrackSource source = TrackSource.Server,
        ReplayGainInfo? gain = null) => new()
    {
        Id = id, Title = id, Album = album, Artist = artist, Duration = TimeSpan.FromSeconds(seconds), Source = source, PlaybackUri = "uri:" + id, Gain = gain,
    };

    // ---- LRC ----

    [Fact]
    public void Lrc_ParsesStampsFractionsAndMultipleStampsPerLine()
    {
        var l = LrcParser.Parse("[ar:Someone]\n[00:12.50]second\n[00:01.5][00:30]chorus\n[01:02.123]last\n[00:05]five\nno stamp")!;
        Assert.True(l.Synced);
        Assert.Equal(
            ["chorus", "five", "second", "chorus", "last"],
            l.Lines.Select(x => x.Text));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), l.Lines[0].Time);
        Assert.Equal(TimeSpan.FromSeconds(5), l.Lines[1].Time);
        Assert.Equal(TimeSpan.FromMilliseconds(62123), l.Lines[4].Time);
    }

    [Fact]
    public void Lrc_AppliesOffset_AndDropsEnhancedWordTags()
    {
        var l = LrcParser.Parse("[offset:+500]\n[00:10.00]<00:10.00>Hello <00:10.40>world\n[00:00.20]early")!;
        Assert.Equal("Hello world", l.Lines[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(9500), l.Lines[1].Time); // positive offset: sooner
        Assert.Equal(TimeSpan.Zero, l.Lines[0].Time); // never below zero
        var later = LrcParser.Parse("[offset:-1000]\n[00:10.00]x")!;
        Assert.Equal(TimeSpan.FromSeconds(11), later.Lines[0].Time);
    }

    [Fact]
    public void Lrc_TextWithoutStamps_IsPlain_AndEmptyIsNull()
    {
        var plain = LrcParser.Parse("[ti:Song]\nFirst line\nSecond line\n\n")!;
        Assert.False(plain.Synced);
        Assert.Equal(["First line", "Second line"], plain.Lines.Select(x => x.Text));
        Assert.Null(plain.Lines[0].Time);
        Assert.Null(LrcParser.Parse("  \n "));
        Assert.Null(LrcParser.Parse(null));
    }

    [Fact]
    public void LyricLookup_FindsTheLineBeingSung()
    {
        var l = LrcParser.Parse("[00:02.00]a\n[00:04.00]b\n[00:06.00]c")!;
        Assert.Equal(-1, LyricLookup.IndexAt(l.Lines, TimeSpan.FromSeconds(1)));
        Assert.Equal(0, LyricLookup.IndexAt(l.Lines, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, LyricLookup.IndexAt(l.Lines, TimeSpan.FromSeconds(3.9)));
        Assert.Equal(1, LyricLookup.IndexAt(l.Lines, TimeSpan.FromSeconds(4)));
        Assert.Equal(2, LyricLookup.IndexAt(l.Lines, TimeSpan.FromMinutes(5)));
        Assert.Equal(-1, LyricLookup.IndexAt(Lyrics.FromPlain("x\ny")!.Lines, TimeSpan.FromSeconds(5)));
        Assert.Equal(-1, LyricLookup.IndexAt([], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void LocalLyrics_ReadsASiblingLrcWithTheSameName()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "song.lrc"), "[00:01.00]hello");
        var l = LocalLyrics.Read(Path.Combine(_dir, "song.mp3"))!;
        Assert.True(l.Synced);
        Assert.Equal("hello", l.Lines[0].Text);
        Assert.Null(LocalLyrics.Read(Path.Combine(_dir, "other.mp3")));
    }

    // ---- ReplayGain ----

    [Fact]
    public async Task ChangingReplayGainMode_AppliesToTheTrackPlayingNow()
    {
        var player = new PlaybackTests.FakePlayer();
        var c = new PlaybackController(player) { GainMode = ReplayGainMode.Off };
        await c.PlayFromAsync([T("a", "A1", gain: new ReplayGainInfo(-6, null, 0.5, null)), T("b", "B1")], 0);
        Assert.Empty(player.LiveGains);
        c.GainMode = ReplayGainMode.Track;
        Assert.Equal((float)Math.Pow(10, -6 / 20.0), player.LiveGains[^1], 4);
        c.GainMode = ReplayGainMode.Off;
        Assert.Equal(1f, player.LiveGains[^1]);
    }

    [Fact]
    public void ReplayGain_UsesTheChosenKind_AndFallsBackToTheOther()
    {
        var info = new ReplayGainInfo(-6, -3, null, null);
        Assert.Equal(Math.Pow(10, -6 / 20.0), ReplayGain.Multiplier(info, ReplayGainMode.Track), 6);
        Assert.Equal(Math.Pow(10, -3 / 20.0), ReplayGain.Multiplier(info, ReplayGainMode.Album), 6);
        Assert.Equal(Math.Pow(10, -6 / 20.0), ReplayGain.Multiplier(new ReplayGainInfo(-6, null, null, null), ReplayGainMode.Album), 6);
        Assert.Equal(1, ReplayGain.Multiplier(info, ReplayGainMode.Off));
        Assert.Equal(1, ReplayGain.Multiplier(null, ReplayGainMode.Track));
        Assert.Equal(1, ReplayGain.Multiplier(new ReplayGainInfo(null, null, 0.5, 0.5), ReplayGainMode.Track));
    }

    [Fact]
    public void ReplayGain_NeverClipsOnAKnownPeak_AndNeverBoostsAnUnknownOne()
    {
        // +6 dB would be 1.995x; a peak of 0.9 allows only 1/0.9
        Assert.Equal(1 / 0.9, ReplayGain.Multiplier(new ReplayGainInfo(6, null, 0.9, null), ReplayGainMode.Track), 6);
        Assert.Equal(1, ReplayGain.Multiplier(new ReplayGainInfo(6, null, null, null), ReplayGainMode.Track));
        Assert.True(ReplayGain.Multiplier(new ReplayGainInfo(-40, null, 1, null), ReplayGainMode.Track) >= Math.Pow(10, -20 / 20.0) - 1e-9); // clamped to -20 dB
        Assert.Equal(1, ReplayGain.Multiplier(new ReplayGainInfo(double.NaN, null, null, null), ReplayGainMode.Track));
        Assert.Equal(-6.54, ReplayGain.ParseDb("-6.54 dB"));
        Assert.Null(ReplayGain.ParseDb("loud"));
    }

    // ---- crossfade ----

    [Fact]
    public void Crossfade_OffNoNextOrSameAlbum_IsZero_ElseTheSetting()
    {
        var a1 = T("1", "Album A");
        Assert.Equal(TimeSpan.Zero, CrossfadePlan.Length(a1, T("2", "Other"), 0));
        Assert.Equal(TimeSpan.Zero, CrossfadePlan.Length(a1, null, 6));
        Assert.Equal(TimeSpan.Zero, CrossfadePlan.Length(a1, T("2", "album a"), 6)); // same album (names normalised)
        Assert.Equal(TimeSpan.FromSeconds(6), CrossfadePlan.Length(a1, T("2", "Other"), 6));
        Assert.Equal(TimeSpan.FromSeconds(12), CrossfadePlan.Length(a1, T("2", "Other"), 99));
        Assert.Equal(TimeSpan.FromSeconds(6), CrossfadePlan.Length(a1, T("2", "Other", seconds: 12), 10)); // half of the short track
        Assert.NotEqual(TimeSpan.Zero, CrossfadePlan.Length(T("1", null), T("2", null), 5)); // unknown albums are not "same"
        Assert.NotEqual(TimeSpan.Zero, CrossfadePlan.Length(a1, T("2", "Album A", artist: "Y"), 5)); // same title, other artist
    }

    // ---- sleep timer ----

    [Fact]
    public void SleepTimer_CountsDown_FadesInTheLastSeconds_AndStops()
    {
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var s = new SleepTimer();
        Assert.False(s.Active);
        Assert.False(s.Evaluate(t0, TimeSpan.Zero).Done);

        s.Start(TimeSpan.FromMinutes(15), t0);
        var early = s.Evaluate(t0.AddMinutes(1), TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromMinutes(14), early.Remaining);
        Assert.Equal(1, early.FadeLevel);
        Assert.False(early.Done);
        Assert.Equal("14:00", SleepTimer.Countdown(early.Remaining));

        var fading = s.Evaluate(t0.AddMinutes(15).AddSeconds(-5), TimeSpan.Zero);
        Assert.Equal(0.5, fading.FadeLevel, 3);
        Assert.False(fading.Done);
        var done = s.Evaluate(t0.AddMinutes(15), TimeSpan.Zero);
        Assert.True(done.Done);
        Assert.Equal(0, done.FadeLevel);

        s.Cancel();
        Assert.False(s.Active);
    }

    [Fact]
    public void SleepTimer_EndOfTrack_FollowsTheSong_AndNeverStopsItself()
    {
        var s = new SleepTimer();
        s.StartEndOfTrack();
        Assert.True(s.Active && s.EndOfTrack);
        var mid = s.Evaluate(DateTime.UtcNow, TimeSpan.FromSeconds(90));
        Assert.Equal(TimeSpan.FromSeconds(90), mid.Remaining);
        Assert.Equal(1, mid.FadeLevel);
        var last = s.Evaluate(DateTime.UtcNow, TimeSpan.FromSeconds(2));
        Assert.Equal(0.2, last.FadeLevel, 3);
        Assert.False(s.Evaluate(DateTime.UtcNow, TimeSpan.Zero).Done);
    }

    // ---- scrobbling ----

    [Theory]
    [InlineData(200, 99, false)]
    [InlineData(200, 100, true)]
    [InlineData(1200, 239, false)] // a 20-minute track counts at 4 minutes
    [InlineData(1200, 240, true)]
    [InlineData(0, 239, false)]    // unknown length: 4 minutes
    [InlineData(0, 240, true)]
    public void ScrobbleRules_HalfOrFourMinutes(int duration, int played, bool expected) =>
        Assert.Equal(expected, ScrobbleRules.ShouldSubmit(TimeSpan.FromSeconds(played), TimeSpan.FromSeconds(duration)));

    [Fact]
    public void ScrobbleTracker_CountsOnce_LocalTracksToo()
    {
        var tracker = new ScrobbleTracker(T("1", seconds: 100), DateTimeOffset.UtcNow);
        Assert.False(tracker.AddPlayed(TimeSpan.FromSeconds(30)));
        Assert.True(tracker.AddPlayed(TimeSpan.FromSeconds(20)));
        Assert.False(tracker.AddPlayed(TimeSpan.FromSeconds(60)));

        var local = new ScrobbleTracker(T("2", seconds: 10, source: TrackSource.Local), DateTimeOffset.UtcNow);
        Assert.True(local.AddPlayed(TimeSpan.FromMinutes(10))); // for the history; the Scrobbler never sends it
    }

    [Fact]
    public async Task Scrobbler_QueuesWhenOffline_RetriesLater_AndSkipsLocal()
    {
        var path = Path.Combine(_dir, "q.json");
        var sent = new List<string>();
        var online = false;
        var s = new Scrobbler(new ScrobbleQueue(path))
        {
            SendOverride = e =>
            {
                if (!online)
                    throw new HttpRequestException("offline");
                sent.Add(e.Id);
                return Task.CompletedTask;
            },
        };

        await s.SubmitAsync(T("a"), DateTimeOffset.UtcNow);
        await s.SubmitAsync(T("l", source: TrackSource.Local), DateTimeOffset.UtcNow);
        Assert.Equal(1, s.Pending);
        Assert.Equal(1, new ScrobbleQueue(path).Count); // survives a restart

        online = true;
        await s.SubmitAsync(T("b"), DateTimeOffset.UtcNow);
        Assert.Equal(["a", "b"], sent); // oldest first
        Assert.Equal(0, s.Pending);

        s.Enabled = false;
        await s.SubmitAsync(T("c"), DateTimeOffset.UtcNow);
        Assert.Equal(2, sent.Count);
    }

    // ---- equalizer presets, playlists, radio ----

    [Fact]
    public void EqPresets_AreTenBandsInRange_AndFindTheirName()
    {
        Assert.All(EqPresets.All.Values, g => Assert.True(g.Length == 10 && g.All(v => Math.Abs(v) <= EqPresets.MaxDb)));
        Assert.Equal("Rock", EqPresets.NameOf(EqPresets.All["Rock"]));
        Assert.Equal("Custom", EqPresets.NameOf([1, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void M3u_ResolvesRelativePaths_SkipsCommentsAndUrls()
    {
        var text = "#EXTM3U\n#EXTINF:1,x\nsong1.mp3\n..\\other\\song2.flac\nhttp://x/y.mp3\n\n" + Path.Combine(_dir, "abs.mp3");
        var paths = M3u.Parse(text, Path.Combine(_dir, "lists"));
        Assert.Equal(
            [Path.Combine(_dir, "lists", "song1.mp3"), Path.Combine(_dir, "other", "song2.flac"), Path.Combine(_dir, "abs.mp3")],
            paths);
    }

    // ---- gapless, crossfade and ReplayGain through the controller ----

    [Fact]
    public async Task Controller_PreloadsTheNextTrack_WithCrossfadeAndGain()
    {
        var player = new PlaybackTests.FakePlayer();
        var c = new PlaybackController(player) { CrossfadeSeconds = 5, GainMode = ReplayGainMode.Track };
        var a = T("a", "A1", gain: new ReplayGainInfo(-6, null, 0.5, null));
        var b = T("b", "B1", gain: new ReplayGainInfo(-3, null, 0.5, null));
        var d = T("d", "B1");
        await c.PlayFromAsync([a, b, d], 0);

        Assert.Equal((float)Math.Pow(10, -6 / 20.0), player.Gain, 4);
        var p = player.Preloads[^1];
        Assert.Equal(("uri:b", TimeSpan.FromSeconds(5)), (p.Uri, p.Fade));
        Assert.Equal((float)Math.Pow(10, -3 / 20.0), p.Gain, 4);

        c.NotifyAdvanced("uri:b"); // the engine moved on by itself
        Assert.Equal("b", c.Current!.Id);
        p = player.Preloads[^1];
        Assert.Equal(("uri:d", TimeSpan.Zero), (p.Uri, p.Fade)); // b and d share an album: gapless, no fade

        c.NotifyAdvanced("uri:b"); // stale: ignored
        Assert.Equal("b", c.Current!.Id);
        c.NotifyAdvanced("uri:d");
        Assert.Equal("d", c.Current!.Id);
        Assert.Null(player.Preloads[^1].Uri); // queue end: nothing to preload
    }

    [Fact]
    public async Task Controller_StopAfterCurrent_PreloadsNothing_AndStopsAtTheEnd()
    {
        var player = new PlaybackTests.FakePlayer();
        var c = new PlaybackController(player);
        await c.PlayFromAsync([T("a"), T("b")], 0);
        Assert.Equal("uri:b", player.Preloads[^1].Uri);

        c.StopAfterCurrent = true;
        Assert.Null(player.Preloads[^1].Uri);
        await c.NotifyEndedAsync();
        Assert.Equal(PlaybackState.Stopped, c.State);
        Assert.False(c.StopAfterCurrent);
        Assert.Equal("a", c.Current!.Id);
    }

    [Fact]
    public async Task Controller_PlaysFromTheResolvedUri_ForKeptOfflineCopies()
    {
        var player = new PlaybackTests.FakePlayer();
        var c = new PlaybackController(player) { ResolveUri = t => t.Id == "a" ? @"C:\kept\a.mp3" : t.PlaybackUri };
        await c.PlayFromAsync([T("a"), T("b")], 0);
        Assert.Contains(@"play C:\kept\a.mp3", player.Calls);
    }
}
