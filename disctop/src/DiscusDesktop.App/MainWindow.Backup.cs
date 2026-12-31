using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.App;

public partial class MainWindow
{
    internal static bool IsServerProblem(Exception ex) =>
        ex is HttpRequestException or SubsonicException or OperationCanceledException or JsonException or InvalidOperationException or NotSupportedException;

    /// <summary>Where backups go: beside the other things shared with the phone, so each device holds the other's, else the folder that was picked.</summary>
    internal static string? BackupFolder => App.Settings.HistoryFolder is { Length: > 0 } shared && Directory.Exists(shared)
        ? HistoryFiles.FolderIn(shared, "backups") : App.Settings.BackupFolder;

    /// <summary>Writes a backup and returns what to show. Asks for a folder the first time there is none.</summary>
    internal async Task<string?> BackUpAsync()
    {
        if (BackupFolder is null)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to keep your backups" };
            if (dialog.ShowDialog() != true)
                return null;
            App.Settings.BackupFolder = dialog.FolderName;
            App.SaveSettings();
        }
        var folder = BackupFolder!;
        ServerState? server = null;
        string? missing = null;
        if (_service.Client is not { } client)
            missing = "not signed in to the server";
        else
            try
            {
                server = await ServerState.ReadAsync(client);
            }
            catch (Exception ex) when (IsServerProblem(ex))
            {
                missing = "the server did not answer";
            }
        try
        {
            // a copy: the settings can change while the backup is made
            var settings = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(App.Settings))!;
            var library = _service.LocalTracks.ToList();
            var (backup, file) = await Task.Run(() =>
            {
                var made = Backup.Make(App.SettingsDir, settings, library, server, missing, DateTimeOffset.Now);
                return (made, made.Save(folder));
            });
            var lines = new List<string> { $"Backed up to {file}" };
            if (backup.Info.NotSaved is { Count: > 0 } notSaved)
                lines.Add($"Not saved:\n{string.Join("\n", notSaved)}");
            if (backup.Info.LeftOut is { Count: > 0 } leftOut)
                lines.Add($"Left out because their links are private:\n{string.Join("\n", leftOut)}");
            return string.Join("\n", lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The backup was not made: {ex.Message}";
        }
    }

    internal void ChooseBackup()
    {
        if (_pages.Find(p => p.Source is RestoreWindow) is { } open)
        {
            ShowPage(open.Source);
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a backup", Filter = $"Disctop and Discus backups (*{Backup.Extension})|*{Backup.Extension}" };
        if (BackupFolder is { } folder && Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        if (dialog.ShowDialog() == true)
            ShowPage(new RestoreWindow(this, dialog.FileName, _service.Client));
    }

    internal static bool CanUndoRestore => BackupRestore.CanUndo(App.SettingsDir) || ServerRestore.CanUndo(App.SettingsDir);

    internal async Task<string?> UndoRestoreAsync()
    {
        if (WhyNotReopen(null) is { } why)
            return why;
        if (!PromptWindow.Confirm(this, "Undo last restore", "Take the last restore back? What it added goes away, and what it replaced comes back. Anything you changed since then stays. Disctop closes and opens again.", "Undo restore"))
            return null;
        try
        {
            if (ServerRestore.CanUndo(App.SettingsDir))
            {
                string? problem = null;
                try
                {
                    if (_service.Client is not { } client)
                        problem = "You are not signed in to your server.";
                    else
                        BackupRestore.Remember(App.SettingsDir, await ServerRestore.UndoAsync(client, App.Settings.ServerUrl ?? "", App.SettingsDir));
                }
                catch (SyncException ex)
                {
                    problem = ex.Message;
                }
                catch (Exception ex) when (IsServerProblem(ex))
                {
                    problem = "Your server did not answer.";
                }
                if (problem is not null && (!BackupRestore.CanUndo(App.SettingsDir)
                    || !PromptWindow.Confirm(this, "Undo last restore", $"{problem} Undo only what was changed on this PC now? You can undo the rest later.", "Undo on this PC")))
                    return problem;
            }
            if (BackupRestore.CanUndo(App.SettingsDir))
                BackupRestore.StageUndo(App.SettingsDir);
            return ReopenOrWait(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The restore was not taken back: {ex.Message}";
        }
    }

    /// <summary>Why the app must not close and open again right now, or null.</summary>
    internal string? WhyNotReopen(Window? asking) => UpdateBlocker(asking);

    /// <summary>Closes the app and opens it again. The new one waits until this one has written its files. Something may have been
    /// opened while the server was busy, and a shutdown would not ask about it: then this stays open and returns why.</summary>
    internal string? ReopenOrWait(Window? asking)
    {
        if (WhyNotReopen(asking) is { } why)
            return $"This finishes the next time Disctop starts. {why}";
        asking?.Close();
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, ArgumentList = { App.WaitFor, Environment.ProcessId.ToString() } })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            PromptWindow.Tell(this, "Backup", $"Disctop could not open itself again ({ex.Message}). It closes now. Open it yourself to finish.");
        }
        Application.Current.Shutdown(); // the windows' Closing handlers still save the queue
        return null;
    }

    private void ShowRestoreResult()
    {
        if (App.RestoreMessage is { } message)
            _ = Dispatcher.BeginInvoke(() => PromptWindow.Tell(this, "Backup", message));
    }
}