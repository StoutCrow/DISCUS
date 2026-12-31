# Discus

Discus for Android phones (Android 8 or newer). It plays from Navidrome or another server that speaks OpenSubsonic,
and from the phone's own files. Simple and Complex mode, the visualizer styles, the accents and the labels are the
same as in every other Discus app; see [the main README](../README.md).

## What it does

- **Player:** Simple or Complex, the waveform, the cover as a frame, a glow or a spinning disc, the visualizer behind
  it or on the full screen, the Analog machines with their own finish and record colour, lyrics word by word in the
  size, font and place you like, star ratings, equalizer, speed, sleep timer, crossfade, and Sing and practice.
- **Library:** songs, albums, artists, genres and playlists, downloads that keep themselves up to date, Auto DJ,
  mixes, mixtapes, music videos, podcasts, Year in music.
- **Discs and shelves:** the discs you own and want, movies, games, books and more, loans and prices, and a diary of
  concerts, shared with Disctop through a synced folder. Barcodes are scanned with the camera.
- **With the other apps:** remote control and speaker for the PC, rooms, and the queue of another device.
- **Outside the app:** widgets, quick settings tiles, buttons on the lock screen and Android Auto.

Song info, transitions, smart playlists and remixes are made in Disctop; the phone plays what is made there.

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
