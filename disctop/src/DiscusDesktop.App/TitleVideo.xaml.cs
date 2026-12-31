using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core;
using Microsoft.Win32;

namespace DiscusDesktop.App;

/// <summary>The part of a movie's or show's page that plays it: which file or folder belongs to it, Play or Resume, and the episodes.</summary>
public partial class TitleVideo : UserControl
{
    private MainWindow? _main;
    private OwnedTitle? _title;
    private string? _path;
    private IReadOnlyList<VideoFile> _files = [];
    private VideoFile? _next;
    private int _look; // the newest look at the disk; the answer of an older one is not used

    public TitleVideo() => InitializeComponent();

    /// <summary>Raised when Play is there or not, as the page has only one filled button.</summary>
    internal event Action<bool>? Playable;

    /// <param name="title">Null for anything that cannot be played.</param>
    internal async void Show(MainWindow main, OwnedTitle? title)
    {
        (_main, _title, _files, _next) = (main, title, [], null);
        var look = ++_look;
        Visibility = title is null ? Visibility.Collapsed : Visibility.Visible;
        Playable?.Invoke(false);
        if (title is null)
            return;
        main.Watch.Read(); // the phone may have gone on with it
        _path = main.VideoLinks.Of(main.VideoOf(title));
        ChooseButton.Content = title.Tv == true ? "Choose the folder with its episodes..." : "Choose the video file...";
        if (_path is null)
        {
            Draw("Play it here from a video file you have.", choose: true);
            return;
        }
        Draw(""); // nothing jumps when the answer comes at once, as it does from a drive in this PC
        var looking = Task.Run(() => OwnVideo.Look(_path));
        if (await Task.WhenAny(looking, Task.Delay(400)) != looking && look == _look)
            Draw("Looking for the video...", more: true);
        var files = await looking;
        if (look != _look)
            return;
        if (files is null)
            Draw($"{_path} is not there. Is its drive connected?", choose: true, retry: true, more: true);
        else if (files.Count == 0)
            Draw($"There are no videos in {_path}.", choose: true, more: true);
        else
        {
            _files = files;
            DrawFound();
        }
    }

    private void Draw(string text, bool choose = false, bool retry = false, bool more = false)
    {
        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        Text.Text = text;
        Text.Visibility = On(text.Length > 0);
        ChooseButton.Visibility = On(choose);
        RetryButton.Visibility = On(retry);
        MoreButton.Visibility = On(more);
        PlayButton.Visibility = AgainButton.Visibility = EpisodesPart.Visibility = Visibility.Collapsed;
    }

    private void Say(string text)
    {
        Text.Text = text;
        Text.Visibility = Visibility.Visible;
    }

    private void DrawFound()
    {
        var work = _main!.VideoOf(_title!);
        _next = work.Next(_files)!;
        var at = work.At(_next.Episode)?.Seconds;
        var show = _next.Episode is not null;
        Draw("", more: true);
        PlayButton.Visibility = Visibility.Visible;
        PlayButton.Content = $"{(at is null ? "Play" : "Resume")}{(show ? $" {_next.Label}" : "")}{(at is { } s ? $" at {OwnVideo.Clock(s)}" : "")}";
        AgainButton.Visibility = at is null ? Visibility.Collapsed : Visibility.Visible;
        Playable?.Invoke(true);
        Episodes.Children.Clear();
        EpisodesPart.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
            foreach (var file in _files)
                Episodes.Children.Add(Row(file, work.At(file.Episode)));
    }

    private FrameworkElement Row(VideoFile file, WatchLine? line)
    {
        var watched = new CheckBox { IsChecked = line?.Watched == true, ToolTip = "Watched", Margin = new Thickness(2, 0, 0, 0) };
        AutomationProperties.SetName(watched, $"{file.Label} watched");
        watched.Checked += (_, _) => Mark(file, true); // not Click, which a screen reader does not raise
        watched.Unchecked += (_, _) => Mark(file, false);
        var detail = string.Join("  \u00B7  ", new[] { file.Label == file.Name ? null : file.Name, line is { Seconds: { } s } ? $"at {OwnVideo.Clock(s)}" : null }.Where(t => t is not null));
        var text = new TextBlock { Text = file.Label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 480 };
        if (detail.Length > 0)
        {
            var quiet = new System.Windows.Documents.Run($"   {detail}");
            quiet.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "SubtleFg");
            text.Inlines.Add(quiet);
        }
        var play = new Button { Content = text, Style = (Style)FindResource("MenuBtn"), ToolTip = file.Name };
        AutomationProperties.SetName(play, $"Play {file.Label}{(line is { Seconds: { } from } ? $" from {OwnVideo.Clock(from)}" : "")}");
        play.Click += (_, _) => _main!.PlayVideo(_title!, _files, file, fromDetails: true);
        var row = new DockPanel();
        DockPanel.SetDock(watched, Dock.Left);
        row.Children.Add(watched);
        row.Children.Add(play);
        return row;
    }

    private void Mark(VideoFile file, bool watched)
    {
        var problem = Changed(() => _main!.Watch.Mark(_main.VideoOf(_title!), file.Episode!, watched));
        DrawFound();
        ((DockPanel)Episodes.Children[_files.ToList().IndexOf(file)]).Children[0].Focus(); // the rows are new
        if (problem is not null)
            Say(problem);
    }

    /// <summary>What went wrong, or null.</summary>
    private static string? Changed(Action change)
    {
        try
        {
            change();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not save: {ex.Message}";
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e) => _main!.PlayVideo(_title!, _files, _next!, fromDetails: true);

    private void Again_Click(object sender, RoutedEventArgs e) => _main!.PlayVideo(_title!, _files, _next!, again: true, fromDetails: true);

    private void Retry_Click(object sender, RoutedEventArgs e) => Show(_main!, _title);

    private void Choose_Click(object sender, RoutedEventArgs e) => Choose(folder: _title!.Tv == true);

    private void Choose(bool folder)
    {
        string? picked = null;
        if (folder)
        {
            var dialog = new OpenFolderDialog { Title = $"Choose the folder with the episodes of {_title!.Title}" };
            if (dialog.ShowDialog(_main) == true)
                picked = dialog.FolderName;
        }
        else
        {
            var kinds = string.Join(";", OwnVideo.Extensions.Select(x => "*" + x));
            var dialog = new OpenFileDialog { Title = $"Choose the video file of {_title!.Title}", Filter = $"Videos|{kinds}|All files|*.*" };
            if (dialog.ShowDialog(_main) == true)
                picked = dialog.FileName;
        }
        if (picked is not null)
            Link(picked);
    }

    private void Link(string? path)
    {
        var problem = Changed(() => _main!.VideoLinks.Set(_main.VideoOf(_title!), path));
        Show(_main!, _title);
        if (problem is not null)
            Draw(problem, choose: true);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var choices = new List<(string Text, Action Run)>();
        if (_next is { } next)
            choices.Add((next.Episode is null ? "Open in another player" : $"Open {next.Label} in another player", () =>
            {
                if (!VideoWindow.OpenOutside(next.Path))
                    Say("Windows has no other player for this file.");
            }));
        choices.Add(("Choose another file...", () => Choose(folder: false)));
        choices.Add(("Choose another folder...", () => Choose(folder: true)));
        choices.Add(("Take the video off this title", () => Link(null))); // the file stays where it is
        _main!.ShowChoices(MoreButton, choices);
    }
}
