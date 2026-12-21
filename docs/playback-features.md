# Playback features

- **Synced lyrics** (Player menu, Lyrics). Sources in order: OpenSubsonic `getLyricsBySongId`, legacy
  `getLyrics`, a sibling `.lrc` file, embedded USLT/SYLT (MP3) or Vorbis `LYRICS` tags. Server sources
  are skipped for local-only songs and when offline. The current line is bold and centred; tapping a
  line seeks. Unsynced lyrics scroll as plain text. Simple mode updates at most four times a second.
- **Gapless**: ExoPlayer's gapless playback with a 10 second preload of the next song.
- **Crossfade** (Settings, 0 to 12 seconds, default off): the end of a song fades out and the next fades
  in, each over half the setting. This is a fade dip, not an overlap. Never applied between songs of
  the same album.
- **ReplayGain**: see `replayGain.md`.
- **Sleep timer** (Player menu): 15, 30, 45 or 60 minutes, or end of the current song. The last 10
  seconds fade out, then playback pauses. The countdown shows under the song info.
- **Playlists**: server playlists as before, plus `.m3u`/`.m3u8` files found on the SD card, shown
  read-only with "Local" after the name. Songs in a server playlist can be removed from the song menu.
- **Scrobbling**: now-playing at start, submission after half the song or four minutes. Local-only
  songs are never scrobbled. Failed submissions are queued (up to 500) and retried.
- **Radio**: "Start radio" on a song, artist or the player; "Shuffle all" on the library. Uses
  `getSimilarSongs2` and `getTopSongs` when a server is reachable, mixes in local songs and fills with
  random songs; works with local songs alone.
