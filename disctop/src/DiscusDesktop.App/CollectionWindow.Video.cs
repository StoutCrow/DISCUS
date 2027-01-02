using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The movies and shows on the shelf that have a video file: how far they were watched, and Play from their menu.
public partial class CollectionWindow
{
    /// <summary>"72 min left" or "3 watched", or null when it was not begun.</summary>
    private static string? Progress(Watching? work) => work?.At(null) is { Seconds: { } at, Of: { } of } ? $"{Math.Max(1, (of - at) / 60)} min left"
        : work?.EpisodesWatched is > 0 and var n ? $"{n} watched" : null;

    /// <summary>Right-click, the menu key or Shift+F10 on a shelf item: quick progress selector and video play.</summary>
    private void FixPhoto(OwnedTitle owned, string picture, bool background)
    {
        var editor = new FixWindow(picture, background) { Owner = _main };
        if (editor.ShowDialog() != true || editor.Result is not { } jpeg)
            return;
        try
        {
            _main.Titles.Correct(owned, owned with { Photo = _main.Photos.Keep(jpeg) });
            RefreshTitles();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not keep the photo: {ex.Message}";
        }
    }

    /// <summary>The kinds whose type needs no asking: it can be changed on the thing's own page.</summary>
    private string? PlainFormat => ShelfKind.IsDevice(_kind) ? "other"
        : _kind == OwnedTitle.Book ? "paperback"
        : _kind == OwnedTitle.BoardGame ? "game"
        : _kind == OwnedTitle.Item && _collection.Length > 0 ? _collection : null;

    private void AddFromPhoto()
    {
        if (PlainFormat is not { } format)
            return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "A photo of several things", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic" };
        if (dialog.ShowDialog(_main) != true)
            return;
        try
        {
            if (DiaryPictures.Shrink(dialog.FileName, 2000) is not { } whole) // turned the right way up, without where it was taken
            {
                Status.Text = "This PC cannot read that picture.";
                return;
            }
            var kept = _main.Photos.PathOf(_main.Photos.Keep(whole))!;
            var cut = new CutWindow(kept, []) { Owner = _main };
            cut.ShowDialog();
            var kind = ShelfKind.KindFor(_kind, format);
            foreach (var (name, jpeg) in cut.Named)
            {
                var title = new OwnedTitle(kind, format, name, Photo: _main.Photos.Keep(jpeg));
                if (_main.Titles.Has(title))
                    Status.Text = $"{name} is on the shelf already.";
                else
                    _main.Titles.Add(title);
            }
            RefreshTitles();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not add them: {ex.Message}";
        }
    }

    // the things that share one photo get a piece of it each
    private void CutOut(List<OwnedTitle> sharing, string picture)
    {
        var cut = new CutWindow(picture, [.. sharing.Select(s => s.Color is { Length: > 0 } color ? $"{s.Title} ({color})" : s.Title)]) { Owner = _main };
        if (cut.ShowDialog() != true)
            return;
        try
        {
            for (var i = 0; i < sharing.Count; i++)
                if (cut.Results[i] is { } jpeg)
                    _main.Titles.Correct(sharing[i], sharing[i] with { Photo = _main.Photos.Keep(jpeg) });
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not keep the photos: {ex.Message}";
        }
        RefreshTitles();
    }

    private async Task OpenThenRead(OwnedTitle book, object tile)
    {
        if (_main.BookFileOf(book) is not null && tile is FrameworkElement spot)
            await Moments.OpenBook(spot, book.Title);
        _main.ReadBook(book);
    }

    private void Title_Menu(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TitleItem item } tile)
            return;
        var choices = new List<(string Label, Action Do)>();
        if (item.Owned is { Kind: OwnedTitle.Movie } title)
        {
            var work = _main.VideoOf(title);
            if (_main.VideoLinks.Of(work) is not null)
                choices.Add((work.At(null)?.Seconds is null ? "Play" : "Resume", () => _main.PlayNextVideo(title)));
        }
        if (item.Owned is { Kind: OwnedTitle.Book, Format: not "audiobook" } book)
        {
            choices.Add(("Read", () => _ = OpenThenRead(book, tile)));
            if (_main.BookFileOf(book) is not null)
                choices.Add(("Use another file...", () => _main.ReadBook(book, again: true)));
        }
        if (item.Owned is { Kind: OwnedTitle.Movie } film && _main.VideoLinks.Of(_main.VideoOf(film)) is not null)
            choices.Add(("Play on a TV", () => _main.CastVideo(film)));
        if (item.Owned is { Photo: { } photo } owned && _main.Photos.PathOf(photo) is { } picture)
        {
            choices.Add(("Crop photo...", () => CropPhoto(owned, picture)));
            choices.Add(("Straighten photo...", () => FixPhoto(owned, picture, background: false)));
            choices.Add(("Remove background...", () => FixPhoto(owned, picture, background: true)));
            var sharing = _main.Titles.All().Where(o => o.Photo == owned.Photo).ToList();
            if (sharing.Count > 1)
                choices.Add(($"Cut out all {sharing.Count} from this photo...", () => CutOut(sharing, picture)));
        }
        if (ProgressTracker.SupportsProgress(_kind))
        {
            void SetState(ProgressState state)
            {
                var status = ProgressTracker.ToStatus(state);
                DateOnly? day = state is ProgressState.InProgress or ProgressState.Finished ? DateOnly.FromDateTime(DateTime.Today) : null;
                _main.Notes.Set(item.Work, [TitleNote.Status(status, day)]);
                RefreshTitles();
            }
            var current = item.Work.Progress;
            choices.Add(((current == ProgressState.NotStarted ? "✓ " : "") + "Not started", () => SetState(ProgressState.NotStarted)));
            choices.Add(((current == ProgressState.InProgress ? "✓ " : "") + "In progress", () => SetState(ProgressState.InProgress)));
            choices.Add(((current == ProgressState.Finished ? "✓ " : "") + "Finished", () => SetState(ProgressState.Finished)));
        }
        if (choices.Count == 0)
            return;
        choices.Add(("Details", () => _main.ShowTitlePage(item.Owned?.Kind ?? _kind, item.Owned, item.Steam, audio: item.Audio)));
        e.Handled = true;
        _main.ShowChoices(tile, choices);
    }
}
