using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>The fields beside the list: they show what the selected songs share, and typing changes all of them.</summary>
public partial class MetadataWindow
{
    /// <summary>One box: the songs it types into, and what each held when the box was made.</summary>
    private sealed record Box(string Key, List<SongRow> Rows, Dictionary<SongRow, string> Before, bool Mixed, TextBlock Label, TextBlock Hint, TextBlock Problem);

    private const string OtherTab = "Other", LyricsTab = "Lyrics";
    private string _tab = TagFields.Main;

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        _tab = (string)((RadioButton)sender).Tag;
        if (Form is not null)
        {
            FormScroll.ScrollToTop();
            FillForm();
        }
    }

    private void FillForm()
    {
        var rows = Selected;
        var editable = rows.Where(r => r.Editable).ToList();
        WhoText.Text = rows.Count switch { 0 => "No song selected", 1 => Name(rows[0]), _ => SongCount(rows.Count) };
        WhoText.ToolTip = rows.Count == 1 ? rows[0].FileName : null;
        FormScroll.Visibility = _tab == LyricsTab ? Visibility.Collapsed : Visibility.Visible;
        LyricsView.Visibility = _tab == LyricsTab ? Visibility.Visible : Visibility.Collapsed;
        CoverPick.IsEnabled = CoverMore.IsEnabled = CoverBox.AllowDrop = editable.Count > 0;
        _ = ShowCoverAsync(editable);
        if (_tab == LyricsTab)
        {
            _ = ShowLyricsAsync(rows);
            return;
        }
        _filling = true;
        Form.Children.Clear();
        if (rows.Count == 0)
            Form.Children.Add(Note("Pick songs in the list to edit them together. Ctrl+A picks them all."));
        else if (_tab == OtherTab)
            FillOther(rows, editable);
        else
        {
            var shown = editable.Count > 0 ? editable : rows; // a server song shows what is known of it
            var fields = TagFields.All.Where(f => f.Group == _tab).ToList();
            for (var i = 0; i < fields.Count; i++)
                Form.Children.Add(fields[i].Key switch
                {
                    "track" or "disc" => Row(fields[i], shown, fields[++i]), // "of" belongs on the same line
                    "compilation" => FlagRow(fields[i].Key, "Part of a compilation", editable),
                    _ => Row(fields[i], shown, null),
                });
            if (_tab == TagFields.Credits)
                Form.Children.Insert(0, Note("Put a ; between two names."));
            if (_tab == TagFields.Main)
            {
                if (rows.Count == 1)
                    Form.Children.Add(FileNameRow(rows[0]));
                Form.Children.Add(RatingRow(rows));
                Form.Children.Add(FlagRow(TagFields.Favorite, "Favorite", rows));
            }
        }
        _filling = false;
    }

    private TextBlock Note(string text) => new() { Text = text, Style = (Style)FindResource2("Note"), Margin = new Thickness(0, 0, 0, 8) };

    /// <summary>The content lives in the main window's page, so its own styles are asked for here.</summary>
    private object FindResource2(string key) => Resources[key] ?? _main.FindResource(key);

    private static Grid Line()
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        return grid;
    }

    private static T At<T>(T element, int column) where T : UIElement
    {
        Grid.SetColumn(element, column);
        return element;
    }

    private Grid Row(TagField field, List<SongRow> rows, TagField? of)
    {
        var grid = Line();
        var label = new TextBlock { Text = field.Label, Margin = new Thickness(0, 8, 8, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis };
        grid.Children.Add(label);
        // one title for a whole selection is a slip, not an edit
        var titles = field.Key == "title" && rows.Count > 1;
        if (of is null)
            grid.Children.Add(At(Input(field.Key, rows, label, titles ? "Edit titles in the list" : null), 1));
        else
        {
            var pair = new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 110 });
            pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            pair.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 110 });
            pair.Children.Add(Input(field.Key, rows, label, null));
            var word = new TextBlock { Text = of.Label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            pair.Children.Add(At(word, 1));
            pair.Children.Add(At(Input(of.Key, rows, word, null), 2));
            grid.Children.Add(At(pair, 1));
        }
        return grid;
    }

    private FrameworkElement Input(string key, List<SongRow> rows, TextBlock label, string? closed)
    {
        var (value, mixed) = BulkEdit.Shared(rows, key);
        var text = new TextBox { Text = value, IsEnabled = closed is null && rows.Any(r => r.Editable) && !TagFields.IsLocked(key) };
        AutomationProperties.SetName(text, TagFields.LabelOf(key));
        if (key == "comment")
            (text.AcceptsReturn, text.TextWrapping, text.MaxHeight) = (true, TextWrapping.Wrap, 90);
        var hint = new TextBlock { Text = closed ?? "Mixed", Style = (Style)FindResource2("Placeholder"), Visibility = mixed || closed is not null ? Visibility.Visible : Visibility.Collapsed };
        var problem = new TextBlock { Style = (Style)FindResource2("Note"), Margin = new Thickness(2, 2, 0, 2), Visibility = Visibility.Collapsed };
        var box = new Box(key, rows, rows.ToDictionary(r => r, r => r[key]), mixed, label, hint, problem);
        text.Tag = box;
        text.TextChanged += Input_TextChanged;
        var field = new Grid();
        field.Children.Add(text);
        field.Children.Add(hint);
        if (mixed && text.IsEnabled)
        {
            text.ToolTip = string.Join("\n", rows.Select(r => r[key].Length == 0 ? "(empty)" : r[key]).GroupBy(v => v).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key}  ({g.Count():N0})"));
            var clear = new Button { Content = "\u2715", FontSize = 11, Style = (Style)FindResource2("Btn"), Margin = new Thickness(0, 0, 2, 0), Padding = new Thickness(8, 0, 8, 0), MinHeight = 26,
                Background = System.Windows.Media.Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Take this out of all the selected songs" };
            clear.SetResourceReference(ForegroundProperty, "SubtleFg");
            text.Padding = new Thickness(6, 0, 28, 0);
            AutomationProperties.SetName(clear, $"Clear {TagFields.LabelOf(key)} in all");
            clear.Click += (_, _) =>
            {
                foreach (var row in rows)
                    row[key] = "";
            };
            field.Children.Add(clear);
        }
        var stack = new StackPanel();
        stack.Children.Add(field);
        stack.Children.Add(problem);
        ShowState(box, value);
        return stack;
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling || sender is not TextBox { Tag: Box box } text)
            return;
        _fromForm = true; // the form must not be rebuilt under the text being typed
        foreach (var row in box.Rows)
            row[box.Key] = text.Text.Length == 0 && box.Mixed ? box.Before[row] : text.Text; // emptied again: each keeps its own
        _fromForm = false;
        box.Hint.Visibility = box.Mixed && text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowState(box, text.Text.Trim());
    }

    private static void ShowState(Box box, string value)
    {
        var changed = box.Rows.Any(r => r.Typed.ContainsKey(box.Key));
        box.Label.SetResourceReference(TextBlock.ForegroundProperty, changed ? "AccentBrush" : "SubtleFg");
        box.Label.FontWeight = changed ? FontWeights.SemiBold : FontWeights.Normal;
        box.Label.ToolTip = !changed ? null : box.Rows.Count == 1 ? $"Was: {(box.Rows[0].Saved(box.Key) is { Length: > 0 } was ? was : "(empty)")}" : "Changed, not saved";
        box.Problem.Text = TagFields.Problem(box.Key, value) ?? "";
        box.Problem.Visibility = box.Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid FileNameRow(SongRow row)
    {
        var grid = Line();
        var label = new TextBlock { Text = "File name", Margin = new Thickness(0, 8, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        label.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        grid.Children.Add(label);

        var input = new TextBox { Text = row.FileName, IsEnabled = row.Editable };
        AutomationProperties.SetName(input, "File name");
        var rename = new Button { Content = "Rename", Style = (Style)FindResource2("Btn"), Margin = new Thickness(6, 0, 0, 0), IsEnabled = false };
        DockPanel.SetDock(rename, Dock.Right);
        var entry = new DockPanel();
        entry.Children.Add(rename);
        entry.Children.Add(input);

        var hint = new TextBlock { Style = (Style)FindResource2("Note"), Margin = new Thickness(2, 2, 0, 2), Visibility = Visibility.Collapsed };
        var stack = new StackPanel();
        stack.Children.Add(entry);
        stack.Children.Add(hint);

        void UpdateHint()
        {
            if (row.Path is not { } path)
            {
                rename.IsEnabled = false;
                hint.Visibility = Visibility.Collapsed;
                return;
            }
            var target = FileRename.ManualTarget(path, input.Text);
            if (target is null)
            {
                rename.IsEnabled = false;
                hint.Text = "Type a file name.";
                hint.Visibility = Visibility.Visible;
                return;
            }
            var targetName = Path.GetFileName(target);
            var same = string.Equals(path, target, StringComparison.Ordinal);
            var caseOnly = !same && string.Equals(path, target, StringComparison.OrdinalIgnoreCase);
            var exists = !same && !caseOnly && File.Exists(target);
            rename.IsEnabled = !same && !exists && !_busy;
            if (exists)
            {
                hint.Text = "Another file already has that name.";
                hint.Visibility = Visibility.Visible;
            }
            else if (!same && !string.Equals(input.Text.Trim(), targetName, StringComparison.Ordinal))
            {
                hint.Text = $"Will save as: {targetName}";
                hint.Visibility = Visibility.Visible;
            }
            else
                hint.Visibility = Visibility.Collapsed;
        }

        async Task DoRenameAsync()
        {
            if (row.Path is not { } path || _busy)
                return;
            var target = FileRename.ManualTarget(path, input.Text);
            if (target is null || string.Equals(path, target, StringComparison.Ordinal))
                return;
            var results = await ExecuteRenameAsync([FileRename.CreateOp(path, target)]);
            if (results is [{ Error: { } err }])
                StatusText.Text = err;
            else if (results is [{ Error: null, LrcMoved: var lrc }])
                StatusText.Text = lrc ? $"Renamed to {Path.GetFileName(target)} (and its .lrc file)." : $"Renamed to {Path.GetFileName(target)}.";
        }

        input.TextChanged += (_, _) => UpdateHint();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && rename.IsEnabled)
            {
                e.Handled = true;
                _ = DoRenameAsync();
            }
        };
        rename.Click += (_, _) => _ = DoRenameAsync();
        grid.Children.Add(At(stack, 1));
        return grid;
    }

    private Grid FlagRow(string key, string text, List<SongRow> rows)
    {
        var (value, mixed) = BulkEdit.Shared(rows, key);
        var check = new CheckBox { Content = text, IsChecked = mixed ? null : value == "1", IsEnabled = rows.Count > 0, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
        if (mixed)
            check.Content = $"{text} (mixed)";
        check.Click += (_, _) =>
        {
            var on = check.IsChecked == true;
            foreach (var row in rows)
                row[key] = on ? "1" : "";
        };
        var grid = Line();
        grid.Children.Add(At(check, 1));
        return grid;
    }

    private Grid RatingRow(List<SongRow> rows)
    {
        var (value, mixed) = BulkEdit.Shared(rows, TagFields.Rating);
        var now = int.TryParse(value, out var n) ? n : 0;
        var grid = Line();
        var label = new TextBlock { Text = "Rating", VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, rows.Any(r => r.Typed.ContainsKey(TagFields.Rating)) ? "AccentBrush" : "SubtleFg");
        grid.Children.Add(label);
        var stars = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 0, 0, 0) };
        for (var i = 1; i <= 5; i++)
        {
            var star = i;
            var button = new Button { Content = star <= now ? "\u2605" : "\u2606", FontSize = 17, Style = (Style)FindResource2("Btn"), Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent, ToolTip = star == now ? "Take the rating off" : $"{star} of 5" };
            AutomationProperties.SetName(button, $"Rate {star} of 5");
            button.Click += (_, _) =>
            {
                foreach (var row in rows)
                    row[TagFields.Rating] = star == now ? "" : $"{star}";
            };
            stars.Children.Add(button);
        }
        if (mixed)
            stars.Children.Add(new TextBlock { Text = "Mixed", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Style = (Style)FindResource2("Note") });
        grid.Children.Add(At(stars, 1));
        return grid;
    }

    private void FillOther(List<SongRow> rows, List<SongRow> editable)
    {
        Form.Children.Add(Note("Other tags in the file. Ids and volume measurements are shown but not edited, because the server and the player depend on them."));
        foreach (var key in editable.SelectMany(r => r.Keys).Where(k => k.StartsWith(TagFields.OtherPrefix, StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(TagFields.IsLocked).ThenBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var row = Row(new TagField(key, TagFields.LabelOf(key), OtherTab), editable, null);
            ((TextBlock)row.Children[0]).ToolTip ??= TagFields.LabelOf(key);
            Form.Children.Add(row);
        }
        var add = new DockPanel { Margin = new Thickness(0, 8, 0, 12) };
        var name = new TextBox();
        AutomationProperties.SetName(name, "Name of a new tag");
        var button = new Button { Content = "Add a tag", Style = (Style)FindResource2("Btn"), Margin = new Thickness(6, 0, 0, 0), IsEnabled = editable.Count > 0 };
        button.Click += (_, _) =>
        {
            var typed = name.Text.Trim();
            var known = TagFields.All.FirstOrDefault(f => f.Key.Equals(typed, StringComparison.OrdinalIgnoreCase) || f.Label.Equals(typed, StringComparison.OrdinalIgnoreCase));
            if (typed.Length == 0 || typed.Any(c => c is '=' or < ' ' or > '~')) // what every kind of file takes as a name
                StatusText.Text = "Type a name for the tag in plain letters first.";
            else if (known is not null)
                StatusText.Text = $"{known.Label} has a box of its own under {known.Group}.";
            else if (TagFields.IsLocked(TagFields.OtherPrefix + typed))
                StatusText.Text = "That one is not edited here.";
            else
            {
                Form.Children.Insert(Form.Children.IndexOf(add), Row(new TagField(TagFields.OtherPrefix + typed, typed, OtherTab), editable, null));
                name.Text = "";
                StatusText.Text = "";
            }
        };
        DockPanel.SetDock(button, Dock.Right);
        add.Children.Add(button);
        var hint = new TextBlock { Text = "Name of a new tag", Style = (Style)FindResource2("Placeholder") };
        name.TextChanged += (_, _) => hint.Visibility = name.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var entry = new Grid();
        entry.Children.Add(name);
        entry.Children.Add(hint);
        add.Children.Add(entry);
        Form.Children.Add(add);
        if (rows.Count != 1 || rows[0].Path is not { } path)
            return;
        Form.Children.Add(Note($"{path}\n{string.Join(", ", new[] { rows[0].Track.Format, rows[0].Track.Duration.ToString(@"m\:ss") }.Where(s => !string.IsNullOrEmpty(s)))}"));
        var show = new Button { Content = "Show in folder", Style = (Style)FindResource2("Btn"), HorizontalAlignment = HorizontalAlignment.Left };
        show.Click += (_, _) => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        Form.Children.Add(show);
    }

    // ---- cover ----

    private int _coverToken;
    private byte[]? _shownCover;

    private async Task ShowCoverAsync(List<SongRow> rows)
    {
        var token = ++_coverToken;
        const int most = 200; // enough to tell whether they differ, without reading a whole library
        var folder = App.Settings.MusicFolder;
        var asked = rows.Take(most).Select(r => (r.Path, r.Cover)).ToList();
        var (first, kinds, none) = await Task.Run(() =>
        {
            var seen = new HashSet<string>();
            byte[]? picture = null;
            var without = 0;
            foreach (var (path, cover) in asked)
            {
                if (token != _coverToken)
                    break;
                var bytes = cover is not null ? cover.Image : LocalCover.Read(path!, folder);
                if (bytes is null)
                {
                    without++;
                    continue;
                }
                picture ??= bytes;
                seen.Add(Convert.ToHexString(SHA256.HashData(bytes)));
            }
            return (picture, seen.Count, without);
        });
        if (token != _coverToken)
            return;
        _shownCover = first;
        var image = Decode(first, 240);
        CoverImage.Source = image;
        CoverNone.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        var size = first is null ? "" : Size(first);
        var said = rows.Count == 0 ? "" : kinds == 0 ? "No cover" : kinds > 1 ? $"{kinds} different covers{(none > 0 ? $", {none:N0} without" : "")}" : none > 0 ? $"One cover, {none:N0} without" : rows.Count > 1 ? $"The same cover\n{size}" : size;
        CoverText.Text = rows.Any(r => r.Cover is not null) ? $"{said}\nChanged, not saved" : said;
    }

    private static string Size(byte[] bytes)
    {
        try
        {
            var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return $"{frame.PixelWidth} \u00d7 {frame.PixelHeight}, {Math.Max(bytes.Length / 1024, 1):N0} KB";
        }
        catch (Exception ex) when (IsPictureTrouble(ex))
        {
            return "";
        }
    }

    private static bool IsPictureTrouble(Exception ex) =>
        ex is NotSupportedException or InvalidOperationException or FileFormatException or ArgumentException or IOException or UnauthorizedAccessException or OverflowException;

    private static BitmapImage? Decode(byte[]? bytes, int width)
    {
        if (bytes is not { Length: > 0 })
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(bytes);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (IsPictureTrouble(ex))
        {
            return null;
        }
    }

    private void UseCover(byte[] bytes)
    {
        try
        {
            // players read JPEG and PNG; anything else Windows can open is made into a JPEG
            if (bytes is not ([0xFF, 0xD8, ..] or [0x89, 0x50, 0x4E, 0x47, ..]))
                bytes = Jpeg(BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            if (Decode(bytes, 64) is null)
                throw new FileFormatException();
        }
        catch (Exception ex) when (IsPictureTrouble(ex))
        {
            StatusText.Text = "That is not a picture this PC can open.";
            return;
        }
        StatusText.Text = "";
        SetCover(new CoverEdit(bytes));
    }

    private void SetCover(CoverEdit? cover)
    {
        foreach (var row in Selected)
            row.Cover = cover;
    }

    private static byte[] Jpeg(BitmapSource picture)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(picture));
        var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private void UseCoverFile(string path)
    {
        try
        {
            UseCover(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not open that picture: {ex.Message}";
        }
    }

    private void CoverPick_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a cover", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.tif;*.tiff" };
        if (dialog.ShowDialog(_main) == true)
            UseCoverFile(dialog.FileName);
    }

    private void Cover_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            UseCoverFile(files[0]);
        e.Handled = true;
    }

    private void CoverMore_Click(object sender, RoutedEventArgs e)
    {
        var items = new List<(string, Action)>
        {
            ("Paste a picture", () =>
            {
                try
                {
                    if (Clipboard.GetImage() is { } picture)
                        UseCover(Jpeg(picture));
                    else if (Clipboard.GetFileDropList() is { Count: > 0 } files)
                        UseCoverFile(files[0]!);
                    else
                        StatusText.Text = "There is no picture to paste. Copy one first.";
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    StatusText.Text = "Another app is using the clipboard. Try again in a moment.";
                }
            }),
        };
        if (_shownCover is { } shown)
        {
            items.Add(("Save this picture as...", () =>
            {
                var png = shown is [0x89, 0x50, ..];
                var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save the cover", FileName = png ? "cover.png" : "cover.jpg", Filter = png ? "PNG picture|*.png" : "JPEG picture|*.jpg" };
                if (dialog.ShowDialog(_main) != true)
                    return;
                try
                {
                    File.WriteAllBytes(dialog.FileName, shown);
                    StatusText.Text = "Picture saved.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    StatusText.Text = $"Could not save the picture: {ex.Message}";
                }
            }));
            items.Add(("Take the cover out", () => SetCover(new CoverEdit(null))));
        }
        if (Selected.Any(r => r.Cover is not null))
            items.Add(("Keep the old cover", () => SetCover(null)));
        _main.ShowTapeMenu(CoverMore, items);
    }

    // ---- lyrics ----

    private int _lyricsToken;
    private string _lyricsSaved = "";
    private SongRow? _lyricsRow;

    private async Task ShowLyricsAsync(List<SongRow> rows)
    {
        var token = ++_lyricsToken;
        LyricsMissing.Visibility = rows.Count == 1 ? Visibility.Collapsed : Visibility.Visible;
        LyricsBox.Visibility = LyricsFile.Visibility = LyricsTime.Visibility = rows is [{ Editable: true }] ? Visibility.Visible : Visibility.Collapsed;
        if (rows is not [{ Path: { } path } row])
        {
            _lyricsRow = null;
            LyricsNote.Text = rows.Count == 1 ? "This song is only on your server, so its lyrics can't be edited here."
                : rows.Count == 0 ? "Pick one song in the list to edit its lyrics." : "Every song has its own words, so pick one song in the list to edit them.";
            return;
        }
        var text = await Task.Run(() => ReadLyrics(path));
        if (token != _lyricsToken)
            return;
        _lyricsRow = row;
        _lyricsSaved = text;
        _filling = true;
        if (LyricsBox.Text != (row.Lyrics ?? text))
            LyricsBox.Text = row.Lyrics ?? text;
        _filling = false;
        LyricsTime.IsEnabled = text.Length > 0 && row.Lyrics is null;
        LyricsNote.Text = LrcParser.Parse(text) switch
        {
            _ when _main.Hand.Load(row.Track) is not null => "You timed this song yourself, and that timing is what the player shows. The words below are the ones beside the file.",
            null => "No lyrics yet. Type or paste them, with or without times like [01:23.45].",
            { HasWords: true } => "Timed word by word. Keep the times in < > when you change a word, or the save is refused.",
            { Synced: true } => "Timed line by line. Keep the times in [ ] at the start of each line.",
            _ => "These lyrics have no times.",
        };
    }

    private static string ReadLyrics(string path)
    {
        try
        {
            var lrc = Path.ChangeExtension(path, ".lrc");
            if (File.Exists(lrc))
                return File.ReadAllText(lrc);
            using var file = TagLib.File.Create(path);
            return file.Tag.Lyrics ?? "";
        }
        catch (Exception) // TagLib# throws all sorts on a damaged file
        {
            return "";
        }
    }

    private void LyricsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling || _lyricsRow is not { } row)
            return;
        var text = LyricsBox.Text.ReplaceLineEndings("\n");
        _fromForm = true;
        row.Lyrics = text == _lyricsSaved.ReplaceLineEndings("\n") ? null : text.Trim().Length == 0 ? "" : text;
        _fromForm = false;
    }

    private void LyricsFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a lyric file", Filter = "Lyrics|*.lrc;*.txt" };
        if (dialog.ShowDialog(_main) != true)
            return;
        try
        {
            LyricsBox.Text = File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not open that file: {ex.Message}";
        }
    }

    private void LyricsTime_Click(object sender, RoutedEventArgs e)
    {
        if (_lyricsRow is { } row)
            _ = _main.ShowLyricTimingAsync(row.Track);
    }

    private void LyricsMissing_Click(object sender, RoutedEventArgs e) => _main.ShowMissingLyrics();
}
