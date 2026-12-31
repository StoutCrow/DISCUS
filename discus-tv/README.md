# Discus TV

Discus for Android TV and Google TV: its own screens, made for a remote. It plays from Navidrome or another
server that speaks OpenSubsonic. Simple and Complex mode, the visualizer styles, the accents and the labels are
the same as in every other Discus app; see [the main README](../README.md).

## What it does

- **Home:** played and added lately, the mixes, **Auto DJ** (energy and length), **Spin tonight** (any album off
  the shelf), **Year in music** and **podcasts**.
- **Library:** songs, albums, artists, genres, favorites and downloads. Albums as covers, a list, or discs with
  their fronts or spines. An artist's page has their top songs, albums and similar artists, and who they are when
  looking artists up online is turned on.
- **Player:** Simple or Complex, the waveform, lyrics (size, font, side, how many lines, timing), the queue with
  move and remove, star ratings, sleep timer, speed, **Sing and practice** (vocals down, another key, one line
  over and over), full screen with a clock, the Analog machines and the full-screen visualizer.
- **Playlists:** make, rename, arrange and delete. Smart playlists are made in Disctop.
- **With the other apps:** play along in a room, be a speaker for the PC, and carry on with the queue of
  another device.

## With the remote

OK picks. Holding OK, or the Menu key, shows what else can be done with a song, album or playlist. Left and right on
the bar move through the song. In the visualizer, left and right change the style.

## Not here yet

The shelves for movies, games, books and devices are empty until the TV can read the shared folder, and so are the
wish list, loans and the diary. Mixtapes, music videos and sending music to the PC are only in the phone app and
Disctop.

## Build

```powershell
.\gradlew.bat :ultrasonic:assembleDebug        # the APK is in ultrasonic\build\outputs\apk\debug
.\gradlew.bat -Pqc ktlintFormat                # after changes, then:
.\gradlew.bat ciTest testDebugUnitTest
.\gradlew.bat -Pqc detekt
```

## Where it comes from

A fork of [Ultrasonic](https://gitlab.com/ultrasonic/ultrasonic), a music client for the
[OpenSubsonic API](https://opensubsonic.netlify.app), which is why the code is still under
`org.moire.ultrasonic`. See [NOTICE.md](NOTICE.md). GNU General Public License version 3: [LICENSE](LICENSE).
