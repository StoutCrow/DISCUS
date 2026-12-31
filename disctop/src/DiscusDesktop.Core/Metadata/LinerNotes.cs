using System.Security.Cryptography;
using System.Text;

namespace DiscusDesktop.Core.Metadata;

public sealed class LinerImage
{
    public string Caption { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>The kept copy, a file name inside the notes folder.</summary>
    public string File { get; set; } = "";
}

/// <summary>A part of the Wikipedia article; the intro has no heading.</summary>
public sealed class LinerStory
{
    public string Heading { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary><see cref="Tracks"/> is empty for the whole album, else "1, 3-5".</summary>
public sealed record LinerCredit(string Role, string Name, string Tracks);

public sealed class LinerNotes
{
    /// <summary>False: looked up, and no release has exactly this artist and name.</summary>
    public bool Found { get; set; } = true;
    public DateTime Asked { get; set; } = DateTime.UtcNow;
    /// <summary>Empty for MusicBrainz, else who the little that is here came from.</summary>
    public string Source { get; set; } = "";
    public string Url { get; set; } = "";
    public string FirstReleased { get; set; } = "";
    public string Edition { get; set; } = "";
    public List<string> Labels { get; set; } = [];
    public List<LinerCredit> Credits { get; set; } = [];
    public List<LinerStory> Story { get; set; } = [];
    public string StoryUrl { get; set; } = "";
    public List<LinerImage> Images { get; set; } = [];
}

public static class LinerCredits
{
    private static readonly string[] Order = ["Written by", "Lyrics", "Arranged by", "Produced by", "Recorded by", "Mixed by", "Mastered by"];
    private static readonly string[] Sleeve = ["Art direction", "Design and illustration", "Photography", "Sleeve notes"];

    /// <summary>One line for a person in a role, with the tracks unless that is all of them.</summary>
    public static List<LinerCredit> Group(IEnumerable<(string Role, string Name, int Track)> credits, int trackCount) => credits
        .GroupBy(c => (c.Role, c.Name))
        .Select(g =>
        {
            var tracks = g.Select(c => c.Track).Distinct().Order().ToList();
            var all = tracks.Contains(0) || tracks.Count >= trackCount;
            return new LinerCredit(g.Key.Role, g.Key.Name, all ? "" : Ranges(tracks));
        })
        .OrderBy(c => Array.IndexOf(Order, c.Role) is var i and >= 0 ? i : Array.IndexOf(Sleeve, c.Role) >= 0 ? 200 : 100)
        .ThenBy(c => c.Role, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static string Ranges(List<int> sorted)
    {
        var parts = new List<string>();
        for (int i = 0, end; i < sorted.Count; i = end + 1)
        {
            for (end = i; end + 1 < sorted.Count && sorted[end + 1] == sorted[end] + 1; end++) { }
            parts.Add(end == i ? $"{sorted[i]}" : $"{sorted[i]}-{sorted[end]}");
        }
        return string.Join(", ", parts);
    }
}

/// <summary>Looked-up notes, one file per album with its pictures, in Disctop's own folder.</summary>
public sealed class LinerStore(string folder)
{
    /// <summary>An album nobody had heard of is asked about again after this long.</summary>
    private static readonly TimeSpan AskAgain = TimeSpan.FromDays(30);

    public string PathOf(string file) => Path.Combine(folder, file);

    private static string NameOf(string artist, string album)
    {
        // Key keeps a name of symbols only as it is written, so "+" and "÷" stay apart
        var key = ArtistAlbums.Key(artist) + "|" + ArtistAlbums.TitleKey(album);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];
    }

    public LinerNotes? Kept(string artist, string album)
    {
        var notes = KeptJson.Read<LinerNotes>(PathOf(NameOf(artist, album) + ".json"), out _);
        return notes is null || ((!notes.Found || notes.Source.Length > 0) && DateTime.UtcNow - notes.Asked > AskAgain) ? null : notes;
    }

    /// <summary>What the services say now. Kept only when every part answered, so another source standing in for a MusicBrainz
    /// that is away is shown and not kept.</summary>
    public async Task<Sourced<LinerNotes>> LookUpAsync(SongInfoClient client, string artist, string album, int songs, int year, CancellationToken ct)
    {
        var (found, source, note) = await client.FindLinerAsync(artist, album, songs, year, ct);
        var notes = found ?? new LinerNotes { Found = false };
        if (source.Length > 0)
            return new Sourced<LinerNotes>(notes, source, note);
        var name = NameOf(artist, album);
        Directory.CreateDirectory(folder);
        for (var i = 0; i < notes.Images.Count; i++)
        {
            var file = $"{name}-{i}.jpg";
            await System.IO.File.WriteAllBytesAsync(PathOf(file), await client.ImageAsync(notes.Images[i].Url, ct), ct);
            notes.Images[i].File = file;
        }
        ct.ThrowIfCancellationRequested();
        KeptJson.Write(PathOf(name + ".json"), notes);
        return new Sourced<LinerNotes>(notes);
    }
}
