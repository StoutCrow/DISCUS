using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Like and dislike, beside the heart (see docs/likes.md).
public partial class MainWindow
{
    private void InitTaste()
    {
        _service.Marks = new LocalMarks(Path.Combine(App.SettingsDir, "taste.json"));
        _playback.Taste = _service.Weights;
        UpdateTasteButtons();
    }

    private async Task ReadMarksAsync()
    {
        await _service.RefreshMarksAsync();
        UpdateTasteButtons();
    }

    private void UpdateTasteButtons()
    {
        var t = _playback.Current;
        var mark = t is null ? Mark.None : _service.MarkOf(t);
        BarLikeButton.IsEnabled = BarDislikeButton.IsEnabled = FullLikeButton.IsEnabled = FullDislikeButton.IsEnabled = t is { Starred: false };
        ShowMode(BarLikeButton, mark == Mark.Liked, mark == Mark.Liked ? "Remove like" : "Like this song");
        ShowMode(BarDislikeButton, mark == Mark.Disliked, mark == Mark.Disliked ? "Remove dislike" : "Dislike this song");
        ShowMode(FullLikeButton, mark == Mark.Liked, mark == Mark.Liked ? "Remove like from the playing song" : "Like the playing song");
        ShowMode(FullDislikeButton, mark == Mark.Disliked, mark == Mark.Disliked ? "Remove dislike from the playing song" : "Dislike the playing song");
    }

    private void BarLikeButton_Click(object sender, RoutedEventArgs e) => ToggleCurrentMark(Mark.Liked);

    private void BarDislikeButton_Click(object sender, RoutedEventArgs e) => ToggleCurrentMark(Mark.Disliked);

    private void ToggleCurrentMark(Mark mark)
    {
        if (_playback.Current is { } t)
            RunAsync(() => ToggleMarkAsync(t, mark));
    }

    private async Task ToggleMarkAsync(Track t, Mark mark)
    {
        var next = _service.MarkOf(t) == mark ? Mark.None : mark;
        var error = await _service.SetMarkAsync(t, next);
        UpdateTasteButtons();
        SayInList(error ?? next switch
        {
            Mark.Liked => $"Liked {t.Title}.",
            Mark.Disliked => $"Disliked {t.Title}. Mixes will leave it out.",
            _ => $"Removed the mark from {t.Title}.",
        });
    }

    private void AddTasteItems(List<(string Text, Action Run)> items, Track track)
    {
        if (track.Starred)
            return; // the heart counts for both
        var mark = _service.MarkOf(track);
        items.Add((mark == Mark.Liked ? "Remove like" : "Like", () => RunAsync(() => ToggleMarkAsync(track, Mark.Liked))));
        items.Add((mark == Mark.Disliked ? "Remove dislike" : "Dislike", () => RunAsync(() => ToggleMarkAsync(track, Mark.Disliked))));
    }

    /// <summary>Where a shuffled list begins: a favorite or liked song more often, a disliked one only if there is no other.</summary>
    private int ShuffleStart(IReadOnlyList<Track> songs)
    {
        var weight = _service.Weights();
        return songs.Count == 0 ? 0 : Enumerable.Range(0, songs.Count).MaxBy(i => LibraryService.ShuffleKey(weight(songs[i]), Random.Shared));
    }
}
