using System.Text.Json;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

/// <summary>What the phone app reads of the things made here. docs/made-sample.json is read by its tests too.</summary>
public sealed class MadeFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-made").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Root => Directory.CreateDirectory(Path.Combine(_dir, "sync")).FullName;

    private MadeFile Open(string? root = null) => new(root ?? Root, Path.Combine(_dir, "device-id.txt"));

    private static QueueStore.Entry Song(string title, bool local) => new(local ? $@"C:\Secret\{title}.flac" : "id-" + title, title,
        "Artist", "Album", null, 200.4, local, null, null, null, null, null);

    private static readonly Transition Pair = new(Song("One", true), Song("Two", false), 180.5, 12.25, 6, true);

    private static readonly SmartPlaylist List = new()
    {
        Id = "abc", Name = "Forgotten", MinRating = 4, NotPlayedMonths = 3, MaxPlays = 0, Order = SmartOrder.LongestUnplayed, Limit = 50,
    };

    private static readonly Mixtape Tape = new()
    {
        Id = "tape1", Name = "Summer drive", Note = "Windows down", Minutes = 60, Color = "#12868C", Picture = "tape-mine.png",
        Cover = "tape-tape1-0a1b2c3d.jpg", ChangedAt = 1766620800000, SideA = [Song("One", true)], SideB = [Song("Two", false)],
    };

    [Fact]
    public void A_tapes_cover_goes_along_and_the_old_one_is_taken_away()
    {
        var made = Open();
        string Shared(string name) => Path.Combine(Root, "DiscusEdits", "tapes", name);
        File.WriteAllText(Path.Combine(_dir, Tape.Cover!), "first");
        File.WriteAllText(Path.Combine(_dir, "tape-tape1-ffffffff.jpg"), "second");
        Assert.True(made.Write([], [], [Tape], _dir));
        Assert.Equal("first", File.ReadAllText(Shared(Tape.Cover!)));
        File.WriteAllText(Shared("tape-other-00000000.jpg"), "another PC's");

        Assert.True(made.Write([], [], [Tape with { Cover = "tape-tape1-ffffffff.jpg" }], _dir));
        Assert.Equal(["tape-other-00000000.jpg", "tape-tape1-ffffffff.jpg"], Directory.GetFiles(Shared("")).Select(Path.GetFileName).Order());
        var text = File.ReadAllText(made.OwnFile);
        Assert.DoesNotContain("Secret", text);
        Assert.DoesNotContain("tape-mine", text);

        Assert.True(made.Write([], [], [], _dir));
        Assert.Equal(["tape-other-00000000.jpg"], Directory.GetFiles(Shared("")).Select(Path.GetFileName));
    }

    [Fact]
    public void Transitions_and_rules_are_written_without_any_path()
    {
        var made = Open();
        Assert.True(made.Write([Pair], [List], [], _dir));

        Assert.StartsWith(Path.Combine(Root, "DiscusEdits", "made", "made-"), made.OwnFile);
        var text = File.ReadAllText(made.OwnFile);
        Assert.DoesNotContain("Secret", text);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(made.OwnFile)!)); // no leftovers
        var json = JsonDocument.Parse(text).RootElement;
        Assert.Equal("discus-made", json.GetProperty("type").GetString());
        var pair = json.GetProperty("transitions")[0];
        Assert.Equal("One", pair.GetProperty("from").GetProperty("title").GetString());
        Assert.False(pair.GetProperty("from").TryGetProperty("trackId", out _));
        Assert.Equal("id-Two", pair.GetProperty("to").GetProperty("trackId").GetString());
        Assert.Equal(180.5, pair.GetProperty("outAt").GetDouble());
        var list = json.GetProperty("smartPlaylists")[0];
        Assert.Equal("longestUnplayed", list.GetProperty("order").GetString());
        Assert.Equal(0, list.GetProperty("maxPlays").GetInt32());
    }

    [Fact]
    public void The_sample_the_phone_is_tested_with_is_what_is_written()
    {
        var made = Open();
        made.Write([Pair], [List], [Tape], _dir);
        var sample = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "made-sample.json");
        var device = Path.GetFileNameWithoutExtension(made.OwnFile)["made-".Length..];
        Assert.Equal(File.ReadAllText(sample).Trim(), File.ReadAllText(made.OwnFile).Replace(device, "pc-1"));
    }

    [Fact]
    public void Nothing_made_writes_nothing_but_the_last_one_removed_is_told()
    {
        var made = Open();
        Assert.True(made.Write([], [], [], _dir));
        Assert.False(File.Exists(made.OwnFile));
        made.Write([Pair], [], [], _dir);
        made.Write([], [], [], _dir);
        Assert.Equal(0, JsonDocument.Parse(File.ReadAllText(made.OwnFile)).RootElement.GetProperty("transitions").GetArrayLength());
    }

    [Fact]
    public void A_shared_folder_that_is_away_is_not_made()
    {
        var gone = Path.Combine(_dir, "gone");
        Assert.False(Open(gone).Write([Pair], [], [], _dir));
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public void The_stores_tell_when_something_was_saved_and_when_they_could_not_be_read()
    {
        var saved = 0;
        var store = new TransitionStore(Path.Combine(_dir, "transitions.json"));
        store.Saved += () => saved++;
        store.Put(Pair);
        store.Remove(Pair);
        var lists = new SmartPlaylists(Path.Combine(_dir, "smart.json"));
        lists.Saved += () => saved++;
        lists.Put(List);
        lists.Remove(List.Id);
        Assert.Equal(4, saved);
        Assert.True(store.Readable && lists.Readable);

        var path = Path.Combine(_dir, "transitions.json");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(new TransitionStore(path).Readable);
    }

    [Fact]
    public void A_remix_name_cannot_leave_the_folder() =>
        Assert.Equal(Path.Combine(Root, "DiscusEdits", "remixes", "_.._My mix_.m4a"), Open().RemixPath(@"..\..\My mix?"));
}
