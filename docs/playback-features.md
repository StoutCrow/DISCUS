# Playback features

How the features Discus adds behave, in detail. For everyday use, see [Using Discus](USING.md).

- **Synced lyrics** (Player menu, Lyrics). Sources in order: OpenSubsonic `getLyricsBySongId`, legacy
  `getLyrics`, a sibling `.lrc` file, embedded USLT/SYLT (MP3) or Vorbis `LYRICS` tags. Server sources
  are skipped for local-only songs and when offline. The current line is bold and centred; tapping a
  line seeks. When the source has word times, words light up as they are sung, unless **Highlight words as
  they're sung** is off. Unsynced lyrics scroll as plain text. Simple mode checks the position at most
  four times a second.
- **Gapless**: ExoPlayer's gapless playback with a 10 second preload of the next song.
- **Crossfade** (Settings, **Fade between albums**, 0 to 12 seconds, default off): the end of a song fades out and the next fades
  in, each over half the setting. This is a fade dip, not an overlap. Never applied between songs of
  the same album.
- **ReplayGain**: see [ReplayGain](replayGain.md).
- **Sleep timer** (Player menu): 15, 30, 45 or 60 minutes, or end of the current song. The last 10
  seconds fade out, then playback pauses. The countdown shows under the song info.
- **Playlists**: server playlists, plus `.m3u`/`.m3u8` files found on the SD card, shown read-only with
  "Local" after the name. M3U, M3U8 and PLS files can be imported as playlists on the device, any
  server or device playlist can be exported as M3U8, and a device playlist can be linked to a server one.
  Songs in a server playlist can be removed from the song menu.
- **Scrobbling**: now-playing at start, submission after half the song or four minutes. Local-only
  songs are never scrobbled. Off by default (**Scrobble my plays**). Failed submissions wait in the same
  queue as ratings and playlist edits, with their server and play time, and are retried.
- **Radio**: "Start radio" on a song, artist or the player; "Shuffle all" on the library. Uses
  `getSimilarSongs2` and `getTopSongs` when a server is reachable, mixes in local songs and fills with
  random songs; works with local songs alone.
