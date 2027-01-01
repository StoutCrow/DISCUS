using System.IO.Compression;
using System.Text.Json;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class PreservationAndCreditsTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "disctop-pres-test-" + Guid.NewGuid().ToString("N")[..8]);

    public PreservationAndCreditsTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void DiscDetail_BackwardCompatibility_LoadsLegacyJsonlAndPreservesNewFields()
    {
        var settingsDir = Path.Combine(_tempDir, "settings-compat");
        Directory.CreateDirectory(settingsDir);
        var jsonlPath = Path.Combine(settingsDir, "disc-details.jsonl");

        // Legacy header + legacy line without Producer, MasteringEngineer, BookletPages, etc.
        File.WriteAllLines(jsonlPath,
        [
            "{\"type\":\"discus-disc-details\",\"version\":1,\"device\":\"dev1\"}",
            "{\"format\":\"cd\",\"artist\":\"Radiohead\",\"album\":\"Kid A\",\"label\":\"Parlophone\",\"catalog\":\"CDKIDA 1\",\"changedAt\":1000}",
        ]);

        var store = new DiscDetails(settingsDir);
        var loaded = store.Of(new OwnedDisc("cd", "Radiohead", "Kid A"));
        Assert.NotNull(loaded);
        Assert.Equal("Parlophone", loaded!.Label);
        Assert.Null(loaded.Producer);
        Assert.Null(loaded.BookletPages);

        // Save extended credits and booklet pages, then reload from disk
        var disc = new OwnedDisc("cd", "Radiohead", "Kid A");
        store.Set(disc, disc, loaded with
        {
            Producer = "Nigel Godrich",
            MasteringEngineer = "Chris Blair",
            Studio = "Abbey Road, Courtyards",
            PressingPlant = "EMI Swindon",
            MatrixRunout = "CDKIDA 1 1:1:1",
            ReleaseNotes = "UK first pressing with hidden booklet",
            BookletPages = ["0123456789abcdef0123456789abcdef.jpg", "fedcba9876543210fedcba9876543210.jpg"],
        });

        var reloaded = new DiscDetails(settingsDir).Of(disc);
        Assert.NotNull(reloaded);
        Assert.Equal("Nigel Godrich", reloaded!.Producer);
        Assert.Equal("Chris Blair", reloaded.MasteringEngineer);
        Assert.Equal("EMI Swindon", reloaded.PressingPlant);
        Assert.Equal("CDKIDA 1 1:1:1", reloaded.MatrixRunout);
        Assert.Equal(2, reloaded.BookletPages!.Count);
        Assert.True(reloaded.Matches("Swindon"));
        Assert.True(reloaded.Matches("Godrich"));
    }

    [Fact]
    public void ExtendedCredits_GraphMatching_FindsDiscsAlbumsAndMusicVideos()
    {
        var discs = new[]
        {
            new OwnedDisc("record", "Radiohead", "Kid A", Year: 2000),
            new OwnedDisc("cd", "Beck", "Sea Change", Year: 2002),
            new OwnedDisc("cd", "Daft Punk", "Discovery", Year: 2001),
        };
        var details = new[]
        {
            new DiscDetail("record", "Radiohead", "Kid A", Label: "Parlophone")
            {
                Producer = "Nigel Godrich, Radiohead",
                MasteringEngineer = "Chris Blair",
                Studio = "Abbey Road",
            },
            new DiscDetail("cd", "Beck", "Sea Change", Label: "Geffen")
            {
                Producer = "Nigel Godrich",
                MixingEngineer = "Nigel Godrich",
                Studio = "Ocean Way",
            },
            new DiscDetail("cd", "Daft Punk", "Discovery", Label: "Virgin")
            {
                Producer = "Thomas Bangalter, Guy-Manuel de Homem-Christo",
            },
        };
        var albums = new[]
        {
            new LibraryGroup(GroupKind.Album, "radiohead|kid a", "Kid A", 10, null, "Radiohead", Year: 2000),
            new LibraryGroup(GroupKind.Album, "daft punk|discovery", "Discovery", 14, null, "Daft Punk", Year: 2001),
        };

        var videoDir = Path.Combine(_tempDir, "videos-store");
        Directory.CreateDirectory(videoDir);
        var videoStore = new MusicVideosStore(videoDir);
        var kidASongKey = MusicVideosStore.SongKey("Radiohead", "Kid A", "Everything In Its Right Place");
        videoStore.SetCut(kidASongKey, new MusicVideoCut("c1", "Official Cut", null, "https://example.com/kida.mp4", VideoSourceMode.Server, 100));

        var graph = ExtendedCredits.FindMatches("nigel godrich", discs, details, albums, videoStore.All(), videoStore);

        Assert.Equal(2, graph.Discs.Count);
        Assert.Contains(graph.Discs, d => d.Disc.Album == "Kid A" && d.Roles.Contains("Producer"));
        Assert.Contains(graph.Discs, d => d.Disc.Album == "Sea Change" && d.Roles.Contains("Mixing"));

        Assert.Single(graph.Albums);
        Assert.Equal("Kid A", graph.Albums[0].Album.Name);

        Assert.Single(graph.Videos);
        Assert.Equal(kidASongKey, graph.Videos[0].Video.SongKey);
        Assert.Contains("Credited Album", graph.Videos[0].Roles);
    }

    [Fact]
    public void PreservationBundle_ExportToZip_ContainsAudioCueChecksumsScansLyricsVideosAndCreditsJson()
    {
        var srcDir = Path.Combine(_tempDir, "bundle-src");
        Directory.CreateDirectory(srcDir);

        var audio1 = Path.Combine(srcDir, "01.flac");
        var audio2 = Path.Combine(srcDir, "02.flac");
        var cover = Path.Combine(srcDir, "cover.jpg");
        var discPhoto = Path.Combine(srcDir, "disc.jpg");
        var booklet1 = Path.Combine(srcDir, "booklet1.jpg");
        var booklet2 = Path.Combine(srcDir, "booklet2.jpg");
        var videoFile = Path.Combine(srcDir, "video.mp4");

        File.WriteAllBytes(audio1, "FLAC_DUMMY_1"u8.ToArray());
        File.WriteAllBytes(audio2, "FLAC_DUMMY_2"u8.ToArray());
        File.WriteAllBytes(cover, "COVER_JPG"u8.ToArray());
        File.WriteAllBytes(discPhoto, "DISC_JPG"u8.ToArray());
        File.WriteAllBytes(booklet1, "BOOKLET_1"u8.ToArray());
        File.WriteAllBytes(booklet2, "BOOKLET_2"u8.ToArray());
        File.WriteAllBytes(videoFile, "MP4_VIDEO"u8.ToArray());

        var detail = new DiscDetail("cd", "Portishead", "Dummy", Label: "Go! Beat", Catalog: "828 522-2", Edition: "1994 UK CD")
        {
            Producer = "Portishead, Adrian Utley",
            MasteringEngineer = "Kevin Metcalfe",
            Studio = "State of Art Studios",
            PressingPlant = "PDO UK",
            MatrixRunout = "828522-2 01 &",
            ReleaseNotes = "Original jewel case",
        };

        var tracks = new[]
        {
            new PreservationTrackInput(
                new Track
                {
                    Id = "t1",
                    Title = "Mysterons",
                    Artist = "Portishead",
                    Album = "Dummy",
                    Duration = TimeSpan.FromSeconds(302),
                    Source = TrackSource.Local,
                    PlaybackUri = audio1,
                },
                LocalAudioPath: audio1,
                LyricsLrcContent: "[00:12.00]Inside you're pretending",
                VideoCuts: [new MusicVideoCut("cut1", "Live Cut", videoFile, null, VideoSourceMode.Local, 1)]),
            new PreservationTrackInput(
                new Track
                {
                    Id = "t2",
                    Title = "Sour Times",
                    Artist = "Portishead",
                    Album = "Dummy",
                    Duration = TimeSpan.FromSeconds(251),
                    Source = TrackSource.Local,
                    PlaybackUri = audio2,
                },
                LocalAudioPath: audio2,
                LyricsLrcContent: "[00:08.50]To pretend no one can find"),
        };

        var request = new PreservationBundleRequest(
            Format: "cd",
            Artist: "Portishead",
            Album: "Dummy",
            Year: 1994,
            Genre: "Trip Hop",
            Barcode: "042282852229",
            ReleaseId: "mb-dummy-1994",
            Detail: detail,
            Tracks: tracks,
            CoverImagePath: cover,
            DiscPhotoPath: discPhoto,
            RunoutPhotoPath: discPhoto,
            BookletScanPaths: [booklet1, booklet2],
            AppVersion: "1.0.0-test");

        var zipPath = Path.Combine(_tempDir, "Portishead - Dummy.zip");
        var result = PreservationBundle.ExportToZip(request, zipPath);

        Assert.True(File.Exists(zipPath));
        Assert.True(result.IsZip);
        Assert.Equal(2, result.AudioFilesCopied);
        Assert.Equal(5, result.ScanFilesCopied);
        Assert.Equal(2, result.LyricsFilesWritten);
        Assert.Equal(1, result.VideoFilesCopied);

        Assert.Contains("PERFORMER \"Portishead\"", result.CueSheet);
        Assert.Contains("TITLE \"Dummy\"", result.CueSheet);
        Assert.Contains("TRACK 01 AUDIO", result.CueSheet);
        Assert.Contains("TRACK 02 AUDIO", result.CueSheet);

        var extractDir = Path.Combine(_tempDir, "extracted");
        ZipFile.ExtractToDirectory(zipPath, extractDir);

        // Verify SHA-256 checksums match every extracted file
        var checksumLines = File.ReadAllLines(Path.Combine(extractDir, "checksums.sha256"))
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();
        Assert.Equal(result.Checksums.Count, checksumLines.Count);
        foreach (var line in checksumLines)
        {
            var parts = line.Split("  ", 2);
            Assert.Equal(2, parts.Length);
            var expectedHash = parts[0];
            var relPath = parts[1];
            var fullPath = Path.Combine(extractDir, relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing bundled file: {relPath}");
            Assert.Equal(expectedHash, PreservationBundle.ComputeSha256(fullPath));
        }

        // Verify credits.json structure
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(extractDir, "credits.json")));
        var root = doc.RootElement;
        Assert.Equal("disctop-preservation-bundle/v1", root.GetProperty("schema").GetString());
        Assert.Equal("042282852229", root.GetProperty("provenance").GetProperty("barcode").GetString());
        Assert.Equal("PDO UK", root.GetProperty("provenance").GetProperty("pressingPlant").GetString());
        Assert.Equal("Kevin Metcalfe", root.GetProperty("credits").GetProperty("masteringEngineer").GetString());
        Assert.Equal(4, root.GetProperty("scans").GetArrayLength());
        Assert.Equal(1, root.GetProperty("musicVideos").GetArrayLength());
    }
}
