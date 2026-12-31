using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using DiscusDesktop.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DiscusDesktop.App;

/// <summary>Which speaker the music plays on: the button by the volume, and what happens when speakers come and go.</summary>
public partial class MainWindow
{
    private MMDeviceEnumerator? _devices;
    private DeviceWatcher? _watcher;
    private readonly DispatcherTimer _devicesSettled = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private string? _speaker;

    private void InitSpeakers()
    {
        try
        {
            _devices = new MMDeviceEnumerator();
            // Windows calls on its own thread, several times for one change
            _watcher = new DeviceWatcher(() => Dispatcher.BeginInvoke(() =>
            {
                _devicesSettled.Stop();
                _devicesSettled.Start();
            }));
            _devices.RegisterEndpointNotificationCallback(_watcher);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return; // no sound system to ask: play as Windows sees fit
        }
        _devicesSettled.Tick += (_, _) =>
        {
            _devicesSettled.Stop();
            RefreshSpeaker();
        };
        _player.OutputLost += () => Dispatcher.BeginInvoke(() =>
        {
            HoldForSpeaker("Paused: the speaker stopped answering.");
            _devicesSettled.Start();
        });
        Closed += (_, _) =>
        {
            _devicesSettled.Stop();
            RememberSpeaker();
            App.SaveSettings();
            _devices.UnregisterEndpointNotificationCallback(_watcher);
        };
        RefreshSpeaker();
    }

    private (List<AudioOutput> Present, string? Default)? ListOutputs()
    {
        if (_devices is null)
            return null;
        try
        {
            var present = new List<AudioOutput>();
            foreach (var device in _devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                using (device)
                    present.Add(new AudioOutput(device.ID, device.FriendlyName));
            if (!_devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                return (present, null);
            using var main = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return (present, main.ID);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null; // mid-change; another notification follows
        }
    }

    private void RefreshSpeaker()
    {
        if (ListOutputs() is not { } outputs)
            return;
        var plan = AudioOutputs.Plan(outputs.Present, outputs.Default, App.Settings.OutputDevice, _speaker);
        if (plan.Lost)
            HoldForSpeaker("Paused: the speaker disconnected.");
        if (plan.Id != _speaker)
            MoveToSpeaker(plan.Id);
        var name = outputs.Present.FirstOrDefault(o => o.Id == _speaker)?.Name;
        SpeakerButton.ToolTip = name is null && _rooms.Count == 0 ? "Choose speaker" : $"Playing on {name ?? "this PC"}{RoomNames}";
    }

    /// <summary>Pauses, so music never carries on out loud somewhere the listener did not choose.</summary>
    private void HoldForSpeaker(string why)
    {
        AirHold();
        if (_playback.State == PlaybackState.Playing)
            _playback.Pause();
        else if (_playback.Opening)
            _playback.Stop(); // Pause does nothing yet, and the song would start on the next speaker
        else
            return;
        SayInList(why);
    }

    private void MoveToSpeaker(string? id)
    {
        RememberSpeaker();
        _speaker = id;
        NAudioPlayer.DefaultDevice = id;
        _air?.UseDevice(id);
        var volume = (float)VolumeSlider.Value;
        var restore = id is not null && App.Settings.Speakers.TryGetValue(id, out var saved) ? saved : null;
#if DEBUG
        // a muted test copy stays muted
        if (Environment.GetEnvironmentVariable("DISCUS_VOLUME") is { Length: > 0 })
            restore = null;
#endif
        if (restore is not null)
        {
            volume = (float)restore.Volume;
            App.Settings.EqEnabled = restore.EqEnabled;
            App.Settings.EqGains = restore.EqGains?.ToArray();
            _player.SetEqualizer(restore.EqEnabled, restore.EqGains);
        }
        try
        {
            _player.UseDevice(id, volume);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException
                                       or NAudio.MmException or ArgumentException)
        {
            HoldForSpeaker($"Paused: that speaker could not be opened ({ex.Message.TrimEnd('.')}).");
        }
        VolumeSlider.Value = volume;
    }

    private void RememberSpeaker()
    {
        if (_speaker is not null)
            App.Settings.Speakers[_speaker] = new SpeakerSound(VolumeSlider.Value, App.Settings.EqEnabled, App.Settings.EqGains?.ToArray());
    }

    private void SpeakerButton_Click(object sender, RoutedEventArgs e)
    {
        var outputs = ListOutputs();
        var present = outputs?.Present ?? [];
        var chosen = App.Settings.OutputDevice;
        var main = present.FirstOrDefault(o => o.Id == outputs?.Default)?.Name;
        var items = new List<(string Text, Action Run)>
        {
            (Ticked(present.All(o => o.Id != chosen), main is null ? "Windows default" : $"Windows default ({main})"), () => ChooseSpeaker(null)),
        };
        foreach (var output in present)
            items.Add((Ticked(output.Id == chosen, output.Name), () => ChooseSpeaker(output.Id)));
        AddRooms(items);
        items.Add((Ticked(false, "Bluetooth settings"), () =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
            }
            catch (Win32Exception ex)
            {
                SayInList($"Could not open Bluetooth settings: {ex.Message}");
            }
        }));
        ShowMenu(SpeakerButton, items);
    }

    private void ChooseSpeaker(string? id)
    {
        App.Settings.OutputDevice = id;
        RefreshSpeaker();
        if (App.SaveSettings() is { } error)
            SayInList(error);
    }

    private sealed class DeviceWatcher(Action changed) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => changed();
        public void OnDeviceAdded(string pwstrDeviceId) => changed();
        public void OnDeviceRemoved(string deviceId) => changed();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia)
                changed();
        }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
