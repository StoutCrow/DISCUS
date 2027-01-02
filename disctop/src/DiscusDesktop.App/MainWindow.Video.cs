using System.IO;
using DiscusDesktop.Core;
using MediaButton = Windows.Media.SystemMediaTransportControlsButton;

namespace DiscusDesktop.App;

// Playing the movies and shows the user has as files (docs/own-video.md): what is saved about them, and that a video and the music,
// radio or a real disc never play at once.
public partial class MainWindow
{
    private WatchList? _watch;
    private VideoLinks? _videoLinks;
    private VideoWindow? _video;

    internal WatchList Watch => _watch ??= new WatchList(App.SettingsDir, App.Settings.HistoryFolder);

    internal VideoLinks VideoLinks => _videoLinks ??= new VideoLinks(App.SettingsDir);

    internal WatchBook WatchBook() => new(Titles.All(), Watch);

    internal Watching VideoOf(OwnedTitle title) => WatchBook().Of(title);

    internal string? SpeakerId => _speaker;

    internal void PlayVideo(OwnedTitle title, IReadOnlyList<VideoFile> files, VideoFile file, bool again = false, bool fromDetails = false)
    {
        if (title.Format == "vhs" && App.Settings.TapeStatic && Content is System.Windows.FrameworkElement over)
            Moments.TapeStatic(over, () => OpenVideo(title, files, file, again, fromDetails));
        else
            OpenVideo(title, files, file, again, fromDetails);
    }

    private void OpenVideo(OwnedTitle title, IReadOnlyList<VideoFile> files, VideoFile file, bool again, bool fromDetails)
    {
        _video?.Close();
        _video = new VideoWindow(this, title, files, Math.Max(0, files.ToList().IndexOf(file)), again, fromDetails);
        ShowPage(_video);
    }

    /// <summary>From the shelf: goes on with the movie, or with the episode that is next.</summary>
    internal async void PlayNextVideo(OwnedTitle title)
    {
        var path = VideoLinks.Of(VideoOf(title));
        var files = path is null ? null : await Task.Run(() => OwnVideo.Look(path));
        if (files is { Count: > 0 } && VideoOf(title).Next(files) is { } next)
            PlayVideo(title, files, next);
        else
            ShowTitlePage(title.Kind, title); // it says what is wrong
    }

    /// <summary>After a title or year was corrected on its page.</summary>
    internal void MoveVideo(Watching was, OwnedTitle title)
    {
        var shelf = WatchBook();
        VideoLinks.Move(was, shelf.Of(title), shelf);
        Watch.Move(was, shelf.Of(title), shelf);
    }

    // ---- one thing at a time ----

    internal void VideoStarts()
    {
        HushForDisc();
        _realDisc?.MusicStarted();
    }

    internal void VideoChanged(VideoWindow video)
    {
        if (video != _video)
            return;
        if (_media is not null)
        {
            _media.Speed = 1; // the song's own speed comes back with it
            _media.ShowText(video.Owned.Title, video.Line, video.Playing, live: false);
            _media.UpdateTimeline(video.Position, video.Duration, video.Playing);
        }
        KeepAwakeForDisc();
    }

    internal void VideoTime(VideoWindow video) => _media?.KeepTimeline(video.Position, video.Duration, video.Playing);

    internal void VideoLeft(VideoWindow video)
    {
        if (video != _video)
            return;
        _video = null;
        KeepAwakeForDisc();
        if (AirActive)
            ShowOnAir(); // the Windows overlay is theirs again
        else
            EndAir();
        TitlesChanged();
    }

    /// <summary>The media keys while a video is open; true when it was one of ours to answer.</summary>
    private bool VideoButton(MediaButton button)
    {
        // a paused video leaves the keys to the song or audiobook that is playing over its page
        if (_video is not { } video || !video.Playing && (AirPlaying || _playback.State == PlaybackState.Playing))
            return false;
        switch (button)
        {
            case MediaButton.Play when !video.Playing:
                video.Toggle();
                break;
            case MediaButton.Pause or MediaButton.Stop:
                video.Hold();
                break;
            case MediaButton.Next:
                video.Skip(30);
                break;
            case MediaButton.Previous:
                video.Skip(-10);
                break;
        }
        return true;
    }

    // ---- status ----

    /// <summary>Begun or watched, as the table in docs/own-video.md has it.</summary>
    internal void VideoStatus(VideoWindow video, bool finished)
    {
        var work = TitleBook().Of(video.Owned);
        if (work.Status == "finished" || !finished && work.Status is not (null or "planned" or "stopped"))
            return;
        try
        {
            Notes.Set(work, [TitleNote.Status(finished ? "finished" : "started", DateOnly.FromDateTime(DateTime.Today))]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the place is saved apart from it, and the status can be set by hand
        }
    }

    /// <summary>Back from a video to the page of its title. What was typed there and not saved stays.</summary>
    private void ShowVideoDetails(VideoWindow video)
    {
        if (_pages.Find(p => p.Source is TitleWindow)?.Source is not TitleWindow page || !page.Shows(video.Owned))
        {
            ShowTitlePage(video.Owned.Kind, video.Owned);
            return;
        }
        ShowPage(page); // leaves the video, which saves its place
        page.Refresh();
    }
}
