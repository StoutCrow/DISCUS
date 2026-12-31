using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class ModeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    [Fact]
    public void Settings_DefaultToSimple_WhenMissingOrCorrupt()
    {
        Assert.Equal(AppMode.Simple, AppSettings.Load(Path.Combine(_dir, "none.json")).Mode);

        Directory.CreateDirectory(_dir);
        var bad = Path.Combine(_dir, "bad.json");
        File.WriteAllText(bad, "{ not json");
        Assert.Equal(AppMode.Simple, AppSettings.Load(bad).Mode);

        var outOfRange = Path.Combine(_dir, "range.json");
        File.WriteAllText(outOfRange, "{\"Mode\":7}");
        Assert.Equal(AppMode.Simple, AppSettings.Load(outOfRange).Mode);
    }

    [Fact]
    public void Settings_ModePersists()
    {
        var path = Path.Combine(_dir, "sub", "settings.json");
        new AppSettings { Mode = AppMode.Complex }.Save(path);
        Assert.Equal(AppMode.Complex, AppSettings.Load(path).Mode);
    }

    [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string link, string file, nint attributes);

    [Fact]
    public void Settings_SaveReplacesTheFile_InsteadOfEmptyingIt()
    {
        var path = Path.Combine(_dir, "settings.json");
        new AppSettings { Mode = AppMode.Complex }.Save(path);
        var before = File.ReadAllText(path);
        var same = Path.Combine(_dir, "same-file.json"); // a second name for the file on disk
        Assert.True(CreateHardLinkW(same, path, 0));

        new AppSettings { Mode = AppMode.Simple }.Save(path);

        Assert.Equal(before, File.ReadAllText(same)); // a write in place would have changed this too
        Assert.Equal(AppMode.Simple, AppSettings.Load(path).Mode);
        Assert.Equal(["same-file.json", "settings.json"], Directory.GetFiles(_dir).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Profiles_SimpleIsTheWholePlayer_ComplexAddsLiveEffects()
    {
        var simple = ModeProfile.For(AppMode.Simple);
        var complex = ModeProfile.For(AppMode.Complex);

        Assert.False(simple.Effects);
        Assert.True(simple.Animations);
        Assert.False(simple.CoverColour);
        Assert.True(simple.ThumbPixels > 0);
        Assert.True(simple.CoverPixels >= 360);

        Assert.True(complex.Effects);
        Assert.True(complex.CoverColour);
        Assert.Equal(simple with { Mode = AppMode.Complex, CoverColour = true, Effects = true }, complex); // only cover colour and effects differ
    }

    [Fact]
    public void CoverPalette_FindsDistinctColours_MostCommonFirst()
    {
        // BGRA: mostly red, some blue, a little green, plus transparent pixels that must be ignored.
        var px = new List<byte>();
        void Add(byte r, byte g, byte b, int n) { for (var i = 0; i < n; i++) px.AddRange([b, g, r, 255]); }
        Add(210, 30, 30, 50);
        Add(30, 40, 200, 30);
        Add(40, 180, 60, 10);
        for (var i = 0; i < 20; i++) px.AddRange([0, 255, 0, 0]);

        var palette = CoverPalette.Extract(px.ToArray(), 3);
        Assert.Equal(3, palette.Length);
        Assert.True(palette[0].R > palette[0].B && palette[0].R > palette[0].G); // red first
        Assert.True(palette[1].B > palette[1].R);                                // then blue
        Assert.True(palette[2].G > palette[2].R && palette[2].G > palette[2].B); // then green
        Assert.True(CoverPalette.Distance(palette[0], palette[1]) >= 70);
    }

    [Fact]
    public void CoverPalette_FillsWithShades_WhenTheCoverHasOneColour_AndIsEmptyWithoutPixels()
    {
        byte[] grey = [128, 128, 128, 255, 128, 128, 128, 255];
        var palette = CoverPalette.Extract(grey, 4);
        Assert.Equal(4, palette.Length);
        Assert.Equal(4, palette.Distinct().Count());

        Assert.Empty(CoverPalette.Extract([]));
        Assert.Empty(CoverPalette.Extract([1, 2, 3, 0]));
    }

    [Fact]
    public void CoverColour_AveragesAndKeepsWhiteTextReadable()
    {
        byte[] white = [255, 255, 255, 255, 255, 255, 255, 255];
        var (r, g, b) = CoverColour.Accent(white)!.Value;
        Assert.True(0.2126 * r + 0.7152 * g + 0.0722 * b <= 111);

        byte[] black = [0, 0, 0, 255];
        var dark = CoverColour.Accent(black)!.Value;
        Assert.True(dark.R >= 40);

        byte[] red = [40, 60, 200, 255, 40, 60, 200, 255]; // BGRA
        var red1 = CoverColour.Accent(red)!.Value;
        Assert.True(red1.R > red1.G && red1.R > red1.B);

        Assert.Null(CoverColour.Accent([]));
        Assert.Null(CoverColour.Accent([1, 2, 3, 0])); // transparent
    }

    [Fact]
    public void ArtistIntentMode_DefaultsFalseAndRoundTrips()
    {
        var path = Path.Combine(_dir, "artist-intent.json");
        var fresh = new AppSettings();
        Assert.False(fresh.ArtistIntentMode);

        fresh.ArtistIntentMode = true;
        fresh.Save(path);
        Assert.True(AppSettings.Load(path).ArtistIntentMode);
    }

    [Fact]
    public async Task ArtistIntentMode_PreservesAlbumOrderAndUsesAlbumLoudness()
    {
        var player = new PlaybackTests.FakePlayer();
        var controller = new PlaybackController(player, new Random(42))
        {
            ArtistIntentMode = true,
            Shuffle = true,
            GainMode = ReplayGainMode.Off,
        };

        var albumTracks = Enumerable.Range(1, 5).Select(i => new Track
        {
            Id = $"t{i}",
            Title = $"Track {i}",
            Artist = "Artist",
            Album = "Classic Album",
            Source = TrackSource.Local,
            PlaybackUri = $@"C:\Music\t{i}.flac",
            Gain = new ReplayGainInfo(TrackGain: -2.0 * i, AlbumGain: -6.0, TrackPeak: 0.9, AlbumPeak: 0.95),
        }).ToList();

        await controller.PlayFromAsync(albumTracks, 0);

        Assert.Equal(["t1", "t2", "t3", "t4", "t5"], controller.Queue.Select(t => t.Id));
        var expectedAlbumGain = (float)Math.Pow(10, -6.0 / 20.0);
        Assert.Equal(expectedAlbumGain, player.Gain, 4);
    }

    [Fact]
    public void Customise_IncludesUltrasonic2009Accent()
    {
        Assert.Contains(Customise.Accents, a => a.Name == "Ultrasonic 2009" && Customise.ParseColour(a.Hex) is not null);
    }
}
