# Notice: sources of ideas and code

Discus is a fork of [Ultrasonic](https://gitlab.com/ultrasonic/ultrasonic) (GPL-3.0), and most of its code is Ultrasonic's.
Their README is kept as [docs/UPSTREAM-README.md](docs/UPSTREAM-README.md). This file records what was borrowed from other projects.

## Code copied from projects other than Ultrasonic

None. The synced lyrics, sleep timer, scrobble queue, crossfade, local playlists and radio features
were written from scratch against the public OpenSubsonic API description.

## Ideas only (no code, icons, names, fonts or assets taken)

| Source | URL | Licence | What the idea was |
| --- | --- | --- | --- |
| Apple Music (closed source) | https://music.apple.com | Proprietary | Lyrics screen: current line emphasised and centred, tap a line to seek. |
| Symfonium (closed source) | https://symfonium.app | Proprietary | Sleep timer choices: fixed minutes or end of the current song, with a visible countdown. |
| foobar2000 (closed source) | https://www.foobar2000.org | Proprietary | Sibling `.lrc` file next to the audio file as a lyrics source. |
| OpenSubsonic API specification | https://opensubsonic.netlify.app | Apache-2.0 | Request and response shapes of `getLyricsBySongId`, `getSimilarSongs2`, `getTopSongs` and the `replayGain` object. |
| LRC format (de facto standard) | n/a | n/a | Timestamp, multiple-timestamp and `[offset:]` tag handling. |

Monochrome, Feishin, Amperfy, Navidrome UI and Finamp were not consulted: nothing in them was needed.
