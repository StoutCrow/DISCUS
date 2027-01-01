using System;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

public partial class SettingsWindow
{
    private void ServerPage_Click(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(App.Settings.ServerUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
    }

    private void Tour_Click(object sender, RoutedEventArgs e) => _main.StartTour();

    private void ShowExtras()
    {
        ServerPageButton.IsEnabled = !string.IsNullOrEmpty(App.Settings.ServerUrl);
        OnlineLyricsOn.IsChecked = App.Settings.OnlineLyrics;
        KeepPlayingOn.IsChecked = App.Settings.KeepPlaying;
        foreach (var speed in new[] { 0.5f, 0.75f, 0.9f, 1f, 1.1f, 1.25f, 1.5f, 1.75f, 2f }) // the phone's list
        {
            var choice = new RadioButton
            {
                Content = speed == 1 ? "Normal" : $"{speed}×", GroupName = "Speed", Style = (Style)FindResource("Segment"),
                IsChecked = speed == _main.Speed,
            };
            choice.Checked += (_, _) => _main.SetSpeed(speed);
            SpeedPanel.Children.Add(choice);
        }
        foreach (var minutes in new[] { 0, 1, 3, 5, 10 })
            Choice(StandbyPanel, "Standby", minutes == 0 ? "Never" : $"{minutes} min", App.Settings.StandbyMinutes == minutes,
                () => App.Settings.StandbyMinutes = minutes);
        foreach (var (percent, name) in new[] { (50, "Slowest"), (75, "Slow"), (100, "Normal"), (150, "Fast") })
            Choice(ScrollPanel, "Scroll", name, App.Settings.ScrollSpeed == percent, () => App.Settings.ScrollSpeed = percent);
        var s = App.Settings;
        AnalogSection.Visibility = ThemeManager.Profile.Effects ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (look, name) in new[] { (AnalogLook.Cover, "Cover"), (AnalogLook.Vinyl, "Vinyl"), (AnalogLook.Cd, "CD"), (AnalogLook.Cassette, "Cassette") })
            Choice(LookPanel, "Analog", name, s.AnalogMode ? s.StandbyLook == look.ToString().ToLowerInvariant() : look == AnalogLook.Cover, () => _main.SetLook(look));
        Line("Clock", s.StandbyClock, on => s.StandbyClock = on);
        Line("Song details", s.ScreenDetails, on => s.ScreenDetails = on);
        Line("Lyrics", s.ScreenLyrics, on => s.ScreenLyrics = on);
        Line("Quality", s.ScreenQuality, on => s.ScreenQuality = on);
        Line("Up next", s.ScreenNext, on => s.ScreenNext = on);
    }

    private void Choice(Panel panel, string group, string text, bool chosen, Action pick)
    {
        var choice = new RadioButton { Content = text, GroupName = group, Style = (Style)FindResource("Segment"), IsChecked = chosen };
        choice.Checked += (_, _) =>
        {
            pick();
            App.SaveSettings();
        };
        panel.Children.Add(choice);
    }

    private void Line(string text, bool on, Action<bool> pick)
    {
        var box = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 6, 0, 0) };
        box.Click += (_, _) =>
        {
            pick(box.IsChecked == true);
            App.SaveSettings();
        };
        ScreenLines.Children.Add(box);
    }

    private void KeepPlaying_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.KeepPlaying = KeepPlayingOn.IsChecked == true;
        App.SaveSettings();
        _main.KeepPlayingIfOut();
    }

    private void ShowLyricsRun()
    {
        LyricsRunText.Text = _main.LyricsRunStatus();
        LyricsRunButton.Content = App.Settings.LyricsRunPaused ? "Go on" : "Pause";
        LyricsRunButton.IsEnabled = App.Settings.OnlineLyrics;
    }

    private void LyricsRun_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.LyricsRunPaused = !App.Settings.LyricsRunPaused;
        App.SaveSettings();
        ShowLyricsRun();
    }

    private void OnlineLyrics_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.OnlineLyrics = OnlineLyricsOn.IsChecked == true;
        App.SaveSettings();
        _main.ReloadLyrics();
    }
}
