using System.Diagnostics;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public class FindTests
{
    private static FindEntry Entry(string name, string detail = "", string extra = "") => new(name, detail, name, extra);

    private static string[] Names(string query, params FindEntry[] entries) => Finder.Best(entries, query, 10).Select(e => e.Name).ToArray();

    [Fact]
    public void Ranks_exact_then_start_then_word_then_inside_then_detail()
    {
        var found = Names("blue", Entry("Kind", "Blue Band"), Entry("Untrueblue"), Entry("Kind of Blue"), Entry("Blue Train"), Entry("Blue"), Entry("Red"));
        Assert.Equal(["Blue", "Blue Train", "Kind of Blue", "Untrueblue", "Kind"], found);
    }

    [Fact]
    public void Ignores_case_accents_and_punctuation_and_needs_every_word()
    {
        Assert.Equal(["Jóga"], Names("BJORK joga", Entry("Jóga", "Björk"), Entry("Jóga", "Someone else")));
        Assert.Equal(["Don't Stop"], Names("dont stop", Entry("Don't Stop")));
        Assert.Empty(Names("stop go", Entry("Don't Stop")));
        Assert.Empty(Names("   ", Entry("Anything")));
    }

    [Fact]
    public void A_name_of_symbols_is_found_as_typed_and_nothing_else_is()
    {
        Assert.Equal(["+"], Names("+", Entry("+", "Ed Sheeran"), Entry("Divide")));
    }

    [Theory]
    [InlineData("tnt", "T.N.T.", "AC/DC")]
    [InlineData("acdc tnt", "T.N.T.", "AC/DC")]
    [InlineData("ac/dc", "Thunderstruck", "ACDC")]
    [InlineData("jayz", "99 Problems", "JAY-Z")]
    [InlineData("jay z 99", "99 Problems", "JAY-Z")]
    [InlineData("kesha", "Tik Tok", "Ke$ha")]
    [InlineData("rem", "Losing My Religion", "R.E.M.")]
    [InlineData("guns and roses", "Paradise City", "Guns N' Roses")]
    [InlineData("the smiths", "Ask", "Smiths")]
    [InlineData("earth wind and fire", "September", "Earth, Wind & Fire")]
    [InlineData("royksopp", "Eple", "R\u00f6yksopp")]
    [InlineData("mo lean on", "Lean On", "M\u00d8")]
    [InlineData("\u2018dont\u2019", "Don\u2019t Stop", "")]
    public void Finds_names_however_their_marks_and_small_words_are_typed(string typed, string title, string artist)
    {
        Assert.Equal([title], Names(typed, Entry(title, artist), Entry("Something Else", "Nobody")));
    }

    [Fact]
    public void A_name_typed_without_its_marks_ranks_as_the_name()
    {
        Assert.Equal(["T.N.T.", "The TNT Song"], Names("tnt", Entry("The TNT Song"), Entry("T.N.T.")));
        Assert.Equal(["The The"], Names("the", Entry("The The"), Entry("Blue"))); // only small words: they count after all
    }

    [Theory]
    [InlineData("beyonse", "Beyonc\u00e9")]
    [InlineData("radiohaed", "Radiohead")]
    [InlineData("levvy", "Levy")]
    [InlineData("metalica", "Metallica")]
    [InlineData("nirvanna", "Nirvana")]
    [InlineData("radiohed cree", "Radiohead Creep")] // still typing the second word
    public void Closest_forgives_a_slip(string typed, string name)
    {
        Assert.Empty(Names(typed, Entry(name)));
        Assert.Equal([name], Finder.Closest([Entry("Blur"), Entry(name), Entry("Rancid")], typed, 5).Select(e => e.Name));
    }

    [Fact]
    public void Closest_does_not_guess_at_short_words_or_far_ones()
    {
        Assert.Empty(Finder.Closest([Entry("Hurt"), Entry("Halo"), Entry("Cat")], "hxxt", 5));
        Assert.Empty(Finder.Closest([Entry("Cat")], "cut", 5));
        Assert.Empty(Finder.Closest([Entry("Cat")], "  ", 5));
    }

    [Fact]
    public void A_song_is_not_found_by_where_it_is_kept()
    {
        var song = new Track { Id = "1", Title = "Blue", Artist = "Ann feat. Ben", Album = "Sky", Genre = "Folk", Year = 1971, Source = TrackSource.Server, PlaybackUri = "" };
        Assert.Empty(Finder.Best([FindEntry.Of(song)], "server", 5));
        foreach (var typed in new[] { "folk", "1971", "sky ben", "ann blue" })
            Assert.Single(Finder.Best([FindEntry.Of(song)], typed, 5));
    }

    [Fact]
    public void Hidden_words_find_but_are_not_shown()
    {
        Assert.Equal(["Crossfade"], Names("fade between", Entry("Crossfade", "Settings, Playback", "fade between songs")));
    }

    [Fact]
    public void Lyrics_give_the_line_that_matched()
    {
        var lyrics = new LyricText("Walking down the quiet road\nStreetlights hum a low refrain\n\nCarry me home");
        Assert.Equal("Streetlights hum a low refrain", lyrics.Line("streetlights HUM"));
        Assert.Equal("Walking down the quiet road", lyrics.Line("road streetlights")); // over two lines
        Assert.Null(lyrics.Line("oad"));                                               // not from inside a word
        Assert.Null(lyrics.Line("me"));                                                // too short to mean anything
        Assert.True(new LyricText("\n \n").IsEmpty);
    }

    [Fact]
    public void Stays_fast_over_a_big_library()
    {
        var songs = Enumerable.Range(0, 20_000).Select(i => Entry($"Song number {i}", $"Artist {i % 300} · Album {i % 1200}")).ToList();
        var clock = Stopwatch.StartNew();
        foreach (var query in new[] { "s", "so", "song", "song number 19999", "album 77", "nothing at all" })
            Finder.Best(songs, query, 8);
        Assert.True(clock.ElapsedMilliseconds < 1500, $"six searches took {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        Finder.Closest(songs, "artits nubmer", 8);
        Assert.True(clock.ElapsedMilliseconds < 1000, $"a forgiving search took {clock.ElapsedMilliseconds} ms");
    }
}
