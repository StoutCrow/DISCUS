using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The sync bar at the foot of the sidebar: offline copies, the music folder, playlist sync and the watched playlists.
// Also the song rows' Local/Server word, which only shows when the library can hold both.
public partial class MainWindow
{
    internal SyncJobs Syncs { get; } = new();

    private DispatcherTimer? _syncLinger;
    private SyncJob? _syncShown;

    private void InitSync()
    {
        _syncLinger = new() { Interval = TimeSpan.FromSeconds(6) };
        _syncLinger.Tick += (_, _) =>
        {
            _syncLinger.Stop();
            _syncShown?.Drop();
        };
        Syncs.Changed += ShowSync;
        ApplySource();
    }

    private void ShowSync()
    {
        _syncLinger!.Stop();
        _syncShown = Syncs.Shown;
        if (_syncShown is not { } job)
        {
            SyncStrip.BeginAnimation(UIElement.OpacityProperty, null);
            SyncStrip.Opacity = 1;
            SyncStrip.Visibility = Visibility.Collapsed;
            return;
        }
        var appearing = SyncStrip.Visibility != Visibility.Visible;
        SyncStrip.Visibility = Visibility.Visible;
        if (appearing)
        {
            SyncStrip.Opacity = 0;
            SyncStrip.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
        SyncText.Text = job.Text;
        SyncStrip.SetResourceReference(Border.BorderBrushProperty, job.State switch
        {
            SyncState.Failed => "HeartBrush",
            SyncState.Finished => "AccentBrush",
            _ => "DividerBrush",
        });
        SyncText.SetResourceReference(TextBlock.ForegroundProperty, job.State switch
        {
            SyncState.Failed => "HeartBrush",
            SyncState.Finished => "SubtleFg",
            _ => "TextFg",
        });
        if (job.State == SyncState.Running && job.Total > 0)
        {
            var percent = Math.Clamp((int)Math.Round(100.0 * job.Done / job.Total), 0, 100);
            SyncProgressText.Text = $"{job.Done}/{job.Total} ({percent}%)";
            SyncProgressText.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
            SyncProgressText.Visibility = Visibility.Visible;
        }
        else if (job.State == SyncState.Finished)
        {
            SyncProgressText.Text = "Done";
            SyncProgressText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            SyncProgressText.Visibility = Visibility.Visible;
        }
        else
        {
            SyncProgressText.Visibility = Visibility.Collapsed;
        }
        SyncBar.Visibility = job.State == SyncState.Failed ? Visibility.Collapsed : Visibility.Visible;
        SyncBar.SetResourceReference(ProgressBar.ForegroundProperty, job.State == SyncState.Finished ? "AccentBrush" : "ProgressBrush");
        SyncBar.IsIndeterminate = job.State == SyncState.Running && job.Total == 0;
        SyncBar.Value = job.State == SyncState.Finished ? 1 : job.Total > 0 ? Math.Clamp((double)job.Done / job.Total, 0, 1) : 0;
        SyncDismiss.Visibility = job.State == SyncState.Failed ? Visibility.Visible : Visibility.Collapsed;
        if (job.State == SyncState.Finished)
            _syncLinger.Start();
    }

    private void SyncDismiss_Click(object sender, RoutedEventArgs e) => _syncShown?.Drop();

    private void ApplySource() => Application.Current.Resources["SourceVisibility"] =
        _client is not null || _offline.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
}
