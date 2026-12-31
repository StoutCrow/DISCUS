using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class MixtapeTests
{
    private static readonly Mixtape Empty = new() { Id = "t", Name = "Tape", Minutes = 60 };

    private static Track Song(string title, double seconds) => new()
    {
        Id = title, Title = title, Artist = "Artist", Duration = TimeSpan.FromSeconds(seconds), Source = TrackSource.Server, PlaybackUri = "",
    };

    private static string[] Titles(IEnumerable<QueueStore.Entry> side) => side.Select(s => s.Title).ToArray();

    [Fact]
    public void An_album_turns_over_once_and_what_has_no_room_is_told()
    {
        var (tape, added, noRoom, already) = Empty.Add([Song("a", 1000), Song("b", 900), Song("c", 100), Song("a", 1000), Song("d", 1000)]);
        Assert.Equal(["a"], Titles(tape.SideA));
        Assert.Equal(["b", "c"], Titles(tape.SideB)); // c would still fit on side A
        Assert.Equal((3, 1, 1), (added, noRoom, already));
        Assert.Equal((800, 800), (tape.Left(false), tape.Left(true)));
    }

    [Fact]
    public void A_filled_side_ends_close_to_the_end_and_never_over()
    {
        var random = new Random(4);
        var songs = Enumerable.Range(0, 300).Select(i => Song("s" + i, 150 + random.Next(200) + random.NextDouble())).ToList();
        foreach (var minutes in Mixtape.Lengths)
        {
            var tape = (Empty with { Minutes = minutes }).Fill(songs);
            Assert.InRange(tape.Left(false), 0, 15);
            Assert.InRange(tape.Left(true), 0, 15);
            var all = Titles(tape.SideA.Concat(tape.SideB));
            Assert.Equal(all.Length, all.Distinct().Count());
            var order = tape.SideA.Select(s => int.Parse(s.Title[1..])).ToList();
            Assert.Equal(order.Order(), order);
        }
    }

    [Fact]
    public void Filling_keeps_what_is_there_and_passes_over_songs_that_cannot_go_on()
    {
        var tape = Empty.Add([Song("mine", 1700)]).Tape.Fill([Song("mine", 1700), Song("unknown", 0), Song("long", 1801), Song("x", 100), Song("y", 90)]);
        Assert.Equal(["mine", "x"], Titles(tape.SideA));
        Assert.Equal(["y"], Titles(tape.SideB));
        Assert.Equal(["mine", "x"], Titles(tape.Fill([]).SideA));
        // over its end after a change to a shorter tape: nothing is added, nothing is lost
        var shorter = (tape with { Minutes = 46 }).Fill([Song("z", 60)]);
        Assert.Equal(["mine", "x"], Titles(shorter.SideA));
        Assert.Equal(["y", "z"], Titles(shorter.SideB));
    }

    [Fact]
    public void Songs_move_on_their_side_and_to_the_other_one()
    {
        var tape = Empty.Add([Song("a", 1000), Song("b", 700), Song("c", 1500)]).Tape;
        Assert.Equal(["b", "a"], Titles(tape.Move(false, 0, 1).SideA));
        Assert.Same(tape, tape.Move(false, 0, -1));
        Assert.Null(tape.Turn(false, 0));
        Assert.Null(tape.Turn(true, 0));
        var turned = tape.Remove(true, 0).Turn(false, 1)!;
        Assert.Equal((1, "b"), (turned.SideA.Count, turned.SideB[0].Title));
    }

    [Fact]
    public void The_reels_follow_the_side_and_stop_doing_so_when_the_queue_is_something_else()
    {
        Track[] a = [Song("a", 600), Song("b", 600)], b = [Song("c", 2000)];
        var on = new TapeOn(Empty, a, b);
        List<Track> queue = [.. a, .. b];
        Assert.Equal((false, 0.5), on.At(queue, 1, TimeSpan.FromSeconds(300)));
        Assert.Equal((true, 0.5), on.At(queue, 2, TimeSpan.FromSeconds(1000))); // 2000 s on a side of 1800
        Assert.NotNull(on.At([.. queue, Song("more", 5)], 2, default));
        Assert.Null(on.At([.. queue, Song("more", 5)], 3, default));
        Assert.Null(on.At([a[1], a[0], b[0]], 0, default));
        Assert.Null(on.At([a[0], b[0]], 0, default));
        // songs left out because they were not found do not move the turn to side B
        Assert.True(new TapeOn(Empty, [], b).At(b, 0, default)!.Value.SideB);
    }

    [Fact]
    public void Tapes_come_back_and_pictures_nobody_uses_are_dropped()
    {
        var dir = Directory.CreateTempSubdirectory("discus-tapes").FullName;
        try
        {
            var store = new Mixtapes(dir);
            Directory.CreateDirectory(store.Pictures);
            foreach (var name in new[] { "tape-t-1.jpg", "tape-t-2.jpg", "notes.txt" })
                File.WriteAllText(Path.Combine(store.Pictures, name), "");
            var tape = Empty.Add([Song("a", 200)]).Tape with { Cover = "tape-t-2.jpg", Look = TapeCover.Picture, Note = "hi" };
            Assert.True(store.Put(tape));
            Assert.Equal(["notes.txt", "tape-t-2.jpg"], Directory.GetFiles(store.Pictures).Select(Path.GetFileName).Order());
            var back = new Mixtapes(dir).Find("t")!;
            Assert.Equal(("Tape", "hi", 60, TapeCover.Picture, "a"), (back.Name, back.Note, back.Minutes, back.Look, back.SideA[0].Title));
            Assert.True(back.ChangedAt > 0);
            Assert.True(store.Remove("t"));
            Assert.Empty(new Mixtapes(dir).All);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Out_of_range_remove_and_turn_do_not_throw()
    {
        var tape = Empty.Add([Song("a", 200)]).Tape;
        Assert.Same(tape, tape.Remove(false, -1));
        Assert.Same(tape, tape.Remove(false, 1));
        Assert.Null(tape.Turn(false, -1));
        Assert.Null(tape.Turn(false, 1));
        Assert.Null(tape.Turn(true, 0));
    }

    [Fact]
    public void JCard_html_includes_title_sides_durations_and_encodes_tracks()
    {
        var tape = (Empty with { Name = "Summer <Mix> & \"Hits\"", Note = "For <Alex> & Co." })
            .Add([Song("Track <1> & Only", 185), Song("Side B <Song>", 240)])
            .Tape;
        // Move second song to Side B explicitly so both Side A and Side B have tracks
        var onB = tape.Turn(false, 1)!;
        var html = onB.ToJCardHtml();

        Assert.Contains("Summer &lt;Mix&gt; &amp; &quot;Hits&quot;", html);
        Assert.DoesNotContain("Summer <Mix>", html);
        Assert.Contains("For &lt;Alex&gt; &amp; Co.", html);
        Assert.Contains("Side A", html);
        Assert.Contains("Side B", html);
        Assert.Contains("Track &lt;1&gt; &amp; Only", html);
        Assert.Contains("Side B &lt;Song&gt;", html);
        Assert.Contains("3:05", html);
        Assert.Contains("4:00", html);
        Assert.Contains("7:05", html);
    }

    [Fact]
    public void FromPlaylist_packs_side_a_and_b_and_AllEntries_round_trips_order()
    {
        Track[] tracks =
        [
            Song("a", 1000),
            Song("b", 700),
            Song("c", 900),
            Song("d", 800),
            Song("e", 500), // exceeds C60 Side B (1800s)
        ];

        var tape = Mixtape.FromPlaylist("Road Trip", tracks, minutes: 60);

        Assert.Equal("Road Trip", tape.Name);
        Assert.Equal(60, tape.Minutes);
        Assert.Equal(["a", "b"], Titles(tape.SideA));
        Assert.Equal(["c", "d"], Titles(tape.SideB));
        Assert.Equal(["a", "b", "c", "d"], Titles(tape.AllEntries()));
    }
}
