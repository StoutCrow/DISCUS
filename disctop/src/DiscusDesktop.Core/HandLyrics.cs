using System.Text;

namespace DiscusDesktop.Core;

/// <summary>Lyrics the user timed by hand: one file per song in a folder of their own, under the same name as the found ones. They win
/// over anything found or guessed. A copy goes to the shared folder for the phone. Music files are never touched.</summary>
public sealed class HandLyrics(string folder)
{
    public const string Mark = "[source:you]";

    /// <summary>DiscusEdits\lyrics, or null: nowhere.</summary>
    public string? ShareFolder { get; set; }

    /// <summary>The song's file; a server and this PC can round its length differently, as the phone app allows for.</summary>
    private string? FileOf(Track track) => Named(track) ?? (track.Copy is { } copy ? Named(copy) : null);

    private string? Named(Track track)
    {
        var seconds = (int)track.Duration.TotalSeconds;
        return new[] { seconds, seconds - 1, seconds + 1 }
            .Select(s => Path.Combine(folder, OnlineLyrics.NameOf(track, s)))
            .FirstOrDefault(File.Exists);
    }

    public Lyrics? Load(Track track)
    {
        try
        {
            return FileOf(track) is { } file && LrcParser.Parse(File.ReadAllText(file)) is { Synced: true } lyrics
                ? lyrics with { Credit = "timed by you" } : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Throws when it cannot be kept, so that the timing is not thought saved.</summary>
    public void Save(Track track, Lyrics lyrics)
    {
        var file = FileOf(track) ?? Path.Combine(folder, OnlineLyrics.NameOf(track, (int)track.Duration.TotalSeconds));
        var text = $"{Mark}\n{lyrics.ToLrc()}";
        Directory.CreateDirectory(folder);
        File.WriteAllText(file + ".tmp", text, Encoding.UTF8);
        File.Move(file + ".tmp", file, overwrite: true);
        Share(file);
    }

    /// <summary>Back to what was there before: the file and its shared copy go.</summary>
    public void Remove(Track track)
    {
        if (FileOf(track) is not { } file)
            return;
        if (ShareFolder is { } share && Path.Combine(share, Path.GetFileName(file)) is var copy && IsHand(copy))
            File.Delete(copy);
        File.Delete(file);
    }

    public void ShareKept()
    {
        try
        {
            if (ShareFolder is not null && Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFiles(folder, "*.lrc"))
                    Share(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tried again the next time the app starts
        }
    }

    internal static bool IsHand(string file)
    {
        try
        {
            return File.Exists(file) && File.ReadLines(file).FirstOrDefault() == Mark;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Share(string file)
    {
        if (ShareFolder is not { } share)
            return;
        try
        {
            var copy = Path.Combine(share, Path.GetFileName(file));
            var text = File.ReadAllText(file);
            if (File.Exists(copy) && File.ReadAllText(copy) == text)
                return;
            Directory.CreateDirectory(share);
            File.WriteAllText(copy, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // kept here; copied at a later start
        }
    }
}
