using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class DiaryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diary").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Diary Open(string device)
    {
        Directory.CreateDirectory(Path.Combine(_root, "shared"));
        return new Diary(Path.Combine(_root, device), Path.Combine(_root, "shared"));
    }

    private static DiaryLine Event(string id, string artist = "Band", string? date = "2026-05-17") =>
        new(DiaryLine.EventLine, id, Kind: "concert", Artist: artist, Date: date);

    private string SharedPictures => Path.Combine(_root, "shared", "DiscusEdits", "diary", "pictures");

    [Fact]
    public void Two_devices_change_different_parts_of_one_event_and_both_stay()
    {
        var pc = Open("pc");
        pc.Put(Event("a"));
        var phone = Open("phone");
        phone.AddPicture("a", [1, 2, 3], DiaryLine.Photo);
        pc.SetSongs("a", [new DiarySong("One"), new DiarySong("Two", Encore: true)]);
        pc.Read();

        var e = Assert.Single(pc.Events());
        Assert.Equal(["One", "Two"], e.Songs.Select(s => s.Title));
        var picture = Assert.Single(e.Pictures);
        Assert.StartsWith(SharedPictures, pc.PicturePath(picture)!);
    }

    [Fact]
    public void Only_the_device_that_made_a_picture_deletes_its_files()
    {
        var pc = Open("pc");
        pc.Put(Event("a"));
        var picture = pc.AddPicture("a", [1], DiaryLine.Ticket);
        var shared = Path.Combine(SharedPictures, picture.Picture!);
        Assert.True(File.Exists(shared));

        var phone = Open("phone");
        phone.Remove("a");
        Assert.True(File.Exists(shared)); // not the phone's to delete
        Assert.Empty(phone.Events());

        pc.Read();
        pc.Tidy();
        Assert.False(File.Exists(shared));
        Assert.Null(pc.PicturePath(picture));
        Assert.Empty(pc.Events());
    }

    [Fact]
    public void A_picture_waits_for_a_folder_and_a_bad_name_from_another_device_is_not_read()
    {
        var alone = new Diary(Path.Combine(_root, "pc"));
        alone.Put(Event("a"));
        var picture = alone.AddPicture("a", [1], DiaryLine.Photo);
        var pc = Open("pc");
        pc.Tidy();
        Assert.True(File.Exists(Path.Combine(SharedPictures, picture.Picture!)));

        var folder = Path.Combine(_root, "shared", "DiscusEdits", "diary");
        File.WriteAllText(Path.Combine(folder, "diary-other.jsonl"), """
            {"type":"discus-diary","version":1,"device":"other","name":"Phone"}
            {"what":"picture","event":"a","picture":"..\\..\\secret.jpg","changedAt":5}

            """);
        pc.Read();
        Assert.Single(Assert.Single(pc.Events()).Pictures);
    }

    [Fact]
    public void What_a_newer_version_wrote_is_kept()
    {
        var folder = Path.Combine(_root, "shared", "DiscusEdits", "diary");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "diary-other.jsonl"), """
            {"type":"discus-diary","version":1,"device":"other","name":"Phone"}
            {"what":"event","event":"a","artist":"Band","weather":"rain","changedAt":5}
            {"what":"songs","event":"a","songs":[{"title":"One","guest":"Sam"}],"changedAt":5}

            """);
        var pc = Open("pc");
        var e = Assert.Single(pc.Events());
        pc.Put(e.Info with { Venue = "Hall" });
        pc.SetSongs("a", [.. e.Songs, new DiarySong("Two")]);

        var written = File.ReadAllText(Directory.GetFiles(folder, "diary-*.jsonl").Single(f => !f.EndsWith("other.jsonl")));
        Assert.Contains("\"weather\":\"rain\"", written);
        Assert.Contains("\"guest\":\"Sam\"", written);
    }

    [Fact]
    public void Saving_the_same_again_writes_no_newer_line()
    {
        var pc = Open("pc");
        pc.Put(Event("a"));
        var first = pc.Events()[0].Info.ChangedAt;
        pc.Put(Event("a"));
        pc.SetSongs("a", []);
        Assert.Equal(first, pc.Events()[0].Info.ChangedAt);
    }

    [Fact]
    public void Newest_first_and_no_date_last()
    {
        var pc = Open("pc");
        pc.Put(Event("a", date: "2019"));
        pc.Put(Event("b", date: null));
        pc.Put(Event("c", date: "2026-01-02"));
        Assert.Equal(["c", "a", "b"], pc.Events().Select(e => e.Id));
    }

    [Theory]
    [InlineData("2026-05-17", "2026-05-17")]
    [InlineData(" 2019-07 ", "2019-07")]
    [InlineData("2019", "2019")]
    [InlineData("2026-02-30", null)]
    [InlineData("last summer", null)]
    public void Dates(string typed, string? saved) => Assert.Equal(saved, Diary.ReadDate(typed));

    [Fact]
    public void Songs_match_by_id_then_name_and_artist()
    {
        Track Song(string id, string title, string artist, string album = "") =>
            new() { Id = id, Title = title, Artist = artist, Album = album, Source = TrackSource.Server, PlaybackUri = "" };
        Track[] library = [Song("1", "One", "Band", "Live"), Song("2", "One", "Band", "Studio"), Song("3", "One", "Other"), Song("4", "Else", "Band")];

        Assert.Equal("2", Diary.Match(new DiarySong("one!", Album: "studio"), "The... Band".Replace("The... ", ""), library)!.Id);
        Assert.Equal("3", Diary.Match(new DiarySong("One", "Other"), "Band", library)!.Id);
        Assert.Equal("1", Diary.Match(new DiarySong("One", TrackId: "4"), "Band", library)!.Id); // that id is another song here
        Assert.Null(Diary.Match(new DiarySong("One"), null, library));
        Assert.Null(Diary.Match(new DiarySong("Missing"), "Band", library));
    }

    [Fact]
    public void Invalid_event_blank_songs_and_empty_picture_are_guarded()
    {
        var pc = Open("pc");
        Assert.Throws<ArgumentException>(() => pc.Put(new DiaryLine(DiaryLine.EventLine, "a")));
        Assert.Throws<ArgumentException>(() => pc.AddPicture("a", [], DiaryLine.Photo));

        pc.Put(Event("a"));
        pc.SetSongs("a", [new DiarySong("Valid"), new DiarySong("   ")]);
        pc.Read();
        var e = Assert.Single(pc.Events());
        Assert.Equal(["Valid"], e.Songs.Select(s => s.Title));
    }

    [Fact]
    public void FindConcertsForSong_matches_title_case_insensitively_and_respects_artist()
    {
        var pc = Open("pc");
        pc.Put(Event("a", artist: "The Band", date: "2024-06-01"));
        pc.SetSongs("a", [new DiarySong("Everlong"), new DiarySong("Guest Song", Artist: "Other Artist")]);
        pc.Put(Event("b", artist: "Another Band", date: "2025-07-01"));
        pc.SetSongs("b", [new DiarySong("Everlong")]);

        Assert.Equal(["b", "a"], pc.FindConcertsForSong("everlong", null).Select(e => e.Id));
        Assert.Equal(["a"], pc.FindConcertsForSong("EVERLONG", "the band").Select(e => e.Id));
        Assert.Equal(["a"], pc.FindConcertsForSong("guest song", "other artist").Select(e => e.Id));
        Assert.Empty(pc.FindConcertsForSong("everlong", "Someone Else"));
        Assert.Empty(pc.FindConcertsForSong("   ", "The Band"));
    }
}
