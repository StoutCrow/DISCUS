namespace DiscusDesktop.Core;

/// <summary>A sound output Windows has ready now: speakers, headphones, a paired Bluetooth speaker.</summary>
public sealed record AudioOutput(string Id, string Name);

/// <summary>Where sound should go after the outputs changed. <c>Lost</c>: the output in use is gone, so playback pauses.</summary>
public sealed record OutputPlan(string? Id, bool Lost);

public static class AudioOutputs
{
    /// <summary>The chosen output while it is there, else the Windows default.</summary>
    public static OutputPlan Plan(IReadOnlyList<AudioOutput> present, string? defaultId, string? chosen, string? current) => new(
        present.Any(o => o.Id == chosen) ? chosen : defaultId,
        current is not null && present.All(o => o.Id != current));
}

/// <summary>The volume and equalizer last used on one output.</summary>
public sealed record SpeakerSound(double Volume, bool EqEnabled, double[]? EqGains);
