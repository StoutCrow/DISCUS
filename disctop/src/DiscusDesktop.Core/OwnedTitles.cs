using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>One movie, game, book or other thing on a shelf: a line of the format in docs/owned-discs.md, "Movies and games" and
/// "Books and other shelves".</summary>
public sealed record OwnedTitle(string Kind, string Format, string Title, int? Year = null, string? Barcode = null,
    string? Wikidata = null, long AddedAt = 0, long ChangedAt = 0, bool? Removed = null, bool? Tv = null, string? By = null,
    bool? Comic = null, int? Pages = null, int? Cover = null, int? Count = null,
    string? Storage = null, string? Battery = null, string? Condition = null,
    string? Edition = null, string? Genre = null, string? Synopsis = null, string? Place = null, string? Aka = null,
    string? Model = null, string? Color = null, string? Platform = null, string? Players = null, string? Length = null,
    string? Note = null, string? Photo = null,
    string? EpisodeProgress = null, string? Cast = null, string? SpecialFeatures = null, string? DiscArt = null,
    string? Series = null, string? Volume = null,
    string? Warranty = null, string? PairedTo = null, string? IconCategory = null) : ISharedLine
{
    public const string Movie = "movie", Game = "game", Book = "book", BoardGame = "boardgame", Console = "console", Tech = "tech", Card = "card",
        Item = "item"; // of a collection the person named; Format is its name

    /// <summary>A record, CD or tape while its page is open. Never saved as a title: it has files of its own (<see cref="OwnedDiscs"/>).</summary>
    public const string Disc = "disc";

    /// <summary>Movie formats as saved and as shown.</summary>
    public static readonly IReadOnlyList<(string Word, string Name)> MovieFormats =
        [("dvd", "DVD"), ("bluray", "Blu-ray"), ("4k", "4K Blu-ray"), ("vhs", "VHS"), ("laserdisc", "LaserDisc"), ("digital", "Digital")];

    /// <summary>Names offered for games; any other can be typed.</summary>
    public static readonly IReadOnlyList<string> Machines =
    [
        "PlayStation", "PlayStation 2", "PlayStation 3", "PlayStation 4", "PlayStation 5", "PSP", "PS Vita", "Xbox", "Xbox 360", "Xbox One",
        "Xbox Series X", "NES", "SNES", "Nintendo 64", "GameCube", "Wii", "Wii U", "Switch", "Switch 2", "Game Boy", "Game Boy Color",
        "Game Boy Advance", "Nintendo DS", "Nintendo 3DS", "Mega Drive", "Saturn", "Dreamcast", "PC",
    ];

    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    /// <summary>The year is part of it: remakes share a title, sometimes on one machine.</summary>
    [JsonIgnore]
    public string Key => $"{Kind}|{Plain(Format)}|{Plain(Title)}|{Year}";

    /// <summary>The format in words; one this version does not know is shown as it is written.</summary>
    [JsonIgnore]
    public string FormatName => ShelfKind.Of(Kind).Formats.FirstOrDefault(f => f.Word == Format).Name ?? Format;

    /// <summary>"Movie", "TV show", "Game", "Comic"...</summary>
    [JsonIgnore]
    public string KindName => Kind == Movie && Tv == true ? "TV show" : Kind == Book && Comic == true ? "Comic" : ShelfKind.Of(Kind).One;

    /// <summary>"128 GB", "battery 83%", "Cracked screen": what a device has of these.</summary>
    [JsonIgnore]
    public IEnumerable<string> DeviceFacts => new[]
    {
        Storage,
        Battery is null ? null : $"battery {Battery}",
        Warranty is null ? null : $"warranty {Warranty}",
        PairedTo is null ? null : $"paired: {PairedTo}",
        Condition
    }.OfType<string>();

    /// <summary>Each genre of <see cref="Genre"/>, as written: "Comedy, Drama" and "Comedy/Drama" are both two.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Genres => Split(Genre);

    /// <summary>"Action, Comedy" or "Action/Comedy" as its parts, trimmed and without empty ones.</summary>
    public static IReadOnlyList<string> Split(string? words) => (words ?? "").Split([',', '/', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Whether every word typed is in its title or one of its details, any case.</summary>
    public bool Matches(string typed) => typed.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
        new[] { Title, Aka, Genre, Place, Edition, Synopsis, By, Year?.ToString(), Model, Color, Platform, Storage, Condition, Note, FormatName,
            EpisodeProgress, Cast, SpecialFeatures, DiscArt, Series, Volume, Warranty, PairedTo }.Any(s => s?.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true));

    /// <summary>What it is called among the facts: without its format, except that each named collection stands alone.</summary>
    internal static string WorkName(string kind, string? format, string title) =>
        kind == Item ? $"{Plain(format ?? "")}|{Plain(title)}" : Plain(title);

    public static string Plain(string text) => UnifiedLibrary.Normalize(text) is { Length: > 0 } plain ? plain : text.Trim();
}

/// <summary>The movies, games, books and other things the user owns, shared with the phone app the way <see cref="OwnedDiscs"/> is, in files of their
/// own so that a version that only knows music cannot drop them. Not for use from several threads.</summary>
public sealed class OwnedTitles(string settingsDir, string? sharedRoot = null)
    : SharedLines<OwnedTitle>(settingsDir, sharedRoot, "owned-titles.jsonl", "discus-titles", "titles-", "What is on your shelves")
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    internal static void Write(string path, string temp, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    protected override bool Good(OwnedTitle t) => ShelfKind.Known(t.Kind)
        && !string.IsNullOrWhiteSpace(t.Format) && !string.IsNullOrWhiteSpace(t.Title);

    protected override IEnumerable<OwnedTitle> Ordered(IEnumerable<OwnedTitle> titles) =>
        titles.OrderBy(t => t.AddedAt).ThenBy(t => t.Key, StringComparer.Ordinal);

    /// <summary>Everything owned of every kind, by title.</summary>
    public IReadOnlyList<OwnedTitle> All() => Winners().Values.Where(t => t.Removed != true)
        .OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Year).ToList();

    public bool Has(OwnedTitle title) => Winners().TryGetValue(title.Key, out var t) && t.Removed != true;

    /// <summary>Throws an IOException when this PC's file cannot be read or written, like the other changes here.</summary>
    public void Add(OwnedTitle title) => Save([Changed(Winners(), title, removed: false)]);

    public void Remove(OwnedTitle title) => Save([Changed(Winners(), title, removed: true)]);

    /// <summary>Puts <paramref name="now"/> in place of <paramref name="was"/>, exactly as given: a cleared field stays empty.</summary>
    public void Correct(OwnedTitle was, OwnedTitle now)
    {
        var winners = Winners();
        now = now with { AddedAt = was.AddedAt, More = now.More ?? was.More };
        if (now with { ChangedAt = was.ChangedAt } == was)
            return; // only its rating or play time was changed: a newer line would undo what another device did to the title meanwhile
        if (was.Key == now.Key)
            Save([Changed(winners, now, removed: false, exact: true)]);
        else
            Save([Changed(winners, was, removed: true), Changed(winners, now, removed: false, exact: true)]);
    }

    private static OwnedTitle Changed(Dictionary<string, OwnedTitle> winners, OwnedTitle title, bool removed, bool exact = false)
    {
        var before = winners.GetValueOrDefault(title.Key);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return title with
        {
            Barcode = exact ? title.Barcode : title.Barcode ?? before?.Barcode,
            Wikidata = exact ? title.Wikidata : title.Wikidata ?? before?.Wikidata,
            Tv = exact ? title.Tv : title.Tv ?? before?.Tv,
            By = exact ? title.By : title.By ?? before?.By,
            Comic = exact ? title.Comic : title.Comic ?? before?.Comic,
            Pages = exact ? title.Pages : title.Pages ?? before?.Pages,
            Cover = exact ? title.Cover : title.Cover ?? before?.Cover,
            Count = exact ? title.Count : title.Count ?? before?.Count,
            Storage = exact ? title.Storage : title.Storage ?? before?.Storage,
            Battery = exact ? title.Battery : title.Battery ?? before?.Battery,
            Condition = exact ? title.Condition : title.Condition ?? before?.Condition,
            Edition = exact ? title.Edition : title.Edition ?? before?.Edition,
            Genre = exact ? title.Genre : title.Genre ?? before?.Genre,
            Synopsis = exact ? title.Synopsis : title.Synopsis ?? before?.Synopsis,
            Place = exact ? title.Place : title.Place ?? before?.Place,
            Aka = exact ? title.Aka : title.Aka ?? before?.Aka,
            Model = exact ? title.Model : title.Model ?? before?.Model,
            Color = exact ? title.Color : title.Color ?? before?.Color,
            Platform = exact ? title.Platform : title.Platform ?? before?.Platform,
            Players = exact ? title.Players : title.Players ?? before?.Players,
            Length = exact ? title.Length : title.Length ?? before?.Length,
            Note = exact ? title.Note : title.Note ?? before?.Note,
            Photo = exact ? title.Photo : title.Photo ?? before?.Photo,
            EpisodeProgress = exact ? title.EpisodeProgress : title.EpisodeProgress ?? before?.EpisodeProgress,
            Cast = exact ? title.Cast : title.Cast ?? before?.Cast,
            SpecialFeatures = exact ? title.SpecialFeatures : title.SpecialFeatures ?? before?.SpecialFeatures,
            DiscArt = exact ? title.DiscArt : title.DiscArt ?? before?.DiscArt,
            Series = exact ? title.Series : title.Series ?? before?.Series,
            Volume = exact ? title.Volume : title.Volume ?? before?.Volume,
            Warranty = exact ? title.Warranty : title.Warranty ?? before?.Warranty,
            PairedTo = exact ? title.PairedTo : title.PairedTo ?? before?.PairedTo,
            IconCategory = exact ? title.IconCategory : title.IconCategory ?? before?.IconCategory,
            More = title.More ?? before?.More,
            AddedAt = before is { Removed: not true } ? before.AddedAt : title.AddedAt > 0 ? title.AddedAt : now,
            ChangedAt = Math.Max(now, (before?.ChangedAt ?? 0) + 1),
            Removed = removed ? true : null,
        };
    }

    /// <summary>Counts the titles that are not here. With <paramref name="into"/> the changed file is written there, not to the real one.</summary>
    internal int PutBack(IEnumerable<OwnedTitle> titles, string? into) =>
        PutBack(titles, into, (here, t) => Changed(here, t, removed: false));
}
