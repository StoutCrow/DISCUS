# Disctop

Called Discus Desktop before. The code, exe, install and settings folders keep the name DiscusDesktop, so updates and settings carry on.

WPF (.NET 10) desktop player for Subsonic/OpenSubsonic servers and local folders. Simple and Complex modes, light and dark.

## Modes
- **Simple**: the whole player. Cover art, thumbnails in rows, the cover's colour on the play button and progress, one-shot fades, synced lyrics.
- **Complex**: Simple plus live visuals: the cover is a spinning disc, the seek bar is a waveform (read from local and offline files; streams get a fixed placeholder shape), lyrics fill letter by letter (using enhanced LRC word times when present), and a full player slides up from the bar (the button or the small cover) with lyrics beside the disc, Up next, full screen and hide controls. A visualizer draws behind everything: LCD Pixels, Particles, Ridges, Colour field, Plasma, Warp or Orbital Grooves ([ and ] change preset, \ auto-cycles, Esc backs out). Uses noticeably more CPU/GPU and battery; it keeps moving while the window can be seen, also on a second screen while you work in another app, and pauses while the window is minimised or hidden; the music goes on. Reduced effects (in Settings) turns the visualizer, blur and glow off and keeps the background still (it also stands still while paused). When drawing is too slow during playback the app does this by itself, one step at a time (lyric blur, then glow, then background motion), and brings them back one at a time after 20 seconds of fast drawing. The visualizer is never switched off for that: as the last step it is drawn at half the size and 20 times a second. The disc keeps turning. V opens a full-screen visualizer: Grooves, Orbit, Landscape, Ink, Aurora or Ripples.

## Features
- Queue: shuffle and repeat (queue or one song) beside the play controls. Right-click a queued song to move or remove it (Alt+Up, Alt+Down, Delete) or to save the queue as a playlist. The queue and your place in it come back, stopped, at the next start. A song's menu has Go to album and Go to artist. The Albums tab sorts by name, newest, recently played, most played or random (all but name need the server). A server song's menu rates it 1 to 5, and picks which version plays. Right-click a server album or artist to star it; the album sort has a Starred view. Search shows recent searches and genres before you type. In a server playlist, Alt+Up and Alt+Down move a song, Delete removes it and Ctrl+Z takes that back. The More menu has mixes, and History has your listening, made from what was played on this PC and, when a folder is chosen under Settings, Server and offline, Listening history, on your phone: each device writes its plays to DiscusEdits/history in that synced folder. A song that is both on the server and on this PC plays from this PC (switch in Settings). Right-click an album, artist, genre or playlist to play, shuffle or queue all of it.
- Send to phone and back: turn it on in Settings, Phone, and pair by scanning the QR code with Discus on the phone. While Discus is open on a paired phone on the same home network, drag the cover onto it or press the phone button to carry on there at the same spot; this PC pauses once the phone plays. A queue the phone sends here plays at once, with Undo. It works on private addresses (192.168, 10, 172.16 to 172.31) and shared ones (100.64 to 100.127). A network Windows marks Public is used only after you allow it in Settings, Phone, and then only for devices on the same subnet. Windows Firewall may also need a rule for Disctop there. The connection is encrypted with a certificate the phone checks, and each phone has its own token. Off until turned on.
- Phone as a remote: turn on "Let a paired phone control what plays here" in Settings, Phone, and a paired phone shows what plays on this PC and has play, skip, volume and the queue. It uses the same connection and networks as sending. The phone needs a version of Discus with the remote; what it has to do is in `docs/remote.md`. Off until turned on.
- Play a real disc: right-click a disc you own and choose Play my own record (or CD, tape), then press Start at the first note on your own player. Disctop makes no sound: it shows the lyrics and liner notes, asks you to turn the disc over at the end of a side, and counts what you heard. The rules are in `docs/real-discs.md`.
- Play in several rooms: a paired device that supports it is listed under the speaker button as "Also on ...". Tick it and it plays the same song in step with this PC. Line up the rooms sets by ear how early or late each speaker plays, for Bluetooth speakers and TVs that lag. The device needs a version of Discus that can play along; what it has to do is in `docs/rooms.md`.
- Pick up where you left off: while this PC plays, the queue, song and position are saved on the server. When another client has saved a newer queue there, a bar offers to continue it; nothing is replaced until you press Continue here. Songs that are only on this PC are left out. Shuffle and repeat do not travel.
- Lyrics tab (Ctrl+L): OpenSubsonic `getLyricsBySongId`, `getLyrics`, local `.lrc`, embedded lyrics. Synced lines highlight and centre; click a line to seek.
- Playlists tab: server playlists (create, rename, delete, add/remove) and local M3U/M3U8 files (read-only, "Local").
- Scrobbling: now playing, then submit after 50% or 4 minutes; server tracks only; offline queue.
- Gapless playback, crossfade 0-12 s (not within an album), even volume (ReplayGain tags, the server's values or its own measure), 10-band equalizer with presets, sleep timer. Open Settings (gear icon).
- Shuffle all.
- Labels: each song and album says what it is, such as Album, EP, Single, Live, Compilation, Soundtrack, Remaster, Deluxe, Remix or Demo. See **Labels** below.
- Mixes: the Mix button (Ctrl+Shift+M), or Start a mix on any song, album, artist, genre or playlist, queues songs like it from the server and this PC, without the same song twice. Songs are matched by genre, artist, year, what you have played in the same sitting and the server's similar songs; songs heard today come later. Each queued song says why it was picked. Right-click one for More like this or Less like this (songs you queued yourself stay), and save the queue to keep a mix as a playlist. Nothing about your library or listening is sent anywhere but your own server.
- Offline: keep albums/playlists (More menu); limit in Settings; offline songs play when the server is down.

## Your collection
- **Cases** (Complex): records, CDs, tapes, films and games open in 3D. Drag to turn, scroll to zoom, double-click to open. **Booklet** turns pages, **Flip the record** shows side B, **Rewind with a pencil** winds a tape and plays it, **Wipe the disc** cleans it, and dragging a disc to the bottom of the window plays it.
- **Shelf:** sort by sleeve color, stickers, worn sleeves, only on disc, wall poster, and **Flip through the crate**.
- **History:** listening calendar and clock, most played, shelf growth, what you paid over time, and day by day with "On this day". Year in music has the tour poster and receipt.
- **Keeping it safe:** backups, an insurance list, and **Save a catalogue with pictures** (one web page that needs no app), under **Lent and value**.
- **Settings, Graphics** switches off handling sounds, tape static and evening dimming. Simple mode has none of them.

## Reader, photos and other media
- **Reader:** PDF, EPUB and CBZ, also from a book's right-click menu.
- **Photos:** a folder or your own Immich server (read only; the API key is kept in Windows' credential store). Link photos and videos to songs and concerts.
- **Convert files** and **Screen record** need FFmpeg. **Play on a TV** sends a video, song or photo to a DLNA TV on your network.

## Labels
Shown beside a song's title, on album covers, on the album page and in the player. The rules are in one place, `src/DiscusDesktop.Core/ReleaseLabels.cs`:

1. **The tag.** The release type a tagger wrote in the file (MusicBrainz Picard and beets do), or the server's `releaseTypes`: album, single, EP, live, compilation, soundtrack, remix, demo, mixtape.
2. **The name.** Words in brackets or after a dash: "(2015 Remaster)", "- Radio Edit", "[Deluxe Edition]", "- Single". The name itself is not read, so "Live in the Moment" is not a live recording. "Soundtrack", "Greatest Hits", "Best of", "Unplugged" and a closing "EP" count anywhere in an album's name.
3. **How long the release is.** The file's "track 3 of 12" says how many songs it has: 1 or 2 is a Single, 3 to 6 an EP, 7 or more, or half an hour of music, an Album. How many of its songs are in the library is not used, because one song of an album does not make it a single. For a song on the server, the copy on this PC is asked.

A song shows its release and its version, such as "Album · Remaster". What none of these tell has no label, and "Original" is only for what calls itself that.

## Artist pages
Artists tab, Artist page (also in a song's More menu): a bio, similar artists and the studio albums the library lacks, each with a Get music button that searches for it there. Off until "Look artists up online" is turned on, on the page or in Settings, Get music. It asks MusicBrainz (who the artist is, albums), Wikipedia by way of Wikidata (bio) and ListenBrainz (similar artists), sends only the artist's name and the ids they give back, and needs no key or account. What was found is kept until Disctop closes.

## Find song info
More menu on a local song: looks up synced lyrics (LRCLIB), first release date and contributors (MusicBrainz) and other covers (Cover Art Archive). Only what you tick is saved: lyrics as a `.lrc` beside the song, the rest into the file's tags, with the old file kept under `%APPDATA%\DiscusDesktop\song-info-backups` and an Undo button.

- You can also correct the title, artist and album, or type your own search (useful for a song with no artist tag). These change only when you tick them. Navidrome may treat a renamed song as new and drop its stars and play count (not verified). The release-date tag is never written.
- **Find album info...** looks up every song of an album on this PC. Lyrics, dates and contributors are added only where missing. A chosen cover or a new album name replaces what was there on every ticked song. One Undo reverses the whole save, while the window stays open.
- **Add missing lyrics...** looks through the whole library for songs without synced lyrics, shows what it found, and adds `.lrc` files for the rows you leave ticked. Audio files and existing lyrics are not changed. Its Undo also works only until the window is closed.

## Clean up library
More menu, when a music folder is set. It reads that folder and shows three lists. Folders starting with a dot are skipped. Like the song list, it also skips what Syncthing leaves behind: `.stversions`, temporary files and `.sync-conflict-` copies (those stay on disk).

- **Copies**: the same artist, title, album and length (within 2 seconds), or the exact same file, with the reason shown. Live versions, remixes and remasters do not match when their title or album says so. The same song on two albums matches only when you tick the box for it. Nothing is ticked for you. Ticked files go to the Recycle Bin after a confirmation, one copy of each song always stays, and lyric files are left in place. A synced folder removes the server's copy too, and the server may lose that file's stars, play count and playlist entries.
- **Missing info**: songs without a title, artist, album or cover, with a button that opens Song info or Album info.
- **Low quality**: MP3 and WMA under 160 kbps, AAC and Ogg Vorbis under 128, Opus under 96. Nothing is changed.

## Get music
Open it with the Get music... button to search and download songs into your music folder (Settings). It needs the Discus Downloader folder (an OrpheusDL GUI install with its `best_version.py`) set in Settings.
- Type "Artist - Title" and pick a row, or paste a YouTube video link to download that video directly (playlist links are not supported yet).
- "YouTube only" limits the search to YouTube. "All services" can take a minute or two and lists services that need a login.
- YouTube songs arrive as Ogg Opus (`.opus`). Disctop plays them with its own Concentus decoder, because Windows cannot open Opus files.

## From other apps
The sidebar's From other apps page. Nothing is read until you ask, and downloads start only when you press Download in Get music.

- **Spotify**: your top songs (4 weeks, 6 months, a year) or the last 50 played, marked with what your library lacks. Uses the same sign-in as playlist sync and your own Spotify app (Premium). A sign-in made before this page needs Disconnect and a new sign-in. What Spotify sends is shown, not saved.
- **Letterboxd**: choose the ZIP from Settings, Data, Export your data on letterboxd.com. Films are matched to albums in your library whose name says they are a soundtrack; play them, make playlists (server songs only) or search Get music. The file is read on this PC only.
- **Last.fm**: nothing to set in Disctop. Link your account in Navidrome's web page and it forwards the plays Disctop already sends. The server needs a Last.fm API key and secret.

## Performance
Covers load on pool threads, decode at row size, use a 64 MB memory cache and a 100 MB disk cache; lists are virtualised; the last local scan is shown before any network call. Set `DISCUS_TIMING_FILE` (Debug) to log start-up times.

## Tests
Start the mock (`dotnet run --project tools/DiscusDesktop.MockServer --no-launch-profile --urls http://localhost:5216`), then `dotnet test`.


## Install
`tools/install/package.ps1` (from a clean commit) builds a Release copy into `..\DiscusDesktop-update`. There, `install.ps1` copies it to `%LOCALAPPDATA%\Programs\DiscusDesktop` and adds shortcuts; `undo.ps1` puts the previous version back.

After that first install, the app updates itself. It looks in `Documents\Apps\Dev\DiscusDesktop-update` for a build from a newer commit whose files are all there, and shows **Update ready**. One click closes it, installs and reopens. Settings, Updates shows the build and can go back one version.

## Mixing

- **Auto DJ.** Mixing, Auto DJ, or right-click a song, "Start Auto DJ from this song". It keeps the queue filled with songs like the ones playing (as Mixes does, so disliked songs stay out), in an order that fits by tempo, key and mood, and the page says why each was picked. "Not this" takes a song out, "More like this" chooses again from there, and Calm down or Build up moves the mood. Songs within 6% of each other's tempo overlap for 8 to 32 beats, beat on beat: the first one is sped up or slowed down a little while it fades, at the same pitch. Others fade over the crossfade set in Settings, or 5 seconds. Your own transitions come first. It stops when other music is started.
  - Tempo, key and mood are measured from the sound of each song (`Core\DjSound.cs`), once, in the background while the PC is plugged in, and kept in `sounds.json` in the settings folder. Songs that are only on the server are measured while Auto DJ is on, as it comes across them. Songs over 15 minutes are left out. Music files are only read.
- **Transitions.** Right-click a queued song, "Transition into the next song...". Choose where the first song is left, where the second starts, and the overlap. It plays whenever the first runs into the second. "Always" or "sometimes" sets how often shuffle puts the two together. Saved in `transitions.json` in the settings folder.
- **Remix studio.** More, "Remix studio...", or right-click a song, "Add to remix studio". A small workstation: eight tracks, each with volume, pan, mute, solo, bass/mid/treble, compressor, echo and reverb. Drag clips to move them, drag an edge to trim; each clip has its own volume, fades, speed (with or without the pitch) and pitch in semitones. Loop a clip's stretch, play along to a metronome, copy and paste, or add sound files from disk. Space plays, S splits, D repeats, Delete removes, Ctrl+Z undoes, Ctrl+C / Ctrl+V copy and paste, Ctrl+arrows pick a clip, arrows move it. Projects (`.discusmix`) only point to songs. Export writes WAV, MP3 or AAC. Music files are never changed. Track settings are saved in the project file but not in Discus backups.
- **Photo editor.** More, "Photo editor", or "Edit photo..." on a collection item. Filters with a strength slider, crop, straighten, turn, flip, exposure, colour and texture adjustments, and twenty effects (halftone, two-ink print, dither, ASCII art, bricks, CRT screen and more) that stack up to four, a tone curve, colour-by-colour sliders, a brush to limit where changes show, words and shapes, undo, and your own saved filters. It saves a new JPEG and never writes over the original.
