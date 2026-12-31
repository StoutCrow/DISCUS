using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class MusicVideosTests : IDisposable
{
    private readonly string _dir;

    public MusicVideosTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "discus-music-videos-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static Track MakeTrack(string title, TrackSource source, string? artist = null, string? album = null) => new()
    {
        Id = source + title,
        Title = title,
        Artist = artist,
        Album = album,
        Source = source,
        PlaybackUri = source == TrackSource.Local ? @"C:\Music\song.flac" : "https://server/stream/1",
    };

    [Fact]
    public void SongKey_MatchesAcrossLocalAndServerCopies()
    {
        var server = MakeTrack("Mock Song One", TrackSource.Server, "The Beatles", "Abbey Road");
        var local = MakeTrack("mock song one!", TrackSource.Local, "the beatles", "abbey-road");

        Assert.Equal(MusicVideosStore.SongKey(server), MusicVideosStore.SongKey(local));
        Assert.Equal("thebeatles|abbeyroad|mocksongone", MusicVideosStore.SongKey(server));
    }

    [Fact]
    public void SongKey_FallsBackToArtistAndTitleWhenAlbumMissingOrUnknown()
    {
        var noAlbum = MakeTrack("Single Track", TrackSource.Local, "Artist Name", null);
        var unknownAlbum = MakeTrack("single track", TrackSource.Server, "artist name", "[Unknown Album]");

        Assert.Equal(MusicVideosStore.SongKey(noAlbum), MusicVideosStore.SongKey(unknownAlbum));
        Assert.Equal("artistname|singletrack", MusicVideosStore.SongKey(noAlbum));
    }

    [Fact]
    public void ResolvePlayable_LocalAlwaysPlaysFirstWhenPresent()
    {
        var store = new MusicVideosStore(_dir);
        var key = MusicVideosStore.SongKey("Artist", "Album", "Song");
        store.Set(new MusicVideoLink(key, @"C:\Videos\clip.mp4", "https://jellyfin.local/Videos/1/stream", VideoSourceMode.Both, "Official Video", 100));

        var resolved = store.ResolvePlayable(key, localExists: path => path == @"C:\Videos\clip.mp4");

        Assert.NotNull(resolved);
        Assert.True(resolved.IsLocal);
        Assert.Equal(@"C:\Videos\clip.mp4", resolved.Source);
    }

    [Fact]
    public void ResolvePlayable_FallsBackToServerWhenLocalMissingInBothMode()
    {
        var store = new MusicVideosStore(_dir);
        var key = MusicVideosStore.SongKey("Artist", "Album", "Song");
        store.Set(new MusicVideoLink(key, @"C:\Videos\missing.mp4", "https://jellyfin.local/Videos/1/stream", VideoSourceMode.Both, null, 100));

        var resolved = store.ResolvePlayable(key, localExists: _ => false);

        Assert.NotNull(resolved);
        Assert.False(resolved.IsLocal);
        Assert.Equal("https://jellyfin.local/Videos/1/stream", resolved.Source);
    }

    [Fact]
    public void ResolvePlayable_RespectsServerAndLocalOnlyModes()
    {
        var store = new MusicVideosStore(_dir);
        var key = MusicVideosStore.SongKey("Artist", "Album", "Song");

        store.Set(new MusicVideoLink(key, @"C:\Videos\clip.mp4", "https://jellyfin.local/Videos/1/stream", VideoSourceMode.Server, null, 100));
        var serverOnly = store.ResolvePlayable(key, localExists: _ => true);
        Assert.NotNull(serverOnly);
        Assert.False(serverOnly.IsLocal);

        store.Set(new MusicVideoLink(key, @"C:\Videos\missing.mp4", "https://jellyfin.local/Videos/1/stream", VideoSourceMode.Local, null, 200));
        var localOnlyMissing = store.ResolvePlayable(key, localExists: _ => false);
        Assert.Null(localOnlyMissing);
    }

    [Fact]
    public void Store_PersistsAndReloadsFromMusicVideosJson()
    {
        var song = MakeTrack("Track One", TrackSource.Server, "Artist", "Album");
        var key = MusicVideosStore.SongKey(song);

        var writer = new MusicVideosStore(_dir);
        writer.Set(new MusicVideoLink(key, @"C:\Videos\one.mkv", "https://jellyfin.local/v/1", VideoSourceMode.Both, "Live Version", 123456));

        Assert.True(File.Exists(Path.Combine(_dir, "music-videos.json")));

        var reader = new MusicVideosStore(_dir);
        var loaded = reader.Get(song);
        Assert.NotNull(loaded);
        Assert.Equal(key, loaded.SongKey);
        Assert.Equal(@"C:\Videos\one.mkv", loaded.LocalPath);
        Assert.Equal("https://jellyfin.local/v/1", loaded.ServerUrl);
        Assert.Equal(VideoSourceMode.Both, loaded.Mode);
        Assert.Equal("Live Version", loaded.Title);
        Assert.Equal(123456, loaded.ChangedAt);

        Assert.True(reader.Remove(song));
        var afterRemove = new MusicVideosStore(_dir);
        Assert.Null(afterRemove.Get(song));
    }

    [Fact]
    public void Store_SupportsMultipleCutsAndLegacyJsonBackwardCompatibility()
    {
        var key = MusicVideosStore.SongKey("Artist", "Album", "Song");
        var legacyJson = """
            [
              {
                "songKey": "artist|album|song",
                "localPath": "C:\\Videos\\legacy.mp4",
                "serverUrl": "https://server/v/legacy",
                "mode": "Both",
                "title": "Original Video",
                "changedAt": 42
              }
            ]
            """;
        File.WriteAllText(Path.Combine(_dir, "music-videos.json"), legacyJson);

        var store = new MusicVideosStore(_dir);
        var legacyCuts = store.GetCuts(key);
        Assert.Single(legacyCuts);
        Assert.Equal("Original Video", legacyCuts[0].Name);

        store.SetCut(key, new MusicVideoCut("cut2", "Director's Cut", @"C:\Videos\dir.mp4", null, VideoSourceMode.Local, 100));
        var reloaded = new MusicVideosStore(_dir);
        var cuts = reloaded.GetCuts(key);
        Assert.Equal(2, cuts.Count);

        var resolvedCut2 = reloaded.ResolvePlayable(key, "cut2", localExists: p => p == @"C:\Videos\dir.mp4");
        Assert.NotNull(resolvedCut2);
        Assert.True(resolvedCut2.IsLocal);
        Assert.Equal(@"C:\Videos\dir.mp4", resolvedCut2.Source);

        Assert.True(reloaded.RemoveCut(key, "cut2"));
        Assert.Single(reloaded.GetCuts(key));
    }
}
