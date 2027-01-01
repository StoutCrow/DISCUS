using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The picture on the page: the person's own photo, else the one found for it, else what kind of thing it is.
public partial class TitleWindow
{
    private string? _photo; // the name of the file; saved with the rest
    private List<string> _bookletPages = [];

    private void ShowPicture()
    {
        var owned = _game is null && _audio is null;
        var photo = _main.Photos.PathOf(_photo);
        var found = _disc is { } disc ? _main.FoundPicture(disc) : _was is { } was ? _main.FoundPicture(was) : _game?.Cover ?? (_audio is { } audio ? _main.PictureOf(audio) : null);
        PictureIcon.Data = ShelfIcons.Of(_was?.Kind ?? _kind, _was?.Format, _was?.Tv == true || _was?.Comic == true);
        PictureCover.Subject = _cover;
        PictureArt.Url = photo ?? found;
        PictureBack.Visibility = If((photo ?? found) is not null);
        PictureFacts.Text = _was is { } t && _disc is null ? string.Join(" \u00b7 ", new[] { t.FormatName, t.By, t.Year?.ToString() }.Where(s => s is not null)) : _disc is { } d ? string.Join(" \u00b7 ", new[] { d.Artist, d.Year?.ToString() }.Where(s => !string.IsNullOrEmpty(s))) : "";
        PhotoButton.Visibility = If(owned);
        PhotoRemove.Visibility = If(owned && _photo is not null);
        PhotoTurn.Visibility = If(owned && photo is not null);
        PicturePart.Visibility = If(owned || found is not null);

        PictureCredit.Inlines.Clear();
        var source = photo is null ? _main.PictureSource(_disc is { } x ? ShelfPictures.Release(x.ReleaseId) : _was?.Wikidata, found) : null;
        if (_photo is not null && photo is null)
            PictureCredit.Text = "Your photo has not arrived on this PC yet.";
        else if (source?.Credit is { } credit)
        {
            if (source.Page is { } page && page.StartsWith("https://", StringComparison.Ordinal))
            {
                var link = new Hyperlink(new Run(credit));
                link.SetResourceReference(TextElement.ForegroundProperty, "TextFg");
                link.Click += (_, _) =>
                {
                    if (!MainWindow.OpenInBrowser(page))
                        Status.Text = "Your browser did not open.";
                };
                PictureCredit.Inlines.Add(link);
            }
            else
                PictureCredit.Text = credit;
        }
        PictureCredit.Visibility = If(PictureCredit.Inlines.Count > 0);
    }

    private async void Photo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a photo of it",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
        };
        if (dialog.ShowDialog(_main) != true)
            return;
        var (was, kind) = (_was, _kind);
        var jpeg = await Task.Run(() => DiaryPictures.Shrink(dialog.FileName, 1200)); // a small copy, without where it was taken
        if (_was != was || _kind != kind)
            return; // another thing is on the page by now
        try
        {
            if (jpeg is null)
                Status.Text = $"{Path.GetFileName(dialog.FileName)} is not a picture this PC can read.";
            else
            {
                _photo = _main.Photos.Keep(jpeg);
                ShowPicture();
                ShowAlready();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not keep the photo: {ex.Message}";
        }
    }

    // an edited photo is another file under another name, so no photo is ever written over
    private void PhotoEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_main.Photos.PathOf(_photo) is not { } path)
            return;
        var editor = new PhotoEditWindow(path, "Use this photo", 1200) { Owner = _main };
        if (editor.ShowDialog() != true || editor.Result is not { } jpeg)
            return;
        try
        {
            _photo = _main.Photos.Keep(jpeg);
            ShowPicture();
            ShowAlready();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not keep the photo: {ex.Message}";
        }
    }
    private void PhotoRemove_Click(object sender, RoutedEventArgs e)
    {
        _photo = null;
        ShowPicture();
    }

    private string? _runoutPhoto; // as _photo, saved with the rest

    private async void RunoutPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a close photo of the runout",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
        };
        if (dialog.ShowDialog(_main) != true)
            return;
        var disc = _disc;
        var jpeg = await Task.Run(() => DiaryPictures.Shrink(dialog.FileName, 2000)); // large enough to read the etching
        if (_disc != disc)
            return;
        try
        {
            if (jpeg is null)
                Status.Text = $"{Path.GetFileName(dialog.FileName)} is not a picture this PC can read.";
            else
            {
                _runoutPhoto = _main.Photos.Keep(jpeg);
                ShowRunoutPhoto();
                ShowAlready();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not keep the photo: {ex.Message}";
        }
    }

    private void RunoutPhotoRemove_Click(object sender, RoutedEventArgs e)
    {
        _runoutPhoto = null;
        ShowRunoutPhoto();
        ShowAlready();
    }

    private void ShowRunoutPhoto()
    {
        RunoutThumb.Source = Picture(_main.Photos.PathOf(_runoutPhoto), 440);
        RunoutThumb.Visibility = If(RunoutThumb.Source is not null);
        RunoutPhotoRemove.Visibility = If(_runoutPhoto is not null);
    }

    private static BitmapImage? Picture(string? path, int width)
    {
        if (path is null)
            return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = width;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private async void AddBookletPages_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose booklet or gatefold scans",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(_main) != true || dialog.FileNames.Length == 0)
            return;

        var (was, kind, disc) = (_was, _kind, _disc);
        var added = 0;
        var failed = new List<string>();
        foreach (var file in dialog.FileNames)
        {
            var jpeg = await Task.Run(() => DiaryPictures.Shrink(file, 2000));
            if (_was != was || _kind != kind || _disc != disc)
                return;
            if (jpeg is null)
            {
                failed.Add(Path.GetFileName(file));
                continue;
            }
            try
            {
                var name = _main.Photos.Keep(jpeg);
                if (!_bookletPages.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    _bookletPages.Add(name);
                    added++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Status.Text = $"Could not keep {Path.GetFileName(file)}: {ex.Message}";
                return;
            }
        }

        RefreshBookletPages();
        if (added > 0)
            ShowAlready();
        Status.Text = failed.Count > 0
            ? $"Added {added} page(s); could not read: {string.Join(", ", failed)}."
            : $"Added {added} booklet/gatefold {(added == 1 ? "page" : "pages")}.";
    }

    private void ClearBookletPages_Click(object sender, RoutedEventArgs e)
    {
        _bookletPages.Clear();
        RefreshBookletPages();
        ShowAlready();
    }

    private void RefreshBookletPages()
    {
        BookletThumbnails.Children.Clear();
        ClearBookletPagesButton.Visibility = If(_bookletPages.Count > 0);
        for (var i = 0; i < _bookletPages.Count; i++)
        {
            var idx = i;
            var name = _bookletPages[i];
            var path = _main.Photos.PathOf(name);

            var card = new Border
            {
                Width = 76,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(4),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
            };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

            var stack = new StackPanel();
            var thumbBox = new Grid { Width = 66, Height = 66 };
            if (path is not null)
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 132;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                bmp.Freeze();
                thumbBox.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform });
            }
            else
            {
                thumbBox.Children.Add(new TextBlock { Text = "Syncing...", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }

            var removeBtn = new Button
            {
                Content = "\u2715",
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = "Remove page",
            };
            removeBtn.SetResourceReference(StyleProperty, "Btn");
            removeBtn.Click += (_, _) =>
            {
                if (idx < _bookletPages.Count)
                    _bookletPages.RemoveAt(idx);
                RefreshBookletPages();
                ShowAlready();
            };
            thumbBox.Children.Add(removeBtn);

            stack.Children.Add(thumbBox);
            stack.Children.Add(new TextBlock
            {
                Text = $"Page {i + 1}",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
            });
            card.Child = stack;
            BookletThumbnails.Children.Add(card);
        }
    }
}
