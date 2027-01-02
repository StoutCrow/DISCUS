# DISCUS

**Music & Physical Media Preservation Suite** — OpenSubsonic / Navidrome & local-library players across **Desktop (Disctop)**, **Android Phone (Discus)**, **Android TV (Discus TV)**, and **Web / iOS Safari PWA (Discus Web)**.

> **Ultrasonic Heritage (GPLv3)** — Built on the 2009 [Ultrasonic](https://gitlab.com/ultrasonic/ultrasonic) Subsonic lineage and licensed under GPLv3.
> **Human Art & Original Masters** — Designed to preserve physical sleeves, multi-page liner notes, extended human credits, and albums in the artist's intended order.
> **AI-Coded (Claude & Gemini), Human-Backed.**

<p align="center">
  <img src="docs/posters/3d/discus-hero-poster.png" alt="DISCUS Hero Poster (3D & Real App Assets)" width="23%" />
  &nbsp;
  <img src="docs/posters/3d/discus-preservation-poster.png" alt="DISCUS Preservation Poster (3D & Real App Assets)" width="23%" />
  &nbsp;
  <img src="docs/posters/3d/discus-analog-decks-poster.png" alt="DISCUS Analog Decks Poster (3D & Real App Assets)" width="23%" />
  &nbsp;
  <img src="docs/posters/3d/discus-orbital-grooves-poster.png" alt="DISCUS Orbital Grooves Poster (3D & Real App Assets)" width="23%" />
</p>

<p align="center">
  <img src="docs/posters/discus-every-screen-poster.png" alt="DISCUS poster: one song in all four apps" width="30%" />
  &nbsp;
  <img src="docs/posters/discus-nine-visualizers-poster.png" alt="DISCUS poster: the nine visualizers" width="30%" />
</p>

<p align="center">
  <img src="docs/posters/discus-type-labels-poster.png" alt="DISCUS poster: type labels" width="30%" />
  &nbsp;
  <img src="docs/posters/discus-lyrics-poster.png" alt="DISCUS poster: synced lyrics" width="30%" />
</p>

<p align="center">
  <img src="docs/posters/discus-orbital-matchbox-poster.png" alt="DISCUS poster: Orbital Grooves as a matchbox" width="30%" />
  &nbsp;
  <img src="docs/posters/discus-type-names-poster.png" alt="DISCUS poster: the type labels in big letters" width="30%" />
  &nbsp;
  <img src="docs/posters/discus-midnight-disc-poster.png" alt="DISCUS poster: a disc at midnight" width="30%" />
</p>

<p align="center"><a href="docs/posters/README.md">See all the posters</a></p>

> *Rendered deterministically (no AI image generation) from DISCUS's own procedural analog hardware art, SVG logo, 3D CSS/Canvas lighting, and copyright-free demo-library screenshots. Concept poster drafts are archived in [`docs/posters/`](docs/posters/), and CC0 3D models with studio-lit promotional annotated renders are in [`docs/3d-assets/`](docs/3d-assets/).*

---

## Trailers (YouTube Showcase)

Pre-rendered 1080p trailers are prepared for YouTube (both **16:9 widescreen** and **9:16 vertical Shorts**):

| Trailer | Format | Duration | Status |
| :--- | :--- | :--- | :--- |
| **DISCUS — Physical Media & Analog Preservation Showcase** (`real_video_16x9.mp4` / `real_video_9x16.mp4`) | 1920×1080 & 1080×1920 | 38s | *Ready for YouTube upload* |
| **DISCUS — Full Feature & Visualizer Tour** (`video_16x9.mp4` / `video_9x16.mp4`) | 1920×1080 & 1080×1920 | 38s | *Ready for YouTube upload* |

See [docs/TRAILERS.md](docs/TRAILERS.md) for YouTube upload titles, descriptions, and metadata. *(Replace these rows with direct YouTube links once published.)*

---

## The Four Platforms

| Folder | App | Platform | Stack |
| :--- | :--- | :--- | :--- |
| [`disctop/`](disctop/) | **Disctop** | Windows Desktop | WPF / .NET 10 (C#) |
| [`discus-phone/`](discus-phone/) | **Discus** | Android Phone | Kotlin / Jetpack & Views (Ultrasonic fork) |
| [`discus-tv/`](discus-tv/) | **Discus TV** | Android TV | Kotlin / 10-foot Leanback & GLSL Shaders |
| [`discus-web/`](discus-web/) | **Discus Web** | Self-hosted Web & iOS Safari PWA | Vanilla HTML / CSS / JS + Nginx / Docker |

> **Optional Add-On:** **Discus Downloader** (OrpheusDL GUI integration for Disctop) lives in a separate private repository (`StoutCrow/Discus-Downloader`).

---

## Screenshots

Real screens of all four apps. The songs, artists and covers are made up for these pictures.

### Disctop (Windows)

| Simple | Complex |
| :---: | :---: |
| ![Disctop's Home in Simple](docs/screenshots/disctop-home-simple.jpg) | ![Disctop's Home in Complex](docs/screenshots/disctop-home-complex.jpg) |
| Home in Simple: still, with a plain seek bar. | Home in Complex. Below, the web app asks for a CD. |

![Disctop's player in Complex](docs/screenshots/disctop-player.jpg)

The player in Complex: a spinning cover, lyrics that light up word by word, and the Grooves visualizer behind them.

### Discus TV (Android TV)

![Discus TV's player](docs/screenshots/tv-player.jpg)

The same song from the sofa: the waveform, the lyrics and every button in reach of the remote.

### Discus (Android) and Discus Web (iPhone and browsers)

| Discus | Discus | Discus Web | Discus Web |
| :---: | :---: | :---: | :---: |
| ![The phone's player](docs/screenshots/phone-player.jpg) | ![Lyrics on the phone](docs/screenshots/phone-lyrics.jpg) | ![The web app's player](docs/screenshots/web-player.jpg) | ![An album in the web app](docs/screenshots/web-album-labels.jpg) |
| The player in Complex. | Lyrics in place of the cover. | The same player in a browser. | Labels for a remaster, a live take and a demo. |

---

## Annotated Screenshots

### Complex Player Mode (Demo Library)
![Complex Player Mode Annotated](docs/screenshots/discus-complex-player-annotated.png)

### Analog Mode — Vinyl Turntable
![Analog Vinyl Turntable Annotated](docs/screenshots/discus-analog-vinyl-annotated.png)

### Analog Mode — CD Player
![Analog CD Player Annotated](docs/screenshots/discus-analog-cd-annotated.png)

### Analog Mode — Cassette Deck
![Analog Cassette Deck Annotated](docs/screenshots/discus-analog-cassette-annotated.png)

### Physical Media Shelves & Wish List
![Physical Media Shelves Annotated](docs/screenshots/discus-shelves-annotated.png)

### Discus TV — 10-Foot Living-Room Player & Remote Speaker
![Discus TV Annotated](docs/screenshots/discus-tv-annotated.png)

---

## Core Capabilities Across DISCUS

### 1. Simple & Complex Modes
Each mode is the same in Disctop, Discus Phone, Discus TV and Discus Web:

- **Simple**: the cover with sharp corners, one accent colour that stays, the current lyric line in bold, short fades. No visualizer and no Analog.
- **Complex**: a cover that can be framed, glowing or a spinning disc, the song's real waveform to seek in, lyrics that light up word by word, colours taken from the cover, the Analog machines and the visualizer.
- **Visualizer styles**, in the same order everywhere: Grooves, Orbital Grooves, Landscape, Ink, Aurora, Ripples, LCD Pixels, Particles, Bars, Off. Reactivity is Calm, Balanced or Vivid, and the style can change by itself every 20 seconds. A new install starts with Grooves and the spinning disc. Disctop also has four styles of its own: Ridges, Colour Field, Plasma and Warp.
- **Accents**: Copper, Red, Amber, Green, Teal, Blue, Ultrasonic 2009, Violet, Rose, and in Complex the cover's own. Light and dark themes.

What differs on purpose: editing (song info, transitions, smart playlists, remixes, lyric timing) is only in Disctop. An iPhone web page cannot have an equalizer or take the vocals out, because reading the sound stops the music when the phone locks.

### 2. Era-Dependent Analog Decks & Tactile Animations
- **Turntable, CD Player, and Cassette Deck** modes with era-appropriate styling, VFD track readouts, animated dual tape reels, and VU meters.
- **Living Shelf & Case Animations**: Discs fly off the shelf to play, 3D jewel cases spin/flip, and discs settle with physical inertia and specular sheen.

### 3. Physical Media Shelves & Preservation Tools
- **Type labels** (all four apps): Songs and albums say what they are: **Album**, **EP**, **Single**, **Live**, **Compilation**, **Soundtrack**, **Remaster**, **Deluxe**, **Remix**, **Demo** and more. A label comes from the file's tag, the words in the name or the length of the release, and is left out when none of them tell. How many of its songs are in the library never decides it. Albums, EPs and Singles can be listed apart.
- **Non-Music Shelves**: Track **Movies & TV**, **Games** (with Steam, local Epic Games, and Xbox Live OpenXBL sync), **Books / Comics / Audiobooks** (with *Not Started / In Progress / Finished* progress), **Board Games**, **Consoles & Tech Hardware**, **Trading Cards**, and custom collections.
- **Hands-on cases** (Disctop): 3D records, CDs, tapes and game cases with booklets, side B and a pencil for rewinding.
- **History** (Disctop): when you listened, how the collection grew, and what happened on this day.
- **All-Format Inspection**: Inspect CDs and jewel cases, vinyl slips, cassette decks, game cases, and hardware photos across all four apps.
- **Extended Human Credits & Booklets**: Multi-page liner-notes booklet viewer, clickable credits (only those the files name), **Artist's Intent** mode, edition badges, A/B version/remaster comparison, and exportable **Preservation Manifests** (`.discusbackup`).

### 4. CD Ripping, Burning, Mixing & Audio Tools (Disctop)
- **CD Reading & Burning**: Discus Web can send an album or playlist to Disctop to be burned. Rip audio CDs or burn digital albums/incomplete-album completions onto physical CD-Rs with matching track layout and disc identity.
- **Mixtapes & Remix Studio**: Unified Playlists/Mixtapes, Auto DJ (tempo/key/mood matching), custom track transitions, 4-lane Remix Studio, and audio filters (including retro answering-machine 300–3,400 Hz / 8 kHz Lo-Fi styling).
- **Multi-Room & Remote Control**: Pair Discus Phone and Discus TV over LAN/Tailscale for queue handoff, remote control, and synchronized multi-room speaker playback with per-room latency calibration.

---

## What is new and what is next
See the [changelog](CHANGELOG.md) and the [roadmap](ROADMAP.md).

## Download

[**DISCUS 1.0.0**](https://github.com/StoutCrow/DISCUS/releases/tag/v1.0.0) has two downloads:

- **Disctop for Windows (64-bit)**: needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Unzip it and run `install.ps1`, or start `app\DiscusDesktop.App.exe` without installing.
- **Discus for Android phones (Android 8 or newer)**: open the `.apk` on the phone and allow the install.

The TV and web apps are built from their folders here.

---

## Building & Running

- **Disctop (`disctop/`)**: Requires .NET 10 SDK on Windows. Run `dotnet test` (with `tools/DiscusDesktop.MockServer` on port `5216`) or package with `tools/install/package.ps1`. See [disctop/README.md](disctop/README.md).
- **Discus Phone (`discus-phone/`)** & **Discus TV (`discus-tv/`)**: Standard Android Gradle builds (`./gradlew assembleDebug`).
- **Discus Web (`discus-web/`)**: Zero-build static PWA served under `/discus` alongside Navidrome (`/music`). See [discus-web/README.md](discus-web/README.md).

---

## License

Licensed under the **GNU General Public License v3.0 (GPLv3)** — see [LICENSE](LICENSE).

