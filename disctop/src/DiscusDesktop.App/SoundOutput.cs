using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>An open sound output and the way to set this app's volume on it.</summary>
public sealed record SoundOutput(IWavePlayer Player, Action<float> SetVolume)
{
    /// <summary>Opens the output with this Windows id. It stays on that output: when it goes, the sound stops instead of
    /// moving to another one. Null is for a PC whose outputs cannot be listed.</summary>
    public static SoundOutput Open(string? id, int latencyMs = 0)
    {
        if (id is null)
        {
            var wave = latencyMs > 0 ? new WaveOutEvent { DesiredLatency = latencyMs } : new WaveOutEvent();
            return new(wave, v => wave.Volume = v);
        }
        using var devices = new MMDeviceEnumerator();
        var device = devices.GetDevice(id);
        var player = new WasapiOut(device, AudioClientShareMode.Shared, true, latencyMs > 0 ? latencyMs : 200);
        // the app's own volume in Windows, as before; WasapiOut.Volume would turn the whole speaker up or down
        return new(player, v => device.AudioSessionManager.SimpleAudioVolume.Volume = v);
    }
}
