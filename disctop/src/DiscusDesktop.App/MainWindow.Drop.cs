using System.IO;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Files dropped anywhere on the window that no page has taken: MilkDrop presets are installed, a book or comic is opened.
public partial class MainWindow
{
    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        if (e.Handled || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;
        e.Effects = files.Any(Takes) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;

        static bool Takes(string file) => BookFile.Reads(file) || Path.GetExtension(file).ToLowerInvariant() is ".js" or ".json";
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Handled || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;
        e.Handled = true;
        try
        {
            if (MilkDropPresets.Install(files, App.SettingsDir) is var count and > 0)
            {
                MilkDropView.Changed();
                ConnectionStatus.Text = $"MilkDrop presets installed ({count} {(count == 1 ? "file" : "files")}).";
            }
            else if (files.FirstOrDefault(BookFile.Reads) is { } book)
                OpenBook(book);
            else
                ConnectionStatus.Text = "Nothing there Disctop can install or open.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ConnectionStatus.Text = $"Could not install: {ex.Message}";
        }
    }
}