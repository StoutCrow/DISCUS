using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Edits everything a song's file holds, for one song or hundreds. Typing only fills in the rows; Save shows what will change,
/// then writes it, and a save can be undone. The fields are in MetadataWindow.Form.cs, the tools in MetadataWindow.Tools.cs.</summary>
public partial class MetadataWindow : Window
{
    private sealed record ReviewLine(string Who, string Field, string From, string Arrow, string To, string? Tip);
    private sealed record AddItem(string Name, string By, string Count, IReadOnlyList<Track> Tracks);

    private readonly MainWindow _main;
    private readonly ObservableCollection<SongRow> _rows = [];
    private readonly EditHistory _history = new(Path.Combine(App.SettingsDir, "song-edits"));
    private readonly Stack<RenameBatch> _renameHistory = new();
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _stop;
    private bool _busy, _filling, _fromForm, _refreshQueued, _reviewing;

    internal MetadataWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Songs.ItemsSource = _rows;
        Closing += OnClosing;
        Closed += (_, _) => _closed.Cancel();
        ShowUndo();
        Refresh();
    }

    internal bool Unsaved => _rows.Any(r => r.Changed);

    private List<SongRow> Selected => _rows.Count == 1 ? [.. _rows] : [.. Songs.SelectedItems.Cast<SongRow>()];

    private static string SongCount(int n) => $"{n:N0} {(n == 1 ? "song" : "songs")}";

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            StatusText.Text = "Still saving. Press Stop first, or wait for it to finish.";
        }
        else if (Unsaved && !PromptWindow.Confirm(this.IsVisible ? this : _main, "Edit song info",
            $"The changes to {SongCount(_rows.Count(r => r.Changed))} are not saved.", "Leave without saving"))
            e.Cancel = true;
    }

    // ---- the list ----

    /// <summary>Shows these songs; next to the ones already here when those have unsaved changes.</summary>
    internal async Task OpenAsync(IReadOnlyList<Track> tracks)
    {
        if (_busy)
            return;
        if (!Unsaved)
            _rows.Clear();
        await AddAsync(tracks);
    }

    private async Task AddAsync(IReadOnlyList<Track> tracks)
    {
        ShowView(EditView);
        var here = _rows.Select(r => r.Path ?? r.Track.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = tracks.Select(t => (Track: t, Path: _main.LocalCopy(t)?.PlaybackUri)).Where(t => here.Add(t.Path ?? t.Track.Id)).ToList();
        if (wanted.Count == 0)
        {
            Refresh();
            return;
        }
        SetBusy(true, wanted.Count, canStop: false);
        StatusText.Text = $"Reading {SongCount(wanted.Count)}...";
        var done = 0;
        var made = await Task.Run(() => wanted.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(w =>
        {
            var row = MakeRow(w.Track, w.Path);
            var n = Interlocked.Increment(ref done);
            if (n % 10 == 0)
                Dispatcher.BeginInvoke(() => Progress.Value = n);
            return row;
        }).ToList());
        _filling = true;
        foreach (var row in made.OrderBy(r => UnifiedLibrary.Normalize(r["album"])).ThenBy(r => Natural(r["disc"])).ThenBy(r => Natural(r["track"])).ThenBy(r => Natural(r.FileName)))
        {
            row.PropertyChanged += Row_PropertyChanged;
            _rows.Add(row);
        }
        _filling = false;
        SetBusy(false);
        Songs.SelectAll();
        var serverOnly = _rows.Count(r => !r.Editable && !r.HasError);
        StatusText.Text = serverOnly == 0 ? ""
            : $"{SongCount(serverOnly)} {(serverOnly == 1 ? "is" : "are")} only on your server, which lets apps change just the favorite and the rating.";
        Refresh();
    }

    private static SongRow MakeRow(Track track, string? path)
    {
        try
        {
            if (path is not null)
                return new SongRow(track, path, WithMarks(TagSheet.Read(path), track));
        }
        catch (Exception ex) // TagLib# throws all sorts on a damaged file
        {
            var broken = new SongRow(track, null, FromTrack(track));
            broken.Fail($"This file could not be read, so it can't be edited. ({ex.Message})");
            return broken;
        }
        return new SongRow(track, null, FromTrack(track));
    }

    private static Dictionary<string, string> FromTrack(Track t) => WithMarks(new()
    {
        ["title"] = t.Title, ["artist"] = t.Artist ?? "", ["album"] = t.Album ?? "", ["genre"] = t.Genre ?? "", ["date"] = t.Year > 0 ? $"{t.Year}" : "",
    }, t);

    private static Dictionary<string, string> WithMarks(Dictionary<string, string> values, Track track)
    {
        values[TagFields.Favorite] = track.Starred ? "1" : "";
        values[TagFields.Rating] = track.Rating > 0 ? $"{track.Rating}" : "";
        return values;
    }

    /// <summary>So that 2 comes before 10.</summary>
    private static string Natural(string text) => Regex.Replace(text.ToLowerInvariant(), @"\d+", m => m.Value.PadLeft(8, '0'));

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]" && !_filling)
            Refresh(form: !_fromForm);
    }

    private bool _formToo;

    /// <summary>Counts, buttons and the form follow the rows, once per burst of changes.</summary>
    private void Refresh(bool form = true)
    {
        _formToo |= form;
        if (_refreshQueued)
            return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _refreshQueued = false;
            var changed = _rows.Count(r => r.Changed);
            CountText.Text = _rows.Count == 0 ? "" : _rows.Count == 1 ? (changed == 1 ? "Changed, not saved" : "")
                : $"{SongCount(_rows.Count)}, {(changed == 0 ? "none" : $"{changed:N0}")} changed";
            SaveButton.Content = _reviewing ? $"Save {SongCount(changed)}" : changed > 1 ? "Review and save..." : "Save";
            SaveButton.IsEnabled = changed > 0 && !_busy;
            DiscardButton.IsEnabled = changed > 0 && !_busy;
            ToolsButton.IsEnabled = LookupButton.IsEnabled = _rows.Count > 0 && !_busy && EditView.IsVisible;
            AddButton.IsEnabled = !_busy;
            var one = _rows.Count == 1;
            Songs.Visibility = one ? Visibility.Collapsed : Visibility.Visible;
            ListColumn.Width = one ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            // a tool works on the list, so the list gets all the room while one is open
            var listOnly = !one && ToolPanel.Visibility == Visibility.Visible;
            FormPanel.Visibility = listOnly ? Visibility.Collapsed : Visibility.Visible;
            GapColumn.Width = new GridLength(one || listOnly ? 0 : 20);
            FormColumn.Width = one ? new GridLength(1, GridUnitType.Star) : new GridLength(listOnly ? 0 : 400);
            FormColumn.MaxWidth = one ? 760 : double.PositiveInfinity;
            if (_formToo)
                FillForm();
            _formToo = false;
        }, DispatcherPriority.Background);
    }

    private void Songs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && e.OriginalSource == Songs)
            Refresh();
    }

    private void Songs_BeginningEdit(object sender, DataGridBeginningEditEventArgs e) => e.Cancel = _busy || e.Row.Item is SongRow { Editable: false };

    private string? _sorted;

    private void Songs_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var key = e.Column.SortMemberPath;
        string By(SongRow r) => Natural(key == "file" ? r.FileName : r[key]);
        var sorted = _sorted == key ? _rows.OrderByDescending(By).ToList() : _rows.OrderBy(By).ToList();
        _sorted = _sorted == key ? null : key;
        Reorder(sorted);
    }

    private void Reorder(IReadOnlyList<SongRow> order)
    {
        var chosen = Songs.SelectedItems.Cast<SongRow>().ToHashSet();
        _filling = true;
        _rows.Clear();
        foreach (var row in order)
            _rows.Add(row);
        if (chosen.Count == _rows.Count)
            Songs.SelectAll();
        else
            foreach (var row in chosen)
                Songs.SelectedItems.Add(row);
        _filling = false;
        Refresh();
    }

    /// <summary>More columns when there is room for them, instead of a bar to scroll sideways.</summary>
    private void Songs_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        static Visibility If(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
        var width = Songs.ActualWidth;
        AlbumColumn.Visibility = If(width > 440);
        YearColumn.Visibility = If(width > 620);
        FileColumn.Visibility = If(width > 760);
        OwnerColumn.Visibility = If(width > 900);
        GenreColumn.Visibility = If(width > 1020);
    }

    private void Songs_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || e.OriginalSource is TextBox || _busy)
            return;
        e.Handled = true;
        TakeOut();
    }

    /// <summary>Takes the selected songs out of this list; the files stay.</summary>
    private void TakeOut()
    {
        var chosen = Selected;
        if (chosen.Any(r => r.Changed) && !PromptWindow.Confirm(_main, "Edit song info", "Some of these songs have changes that are not saved.", "Take them out anyway"))
            return;
        _filling = true;
        foreach (var row in chosen)
            _rows.Remove(row);
        _filling = false;
        if (_rows.Count == 0)
            ShowAdd();
        Refresh();
    }

    // ---- adding songs ----

    private void ShowView(FrameworkElement view)
    {
        foreach (var v in new FrameworkElement[] { EditView, AddView, ReviewView })
            v.Visibility = v == view ? Visibility.Visible : Visibility.Collapsed;
        _reviewing = view == ReviewView && _reviewing;
        if (view != EditView)
            ToolPanel.Visibility = Visibility.Collapsed;
        BackButton.Visibility = view == ReviewView ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Visibility = DiscardButton.Visibility = view == AddView ? Visibility.Collapsed : Visibility.Visible;
        DiscardButton.Visibility = view == EditView ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private void AddButton_Click(object sender, RoutedEventArgs e) => ShowAdd();

    internal void ShowAdd()
    {
        ShowView(AddView);
        AddCancel.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = "";
        FillAdd();
        AddSearch.Focus();
    }

    private string AddKind => AddKinds.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "album";

    private void AddKind_Checked(object sender, RoutedEventArgs e)
    {
        if (AddList is not null)
            FillAdd();
    }

    private void AddSearch_TextChanged(object sender, TextChangedEventArgs e) => FillAdd();

    private void FillAdd()
    {
        var songs = _main.LocalSongs;
        AddSearchHint.Visibility = AddSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        static string Or(string? name, string none) => string.IsNullOrWhiteSpace(name) ? none : name;
        IEnumerable<AddItem> Group(Func<Track, string> key, Func<IGrouping<string, Track>, (string Name, string By)> name) =>
            songs.GroupBy(key).Select(g => (Label: name(g), Songs: g.ToList())).Select(g => new AddItem(g.Label.Name, g.Label.By, SongCount(g.Songs.Count), g.Songs));
        var items = AddKind switch
        {
            "artist" => Group(t => UnifiedLibrary.Normalize(t.AlbumBy), g => (Or(g.First().AlbumBy, "No artist"), "")),
            "genre" => Group(t => UnifiedLibrary.Normalize(t.Genre), g => (Or(g.First().Genre, "No genre"), "")),
            "song" => songs.Select(t => new AddItem(t.Title, $"  {t.Artist}", "", [t])),
            _ => Group(t => $"{UnifiedLibrary.Normalize(t.AlbumBy)}|{UnifiedLibrary.Normalize(t.Album)}", g => (Or(g.First().Album, "No album"), $"  {g.First().AlbumBy}")),
        };
        var words = AddSearch.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        AddList.ItemsSource = items.Where(i => words.All(w => i.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || i.By.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        ShowAddCount();
    }

    private void AddList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowAddCount();

    private void ShowAddCount()
    {
        var chosen = AddList.SelectedItems.Cast<AddItem>().Sum(i => i.Tracks.Count);
        AddChosen.IsEnabled = chosen > 0;
        AddShown.IsEnabled = AddList.Items.Count > 0;
        AddNote.Text = _main.LocalSongs.Count == 0 ? "There is no music folder on this PC yet. Add one under Add music."
            : chosen > 0 ? $"{SongCount(chosen)} selected" : "Hold Ctrl or Shift to select several.";
    }

    private async void AddChosen_Click(object sender, RoutedEventArgs e) => await AddAsync(AddList.SelectedItems.Cast<AddItem>().SelectMany(i => i.Tracks).ToList());

    private async void AddShown_Click(object sender, RoutedEventArgs e) => await AddAsync(AddList.Items.Cast<AddItem>().SelectMany(i => i.Tracks).ToList());

    private async void AddList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AddList.SelectedItem is AddItem item)
            await AddAsync(item.Tracks);
    }

    private void AddCancel_Click(object sender, RoutedEventArgs e) => ShowView(EditView);

    // ---- saving ----

    private void SetBusy(bool busy, int total = 0, bool canStop = true)
    {
        _busy = busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        (Progress.Maximum, Progress.Value) = (Math.Max(total, 1), 0);
        StopButton.Visibility = busy && canStop ? Visibility.Visible : Visibility.Collapsed;
        EditView.IsEnabled = ToolPanel.IsEnabled = UndoButton.IsEnabled = BackButton.IsEnabled = !busy;
        Refresh(form: false);
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        _stop?.Cancel();
        StatusText.Text = "Stopping after this song...";
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => ShowView(EditView);

    private void DiscardButton_Click(object sender, RoutedEventArgs e)
    {
        var changed = _rows.Where(r => r.Changed).ToList();
        if (changed.Count > 1 && !PromptWindow.Confirm(_main, "Edit song info", $"This takes back what you typed for {SongCount(changed.Count)}.", "Discard changes"))
            return;
        foreach (var row in changed)
            row.Discard();
        StatusText.Text = "";
        Refresh();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        Songs.CommitEdit(DataGridEditingUnit.Row, true);
        var changed = _rows.Where(r => r.Changed).ToList();
        if (changed.Count == 0 || _busy)
            return;
        if (changed.FirstOrDefault(r => r.Problem is not null) is { } wrong)
        {
            ShowView(EditView);
            if (_rows.Count > 1)
            {
                Songs.SelectedItem = wrong;
                Songs.ScrollIntoView(wrong);
            }
            StatusText.Text = $"{wrong.FileName}: {wrong.Problem}";
            return;
        }
        if (changed.Count > 1 && !_reviewing)
        {
            ShowReview(changed);
            return;
        }
        await SaveAsync(changed);
    }

    /// <summary>One line for each different change, however many songs share it.</summary>
    private void ShowReview(IReadOnlyList<SongRow> changed)
    {
        ReviewList.ItemsSource = BulkEdit.Plan(changed).GroupBy(p => (p.Field, p.From, p.To)).OrderByDescending(g => g.Count()).Select(g =>
        {
            var names = g.Select(p => Name(p.Song)).ToList();
            return new ReviewLine(names.Count == 1 ? names[0] : SongCount(names.Count), g.Key.Field, g.Key.From.Length == 0 ? "(empty)" : OneLine(g.Key.From), "\u2192",
                g.Key.To.Length == 0 ? "(taken out)" : OneLine(g.Key.To), string.Join("\n", names.Take(20)) + (names.Count > 20 ? $"\nand {names.Count - 20:N0} more" : ""));
        }).ToList();
        ReviewTitle.Text = $"These changes go to {SongCount(changed.Count)}";
        ReviewNote.Text = "Nothing is saved yet. Everything else in the files stays as it is, and the whole save can be undone.";
        _reviewing = true;
        ShowView(ReviewView);
        StatusText.Text = "";
    }

    private static string Name(SongRow row) => row.Saved("title") is { Length: > 0 } title ? title : row.FileName;

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    private async Task SaveAsync(IReadOnlyList<SongRow> changed)
    {
        SetBusy(true, changed.Count);
        StatusText.Text = $"Saving {SongCount(changed.Count)}...";
        var stop = _stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var failed = new Dictionary<SongRow, string>();
        var marks = new List<MarkBefore>();
        var edits = new List<(SongRow Row, SongEdit Edit)>();
        foreach (var row in changed)
        {
            row.Fail(null);
            foreach (var (key, value) in row.Marks.ToList())
            {
                if (stop.IsCancellationRequested)
                    break;
                var before = new MarkBefore(row.Track.Source == TrackSource.Local ? "local" : "server", row.Track.Id, row.Track.Title, key, row.Saved(key));
                if (await _main.SetMarkAsync(row.Track, key, value) is { } error)
                    failed[row] = error;
                else
                {
                    marks.Add(before);
                    row.MarkSaved(key, value);
                }
            }
            if (row.Edit() is not { } edit)
                continue;
            if (edit.Lyrics is { } words && await _main.ServerHasWordTimesAsync(row.Track) && LrcParser.Parse(words) is not { HasWords: true })
                failed[row] = "Your server has these lyrics timed word by word, so they were kept.";
            else
                edits.Add((row, edit));
        }
        var files = edits.Select(x => x.Edit).ToList();
        var results = await Task.Run(() => _history.Save(files, n => Dispatcher.BeginInvoke(() => Progress.Value = n), stop.Token, marks));
        var saved = new List<SongRow>();
        for (var i = 0; i < results.Count; i++)
            if (results[i].Error is { } error)
                failed[edits[i].Row] = error;
            else
                saved.Add(edits[i].Row);
        await ReloadAsync(saved, keepTyped: false);
        foreach (var (row, error) in failed)
            row.Fail(error);
        SetBusy(false);
        ShowUndo();
        var ok = changed.Count(r => !r.Changed && !failed.ContainsKey(r));
        var said = ok == 0 ? "Nothing was saved." : $"Saved {SongCount(ok)}.{(saved.Count > 0 ? " Your sync carries it to the server." : "")}";
        if (stop.IsCancellationRequested)
            said += $" Stopped before the other {SongCount(changed.Count - ok - failed.Count)}.";
        StatusText.Text = said;
        _reviewing = false;
        if (failed.Count == 0)
            ShowView(EditView);
        else if (changed.Count == 1)
        {
            ShowView(EditView);
            StatusText.Text = failed.Values.First();
        }
        else
            ShowFailures(failed.Select(f => (Name(f.Key), f.Key.FileName, f.Value)).ToList(), "could not be saved", "They are as they were, and what you typed for them is kept, so you can save again.");
    }

    private void ShowFailures(IReadOnlyList<(string Name, string File, string Error)> failed, string what, string note)
    {
        ReviewTitle.Text = $"{SongCount(failed.Count)} {what}";
        ReviewNote.Text = note;
        ReviewList.ItemsSource = failed.Select(f => new ReviewLine(f.Name, "", f.File, "", f.Error, f.Error)).ToList();
        _reviewing = false;
        ShowView(ReviewView);
    }

    /// <summary>Reads the files again and tells the rest of the app.</summary>
    private async Task ReloadAsync(IReadOnlyList<SongRow> rows, bool keepTyped, IReadOnlyList<string>? others = null)
    {
        var pairs = new List<(Track Before, Track After)>();
        foreach (var row in rows)
        {
            if (row.Path is not { } path)
                continue;
            var (values, track) = await Task.Run(() =>
            {
                try
                {
                    return (TagSheet.Read(path), LocalLibraryScanner.ReadTrack(path));
                }
                catch (Exception) // gone or damaged since; the next look at the folder says so
                {
                    return (null, null);
                }
            });
            if (values is null || track is null)
                continue;
            var before = _main.LocalCopy(row.Track) ?? row.Track;
            pairs.Add((before, track));
            track.Rating = row.Track.Rating;
            track.Starred = row.Track.Starred;
            if (row.Track.Source == TrackSource.Local)
                row.Track = track;
            row.Reload(WithMarks(values, row.Track), keepTyped);
        }
        if (rows.Count == 0 && others is not { Count: > 0 })
            return;
        await _main.MetadataSavedAsync(pairs);
        // the lists were read again: go on with their songs, which know their copy on the server
        var listed = _main.LocalSongs.DistinctBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (row.Track.Source == TrackSource.Local && listed.TryGetValue(row.Track.Id, out var fresh))
                row.Track = fresh;
    }

    /// <summary>Another page (the look-up, the lyric pass) saved this file.</summary>
    internal async void FileChanged(string path)
    {
        if (_busy || _rows.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)) is not { } row)
            return;
        try
        {
            row.Reload(WithMarks(await Task.Run(() => TagSheet.Read(path)), row.Track), keepTyped: true);
        }
        catch (Exception) // half written; the row keeps what it showed
        {
        }
    }

    // ---- file renaming ----

    private async Task<IReadOnlyList<RenameResult>> ExecuteRenameAsync(IReadOnlyList<RenameOp> ops)
    {
        SetBusy(true, ops.Count, canStop: false);
        StatusText.Text = $"Renaming {SongCount(ops.Count)}...";
        var (results, undo) = await Task.Run(() => FileRename.Execute(ops));
        if (undo is not null)
            _renameHistory.Push(undo);
        var moved = results.Where(r => r.Error is null).ToList();
        if (moved.Count > 0)
            await ApplyRenamedRowsAsync(moved);
        SetBusy(false);
        ShowUndo();
        return results;
    }

    private async Task ApplyRenamedRowsAsync(IReadOnlyList<RenameResult> moved)
    {
        var byOldPath = moved.ToDictionary(r => r.From, r => r.To, StringComparer.OrdinalIgnoreCase);
        var chosen = Songs.SelectedItems.Cast<SongRow>().ToHashSet();
        var pairs = new List<(Track Before, Track After)>();
        var replaced = new List<(int Index, SongRow Fresh, bool WasSelected)>();

        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row.Path is not { } oldPath || !byOldPath.TryGetValue(oldPath, out var newPath))
                continue;
            var freshTrack = await Task.Run(() =>
            {
                try { return LocalLibraryScanner.ReadTrack(newPath); }
                catch (Exception) { return null; }
            });
            var before = _main.LocalCopy(row.Track) ?? row.Track;
            var targetTrack = freshTrack ?? row.Track;
            if (freshTrack is not null)
            {
                freshTrack.Rating = row.Track.Rating;
                freshTrack.Starred = row.Track.Starred;
                pairs.Add((before, freshTrack));
            }
            var saved = row.Keys.ToDictionary(k => k, row.Saved);
            var freshRow = new SongRow(row.Track.Source == TrackSource.Local ? targetTrack : row.Track, newPath, saved);
            foreach (var (k, v) in row.Typed)
                freshRow[k] = v;
            freshRow.Cover = row.Cover;
            freshRow.Lyrics = row.Lyrics;
            freshRow.PropertyChanged += Row_PropertyChanged;
            replaced.Add((i, freshRow, chosen.Contains(row)));
        }

        _filling = true;
        foreach (var (index, freshRow, wasSelected) in replaced)
        {
            _rows[index] = freshRow;
            if (wasSelected && _rows.Count > 1)
                Songs.SelectedItems.Add(freshRow);
        }
        _filling = false;

        if (pairs.Count > 0)
        {
            await _main.MetadataSavedAsync(pairs);
            var listed = _main.LocalSongs.DistinctBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var (_, freshRow, _) in replaced)
                if (freshRow.Track.Source == TrackSource.Local && listed.TryGetValue(freshRow.Track.Id, out var fresh))
                    freshRow.Track = fresh;
        }
        Refresh();
    }

    // ---- undo ----

    private bool NextUndoIsRename()
    {
        var lastSave = _history.Latest();
        if (!_renameHistory.TryPeek(out var lastRename))
            return false;
        return lastSave is null || lastRename.When >= lastSave.When;
    }

    private void ShowUndo()
    {
        if (NextUndoIsRename() && _renameHistory.TryPeek(out var rename))
        {
            UndoButton.Visibility = Visibility.Visible;
            UndoButton.Content = $"Undo last rename ({SongCount(rename.Moves.Count)})";
            UndoButton.ToolTip = $"Renamed {rename.When:g}. Each press goes back one step.";
            return;
        }
        var last = _history.Latest();
        UndoButton.Visibility = last is null ? Visibility.Collapsed : Visibility.Visible;
        if (last is null)
            return;
        UndoButton.Content = $"Undo last save ({SongCount(last.Songs)})";
        UndoButton.ToolTip = $"Saved {last.When:g}. Each press goes back one save.";
    }

    private async void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        if (NextUndoIsRename() && _renameHistory.TryPeek(out var rename))
        {
            if (rename.Moves.Count > 1 && !PromptWindow.Confirm(_main, "Edit song info", $"This renames {SongCount(rename.Moves.Count)} back to how they were named at {rename.When:g}.", "Undo that rename"))
                return;
            _renameHistory.Pop();
            SetBusy(true, rename.Moves.Count, canStop: false);
            StatusText.Text = "Undoing rename...";
            var renameResults = await Task.Run(() => FileRename.Undo(rename));
            var undone = renameResults.Where(r => r.Error is null).ToList();
            if (undone.Count > 0)
                await ApplyRenamedRowsAsync(undone);
            var renameProblems = renameResults.Where(r => r.Error is not null)
                .Select(r => (Path.GetFileNameWithoutExtension(r.From), Path.GetFileName(r.From), r.Error!)).ToList();
            SetBusy(false);
            ShowUndo();
            StatusText.Text = $"Undone. {SongCount(undone.Count)} {(undone.Count == 1 ? "is" : "are")} named as before.";
            ShowView(EditView);
            if (renameProblems.Count > 0)
                ShowFailures(renameProblems, "could not be renamed back", "Files that were in use or already taken stayed as they are.");
            return;
        }
        if (_history.Latest() is not { } last)
            return;
        if (last.Songs > 1 && !PromptWindow.Confirm(_main, "Edit song info", $"This puts {SongCount(last.Songs)} back as they were before the save of {last.When:g}.", "Undo that save"))
            return;
        SetBusy(true, last.Songs, canStop: false);
        StatusText.Text = "Undoing...";
        var problems = new List<(string, string, string)>();
        foreach (var mark in _history.MarksOf(last))
        {
            var row = _rows.FirstOrDefault(r => r.Track.Id == mark.Id);
            var track = row?.Track ?? new Track { Id = mark.Id, Title = mark.Title, PlaybackUri = mark.Id, Source = mark.Source == "local" ? TrackSource.Local : TrackSource.Server };
            if (await _main.SetMarkAsync(track, mark.Key, mark.Value) is { } error)
                problems.Add((mark.Title, "", error));
            else
                row?.MarkSaved(mark.Key, mark.Value);
        }
        var results = await Task.Run(() => _history.Undo(last, n => Dispatcher.BeginInvoke(() => Progress.Value = n)));
        problems.AddRange(results.Where(r => r.Error is not null).Select(r => (Path.GetFileNameWithoutExtension(r.Path), Path.GetFileName(r.Path), r.Error!)));
        var paths = results.Where(r => r.Error is null).Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await ReloadAsync(_rows.Where(r => r.Path is not null && paths.Contains(r.Path)).ToList(), keepTyped: true, [.. paths]);
        SetBusy(false);
        ShowUndo();
        StatusText.Text = $"Undone. {SongCount(Math.Max(last.Songs - problems.Count, 0))} {(last.Songs - problems.Count == 1 ? "is" : "are")} as before that save.";
        ShowView(EditView);
        if (problems.Count > 0)
            ShowFailures(problems, "could not be put back", "Songs that were in use can be tried again with Undo last save.");
        else if (_rows.Count == 0)
            ShowView(AddView);
    }
}
