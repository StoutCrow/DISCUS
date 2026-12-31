namespace DiscusDesktop.Core;

/// <summary>One word while it is being timed: characters Start to End of its line, sung From to To (ms).</summary>
public readonly record struct TimingWord(int Line, int Start, int End, double From, double To, bool Timed, bool Changed);

/// <summary>Lyrics while the user times them by hand. Lines the user never touches keep their own word times.</summary>
public sealed class LyricTiming
{
    private const double MsPerLetter = 130; // an untimed word's length, as lines without word times are shared out
    private const double HeldAfterMs = 250, RunsOnMs = 1500;

    private readonly IReadOnlyList<LyricLine> _lines;
    private TimingWord[] _words;
    private readonly Stack<TimingWord[]> _undo = new();

    public LyricTiming(Lyrics lyrics)
    {
        _lines = lyrics.Lines;
        var words = new List<TimingWord>();
        for (var l = 0; l < _lines.Count; l++)
        {
            var line = _lines[l];
            var text = line.Text;
            var pieces = LyricPieces.Cut(line, l + 1 < _lines.Count ? _lines[l + 1].Time : null);
            for (var a = 0; a < text.Length;)
            {
                if (char.IsWhiteSpace(text[a]))
                {
                    a++;
                    continue;
                }
                var b = a;
                while (b < text.Length && !char.IsWhiteSpace(text[b]))
                    b++;
                var from = At(pieces, a, a);
                words.Add(new(l, a, b, from ?? 0, Math.Max(from ?? 0, At(pieces, b - 1, b) ?? 0), from is not null, false));
                a = b;
            }
        }
        _words = [.. words];
    }

    public IReadOnlyList<TimingWord> Words => _words;
    public IReadOnlyList<LyricLine> Lines => _lines;
    public bool Complete => _words.All(w => w.Timed);
    public bool Changed => _words.Any(w => w.Changed);

    /// <summary>A copy of the words, to tell later whether anything differs.</summary>
    public TimingWord[] Snapshot() => (TimingWord[])_words.Clone();
    public bool CanUndo => _undo.Count > 0;

    public string TextOf(int word) => _lines[_words[word].Line].Text[_words[word].Start.._words[word].End];

    // when character `inside` is reached: the time at position `at` within the piece that holds it
    private static double? At(IReadOnlyList<LyricPiece> pieces, int inside, int at)
    {
        foreach (var p in pieces)
            if (inside >= p.Start && inside < p.End)
                return p.From + (p.To - p.From) * (at - p.Start) / (p.End - p.Start);
        return null;
    }

    /// <summary>The word starts now.</summary>
    public void Tap(int word, double ms)
    {
        Remember();
        ms = Math.Max(0, ms);
        var w = _words[word];
        _words[word] = w with { From = ms, To = ms + (w.End - w.Start) * MsPerLetter, Timed = true, Changed = true };
        // the word before runs on to this one, unless there was a pause or its note was held
        if (word > 0 && _words[word - 1] is { Timed: true, Changed: true } before && ms - before.To is > 0 and < RunsOnMs
            && before.To == before.From + (before.End - before.Start) * MsPerLetter)
            _words[word - 1] = before with { To = ms };
        KeepBefore(word);
    }

    /// <summary>The key was held: the note lasts until it was let go.</summary>
    public void Release(int word, double ms)
    {
        var w = _words[word];
        if (w.Timed && ms - w.From > HeldAfterMs)
            _words[word] = w with { To = ms }; // part of the tap's undo step
    }

    /// <summary>A whole line starts now; its words keep their pace.</summary>
    public void TapLine(int line, double ms)
    {
        var first = Array.FindIndex(_words, w => w.Line == line);
        if (first < 0)
            return;
        Remember();
        ms = Math.Max(0, ms);
        var was = _words[first];
        var next = ms;
        for (var i = first; i < _words.Length && _words[i].Line == line; i++)
        {
            var w = _words[i];
            var from = was.Timed && w.Timed ? ms + (w.From - was.From) : next;
            var length = w.Timed ? w.To - w.From : (w.End - w.Start) * MsPerLetter;
            _words[i] = w with { From = Math.Max(0, from), To = Math.Max(0, from + length), Timed = true, Changed = true };
            next = from + length;
        }
        KeepBefore(first);
    }

    /// <summary>Moves one word, or with all every timed word, earlier (negative) or later.</summary>
    public void Nudge(int word, double delta, bool all = false)
    {
        if (!all && !_words[word].Timed)
            return;
        Remember();
        for (var i = all ? 0 : word; i < (all ? _words.Length : word + 1); i++)
            if (_words[i] is { Timed: true } w)
                _words[i] = w with { From = Math.Max(0, w.From + delta), To = Math.Max(0, w.To + delta), Changed = true };
        if (!all)
            KeepBefore(word);
    }

    public void Undo()
    {
        if (_undo.Count > 0)
            _words = _undo.Pop();
    }

    private void Remember() => _undo.Push((TimingWord[])_words.Clone());

    // nothing earlier in the song may start or end after this word starts: the user's time wins
    private void KeepBefore(int word)
    {
        var at = _words[word].From;
        // a later word left behind by this one is no longer where the user wants it: it moves on in Build
        for (var i = word + 1; i < _words.Length; i++)
            if (_words[i] is { Timed: true } w && w.From < at)
                _words[i] = w with { Changed = false };
        for (var i = word - 1; i >= 0; i--)
            if (_words[i] is { Timed: true } w && (w.From > at || w.To > at))
                _words[i] = w with { From = Math.Min(w.From, at), To = Math.Min(w.To, at), Changed = true };
    }

    /// <summary>The lyrics as they stand. Lines with a word not yet timed are left out, so save only when <see cref="Complete"/>.</summary>
    public Lyrics Build()
    {
        var result = new List<LyricLine>();
        var floor = 0.0; // the latest start the user set; what follows may not come before it
        double pushed = 0, push = 0; // where a run of old times that had to move has got to, and by how much
        var last = TimeSpan.Zero;
        var i = 0;
        for (var l = 0; l < _lines.Count; l++)
        {
            var line = _lines[l];
            var mine = new List<TimingWord>();
            var moved = false;
            for (; i < _words.Length && _words[i].Line == l; i++)
            {
                var w = _words[i];
                if (w.Changed && w.From >= pushed)
                    (floor, pushed, push, moved) = (Math.Max(floor, w.From), 0, 0, true);
                else if (w.Timed && (w.From < floor || w.From < pushed))
                {
                    // old times that now come too early move on together, keeping their pace, until the song catches up
                    if (push == 0)
                        push = floor - w.From;
                    var from = Math.Max(w.From + push, Math.Max(floor, pushed));
                    (w, pushed, moved) = (w with { From = from, To = Math.Max(from, w.To + push) }, from, true);
                    floor = Math.Min(floor, from);
                }
                else
                    push = 0;
                mine.Add(w);
            }
            if (mine.Count == 0)
            {
                // an empty line marks a silence: it stays where it was, but not before what came ahead of it
                if (line.Time is { } silence)
                    result.Add(line with { Time = last = silence > last ? silence : last });
                continue;
            }
            if (mine.Any(w => !w.Timed))
                continue;
            var built = !moved && line.Words is { Count: > 0 } && line.Time is not null ? line : new LyricLine(Span(mine[0].From), line.Text,
                mine.Select(w => new LyricWord(w.Start, Span(w.From), Span(w.To))).ToList());
            result.Add(built);
            last = built.Time!.Value;
        }
        return new Lyrics(result, true) { Credit = "timed by you" };
    }

    private static TimeSpan Span(double ms) => TimeSpan.FromMilliseconds(Math.Round(ms));
}
