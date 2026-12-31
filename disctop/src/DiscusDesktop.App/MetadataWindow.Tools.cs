using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>The tools that fill in many songs at once. Each opens above the list, works on the selected songs, and saves nothing itself.</summary>
public partial class MetadataWindow
{
    private static readonly (string Name, string[] Keys)[] Where =
    [
        ("All names", ["title", "artist", "album", "albumartist"]), ("Title", ["title"]), ("Artist", ["artist"]), ("Album", ["album"]), ("Album artist", ["albumartist"]),
        ("Genre", ["genre"]), ("Comment", ["comment"]), ("Composer", ["composer"]),
    ];

    private Func<List<SongRow>, string>? _apply;

    private void ToolsButton_Click(object sender, RoutedEventArgs e)
    {
        var items = new List<(string, Action)>
        {
            ("Number tracks...", NumberTool), ("Find and replace...", ReplaceTool), ("Fill in from file names...", NamesTool),
            ("Rename files...", RenameTool), ("Capitals and clean-up...", CaseTool), ("Copy one field to another...", CopyTool),
        };
        if (Selected.Any(r => r.Editable))
        {
            items.Add(("Identify by audio (AcoustID)...", IdentifyByAudioTool));
            items.Add(("Add the rest of these albums", () => AddRest(t => $"{UnifiedLibrary.Normalize(t.AlbumBy)}|{UnifiedLibrary.Normalize(t.Album)}")));
            items.Add(("Add everything by these artists", () => AddRest(t => UnifiedLibrary.Normalize(t.AlbumBy))));
        }
        if (_rows.Count > 1 && Selected.Count > 0)
            items.Add(("Take the selected songs out of this list", TakeOut));
        _main.ShowTapeMenu(ToolsButton, items);
    }

    /// <summary>An album or artist edit starts with all of its songs.</summary>
    private void AddRest(Func<Track, string> key)
    {
        var wanted = Selected.Select(r => _main.LocalCopy(r.Track)).OfType<Track>().Select(key).ToHashSet();
        var before = _rows.Count;
        _ = AddThen(_main.LocalSongs.Where(t => wanted.Contains(key(t))).ToList());

        async Task AddThen(List<Track> songs)
        {
            await AddAsync(songs);
            StatusText.Text = _rows.Count == before ? "They are all here already." : $"Added {SongCount(_rows.Count - before)}.";
        }
    }

    private void OpenTool(string title, string note, Func<List<SongRow>, string> apply, params UIElement[] parts)
    {
        ToolTitle.Text = title;
        ToolNote.Text = note;
        ToolResult.Text = "";
        ToolBody.Children.Clear();
        ToolPreview.ItemsSource = null;
        ToolPreview.Visibility = Visibility.Collapsed;
        foreach (var part in parts)
            ToolBody.Children.Add(part);
        _apply = apply;
        ToolPanel.Visibility = Visibility.Visible;
        Refresh(form: false);
        (parts.FirstOrDefault(p => p is TextBox) ?? ToolApply).Focus();
    }

    private void ToolApply_Click(object sender, RoutedEventArgs e)
    {
        Songs.CommitEdit(DataGridEditingUnit.Row, true);
        // in the order the list shows, not the order they were clicked in
        var chosen = Selected.ToHashSet();
        var rows = _rows.Where(r => r.Editable && chosen.Contains(r)).ToList();
        ToolResult.Text = rows.Count == 0 ? "Select songs in the list first." : _apply?.Invoke(rows) ?? "";
    }

    private void ToolClose_Click(object sender, RoutedEventArgs e)
    {
        ToolPanel.Visibility = Visibility.Collapsed;
        ToolPreview.Visibility = Visibility.Collapsed;
        Refresh();
    }

    private static readonly Thickness Gap = new(0, 0, 12, 8);

    private static TextBlock Word(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 8) };

    private static TextBox Entry(string name, double width, string text = "")
    {
        var box = new TextBox { Width = width, Text = text, Margin = Gap };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static CheckBox Tick(string text, bool on = false) => new() { Content = text, IsChecked = on, Margin = new Thickness(0, 0, 16, 8), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A button that shows the choice made and opens the others.</summary>
    private Button Choice(string name, IReadOnlyList<string> choices, int start, Action<int> chosen)
    {
        var button = new Button { Content = $"{choices[start]}  \u25BE", Style = (Style)FindResource2("Btn"), Margin = Gap };
        AutomationProperties.SetName(button, $"{name}: {choices[start]}");
        button.Click += (_, _) => _main.ShowTapeMenu(button, choices.Select((c, i) => (c, (Action)(() =>
        {
            button.Content = $"{c}  \u25BE";
            AutomationProperties.SetName(button, $"{name}: {c}");
            chosen(i);
        }))).ToList());
        return button;
    }

    private static string Done(int count) => count == 0 ? "Nothing needed changing." : $"Changed {SongCount(count)}. Nothing is saved yet.";

    private void NumberTool()
    {
        var start = Entry("First number", 60, "1");
        var disc = Tick("Start again for each disc or album", true);
        var total = Tick("Fill in \"of\" too", true);
        OpenTool("Number tracks", "Numbers the selected songs in the order the list shows. Click a column title to change the order.", rows =>
        {
            if (!int.TryParse(start.Text, out var first) || first is < 1 or > 9999)
                return "Type the first number.";
            BulkEdit.Number(rows, first, disc.IsChecked == true, total.IsChecked == true);
            return $"Numbered {SongCount(rows.Count)}. Nothing is saved yet.";
        }, Word("Start at"), start, disc, total);
    }

    private void ReplaceTool()
    {
        var (find, with) = (Entry("Find", 180), Entry("Replace with", 180));
        var (letters, whole) = (Tick("Match capitals"), Tick("Whole words only"));
        var where = 0;
        OpenTool("Find and replace", "In the selected songs. Leave the second box empty to take the words out.", rows => find.Text.Length == 0 ? "Type what to find."
                : Done(BulkEdit.Replace(rows, Where[where].Keys, find.Text, with.Text, letters.IsChecked == true, whole.IsChecked == true)),
            Word("Find"), find, Word("Replace with"), with, Word("In"), Choice("In", [.. Where.Select(w => w.Name)], 0, i => where = i), letters, whole);
    }

    private static readonly string[] Patterns = ["%track% - %title%", "%track% %title%", "%artist% - %title%", "%track% - %artist% - %title%", @"%artist%\%album%\%track% - %title%"];

    private void NamesTool()
    {
        var pattern = Entry("Pattern", 300, Patterns[0]);
        var example = new TextBlock { Style = (Style)FindResource2("Note"), Margin = new Thickness(0, 0, 0, 8), Width = 700 };
        void Show()
        {
            var song = Selected.FirstOrDefault(r => r.Editable);
            var found = song is null ? null : BulkEdit.FromName(song.Path!, pattern.Text);
            example.Text = song is null ? "" : found is null ? $"{song.FileName} does not fit this pattern."
                : $"{song.FileName}:  {string.Join(",  ", found.Select(f => $"{TagFields.LabelOf(f.Key)} = {f.Value}"))}";
        }
        pattern.TextChanged += (_, _) => Show();
        // the pattern that fits the first song is the likely one
        if (Selected.FirstOrDefault(r => r.Editable) is { } first && Patterns.FirstOrDefault(p => BulkEdit.FromName(first.Path!, p) is not null) is { } fits)
            pattern.Text = fits;
        Show();
        OpenTool("Fill in from file names", @"Write the name as a pattern: %track% %title% %artist% %album% %albumartist% %disc% %year% %genre%, and %skip% for a part to leave out. \ stands for a folder.", rows =>
        {
            var missed = BulkEdit.FillFromNames(rows, pattern.Text);
            return missed == rows.Count ? "No name fits this pattern." : missed == 0 ? $"Filled in {SongCount(rows.Count)}. Nothing is saved yet."
                : $"Filled in {SongCount(rows.Count - missed)}. {SongCount(missed)} did not fit and stayed as they were.";
        }, pattern, Choice("Examples", ["Examples", .. Patterns], 0, i => { if (i > 0) pattern.Text = Patterns[i - 1]; }), example);
    }

    private void RenameTool()
    {
        var patterns = FileRename.DefaultPatterns;
        var pattern = Entry("Rename pattern", 280, patterns[0]);
        var disambiguate = Tick("Add (2), (3) if two names match", true);

        string? RootFolder() => !string.IsNullOrWhiteSpace(App.Settings.MusicFolder) && Directory.Exists(App.Settings.MusicFolder)
            ? App.Settings.MusicFolder : null;

        void UpdatePreview()
        {
            var chosen = Selected.ToHashSet();
            var rows = _rows.Where(r => r.Editable && chosen.Contains(r)).ToList();
            if (rows.Count == 0)
            {
                ToolPreview.ItemsSource = null;
                ToolPreview.Visibility = Visibility.Collapsed;
                return;
            }
            var plan = FileRename.Plan(rows, pattern.Text, disambiguate.IsChecked == true, RootFolder());
            ToolPreview.ItemsSource = plan.Select(p =>
            {
                var arrow = p.Error is not null ? "!" : p.IsNoOp ? "=" : "\u2192";
                var to = p.Error is not null ? $"{p.NewName} ({p.Error})"
                    : p.IsNoOp ? "(unchanged)"
                    : p.Adjusted ? $"{p.NewName} (duplicate adjusted)"
                    : p.NewName;
                var tip = p.Error ?? (p.Adjusted ? "Adjusted to avoid duplicate filename." : $"{p.OldName} \u2192 {p.NewName}");
                return new ReviewLine(p.OldName, "", p.OldName, arrow, to, tip);
            }).ToList();
            ToolPreview.Visibility = Visibility.Visible;
        }

        pattern.TextChanged += (_, _) => UpdatePreview();
        disambiguate.Click += (_, _) => UpdatePreview();
        OpenTool("Rename files", "Tokens: {track} {title} {artist} {album} {albumartist} {disc} {year} {genre} (or %track% style). Use / for subfolders. Keeps each file's extension and moves matching .lrc files.", rows =>
        {
            var plan = FileRename.Plan(rows, pattern.Text, disambiguate.IsChecked == true, RootFolder());
            var blocked = plan.Count(p => p.Error is not null);
            var ops = plan.Where(p => p.Error is null && !p.IsNoOp).Select(p => p.ToOp()).ToList();
            if (ops.Count == 0)
                return blocked > 0 ? $"{SongCount(blocked)} skipped because another file already has that name." : "Nothing needed renaming.";
            _ = RunAsync(ops, blocked);
            return $"Renaming {SongCount(ops.Count)}...";
        }, Word("Pattern"), pattern, Choice("Patterns", ["Patterns", .. patterns], 0, i => { if (i > 0) pattern.Text = patterns[i - 1]; }), disambiguate);
        UpdatePreview();

        async Task RunAsync(List<RenameOp> ops, int blocked)
        {
            var results = await ExecuteRenameAsync(ops);
            var ok = results.Count(r => r.Error is null);
            var failed = results.Count(r => r.Error is not null) + blocked;
            var msg = ok == 0 ? "Nothing was renamed."
                : failed > 0 ? $"Renamed {SongCount(ok)}. {SongCount(failed)} could not be renamed."
                : $"Renamed {SongCount(ok)}.";
            ToolResult.Text = msg;
            StatusText.Text = msg;
            UpdatePreview();
        }
    }

    private void CaseTool()
    {
        string[] ways = ["Capital On Each Word", "Capital on the first word", "ALL CAPITALS", "all small letters", "Clean up spaces and \"(Official Video)\""];
        var (way, where) = (0, 0);
        OpenTool("Capitals and clean-up", "Names written like McCartney or ABBA keep their capitals.", rows => Done(way == 4
                ? BulkEdit.Tidy(rows, Where[where].Keys) : BulkEdit.Recase(rows, Where[where].Keys, (LetterCase)way)),
            Choice("How", ways, 0, i => way = i), Word("In"), Choice("In", [.. Where.Select(w => w.Name)], 0, i => where = i));
    }

    private void CopyTool()
    {
        var fields = TagFields.All.Where(f => f.Kind is TagKind.Text or TagKind.List or TagKind.Date).ToList();
        string[] names = [.. fields.Select(f => f.Label)];
        var (from, to) = (fields.FindIndex(f => f.Key == "artist"), fields.FindIndex(f => f.Key == "albumartist"));
        OpenTool("Copy one field to another", "Each song's own value is copied over what the other field holds.", rows => from == to ? "Pick two different fields."
                : Done(BulkEdit.Copy(rows, fields[from].Key, fields[to].Key)),
            Word("From"), Choice("From", names, from, i => from = i), Word("To"), Choice("To", names, to, i => to = i));
    }

    // ---- looking things up ----

    private void LookupButton_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Selected.Where(r => r.Editable).ToList();
        if (chosen.Count == 0)
            StatusText.Text = "Select a song on this PC first.";
        else if (chosen.Count == 1)
            _main.ShowSongInfo(chosen[0].Track);
        else if (chosen.Select(r => (UnifiedLibrary.Normalize(r.Saved("album")), UnifiedLibrary.Normalize(r.Saved("albumartist")))).Distinct().Count() == 1 && chosen[0].Saved("album").Length > 0)
            _main.ShowAlbumInfo(chosen[0].Track);
        else
            StatusText.Text = "The look-up takes one song or one album at a time. Select songs of one album.";
    }

    private static readonly HttpClient AcoustIdHttp = CreateAcoustIdHttp();

    private static HttpClient CreateAcoustIdHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DiscusDesktop/1.0");
        return client;
    }

    private void IdentifyByAudioTool()
    {
        OpenTool(
            "Identify by audio (AcoustID)",
            "Fingerprints the selected audio files with fpcalc and looks them up on AcoustID. Matched Title, Artist, and Album are filled in without saving yet.",
            rows =>
            {
                _ = IdentifyAsync(rows);
                return $"Identifying {SongCount(rows.Count)}...";
            });

        async Task IdentifyAsync(List<SongRow> rows)
        {
            var client = new AcoustIdClient(AcoustIdHttp);
            var matched = 0;
            var missed = 0;
            string? lastError = null;

            foreach (var row in rows)
            {
                if (row.Path is null)
                    continue;

                var result = await client.IdentifyAsync(row.Path);
                if (result.Error is not null)
                {
                    lastError = result.Error;
                    if (result.Error.Contains("fpcalc", StringComparison.OrdinalIgnoreCase))
                    {
                        ToolResult.Text = result.Error;
                        StatusText.Text = result.Error;
                        return;
                    }
                    missed++;
                    continue;
                }

                if (result.Match is { } match)
                {
                    row["title"] = match.Title;
                    if (!string.IsNullOrWhiteSpace(match.Artist))
                        row["artist"] = match.Artist;
                    if (!string.IsNullOrWhiteSpace(match.Album))
                        row["album"] = match.Album;
                    matched++;
                }
                else
                {
                    missed++;
                }
            }

            Refresh();
            var msg = matched == 0
                ? (lastError ?? $"No AcoustID matches found ({SongCount(missed)} checked).")
                : missed > 0
                    ? $"Matched {SongCount(matched)}. {SongCount(missed)} had no match. Nothing is saved yet."
                    : $"Matched {SongCount(matched)}. Nothing is saved yet.";
            ToolResult.Text = msg;
            StatusText.Text = msg;
        }
    }
}
