using System.Diagnostics;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

/// <summary>Cheap guards on the caches and on work that runs per list: generous limits, so they only fail on a real regression.</summary>
public class PerformanceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static List<Track> Many(int n) => Enumerable.Range(0, n).Select(i => new Track
    {
        Id = $@"C:\music\a{i % 500}\song{i}.mp3", Title = $"Song {i}", Artist = $"Artist {i % 300}", Album = $"Album {i % 500}",
        Genre = "Rock", Duration = TimeSpan.FromSeconds(180), Source = TrackSource.Local, PlaybackUri = $@"C:\music\a{i % 500}\song{i}.mp3",
    }).ToList();

    [Fact]
    public void SizedLru_EvictsOldestBySize_AndKeepsRecentlyUsed()
    {
        var lru = new SizedLru<string>(100);
        lru.Put("a", "A", 40);
        lru.Put("b", "B", 40);
        Assert.True(lru.TryGet("a", out _)); // a is now the newest
        lru.Put("c", "C", 40); // over 100: b goes
        Assert.False(lru.TryGet("b", out _));
        Assert.True(lru.TryGet("a", out _) && lru.TryGet("c", out _));
        Assert.True(lru.Size <= 100);
        lru.Put("a", "A2", 10); // replacing frees the old size
        Assert.Equal(50, lru.Size);

        var sw = Stopwatch.StartNew();
        var big = new SizedLru<string>(1_000_000);
        for (var i = 0; i < 100_000; i++)
        {
            big.Put("k" + (i % 5000), "v", 100);
            big.TryGet("k" + (i % 4000), out _);
        }
        Assert.True(sw.ElapsedMilliseconds < 1500, $"100k cache operations took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void DiskCoverCache_RoundTrips_AndPrunesOldestFirst()
    {
        var cache = new DiskCoverCache(_dir, 3000);
        Assert.Null(cache.Read("none"));
        for (var i = 0; i < 5; i++)
        {
            cache.Write("k" + i, new byte[1000]);
            File.SetLastWriteTimeUtc(Directory.GetFiles(_dir, "*.img").OrderByDescending(f => File.GetCreationTimeUtc(f)).First(), DateTime.UtcNow.AddMinutes(-10 + i));
        }
        Assert.Equal(1000, cache.Read("k4")!.Length);
        cache.Prune(); // 5000 bytes over a 3000 limit: down to under 2400
        Assert.True(Directory.GetFiles(_dir, "*.img").Sum(f => new FileInfo(f).Length) <= 2400);
        Assert.NotNull(cache.Read("k4")); // the newest survives
    }

    [Fact]
    public void LocalLibraryCache_LoadsTenThousandSongsQuickly_AndRoundTripsGain()
    {
        var songs = Many(10_000);
        var path = Path.Combine(_dir, "lib.json");
        LocalLibraryCache.Save(path, songs.Append(new Track
        {
            Id = "g", Title = "g", Source = TrackSource.Local, PlaybackUri = "g", Gain = new ReplayGainInfo(-5, -4, 0.9, 0.95),
        }));
        var sw = Stopwatch.StartNew();
        var loaded = LocalLibraryCache.Load(path);
        sw.Stop();
        Assert.Equal(10_001, loaded.Count);
        Assert.Equal(-5, loaded[^1].Gain!.TrackGain);
        Assert.Equal(TrackSource.Local, loaded[0].Source);
        Assert.True(sw.ElapsedMilliseconds < 8000, $"loading 10,000 cached songs took {sw.ElapsedMilliseconds} ms");
        Assert.Empty(LocalLibraryCache.Load(Path.Combine(_dir, "missing.json")));
    }

    [Fact]
    public async Task LocalSearchAndAlbums_OverTwentyThousandSongs_StayFast()
    {
        var service = new LibraryService { Timeout = TimeSpan.FromSeconds(2) };
        service.SetLocal(Many(20_000));
        var sw = Stopwatch.StartNew();
        var r = await service.SearchAsync("song 1999");
        var albums = await service.AlbumsAsync();
        var artists = await service.ArtistsAsync();
        sw.Stop();
        Assert.NotEmpty(r.Tracks);
        Assert.Equal(1500, albums.Groups.Count); // 300 artists x 500 album names meet in 1,500 pairs
        Assert.Equal(300, artists.Groups.Count);
        Assert.True(sw.ElapsedMilliseconds < 8000, $"search + albums + artists over 20,000 songs took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void TrackRowText_IsBuiltOnce()
    {
        var t = Many(1)[0];
        Assert.Same(t.Description, t.Description);
        Assert.Same(t.Subtitle, t.Subtitle);
        Assert.Same(t.DurationText, t.DurationText);
        var before = t.Description;
        t.Starred = true;
        Assert.NotSame(before, t.Description);
        Assert.Contains("favorite", t.Description);
    }
}
