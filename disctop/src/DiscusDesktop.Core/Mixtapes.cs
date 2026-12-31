namespace DiscusDesktop.Core;

/// <summary>What the card in the case shows.</summary>
public enum TapeCover
{
    Stripes,
    Songs,
    Picture,
}

/// <summary>Songs on two sides, each half the length of a real tape. Shared with the phone app: docs/mixtapes.md.</summary>
public sealed record Mixtape
{
    /// <summary>The lengths tapes were sold in, both sides together.</summary>
    public static readonly int[] Lengths = [46, 60, 90, 120];

    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Note { get; init; } = "";
    public int Minutes { get; init; } = 90;
    public string Color { get; init; } = Customise.Accents[1].Hex;
    public TapeCover Look { get; init; }

    /// <summary>The person's own picture and the finished cover: file names in the tapes folder beside the settings.</summary>
    public string? Picture { get; init; }
    public string? Cover { get; init; }

    /// <summary>Milliseconds since 1970, UTC.</summary>
    public long ChangedAt { get; init; }

    public IReadOnlyList<QueueStore.Entry> SideA { get; init; } = [];
    public IReadOnlyList<QueueStore.Entry> SideB { get; init; } = [];

    public double SideSeconds => Minutes * 30;

    public IReadOnlyList<QueueStore.Entry> Side(bool b) => b ? SideB : SideA;

    public Mixtape With(bool b, IReadOnlyList<QueueStore.Entry> songs) => b ? this with { SideB = songs } : this with { SideA = songs };

    /// <summary>Seconds still free on a side; below zero when it is over, after a change to a shorter tape.</summary>
    public double Left(bool b) => SideSeconds - Side(b).Sum(s => s.Seconds);

    private static string Key(QueueStore.Entry e) => SongMix.SongKey(e.ToTrack());

    private HashSet<string> Keys() => SideA.Concat(SideB).Select(Key).ToHashSet();

    /// <summary>Records songs in their order: on side A while they fit, then on side B. Once one has gone on side B the rest
    /// follow it there, so an album is not mixed up.</summary>
    /// <returns>The tape, how many went on, how many had no room, and how many were on it already.</returns>
    public (Mixtape Tape, int Added, int NoRoom, int Already) Add(IEnumerable<Track> songs)
    {
        var (tape, onB, added, noRoom, already) = (this, false, 0, 0, 0);
        var keys = Keys();
        foreach (var song in songs)
        {
            var entry = QueueStore.Entry.From(song);
            if (keys.Contains(Key(entry)))
            {
                already++;
                continue;
            }
            var onA = !onB && entry.Seconds <= tape.Left(false);
            if (!onA && entry.Seconds > tape.Left(true))
            {
                noRoom++;
                continue;
            }
            onB = !onA;
            keys.Add(Key(entry));
            tape = tape.With(onB, [.. tape.Side(onB), entry]);
            added++;
        }
        return (tape, added, noRoom, already);
    }

    /// <summary>Fills what is free on both sides from <paramref name="songs"/>, and never over the end.</summary>
    public Mixtape Fill(IEnumerable<Track> songs)
    {
        var keys = Keys();
        var pool = songs.Where(t => t.Duration > TimeSpan.Zero).Select(QueueStore.Entry.From).Where(e => keys.Add(Key(e))).ToList();
        var tape = this;
        foreach (var b in new[] { false, true })
        {
            var picked = Fit(pool, tape.Left(b));
            tape = tape.With(b, [.. tape.Side(b), .. picked]);
            var gone = picked.ToHashSet<QueueStore.Entry>(ReferenceEqualityComparer.Instance);
            pool.RemoveAll(gone.Contains);
        }
        return tape;
    }

    /// <summary>Songs in their order until ten minutes are free; those are closed with the set of the next songs that comes
    /// nearest to the end.</summary>
    // shortcut: the closing set is looked for in the next 60 songs, raise it if sides end with a gap in big libraries
    private static List<QueueStore.Entry> Fit(List<QueueStore.Entry> pool, double free)
    {
        var picked = new List<QueueStore.Entry>();
        var at = 0;
        for (; at < pool.Count && free > 600; at++)
            if (pool[at].Seconds <= free)
            {
                picked.Add(pool[at]);
                free -= pool[at].Seconds;
            }
        var room = (int)Math.Floor(Math.Max(0, free));
        var next = pool.Skip(at).Where(e => e.Seconds <= room).Take(60).ToList();
        var last = new int[room + 1]; // for each length in seconds, the song that first made it up; -1 is not made up
        Array.Fill(last, -1);
        for (var i = 0; i < next.Count; i++)
        {
            var length = (int)Math.Ceiling(next[i].Seconds);
            for (var s = room; s >= length; s--)
                if (last[s] < 0 && (s == length || last[s - length] >= 0))
                    last[s] = i;
        }
        var closing = new List<int>();
        for (var s = Array.FindLastIndex(last, i => i >= 0); s > 0; s -= (int)Math.Ceiling(next[closing[^1]].Seconds))
            closing.Add(last[s]);
        closing.Reverse();
        picked.AddRange(closing.Select(i => next[i]));
        return picked;
    }

    /// <summary>Moves the song at <paramref name="from"/> by <paramref name="by"/> places on its side.</summary>
    public Mixtape Move(bool b, int from, int by)
    {
        var songs = Side(b).ToList();
        if (from < 0 || from >= songs.Count || from + by < 0 || from + by >= songs.Count)
            return this;
        var song = songs[from];
        songs.RemoveAt(from);
        songs.Insert(from + by, song);
        return With(b, songs);
    }

    public Mixtape Remove(bool b, int at)
    {
        var songs = Side(b);
        return at < 0 || at >= songs.Count ? this : With(b, songs.Where((_, i) => i != at).ToList());
    }

    /// <summary>Puts a song at the end of the other side; null when it does not fit there.</summary>
    public Mixtape? Turn(bool b, int at)
    {
        var songs = Side(b);
        if (at < 0 || at >= songs.Count)
            return null;
        var song = songs[at];
        return song.Seconds > Left(!b) ? null : Remove(b, at).With(!b, [.. Side(!b), song]);
    }

    /// <summary>Returns combined Side A and Side B entries in playback order.</summary>
    public IReadOnlyList<QueueStore.Entry> AllEntries() => [.. SideA, .. SideB];

    /// <summary>Creates a new mixtape from a playlist, packing Side A then Side B up to the tape length.</summary>
    public static Mixtape FromPlaylist(string name, IReadOnlyList<Track> tracks, int minutes = 60)
    {
        var tape = new Mixtape
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(name) ? "Mixtape" : name.Trim(),
            Minutes = minutes > 0 ? minutes : 60,
        };
        return tape.Add(tracks).Tape;
    }

    /// <summary>Formats a self-contained printable HTML cassette J-Card with Side A and Side B tracklists and fold lines.</summary>
    public string ToJCardHtml()
    {
        static string E(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        static string Fmt(double seconds)
        {
            var total = Math.Max(0, (int)Math.Round(seconds));
            var ts = TimeSpan.FromSeconds(total);
            return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}" : $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
        }

        var accent = Color.StartsWith('#') && (Color.Length is 4 or 7 or 9) && Color[1..].All(Uri.IsHexDigit)
            ? Color
            : "#8A4A1F";
        var sideASeconds = SideA.Sum(s => s.Seconds);
        var sideBSeconds = SideB.Sum(s => s.Seconds);
        var totalSeconds = sideASeconds + sideBSeconds;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\">");
        sb.AppendLine($"<title>{E(Name)} — Cassette J-Card</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("@page { margin: 12mm; }");
        sb.AppendLine("* { box-sizing: border-box; }");
        sb.AppendLine("body { font-family: 'Segoe UI', system-ui, sans-serif; color: #1b1a18; background: #f5f2eb; margin: 0; padding: 20px; }");
        sb.AppendLine(".no-print { max-width: 720px; margin: 0 auto 18px; display: flex; align-items: center; justify-content: space-between; gap: 12px; font-size: 13px; color: #4a4742; }");
        sb.AppendLine(".no-print button { padding: 7px 14px; font-size: 13px; border: 1px solid #c9c3b8; border-radius: 6px; background: #fff; cursor: pointer; font-weight: 600; }");
        sb.AppendLine(".sheet { max-width: 180mm; margin: 0 auto; background: #fff; padding: 10mm; border: 1px solid #ddd6ca; }");
        sb.AppendLine(".jcard { display: flex; width: 104mm; height: 101.5mm; border: 1px solid #222; background: #fff; margin: 0 auto 10mm; }");
        sb.AppendLine(".flap { width: 26mm; height: 100%; border-right: 1px dashed #888; padding: 4mm 3mm; display: flex; flex-direction: column; justify-content: space-between; font-size: 7.5pt; }");
        sb.AppendLine(".spine { width: 13mm; height: 100%; border-right: 1px dashed #888; display: flex; align-items: center; justify-content: center; position: relative; overflow: hidden; }");
        sb.AppendLine($".spine-bar {{ position: absolute; top: 0; left: 0; right: 0; height: 6mm; background: {accent}; }}");
        sb.AppendLine(".spine-text { writing-mode: vertical-rl; transform: rotate(180deg); font-weight: 700; font-size: 9pt; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-height: 84mm; }");
        sb.AppendLine(".front { width: 65mm; height: 100%; padding: 6mm 5mm; display: flex; flex-direction: column; justify-content: space-between; position: relative; }");
        sb.AppendLine($".front-stripe {{ height: 4mm; background: {accent}; margin-bottom: 4mm; border-radius: 1mm; }}");
        sb.AppendLine(".front-title { font-size: 14pt; font-weight: 700; line-height: 1.2; margin: 0 0 2mm; word-break: break-word; }");
        sb.AppendLine(".front-note { font-size: 8.5pt; color: #555; margin: 0; word-break: break-word; }");
        sb.AppendLine(".front-meta { font-size: 8pt; color: #555; border-top: 1px solid #e0dcd3; padding-top: 2.5mm; display: flex; justify-content: space-between; }");
        sb.AppendLine(".tracks-panel { border-top: 1px dashed #888; padding-top: 5mm; display: grid; grid-template-columns: 1fr 1fr; gap: 6mm; font-size: 8.5pt; }");
        sb.AppendLine(".side h2 { font-size: 9.5pt; margin: 0 0 2mm; padding-bottom: 1.5mm; border-bottom: 1.5px solid #1b1a18; display: flex; justify-content: space-between; }");
        sb.AppendLine(".side ol { margin: 0; padding: 0; list-style: none; }");
        sb.AppendLine(".side li { display: flex; justify-content: space-between; gap: 6px; padding: 1.2mm 0; border-bottom: 1px dotted #ddd; }");
        sb.AppendLine(".track-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }");
        sb.AppendLine(".track-artist { color: #666; }");
        sb.AppendLine(".track-time { color: #555; font-variant-numeric: tabular-nums; flex-shrink: 0; }");
        sb.AppendLine("@media print { body { background: #fff; padding: 0; } .no-print { display: none; } .sheet { border: none; padding: 0; margin: 0; } }");
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"no-print\">");
        sb.AppendLine("<span>Print at 100% scale (no fit-to-page). Cut along the solid border and fold on the dashed lines.</span>");
        sb.AppendLine("<button type=\"button\" onclick=\"window.print()\">Print J-Card</button>");
        sb.AppendLine("</div>");
        sb.AppendLine("<div class=\"sheet\">");
        sb.AppendLine("  <div class=\"jcard\">");
        sb.AppendLine("    <div class=\"flap\">");
        sb.AppendLine($"      <div><strong>C{Minutes}</strong><br>{E(Note)}</div>");
        sb.AppendLine($"      <div>Side A: {Fmt(sideASeconds)}<br>Side B: {Fmt(sideBSeconds)}<br>Total: {Fmt(totalSeconds)}</div>");
        sb.AppendLine("    </div>");
        sb.AppendLine("    <div class=\"spine\">");
        sb.AppendLine("      <div class=\"spine-bar\"></div>");
        sb.AppendLine($"      <div class=\"spine-text\">{E(Name)} &middot; C{Minutes}</div>");
        sb.AppendLine("    </div>");
        sb.AppendLine("    <div class=\"front\">");
        sb.AppendLine("      <div>");
        sb.AppendLine("        <div class=\"front-stripe\"></div>");
        sb.AppendLine($"        <h1 class=\"front-title\">{E(Name)}</h1>");
        if (!string.IsNullOrWhiteSpace(Note))
            sb.AppendLine($"        <p class=\"front-note\">{E(Note)}</p>");
        sb.AppendLine("      </div>");
        sb.AppendLine($"      <div class=\"front-meta\"><span>C{Minutes}</span><span>{SideA.Count + SideB.Count} tracks &middot; {Fmt(totalSeconds)}</span></div>");
        sb.AppendLine("    </div>");
        sb.AppendLine("  </div>");
        sb.AppendLine("  <div class=\"tracks-panel\">");

        void AppendSide(string label, IReadOnlyList<QueueStore.Entry> songs, double seconds)
        {
            sb.AppendLine("    <div class=\"side\">");
            sb.AppendLine($"      <h2><span>{E(label)}</span><span>{Fmt(seconds)}</span></h2>");
            sb.AppendLine("      <ol>");
            for (var i = 0; i < songs.Count; i++)
            {
                var song = songs[i];
                var artistPart = string.IsNullOrWhiteSpace(song.Artist) ? "" : $" <span class=\"track-artist\">&mdash; {E(song.Artist)}</span>";
                sb.AppendLine($"        <li><span class=\"track-name\">{i + 1}. {E(song.Title)}{artistPart}</span><span class=\"track-time\">{Fmt(song.Seconds)}</span></li>");
            }
            sb.AppendLine("      </ol>");
            sb.AppendLine("    </div>");
        }

        AppendSide("Side A", SideA, sideASeconds);
        AppendSide("Side B", SideB, sideBSeconds);
        sb.AppendLine("  </div>");
        sb.AppendLine("</div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    /// <summary>Finds the same song among <paramref name="songs"/>, for one whose file or server is not there.</summary>
    public static Func<QueueStore.Entry, Track?> Matcher(IEnumerable<Track> songs)
    {
        var groups = new SongGroups();
        foreach (var t in songs)
            groups.Add(QueueStore.Entry.From(t), t);
        return groups.Find;
    }
}

/// <summary>A tape as it was put on the deck: later changes to it do not touch what is playing.</summary>
public sealed class TapeOn(Mixtape tape, IReadOnlyList<Track> sideA, IReadOnlyList<Track> sideB)
{
    public string Name => tape.Name;
    public string Color => tape.Color;
    public IReadOnlyList<Track> Songs { get; } = [.. sideA, .. sideB];

    /// <summary>Which side is on and how far it has wound, 0 to 1; null when the queue is no longer this tape.</summary>
    public (bool SideB, double Progress)? At(IReadOnlyList<Track> queue, int index, TimeSpan position)
    {
        if (index < 0 || index >= Songs.Count || queue.Count < Songs.Count)
            return null;
        for (var i = 0; i < Songs.Count; i++)
            if (!ReferenceEquals(queue[i], Songs[i]))
                return null;
        var b = index >= sideA.Count;
        var side = b ? sideB : sideA;
        var before = side.Take(b ? index - sideA.Count : index).Sum(t => t.Duration.TotalSeconds);
        var length = Math.Max(tape.SideSeconds, side.Sum(t => t.Duration.TotalSeconds));
        return (b, length <= 0 ? 0 : Math.Clamp((before + position.TotalSeconds) / length, 0, 1));
    }
}

/// <summary>The mixtapes, kept in mixtapes.json beside the settings; their pictures are in the tapes folder there.</summary>
public sealed class Mixtapes
{
    private readonly string _path;
    private readonly List<Mixtape> _tapes = [];
    private readonly bool _unreadable;

    public Mixtapes(string folder)
    {
        _path = Path.Combine(folder, "mixtapes.json");
        Pictures = Path.Combine(folder, "tapes");
        _tapes.AddRange((KeptJson.Read<List<Mixtape>>(_path, out _unreadable) ?? [])
            .Where(t => t is { Id: not null, Name: not null, SideA: not null, SideB: not null, Minutes: > 0 })
            .Select(t => t with
            {
                SideA = t.SideA.Where(e => e is not null).ToList(),
                SideB = t.SideB.Where(e => e is not null).ToList(),
            }));
    }

    public string Pictures { get; }

    public IReadOnlyList<Mixtape> All => _tapes;

    /// <summary>False when the file is there but could not be read: <see cref="All"/> is then not all there is.</summary>
    public bool Readable => !_unreadable;

    /// <summary>Raised after a change was written.</summary>
    public event Action? Saved;

    public Mixtape? Find(string id) => _tapes.FirstOrDefault(t => t.Id == id);

    /// <summary>Adds the tape, or replaces the one with its id. False when the file could not be written.</summary>
    public bool Put(Mixtape tape)
    {
        tape = tape with { ChangedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        var i = _tapes.FindIndex(t => t.Id == tape.Id);
        if (i < 0)
            _tapes.Insert(0, tape);
        else
            _tapes[i] = tape;
        return Save();
    }

    public bool Remove(string id) => _tapes.RemoveAll(t => t.Id == id) > 0 && Save();

    private bool Save()
    {
        if (_unreadable)
            return false;
        try
        {
            KeptJson.Write(_path, _tapes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        DropOldPictures();
        Saved?.Invoke();
        return true;
    }

    /// <summary>Takes away pictures no tape uses any more. One that is in use somewhere goes the next time.</summary>
    private void DropOldPictures()
    {
        try
        {
            if (!Directory.Exists(Pictures))
                return;
            var used = _tapes.SelectMany(t => new[] { t.Cover, t.Picture }).ToHashSet();
            foreach (var file in Directory.GetFiles(Pictures, "tape-*").Where(f => !used.Contains(Path.GetFileName(f))))
                File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
