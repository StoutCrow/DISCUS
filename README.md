# Discus

An Android music player for your own library. It plays from a Subsonic or OpenSubsonic server, such as Navidrome, and from music on your phone's SD card, in one merged library.

Discus is a fork of [Ultrasonic](https://gitlab.com/ultrasonic/ultrasonic) and keeps its licence, GPL-3.0. Most of the code is Ultrasonic's. Discus is a separate app and the Ultrasonic team doesn't support it, so please don't send them Discus bugs.

**Status:** version 4.9.0, taken from Ultrasonic's development branch in late 2026 and changed since. There is no store listing or release yet, so you build it yourself.

## What Discus adds

- **Your SD card in the same library.** Server and card songs share the lists, marked Server or Local. A song that is in both shows once.
- **Synced lyrics,** word by word where the source has word times, from the server, an `.lrc` file or the song's tags.
- **Ratings and stars that sync,** on the device first and then with each server you choose. You can preview a sync and undo it.
- **Playlists that travel:** import M3U, M3U8 and PLS files, export M3U8, and link a playlist on the phone to one on the server.
- **An offline copy of the library,** plus albums, playlists and starred songs that stay downloaded.
- **Radio** from a song or artist, **Shuffle all**, a **sleep timer** and a fade between albums.
- **Power profiles** that do less when the battery is low or the phone is hot.
- **Two looks:** Simple, light on the battery, and Complex, with moving colours.
- A Library home you can rearrange, swipes you can change, and a new widget.

Everything Ultrasonic does is still here: several servers, downloads, Android Auto, jukebox, podcasts, bookmarks, shares, chat, ReplayGain and an equalizer.

## Requirements

- Android 8.0 or later. Playing music from the SD card needs Android 10 or later.
- A Subsonic or OpenSubsonic server (API 1.7.0 or higher), or an SD card with music, or both.

Discus installs beside Ultrasonic, because it has its own app ID, `org.moire.discus`.

## Build it

You need JDK 21 and the Android SDK, platform 37.

```sh
./gradlew assembleDebug
```

The APK lands in `ultrasonic/build/outputs/apk/debug/`. Install it with `adb install -r <file>`. [Developing](docs/DEVELOPING.md) covers the rest.

## Documentation

| Page | Read it for |
|---|---|
| [Using Discus](docs/USING.md) | Setup, the library, lyrics, playlists, sync, offline, settings and common problems |
| [Developing](docs/DEVELOPING.md) | Building, checks, code layout, where data is kept, known gaps |
| [All documentation](docs/README.md) | The full list, with what is current and what is a record |

## Related repositories

- **DiscusDesktop:** the Windows player.
- **discus-docs:** the design specs that both apps follow.

## Credits and licence

Discus is free software under the [GNU GPL, version 3](LICENSE). Ultrasonic is the work of the Ultrasonic developers, and their copyright notices stay in the source. Their own README is kept as [UPSTREAM-README](docs/UPSTREAM-README.md). [NOTICE](NOTICE.md) records where new ideas came from.
