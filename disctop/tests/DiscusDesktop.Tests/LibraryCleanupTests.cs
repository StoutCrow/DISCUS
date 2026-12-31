using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class LibraryCleanupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>A silent mono WAV with tags. Seconds and rate set its length and bytes.</summary>
    private string Song(string name, string? title = "Song", string? artist = "Band", string? album = "Record", int seconds = 3, uint track = 0, int rate = 8000)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var w = new BinaryWriter(File.Create(path)))
        {
            var data = seconds * rate * 2;
            w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVEfmt "u8); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(data); w.Write(new byte[data]);
        }
        using var file = TagLib.File.Create(path);
        file.Tag.Title = title;
        file.Tag.Performers = artist is null ? [] : [artist];
        file.Tag.Album = album;
        file.Tag.Track = track;
        file.Save();
        return path;
    }

    private IReadOnlyList<CopyGroup> Copies(bool across = false) => LibraryCleanup.Copies(LibraryCleanup.Scan(_root), across);

    [Fact]
    public void SameSongTwice_IsAGroup_BestFirst()
    {
        var low = Song("a.wav");
        var high = Song("b.wav", rate: 16000);
        var group = Assert.Single(Copies());
        Assert.Equal([high, low], group.Files.Select(f => f.Path));
        Assert.StartsWith("Same artist, title, album", Assert.Single(group.Why));
    }

    [Fact]
    public void OtherVersions_AreNotCopies()
    {
        Song("plain.wav");
        Song("live.wav", "Song (Live)");
        Song("remix.wav", "Song (Remix)");
        Song("remaster.wav", album: "Record (Remastered)");
        Song("longer.wav", seconds: 9);
        Song("other-artist.wav", artist: "Another");
        Assert.Empty(Copies());
        Assert.Empty(Copies(across: true));
    }

    [Fact]
    public void AnotherAlbum_MatchesOnlyWhenAsked()
    {
        Song("a.wav");
        Song("b.wav", album: "Greatest Hits", rate: 16000);
        Assert.Empty(Copies());
        Assert.Contains("different album", Assert.Single(Assert.Single(Copies(across: true)).Why));
    }

    [Fact]
    public void DifferentTrackNumbers_SymbolTitles_AndNoArtist_DoNotMatch()
    {
        Song("1.wav", track: 1);
        Song("2.wav", track: 2, rate: 16000);
        Song("s1.wav", "???", album: "X");
        Song("s2.wav", "!!!", album: "X", rate: 16000);
        Song("n1.wav", artist: null, album: "Y");
        Song("n2.wav", artist: null, album: "Y", rate: 16000);
        Assert.Empty(Copies());
    }

    [Fact]
    public void IdenticalFiles_Match_AndOldVersionFoldersAreSkipped()
    {
        var a = Song("a.wav", artist: null);
        File.Copy(a, Path.Combine(_root, "b.wav"));
        Directory.CreateDirectory(Path.Combine(_root, ".stversions"));
        File.Copy(a, Path.Combine(_root, ".stversions", "a.wav"));
        var group = Assert.Single(Copies());
        Assert.Equal(2, group.Files.Count);
        Assert.Equal("Exactly the same file", group.Why[0]);
    }

    [Fact]
    public void MissingInfo_IsReadFromTheTagsThemselves()
    {
        Song("untagged.wav", title: null, artist: null, album: null);
        Assert.Equal(["title", "artist", "album", "cover"], Assert.Single(LibraryCleanup.Scan(_root)).Missing);
    }

    [Fact]
    public void Remove_KeepsOneCopy_AndSkipsChangedFiles()
    {
        var low = Song("a.wav");
        var high = Song("b.wav", rate: 16000);
        var lyrics = Path.Combine(_root, "a.lrc");
        File.WriteAllText(lyrics, "[00:01.00]x");
        var groups = Copies();
        var recycled = new List<string>();
        void Recycle(string p) { recycled.Add(p); File.Delete(p); }

        Assert.Throws<InvalidOperationException>(() => LibraryCleanup.Remove(_root, groups, new HashSet<string> { low, high }, Recycle));
        Assert.Empty(recycled);

        File.SetLastWriteTimeUtc(low, DateTime.UtcNow.AddMinutes(1));
        Assert.NotNull(Assert.Single(LibraryCleanup.Remove(_root, groups, new HashSet<string> { low }, Recycle)).Error);
        Assert.Empty(recycled);

        Assert.Null(Assert.Single(LibraryCleanup.Remove(_root, Copies(), new HashSet<string> { low }, Recycle)).Error);
        Assert.Equal([low], recycled);
        Assert.True(File.Exists(high));
        Assert.True(File.Exists(lyrics));
    }

    [Fact]
    public void Remove_RefusesWhenTheKeptCopyIsGone_OrTheFileIsOutside()
    {
        var low = Song("a.wav");
        var high = Song("b.wav", rate: 16000);
        var groups = Copies();
        var elsewhere = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
        Assert.NotNull(Assert.Single(LibraryCleanup.Remove(elsewhere, groups, new HashSet<string> { low }, File.Delete)).Error);
        File.Delete(high);
        Assert.Throws<InvalidOperationException>(() => LibraryCleanup.Remove(_root, groups, new HashSet<string> { low }, File.Delete));
        Assert.True(File.Exists(low));
    }

    [Theory]
    [InlineData("MP3", 128, true)]
    [InlineData("MP3", 192, false)]
    [InlineData("OPUS", 128, false)]
    [InlineData("OPUS", 64, true)]
    public void LowQuality_DependsOnTheCodec(string codec, int kbps, bool low) =>
        Assert.Equal(low, LibraryCleanup.IsLowQuality(new SongFile("x", null, null, null, 0, 0, null, TimeSpan.Zero, codec, kbps, false, 0, default, false)));

    [Fact]
    public void TenThousandSongs_AreComparedQuickly()
    {
        var songs = Enumerable.Range(0, 10_000).Select(i => new SongFile($"{i}.mp3", $"Song {i / 2}", "Band", "Record", 0, 0, null,
            TimeSpan.FromMinutes(3), "MP3", 320, false, i, default, true)).ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(5_000, LibraryCleanup.Copies(songs).Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Playlists_AreListedPerFile()
    {
        var a = Song("a.wav");
        File.WriteAllText(Path.Combine(_root, "Road.m3u8"), "a.wav\n");
        Assert.Equal(["Road"], LibraryCleanup.PlaylistsOf(_root)[a]);
    }
}
