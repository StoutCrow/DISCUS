using System.IO;
using System.Net.Http;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The details of discs, the person's own photos, and the pictures found for what is on the shelves.
public partial class MainWindow
{
    private DiscDetails? _discDetails;
    private ShelfPhotos? _shelfPhotos;
    private ShelfPictures? _shelfPictures;
    private bool _findingPictures;

    private void DigitizeButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (App.Settings.MusicFolder is not { Length: > 0 } music || !System.IO.Directory.Exists(music))
        {
            System.Windows.MessageBox.Show(this, "Choose a music folder first, with Add music folder.", "Digitize a record or tape");
            return;
        }
        Discs.Read();
        DiscDetails.Read();
        new DigitizeWindow(this, music, Discs.All(), DiscDetails).Show();
    }

    private ConvertWindow? _convert;

    // one for as long as the app runs, so a long video keeps its place in the list
    private void ConvertButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_convert is null)
        {
            _convert = new ConvertWindow();
            _convert.Closed += (_, _) => _convert = null;
        }
        ShowPage(_convert);
    }

    internal DiscDetails DiscDetails => _discDetails ??= new DiscDetails(App.SettingsDir, App.Settings.HistoryFolder);

    internal ShelfPhotos Photos => _shelfPhotos ??= new ShelfPhotos(App.SettingsDir, App.Settings.HistoryFolder);

    private ShelfPictures FoundPictures => _shelfPictures ??= new ShelfPictures(App.SettingsDir);

    /// <summary>The page of a disc the person owns, to see, change or take it away.</summary>
    internal void ShowDiscPage(OwnedDisc disc, Track? cover, bool missing)
    {
        var page = _pages.Find(p => p.Source is TitleWindow)?.Source as TitleWindow ?? new TitleWindow(this, _http);
        page.OpenDisc(disc, cover, missing);
        ShowPage(page);
    }

    internal void ShowAddDisc() => ShowPage(BarcodePage());

    /// <summary>The person's own photo, or else the picture found for it.</summary>
    internal string? PictureOf(OwnedTitle title) => Photos.PathOf(title.Photo) ?? FoundPicture(title);

    internal string? FoundPicture(OwnedTitle title) => title.Kind switch
    {
        OwnedTitle.Movie => PosterOf(title),
        OwnedTitle.Book => BookPicture(title),
        // the same game on Steam has the same picture
        OwnedTitle.Game => Steam.Games.FirstOrDefault(g => OwnedTitle.Plain(g.Title) == OwnedTitle.Plain(title.Title))?.Cover,
        _ => FoundPictures.Of(title.Wikidata),
    };

    /// <summary>The front of its release, for a disc whose album is not in the library.</summary>
    internal string? FoundPicture(OwnedDisc disc) => FoundPictures.Of(ShelfPictures.Release(disc.ReleaseId));

    internal ShelfPictures.About? PictureSource(string? key, string? shown) => shown is not null && FoundPictures.Of(key) == shown ? FoundPictures.Source(key) : null;

    /// <summary>Gets the pictures of devices and board games picked from Wikidata, and of these discs, that have none yet, one after
    /// the other. Only the Wikidata or release number is sent.</summary>
    internal async void FindPictures(IReadOnlyList<OwnedDisc>? discs = null)
    {
        Photos.Publish(Titles.All().Select(t => t.Photo)
            .Concat(DiscDetails.All().SelectMany(d => new[] { d.Photo, d.RunoutPhoto }))
            .Concat(DiscDetails.All().SelectMany(d => d.BookletPages ?? [])));
        if (_findingPictures)
            return;
        _findingPictures = true;
        try
        {
            string? Next() => Titles.All().Where(t => (ShelfKind.IsDevice(t.Kind) || t.Kind == OwnedTitle.BoardGame) && t.Photo is null).Select(t => t.Wikidata)
                .Concat((discs ?? []).Select(d => ShelfPictures.Release(d.ReleaseId))).FirstOrDefault(FoundPictures.Needs);
            while (Next() is { } key)
            {
                if (!await FoundPictures.FindAsync(_http, key, file => DiaryPictures.Shrink(file, 600)))
                    continue;
                _shelf?.RefreshTitles();
                _shelf?.RefreshDiscs();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // only pictures: the icons stay, and the next visit asks again
        }
        finally
        {
            _findingPictures = false;
        }
    }
}
