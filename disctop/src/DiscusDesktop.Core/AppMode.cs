using System.Text.Json;

namespace DiscusDesktop.Core;

public enum AppMode
{
    Simple,
    Complex,
}

public enum HoverHintsMode
{
    Smart,
    Minimal,
    Off,
}

public static class HoverHintsPolicy
{
    private static readonly HashSet<string> ObviousControls = new(StringComparer.Ordinal)
    {
        "PlayButton",
        "PrevButton",
        "NextButton",
        "HomeButton",
        "LibraryNav",
        "PlaylistsTab",
        "VolumeSlider",
        "AlbumPlayButton",
        "QueueTab",
        "StopButton",
    };

    public static int InitialShowDelayMs(HoverHintsMode mode) => mode switch
    {
        HoverHintsMode.Smart => MotionTimings.SmartHoverInitialDelayMs,
        HoverHintsMode.Minimal => MotionTimings.MinimalHoverInitialDelayMs,
        _ => 0,
    };

    public static bool IsToolTipEnabled(HoverHintsMode mode, string? elementName) => mode switch
    {
        HoverHintsMode.Off => false,
        HoverHintsMode.Smart or HoverHintsMode.Minimal => string.IsNullOrEmpty(elementName) || !ObviousControls.Contains(elementName),
        _ => true,
    };
}

/// <summary>What Complex draws behind the player, over its soft glows.</summary>
public enum VisualizerPreset
{
    LcdPixels,
    Particles,
    UnknownPleasures,
    ColourField,
    Plasma,
    Warp,
    OrbitalGrooves,
    Grooves,
    Landscape,
    Ink,
    Aurora,
    Ripples,
    Bars,
    MilkDrop,
}

/// <summary>How much Complex moves with the sound, as in every Discus app.</summary>
public enum Reactivity
{
    Calm,
    Balanced,
    Vivid,
}

/// <summary>What Complex makes of the cover, as in every Discus app.</summary>
public enum CoverStyle
{
    Framed,
    Glow,
    Disc,
}

/// <summary>Everything the UI needs to vary by mode; the one place that says what Simple and Complex mean.
/// Simple is the whole ordinary player: artwork, thumbnails, the cover's colour on the play button and progress, one-shot fades.
/// Complex is Simple plus live visuals that react to the audio and redraw every frame (see <see cref="Effects"/>), which cost
/// noticeably more CPU, GPU and battery.</summary>
public sealed record ModeProfile(
    AppMode Mode,
    int CoverPixels,
    int ThumbPixels,
    bool Animations,
    bool CoverColour,
    bool Effects,
    TimeSpan ProgressInterval,
    TimeSpan LyricsInterval)
{
    public static ModeProfile For(AppMode mode) => new(
        mode, CoverPixels: 360, ThumbPixels: 96, Animations: true, CoverColour: mode == AppMode.Complex, Effects: mode == AppMode.Complex,
        TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(100));
}

/// <summary>Persisted settings (JSON); a missing or broken file gives the defaults (Simple).</summary>
public sealed class AppSettings
{
    public AppMode Mode { get; set; } = AppMode.Simple;
    /// <summary>The feature tour was finished or skipped, so it does not open by itself again.</summary>
    public bool TourSeen { get; set; }
    /// <summary>The disc shelf shows price stickers, and ring wear on sleeves played often.</summary>
    public bool ShelfStickers { get; set; }
    public bool WornSleeves { get; set; }

    /// <summary>The remembered server address and user name (the password lives in Windows Credential Manager); null after Sign out.</summary>
    public string? ServerUrl { get; set; }
    public string? Username { get; set; }

    /// <summary>The other server playlists were last synced with (its password is in Credential Manager too).</summary>
    public string? SyncServerUrl { get; set; }
    public string? SyncUsername { get; set; }
    /// <summary>The id of the person's own Spotify app (not a secret; the sign-in token is in Credential Manager).</summary>
    public string? SpotifyClientId { get; set; }
    /// <summary>The names of the Steam games go in the synced folder for the phone. The key and the Steam ID are in Credential Manager.</summary>
    public bool ShareSteamGames { get; set; } = true;

    /// <summary>Crossfade length in seconds, 0 (off) to 12.</summary>
    public int CrossfadeSeconds { get; set; }
    /// <summary>Quiet and loud songs play at a similar level (tags, the server's values or Disctop's own measure).</summary>
    public bool EvenVolume { get; set; } = true;
    public bool EqEnabled { get; set; }
    /// <summary>Ten band gains in dB (see <see cref="EqPresets.Bands"/>); null or the wrong length means flat.</summary>
    public double[]? EqGains { get; set; }
    /// <summary>Presets the person saved, for their own headphones or speakers: name to ten gains.</summary>
    public Dictionary<string, double[]> EqSaved { get; set; } = [];
    /// <summary>The sound output picked in the player; null follows the Windows default.</summary>
    public string? OutputDevice { get; set; }
    /// <summary>Volume and equalizer by sound output id.</summary>
    public Dictionary<string, SpeakerSound> Speakers { get; set; } = [];
    /// <summary>Playing in several rooms: how much later (ms) each device, and each sound output of this PC, was set to play.</summary>
    public Dictionary<string, int> RoomTrims { get; set; } = [];
    public bool Scrobble { get; set; } = true;
    public RepeatMode Repeat { get; set; }
    public bool Shuffle { get; set; }
    /// <summary>A song that is on the server and on this PC plays from this PC.</summary>
    public bool PlayLocalFirst { get; set; } = true;
    public AlbumOrder AlbumOrder { get; set; }
    public SongOrder SongOrder { get; set; }
    /// <summary>Songs whose version was picked by hand (server song id; true is the copy on this PC).</summary>
    public Dictionary<string, bool> VersionChoices { get; set; } = [];

    /// <summary>Pairs the user said are different songs (LibraryService.SplitKey).</summary>
    public List<string> SplitSongs { get; set; } = [];
    /// <summary>Searches that led to something, newest first.</summary>
    public List<string> RecentSearches { get; set; } = [];

    /// <summary>The "changed" time of the last queue from another device that was answered, so it is not offered again.</summary>
    public string? HandoffSeen { get; set; }
    /// <summary>A paired phone on the same network may send music here, and be sent it. Off until turned on.</summary>
    public bool FlickEnabled { get; set; }
    /// <summary>A paired phone may see and control what plays here. Off until turned on, and nothing without <see cref="FlickEnabled"/>.</summary>
    public bool RemoteEnabled { get; set; }
    /// <summary>Networks Windows marks public on which the person has allowed the phone, by Windows' network id.</summary>
    public List<Guid> FlickSharedNetworks { get; set; } = [];

    /// <summary>Complex mode: whether the visualizer draws, which preset, and whether presets change by themselves.</summary>
    public bool VisualizerOn { get; set; } = true;
    public VisualizerPreset Visualizer { get; set; } = VisualizerPreset.Grooves;
    public bool VisualizerAutoCycle { get; set; }
    public Reactivity Reactivity { get; set; } = Reactivity.Balanced;
    public CoverStyle CoverStyle { get; set; } = CoverStyle.Disc;
    /// <summary>The full-screen visualizer shown last (see <see cref="Core.ScreenVisual"/>).</summary>
    public string ScreenVisual { get; set; } = "Grooves";

    /// <summary>The app icon's colour; null is copper.</summary>
    public string? IconColor { get; set; }

    /// <summary>Chosen on the Customize page (see <see cref="Customise"/>). A null accent follows the cover.</summary>
    public string? AccentColor { get; set; }
    public string DeckFinish { get; set; } = "walnut";
    public string RecordColour { get; set; } = "black";
    /// <summary>Sidebar buttons (by their names) and library tabs (by their tags) that are not shown.</summary>
    public List<string> HiddenSidebar { get; set; } = [];
    public List<string> HiddenTabs { get; set; } = [];

    /// <summary>Sidebar groups left unfolded.</summary>
    public List<string> OpenGroups { get; set; } = ["Listening"];
    /// <summary>Albums as a text list instead of covers.</summary>
    public bool AlbumsAsList { get; set; }

    /// <summary>Whether the now-playing and queue column shows beside the library. Pages start without it, so a shelf has
    /// the room, and the bar's Queue button opens it there too.</summary>
    public bool QueuePaneOpen { get; set; } = true;
    /// <summary>Albums as records, CDs and tapes on a shelf.</summary>
    public bool AlbumsAsDiscs { get; set; }

    /// <summary>Complex mode without blur, glow shadows or visualizer, for a weak or troubled graphics chip.</summary>
    public bool ReducedEffects { get; set; }

    /// <summary>Clicks, crackle and tape noises when handling a case.</summary>
    public bool CaseSounds { get; set; } = true;

    /// <summary>Tracking lines and static as a film on tape starts.</summary>
    public bool TapeStatic { get; set; } = true;

    /// <summary>The shelves dim in the evening.</summary>
    public bool EveningShelves { get; set; } = true;

    /// <summary>The Lyrics page.</summary>
    public LyricSettings Lyrics { get; set; } = new();

    /// <summary>The local music folder scanned last; read again in the background at each start.</summary>
    public string? MusicFolder { get; set; }
    /// <summary>Where the audiobooks are; the Books shelf shows them.</summary>
    public string? AudiobookFolder { get; set; }
    /// <summary>Settings of add-ons and of other versions of the app: kept in the file as they are.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement> Other { get; set; } = [];

    /// <summary>Artist pages may ask MusicBrainz, Wikipedia and ListenBrainz about the artist. Off until turned on.</summary>
    public bool ArtistLookup { get; set; }

    /// <summary>An album page looks its liner notes up on MusicBrainz, the Cover Art Archive and Wikipedia.</summary>
    public bool LinerNotes { get; set; } = true;

    /// <summary>The synced folder the listening history is shared with the phone through; none when not set.</summary>
    public string? HistoryFolder { get; set; }
    /// <summary>Where backups go when there is no shared folder; null until one was picked.</summary>
    public string? BackupFolder { get; set; }
    public long OfflineLimitMb { get; set; } = OfflineCache.DefaultLimitMb;

    /// <summary>A song without word-timed lyrics is looked up on free lyric sites (title, artist, album and length are sent).
    /// Off until somebody turns it on: the sites are not ours.</summary>
    public bool OnlineLyrics { get; set; }

    /// <summary>The slow run over the whole library is paused.</summary>
    public bool LyricsRunPaused { get; set; }
    /// <summary>Similar songs follow when the queue runs out.</summary>
    public bool KeepPlaying { get; set; } = true;
    /// <summary>The player looks like the machine in StandbyLook instead of showing the cover.</summary>
    public bool AnalogMode { get; set; } = true;
    /// <summary>How hover tooltips behave on the main chrome (Smart, Minimal, Off).</summary>
    public HoverHintsMode HoverHints { get; set; } = HoverHintsMode.Smart;
    /// <summary>Automatically switch the analog deck style to match each song's release era (Vinyl, Cassette, or CD).</summary>
    public bool EraDependentAnalog { get; set; }
    /// <summary>Artist's intent playback mode: prefers original/earliest release master, uses album-level loudness, and preserves original album track order.</summary>
    public bool ArtistIntentMode { get; set; }
    /// <summary>Looks for newer builds in the DISCUS releases on GitHub and installs them at the next start. Off until turned on in Settings, Updates.</summary>
    public bool AutoUpdateFromGitHub { get; set; }
    /// <summary>Minutes without a key or the mouse before the player goes full screen, while music plays; 0 is never.</summary>
    public int StandbyMinutes { get; set; } = 3;
    /// <summary>How far the wheel and touchpad move a page, in percent of Normal.</summary>
    public int ScrollSpeed { get; set; } = 100;
    /// <summary>The machine of Analog mode: vinyl, cd or cassette, as on the phone. Kept while it is off.</summary>
    public string StandbyLook { get; set; } = "vinyl";
    /// <summary>What full screen shows beside the song.</summary>
    public bool StandbyClock { get; set; } = true;
    public bool ScreenDetails { get; set; } = true;
    public bool ScreenLyrics { get; set; } = true;
    public bool ScreenQuality { get; set; } = true;
    public bool ScreenNext { get; set; } = true;

    /// <summary>Where the mini player was left; null until it has been moved or closed once.</summary>
    public double? MiniLeft { get; set; }
    public double? MiniTop { get; set; }

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiscusDesktop", "settings.json");

    public static AppSettings Load(string path)
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
            if (s is not null && Enum.IsDefined(s.Mode))
            {
                s.CrossfadeSeconds = Math.Clamp(s.CrossfadeSeconds, 0, CrossfadePlan.MaxSeconds);
                if (!Enum.IsDefined(s.Visualizer))
                    s.Visualizer = VisualizerPreset.Grooves;
                if (!Enum.IsDefined(s.Reactivity))
                    s.Reactivity = Reactivity.Balanced;
                if (!Enum.IsDefined(s.CoverStyle))
                    s.CoverStyle = CoverStyle.Disc;
                if (!Enum.IsDefined(s.HoverHints))
                    s.HoverHints = HoverHintsMode.Smart;
                if (s.EqGains is { Length: not 10 })
                    s.EqGains = null;
                s.EqGains = s.EqGains?.Select(g => Math.Clamp(double.IsFinite(g) ? g : 0, -EqPresets.MaxDb, EqPresets.MaxDb)).ToArray();
                s.EqSaved = (s.EqSaved ?? []).Where(p => p.Value is { Length: 10 })
                    .ToDictionary(p => p.Key, p => p.Value.Select(g => Math.Clamp(double.IsFinite(g) ? g : 0, -EqPresets.MaxDb, EqPresets.MaxDb)).ToArray());
                s.Speakers = (s.Speakers ?? []).Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value with
                {
                    Volume = double.IsFinite(p.Value.Volume) ? Math.Clamp(p.Value.Volume, 0, 1) : 0.8,
                    EqGains = p.Value.EqGains is { Length: 10 } g
                        ? g.Select(v => Math.Clamp(double.IsFinite(v) ? v : 0, -EqPresets.MaxDb, EqPresets.MaxDb)).ToArray() : null,
                });
                s.RoomTrims = (s.RoomTrims ?? []).ToDictionary(p => p.Key, p => Math.Clamp(p.Value, -Flick.Rooms.MaxTrimMs, Flick.Rooms.MaxTrimMs));
                s.Lyrics = (s.Lyrics ?? new()).Checked();
                s.HiddenSidebar ??= [];
                s.HiddenTabs ??= [];
                s.OpenGroups ??= [];
                if (s.OfflineLimitMb < 0)
                    s.OfflineLimitMb = OfflineCache.DefaultLimitMb;
                return s;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new AppSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true); // never a half-written settings file
    }
}

public static class CoverColour
{
    /// <summary>WCAG relative luminance of an sRGB colour.</summary>
    public static double Luminance((byte R, byte G, byte B) c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    public static double Contrast((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static byte Lift(byte v) => (byte)Math.Min(255, v + (255 - v) * 0.1 + 1);

    /// <summary>Lightens <paramref name="c"/> toward white until it has at least 4.5:1 against every colour in <paramref name="against"/>
    /// (a dark theme's surface and the text on the accent).</summary>
    public static (byte R, byte G, byte B) LightenForDark((byte R, byte G, byte B) c, params (byte R, byte G, byte B)[] against)
    {
        for (var i = 0; i < 40 && against.Any(bg => Contrast(c, bg) < 4.5); i++)
            c = (Lift(c.R), Lift(c.G), Lift(c.B));
        return c;
    }

    /// <summary>The lowest any channel of a Complex light backdrop colour may be. A floor per channel holds for every mixture
    /// of such colours too (overlapping glows, gradients), so the grey text keeps 4.5:1 wherever it falls.</summary>
    public const byte LightBackdropFloor = 158;

    /// <summary>Squeezes each channel into <see cref="LightBackdropFloor"/>..255: the hue stays, the colour turns pastel.</summary>
    public static (byte R, byte G, byte B) LightenForLightBackdrop((byte R, byte G, byte B) c)
    {
        static byte Up(byte v) => (byte)(LightBackdropFloor + v * (255 - LightBackdropFloor) / 255);
        return (Up(c.R), Up(c.G), Up(c.B));
    }
    /// <summary>Average colour of 32-bit BGRA pixels, scaled so white text stays readable on it; null for no pixels.</summary>
    public static (byte R, byte G, byte B)? Accent(ReadOnlySpan<byte> bgra)
    {
        long r = 0, g = 0, b = 0, n = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 32)
                continue;
            b += bgra[i];
            g += bgra[i + 1];
            r += bgra[i + 2];
            n++;
        }
        if (n == 0)
            return null;

        double rr = r / (double)n, gg = g / (double)n, bb = b / (double)n;
        var y = 0.2126 * rr + 0.7152 * gg + 0.0722 * bb;
        if (y > 110)
        {
            var k = 110 / y;
            rr *= k; gg *= k; bb *= k;
        }
        else if (y < 40)
        {
            var t = (40 - y) / 40; // blend toward mid-dark grey
            rr += (60 - rr) * t; gg += (60 - gg) * t; bb += (60 - bb) * t;
        }
        return ((byte)rr, (byte)gg, (byte)bb);
    }
}
