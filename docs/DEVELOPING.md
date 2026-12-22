# Developing Discus

- [Set up and build](#set-up-and-build)
- [Check your change](#check-your-change)
- [Layout](#layout)
- [How the Discus parts work](#how-the-discus-parts-work)
- [Where data is kept](#where-data-is-kept)
- [Test against a server](#test-against-a-server)
- [Measure performance](#measure-performance)
- [Working with Ultrasonic's code](#working-with-ultrasonics-code)
- [Known gaps](#known-gaps)

## Set up and build

JDK 21 and the Android SDK with platform 37. The app runs on API 26 and later. Gradle comes with the wrapper; on Windows use `gradlew.bat` in place of `./gradlew`.

| Command | Result |
|---|---|
| `./gradlew assembleDebug` | A debug app, ID `org.moire.discus.debug`. It installs beside a release build |
| `./gradlew assembleRelease` | A shrunken, unsigned release APK |
| `./gradlew -Pperf :ultrasonic:assemblePerf` | The release code signed with the debug key, for measuring speed. It installs over the debug app and keeps its data |

There is no signing set up for Discus releases. `ultrasonic-keystore.enc` is Ultrasonic's encrypted key and is no use here.

## Check your change

Run these in order. The first one reformats files in place.

```sh
./gradlew -Pqc ktlintFormat
./gradlew ciTest testDebugUnitTest
./gradlew -Pqc detekt
```

- `ciTest` covers `core/subsonic-api`, and `testDebugUnitTest` covers `core/domain` and the app.
- `-Pqc` switches the quality tools on. Without it, their tasks don't exist.
- `./gradlew :ultrasonic:lintRelease` runs Android Lint, which treats warnings as errors.

All tests run on your computer. There are none that need a phone.

## Layout

| Path | What is there |
|---|---|
| `core/domain` | Plain data classes: track, album, playlist and so on |
| `core/subsonic-api` | The Subsonic and OpenSubsonic client |
| `ultrasonic` | The app |
| `ultrasonic/schemas` | A record of each Room database version. Commit a new one with every schema change |
| `dev` | PowerShell scripts for testing and measuring |

Inside the app, under `org.moire.ultrasonic`:

| Package | What is there |
|---|---|
| `service` | Player, downloads, server access, scrobbling, radio, sleep timer |
| `data` | Databases, the SD card catalog, the merged library |
| `data.overlay`, `sync` | Your ratings, stars and playlists, and how they reach servers |
| `playlist` | Reading, writing, matching and merging playlists |
| `lyrics`, `tags` | Lyrics sources, tag reading |
| `fragment`, `model`, `adapters`, `view` | Screens |
| `util` | Settings, modes, power profiles, the SD card scanner |

## How the Discus parts work

**Merged library.** `SdCardLibraryScanner` reads the card through Android's MediaStore each time the Library home opens. `UnifiedLibraryRepository` adds those songs to server lists. The server's copy wins when artist, album and title match.

**Modes and power.** `UiMode` holds everything that differs between Simple and Complex. `PowerProfile` holds caps that can only make the app cheaper. Read the result from `PowerProfiles.ui()`, and don't ask which mode is on.

**Background work.** Anything that runs by itself needs a `FeatureId` and a rule in `PowerProfile.kt`, and must ask `PowerGate` before it starts. Leaving out the rule is a compile error.

**Ratings and stars.** A change is written to the overlay database first, then queued once per server that should hear about it. The queue (`Outbox`) also carries playlist edits and plays. Syncing compares three values: last agreed, this device and the server.

**Song identity.** `TrackKeyResolver` recognises one song across servers and files, by its known link, then its MusicBrainz ID, then its tags and length. A song's key never changes once given.

**Lyrics.** `LyricsLoader` tries each source in turn. The order is in [Playback features](playback-features.md).

## Where data is kept

| Store | Holds | Backed up |
|---|---|---|
| `discus-overlay` | Ratings, stars, play counts, waiting changes, device playlists | Yes |
| One database per server | Copied artists, albums, songs and playlists | Yes |
| `sd-card-library` | The last scan of the card. Safe to lose | No |
| `ultrasonic-database` | The server list, with encrypted passwords | No |
| Preferences | Settings | Yes |

Never put anything a user made into `sd-card-library`: it can be rebuilt from scratch at any time.

## Test against a server

```powershell
$env:DISCUS_TEST_PASS = '...'
./dev/test-server.ps1 -Url https://host/music -User name
```

This checks the login once, installs the debug APK if a phone is connected, and prints a checklist. Add `-NoInstall` to skip the install. The password is never saved or printed.

Without a server, use the mock one in the DiscusDesktop repository.

## Measure performance

`dev/bench.ps1` measures start-up, memory and scrolling on a phone connected by USB. `dev/bench-jank-mem-all.ps1` repeats the scrolling test in both modes. Pass your own phone with `-Serial`, because the default is one particular phone.

Results from 2026-12-20 are in [Benchmarks](ANDROID-PERF.md).

## Working with Ultrasonic's code

- The package is still `org.moire.ultrasonic`, which keeps upstream changes easier to bring in. Only the app ID and the name people see are different.
- The fork starts at commit `c56bb07`, on top of Ultrasonic's `develop` branch of 2026-11-23.
- Keep the GPL and copyright header on every file.
- Take ideas from other apps, never their code or artwork, and record the idea in [NOTICE](../NOTICE.md).

## Known gaps

| Gap | Where |
|---|---|
| **About** links to Ultrasonic's website and bug tracker | `about.webpage.url` and `about.report.url` in `strings.xml` |
| The CI file, issue templates and Renovate settings are Ultrasonic's and are for GitLab, so nothing runs on GitHub | `.gitlab-ci.yml`, `.gitlab/` |
| Store texts and pictures still describe Ultrasonic | `fastlane/` |
| The version is still Ultrasonic's 4.9.0 | `ultrasonic/build.gradle` |
| The wrapper uses Gradle 9.9.2 but the version list says 9.7.0, so `./gradlew wrapper` would step it back | `gradle/libs.versions.toml` |
| The bench scripts have one phone's serial number as their default | `dev/` |
