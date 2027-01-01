using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Jewel-case / Digipak / Vinyl / Cassette / Game / Tech Flip & Detail overlay on the collection shelf.
public partial class CollectionWindow
{
    private sealed record TrackRow(string Title, string Duration);

    private Disc? _caseDisc;
    private TitleItem? _caseTitleItem;
    private Button? _caseButton;
    private string _caseFace = "Front";
    private int _caseLoadSerial;
    private bool _syncingCaseTab;
    private bool _caseSpinning;
    private double _caseSpinAngle;
    private TimeSpan _caseSpinLastFrame;
    private List<string> _caseBookletPages = [];
    private int _caseBookletIndex; // 0 = Liner notes & credits; 1..N = Booklet/Gatefold scans

    private void OpenCase(Disc disc, Button? sourceButton)
    {
        ClearSelectedCaseDisc();
        _caseDisc = disc;
        _caseTitleItem = null;
        _caseButton = sourceButton;
        disc.IsSelected = true;
        if (sourceButton is not null)
            Move(sourceButton, true);

        var detail = disc.Detail ?? _main.DiscDetails.Lookup()(FormatName, disc.Group.Artist, disc.Group.Name);
        var burned = disc.IsBurnedMixtape;
        var formatLabel = burned ? "CD-R Mixtape" : disc.Look switch
        {
            AnalogLook.Cd => "CD Jewel Case",
            AnalogLook.Cassette => "Cassette J-Card",
            _ => "Vinyl LP Sleeve",
        };

        CaseFormatText.Text = formatLabel;
        CaseTitleText.Text = disc.Name;
        CaseSubtitleText.Text = string.Join("  \u00b7  ", new[]
        {
            disc.Group.Artist is { Length: > 0 } a ? a : null,
            disc.Group.Year > 0 ? $"{disc.Group.Year}" : null,
            detail?.Genre ?? disc.Group.Genre,
        }.Where(s => s is { Length: > 0 }));

        // Front face cover & metadata
        CaseNoCoverText.Text = disc.Name;
        CaseFrontCover.Subject = burned ? null : disc.Cover;
        CaseFrontPicture.Url = burned ? null : disc.Picture;
        CaseFrontBurned.Visibility = burned ? Visibility.Visible : Visibility.Collapsed;
        CaseFrontBurnedTitle.Text = disc.Name;
        CaseFrontBurnedSub.Text = disc.Byline;

        var metaLines = new List<string>();
        if (detail?.Label is { Length: > 0 } label)
            metaLines.Add($"Label: {label}");
        if (detail?.Catalog is { Length: > 0 } cat)
            metaLines.Add($"Catalog #: {cat}");
        if (detail?.Edition is { Length: > 0 } ed)
            metaLines.Add($"Edition: {ed}");
        if (detail?.PressingPlant is { Length: > 0 } plant)
            metaLines.Add($"Pressing: {plant}");
        if (detail?.Condition is { Length: > 0 } cond)
            metaLines.Add($"Condition: {cond}");
        if ((detail?.Place ?? disc.Kept) is { Length: > 0 } place)
            metaLines.Add($"Kept in: {place}");
        if (metaLines.Count == 0)
            metaLines.Add(burned ? "Homemade / burned mixtape" : $"{formatLabel} in your collection");
        CaseFrontMeta.Text = string.Join("\n", metaLines);
        CaseFrontOwned.Text = disc.OwnedText ?? "Not marked as owned yet.";

        // Inside face: liner notes + extended credits + booklet/gatefold scans + disc art
        CaseInsideHeader.Text = disc.Look switch
        {
            AnalogLook.Vinyl => "Inner sleeve & gatefold",
            AnalogLook.Cassette => "J-card notes & foldout",
            _ => "Liner notes & booklet",
        };
        var linerParts = new List<string>();
        if (detail?.Note is { Length: > 0 } note)
            linerParts.Add(note);
        if (detail?.ReleaseNotes is { Length: > 0 } relNotes)
            linerParts.Add($"Release notes: {relNotes}");
        if (detail?.Edition is { Length: > 0 } edition)
            linerParts.Add($"Edition: {edition}");
        if (detail?.Label is { Length: > 0 } lbl)
            linerParts.Add($"Released by {lbl}" + (detail.Catalog is { Length: > 0 } c ? $" ({c})" : ""));
        if (detail?.MatrixRunout is { Length: > 0 } matrix)
            linerParts.Add($"Matrix / runout: {matrix}");
        if (linerParts.Count == 0)
            linerParts.Add(disc.Missing
                ? "No liner notes saved for this disc yet. Use Details... to add sleeve notes, credits, or booklet scans."
                : "No personal sleeve notes yet. Click \"Open full liner notes\" below to view credits and album notes.");
        CaseLinerText.Text = string.Join("\n\n", linerParts);
        CaseLinerButton.Visibility = disc.Missing ? Visibility.Collapsed : Visibility.Visible;
        CaseAddScansButton.Visibility = Record(disc) is not null ? Visibility.Visible : Visibility.Collapsed;

        PopulateCaseCredits(detail, disc.Group.Artist);
        _caseBookletPages = (detail?.BookletPages ?? [])
            .Select(p => _main.Photos.PathOf(p))
            .OfType<string>()
            .Where(File.Exists)
            .ToList();
        _caseBookletIndex = 0;
        UpdateBookletPageView();

        BuildCaseDiscArt(disc, burned);

        // Action buttons
        CaseExportButton.Visibility = Visibility.Visible;
        CasePlayButton.Visibility = disc.Missing ? Visibility.Collapsed : Visibility.Visible;
        CaseSurfaceButton.Visibility = !disc.Missing && disc.Look == AnalogLook.Vinyl ? Visibility.Visible : Visibility.Collapsed;
        CasePlayOwnButton.Visibility = disc.OwnedHere ? Visibility.Visible : Visibility.Collapsed;
        CasePlayOwnButton.Content = $"Play my own {FormatWord}";
        CaseDetailsButton.Visibility = Record(disc) is null ? Visibility.Collapsed : Visibility.Visible;
        CaseOpenAlbumButton.Visibility = Visibility.Visible;
        CaseOpenAlbumButton.Content = disc.Missing ? "Disc page" : "Open album page";

        // Back face header + footer + async tracklist
        CaseBackHeader.Text = "Tracklist";
        CaseBackFooter.Text = string.Join("  \u00b7  ", new[]
        {
            detail?.Label,
            detail?.Catalog,
            disc.Group.Year > 0 ? $"{disc.Group.Year}" : null,
        }.Where(s => s is { Length: > 0 }));
        LoadCaseTracklist(disc, detail);

        // Reset to Front face and animate open
        StopCaseShowcaseSpin();
        ResetCaseCardTransforms();
        _caseFace = "Front";
        SetCaseTabChecked("Front");
        ShowFaceImmediate("Front");
        CaseOverlay.Visibility = Visibility.Visible;
        AnimateCaseOpen();
    }

    private void CloseCase()
    {
        StopCaseShowcaseSpin();
        if (CaseOverlay.Visibility != Visibility.Visible)
            return;
        CaseOverlay.Visibility = Visibility.Collapsed;
        ResetCaseCardTransforms();
        ClearSelectedCaseDisc();
    }

    private void ResetCaseCardTransforms()
    {
        CaseOverlay.BeginAnimation(OpacityProperty, null);
        CaseOverlay.Opacity = 1;
        CaseCard.BeginAnimation(OpacityProperty, null);
        CaseCard.Opacity = 1;
        CaseFlipScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CaseFlipScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        CaseFlipScale.ScaleX = CaseFlipScale.ScaleY = 1;
        CaseFlipSkew.BeginAnimation(SkewTransform.AngleYProperty, null);
        CaseFlipSkew.AngleY = 0;
        CaseFlyShift.BeginAnimation(TranslateTransform.XProperty, null);
        CaseFlyShift.BeginAnimation(TranslateTransform.YProperty, null);
        CaseFlyShift.X = CaseFlyShift.Y = 0;

        CaseBookletShift.BeginAnimation(TranslateTransform.XProperty, null);
        CaseBookletScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CaseBookletSkew.BeginAnimation(SkewTransform.AngleYProperty, null);
        CaseBookletCard.BeginAnimation(OpacityProperty, null);
        CaseBookletShift.X = 0;
        CaseBookletScale.ScaleX = 1;
        CaseBookletSkew.AngleY = 0;
        CaseBookletCard.Opacity = 1;
    }

    private void ClearSelectedCaseDisc()
    {
        if (_caseDisc is not null)
        {
            _caseDisc.IsSelected = false;
            if (_caseButton is not null && !_caseButton.IsMouseOver && !_caseButton.IsKeyboardFocused)
                Move(_caseButton, false);
        }
        _caseDisc = null;
        _caseTitleItem = null;
        _caseButton = null;
    }

    private void AnimateCaseOpen()
    {
        if (!Motion.ShouldAnimate(CaseOverlay))
        {
            CaseOverlay.Opacity = 1;
            CaseFlipScale.ScaleX = CaseFlipScale.ScaleY = 1;
            CaseFlipSkew.AngleY = 0;
            return;
        }
        CaseOverlay.Opacity = 0;
        CaseFlipScale.ScaleX = 0.90;
        CaseFlipScale.ScaleY = 0.94;
        CaseFlipSkew.AngleY = -2.0;
        var fade = Motion.CreateDouble(0, 1, 170, Motion.CubicOut);
        Motion.CacheDuring(CaseCard, fade);
        CaseOverlay.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        CaseFlipScale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.CreateDouble(0.90, 1.0, 190, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
        CaseFlipScale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.CreateDouble(0.94, 1.0, 190, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
        CaseFlipSkew.BeginAnimation(SkewTransform.AngleYProperty, Motion.CreateDouble(-2.0, 0.0, 190, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
    }

    private void SetCaseTabChecked(string face)
    {
        _syncingCaseTab = true;
        try
        {
            CaseFrontTab.IsChecked = face == "Front";
            CaseInsideTab.IsChecked = face == "Inside";
            CaseBackTab.IsChecked = face == "Back";
        }
        finally
        {
            _syncingCaseTab = false;
        }
    }

    private void CaseFace_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingCaseTab || (_caseDisc is null && _caseTitleItem is null) || sender is not RadioButton { Tag: string face } || face == _caseFace)
            return;
        StopCaseShowcaseSpin();
        _caseFace = face;
        if (!Motion.ShouldAnimate(CaseOverlay))
        {
            ShowFaceImmediate(face);
            return;
        }

        var flipOut = Motion.CreateDouble(1.0, 0.04, 95, Motion.CubicInOut);
        var skewOut = Motion.CreateDouble(0.0, 5.5, 95, Motion.CubicInOut);
        var fadeOut = Motion.CreateDouble(1.0, 0.18, 95, Motion.CubicOut);
        Motion.CacheDuring(CaseCard, flipOut);
        flipOut.Completed += (_, _) =>
        {
            ShowFaceImmediate(face);
            if (face == "Inside")
                AnimateDiscSlideOut();
            var flipIn = Motion.CreateDouble(0.04, 1.0, 150, Motion.QuintOut);
            var skewIn = Motion.CreateDouble(-5.5, 0.0, 150, Motion.QuintOut);
            var fadeIn = Motion.CreateDouble(0.18, 1.0, 150, Motion.CubicOut);
            CaseFlipScale.BeginAnimation(ScaleTransform.ScaleXProperty, flipIn, HandoffBehavior.SnapshotAndReplace);
            CaseFlipSkew.BeginAnimation(SkewTransform.AngleYProperty, skewIn, HandoffBehavior.SnapshotAndReplace);
            CaseContent.BeginAnimation(OpacityProperty, fadeIn, HandoffBehavior.SnapshotAndReplace);
        };
        CaseFlipScale.BeginAnimation(ScaleTransform.ScaleXProperty, flipOut, HandoffBehavior.SnapshotAndReplace);
        CaseFlipSkew.BeginAnimation(SkewTransform.AngleYProperty, skewOut, HandoffBehavior.SnapshotAndReplace);
        CaseContent.BeginAnimation(OpacityProperty, fadeOut, HandoffBehavior.SnapshotAndReplace);
    }

    private void CaseSpinToggle_Changed(object sender, RoutedEventArgs e)
    {
        if ((_caseDisc is null && _caseTitleItem is null) || CaseSpinToggle.IsChecked != true)
        {
            StopCaseShowcaseSpin();
            return;
        }
        if (!Motion.ShouldAnimate(CaseOverlay))
        {
            CaseSpinToggle.IsChecked = false;
            return;
        }

        _caseSpinning = true;
        _caseSpinAngle = _caseFace switch
        {
            "Inside" => 180.0,
            "Back" => 360.0,
            _ => 0.0,
        };
        _caseSpinLastFrame = default;
        CompositionTarget.Rendering += OnCaseSpinFrame;
    }

    private void StopCaseShowcaseSpin()
    {
        if (_caseSpinning)
        {
            _caseSpinning = false;
            CompositionTarget.Rendering -= OnCaseSpinFrame;
        }
        if (CaseSpinToggle.IsChecked == true)
            CaseSpinToggle.IsChecked = false;
        if (Motion.ShouldAnimate(CaseOverlay))
        {
            CaseFlipScale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.CreateDouble(CaseFlipScale.ScaleX, 1.0, 150, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
            CaseFlipSkew.BeginAnimation(SkewTransform.AngleYProperty, Motion.CreateDouble(CaseFlipSkew.AngleY, 0.0, 150, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            CaseFlipScale.ScaleX = 1.0;
            CaseFlipSkew.AngleY = 0.0;
        }
    }

    private void OnCaseSpinFrame(object? sender, EventArgs e)
    {
        if (!_caseSpinning || CaseOverlay.Visibility != Visibility.Visible || !Motion.ShouldAnimate(CaseOverlay))
        {
            StopCaseShowcaseSpin();
            return;
        }

        var raw = (e as RenderingEventArgs)?.RenderingTime ?? TimeSpan.Zero;
        if (raw == _caseSpinLastFrame)
            return;
        var dt = _caseSpinLastFrame == default ? 1.0 / 60.0 : Math.Clamp((raw - _caseSpinLastFrame).TotalSeconds, 0.001, 0.05);
        _caseSpinLastFrame = raw;

        _caseSpinAngle = (_caseSpinAngle + 52.0 * dt) % 540.0;
        var (scaleX, skewY, faceIndex) = PlaybackMotionMath.CaseShowcaseFrame(_caseSpinAngle);
        CaseFlipScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CaseFlipSkew.BeginAnimation(SkewTransform.AngleYProperty, null);
        CaseFlipScale.ScaleX = scaleX;
        CaseFlipSkew.AngleY = skewY;

        var targetFace = faceIndex switch
        {
            1 => "Inside",
            2 => "Back",
            _ => "Front",
        };
        if (targetFace != _caseFace)
        {
            _caseFace = targetFace;
            SetCaseTabChecked(targetFace);
            ShowFaceImmediate(targetFace);
            if (targetFace == "Inside")
                AnimateDiscSlideOut();
        }
    }

    private void AnimateDiscSlideOut()
    {
        if (!Motion.ShouldAnimate(CaseOverlay) || (_caseDisc is null && _caseTitleItem is null))
        {
            CaseDiscSlideShift.X = CaseDiscSlideShift.Y = 0;
            CaseDiscSlideSpin.Angle = 0;
            CaseDiscArtHost.Opacity = 1;
            CaseBookletShift.X = 0;
            CaseBookletScale.ScaleX = 1;
            CaseBookletSkew.AngleY = 0;
            CaseBookletCard.Opacity = 1;
            return;
        }

        // Booklet / inner sleeve page-turn & pull-out
        var bookletSlide = Motion.CreateDouble(-22, 0, 240, Motion.QuintOut);
        var bookletScale = Motion.CreateDouble(0.92, 1.0, 240, Motion.QuintOut);
        var bookletSkew = Motion.CreateDouble(3.5, 0.0, 240, Motion.QuintOut);
        var bookletFade = Motion.CreateDouble(0, 1, 190, Motion.CubicOut);
        Motion.CacheDuring(CaseBookletCard, bookletSlide);
        CaseBookletShift.BeginAnimation(TranslateTransform.XProperty, bookletSlide, HandoffBehavior.SnapshotAndReplace);
        CaseBookletScale.BeginAnimation(ScaleTransform.ScaleXProperty, bookletScale, HandoffBehavior.SnapshotAndReplace);
        CaseBookletSkew.BeginAnimation(SkewTransform.AngleYProperty, bookletSkew, HandoffBehavior.SnapshotAndReplace);
        CaseBookletCard.BeginAnimation(OpacityProperty, bookletFade, HandoffBehavior.SnapshotAndReplace);

        // Inner vinyl / CD slide-out
        var slideX = Motion.CreateDouble(-56, 0, 280, Motion.QuintOut);
        var fade = Motion.CreateDouble(0, 1, 210, Motion.CubicOut);
        Motion.CacheDuring(CaseDiscArtHost, slideX);
        CaseDiscSlideShift.BeginAnimation(TranslateTransform.XProperty, slideX, HandoffBehavior.SnapshotAndReplace);
        CaseDiscArtHost.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);

        if (_caseDisc is not null && _caseDisc.Look != AnalogLook.Cassette)
        {
            var spin = Motion.CreateDouble(-26, 0, 300, Motion.QuintOut);
            CaseDiscSlideSpin.BeginAnimation(RotateTransform.AngleProperty, spin, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            CaseDiscSlideSpin.BeginAnimation(RotateTransform.AngleProperty, null);
            CaseDiscSlideSpin.Angle = 0;
        }
    }

    private void ShowFaceImmediate(string face)
    {
        FrontFace.Visibility = face == "Front" ? Visibility.Visible : Visibility.Collapsed;
        InsideFace.Visibility = face == "Inside" ? Visibility.Visible : Visibility.Collapsed;
        BackFace.Visibility = face == "Back" ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void LoadCaseTracklist(Disc disc, DiscDetail? detail)
    {
        var serial = ++_caseLoadSerial;
        if (detail?.Tracks is { Count: > 0 } savedTracks)
        {
            CaseTracklist.ItemsSource = savedTracks.Select((t, i) => new TrackRow($"{i + 1}. {t}", "")).ToList();
            CaseStatusText.Text = $"{savedTracks.Count} {(savedTracks.Count == 1 ? "track" : "tracks")}";
            return;
        }
        if (disc.Missing)
        {
            CaseTracklist.ItemsSource = new[] { new TrackRow("No tracklist recorded for this disc yet.", "") };
            CaseStatusText.Text = "Not in library";
            return;
        }
        CaseTracklist.ItemsSource = new[] { new TrackRow("Loading tracklist...", "") };
        CaseStatusText.Text = "Loading tracks...";
        try
        {
            var result = await _service.GroupTracksAsync(disc.Group);
            if (_closed || serial != _caseLoadSerial)
                return;
            if (result.Tracks.Count == 0)
            {
                CaseTracklist.ItemsSource = new[] { new TrackRow(result.Message ?? "No tracks found.", "") };
                CaseStatusText.Text = "";
                return;
            }
            CaseTracklist.ItemsSource = result.Tracks.Select((t, i) => new TrackRow(
                $"{i + 1}. {t.Title}",
                t.Duration > TimeSpan.Zero ? t.Duration.ToString(t.Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss") : "")).ToList();
            CaseStatusText.Text = $"{result.Tracks.Count} {(result.Tracks.Count == 1 ? "track" : "tracks")}";
        }
        catch (Exception ex)
        {
            if (!_closed && serial == _caseLoadSerial)
            {
                CaseTracklist.ItemsSource = new[] { new TrackRow($"Could not load tracks: {ex.Message}", "") };
                CaseStatusText.Text = "";
            }
        }
    }

    private void BuildCaseDiscArt(Disc disc, bool burned)
    {
        CaseDiscArtHost.Children.Clear();
        if (disc.Look == AnalogLook.Cassette)
        {
            var shell = new Border
            {
                Width = 220,
                Height = 140,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(0x26, 0x24, 0x22)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14),
            };
            var stack = new StackPanel();
            var label = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xEA, 0xD8)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 12),
            };
            label.Child = new TextBlock
            {
                Text = disc.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x1A, 0x20)),
                FontFamily = burned ? new FontFamily("Segoe Print, Comic Sans MS, Segoe UI") : FontFamily,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            stack.Children.Add(label);
            var window = new Border
            {
                Width = 136,
                Height = 42,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(0x11, 0x10, 0x0F)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var reels = new Grid();
            reels.Children.Add(new Ellipse { Width = 22, Height = 22, Stroke = Brushes.Gainsboro, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(18, 0, 0, 0) });
            reels.Children.Add(new Ellipse { Width = 22, Height = 22, Stroke = Brushes.Gainsboro, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 18, 0) });
            window.Child = reels;
            stack.Children.Add(window);
            shell.Child = stack;
            CaseDiscArtHost.Children.Add(shell);
            return;
        }

        // Vinyl or CD / CD-R circular disc art
        var discGrid = new Grid { Width = 216, Height = 216 };
        var isVinyl = disc.Look == AnalogLook.Vinyl;
        var baseFill = isVinyl
            ? (Brush)new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x10))
            : burned
                ? new LinearGradientBrush(Color.FromRgb(0xDC, 0xE6, 0xEC), Color.FromRgb(0xB4, 0xCD, 0xDA), 45)
                : new LinearGradientBrush(Color.FromRgb(0xD8, 0xDC, 0xE2), Color.FromRgb(0x98, 0xA0, 0xAC), 45);
        discGrid.Children.Add(new Ellipse
        {
            Width = 216,
            Height = 216,
            Fill = baseFill,
            Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1.5,
        });

        if (isVinyl)
        {
            for (var inset = 14; inset <= 54; inset += 10)
            {
                discGrid.Children.Add(new Ellipse
                {
                    Width = 216 - inset * 2,
                    Height = 216 - inset * 2,
                    Stroke = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
                    StrokeThickness = 0.8,
                });
            }
            discGrid.Children.Add(new Ellipse
            {
                Width = 74,
                Height = 74,
                Fill = new SolidColorBrush(Color.FromRgb(0x98, 0x3C, 0x2E)),
                Stroke = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = 1,
            });
        }
        else if (burned)
        {
            discGrid.Children.Add(new TextBlock
            {
                Text = "CD-R 700MB",
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0x2A, 0x38, 0x44)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 22, 0, 0),
            });
            discGrid.Children.Add(new TextBlock
            {
                Text = disc.Name,
                FontFamily = new FontFamily("Segoe Print, Comic Sans MS, Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x1A, 0x20)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 156,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 34),
            });
        }
        else
        {
            discGrid.Children.Add(new TextBlock
            {
                Text = disc.Name,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x2E)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 156,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 34, 0, 0),
            });
        }

        // Spindle hub
        discGrid.Children.Add(new Ellipse
        {
            Width = isVinyl ? 12 : 42,
            Height = isVinyl ? 12 : 42,
            Fill = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)),
            Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1.5,
        });
        CaseDiscArtHost.Children.Add(discGrid);
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && CaseOverlay.Visibility == Visibility.Visible)
        {
            CloseCase();
            e.Handled = true;
        }
    }

    private void CaseOverlay_BackdropClick(object sender, MouseButtonEventArgs e) => CloseCase();

    private void CaseCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void CaseClose_Click(object sender, RoutedEventArgs e) => CloseCase();

    private void CasePlay_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is not { } disc)
            return;
        StopCaseShowcaseSpin();
        if (!Motion.ShouldAnimate(CaseOverlay))
        {
            CloseCase();
            _ = PlayDiscFromShelfAsync(disc);
            return;
        }

        var backdropFade = Motion.CreateDouble(1.0, 0.0, 220, Motion.CubicOut);
        CaseOverlay.BeginAnimation(OpacityProperty, backdropFade, HandoffBehavior.SnapshotAndReplace);
        Motion.FlyToPlayer(CaseCard, liftY: -18, flyY: 165, endScale: 0.60, ms: 230, onCompleted: CloseCase);
        _ = PlayDiscFromShelfAsync(disc);
    }

    private async void CaseSurface_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is not { } disc)
            return;
        try
        {
            var result = await _service.GroupTracksAsync(disc.Group);
            if (_closed || _caseDisc != disc)
                return;
            if (result.Tracks.Count == 0)
            {
                CaseStatusText.Text = result.Message ?? $"No songs found for {disc.Name}.";
                return;
            }
            var songs = result.Tracks;
            int? picked = null;
            new RecordSurfaceWindow(_main, disc.Name, songs, i => picked = i).ShowDialog();
            // a pick closes the drawing and the case, and the record goes on the player
            if (picked is { } song)
            {
                CloseCase();
                await _main.PlayDiscAsync(songs, AnalogLook.Vinyl, song);
            }
        }
        catch (Exception ex)
        {
            CaseStatusText.Text = $"Could not draw {disc.Name}: {ex.Message}";
        }
    }

    private void CasePlayOwn_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is { } disc)
        {
            CloseCase();
            _main.PlayRealDisc(FormatName, disc.Group, disc.Missing);
        }
    }

    private void CaseOpenAlbum_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is not { } disc)
            return;
        var anchor = (FrameworkElement?)_caseButton ?? Shelves;
        CloseCase();
        if (disc.Missing && Record(disc) is { } record)
            _main.ShowDiscPage(record, null, missing: true);
        else
            _main.OpenFromShelf(disc.Group, anchor, disc.Look, disc.Missing);
    }

    private void CaseDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_caseTitleItem is { } titleItem)
        {
            CloseCase();
            _main.ShowTitlePage(titleItem.Owned?.Kind ?? _kind, titleItem.Owned, titleItem.Steam, audio: titleItem.Audio);
            return;
        }
        if (_caseDisc is { } disc && Record(disc) is { } record)
        {
            CloseCase();
            _main.ShowDiscPage(record, disc.Group.Cover, disc.Missing);
        }
    }

    private void CaseLiner_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is { } disc)
        {
            var anchor = (FrameworkElement?)_caseButton ?? Shelves;
            CloseCase();
            _main.OpenLinerNotes(disc.Group, anchor, disc.Look);
        }
    }

    private async void CaseExport_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is not { } disc)
            return;
        var detail = disc.Detail ?? _main.DiscDetails.Lookup()(FormatName, disc.Group.Artist, disc.Group.Name);
        var record = Record(disc);
        CaseExportButton.IsEnabled = false;
        CaseStatusText.Text = "Building preservation bundle...";
        try
        {
            var msg = await _main.ExportPreservationBundleAsync(
                FormatName,
                disc.Group.Artist ?? "",
                disc.Group.Name,
                disc.Group.Year > 0 ? disc.Group.Year : record?.Year,
                detail?.Genre ?? disc.Group.Genre,
                record?.Barcode,
                record?.ReleaseId,
                detail,
                coverPictureUrl: disc.Picture,
                owner: this);
            CaseStatusText.Text = msg ?? "Export cancelled.";
        }
        catch (Exception ex)
        {
            CaseStatusText.Text = $"Export failed: {ex.Message}";
        }
        finally
        {
            CaseExportButton.IsEnabled = true;
        }
    }

    private void PopulateCaseCredits(DiscDetail? detail, string? artist)
    {
        CaseInsideCreditsChips.Children.Clear();
        CaseBackCreditsChips.Children.Clear();
        var entries = new List<CreditEntry>();
        if (!string.IsNullOrWhiteSpace(artist))
        {
            foreach (var a in ExtendedCredits.SplitNames(artist))
                entries.Add(new CreditEntry("Artist", a));
        }
        entries.AddRange(ExtendedCredits.Extract(detail));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!seen.Add($"{entry.Role}|{entry.Name}"))
                continue;
            foreach (var panel in new[] { CaseInsideCreditsChips, CaseBackCreditsChips })
            {
                var chip = new Button
                {
                    Content = $"{entry.Role}: {entry.Name}",
                    Margin = new Thickness(0, 0, 6, 4),
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11.5,
                    ToolTip = $"Open Credits Graph for {entry.Name}",
                };
                chip.SetResourceReference(StyleProperty, "Btn");
                chip.Click += (_, _) => _main.ShowCreditsGraph(entry.Name);
                panel.Children.Add(chip);
            }
        }

        var pressingLines = new List<string>();
        if (!string.IsNullOrWhiteSpace(detail?.MatrixRunout))
            pressingLines.Add($"Matrix / Runout: {detail.MatrixRunout}");
        if (!string.IsNullOrWhiteSpace(detail?.ReleaseNotes))
            pressingLines.Add($"Release Notes: {detail.ReleaseNotes}");
        CaseBackPressingText.Text = string.Join("\n", pressingLines);
        CaseBackPressingText.Visibility = pressingLines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var runout = _main.Photos.PathOf(detail?.RunoutPhoto);
        CaseBackRunoutPhoto.Source = runout is null ? null : new System.Windows.Media.Imaging.BitmapImage(new Uri(runout));
        CaseBackRunoutPhoto.Visibility = runout is null ? Visibility.Collapsed : Visibility.Visible;
        CaseBackCreditsPanel.Visibility = (CaseBackCreditsChips.Children.Count > 0 || pressingLines.Count > 0 || runout is not null)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateBookletPageView()
    {
        var totalPages = 1 + _caseBookletPages.Count; // page 0 = notes/credits, 1..N = scans
        _caseBookletIndex = Math.Clamp(_caseBookletIndex, 0, totalPages - 1);
        CaseBookletNav.Visibility = _caseBookletPages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CaseBookletPrev.IsEnabled = _caseBookletIndex > 0;
        CaseBookletNext.IsEnabled = _caseBookletIndex < totalPages - 1;
        CaseBookletPageText.Text = _caseBookletIndex == 0
            ? $"Notes (1/{totalPages})"
            : $"Scan {_caseBookletIndex}/{_caseBookletPages.Count}";

        if (_caseBookletIndex == 0)
        {
            CaseLinerScroll.Visibility = Visibility.Visible;
            CaseBookletScanHost.Visibility = Visibility.Collapsed;
            CaseBookletScanImage.Source = null;
            return;
        }

        var path = _caseBookletPages[_caseBookletIndex - 1];
        CaseLinerScroll.Visibility = Visibility.Collapsed;
        CaseBookletScanHost.Visibility = Visibility.Visible;
        if (File.Exists(path))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 900;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            CaseBookletScanImage.Source = bmp;
        }
    }

    private void CaseBookletPrev_Click(object sender, RoutedEventArgs e) => FlipBookletPage(-1);

    private void CaseBookletNext_Click(object sender, RoutedEventArgs e) => FlipBookletPage(1);

    private void FlipBookletPage(int delta)
    {
        var next = _caseBookletIndex + delta;
        if (next < 0 || next > _caseBookletPages.Count)
            return;
        _caseBookletIndex = next;
        if (!Motion.ShouldAnimate(CaseOverlay))
        {
            UpdateBookletPageView();
            return;
        }
        var flip = Motion.CreateDouble(1.0, 0.08, 85, Motion.CubicInOut);
        flip.Completed += (_, _) =>
        {
            UpdateBookletPageView();
            CaseBookletScale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.CreateDouble(0.08, 1.0, 130, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
        };
        CaseBookletScale.BeginAnimation(ScaleTransform.ScaleXProperty, flip, HandoffBehavior.SnapshotAndReplace);
    }

    private async void CaseAddScans_Click(object sender, RoutedEventArgs e)
    {
        if (_caseDisc is not { } disc || Record(disc) is not { } record)
            return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add booklet or gatefold scans",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this.Shown()) != true || dialog.FileNames.Length == 0)
            return;

        var existingDetail = disc.Detail ?? _main.DiscDetails.Lookup()(FormatName, disc.Group.Artist, disc.Group.Name)
            ?? new DiscDetail(record.Format, record.Artist, record.Album);
        var currentPages = existingDetail.BookletPages?.ToList() ?? [];
        var added = 0;

        foreach (var file in dialog.FileNames)
        {
            var jpeg = await Task.Run(() => DiaryPictures.Shrink(file, 2000));
            if (jpeg is null)
                continue;
            var name = _main.Photos.Keep(jpeg);
            if (!currentPages.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                currentPages.Add(name);
                added++;
            }
        }

        if (added > 0)
        {
            var updated = existingDetail with { BookletPages = currentPages };
            _main.DiscDetails.Set(record, record, updated);
            _caseBookletPages = currentPages
                .Select(p => _main.Photos.PathOf(p))
                .OfType<string>()
                .Where(File.Exists)
                .ToList();
            _caseBookletIndex = _caseBookletPages.Count > 0 ? 1 : 0;
            UpdateBookletPageView();
            CaseStatusText.Text = $"Added {added} booklet/gatefold {(added == 1 ? "scan" : "scans")}.";
        }
    }

    private void OpenTitleCase(TitleItem item, Button? sourceButton)
    {
        ClearSelectedCaseDisc();
        _caseDisc = null;
        _caseTitleItem = item;
        _caseButton = sourceButton;
        _caseBookletPages = [];
        _caseBookletIndex = 0;

        var owned = item.Owned;
        var isDevice = owned is not null && ShelfKind.IsDevice(owned.Kind);
        var isGame = !isDevice && (owned?.Kind == OwnedTitle.Game || item.Steam is not null);

        CaseFormatText.Text = item.Format;
        CaseTitleText.Text = item.Name;
        CaseSubtitleText.Text = string.Join("  \u00b7  ", new[]
        {
            item.By,
            item.Year > 0 ? $"{item.Year}" : null,
            owned?.Genre,
        }.Where(s => s is { Length: > 0 }));

        CaseNoCoverText.Text = item.Name;
        CaseFrontCover.Subject = null;
        CaseFrontPicture.Url = item.Picture;
        CaseFrontBurned.Visibility = Visibility.Collapsed;

        var metaLines = new List<string>();
        if (isDevice && owned is not null)
        {
            if (owned.Model is { Length: > 0 } model) metaLines.Add($"Model: {model}");
            if (owned.Color is { Length: > 0 } color) metaLines.Add($"Color: {color}");
            if (owned.Platform is { Length: > 0 } plat) metaLines.Add($"Runs / pairs: {plat}");
            if (owned.Storage is { Length: > 0 } storage) metaLines.Add($"Storage: {storage}");
            if (owned.Battery is { Length: > 0 } battery) metaLines.Add($"Battery: {battery}");
            if (owned.Warranty is { Length: > 0 } warranty) metaLines.Add($"Warranty: {warranty}");
            if (owned.PairedTo is { Length: > 0 } paired) metaLines.Add($"Paired to: {paired}");
        }
        else if (isGame)
        {
            if (owned?.Edition is { Length: > 0 } ed) metaLines.Add($"Edition: {ed}");
            if (owned?.Players is { Length: > 0 } pl) metaLines.Add($"Players: {pl}");
            if (item.Work.Minutes > 0) metaLines.Add($"Playtime: {item.Work.PlaytimeBreakdown().SummaryText}");
        }
        if (owned?.Condition is { Length: > 0 } cond) metaLines.Add($"Condition: {cond}");
        if (owned?.Place is { Length: > 0 } place) metaLines.Add($"Kept in: {place}");
        if (metaLines.Count == 0) metaLines.Add($"{item.Format} on your shelf");
        CaseFrontMeta.Text = string.Join("\n", metaLines);
        CaseFrontOwned.Text = item.Loan is { } loan ? $"Lent to {loan.Who}" : (owned?.Count > 1 ? $"{owned.Count} in collection" : "");

        // Inside face
        CaseInsideHeader.Text = isDevice ? "Photo & hardware notes" : "Sleeve notes & media";
        var insideParts = new List<string>();
        if (owned?.Note is { Length: > 0 } note) insideParts.Add(note);
        if (owned?.SpecialFeatures is { Length: > 0 } feat) insideParts.Add($"Special features: {feat}");
        if (owned?.DiscArt is { Length: > 0 } art) insideParts.Add($"Packaging / art: {art}");
        if (owned?.Synopsis is { Length: > 0 } syn) insideParts.Add(syn);
        if (insideParts.Count == 0)
            insideParts.Add(isDevice ? "No hardware notes saved yet. Click Details... to add notes or update specs." : "No notes saved yet. Click Details... to add edition, packaging, or notes.");
        CaseLinerText.Text = string.Join("\n\n", insideParts);
        CaseLinerButton.Visibility = Visibility.Collapsed;
        CaseAddScansButton.Visibility = Visibility.Collapsed;
        CaseInsideCreditsChips.Children.Clear();
        if (!string.IsNullOrWhiteSpace(item.Picture) && File.Exists(item.Picture) && isDevice)
            _caseBookletPages = [item.Picture];
        UpdateBookletPageView();

        BuildCaseNonMusicArt(item, isDevice);

        // Back face
        CaseBackHeader.Text = isDevice ? "Hardware specifications" : "Playtime & details";
        var rows = new List<TrackRow>();
        if (isDevice)
        {
            foreach (var line in metaLines)
                rows.Add(new TrackRow(line, ""));
        }
        else
        {
            if (item.Work.Minutes > 0)
                rows.Add(new TrackRow("Total playtime", item.Work.PlaytimeBreakdown().SummaryText));
            if (owned?.Cast is { Length: > 0 } cast)
                rows.Add(new TrackRow($"Credits / Studio: {cast}", ""));
            if (owned?.Series is { Length: > 0 } series)
                rows.Add(new TrackRow($"Series: {series}" + (owned.Volume is { Length: > 0 } v ? $" #{v}" : ""), ""));
            if (rows.Count == 0)
                rows.Add(new TrackRow("No extra details recorded yet.", ""));
        }
        CaseTracklist.ItemsSource = rows;
        CaseBackCreditsPanel.Visibility = Visibility.Collapsed;
        CaseBackFooter.Text = item.Format;
        CaseStatusText.Text = item.Byline;

        CaseExportButton.Visibility = Visibility.Collapsed;
        CasePlayButton.Visibility = Visibility.Collapsed;
        CaseSurfaceButton.Visibility = Visibility.Collapsed;
        CasePlayOwnButton.Visibility = Visibility.Collapsed;
        CaseOpenAlbumButton.Visibility = Visibility.Collapsed;
        CaseDetailsButton.Visibility = Visibility.Visible;

        StopCaseShowcaseSpin();
        ResetCaseCardTransforms();
        _caseFace = "Front";
        SetCaseTabChecked("Front");
        ShowFaceImmediate("Front");
        CaseOverlay.Visibility = Visibility.Visible;
        AnimateCaseOpen();
    }

    private void BuildCaseNonMusicArt(TitleItem item, bool isDevice)
    {
        CaseDiscArtHost.Children.Clear();
        if (isDevice)
        {
            var card = new Border
            {
                Width = 220,
                Height = 160,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0x23, 0x24, 0x28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14),
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new System.Windows.Shapes.Path
            {
                Data = item.Icon,
                Width = 48,
                Height = 48,
                Stretch = Stretch.Uniform,
                Stroke = Brushes.Gainsboro,
                StrokeThickness = 1.8,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10),
            });
            stack.Children.Add(new TextBlock
            {
                Text = item.Owned?.Model ?? item.Name,
                Foreground = Brushes.WhiteSmoke,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
            });
            card.Child = stack;
            CaseDiscArtHost.Children.Add(card);
            return;
        }

        // Game disc or cartridge
        var isCartridge = item.Owned?.Format?.Contains("cart", StringComparison.OrdinalIgnoreCase) == true
            || item.Owned?.Format?.Contains("switch", StringComparison.OrdinalIgnoreCase) == true
            || item.Owned?.Format?.Contains("ds", StringComparison.OrdinalIgnoreCase) == true;
        if (isCartridge)
        {
            var cart = new Border
            {
                Width = 170,
                Height = 190,
                CornerRadius = new CornerRadius(6, 6, 3, 3),
                Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x31, 0x3A)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12),
            };
            var sticker = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xE8, 0xE4, 0xDC)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = item.Name,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x22)),
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                },
            };
            cart.Child = sticker;
            CaseDiscArtHost.Children.Add(cart);
            return;
        }

        var gameDisc = new Grid { Width = 216, Height = 216 };
        gameDisc.Children.Add(new Ellipse
        {
            Width = 216,
            Height = 216,
            Fill = new LinearGradientBrush(Color.FromRgb(0x36, 0x52, 0x7A), Color.FromRgb(0x1A, 0x26, 0x3A), 45),
            Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1.5,
        });
        gameDisc.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.WhiteSmoke,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 156,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 36, 0, 0),
        });
        gameDisc.Children.Add(new Ellipse
        {
            Width = 42,
            Height = 42,
            Fill = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)),
            Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1.5,
        });
        CaseDiscArtHost.Children.Add(gameDisc);
    }
}
