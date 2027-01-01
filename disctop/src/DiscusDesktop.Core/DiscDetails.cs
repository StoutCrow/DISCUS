using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>What the person knows about one record, CD or tape: a line of the format in docs/owned-discs.md, "Details of discs".</summary>
public sealed record DiscDetail(string Format, string Artist, string Album, string? Label = null, string? Catalog = null, string? Edition = null,
    string? Genre = null, string? Condition = null, string? Place = null, string? Note = null, int? Count = null, string? Photo = null,
    IReadOnlyList<string>? Tracks = null, long ChangedAt = 0, bool? Removed = null) : ISharedLine
{
    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    public string? Producer { get; init; }
    public string? MasteringEngineer { get; init; }
    public string? MixingEngineer { get; init; }
    public string? CoverArtist { get; init; }
    public string? Photographer { get; init; }
    public string? Studio { get; init; }
    public string? PressingPlant { get; init; }
    public string? MatrixRunout { get; init; }
    /// <summary>A photo of the etching, a name as <see cref="ShelfPhotos.IsName"/> takes it.</summary>
    public string? RunoutPhoto { get; init; }
    public string? ReleaseNotes { get; init; }
    public IReadOnlyList<string>? BookletPages { get; init; }

    [JsonIgnore]
    public string Key => KeyOf(Format, Artist, Album);

    public static string KeyOf(string format, string? artist, string album) => $"{format}|{OwnedDisc.KeyOf(artist, album)}";

    /// <summary>Whether every word typed is in one of its details, any case.</summary>
    public bool Matches(string word) => new[]
        {
            Label, Catalog, Edition, Genre, Condition, Place, Note,
            Producer, MasteringEngineer, MixingEngineer, CoverArtist, Photographer, Studio, PressingPlant, MatrixRunout, ReleaseNotes,
        }.Concat(Tracks ?? [])
        .Any(s => s?.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true);

    /// <summary>The same but for when it was changed; compared as written, since the tracks are a list.</summary>
    internal string Said => JsonSerializer.Serialize(this with { ChangedAt = 0, Removed = null }, OwnedTitles.Json);
}

/// <summary>The details of the owned discs, in files of their own: an app that does not know a field of a "discs-" line drops it when it
/// saves, and none can drop what is here. Shared like <see cref="OwnedTitles"/>. Not for use from several threads.</summary>
public sealed class DiscDetails(string settingsDir, string? sharedRoot = null)
    : SharedLines<DiscDetail>(settingsDir, sharedRoot, "disc-details.jsonl", "discus-disc-details", "disc-details-", "The details of your discs")
{
    protected override bool Good(DiscDetail d) => !string.IsNullOrWhiteSpace(d.Format) && !string.IsNullOrWhiteSpace(d.Album) && d.Artist is not null;

    protected override IEnumerable<DiscDetail> Ordered(IEnumerable<DiscDetail> lines) =>
        lines.OrderBy(d => d.ChangedAt).ThenBy(d => d.Key, StringComparer.Ordinal);

    public IReadOnlyList<DiscDetail> All() => Winners().Values.Where(d => d.Removed != true).ToList();

    public DiscDetail? Of(OwnedDisc disc) => Lookup()(disc.Format, disc.Artist, disc.Album);

    /// <summary>By format, artist and album; made once for a whole shelf.</summary>
    public Func<string, string?, string, DiscDetail?> Lookup()
    {
        var all = Winners();
        return (format, artist, album) => all.TryGetValue(DiscDetail.KeyOf(format, artist, album), out var d) && d.Removed != true ? d : null;
    }

    /// <summary>Saves the details of a disc that was called <paramref name="was"/>, when they or its names changed. With none left the line
    /// is taken away. Throws an IOException when this PC's file cannot be read or written.</summary>
    public void Set(OwnedDisc was, OwnedDisc now, DiscDetail details)
    {
        var winners = Winners();
        var changes = new List<DiscDetail>();
        var line = details with { Format = now.Format, Artist = now.Artist, Album = now.Album };
        var empty = line.Said == (new DiscDetail(now.Format, now.Artist, now.Album) { More = line.More }).Said && line.More is not { Count: > 0 };
        var before = winners.GetValueOrDefault(line.Key);
        var there = before is { Removed: not true };
        if (empty ? there : !there || before!.Said != line.Said)
            changes.Add(Stamp(empty ? before! : line, before, empty));
        if (winners.GetValueOrDefault(DiscDetail.KeyOf(was.Format, was.Artist, was.Album)) is { Removed: not true } old && old.Key != line.Key)
            changes.Add(Stamp(old, old, removed: true));
        if (changes.Count > 0)
            Save(changes);
    }

    /// <summary>Saves details for discs that have none, written once. Lines with nothing to say are left out.</summary>
    public void AddNew(IEnumerable<DiscDetail> details)
    {
        var winners = Winners();
        var added = details.Where(d => d.Said != new DiscDetail(d.Format, d.Artist, d.Album).Said
                && (!winners.TryGetValue(d.Key, out var here) || here.Removed == true))
            .Select(d => Stamp(d, winners.GetValueOrDefault(d.Key), removed: false)).ToList();
        if (added.Count > 0)
            Save(added);
    }

    internal int PutBack(IEnumerable<DiscDetail> details, string? into) =>
        PutBack(details, into, (here, d) => Stamp(d, here.GetValueOrDefault(d.Key), removed: false));

    private static DiscDetail Stamp(DiscDetail d, DiscDetail? before, bool removed) => d with
    {
        ChangedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), (before?.ChangedAt ?? 0) + 1),
        Removed = removed ? true : null,
    };
}
