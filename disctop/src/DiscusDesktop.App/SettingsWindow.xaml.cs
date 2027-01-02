using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Sleep timer, crossfade, even volume, equalizer, scrobbling and offline storage. Every change applies at once.</summary>
public partial class SettingsWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource _closed = new();
    private readonly List<Slider> _bands = [];
    private readonly List<TextBlock> _bandValues = [];
    private bool _loading = true;

    internal SettingsWindow(MainWindow main)
    {
        InitializeComponent();
        // fit small screens (for example 1280x720 at 150% scaling leaves about 440 device-independent pixels): the content scrolls
        var area = SystemParameters.WorkArea;
        Height = Math.Min(Height, area.Height * 0.92);
        Width = Math.Min(Width, area.Width - 24);
        MinHeight = Math.Min(300, Height);
        MaxHeight = area.Height;
        _main = main;
        Owner = main;
        // the sign-in fields belong to the main window, which keeps working with them; they are shown here
        main.ServerFields.Children.Remove(main.ConnectPanel);
        main.ServerFields.Children.Remove(main.SignedInPanel);
        var server = new StackPanel();
        server.Children.Add(main.ConnectPanel);
        server.Children.Add(main.SignedInPanel);
        ServerSlot.Child = server;
        ServerStatus.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = main.ConnectionStatus });
        Closed += (_, _) =>
        {
            server.Children.Clear();
            main.ServerFields.Children.Add(main.ConnectPanel);
            main.ServerFields.Children.Add(main.SignedInPanel);
        };
        var s = App.Settings;

        CrossfadeSlider.Value = s.CrossfadeSeconds;
        ShowCrossfade();
        EvenOn.IsChecked = s.EvenVolume;
        EqOn.IsChecked = s.EqEnabled;
        ScrobbleOn.IsChecked = s.Scrobble;
        ShowHistoryFolder();
        LocalFirst.IsChecked = s.PlayLocalFirst;
        ArtistIntentOn.IsChecked = s.ArtistIntentMode;
        AutoUpdateGitHub.IsChecked = s.AutoUpdateFromGitHub;
        ReducedOn.IsChecked = s.ReducedEffects;
        (SoundsOn.IsChecked, StaticOn.IsChecked, EveningOn.IsChecked) = (s.CaseSounds, s.TapeStatic, s.EveningShelves);
        ShowHoverHintsChoices();
        ShowIconChoices();
        void IconWasReset() => ((RadioButton)IconPanel.Children[Array.IndexOf(AppIcons.Colours.ToArray(), AppIcons.Default)]).IsChecked = true;
        CustomizePage.WasReset += IconWasReset;
        Closed += (_, _) => CustomizePage.WasReset -= IconWasReset;
        LimitBox.Text = s.OfflineLimitMb.ToString();
        GetMusicTopic.Visibility = AddOns.GetMusic is null && AddOns.Problem is null ? Visibility.Collapsed : Visibility.Visible;
        if (GetMusicTopic.Visibility == Visibility.Visible)
            GetMusicSlot.Children.Add(AddOns.GetMusic?.Settings() ?? new TextBlock { Text = AddOns.Problem, TextWrapping = TextWrapping.Wrap });
        ArtistLookupOn.IsChecked = s.ArtistLookup;
        LinerNotesOn.IsChecked = s.LinerNotes;
        ShowExtras();
        FlickOn.IsChecked = s.FlickEnabled;
        RemoteOn.IsChecked = s.RemoteEnabled;
        ShowPhones();
        main.FlickChanged += ShowPhones;
        Closed += (_, _) => main.FlickChanged -= ShowPhones;

        for (var i = 0; i < EqPresets.Bands.Length; i++)
        {
            var hz = EqPresets.Bands[i];
            var name = hz >= 1000 ? $"{hz / 1000:0.#} kHz" : $"{hz:0} Hz";
            var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("SubtleFg") };
            var slider = new Slider
            {
                Minimum = -EqPresets.MaxDb, Maximum = EqPresets.MaxDb, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 3,
                Style = (Style)FindResource("Bar"), Tag = i,
            };
            AutomationProperties.SetName(slider, $"{name} gain");
            var value = new TextBlock { TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Documents.Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            slider.Value = s.EqGains is { Length: 10 } ? s.EqGains[i] : 0;
            slider.ValueChanged += Band_ValueChanged;
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(value, 2);
            row.Children.Add(label);
            row.Children.Add(slider);
            row.Children.Add(value);
            BandPanel.Children.Add(row);
            _bands.Add(slider);
            _bandValues.Add(value);
        }
        ShowPresets();
        ShowBands();

        foreach (var r in Radios((DependencyObject)Content).Where(r => r.GroupName == "Sleep" && (string?)r.Tag == _main.SleepChoice.ToString()))
            r.IsChecked = true;
        _loading = false;
        RefreshStatus();
        _tick.Tick += (_, _) => RefreshStatus();
        _tick.Start();
        Closed += (_, _) =>
        {
            _tick.Stop();
            _closed.Cancel();
        };
        ShowGames();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    private static IEnumerable<RadioButton> Radios(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is RadioButton r)
                yield return r;
            foreach (var d in Radios(child))
                yield return d;
        }
    }

    private void RefreshStatus()
    {
        ShowLyricsRun();
        SleepStatus.Text = _main.SleepStatusText();
        ScrobbleStatus.Text = _main.ScrobbleStatusText();
        OfflineSummary.Text = _main.OfflineSummaryText();
    }

    private void ShowHoverHintsChoices()
    {
        HoverHintsPanel.Children.Clear();
        foreach (var mode in Enum.GetValues<HoverHintsMode>())
        {
            var choice = new RadioButton
            {
                Content = mode.ToString(),
                GroupName = "HoverHints",
                Style = (Style)FindResource("Segment"),
                IsChecked = App.Settings.HoverHints == mode,
            };
            choice.Checked += (_, _) =>
            {
                if (_loading)
                    return;
                App.Settings.HoverHints = mode;
                App.SaveSettings();
                _main.ApplyHoverHints();
            };
            HoverHintsPanel.Children.Add(choice);
        }
    }

    private void ShowIconChoices()
    {
        foreach (var colour in AppIcons.Colours)
        {
            var name = char.ToUpper(colour[0]) + colour[1..];
            var choice = new RadioButton
            {
                Content = new Image { Source = AppIcons.Preview(colour), Width = 32, Height = 32 },
                GroupName = "Icon", Style = (Style)FindResource("Segment"), ToolTip = name, IsChecked = colour == AppIcons.Current,
            };
            AutomationProperties.SetName(choice, $"{name} icon");
            choice.Checked += (_, _) =>
            {
                App.Settings.IconColor = colour == AppIcons.Default ? null : colour;
                App.SaveSettings();
                AppIcons.Apply();
            };
            IconPanel.Children.Add(choice);
        }
    }

    private void Reduced_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.ReducedEffects = ReducedOn.IsChecked == true;
        App.SaveSettings(); // the Complex stage reads it on its next frame
    }

    private void Feel_Click(object sender, RoutedEventArgs e)
    {
        (App.Settings.CaseSounds, App.Settings.TapeStatic, App.Settings.EveningShelves) =
            (SoundsOn.IsChecked == true, StaticOn.IsChecked == true, EveningOn.IsChecked == true);
        App.SaveSettings();
    }

    // ---- sleep timer ----

    private void Sleep_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out var minutes))
            return;
        if (minutes == 0)
            _main.CancelSleep();
        else if (minutes < 0)
            _main.StartSleepEndOfSong();
        else
            _main.StartSleep(minutes);
        RefreshStatus();
    }

    // ---- crossfade and even volume ----

    private void ShowCrossfade() =>
        CrossfadeValue.Text = CrossfadeSlider.Value < 1 ? "Off" : $"{CrossfadeSlider.Value:0} s";

    private void Crossfade_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded && _loading)
            return;
        ShowCrossfade();
        if (_loading)
            return;
        App.Settings.CrossfadeSeconds = (int)CrossfadeSlider.Value;
        Save();
    }

    private void Even_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.EvenVolume = EvenOn.IsChecked == true;
        Save();
    }

    // ---- equalizer ----

    private void ShowBands()
    {
        for (var i = 0; i < _bands.Count; i++)
            _bandValues[i].Text = $"{_bands[i].Value:+0;-0;0} dB";
    }

    /// <summary>The preset buttons: the styles, then the devices with the person's own saved ones after them.</summary>
    private void ShowPresets()
    {
        foreach (var (panel, names) in new[] { (PresetPanel, EqPresets.All.Keys), (DevicePanel, EqPresets.Devices.Keys.Concat(App.Settings.EqSaved.Keys)) })
        {
            panel.Children.Clear();
            foreach (var name in names)
            {
                // a saved name may hold an underscore, which a plain string would take as an access key
                var b = new RadioButton
                {
                    Content = new TextBlock { Text = name }, GroupName = "Preset", Style = (Style)FindResource("Segment"), Tag = name,
                    Margin = new Thickness(0, 0, 4, 4),
                };
                AutomationProperties.SetName(b, name);
                b.Checked += Preset_Checked;
                panel.Children.Add(b);
            }
        }
        MarkPreset();
    }

    private string CurrentPreset() => EqPresets.NameOf(_bands.Select(b => b.Value).ToList(), App.Settings.EqSaved);

    private string _preset = "";

    /// <summary>Lights the preset just picked, or else the one the bands match: two can hold the same gains.</summary>
    private void MarkPreset(string? picked = null)
    {
        var name = _preset = picked ?? CurrentPreset();
        var was = _loading;
        _loading = true;
        foreach (var b in PresetPanel.Children.OfType<RadioButton>().Concat(DevicePanel.Children.OfType<RadioButton>()))
            b.IsChecked = (string)b.Tag == name;
        _loading = was;
        DeletePreset.Visibility = App.Settings.EqSaved.ContainsKey(name) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptWindow.AskName(this, "Save preset", "Name it after the headphones or speakers it is for", "", "Save");
        if (name is null)
            return;
        if (EqPresets.All.ContainsKey(name) || EqPresets.Devices.ContainsKey(name) || name.Equals("Custom", StringComparison.OrdinalIgnoreCase))
        {
            PromptWindow.Tell(this, "Save preset", $"{name} is already a built-in preset. Choose another name.");
            return;
        }
        App.Settings.EqSaved[name] = _bands.Select(b => b.Value).ToArray();
        App.Settings.EqGains = App.Settings.EqSaved[name].ToArray();
        Save();
        ShowPresets();
        MarkPreset(name);
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = _preset;
        if (!PromptWindow.Confirm(this, "Delete preset", $"Delete your preset {name}?", "Delete") || !App.Settings.EqSaved.Remove(name))
            return;
        Save();
        ShowPresets();
    }

    private void Band_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        ShowBands();
        if (_loading)
            return;
        App.Settings.EqGains = _bands.Select(b => b.Value).ToArray();
        MarkPreset();
        TurnEqOn();
        Save();
    }

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string name }
            || !(EqPresets.All.TryGetValue(name, out var gains) || EqPresets.Devices.TryGetValue(name, out gains)
                 || App.Settings.EqSaved.TryGetValue(name, out gains)))
            return;
        _loading = true;
        for (var i = 0; i < _bands.Count; i++)
            _bands[i].Value = gains[i];
        _loading = false;
        ShowBands();
        App.Settings.EqGains = gains.ToArray();
        TurnEqOn();
        Save();
        MarkPreset(name);
    }

    /// <summary>Choosing a preset or moving a band means the user wants to hear it: tick "Use the equalizer".</summary>
    private void TurnEqOn()
    {
        if (EqOn.IsChecked == true)
            return;
        var was = _loading;
        _loading = true;
        EqOn.IsChecked = true;
        _loading = was;
        App.Settings.EqEnabled = true;
    }

    private void Eq_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.EqEnabled = EqOn.IsChecked == true;
        Save();
    }

    // ---- scrobbling and offline ----

    // ---- online lookups ----

    private void LinerNotes_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.LinerNotes = LinerNotesOn.IsChecked == true;
        App.SaveSettings();
    }

    private void ArtistLookup_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.ArtistLookup = ArtistLookupOn.IsChecked == true;
        App.SaveSettings();
    }

    // ---- topics: a short first page, then one subject at a time ----

    private void Topic_Click(object sender, RoutedEventArgs e) => ShowTopic((string)((Button)sender).Content);

    /// <summary>One topic is shown, so back means the list of topics.</summary>
    internal bool InTopic { get; private set; }

    internal void ShowTopic(string? topic)
    {
        TopicList.Visibility = topic is null ? Visibility.Visible : Visibility.Collapsed;
        InTopic = topic is not null;
        foreach (var section in ((Panel)TopicList.Parent).Children.OfType<StackPanel>().Where(p => p.Tag is string))
            section.Visibility = (string)section.Tag == topic ? Visibility.Visible : Visibility.Collapsed;
        Title = topic is null ? "Settings" : $"Settings: {topic}";
        Scroller.ScrollToTop();
        _main.NameBack();
        if (topic == "Phone")
            _main.RecheckFlick();
        if (topic == "Backup")
            ShowBackup();
        if (topic == "Updates")
            _ = ShowUpdatesAsync();
    }

    // ---- phone ----

    private void Flick_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
            _main.SetFlick(FlickOn.IsChecked == true);
    }

    private void Shared_Click(object sender, RoutedEventArgs e) => _main.AllowSharedNetwork(SharedOn.IsChecked == true);

    private void Remote_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
            _main.SetRemote(RemoteOn.IsChecked == true);
    }

    private void Pair_Click(object sender, RoutedEventArgs e) => new FlickPairWindow(_main, this).ShowDialog();

    private void PairTv_Click(object sender, RoutedEventArgs e)
    {
        _main.OpenTvPairing();
        PairTvText.Text = $"Waiting until {DateTime.Now.AddMinutes(2):t}. On the TV, open Settings and choose Pair with a PC.";
        PairTvText.Visibility = Visibility.Visible;
    }

    private void ShowPhones()
    {
        FlickStatusText.Text = _main.FlickStatus;
        PairButton.IsEnabled = _main.CanPair;
        PairTvButton.IsEnabled = _main.CanPair;
        SharedBlock.Visibility = _main.SharedNetworkAllowed is null ? Visibility.Collapsed : Visibility.Visible;
        SharedOn.IsChecked = _main.SharedNetworkAllowed == true;
        PhoneList.Children.Clear();
        foreach (var (device, name, connected) in _main.PairedPhones())
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var unpair = new Button { Content = "Unpair", Style = (Style)FindResource("Btn"), Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(unpair, $"Unpair {name}");
            unpair.Click += (_, _) => _main.UnpairPhone(device);
            DockPanel.SetDock(unpair, Dock.Right);
            row.Children.Add(unpair);
            row.Children.Add(new TextBlock
            {
                Text = connected ? $"{name} (connected)" : name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            PhoneList.Children.Add(row);
        }
    }

    // ---- backup ----

    private void ShowBackup()
    {
        var folder = MainWindow.BackupFolder;
        BackupPlace.Text = folder is null ? "You choose the folder the first time." : $"Goes to {folder}";
        BackupPick.Visibility = folder is not null && folder == App.Settings.BackupFolder ? Visibility.Visible : Visibility.Collapsed;
        UndoRestore.Visibility = MainWindow.CanUndoRestore ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        BackupNow.IsEnabled = false;
        BackupStatus.Text = "Backing up...";
        var said = await _main.BackUpAsync();
        BackupStatus.Text = said ?? "";
        if (said is not null && !said.StartsWith("Could not", StringComparison.Ordinal))
            Moments.PackAway(BackupNow);
        BackupNow.IsEnabled = true;
        ShowBackup();
    }

    private void BackupPick_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to keep your backups" };
        if (dialog.ShowDialog() != true)
            return;
        App.Settings.BackupFolder = dialog.FolderName;
        App.SaveSettings();
        ShowBackup();
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e) => _main.ChooseBackup();

    private async void UndoRestore_Click(object sender, RoutedEventArgs e)
    {
        UndoRestore.IsEnabled = false;
        RestoreStatus.Text = await _main.UndoRestoreAsync() ?? "";
        UndoRestore.IsEnabled = true;
        ShowBackup();
    }

    // ---- updates ----

    private async Task ShowUpdatesAsync()
    {
        if (Updater.Current is not { } current)
        {
            VersionText.Text = "This copy was not installed by install.ps1, so it does not update itself.";
            return;
        }
        VersionText.Text = $"This is build {current.Label}.";
        GoBackButton.Visibility = Updater.HasPrevious ? Visibility.Visible : Visibility.Collapsed;
        var found = await _main.CheckForUpdateAsync();
        UpdateNow.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        var status = found is null ? "No newer build is waiting." : $"Build {found.Label} is ready.";
        UpdateStatus.Text = Updater.LastError is { } error ? $"The last update did not work: {error}\n{status}" : status;
    }

    private async void UpdateNow_Click(object sender, RoutedEventArgs e) => await _main.ApplyUpdateAsync(this);

    private void GoBack_Click(object sender, RoutedEventArgs e) => _main.GoBack(this);

    private void AutoUpdateGitHub_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.AutoUpdateFromGitHub = AutoUpdateGitHub.IsChecked == true;
        Save();
    }

    private async void CheckGitHubNow_Click(object sender, RoutedEventArgs e)
    {
        CheckGitHubNow.IsEnabled = false;
        GitHubStatus.Text = "Asking GitHub...";
        GitHubStatus.Text = await _main.CheckGitHubNowAsync();
        CheckGitHubNow.IsEnabled = true;
        await ShowUpdatesAsync();
    }

    private void LocalFirst_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.PlayLocalFirst = LocalFirst.IsChecked == true;
        Save();
    }

    private void ArtistIntent_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.ArtistIntentMode = ArtistIntentOn.IsChecked == true;
        Save();
    }

    private void Scrobble_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        App.Settings.Scrobble = ScrobbleOn.IsChecked == true;
        Save();
    }

    private void ShowHistoryFolder()
    {
        var folder = App.Settings.HistoryFolder;
        var shared = !string.IsNullOrWhiteSpace(folder);
        HistoryStatus.Text = !shared ? "Nothing is shared. Choose the folder Syncthing shares with your phone to count plays from both, and to use your lyric word times, transitions, smart playlists and remixes in Discus there."
            : Directory.Exists(folder) ? $"Plays, lyric word times, transitions, smart playlists and the remixes you send are shared through {folder}" : $"Shared through {folder}, which is not there right now.";
        HistoryStop.Visibility = shared ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HistoryFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Select the folder shared with your phone" };
        if (dialog.ShowDialog() == true)
            SetHistoryFolder(dialog.FolderName);
    }

    private void HistoryStop_Click(object sender, RoutedEventArgs e) => SetHistoryFolder(null);

    private void SetHistoryFolder(string? folder)
    {
        App.Settings.HistoryFolder = folder;
        Save();
        _main.ShareHistory();
        ShowHistoryFolder();
    }

    private void LimitBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ApplyLimit();
        }
    }

    private void LimitBox_LostFocus(object sender, RoutedEventArgs e) => ApplyLimit();

    private void ApplyLimit()
    {
        if (!long.TryParse(LimitBox.Text.Trim(), out var mb) || mb < 0)
        {
            LimitBox.Text = App.Settings.OfflineLimitMb.ToString();
            return;
        }
        App.Settings.OfflineLimitMb = mb;
        Save();
        RefreshStatus();
    }

    private void ClearOffline_Click(object sender, RoutedEventArgs e)
    {
        if (PromptWindow.Confirm(this, "Remove offline songs", "Remove every song kept for offline play? They stay on the server.", "Remove"))
        {
            _main.ClearOfflineSongs();
            RefreshStatus();
        }
    }

    private void Save()
    {
        _main.ApplyAudioSettings(); // first: it notes the equalizer for the speaker in use, which the save keeps
        App.SaveSettings();
    }

    // ---- games (Xbox Live + Epic Games) ----

    private const string XboxCredName = "openxbl";

    private static string? XboxSavedKey() => CredentialStore.Read(XboxCredName, XboxCredName);

    private static string XboxAddress =>
#if DEBUG
        Environment.GetEnvironmentVariable("DISCUS_XBOX_URL") is { Length: > 0 } test ? test :
#endif
        "https://xbl.io/api/v2/";

    private void ShowGames()
    {
        var hasKey = XboxSavedKey() is not null;
        XboxClearButton.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
        if (hasKey && string.IsNullOrEmpty(XboxStatus.Text))
            XboxStatus.Text = "API key saved. Leave the box blank to use it, or paste a new key.";
    }

    private async void XboxSync_Click(object sender, RoutedEventArgs e)
    {
        var typed = XboxKeyBox.Password.Trim();
        var key = typed.Length > 0 ? typed : XboxSavedKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            XboxStatus.Text = "Paste your OpenXBL API key first.";
            return;
        }
        XboxSyncButton.IsEnabled = XboxClearButton.IsEnabled = false;
        XboxStatus.Text = "Asking OpenXBL...";
        try
        {
            using var http = XboxClient.NewHttp();
            var client = new XboxClient(http, key, XboxAddress);
            var games = await client.TitleHistoryAsync(_closed.Token);
            if (typed.Length > 0)
                CredentialStore.Save(XboxCredName, XboxCredName, key);
            XboxKeyBox.Clear();
            var (added, timesUpdated, total) = XboxSync.Sync(games, _main.Titles, _main.Notes);
            _main.TitlesChanged();
            ShowGames();
            XboxStatus.Text = total == 0
                ? "OpenXBL returned no games."
                : $"Synced {total} Xbox {(total == 1 ? "game" : "games")}: {added} added, {timesUpdated} play {(timesUpdated == 1 ? "time" : "times")} updated.";
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is XboxException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            XboxStatus.Text = ex switch
            {
                XboxException => ex.Message,
                InvalidOperationException => "Windows did not save the API key.",
                _ => $"Xbox games could not be saved: {ex.Message}",
            };
        }
        XboxSyncButton.IsEnabled = XboxClearButton.IsEnabled = true;
    }

    private void XboxClear_Click(object sender, RoutedEventArgs e)
    {
        CredentialStore.Delete(XboxCredName);
        XboxKeyBox.Clear();
        ShowGames();
        XboxStatus.Text = XboxSavedKey() is null
            ? "The saved OpenXBL API key was removed from this PC."
            : "Windows did not remove the key. Try again.";
    }

    private async void EpicScan_Click(object sender, RoutedEventArgs e)
    {
        EpicScanButton.IsEnabled = false;
        EpicStatus.Text = "Scanning Epic Games manifests...";
        try
        {
            var games = await Task.Run(() => EpicGames.Scan());
            var (added, total) = EpicGames.Sync(games, _main.Titles, _main.Notes);
            if (added > 0)
                _main.TitlesChanged();
            EpicStatus.Text = total == 0
                ? "No Epic Games manifests found on this PC."
                : $"Found {total} Epic {(total == 1 ? "game" : "games")}: {added} added to your Games shelf.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EpicStatus.Text = $"Epic Games could not be saved: {ex.Message}";
        }
        EpicScanButton.IsEnabled = true;
    }
}
