using System.Text;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

/// <summary>The song editor: every field in every kind of file, many songs at once, undo, and the tools.</summary>
public sealed class MetadataEditorTests : IDisposable
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhWpMIQAAAABJRU5ErkJggg==");
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-editor").FullName;
    private EditHistory History => new(Path.Combine(_dir, "undo"));

    public void Dispose() => Directory.Delete(_dir, true);

    private string Asset(string name, string? into = null)
    {
        var path = Path.Combine(_dir, into ?? name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", name), path);
        return path;
    }

    /// <summary>An MP3 as his library has them: an ID3 2.3 tag with the frames given, then silence.</summary>
    private string Mp3(string name, params (string Id, string Value)[] frames)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tag = frames.SelectMany(f =>
        {
            byte[] data = [0, .. Encoding.Latin1.GetBytes(f.Value)];
            return (byte[])[.. Encoding.ASCII.GetBytes(f.Id), 0, 0, (byte)(data.Length >> 8), (byte)data.Length, 0, 0, .. data];
        }).ToArray();
        var audio = new byte[417 * 40];
        for (var i = 0; i < audio.Length; i += 417)
            (audio[i], audio[i + 1], audio[i + 2]) = (0xFF, 0xFB, 0x90);
        File.WriteAllBytes(path, [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, (byte)(tag.Length >> 7), (byte)(tag.Length & 127), .. tag, .. audio]);
        return path;
    }

    private string Song(string kind) => kind switch
    {
        "mp3" => Mp3("song.mp3", ("TIT2", "Old"), ("TPE1", "AC/DC"), ("TALB", "Back"), ("TYER", "1980-07-25"), ("TXXX", "PRODUCER\0Mutt"), ("TXXX", "MY TAG\0mine"),
            ("TXXX", "MusicBrainz Album Id\0abc"), ("TCOP", "ATCO")),
        "wav" => Wav(),
        _ => Asset("tone." + kind),
    };

    private string Wav()
    {
        var path = Path.Combine(_dir, "tone.wav");
        using var w = new BinaryWriter(File.Create(path));
        const int bytes = 16000;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
        return path;
    }

    private static string Sample(TagField f) => f.Kind switch
    {
        TagKind.Number => "12",
        TagKind.Date => "2003-02-01",
        TagKind.Flag => "1",
        TagKind.List => "Ann; Bj\u00f6rn",
        _ => $"{f.Key} \u4e2d\u6587 / x",
    };

    public static TheoryData<string> Kinds => ["mp3", "wav", "opus", "flac", "m4a"];

    [Theory, MemberData(nameof(Kinds))]
    public void EveryFieldIsKeptAndCanBeTakenOutAndUndone(string kind)
    {
        var song = Song(kind);
        var original = File.ReadAllBytes(song);
        var before = TagSheet.Read(song);
        var typed = TagFields.All.ToDictionary(f => f.Key, Sample);

        Assert.Null(Assert.Single(History.Save([new SongEdit(song, typed, new CoverEdit(Png), "[00:01.00]la")])).Error);
        var after = TagSheet.Read(song);
        foreach (var (key, value) in typed)
            Assert.Equal((key, value), (key, after.GetValueOrDefault(key)));
        foreach (var other in before.Where(b => b.Key.StartsWith("x:")))
            Assert.Equal(other.Value, after[other.Key]);
        Assert.Equal(Png, LocalCover.Read(song));
        Assert.Equal("Ann; Bj\u00f6rn", string.Join("; ", SongInfoWriter.Read(song).Credits.Where(c => c.Role == "producer").Select(c => c.Name)));

        if (Assert.Single(History.Save([new SongEdit(song, typed.Keys.ToDictionary(k => k, _ => ""), new CoverEdit(null), "")])).Error is { } wrong) throw new Exception(wrong);
        Assert.DoesNotContain(TagSheet.Read(song).Keys, k => !k.StartsWith("x:"));
        Assert.Null(LocalCover.Read(song));
        Assert.Null(LocalLyrics.Read(song));

        Assert.All(History.Undo(History.Latest()!), r => Assert.Null(r.Error));
        Assert.Equal(after, TagSheet.Read(song));
        Assert.True(File.Exists(Path.ChangeExtension(song, ".lrc")));
        Assert.All(History.Undo(History.Latest()!), r => Assert.Null(r.Error));
        Assert.Equal(original, File.ReadAllBytes(song));
        Assert.False(File.Exists(Path.ChangeExtension(song, ".lrc")));
        Assert.Null(History.Latest());
    }

    /// <summary>Point DISCUS_SONGINFO_COPIES at a folder of copied songs (never the library itself) to check real files.</summary>
    [Fact]
    public void RealCopiesTakeEditsAndComeBack()
    {
        if (Environment.GetEnvironmentVariable("DISCUS_SONGINFO_COPIES") is not { Length: > 0 } folder)
            return;
        var songs = Directory.GetFiles(folder).Where(f => !f.EndsWith(".lrc", StringComparison.OrdinalIgnoreCase)).ToList();
        var before = songs.ToDictionary(s => s, s => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(s))));
        var problems = new List<string>();
        foreach (var typed in new[] { new Dictionary<string, string> { ["title"] = "Just a title" }, TagFields.All.ToDictionary(f => f.Key, Sample) })
        {
            var results = History.Save(songs.Select(s => new SongEdit(s, typed, typed.Count > 1 ? new CoverEdit(Png) : null)).ToList());
            problems.AddRange(results.Where(r => r.Error is not null).Select(r => $"{typed.Count} {Path.GetExtension(r.Path)}: {r.Error}"));
            foreach (var copy in Directory.GetFiles(Path.Combine(_dir, "undo"), "*.bak", SearchOption.AllDirectories).GroupBy(f => new FileInfo(f).Length > 3_000_000))
                problems.Add($"info: {copy.Count()} kept {(copy.Key ? "whole" : "tags only")}");
            Assert.All(History.Undo(History.Latest()!), r => Assert.Null(r.Error));
            Assert.All(songs, s => Assert.Equal(before[s], Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(s)))));
        }
        File.WriteAllLines(Path.Combine(folder, "..", "copies-result.txt"), problems.GroupBy(p => p).Select(g => $"{g.Count()} x {g.Key}"));
        Assert.DoesNotContain(problems, p => !p.StartsWith("info"));
    }

    [Fact]
    public void AnMp3KeepsItsDateContributorsAndOtherTagsToTheByte()
    {
        var song = Mp3("a.mp3", ("TIT2", "Old"), ("TYER", "2019"), ("TDAT", "0105"), ("IPLS", "producer\0Mutt\0mixer\0Bob"), ("TXXX", "Mine\0x"));
        Assert.Equal("2019-05-01", TagSheet.Read(song)["date"]);
        Assert.Null(History.Save([new SongEdit(song, new Dictionary<string, string> { ["title"] = "New", ["x:Mine"] = "y" })])[0].Error);
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(song));
        Assert.Contains("TDAT\0\0\0\u0005\0\0\00105", text);
        Assert.Contains("producer\0Mutt\0mixer\0Bob", text);
        var now = TagSheet.Read(song);
        Assert.Equal(("New", "y", "2019-05-01"), (now["title"], now["x:Mine"], now["date"]));

        Assert.Null(History.Save([new SongEdit(song, new Dictionary<string, string> { ["date"] = "1999" })])[0].Error);
        Assert.Equal("1999", TagSheet.Read(song)["date"]);
        Assert.Equal(1999u, TagLib.File.Create(song).Tag.Year);
    }

    [Fact]
    public void OneBadSongDoesNotStopTheRestAndASaveInsideAnotherIsUndoneNewestFirst()
    {
        var songs = Enumerable.Range(1, 5).Select(i => Mp3($"{i}.mp3", ("TIT2", $"S{i}"))).ToList();
        File.WriteAllText(songs[2], "not a song");
        var progress = new List<int>();
        SongEdit Edit(string p, string album) => new(p, new Dictionary<string, string> { ["album"] = album });
        using var held = File.Open(songs[3], FileMode.Open, FileAccess.Read, FileShare.Read);
        var results = History.Save(songs.Select(s => Edit(s, "One")).ToList(), progress.Add);
        Assert.Equal([true, true, false, false, true], results.Select(r => r.Error is null));
        Assert.Contains("in use", results[3].Error);
        Assert.Equal([1, 2, 3, 4, 5], progress);
        Assert.Equal("One", TagSheet.Read(songs[4])["album"]);
        Assert.Equal("not a song", File.ReadAllText(songs[2]));

        History.Save([Edit(songs[0], "Two")]);
        Assert.Equal(1, History.Latest()!.Songs);
        History.Undo(History.Latest()!);
        Assert.Equal("One", TagSheet.Read(songs[0])["album"]);

        // another program changes one of them: undo leaves that one alone and puts the others back
        SongInfoWriter.Save(songs[1], new SongChanges(Title: "Other"), Path.Combine(_dir, "b"));
        var undone = History.Undo(History.Latest()!);
        Assert.Contains("changed again", undone.Single(r => r.Path == songs[1]).Error);
        Assert.False(TagSheet.Read(songs[0]).ContainsKey("album"));
        Assert.Equal("Other", TagSheet.Read(songs[1])["title"]);
        Assert.Null(History.Latest());
        Assert.Empty(Directory.GetFiles(_dir, "*.discus-tmp"));
    }

    [Fact]
    public void TheUndoKeepsNoCopyOfTheSound()
    {
        var song = Mp3("a.mp3", ("TIT2", "Old"));
        History.Save([new SongEdit(song, new Dictionary<string, string> { ["title"] = "New" })]);
        Assert.True(new FileInfo(Directory.GetFiles(Path.Combine(_dir, "undo"), "*.bak", SearchOption.AllDirectories).Single()).Length < 1000);
    }

    [Fact]
    public void WordTimedLyricsAreNeverReplacedByPlainerOnes()
    {
        var song = Mp3("a.mp3", ("TIT2", "Old"));
        const string words = "[00:01.00]<00:01.00>la <00:01.50>la";
        File.WriteAllText(Path.ChangeExtension(song, ".lrc"), words);
        Assert.True(LocalLyrics.Read(song)!.HasWords);
        Assert.Contains("word by word", History.Save([new SongEdit(song, new Dictionary<string, string> { ["title"] = "New" }, null, "[00:01.00]la la")])[0].Error);
        Assert.Equal(words, File.ReadAllText(Path.ChangeExtension(song, ".lrc")));
        Assert.Equal("Old", TagSheet.Read(song)["title"]);
        Assert.Null(History.Save([new SongEdit(song, new Dictionary<string, string>(), null, words + "\n[00:03.00]<00:03.00>more")])[0].Error);
    }

    [Fact]
    public void StoppingKeepsWhatIsSaved()
    {
        var songs = Enumerable.Range(1, 3).Select(i => Mp3($"{i}.mp3", ("TIT2", $"S{i}"))).ToList();
        using var stop = new CancellationTokenSource();
        var results = History.Save(songs.Select(s => new SongEdit(s, new Dictionary<string, string> { ["genre"] = "Rock" })).ToList(), _ => stop.Cancel(), stop.Token);
        Assert.Single(results);
        Assert.False(TagSheet.Read(songs[1]).ContainsKey("genre"));
        Assert.Equal(1, History.Latest()!.Songs);
    }

    // ---- the rows and the tools ----

    private static SongRow Row(string path, params (string Key, string Value)[] tags) =>
        new(new Track { Id = path, Title = "t", Source = TrackSource.Local, PlaybackUri = path }, path, tags.ToDictionary(t => t.Key, t => t.Value));

    [Fact]
    public void OnlyWhatIsTypedChanges()
    {
        var (a, b) = (Row(@"C:\m\1.mp3", ("album", "X"), ("genre", "Rock")), Row(@"C:\m\2.mp3", ("album", "X"), ("genre", "Pop")));
        Assert.Equal(("X", false), BulkEdit.Shared([a, b], "album"));
        Assert.Equal(("", true), BulkEdit.Shared([a, b], "genre"));
        a["album"] = b["album"] = "Y";
        b["genre"] = "Pop"; // the same again is no change
        a["x:musicbrainz_trackid"] = "z"; // locked
        Assert.Equal(["Album: X > Y", "Album: X > Y"], BulkEdit.Plan([a, b]).Select(p => $"{p.Field}: {p.From} > {p.To}"));
        a["album"] = "X";
        Assert.False(a.Changed);
        b["date"] = "19";
        Assert.StartsWith("Year or date", b.Problem);
        var server = new SongRow(a.Track, null, new Dictionary<string, string>()) { ["album"] = "no" };
        Assert.False(server.Changed);
    }

    [Theory]
    [InlineData(@"C:\Music\Queen\Jazz\07 - Bicycle Race.mp3", @"%artist%\%album%\%track% - %title%", "Queen|Jazz|7|Bicycle Race")]
    [InlineData(@"C:\Music\AC-DC - Back - In Black.mp3", "%artist% - %title%", "AC-DC||Back - In Black|")]
    [InlineData(@"C:\Music\1-02 Song.flac", "%disc%-%track% %title%", "||2|Song")]
    [InlineData(@"C:\Music\Song.flac", "%track% - %title%", null)]
    public void NamesGiveFields(string path, string pattern, string? expected)
    {
        var found = BulkEdit.FromName(path, pattern);
        if (expected is null)
        {
            Assert.Null(found);
            return;
        }
        Assert.NotNull(found);
        foreach (var part in expected.Split('|', StringSplitOptions.RemoveEmptyEntries))
            Assert.Contains(part, found.Values);
    }

    [Theory]
    [InlineData("THE SOUND OF SILENCE", LetterCase.EachWord, "The Sound Of Silence")]
    [InlineData("don't stop ABBA, McCartney", LetterCase.EachWord, "Don't Stop ABBA, McCartney")]
    [InlineData("What I Did For love", LetterCase.Sentence, "What I did for love")]
    public void LettersAreRecased(string text, LetterCase to, string expected) => Assert.Equal(expected, BulkEdit.Recase(text, to));

    [Theory]
    [InlineData("Hello  World (Official Music Video)", "Hello World")]
    [InlineData("Hello_World [HD]", "Hello World")]
    [InlineData("Song (Live) (Lyrics)", "Song (Live)")]
    [InlineData("Video Killed the Radio Star (Remastered)", "Video Killed the Radio Star (Remastered)")]
    public void ClutterGoes(string text, string expected) => Assert.Equal(expected, BulkEdit.Tidy(text));

    [Fact]
    public void ToolsWorkOnManySongs()
    {
        var rows = new[] { ("A", "1"), ("A", "1"), ("A", "2"), ("B", "1") }.Select((x, i) => Row($@"C:\m\{i}.mp3", ("album", x.Item1), ("disc", x.Item2), ("title", $"the art of {i}"))).ToList();
        BulkEdit.Number(rows, 1, perDisc: true, totals: true);
        Assert.Equal(["1/2", "2/2", "1/1", "1/1"], rows.Select(r => $"{r["track"]}/{r["tracktotal"]}"));
        BulkEdit.Number(rows, 5, perDisc: false, totals: false);
        Assert.Equal(["5", "6", "7", "8"], rows.Select(r => r["track"]));
        Assert.Equal(4, BulkEdit.Replace(rows, ["title"], "ART", "$1 heart", matchCase: false, wholeWord: true));
        Assert.Equal("the $1 heart of 0", rows[0]["title"]);
        Assert.Equal(0, BulkEdit.Replace(rows, ["title"], "eart", "", matchCase: true, wholeWord: true));
        Assert.Equal(4, BulkEdit.Copy(rows, "title", "comment"));
        Assert.Equal(rows[2]["title"], rows[2]["comment"]);
    }
}
