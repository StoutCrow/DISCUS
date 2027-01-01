using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core;
using Microsoft.Win32;

namespace DiscusDesktop.App;

/// <summary>Turns audio and video files into another format, one after another, with the FFmpeg on this computer.</summary>
internal sealed class ConvertWindow : Window
{
    private sealed class Job
    {
        public required string Input;
        public required TextBlock Status;
        public required FrameworkElement Row;
        public bool Done;
    }

    private readonly List<Job> _jobs = [];
    private readonly StackPanel _rows = new();
    private readonly Button _format, _add, _folder, _start, _stop, _clear;
    private ConvertTarget _target = Converter.Targets[0];
    private readonly TextBlock _where = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };
    private string? _into; // null: beside each file
    private Process? _running;
    private bool _busy, _stopped;

    public ConvertWindow()
    {
        (Title, Width, ShowInTaskbar, AllowDrop) = ("Convert files", 720, false, true);
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");
        FontSize = 13;

        var formats = new ContextMenu();
        _format = Button("", (_, _) => (formats.PlacementTarget, formats.Placement, formats.IsOpen) = (_format, System.Windows.Controls.Primitives.PlacementMode.Bottom, true));
        foreach (var target in Converter.Targets)
        {
            var item = new MenuItem { Header = target.Name };
            item.Click += (_, _) => Choose(target);
            formats.Items.Add(item);
        }
        Choose(_target);
        _add = Button("Add files...", (_, _) => Pick());
        _folder = Button("Save somewhere else...", (_, _) => PickFolder());
        _start = Button("Convert", async (_, _) => await Run());
        _stop = Button("Stop", (_, _) => Stop());
        _clear = Button("Clear the list", (_, _) => { _jobs.Clear(); _rows.Children.Clear(); Sync(); });
        _start.SetResourceReference(BackgroundProperty, "AccentBrush");
        _start.SetResourceReference(ForegroundProperty, "OnAccentFg");

        var top = new StackPanel();
        top.Children.Add(Quiet("Add audio or video files, or drop them here. The originals are never changed or replaced."));
        var choose = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        choose.Children.Add(_add);
        choose.Children.Add(new TextBlock { Text = "Convert to", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) });
        choose.Children.Add(_format);
        choose.Children.Add(_folder);
        top.Children.Add(choose);
        top.Children.Add(_where);
        var bottom = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        bottom.Children.Add(_start);
        bottom.Children.Add(_stop);
        bottom.Children.Add(_clear);

        var page = new DockPanel { Margin = new Thickness(24, 12, 24, 16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        page.Children.Add(top);
        page.Children.Add(bottom);
        page.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        page.Background = System.Windows.Media.Brushes.Transparent; // so that files can be dropped on the empty part
        page.AllowDrop = true;
        page.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        page.Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                Add(files);
        };
        Content = page;

        Closing += (_, e) =>
        {
            if (!_busy)
                return;
            if (MessageBox.Show(this.Shown(), "Stop converting?", Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Stop();
            else
                e.Cancel = true;
        };
        Application.Current.Exit += (_, _) => Stop(); // or FFmpeg carries on after Discus has gone
        Sync();
    }

    private void Choose(ConvertTarget target)
    {
        _target = target;
        _format.Content = $"{target.Name} \u25BE";
        AutomationProperties.SetName(_format, $"Convert to {target.Name}");
    }

    private static Button Button(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(StyleProperty, "Btn");
        button.Click += click;
        return button;
    }

    private static TextBlock Quiet(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return block;
    }

    private void Pick()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose files to convert",
            Multiselect = true,
            Filter = "Audio and video|*.mp3;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.aiff;*.wma;*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.webm;*.m4v;*.mpg;*.ts;*.flv|All files|*.*",
        };
        if (dialog.ShowDialog(this.Shown()) == true)
            Add(dialog.FileNames);
    }

    private void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Save converted files in" };
        if (dialog.ShowDialog(this.Shown()) == true)
        {
            _into = dialog.FolderName;
            Sync();
        }
    }

    private void Add(IEnumerable<string> files)
    {
        foreach (var file in files.Where(File.Exists))
        {
            if (_jobs.Any(j => !j.Done && string.Equals(j.Input, file, StringComparison.OrdinalIgnoreCase)))
                continue;
            var status = Quiet("Waiting");
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10), ToolTip = file };
            row.Children.Add(new TextBlock { Text = Path.GetFileName(file), TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(status);
            _rows.Children.Add(row);
            _jobs.Add(new Job { Input = file, Status = status, Row = row });
        }
        Sync();
    }

    private void Sync()
    {
        _where.Text = _into is null ? "Saved beside each file." : $"Saved in {_into}";
        _start.IsEnabled = !_busy && _jobs.Any(j => !j.Done);
        _stop.IsEnabled = _busy;
        _clear.IsEnabled = !_busy && _jobs.Count > 0;
        _format.IsEnabled = _folder.IsEnabled = !_busy;
    }

    private void Stop()
    {
        _stopped = true;
        try { _running?.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } // it had just ended
    }

    private async Task Run()
    {
        if (Converter.Find("ffmpeg.exe", Environment.GetEnvironmentVariable("PATH"), File.Exists) is not { } ffmpeg)
        {
            _where.Text = "FFmpeg is not installed. Install it (winget install ffmpeg), restart Discus, and try again.";
            return;
        }
        var target = _target;
        (_busy, _stopped) = (true, false);
        Sync();
        // by index: files can be added while it runs
        for (var i = 0; i < _jobs.Count && !_stopped; i++)
            if (!_jobs[i].Done)
                await Convert(ffmpeg, _jobs[i], target);
        _busy = false;
        Sync();
    }

    private async Task Convert(string ffmpeg, Job job, ConvertTarget target)
    {
        job.Row.BringIntoView();
        job.Status.Text = "Starting";
        var made = "";
        try
        {
            made = Converter.OutputPath(job.Input, _into ?? Path.GetDirectoryName(job.Input)!, target.Extension, File.Exists);
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in Converter.Arguments(job.Input, made, target))
                start.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = start };
            double duration = 0;
            var said = new ConcurrentQueue<string>(); // the last lines, to say why it failed
            process.ErrorDataReceived += (sender, e) =>
            {
                if (e.Data is not { Length: > 0 } line)
                    return;
                if (duration == 0 && Converter.Duration(line) is { } length)
                    duration = length;
                said.Enqueue(line.Trim());
                while (said.Count > 3)
                    said.TryDequeue(out _);
            };
            process.Start();
            _running = process;
            process.BeginErrorReadLine();
            while (await process.StandardOutput.ReadLineAsync() is { } line)
                if (Converter.Progress(line, duration) is { } part)
                    job.Status.Text = $"Converting, {part:P0}";
            await process.WaitForExitAsync();

            if (process.ExitCode == 0 && !_stopped)
            {
                job.Done = true;
                job.Status.Text = $"Done: {Path.GetFileName(made)}";
                return;
            }
            job.Status.Text = _stopped ? "Stopped" : $"Could not convert. {string.Join(" ", said)}";
            File.Delete(made); // half a file is no use; the name was free when it began
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            job.Status.Text = $"Could not convert: {ex.Message}";
        }
        finally
        {
            _running = null;
        }
    }
}
