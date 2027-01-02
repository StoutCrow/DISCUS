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

    private void OpenBook(string file) => _ = Keep(ref _reader, () => new ReaderWindow(), () => _reader = null).Open(file);
}
