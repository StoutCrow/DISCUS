using System.IO;
using System.Net.Http;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Audiobooks from the folder the user chose, played by the podcast player so they stay out of the music, and the pictures of books.
public partial class MainWindow
{
    private IReadOnlyList<AudioBook> _audioBooks = [];
    private AudioPlaces? _audioPlaces;
    private BookCovers? _covers;
    private bool _audioLooked, _findingAudio, _findingCovers;

    private AudioBook? _onBook;
    private int _bookPart;

    private AudioPlaces AudioPlaces => _audioPlaces ??= new AudioPlaces(App.SettingsDir);

    private BookCovers Covers => _covers ??= new BookCovers(Path.Combine(App.SettingsDir, "book-covers"));

    /// <summary>Why the audiobook folder could not be read, or null.</summary>
    internal string? AudioProblem { get; private set; }

    /// <summary>What was found last; looks for the first time when nothing did yet.</summary>
    internal IReadOnlyList<AudioBook> FoundAudioBooks()
    {
        if (!_audioLooked)
            FindAudioBooks();
        return _audioBooks;
    }

    internal AudioBook? AudioOf(TitleWork work) => _audioBooks.FirstOrDefault(b => OwnedTitle.Plain(b.Title) == OwnedTitle.Plain(work.Title));

    /// <summary>Its own, or else that of its audiobook or of another edition.</summary>
    private string? BookPicture(OwnedTitle title) => Covers.Of(title.Cover)
        ?? _audioBooks.FirstOrDefault(b => OwnedTitle.Plain(b.Title) == OwnedTitle.Plain(title.Title))?.Picture ?? EditionPicture(title.Title);

    internal string? PictureOf(AudioBook book) => book.Picture ?? EditionPicture(book.Title);

    private string? EditionPicture(string title) => Titles.All().Where(t => t.Kind == OwnedTitle.Book && OwnedTitle.Plain(t.Title) == OwnedTitle.Plain(title))
        .Select(t => Covers.Of(t.Cover)).FirstOrDefault(p => p is not null);

    /// <summary>Reads the audiobook folder again, in the background.</summary>
    internal async void FindAudioBooks()
    {
        _audioLooked = true;
        if (_findingAudio)
            return;
        _findingAudio = true;
        try
        {
            string? folder;
            do
            {
                folder = App.Settings.AudiobookFolder;
                var covers = Covers;
                var had = AudioProblem;
                IReadOnlyList<AudioBook> found = _audioBooks;
                AudioProblem = null;
                try
                {
                    found = folder is null ? [] : await Task.Run(() => AudioBooks.Find(folder, covers));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AudioProblem = ex.Message;
                    found = [];
                }
                var same = had == AudioProblem && found.Select(b => (b.Id, b.Title, b.Seconds, b.Picture)).SequenceEqual(_audioBooks.Select(b => (b.Id, b.Title, b.Seconds, b.Picture)));
                _audioBooks = found;
                if (!same)
                    _shelf?.RefreshTitles();
            }
            while (folder != App.Settings.AudiobookFolder); // another was chosen meanwhile
        }
        finally
        {
            _findingAudio = false;
        }
    }

    /// <summary>Gets the pictures of the books that have none yet, one after the other.</summary>
    internal async void FindCovers()
    {
        if (_findingCovers)
            return;
        _findingCovers = true;
        try
        {
            while (Titles.All().FirstOrDefault(t => t.Kind == OwnedTitle.Book && Covers.Needs(t.Cover)) is { Cover: { } cover })
                if (await Covers.GetAsync(_http, cover))
                    _shelf?.RefreshTitles();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // only pictures: the books show their titles, and the next visit asks again
        }
        finally
        {
            _findingCovers = false;
        }
    }

    /// <summary>What a barcode says when it is no music: opens what is on a shelf already, or looks the book up. False for any other.</summary>
    internal bool ScanToShelf(string typed)
    {
        var isbn = BookLookup.Isbn(typed);
        var digits = isbn ?? new string(typed.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length < 6)
            return false;
        Titles.Read();
        if (Titles.All().FirstOrDefault(t => t.Barcode?.TrimStart('0') == digits.TrimStart('0')) is { } mine)
        {
            ShowTitlePage(mine.Kind, mine);
            return true;
        }
        if (isbn is null)
            return false;
        ShowTitlePage(OwnedTitle.Book).LookUpIsbn(isbn);
        return true;
    }

    // ---- playing ----

    /// <summary>An episode or an audiobook: something with a place in it.</summary>
    private bool AirSeekable => _onEpisode is not null || _onBook is not null;

    private TimeSpan AirAt => _onBook is { } book && _air is not null ? TimeSpan.FromSeconds(book.StartOf(_bookPart)) + _air.Position : _air?.Position ?? TimeSpan.Zero;

    private TimeSpan AirLength => _onBook is { } book ? TimeSpan.FromSeconds(book.Seconds) : _air?.Duration ?? TimeSpan.Zero;

    private void AirSeek(TimeSpan to)
    {
        if (_onBook is not { } book)
        {
            _air?.Seek(to);
            return;
        }
        var (part, at) = book.Find(to.TotalSeconds);
        if (part == _bookPart && _air is { Error: null, Duration.Ticks: > 0 })
            _air.Seek(TimeSpan.FromSeconds(at));
        else
        {
            var playing = AirPlaying;
            OpenBookAt(to.TotalSeconds);
            if (!playing)
                _air!.Pause();
        }
    }

    private void OpenBookAt(double seconds)
    {
        var book = _onBook!;
        (_bookPart, var at) = book.Find(seconds);
        _airLeftAt = seconds;
        Air().Open(book.Parts[_bookPart].Path, TimeSpan.FromSeconds(at));
    }

    /// <summary>Seconds into it, wherever it was listened to last.</summary>
    internal double PlaceIn(AudioBook book) => _onBook?.Id == book.Id ? AirAt.TotalSeconds : AudioPlaces.Resume(book, TitleBook().Of(book).Heard);

    internal void PlayBook(AudioBook book)
    {
        if (_onBook?.Id == book.Id && _air?.Error is null)
        {
            if (!AirPlaying)
                AirToggle();
            return;
        }
        LeaveAir();
        HushMusic();
        _realDisc?.MusicStarted();
        Notes.Read(); // the phone may have gone on with it
        var from = PlaceIn(book);
        _onBook = book;
        _airSpeed = AudioPlaces.Of(book)?.Speed ?? 1;
        _airSavedAt = from < book.Seconds - 5 ? from : 0;
        Air().Speed = _airSpeed;
        OpenBookAt(_airSavedAt);
        ShowOnAir();
    }

    /// <summary>The chapter and who wrote it.</summary>
    private string BookLine()
    {
        var book = _onBook!;
        var chapter = book.Chapters.Count > 0 ? book.Chapters[book.ChapterAt(AirAt.TotalSeconds)].Name : null;
        return string.Join(" · ", new[] { chapter, book.By }.Where(s => s is not null)) is { Length: > 0 } line ? line : "Audiobook";
    }

    private void ShowChapters()
    {
        if (_onBook is not { } book)
            return;
        var now = book.ChapterAt(AirAt.TotalSeconds);
        ShowMenu(AirBar.ChaptersButton, book.Chapters.Select((c, i) => ($"{(i == now ? "\u2713  " : "")}{c.Name}", (Action)(() =>
        {
            AirSeek(TimeSpan.FromSeconds(c.Start));
            AirProgress();
        }))).ToList());
    }

    /// <summary>Often on this PC only; with <paramref name="share"/>, on a pause or the way out, also for the other devices.</summary>
    private void SaveBookPlace(bool share)
    {
        // with no length it is not open yet, failed or was closed by the sleep timer: its place then reads as the start
        if (_onBook is not { } book || _air is null || _air.Duration == TimeSpan.Zero)
            return;
        _airLeftAt = _airSavedAt = AirAt.TotalSeconds;
        KeepBook(() =>
        {
            AudioPlaces.Keep(book, _airLeftAt, _airSpeed);
            var work = TitleBook().Of(book);
            if (share && _airLeftAt >= 5 && work.Heard?.Value != (int)_airLeftAt)
                Notes.Set(work, [TitleNote.Listened((int)_airLeftAt, (int)book.Seconds), .. work.Starting(DateOnly.FromDateTime(DateTime.Today))]);
        });
        if (share)
            _shelf?.RefreshTitles();
    }

    private void KeepBook(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _airNote = $"Your place is not saved: {ex.Message}";
        }
    }

    private void BookPartEnded()
    {
        var book = _onBook!;
        if (_bookPart + 1 < book.Parts.Count)
        {
            OpenBookAt(book.StartOf(_bookPart + 1));
            return;
        }
        KeepBook(() =>
        {
            AudioPlaces.Keep(book, 0, _airSpeed);
            Notes.Set(TitleBook().Of(book), [TitleNote.Listened(0, 0), TitleNote.Status("finished", DateOnly.FromDateTime(DateTime.Today))]);
        });
        _onBook = null; // nothing left to remember
        _air!.Close();
        EndAir();
        _shelf?.RefreshTitles();
    }
}