using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class FileRenameTests : IDisposable
{
    private readonly string _dir;

    public FileRenameTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"discus-filerename-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private string CreateFile(string name, string content = "audio")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static SongRow Row(string path, params (string Key, string Value)[] tags)
    {
        var dict = tags.ToDictionary(t => t.Key, t => t.Value);
        var track = new Track
        {
            Id = path,
            PlaybackUri = path,
            Source = TrackSource.Local,
            Title = dict.GetValueOrDefault("title", ""),
            Artist = dict.GetValueOrDefault("artist", ""),
            Album = dict.GetValueOrDefault("album", ""),
        };
        return new SongRow(track, path, dict);
    }

    [Theory]
    [InlineData("{track} - {title}", "03 - Echoes.flac")]
    [InlineData("%track% - %title%", "03 - Echoes.flac")]
    [InlineData("{artist} - {title}", "Pink Floyd - Echoes.flac")]
    [InlineData("{disc}-{track} - {title}", "2-03 - Echoes.flac")]
    [InlineData("{year} - {title}", "1971 - Echoes.flac")]
    public void FormatFileName_RendersTokensAndPreservesExtension(string pattern, string expected)
    {
        var tags = new Dictionary<string, string>
        {
            ["disc"] = "2",
            ["track"] = "3",
            ["title"] = "Echoes",
            ["artist"] = "Pink Floyd",
            ["date"] = "1971-10-30",
        };

        var result = FileRename.FormatFileName(Path.Combine(_dir, "old.flac"), pattern, key => tags.GetValueOrDefault(key, ""));

        Assert.Equal(expected, result);
    }

    [Fact]
    public void SanitizeBaseName_RemovesInvalidCharsTrailingDotsSpacesAndReservedNames()
    {
        var sanitized = FileRename.SanitizeBaseName("A<b>C:D\"E/F\\G|H?I*J ... ");

        Assert.Equal("A_b_C_D_E_F_G_H_I_J", sanitized);
        Assert.Equal("CON_", FileRename.SanitizeBaseName("CON"));
        Assert.Equal("nul_", FileRename.SanitizeBaseName("nul"));
        Assert.Equal("COM1.txt_", FileRename.SanitizeBaseName("COM1.txt"));
    }

    [Fact]
    public void ManualTarget_SanitizesAndPreservesOriginalExtension()
    {
        var current = Path.Combine(_dir, "song.mp3");

        Assert.Equal(Path.Combine(_dir, "01 - My_ Song.mp3"), FileRename.ManualTarget(current, "01 - My: Song"));
        Assert.Equal(Path.Combine(_dir, "01 - My Song.mp3"), FileRename.ManualTarget(current, "01 - My Song.MP3"));
        Assert.Equal(Path.Combine(_dir, "01 - Track.flac.mp3"), FileRename.ManualTarget(current, "01 - Track.flac"));
        Assert.Null(FileRename.ManualTarget(current, "   "));
    }

    [Fact]
    public void Plan_HandlesDuplicateCollisions_ByDisambiguatingOrFlaggingError()
    {
        var a = CreateFile("a.mp3");
        var b = CreateFile("b.mp3");
        var rows = new[]
        {
            Row(a, ("title", "Same")),
            Row(b, ("title", "Same")),
        };

        var adjusted = FileRename.Plan(rows, "{title}", disambiguateCollisions: true);
        Assert.Equal("Same.mp3", adjusted[0].NewName);
        Assert.False(adjusted[0].Adjusted);
        Assert.Equal("Same (2).mp3", adjusted[1].NewName);
        Assert.True(adjusted[1].HasCollision);
        Assert.True(adjusted[1].Adjusted);
        Assert.Null(adjusted[1].Error);

        var flagged = FileRename.Plan(rows, "{title}", disambiguateCollisions: false);
        Assert.Null(flagged[0].Error);
        Assert.True(flagged[1].HasCollision);
        Assert.NotNull(flagged[1].Error);
    }

    [Fact]
    public void ExecuteAndUndo_CaseOnlyRename_SucceedsOnWindows()
    {
        var from = CreateFile("my song.mp3", "content");
        var to = Path.Combine(_dir, "My Song.mp3");
        var op = FileRename.CreateOp(from, to);

        var (results, undo) = FileRename.Execute([op]);

        Assert.Single(results);
        Assert.Null(results[0].Error);
        Assert.NotNull(undo);
        var actualName = Directory.GetFiles(_dir).Select(Path.GetFileName).Single();
        Assert.Equal("My Song.mp3", actualName);

        var undoResults = FileRename.Undo(undo!);
        Assert.Single(undoResults);
        Assert.Null(undoResults[0].Error);
        var restoredName = Directory.GetFiles(_dir).Select(Path.GetFileName).Single();
        Assert.Equal("my song.mp3", restoredName);
    }

    [Fact]
    public void ExecuteAndUndo_MovesAndRestoresMatchingSidecarLrc()
    {
        var audio = CreateFile("old.mp3", "audio-data");
        var lrc = CreateFile("old.lrc", "[00:01.00]Hello");
        var newAudio = Path.Combine(_dir, "new.mp3");
        var newLrc = Path.Combine(_dir, "new.lrc");

        var (results, undo) = FileRename.Execute([FileRename.CreateOp(audio, newAudio)]);

        Assert.Single(results);
        Assert.Null(results[0].Error);
        Assert.True(results[0].LrcMoved);
        Assert.False(File.Exists(audio));
        Assert.False(File.Exists(lrc));
        Assert.True(File.Exists(newAudio));
        Assert.True(File.Exists(newLrc));
        Assert.Equal("[00:01.00]Hello", File.ReadAllText(newLrc));

        var undoResults = FileRename.Undo(undo!);
        Assert.Single(undoResults);
        Assert.Null(undoResults[0].Error);
        Assert.True(undoResults[0].LrcMoved);
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(lrc));
        Assert.False(File.Exists(newAudio));
        Assert.False(File.Exists(newLrc));
    }

    [Fact]
    public void ExecuteAndUndo_ChainAndSwapRenames_DoNotCollide()
    {
        var a = CreateFile("a.mp3", "A");
        var b = CreateFile("b.mp3", "B");
        var c = Path.Combine(_dir, "c.mp3");

        var chainOps = new[]
        {
            FileRename.CreateOp(a, b),
            FileRename.CreateOp(b, c),
        };
        var (chainResults, chainUndo) = FileRename.Execute(chainOps);
        Assert.All(chainResults, r => Assert.Null(r.Error));
        Assert.Equal("A", File.ReadAllText(b));
        Assert.Equal("B", File.ReadAllText(c));
        Assert.False(File.Exists(a));

        var undoResults = FileRename.Undo(chainUndo!);
        Assert.All(undoResults, r => Assert.Null(r.Error));
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
        Assert.False(File.Exists(c));
    }

    [Fact]
    public void Execute_RefusesToOverwriteExistingUnrelatedFile()
    {
        var source = CreateFile("source.mp3", "SRC");
        var existing = CreateFile("taken.mp3", "EXISTING");

        var (results, undo) = FileRename.Execute([FileRename.CreateOp(source, existing)]);

        Assert.Single(results);
        Assert.NotNull(results[0].Error);
        Assert.Null(undo);
        Assert.Equal("SRC", File.ReadAllText(source));
        Assert.Equal("EXISTING", File.ReadAllText(existing));
    }

    [Fact]
    public void PlanExecuteAndUndo_SubfolderOrganization_MovesSongAndLrcAndRestoresOriginalFolder()
    {
        var unsorted = Path.Combine(_dir, "Unsorted");
        Directory.CreateDirectory(unsorted);
        var audio = Path.Combine(unsorted, "raw.flac");
        var lrc = Path.Combine(unsorted, "raw.lrc");
        File.WriteAllText(audio, "flac-data");
        File.WriteAllText(lrc, "[00:05.00]Lyrics");

        var row = Row(audio,
            ("albumartist", "Pink: Floyd?"),
            ("album", "Meddle/1971"),
            ("track", "3"),
            ("title", "Echoes*"));

        var plan = FileRename.Plan([row], "{albumartist}/{album}/{track} - {title}", disambiguateCollisions: true, rootFolder: _dir);
        var preview = Assert.Single(plan);
        Assert.Null(preview.Error);
        var expected = Path.Combine(_dir, "Pink_ Floyd_", "Meddle_1971", "03 - Echoes_.flac");
        Assert.Equal(expected, preview.To);

        var (results, undo) = FileRename.Execute([preview.ToOp()]);
        Assert.Single(results);
        Assert.Null(results[0].Error);
        Assert.True(results[0].LrcMoved);
        Assert.NotNull(undo);
        Assert.True(File.Exists(expected));
        Assert.True(File.Exists(Path.ChangeExtension(expected, ".lrc")));
        Assert.False(File.Exists(audio));
        Assert.False(File.Exists(lrc));

        var undoResults = FileRename.Undo(undo!);
        Assert.Single(undoResults);
        Assert.Null(undoResults[0].Error);
        Assert.True(undoResults[0].LrcMoved);
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(lrc));
        Assert.False(File.Exists(expected));
        Assert.False(Directory.Exists(Path.Combine(_dir, "Pink_ Floyd_")));
    }

    [Fact]
    public void FormatRelativePath_SkipsEmptyAndTraversalSegments()
    {
        var current = Path.Combine(_dir, "song.mp3");
        var tags = new Dictionary<string, string>
        {
            ["albumartist"] = "..",
            ["album"] = "",
            ["track"] = "1",
            ["title"] = "Intro",
        };

        var relative = FileRename.FormatRelativePath(current, "{albumartist}/{album}/{track} - {title}", key => tags.GetValueOrDefault(key, ""));

        Assert.Equal("01 - Intro.mp3", relative);
    }
}
