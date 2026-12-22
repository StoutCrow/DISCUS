# Discus Android benchmark vs other music apps (Samsung A11)

> A record of one day's measurements. Simple and Complex mode were redrawn on 2026-12-21, after these runs: Simple now shows covers and cover colours too, and Complex caps covers at 1024 px. Treat the numbers as a baseline to repeat, not as today's speed. `ANDROID-BUILD-PLAN.md` is in the `discus-docs` repository.

Measured 2026-12-20 on SM-A115A (A11), Android 12, 720x1560, ~1.8 GB RAM, USB-attached over adb, by `dev/bench.ps1`. Raw numbers: `dev/bench-results.json` (first full run). Protocol: ANDROID-BUILD-PLAN.md section 5. Battery stage: NOT DONE yet (see section 5).

> **Correction (follow-up, section 7):** the tables in sections 2-4 were measured with Discus in **Complex** mode (Settings > Mode read "Complex" when I checked afterwards; the very first screenshot showed row thumbnails, which only Complex draws). The "88% janky" run was not reproduced in 20 later trials. The +61 MB growth is Complex-mode Songs-list behaviour (Simple grows about +17 MB). Read section 7 first.

## 1. Conditions

- Screen on (`svc power stayon true`), auto-brightness off, brightness 100/255, Wi-Fi on, airplane off, Bluetooth off, same for all apps. No SIM-less/volume change made. Notifications not changed (not silenced by me).
- **The phone was on AC power at 100% for every run** (protocol wants 40-90% and unplugged; fine for time/jank/memory, wrong for battery).
- Thermal: `thermalservice` status 0 (none) before and after every app; battery temperature 29.9-30.6 C throughout.
- Before each app: all five apps force-stopped, HOME, 30 s settle. Each app measured in turn, alone. Cold = `am force-stop`, 3 s, HOME, `am start -W` (process cold, file cache warm). Warm = app open, HOME, 3 s, `am start -W` (every one reported LaunchState HOT: process alive, activity not recreated, so "warm" here is the cheapest resume).
- Idle memory: fresh start, 60 s on the launch screen, `dumpsys meminfo` TOTAL PSS / RSS. Also read again after the scroll test.
- Jank: `gfxinfo reset`, 8 rounds, each round = 3 swipes down then 3 back up (250 ms swipes, 400 ms gap, 48 swipes), then `gfxinfo`. Percentiles are frame times in ms (16.6 ms = 60 fps budget on this 60 Hz panel).
- No app was signed in or changed by me. Nothing installed, cleared, or edited.

### Which build of Discus
Installed and measured: `org.moire.discus.debug` 4.9.0 (versionCode 131), lastUpdate 2026-12-20 12:47:42, 5,379,481 bytes, md5 `b7c83206...` = scratchpad **`r3-perf.apk`**, not `final-perf.apk` (md5 02599b94...). It is the perf build (not debuggable: `run-as` refused), unminified per the plan, installed via `cmdline` with `speed-profile`.

### State of each app (what "main screen" meant)
| App | Version | Signed in / content | Screen measured |
|---|---|---|---|
| Discus | 4.9.0 perf (r3) | Local library on device (songs from device + a "Mock Song" server entry) | Songs list (launch screen) |
| Ultrasonic (upstream) | 4.8.0 | No server/library: empty Media Library | Empty list, nothing to scroll |
| Symfonium | 16.0.0 | Configured, Home feed shows albums and cover art (cached or server-fed; I did not look further) | Home feed (vertical scroll with horizontal carousels) |
| Jellyfin | 2.7.3 | Saved server; showed only a spinner and "Use a different server" (server not reachable or still connecting) | Spinner, nothing scrollable (0 frames) |
| YouTube Music | 9.50.51 | Not signed in: sign-in splash | Splash screen; page is mostly static, swipes mostly do nothing |

Symfonium and Jellyfin may contact the user's own servers on launch; I did nothing beyond launching them. Symfonium also restored a paused player queue (I tapped its "..." once and saw the Now Playing page; nothing played).

## 2. Results (medians, min-max in brackets; n=8 starts)

| Metric | Discus (r3 perf) | Ultrasonic 4.8.0 | Symfonium 16 | Jellyfin 2.7.3 | YT Music 9.50 |
|---|---|---|---|---|---|
| Cold start TotalTime ms | **801** [771-829] | 1968 [1910-2096] | 3964 [3895-4010] | 628 [604-974] | 1815 [1716-2485] |
| Warm (HOT) start ms | 102 [96-108] | 122 [114-139] | 135 [129-187] | 93 [89-111] | 143 [112-195] |
| Idle PSS after 60 s, MB | 81.0 | 52.8 | 109.4 | 77.2 | 103.7 |
| Idle RSS after 60 s, MB | 127.6 | 100.9 | 166.0 | 135.5 | 158.9 |
| PSS / RSS after scroll, MB | 141.7 / 194.6 | 59.0 / 111.5 | 117.5 / 179.1 | 87.5 / 145.3 | 115.7 / 174.8 |
| Scroll frames rendered | 2332 | 1844 | 433 | 0 | 734 |
| Janky frames (first full run) | **88.0%** (outlier, see below) | 1.5% | 34.6% | n/a | 3.4% |
| Frame p50 / p90 / p99 ms | 27 / 31 / 34 | 13 / 22 / 26 | 20 / 69 / 125 | n/a | 6 / 12 / 30 |
| APK size on device | 5.4 MB (one APK) | 5.8 MB (base+xhdpi) | 38.7 MB (base+armv7) | 13.6 MB (3 splits) | 70.9 MB (3 splits) |
| Compile state | speed-profile (cmdline) | **extract (not compiled)** | **extract (not compiled)** | speed-profile (adcp) | speed-profile (install-dm) |

Cold WaitTime tracks TotalTime within 4 ms in every case (see JSON). All 8 cold starts of every app reported LaunchState COLD.

### Discus jank: one bad run, two good reruns
The first full run (table) gave 88% janky, p50 27 ms. I could not explain it (no thermal throttling, 15 s idle redraw check showed 0 frames, a 6-swipe check showed 0.6% janky). I reran the same script path for Discus twice (shorter idle, cold/warm runs reduced to 1):

| Run | Frames | Janky | p50 / p90 / p99 ms |
|---|---|---|---|
| Full run (table above) | 2332 | 88.0% | 27 / 31 / 34 |
| Rerun 1 | 2286 | 1.6% | 18 / 19 / 31 |
| Rerun 2 | 2316 | 0.3% | 18 / 19 / 25 |

So Discus's steady state is about 0-2% janky but with a high p50 (18 ms) compared with Ultrasonic (13 ms) and YT Music (6 ms, but that page is nearly static). The 88% run is a real measurement that I cannot explain; treat Discus jank as unproven until it is repeated several times. The reruns used a shorter idle (20 s) and fewer starts first, so they are not strictly the same conditions as the table.

Frame counts are not "work done": Ultrasonic rendered 1844 frames with an empty list, so some frames are the app's own animation, and swipes on non-scrollable screens (Ultrasonic, Jellyfin, YT Music splash) measure nothing about list scrolling. Only Discus (songs list) and Symfonium (Home feed) were genuinely scrolled.

## 3. What is NOT comparable

- Content differs: Discus has a real local library; Ultrasonic and the YT Music splash have nothing; Jellyfin never loaded. Start times for apps with data (Discus, Symfonium) include building a real first screen; Ultrasonic/Jellyfin/YT Music measure an empty or login screen.
- Compile state is the biggest unfair factor. Ultrasonic and Symfonium are at `extract` (no AOT, no profile applied) on this device, as installed on 2026-12-18/19 and never dex-optimised, so their cold starts are pessimistic (Symfonium 3.9 s is mostly that and its own startup). Discus, Jellyfin, YT Music are `speed-profile`. Discus's was forced via cmdline with a profile; a store build gets a cloud profile only after days. Do not compare cold start across compile states as an app-quality number. I did not run `cmd package compile` on the others (that changes the apps; out of scope).
- Discus perf build is unminified and not store-signed, so its APK size (5.4 MB) and start are pessimistic vs a release build; it is already smaller than all others.
- "Warm" is HOT (process alive) for all; it only measures resume cost.
- Memory: each app shows a different screen; Discus loads many covers into a long list, hence the +60 MB after scrolling.
- Single device, single session, one boot, 8 samples; start-time ranges are tight (about +-3%) except Jellyfin/YT Music outliers.
- On AC power at 100%: no battery data.

## 4. Conclusions (only from the numbers above)

- **Cold start:** Discus (0.80 s) beat Ultrasonic (1.97 s), YT Music (1.82 s) and Symfonium (3.96 s) here, but is slower than the Jellyfin spinner screen (0.63 s). The big gap to Ultrasonic is plausibly mostly the compile-state difference, not proof that Discus's code is faster. Fair statement: Discus is at least not slower than the others.
- **Warm start:** about equal. Discus 102 ms vs 93-143 ms for the others.
- **Memory:** Discus idle PSS 81 MB is worse than upstream Ultrasonic's empty screen (53 MB; not comparable since that screen is empty) and similar to Jellyfin; better than Symfonium (109) and YT Music (104). After scrolling Discus grows to 142 MB PSS, the highest of all five (+61 MB, vs +6 to +12 for others). That growth is the clearest negative here and should be investigated (cover-art cache sizing, list holding bitmaps).
- **Scroll jank:** inconclusive. Two of three Discus runs were smooth (0.3-1.6%, p99 25-31 ms); one was terrible (88%). Symfonium's Home feed was worse (34.6%, p99 125 ms) but is image-loading from carousels, a different workload. Discus p50 of 18 ms is slower than Ultrasonic's 13 ms (which had an empty list, so not a fair comparison).
- **APK size:** Discus is smallest (5.4 MB), unminified.
- Nothing here says Discus is worse than upstream Ultrasonic at the same screen with the same data; that comparison needs Ultrasonic pointed at the same library, which needs sign-in and was not allowed.

## 5. Battery: not measured

The phone was charging on AC at 100% over USB, so the charge counter is meaningless; `dumpsys battery unplug` would fake it and was deliberately not used. A wireless address I was given turned out to be the user's Android TV, not the A11; my one `adb connect` to it failed with `unauthorized` and it was disconnected. No wireless address for the phone exists, so battery was skipped. Playback would also need a queue prepared in Discus and Symfonium and the battery at 40-90% (it was 100%).

Still needed: unplug, battery 40-90%, 15-min local-track playback in Discus then Symfonium with `batterystats --reset`, screen off, plus a control run. Not measured; no battery figures claimed.

## 7. Follow-up: jank and memory by mode (same r3-perf build, 2026-12-20, USB, AC power)

Script: `dev/bench-jank-mem.ps1` (driver `dev/bench-jank-mem-all.ps1`), raw: `dev/jm-<mode>-<list>.json`. Per trial: force-stop, launch, open the tab, 30 s settle, meminfo, `gfxinfo reset`, 8 rounds (3 swipes down, 3 up), gfxinfo, meminfo. Mode switched through Settings > Mode; Discus ended in **Simple**.

### 7.1 Scroll jank, 5 independent trials each

| Mode / list | Janky % per trial | Median janky % | p50 / p90 / p99 ms (typical) |
|---|---|---|---|
| Simple / Songs | 0.09, 0.32, 0.04, 0.22, 0.09 | **0.09** | 19 / 19 / 23 |
| Complex / Songs | 0.21, 0.17, 0.26, 0.22, 0.56 | **0.22** | 19 / 20 / 27 |
| Simple / Albums | 5.82, 5.76, 5.47, 5.48, 5.54 | **5.54** | 13-17 / 19-22 / 77 |
| Complex / Albums | 5.57, 5.88, 5.08, 7.73, 5.65 | **5.65** | 13-14 / 19-24 / 77 |

- Songs is smooth in both modes (about 19 ms p50 means the list renders at the panel's pace; p99 under 30 ms).
- **Albums has a consistent ~5.5% janky, p99 77 ms in both modes**: a repeatable cost (the same p99 of 77 ms in all 10 trials looks like a periodic stall, for example grid image decode or layout on the first screen of each pass). It is a real finding, not noise, and worth a Perfetto trace. Albums frames are only about 1240 per run because the grid scrolls fewer frames.
- The earlier **88%** Songs run: not reproduced in 10 Songs trials here nor in the 2 earlier reruns (1.6%, 0.3%). It was the first full run about 10 minutes after the install (12:47 install, speed-profile via cmdline, first start of a fresh package). Likeliest causes are the first-run state after install (profile/JIT warm-up or a library scan running in the background), but I did not capture it, so this is **unproven**. Nothing about mode or compile state explains it: Complex and the same compile state give 0.2% now.

### 7.2 Memory growth (PSS, MB)

| Mode / list | PSS after 30 s settle (5 trials) | PSS after 8 rounds | Growth | Plateau check: PSS after each extra 3 rounds (x5, last trial series) |
|---|---|---|---|---|
| Simple / Songs | 71.6-77.0 | 85.7-93.5 | +13 to +21 | 96, 102, 106, 109, 114 (still creeping up +4/batch) |
| Complex / Songs | 92.8-98.1 | 145.5-163.5 | **+49 to +71** | 168, 168, 168, 160, 168 (**plateaus at ~168**) |
| Simple / Albums | 78.4-80.1 | 88.2-92.9 | +9 to +13 | 92, 93, 93, 93, 93 (plateau) |
| Complex / Albums | 84.4-100.7 | 89.2-97.4 | about 0 | 100, 102, 101, 101, 102 (plateau) |

Category detail for one trial (KB-based `dumpsys meminfo` summary, MB), before -> after 8 rounds:

| | Java heap | Native heap | Graphics | Code | System |
|---|---|---|---|---|---|
| Complex / Songs | 14.6 -> 14.7 | 26.9 -> **49.1** | 31.4 -> **53.2** | 15.1 -> 15.5 | 6.8 -> 10.0 |
| Simple / Songs | 18.6 -> 16.6 | 15.4 -> 18.8 | 18.1 -> 22.1 | 15.0 -> 15.4 | 6.3 -> 9.6 |

Full Complex/Songs after-scroll meminfo: Native 49 MB, Dalvik 13 MB, Gfx dev 47 MB, EGL mtrack 14 MB, Code 15.6 MB, TOTAL PSS 154 MB / RSS 207 MB.

**Diagnosis.** The growth is almost all **Native heap (+22 MB) and Graphics (+22 MB)**; the Java heap is flat (14.6 -> 14.7 MB). That is the signature of decoded cover bitmaps (pixel data lives in native memory since Android 8, plus GPU texture copies as "Gfx dev/EGL mtrack"), not Room cursors (Java heap would grow) and not a leak (it plateaus at about 168 MB in Complex, and Albums plateaus). It grows only on the Songs list in Complex because that mode draws a thumbnail per track row (`rowThumbnails`, `TrackViewHolder` line 140) and decodes without the 512 px ceiling (`maxCoverPx = Int.MAX_VALUE`). Simple draws no row thumbnails and caps decodes at 512 px; its Songs growth (+13-21, still creeping) is small. I could not take a heap dump: `am dumpheap` refuses ("Process not debuggable") and `showmap`/smaps of the app are unreadable to shell, so the split between the Coil memory cache and the GPU copies is inferred from the categories, not measured per object.

**Cache settings in code (read only).** `UApp.newImageLoader`: Coil `MemoryCache` max = `memoryClass / 4`. This device reports `dalvik.vm.heapgrowthlimit` 128m and the manifest has no `largeHeap`, so the cap is about **32 MB**. `CoverArtFetcher`/`ImageLoader.loadCoverArt` decode at the requested size capped by `profile.maxCoverPx` (Int.MAX_VALUE in Complex, 512 in Simple); row thumbnails use `THUMBNAIL_DECODE_DP * density`. No `RGB_565`, no `allowHardware(false)` found, so Coil's defaults apply.

**Fix proposal (not tried; no source edits made).** Expected savings are estimates from the category deltas above, not measurements.
1. Lower the memory cache cap from 25% to about 10% of the heap class (about 12.8 MB on this phone): the Complex Songs plateau is cache-bound (+22 native), so this could save about 15-20 MB PSS at the cost of re-decoding more thumbnails.
2. Give Complex a finite `maxCoverPx` (for example 1024) for full-size art, keeping rows on the small `THUMBNAIL_DECODE_DP` decode: bounds the worst case when a big cover is on screen.
3. Check why Complex row thumbnails also hold a large Graphics copy (+22 MB): if the thumbnails are decoded at more than the on-screen size (about 56 dp), decoding at exactly the view size would save the most (a 56 dp thumbnail is roughly 0.06 MB at 4 bytes/px at 280 dpi, so 100 of them is about 6 MB; a 600 px cover is 1.4 MB each). Verify the actual decode size with a debuggable build and a heap dump before changing it.
Reference: the five other apps grew 6-12 MB in the earlier run; Discus Simple/Albums (+9-13) and Complex/Albums (about 0) are in that range, only Complex/Songs is out of line.

### 7.3 Updated conclusions
- Simple mode is the right default for this device: Songs is smooth (0.09% janky) and memory stays near 90 MB; Complex/Songs costs about +50-70 MB and plateaus near 168 MB, which is heavy on a 1.8 GB phone.
- The earlier verdict "Discus jank inconclusive" is resolved for Songs (smooth in both modes, 0.1-0.2% median). The one 88% run stays unexplained.
- New finding: Albums grid ~5.5% janky with p99 77 ms in both modes; investigate.
- Battery still not measured.

## 6. Phone state left
After the follow-up: Discus r3-perf installed and set back to **Simple** mode (verified in Settings), all apps force-stopped, stay-awake off, brightness manual 13. The Discus mode during sections 2-4 was Complex (see the correction at the top).

