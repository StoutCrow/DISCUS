using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>One photo or video tied to one song or concert. <paramref name="Asset"/> is a file's path or "immich:id".</summary>
public sealed record MediaLink(string Asset, bool Video, string Name, string Kind, string Target, string TargetName)
{
    public const string Song = "song", Concert = "event", Book = "book", Note = "note", Immich = "immich:";
}

/// <summary>The links between photos or videos and songs or concerts, kept on this PC.</summary>
public sealed class MediaLinks(string settingsDir)
{
    private readonly string _file = Path.Combine(settingsDir, "media-links.json");
    private List<MediaLink>? _links;

    /// <summary>A song is the same song wherever its file is: its title and artist.</summary>
    public static string SongKey(string title, string? artist) => $"{artist?.Trim()}\n{title.Trim()}".ToLowerInvariant();

    public IReadOnlyList<MediaLink> All => Loaded;

    private List<MediaLink> Loaded
    {
        get
        {
            if (_links is not null)
                return _links;
            try
            {
                return _links = File.Exists(_file) ? JsonSerializer.Deserialize<List<MediaLink>>(File.ReadAllText(_file)) ?? [] : [];
            }
            catch (JsonException)
            {
                File.Copy(_file, _file + ".bad", overwrite: true); // not to be written over and lost
                return _links = [];
            }
        }
    }

    public IReadOnlyList<MediaLink> For(string kind, string target) => [.. Loaded.Where(l => l.Kind == kind && l.Target == target)];

    public IReadOnlyList<MediaLink> Of(string asset) => [.. Loaded.Where(l => l.Asset == asset)];

    /// <summary>The words kept with a song; empty when there are none.</summary>
    public string NoteOn(string songKey) => For(MediaLink.Note, songKey).FirstOrDefault()?.Name ?? "";

    /// <summary>Nothing written takes the note away.</summary>
    public void SetNote(string songKey, string title, string text)
    {
        foreach (var old in For(MediaLink.Note, songKey))
            Remove(old);
        if (text.Trim().Length > 0)
            Add(new MediaLink(MediaLink.Note, false, text.Trim(), MediaLink.Note, songKey, title));
    }

    public void Add(MediaLink link)
    {
        if (Loaded.Any(l => Same(l, link)))
            return;
        Loaded.Add(link);
        Save();
    }

    public void Remove(MediaLink link)
    {
        if (Loaded.RemoveAll(l => Same(l, link)) > 0)
            Save();
    }

    private static bool Same(MediaLink a, MediaLink b) => a.Asset == b.Asset && a.Kind == b.Kind && a.Target == b.Target;

    private void Save()
    {
        Directory.CreateDirectory(settingsDir);
        File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_links));
        File.Move(_file + ".new", _file, overwrite: true);
    }

    /// <summary>The hours of an event's days, into the small hours after the last: what was taken then was likely taken there.</summary>
    public static (DateTimeOffset From, DateTimeOffset To)? Days(string? date, string? end)
    {
        if (!DateOnly.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, out var first))
            return null;
        var last = DateOnly.TryParse(end, System.Globalization.CultureInfo.InvariantCulture, out var given) && given >= first ? given : first;
        return (new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local)),
            new DateTimeOffset(last.AddDays(1).ToDateTime(new TimeOnly(6, 0), DateTimeKind.Local)));
    }
}
