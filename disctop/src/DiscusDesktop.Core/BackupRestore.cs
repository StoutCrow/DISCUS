using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>What a restore does, or would do, to one kind of thing. <see cref="Problem"/>: it cannot be touched here, and why.</summary>
public sealed record RestoreRow(string Kind, string Name, int New, int Different, int NotFound, string? Problem = null);

/// <param name="Kinds">The kinds the person left ticked.</param>
/// <param name="UseBackup">Where the same thing is here but different, take the backup's.</param>
public sealed record RestoreChoices(List<string> Kinds, bool UseBackup);

/// <summary>Puts a backup back into a settings folder. Everything here keeps its things in memory while the app runs, so the
/// files are only changed at the next start, before anything has read them: <see cref="Stage"/> now, <see cref="RunPending"/> then.
/// The preview and the restore are the same merge, once without writing. Nothing is ever taken away.</summary>
public static partial class BackupRestore
{
    private static readonly (string Kind, string Name, string Entry)[] Kinds =
    [
        ("likes", "Favorites, likes and ratings on this PC", "likes.json"),
        ("transitions", "Transitions", "made.json"),
        ("smart", "Smart playlists", "made.json"),
        ("tapes", "Mixtapes", "made.json"),
        ("own", "Playlists made on this PC", "made.json"),
        ("remixes", "Remixes", "remixes.json"),
        ("lyrics", "Lyric timings", "lyrics/"),
        ("discs", "Owned discs", "discs.jsonl"),
        ("discDetails", "Details and photos of your discs and shelves", "disc-details.jsonl"),
        ("titles", "Movies, games, books and other shelves", "titles.jsonl"),
        ("titleNotes", "Ratings, statuses and progress on those shelves", "title-notes.jsonl"),
        ("watch", "Your places in movies and shows", "watch.jsonl"),
        ("belongings", "Loans and prices paid", "belongings.jsonl"),
        ("wishes", "Wish list", "wishes.jsonl"),
        ("truck", "Truck list", "truck.jsonl"),
        ("mediaLinks", "Photos, videos and books you linked", "media-links.json"),
        ("diary", "Concerts and events", "diary.jsonl"),
        ("sides", "Record sides", "disc-songs.json"),
        ("photoFilters", "Your photo filters", "photo-filters.json"),
        ("plays", "Listening history", "history.jsonl"),
        ("air", "Radio stations and podcasts", "air.json"),
        ("followed", "Followed playlists", "followed.json"),
        ("settings", "Look, sound and settings", "disctop.json"),
    ];

    private sealed record Ready(string Message);

    private static string Root(string folder) => Path.Combine(folder, "restore");

    // ---- working it out ----

    /// <summary>What a restore would change. Writes nothing.</summary>
    public static List<RestoreRow> Preview(Backup backup, string folder, IReadOnlyList<Track> library) =>
        Merge(backup, folder, library, new RestoreChoices(Kinds.Select(k => k.Kind).ToList(), false), null);

    /// <summary>Works out every ticked kind, and writes the files that change to <paramref name="into"/>, by their place in the settings
    /// folder. Without it nothing is written.</summary>
    private static List<RestoreRow> Merge(Backup backup, string folder, IReadOnlyList<Track> library, RestoreChoices choices, string? into)
    {
        var merge = new Merger(backup, folder, library, choices.UseBackup, into);
        var rows = new List<RestoreRow>();
        foreach (var (kind, name, entry) in Kinds)
        {
            if (!choices.Kinds.Contains(kind) || !(entry.EndsWith('/') ? backup.Names.Any(n => n.StartsWith(entry, StringComparison.Ordinal)) : backup.Has(entry)))
                continue;
            try
            {
                if (merge.Do(kind) is var (added, different, missing))
                    rows.Add(new RestoreRow(kind, name, added, different, missing));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                rows.Add(new RestoreRow(kind, name, 0, 0, 0, ex.Message));
            }
        }
        return rows;
    }

    /// <summary>Finds the songs of a backup among those on this PC.</summary>
    private sealed class Songs
    {
        private readonly string? _music;
        private readonly Dictionary<string, Track> _byPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly SongGroups _groups = new();

        public Songs(IReadOnlyList<Track> library, string? music)
        {
            _music = string.IsNullOrWhiteSpace(music) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(music));
            foreach (var t in library)
            {
                _byPath.TryAdd(t.Id, t);
                _groups.Add(QueueStore.Entry.From(t), t);
            }
        }

        private static QueueStore.Entry Entry(BackupSong s, string id, bool local) => new(id, s.Title, s.Artist, s.Album, null,
            double.IsFinite(s.DurationSec) ? Math.Max(0, s.DurationSec) : 0, local, local ? null : id, null, null, null, null, Mbid: s.Mbid);

        /// <summary>Where the backup says the file is; null when that is not a place inside the music folder.</summary>
        private string? PathOf(BackupSong s)
        {
            if (_music is null || string.IsNullOrWhiteSpace(s.File) || s.File.Contains(':') || Path.IsPathRooted(s.File))
                return null;
            try
            {
                var path = Path.GetFullPath(Path.Combine(_music, s.File));
                return path.StartsWith(_music + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? path : null;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                return null;
            }
        }

        /// <summary>The song on this PC, or null.</summary>
        public QueueStore.Entry? Local(BackupSong s)
        {
            if (PathOf(s) is { } path)
            {
                if (_byPath.TryGetValue(path, out var known))
                    return QueueStore.Entry.From(known);
                if (File.Exists(path))
                    return Entry(s, path, true);
            }
            return _groups.Find(Entry(s, "", true)) is { } t ? QueueStore.Entry.From(t) : null;
        }

        /// <summary>A pointer to the song for things that name songs. One that is not here yet keeps its place and is found once it is.</summary>
        public QueueStore.Entry Point(BackupSong s, ref int missing)
        {
            if (!string.IsNullOrEmpty(s.TrackId))
                return Entry(s, s.TrackId, false);
            if (Local(s) is { } here)
                return here;
            missing++;
            return Entry(s, PathOf(s) ?? "", true);
        }
    }

    private static bool Good(BackupSong? s) => !string.IsNullOrWhiteSpace(s?.Title);

    private static string Text<T>(T value) => JsonSerializer.Serialize(value, Backup.Json);

    private sealed class Merger(Backup backup, string folder, IReadOnlyList<Track> library, bool useBackup, string? into)
    {
        private readonly AppSettings _settings = AppSettings.Load(Path.Combine(folder, "settings.json"));
        private Songs? _songs;

        private Songs Songs => _songs ??= new Songs(library, _settings.MusicFolder);

        private T Read<T>(string file) where T : class, new() => Backup.ReadFile<T>(Path.Combine(folder, file), out var value) ? value!
            : throw new IOException("What is on this PC could not be read, so it is left as it is.");

        private void Write<T>(string file, T value, bool changed)
        {
            if (changed && into is not null)
                KeptJson.Write(Path.Combine(into, file), value);
        }

        private void Copy(string file, byte[] bytes)
        {
            if (into is null)
                return;
            var path = Path.Combine(into, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }

        /// <summary>Null when the backup has nothing of the kind.</summary>
        public (int New, int Different, int NotFound)? Do(string kind) => kind switch
        {
            "likes" => Likes(),
            "transitions" => Transitions(),
            "smart" => Keyed("smart-playlists.json", backup.Items<SmartPlaylist>("made.json", "smartPlaylists")?.Where(l => l is { Id.Length: > 0, Name.Length: > 0 }),
                l => l.Id, Text),
            "tapes" => Tapes(),
            "own" => OwnLists(),
            "sides" => Sides(),
            "photoFilters" => PhotoFilters(),
            "remixes" => Remixes(),
            "lyrics" => Lyrics(),
            "discs" => Discs(wishes: false),
            "discDetails" => DiscDetails(),
            "titles" => backup.Lines<OwnedTitle>("titles.jsonl", "discus-titles") is { } titles
                ? (new OwnedTitles(folder, _settings.HistoryFolder).PutBack(titles, into), 0, 0) : null,
            "titleNotes" => backup.Lines<TitleNote>("title-notes.jsonl", "discus-title-notes") is { } notes
                ? (new TitleNotes(folder, _settings.HistoryFolder).PutBack(notes, into), 0, 0) : null,
            "watch" => backup.Lines<WatchLine>("watch.jsonl", "discus-watch") is { } watched
                ? (new WatchList(folder, _settings.HistoryFolder, recover: false).PutBack(watched, into), 0, 0) : null,
            "belongings" => backup.Lines<BelongingNote>("belongings.jsonl", "discus-belongings") is { } lent
                ? (new Belongings(folder, _settings.HistoryFolder).PutBack(lent, into), 0, 0) : null,
            "wishes" => Discs(wishes: true),
            "truck" => backup.Lines<TruckPick>("truck.jsonl", "discus-truck") is { } picks
                ? (new TruckList(folder, _settings.HistoryFolder).PutBack(picks, into), 0, 0) : null,
            "diary" => Events(),
            "mediaLinks" => Keyed("media-links.json", LinkedMedia(), l => $"{l.Kind}\n{l.Target}\n{l.Asset}", _ => "", new JsonSerializerOptions()),
            "plays" => Plays(),
            "air" => Air(),
            "followed" => Keyed("watchlist.json", FollowedLists(), Backup.FollowedId, _ => ""),
            _ => Settings(),
        };

        private List<MediaLink>? LinkedMedia()
        {
            try
            {
                return backup.Bytes("media-links.json") is { } bytes
                    ? [.. (JsonSerializer.Deserialize<List<MediaLink?>>(bytes) ?? []).OfType<MediaLink>().Where(l => l is { Asset: not null, Kind: not null, Target: not null })] : null;
            }
            catch (JsonException)
            {
                return [];
            }
        }

        private List<JsonObject>? FollowedLists()
        {
            try
            {
                return backup.Bytes("followed.json") is { } bytes ? Backup.Followed(System.Text.Encoding.UTF8.GetString(bytes)) : null;
            }
            catch (JsonException)
            {
                return [];
            }
        }

        /// <summary>A list whose items have a key: those with a new key are added at the end.</summary>
        private (int, int, int)? Keyed<T>(string file, IEnumerable<T>? items, Func<T, string> key, Func<T, string> look, JsonSerializerOptions? json = null) where T : class
        {
            if (items is null)
                return null;
            List<T> here;
            if (json is null)
                here = Read<List<T>>(file);
            else
            {
                try
                {
                    var path = Path.Combine(folder, file);
                    here = File.Exists(path) ? JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), json) ?? [] : [];
                }
                catch (JsonException)
                {
                    throw new IOException("What is on this PC could not be read, so it is left as it is.");
                }
            }
            var (added, different) = (0, 0);
            foreach (var item in items.DistinctBy(key))
            {
                var at = here.FindIndex(h => key(h) == key(item));
                if (at < 0)
                {
                    here.Add(item);
                    added++;
                }
                else if (look(here[at]) != look(item))
                {
                    different++;
                    if (useBackup)
                        here[at] = item;
                }
            }
            if (into is not null && (added > 0 || different > 0 && useBackup))
            {
                Directory.CreateDirectory(into);
                File.WriteAllText(Path.Combine(into, file), JsonSerializer.Serialize(here, json));
            }
            return (added, different, 0);
        }

        private (int, int, int)? Likes()
        {
            var hearted = backup.Items<BackupSong>("likes.json", "device", "hearted");
            var liked = backup.Items<BackupSong>("likes.json", "device", "liked");
            var disliked = backup.Items<BackupSong>("likes.json", "device", "disliked");
            var rated = backup.Items<BackupRating>("likes.json", "device", "ratings");
            if (hearted is null && liked is null && disliked is null && rated is null)
                return null;
            var stars = Read<List<string>>("local-stars.json");
            var marks = Read<Dictionary<string, string>>("taste.json");
            var ratings = Read<Dictionary<string, int>>("local-ratings.json");
            var starred = stars.ToHashSet();
            var (added, different, missing) = (0, 0, 0);
            var (starsChanged, marksChanged, ratingsChanged) = (false, false, false);
            foreach (var s in (hearted ?? []).Where(Good))
            {
                if (Songs.Local(s)?.Id is not { } id)
                    missing++;
                else if (starred.Contains(id))
                    continue;
                else if (marks.ContainsKey(id) && Note(ref different) && !useBackup)
                    continue;
                else
                {
                    if (!marks.ContainsKey(id))
                        added++;
                    starred.Add(id);
                    stars.Add(id);
                    starsChanged = true;
                }
            }
            foreach (var (s, mark) in (liked ?? []).Select(s => (s, "like")).Concat((disliked ?? []).Select(s => (s, "dislike"))).Where(x => Good(x.s)))
            {
                if (Songs.Local(s)?.Id is not { } id)
                    missing++;
                else if (starred.Contains(id) || marks.GetValueOrDefault(id) == mark)
                    continue; // a heart stands in for both
                else if (marks.ContainsKey(id) && Note(ref different) && !useBackup)
                    continue;
                else
                {
                    if (!marks.ContainsKey(id))
                        added++;
                    marks[id] = mark;
                    marksChanged = true;
                }
            }
            foreach (var r in (rated ?? []).Where(r => Good(r.Song) && r.Rating is >= 1 and <= 5))
            {
                if (Songs.Local(r.Song)?.Id is not { } id)
                    missing++;
                else if (ratings.GetValueOrDefault(id) == r.Rating)
                    continue;
                else if (ratings.ContainsKey(id) && Note(ref different) && !useBackup)
                    continue;
                else
                {
                    if (!ratings.ContainsKey(id))
                        added++;
                    ratings[id] = r.Rating;
                    ratingsChanged = true;
                }
            }
            Write("local-stars.json", stars, starsChanged);
            Write("taste.json", marks, marksChanged);
            Write("local-ratings.json", ratings, ratingsChanged);
            return (added, different, missing);

            static bool Note(ref int count)
            {
                count++;
                return true;
            }
        }

        private (int, int, int)? Transitions()
        {
            if (backup.Items<BackupTransition>("made.json", "transitions") is not { } items)
                return null;
            var here = Read<List<Transition>>("transitions.json");
            here.RemoveAll(t => t is not { From: not null, To: not null });
            var songs = new SongGroups();
            var pairs = here.Select(t => (songs.Add(t.From), songs.Add(t.To))).ToList();
            var (added, different, missing) = (0, 0, 0);
            foreach (var t in items.Where(t => Good(t.From) && Good(t.To) && t.OutAt >= 0 && t.InAt >= 0 && t.Length is >= 0 and <= Splice.Longest))
            {
                var item = new Transition(Songs.Point(t.From, ref missing), Songs.Point(t.To, ref missing), t.OutAt, t.InAt, t.Length, t.Always);
                var pair = (From: songs.Add(item.From), songs.Add(item.To));
                var at = pairs.IndexOf(pair);
                // a song has one "always" follower: the one here stays
                if (item.Always && here.Where((h, i) => i != at && h.Always && pairs[i].Item1 == pair.From).Any())
                    item = item with { Always = false };
                if (at < 0)
                {
                    here.Add(item);
                    pairs.Add(pair);
                    added++;
                }
                else if (here[at] is var h && (h.OutAt, h.InAt, h.Length, h.Always) != (item.OutAt, item.InAt, item.Length, item.Always))
                {
                    different++;
                    if (useBackup)
                        here[at] = item;
                }
            }
            Write("transitions.json", here, added > 0 || different > 0 && useBackup);
            return (added, different, missing);
        }

        private static string Look(BackupTape t) => Text(t with { ChangedAt = 0, Cover = null }); // the cover is drawn from the rest

        private (int, int, int)? Tapes()
        {
            if (backup.Items<BackupTape>("made.json", "mixtapes") is not { } items)
                return null;
            var here = Read<List<Mixtape>>("mixtapes.json");
            var (added, different, missing) = (0, 0, 0);
            foreach (var t in items.Where(t => t is { Name.Length: > 0, Minutes: > 0 and <= 1000, SideA: not null, SideB: not null }
                && Backup.Plain($"{t.Id}.jpg", ".jpg") && !string.IsNullOrEmpty(t.Id)).DistinctBy(t => t.Id))
            {
                string? Picture(string? name) => name is not null && Backup.Plain(name, ".jpg", ".png") && backup.Has($"tapes/{name}") ? name : null;
                var unfound = 0;
                var tape = new Mixtape
                {
                    Id = t.Id, Name = t.Name, Note = t.Note ?? "", Minutes = t.Minutes, ChangedAt = t.ChangedAt, Look = Enum.IsDefined(t.Look) ? t.Look : default,
                    Color = t.Color is not null && Colour().IsMatch(t.Color) ? t.Color : Customise.Accents[1].Hex,
                    Cover = Picture(t.Cover), Picture = Picture(t.Picture),
                    SideA = t.SideA.Where(Good).Select(s => Songs.Point(s, ref unfound)).ToList(),
                    SideB = t.SideB.Where(Good).Select(s => Songs.Point(s, ref unfound)).ToList(),
                };
                var at = here.FindIndex(h => h?.Id == t.Id);
                if (at < 0)
                {
                    here.Add(tape);
                    added++;
                    missing += unfound;
                }
                else if (here[at] is { SideA: not null, SideB: not null } old && Look(Backup.Tape(old, _settings.MusicFolder)) != Look(t))
                {
                    different++;
                    if (!useBackup)
                        continue;
                    here[at] = tape;
                    missing += unfound;
                    // the app drops pictures no tape uses, so the old ones go into the copy that undo works from
                    foreach (var name in new[] { old.Cover, old.Picture }.OfType<string>())
                        if (Path.Combine(folder, "tapes", name) is var file && File.Exists(file))
                            Copy($"tapes/{name}", File.ReadAllBytes(file));
                }
                else
                    continue;
                foreach (var name in new[] { tape.Cover, tape.Picture }.OfType<string>())
                    if (!File.Exists(Path.Combine(folder, "tapes", name)))
                        Copy($"tapes/{name}", backup.Bytes($"tapes/{name}")!);
            }
            Write("mixtapes.json", here, added > 0 || different > 0 && useBackup);
            return (added, different, missing);
        }

        private (int, int, int)? OwnLists()
        {
            if (backup.Items<BackupOwnPlaylist>("made.json", "playlists") is not { } items)
                return null;
            var here = Read<List<OwnPlaylist>>("playlists.json");
            var (added, different, missing) = (0, 0, 0);
            foreach (var l in items.Where(l => l is { Id.Length: > 0, Name.Length: > 0, Songs: not null }).DistinctBy(l => l.Id))
            {
                var unfound = 0;
                var list = new OwnPlaylist(l.Id, l.Name, l.ChangedAt, l.Songs.Where(Good).Select(s => Songs.Point(s, ref unfound)).ToList());
                var at = here.FindIndex(h => h?.Id == l.Id);
                if (at < 0)
                {
                    here.Add(list);
                    added++;
                    missing += unfound;
                }
                else if (here[at] is { Songs: not null } old && Text(Backup.Own(old, _settings.MusicFolder) with { ChangedAt = 0 }) != Text(l with { ChangedAt = 0 }))
                {
                    different++;
                    if (!useBackup)
                        continue;
                    here[at] = list;
                    missing += unfound;
                }
            }
            Write("playlists.json", here, added > 0 || different > 0 && useBackup);
            return (added, different, missing);
        }

        private (int, int, int)? Sides()
        {
            if (backup.Get<Dictionary<string, DiscStore.Kept>>("disc-songs.json") is not { } items)
                return null;
            var here = Read<Dictionary<string, DiscStore.Kept>>("disc-songs.json");
            var (added, different) = (0, 0);
            foreach (var (key, kept) in items.Where(i => i.Value is { SideStarts.Count: > 0 }))
            {
                var old = here.GetValueOrDefault(key);
                if (old?.SideStarts is not { } starts)
                {
                    here[key] = old is null ? kept : old with { SideStarts = kept.SideStarts, Songs = kept.Songs };
                    added++;
                }
                else if (old.Songs != kept.Songs || !starts.SequenceEqual(kept.SideStarts!))
                {
                    different++;
                    if (useBackup)
                        here[key] = old with { SideStarts = kept.SideStarts, Songs = kept.Songs };
                }
            }
            Write("disc-songs.json", here, added > 0 || different > 0 && useBackup);
            return (added, different, 0);
        }

        private (int, int, int)? PhotoFilters()
        {
            if (backup.Get<Dictionary<string, PhotoEdit>>("photo-filters.json") is not { } items)
                return null;
            var here = Read<Dictionary<string, PhotoEdit>>("photo-filters.json");
            var (added, different) = (0, 0);
            foreach (var (name, filter) in items.Where(i => i.Value is not null))
            {
                if (!here.TryGetValue(name, out var old))
                {
                    here[name] = filter;
                    added++;
                }
                else if (Text(old) != Text(filter))
                {
                    different++;
                    if (useBackup)
                        here[name] = filter;
                }
            }
            Write("photo-filters.json", here, added > 0 || different > 0 && useBackup);
            return (added, different, 0);
        }

        private (int, int, int)? Remixes()
        {
            if (backup.Items<BackupRemix>("remixes.json", "remixes") is not { } items)
                return null;
            var (added, different, missing) = (0, 0, 0);
            foreach (var r in items.Where(r => r.Clips is not null && r.Name is not null && Backup.Plain(r.Name + RemixFile.Extension, RemixFile.Extension)
                && r.Name.Trim('.', ' ').Length > 0).DistinctBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            {
                var unfound = 0;
                var clips = r.Clips.Where(c => Good(c?.Song) && c.Length > 0 && c.In >= 0)
                    .Select(c => new Clip(Songs.Point(c.Song, ref unfound), c.Lane, c.Start, c.In, c.Length, c.Volume, c.FadeIn, c.FadeOut,
                          Speed: Math.Clamp(c.Speed, 0.5, 2), Pitch: Math.Clamp(c.Pitch, -12, 12), KeepPitch: c.KeepPitch).MovedTo(c.Lane, c.Start)).ToList();
                var file = Path.Combine("remixes", r.Name + RemixFile.Extension);
                if (!File.Exists(Path.Combine(folder, file)))
                    added++;
                else if (RemixFile.Load(Path.Combine(folder, file)) is not { } old || Text(Backup.Remix(r.Name, old, _settings.MusicFolder, RemixFile.Tracks(Path.Combine(folder, file)))) != Text(r))
                {
                    different++;
                    if (!useBackup)
                        continue;
                }
                else
                    continue;
                missing += unfound;
                if (into is not null && RemixFile.Save(Path.Combine(into, file), clips, r.Tracks is { Count: Clip.Lanes } tracks ? [.. tracks] : null) is { } problem)
                    throw new IOException(problem);
            }
            return (added, different, missing);
        }

        private (int, int, int)? DiscDetails()
        {
            if (backup.Lines<DiscDetail>("disc-details.jsonl", "discus-disc-details") is not { } lines)
                return null;
            var added = new DiscDetails(folder, _settings.HistoryFolder).PutBack(lines, into);
            var photos = new ShelfPhotos(folder, _settings.HistoryFolder);
            foreach (var name in backup.Names.Where(n => n.StartsWith("shelf-photos/", StringComparison.Ordinal)).Select(n => n[13..]))
                if (ShelfPhotos.IsName(name) && photos.PathOf(name) is null && backup.Bytes($"shelf-photos/{name}") is { } bytes)
                {
                    Copy(Path.Combine("shelf-photos", name), bytes);
                    added++;
                }
            return (added, 0, 0);
        }

        private (int, int, int)? Events()
        {
            if (backup.Lines<DiaryLine>("diary.jsonl", "discus-diary") is not { } lines)
                return null;
            var diary = new Diary(folder, _settings.HistoryFolder);
            var added = diary.PutBack(lines, into);
            foreach (var line in lines.Where(l => l.What == DiaryLine.PictureLine))
                if (backup.Bytes($"diary-pictures/{line.Picture}") is { } bytes && diary.PicturePath(line) is null
                    && Backup.Plain(line.Picture!, ".jpg"))
                {
                    Copy(Path.Combine("diary-pictures", line.Picture!), bytes);
                    added++;
                }
            return (added, 0, 0);
        }

        private (int, int, int)? Lyrics()
        {
            var (added, different) = (0, 0);
            foreach (var name in backup.Names.Where(n => n.StartsWith("lyrics/", StringComparison.Ordinal)))
            {
                var bytes = backup.Bytes(name)!;
                var text = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
                if (!text.StartsWith(HandLyrics.Mark, StringComparison.Ordinal))
                    continue;
                var file = Path.Combine("lyrics-timed", name[7..]);
                var here = Path.Combine(folder, file);
                if (!File.Exists(here))
                    added++;
                else if (File.ReadAllText(here) != text)
                {
                    different++;
                    if (!useBackup)
                        continue;
                }
                else
                    continue;
                Copy(file, bytes);
            }
            return (added, different, 0);
        }

        private (int, int, int)? Discs(bool wishes)
        {
            var items = backup.Lines<OwnedDisc>(wishes ? "wishes.jsonl" : "discs.jsonl", wishes ? "discus-wishes" : "discus-discs");
            if (items is null)
                return null;
            var put = new OwnedDiscs(folder, _settings.HistoryFolder);
            var codes = wishes ? null : backup.Lines<AlbumBarcodes.Line>("barcodes.jsonl", "discus-barcodes");
            if (into is not null)
                Directory.CreateDirectory(into);
            var (owned, wished) = put.PutBack(wishes ? [] : items, wishes ? items : [], codes ?? [], into);
            return (owned.Count + wished.Count, 0, 0);
        }

        private (int, int, int)? Plays()
        {
            if (backup.Lines<BackupPlay>("history.jsonl", "discus-history") is not { } items)
                return null;
            var path = Path.Combine(folder, "plays.jsonl");
            var here = Backup.ReadPlays(path) ?? throw new IOException("What is on this PC could not be read, so it is left as it is.");
            var lines = new List<string>();
            var missing = 0;
            foreach (var p in items.Where(p => p.StartedAt is > 0 and < 253_000_000_000_000 && !string.IsNullOrWhiteSpace(p.Title) && !here.ContainsKey(p.StartedAt))
                .DistinctBy(p => p.StartedAt).OrderBy(p => p.StartedAt))
            {
                var song = Songs.Point(new BackupSong(p.Title, p.Artist, p.Album, p.DurationSec, p.TrackId, p.Mbid, p.File), ref missing);
                lines.Add(JsonSerializer.Serialize(new PlayHistory.Play(DateTimeOffset.FromUnixTimeMilliseconds(p.StartedAt).LocalDateTime, null, song,
                    p.StartedAt, Math.Max(0, p.PlayedMs), Restored: true)));
            }
            if (into is not null && lines.Count > 0)
            {
                Directory.CreateDirectory(into);
                // before the ones here: when the history is full, the lines at the top go first
                File.WriteAllLines(Path.Combine(into, "plays.jsonl"), lines.Concat(File.Exists(path) ? File.ReadLines(path) : []));
            }
            return (lines.Count, 0, 0); // a play counts without its file
        }

        private (int, int, int)? Air()
        {
            static bool Web(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
            static string? Art(string? url) => Web(url) ? url : null;
            var stations = Keyed("radio.json", backup.Items<Station>("air.json", "stations")?.Where(s => Web(s.Url) && !string.IsNullOrWhiteSpace(s.Name))
                .Select(s => s with { Art = Art(s.Art) }), s => s.Url, _ => "");
            var shows = Keyed("podcasts.json", backup.Items<BackupShow>("air.json", "shows")?.Where(s => Web(s.Feed) && !string.IsNullOrWhiteSpace(s.Title))
                .Select(s => new Show(s.Feed, s.Title, s.Author, Art(s.Art), [], s.Speed is >= 0.5 and <= 3 ? s.Speed : 1)), s => s.Feed, _ => "");
            var progress = backup.Items<BackupProgress>("air.json", "progress");
            if (progress is not null)
            {
                var here = Read<Dictionary<string, EpisodeProgress>>("podcast-progress.json");
                var before = here.Count;
                foreach (var p in progress.Where(p => p is { Feed: not null, Episode: not null } && p.Seconds >= 0))
                    here.TryAdd($"{p.Feed}\n{p.Episode}", new EpisodeProgress(p.Seconds, p.Played));
                Write("podcast-progress.json", here, here.Count > before);
            }
            return stations is null && shows is null ? null : ((stations?.Item1 ?? 0) + (shows?.Item1 ?? 0), 0, 0);
        }

        /// <summary>Settings are replaced, not kept: choosing this kind is choosing the backup's. The two lists of saved things in them only grow.</summary>
        private (int, int, int)? Settings()
        {
            if (backup.Object("disctop.json") is not { } saved)
                return null;
            var path = Path.Combine(folder, "settings.json");
            JsonObject here;
            try
            {
                here = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : JsonSerializer.SerializeToNode(new AppSettings())!.AsObject();
            }
            catch (JsonException)
            {
                throw new IOException("The settings on this PC could not be read, so they are left as they are.");
            }
            var plain = JsonSerializer.SerializeToNode(new AppSettings())!.AsObject();
            var changed = 0;
            foreach (var (name, value) in saved.Where(p => Backup.SettingsSaved.Contains(p.Key) && plain.ContainsKey(p.Key)).ToList())
            {
                if (value is null && plain[name] is not null)
                    continue; // never empty here
                var next = value?.DeepClone();
                if (name is nameof(AppSettings.EqSaved) or nameof(AppSettings.VersionChoices))
                {
                    if (next is not JsonObject added)
                        continue;
                    foreach (var (key, kept) in (here[name] as JsonObject) ?? new JsonObject())
                        if (!useBackup || !added.ContainsKey(key))
                            added[key] = kept?.DeepClone();
                }
                try
                {
                    var read = new JsonObject { [name] = next?.DeepClone() }.Deserialize<AppSettings>();
                    // one unknown choice would make the whole settings file unreadable
                    if (typeof(AppSettings).GetProperty(name)!.GetValue(read) is Enum choice && !Enum.IsDefined(choice.GetType(), choice))
                        continue;
                }
                catch (JsonException)
                {
                    continue; // not something this setting can be
                }
                if (JsonNode.DeepEquals(here.ContainsKey(name) ? here[name] : plain[name], next))
                    continue;
                here[name] = next;
                changed++;
            }
            if (into is not null && changed > 0)
            {
                Directory.CreateDirectory(into);
                here.Deserialize<AppSettings>()!.Save(Path.Combine(into, "settings.json")); // in the words the app itself writes
            }
            return (changed, 0, 0);
        }
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Colour();

    // ---- doing it, at the next start ----

    /// <summary>Keeps the backup and the choices for the next start. An IOException when it cannot be written.</summary>
    public static void Stage(string folder, string backupFile, RestoreChoices choices)
    {
        var pending = Path.Combine(Root(folder), "pending");
        Drop(pending);
        Directory.CreateDirectory(pending);
        File.Delete(Path.Combine(Root(folder), "undo")); // an undo still waiting would go first, and this only at the start after it
        File.Copy(backupFile, Path.Combine(pending, "backup" + Backup.Extension));
        KeptJson.Write(Path.Combine(pending, "choices.json"), choices); // last: without it nothing is done
    }

    /// <summary>Whether the last restore can be taken back on this PC; one that still waits for the next start can be too.</summary>
    public static bool CanUndo(string folder) => Directory.Exists(Path.Combine(Root(folder), "last", "after")) || Directory.Exists(Path.Combine(Root(folder), "pending"));

    /// <summary>Takes the last restore back at the next start, or drops it if it has not been done yet.</summary>
    public static void StageUndo(string folder)
    {
        if (Path.Combine(Root(folder), "pending") is var pending && Directory.Exists(pending))
            Drop(pending);
        else
            File.WriteAllText(Path.Combine(Root(folder), "undo"), "");
    }

    /// <summary>A new restore is about to start: what an older one could be taken back with is no longer the last.</summary>
    public static void Forget(string folder)
    {
        Drop(Path.Combine(Root(folder), "last"));
        Drop(Path.Combine(Root(folder), "pending"));
        if (Directory.Exists(Root(folder)))
            File.Delete(Path.Combine(Root(folder), "undo"));
    }

    /// <summary>Keeps something to tell the person at the next start, together with how the rest went.</summary>
    public static void Remember(string folder, string text)
    {
        Directory.CreateDirectory(Root(folder));
        File.WriteAllText(Path.Combine(Root(folder), "said.txt"), text);
    }

    /// <summary>What was kept to be told, once.</summary>
    public static string? TakeMessage(string folder)
    {
        var file = Path.Combine(Root(folder), "said.txt");
        try
        {
            if (!File.Exists(file))
                return null;
            var text = File.ReadAllText(file);
            File.Delete(file);
            return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether <see cref="RunPending"/> has something to do.</summary>
    public static bool HasPending(string folder) => File.Exists(Path.Combine(Root(folder), "pending", "choices.json"))
        || File.Exists(Path.Combine(Root(folder), "work", "ready.json")) || File.Exists(Path.Combine(Root(folder), "undo"));

    /// <summary>Does what was staged, before the app has read any of its files. Returns what to tell the person, or null when there was nothing.
    /// Stopped half way (a power cut), it goes on where it was at the next start.</summary>
    public static string? RunPending(string folder, IReadOnlyList<Track> library)
    {
        var root = Root(folder);
        var (pending, work, undo) = (Path.Combine(root, "pending"), Path.Combine(root, "work"), Path.Combine(root, "undo"));
        try
        {
            var ready = Path.Combine(work, "ready.json");
            if (!File.Exists(ready))
            {
                if (File.Exists(undo))
                {
                    var text = Undo(folder);
                    File.Delete(undo);
                    return text;
                }
                if (!Backup.ReadFile<RestoreChoicesFile>(Path.Combine(pending, "choices.json"), out var choices) || choices is not { Kinds.Count: > 0 })
                    return null;
                Drop(work);
                var rows = Merge(Backup.Open(Path.Combine(pending, "backup" + Backup.Extension)), folder, library,
                    new RestoreChoices(choices.Kinds, choices.UseBackup), Path.Combine(work, "after"));
                foreach (var file in Changed(work, "after"))
                    if (File.Exists(Path.Combine(folder, file)))
                        CopyFile(Path.Combine(folder, file), Path.Combine(work, "before", file));
                KeptJson.Write(ready, new Ready(Say(rows, choices.UseBackup)));
            }
            var message = JsonSerializer.Deserialize<Ready>(File.ReadAllText(ready))!.Message;
            Swap(folder, work);
            Drop(pending);
            if (Changed(work, "after").Count > 0)
            {
                Drop(Path.Combine(root, "last"));
                Directory.Move(work, Path.Combine(root, "last"));
            }
            else
                Drop(work);
            return message;
        }
        catch (Exception ex) // any: this runs while the app starts, which must not fail over it
        {
            // nothing of it stays: not on disk, and not waiting to fail again at every start
            try
            {
                if (File.Exists(undo))
                {
                    File.Delete(undo);
                    return $"The restore could not be taken back completely: {ex.Message} You can try again.";
                }
                Drop(pending);
                Drop(work);
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
            }
            return ex is StuckException ? $"The restore did not work: {ex.Message}" : $"The restore did not work, and nothing on this PC was changed: {ex.Message}";
        }
    }

    private sealed class RestoreChoicesFile
    {
        public List<string> Kinds { get; set; } = [];
        public bool UseBackup { get; set; }
    }

    private static string Say(List<RestoreRow> rows, bool useBackup)
    {
        var lines = rows.Select(r => (r.Name, Count: r.New + (useBackup ? r.Different : 0), r.Problem))
            .Where(r => r.Count > 0 || r.Problem is not null)
            .Select(r => r.Problem is null ? $"{r.Name}: {r.Count}" : $"{r.Name}: {r.Problem}").ToList();
        return lines.Count == 0 ? "Nothing on this PC had to change." : "Restored on this PC:\n" + string.Join("\n", lines);
    }

    private static List<string> Changed(string work, string part) => Path.Combine(work, part) is var at && Directory.Exists(at)
        ? Directory.EnumerateFiles(at, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(at, f)).ToList() : [];

    private static void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        try
        {
            File.Copy(from, to + ".tmp", overwrite: true);
            File.Move(to + ".tmp", to, overwrite: true);
        }
        catch
        {
            File.Delete(to + ".tmp");
            throw;
        }
    }

    private static void Drop(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private sealed class StuckException(string message) : IOException(message);

    /// <summary>All of the new files, or none.</summary>
    private static void Swap(string folder, string work)
    {
        var files = Changed(work, "after");
        var placed = 0;
        try
        {
            for (; placed < files.Count && files[placed] is var file; placed++)
                CopyFile(Path.Combine(work, "after", file), Path.Combine(folder, file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var stuck = false;
            foreach (var file in files.Take(placed)) // the others are as they were
                try
                {
                    if (File.Exists(Path.Combine(work, "before", file)))
                        CopyFile(Path.Combine(work, "before", file), Path.Combine(folder, file));
                    else
                        File.Delete(Path.Combine(folder, file));
                }
                catch (Exception again) when (again is IOException or UnauthorizedAccessException)
                {
                    stuck = true;
                }
            if (!stuck)
                throw;
            // the only copy of what was there must not go with the rest
            var kept = Path.Combine(Root(folder), $"kept {DateTime.Now:yyyy-MM-dd HHmmss}");
            Directory.Move(Path.Combine(work, "before"), kept);
            throw new StuckException($"{ex.Message} Some files could not be put back either. They are in {kept}.");
        }
    }

    // ---- taking it back ----

    /// <summary>Takes back what the restore added or replaced, item by item. What was changed since then stays as it is now.</summary>
    private static string Undo(string folder)
    {
        var last = Path.Combine(Root(folder), "last");
        var files = Changed(last, "after");
        if (files.Count == 0)
            return "There was no restore to take back.";
        foreach (var file in files.Where(f => File.Exists(Path.Combine(folder, f))))
            CopyFile(Path.Combine(folder, file), Path.Combine(last, "now", file));
        var shared = AppSettings.Load(Path.Combine(folder, "settings.json")).HistoryFolder;
        var kept = 0;
        foreach (var file in files)
        {
            var (now, before, after) = (Path.Combine(folder, file), Path.Combine(last, "before", file), Path.Combine(last, "after", file));
            if (Items(file) is { } kind)
            {
                if (!File.Exists(now))
                    continue;
                var was = File.Exists(before) ? kind.Read(before).ToDictionary() : [];
                var put = kind.Read(after).ToDictionary();
                var next = new List<(string Key, string Text)>();
                foreach (var (key, text) in kind.Read(now))
                {
                    if (!put.TryGetValue(key, out var restored) || was.TryGetValue(key, out var old) && old == restored)
                        next.Add((key, text)); // the restore did not touch it
                    else if (kind.Look(text) != kind.Look(restored))
                    {
                        next.Add((key, text));
                        kept++;
                    }
                    else if (was.TryGetValue(key, out old))
                        next.Add((key, old));
                }
                kind.Write(now + ".tmp", next);
                File.Move(now + ".tmp", now, overwrite: true);
                continue;
            }
            var picture = file.StartsWith("tapes", StringComparison.OrdinalIgnoreCase) || file.StartsWith("diary-pictures", StringComparison.OrdinalIgnoreCase)
                || file.StartsWith("shelf-photos", StringComparison.OrdinalIgnoreCase);
            var same = File.Exists(now) ? File.ReadAllBytes(now).AsSpan().SequenceEqual(File.ReadAllBytes(after)) : picture;
            if (!same)
                kept++;
            else if (File.Exists(before))
                CopyFile(before, now);
            else
            {
                File.Delete(now);
                // the copy the phone reads was made from this one, and would come back from there
                if (file.StartsWith("lyrics-timed", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(shared)
                    && Path.Combine(HistoryFiles.FolderIn(shared, "lyrics"), Path.GetFileName(file)) is var copy
                    && HandLyrics.IsHand(copy) && File.ReadAllText(copy) == File.ReadAllText(after))
                    File.Delete(copy);
            }
        }
        var undone = Path.Combine(Root(folder), "undone");
        Drop(undone);
        Directory.Move(last, undone);
        return "The restore was taken back on this PC." + (kept > 0 ? $" {kept} changed since then, so {(kept == 1 ? "it stays" : "they stay")} as {(kept == 1 ? "it is" : "they are")}." : "");
    }

    /// <summary>How a file is made up of items with keys.</summary>
    private sealed record Shape(Func<string, IEnumerable<KeyValuePair<string, string>>> Read, Action<string, List<(string Key, string Text)>> Write, Func<string, string> Look);

    private static Shape? Items(string file)
    {
        static string Field(JsonNode? node, params string[] names) => string.Join("\n", names.Select(n => (node as JsonObject)?
            .FirstOrDefault(p => p.Key.Equals(n, StringComparison.OrdinalIgnoreCase)).Value?.ToJsonString() ?? ""));
        static string Same(string text) => text;
        static IEnumerable<KeyValuePair<string, string>> Once(IEnumerable<KeyValuePair<string, string>> items) => items.DistinctBy(i => i.Key);

        static Shape List(Func<JsonNode?, string> key, Func<string, string>? look = null) => new(
            path => Once(JsonNode.Parse(File.ReadAllText(path))!.AsArray().Select(n => KeyValuePair.Create(key(n), n?.ToJsonString() ?? "null"))),
            (path, items) => File.WriteAllText(path, "[" + string.Join(",", items.Select(i => i.Text)) + "]"), look ?? Same);
        static Shape Object() => new(
            path => JsonNode.Parse(File.ReadAllText(path))!.AsObject().Select(p => KeyValuePair.Create(p.Key, p.Value?.ToJsonString() ?? "null")),
            (path, items) => File.WriteAllText(path, "{" + string.Join(",", items.Select(i => JsonSerializer.Serialize(i.Key) + ":" + i.Text)) + "}"), Same);
        static Shape Lines(Func<JsonNode?, string> key) => new(
            path => Once(File.ReadLines(path).Where(l => l.Length > 0).Select(l =>
            {
                try
                {
                    return KeyValuePair.Create(key(JsonNode.Parse(l)), l);
                }
                catch (JsonException)
                {
                    return KeyValuePair.Create(l, l);
                }
            }).Reverse()).Reverse(), // a key written twice: the last one counts
            (path, items) => File.WriteAllLines(path, items.Select(i => i.Text)), Same);

        return file switch
        {
            "local-stars.json" => List(n => n?.ToJsonString() ?? ""),
            "taste.json" or "local-ratings.json" or "podcast-progress.json" or "settings.json" or "disc-songs.json" => Object(),
            "smart-playlists.json" or "mixtapes.json" or "playlists.json" or "watchlist.json" => List(n => Field(n, "Id")),
            "transitions.json" => List(n => Field(n, "From", "To")),
            "radio.json" => List(n => Field(n, "Url")),
            // opening a podcast reads its episodes again, which is not a change the person made
            "podcasts.json" => List(n => Field(n, "Feed"), text => Field(JsonNode.Parse(text), "Feed", "Speed")),
            "plays.jsonl" => Lines(n => Field(n, "StartedAt")),
            "owned-discs.jsonl" or "wished-discs.jsonl" or "album-barcodes.jsonl" or "disc-details.jsonl" => Lines(n => Field(n, "format", "artist", "album", "type")),
            "truck.jsonl" => Lines(n => Field(n, "kind", "id", "type")),
            "title-notes.jsonl" => Lines(n => Field(n, "kind", "format", "title", "year", "what", "source", "type")),
            "belongings.jsonl" => Lines(n => Field(n, "what", "kind", "format", "artist", "title", "year", "type")),
            "watch.jsonl" => Lines(n => Field(n, "kind", "title", "year", "episode", "type")),
            "diary.jsonl" => Lines(n => Field(n, "what", "event", "picture", "type")),
            "owned-titles.jsonl" => Lines(n => Field(n, "kind", "format", "title", "year", "type")),
            _ => null,
        };
    }
}
