using DiscusDesktop.Core;
using DiscusDesktop.Core.AmLyrics;

namespace DiscusDesktop.Tests;

public class LyricPiecesTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void WordTimes_CutTheLine_AndCoverAllOfIt()
    {
        var line = new LyricLine(S(0), "- Oh no", [new(2, S(0.5)), new(5, S(2.5)), new(7, S(2.7))]);
        Assert.Equal<LyricPiece>([new(0, 2, 0, 500, true), new(2, 5, 500, 2500, true), new(5, 7, 2500, 2700, true)], LyricPieces.Cut(line, S(9)));
    }

    [Fact]
    public void WithoutWordTimes_TheWordsShareTheLine()
    {
        Assert.Equal<LyricPiece>([new(0, 3, 1000, 1342, false), new(3, 5, 1342, 1570, false)], LyricPieces.Cut(new LyricLine(S(1), "ab cd"), S(1.6))); // 95% of the gap
        Assert.Equal(130, LyricPieces.Cut(new LyricLine(S(0), "a"), S(60))[0].To); // no crawling through a pause
        Assert.Equal(130, LyricPieces.Cut(new LyricLine(S(0), "a"), null)[0].To); // the last line
        Assert.True(LyricPieces.Cut(new LyricLine(S(0), ""), null).Count == 0);
    }

    [Fact]
    public void Lines_EndWithTheirLastWord_OrWithTheNextLine()
    {
        var times = LyricPieces.Times([new LyricLine(S(1), "so long", [new(0, S(1)), new(3, S(2)), new(7, S(4))]), new LyricLine(S(6), "on"), new LyricLine(S(9), "end")]);
        Assert.Equal<SungLine>([new(1000, 4000, true), new(6000, 9000, false), new(9000, 14000, false)], times);
    }

    [Fact]
    public void Breaks_AreShown_OnlyWhereTheLyricsTellNobodySings()
    {
        var held = new LyricLine(S(10), "so long", [new(0, S(10)), new(7, S(12))]);
        var lyrics = new Lyrics([held, new LyricLine(S(20), "after"), new LyricLine(S(40), "much later"), new LyricLine(S(42), ""), new LyricLine(S(50), "last")], true).WithBreaks();
        Assert.Equal<(double, bool)>(
            [(0, true), (10, false), (12, true), (20, false), (40, false), (42, true), (50, false)], // "after" may be held for all we know
            lyrics.Lines.Select(l => (l.Time!.Value.TotalSeconds, l.IsBreak)));

        var early = new Lyrics([new LyricLine(S(2), "a"), new LyricLine(S(4), ""), new LyricLine(S(6), "b")], true).WithBreaks();
        Assert.True(early.Lines.All(l => !l.IsBreak) && early.Lines.Count == 2);
        var plain = Lyrics.FromPlain("a\n\nb")!;
        Assert.Same(plain, plain.WithBreaks());
    }
}
