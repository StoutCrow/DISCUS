using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// The pages under "Media" in the sidebar: one of each for as long as it is open.
public partial class MainWindow
{
    private ConvertWindow? _convert;
    private ReaderWindow? _reader;
    private PhotosWindow? _photos;
    private RecordWindow? _record;
    private CastWindow? _cast;

    private T Keep<T>(ref T? page, Func<T> make, Action forget) where T : Window
    {
        if (page is null)
        {
            page = make();
            page.Closed += (_, _) => forget();
        }
        ShowPage(page);
        return page;
    }

    private void ConvertButton_Click(object sender, RoutedEventArgs e) => Keep(ref _convert, () => new ConvertWindow(), () => _convert = null);
    private void ReadButton_Click(object sender, RoutedEventArgs e) => Keep(ref _reader, () => new ReaderWindow(), () => _reader = null);
    private void PhotosButton_Click(object sender, RoutedEventArgs e)
    {
        var fresh = _photos is null;
        var page = OpenPhotos();
        if (fresh)
            page.Start();
    }

    private PhotosWindow OpenPhotos() => Keep(ref _photos, () => new PhotosWindow(this), () => _photos = null);

    private MediaLinks? _links;
    internal MediaLinks Links => _links ??= new MediaLinks(App.SettingsDir);
    internal Track? PlayingSong => _playback.Current;
    internal void PauseMusic() => _playback.Pause();
    internal void ShowPageMenu(FrameworkElement anchor, List<(string Text, Action Run)> items, string title) => ShowMenu(anchor, items, null, title);

    internal void ShowSongPhotos(Track song) => _ = OpenPhotos().ShowSong(song.Title, song.Artist);
    internal void ShowConcertPhotos(DiaryEvent concert) => _ = OpenPhotos().ShowConcert(concert);
    private void RecordButton_Click(object sender, RoutedEventArgs e) => Keep(ref _record, () => new RecordWindow(), () => _record = null);
    private void CastButton_Click(object sender, RoutedEventArgs e) => Keep(ref _cast, () => new CastWindow(), () => _cast = null);

    private static string BookKey(OwnedTitle book) => $"{book.Title}\n{book.Year}".ToLowerInvariant();

    internal string? BookFileOf(OwnedTitle book) =>
        Links.For(MediaLink.Book, BookKey(book)).Select(l => l.Asset).FirstOrDefault(File.Exists);

    /// <summary>Opens the book's file; asks for it the first time.</summary>
    internal void ReadBook(OwnedTitle book, bool again = false)
    {
        var file = again ? null : BookFileOf(book);
        if (file is null)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = $"The file of {book.Title}", Filter = "Books and comics|*.pdf;*.epub;*.cbz" };
            if (dialog.ShowDialog(this) != true)
                return;
            file = dialog.FileName;
            try
            {
                foreach (var old in Links.For(MediaLink.Book, BookKey(book)))
                    Links.Remove(old);
                Links.Add(new MediaLink(file, false, Path.GetFileName(file), MediaLink.Book, BookKey(book), book.Title));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it opens now and is asked for again
        }
        OpenBook(file);
    }

    internal void PlayOnTv(string file) => Keep(ref _cast, () => new CastWindow(), () => _cast = null).Choose(file);

    /// <summary>The movie, or the episode that is next.</summary>
    internal async void CastVideo(OwnedTitle title)
    {
        var path = VideoLinks.Of(VideoOf(title));
        var files = path is null ? null : await Task.Run(() => OwnVideo.Look(path));
        if (files is { Count: > 0 } && VideoOf(title).Next(files) is { } next)
            PlayOnTv(next.Path);
        else
            ShowTitlePage(title.Kind, title); // it says what is wrong
    }

    private void OpenBook(string file) => _ = Keep(ref _reader, () => new ReaderWindow(), () => _reader = null).Open(file);
}
