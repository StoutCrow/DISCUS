# Discus web player

A player for Navidrome that runs in iPhone Safari and can be added to the Home Screen. Plain HTML,
CSS and JavaScript: no build step, no dependencies. It must be served from the same address as
Navidrome, which answers under `/music`; the app answers under `/discus`. Simple and Complex mode,
the visualizer styles, the accents and the labels are the ones of every Discus app.

## What it does

It follows Disc UI (DiscusDesktop `docs/interface.md`): **Home**, **Library** (Songs, Albums,
Discs, Artists, Genres, Favorites, Random, Playlists) and **Search**, one album page however you reach
it, warm black and copper with a light choice in Settings. Albums show as covers or a list. The player has
Analog mode: Disctop's turntable, CD player and tape deck. Also shuffle and repeat, lock screen
controls, synced lyrics with word highlighting, likes, dislikes and hearts, play counts, and the
queue comes back after the app is closed. Hold a song for Play next, Add to queue and its album or
artist; hold an album for Play, Shuffle, Add to queue and a mix. An album page has Play, Shuffle,
Add and More.

**Mixes** pick songs like a song or an album by genre, artist and what the server calls similar
(Disctop's scoring, without its listening to how songs sound). Home has Most played, Favorites you
haven't heard lately and Songs you haven't played, from the server's play counts. **Auto DJ** keeps a queue going, and
**Keep playing** adds similar songs when the queue runs out.

**Simple** is the plain player: a sharp cover, one accent, the current lyric line in bold. **Complex**
adds the song's waveform, the cover as a frame, a glow or a spinning disc, nine visualizer styles with
their reactivity, lyrics that light up word by word and the Analog machines. The visualizer and the
waveform read a separate copy of the song, never the sound that plays: reading that would stop music
on a locked iPhone. Both modes have full screen with a clock, playback speed, a sleep timer, star
ratings and lyrics in another size, font or place. With Analog on, Play on an album's
page opens the player and the disc comes out of its sleeve.

Added to the Home Screen it opens full screen with its own icon, with lock screen controls.

## Disc collection (Library, Discs)

Disctop's collection, in the same shared format (`docs/owned-discs.md`, `docs/wish-list.md`):

- **Music:** albums as records, CDs or tapes, fronts or spines, by name, year or genre. Mark what you
  own, Only mine, a wish list, and discs that are not in the library (**Add a disc**). Hold a disc for
  Play, Shuffle, Add to queue, a mix, ownership, "I want it" and Correct or remove.
- **Movies & TV and Games:** add, correct and remove; rating in half stars, status and date, play times
  from several places counted once; sort by name, year, format or machine, rating or play time.
- **Turntable** finish and record colour are in Settings.

**What is entered on the iPhone is kept on that iPhone**, and shared only as described below. Safari can delete it,
the same way it can delete saved songs. Signing out keeps it.

**Books can be looked up** by ISBN or title (**Look up** in the add form). Only that is sent, to Open Library,
and only when tapped.

**Barcodes can be scanned** with the camera (**Scan with camera** in the disc and book add forms; the page must be
served over HTTPS). The picture stays on the phone. For a disc, the number alone is sent to MusicBrainz to fill in
the artist and album; for a book, to Open Library.

**One collection with the other apps**, when the server runs `shelves/server.mjs` beside the synced folder
(`deploy/compose.yaml`, profile `shelves`). Their shelves show here, and what is entered, changed or removed here
goes to this browser's own files in the folder, so Disctop, the phone and the TV have it too. It answers only a
Navidrome sign-in named in `SHELF_USERS`. Photos are not included.

**Also on the shelves**, in the same shared formats: books, comics and audiobooks (with how far you are),
board games, devices, trading cards and collections you name; lending, what was paid and an insurance
list; collection stats and games of the year. **Library, Concerts** is a diary of events with tickets,
photos and the songs played.

**Settings, Your collection** saves a copy of everything entered as a `.discusbackup` file and loads one
back, which only adds. Disctop reads the same format. Tickets and photos are in the copy too.

Audiobooks cannot be played (the phone cannot reach the files), there is no yearly music recap or hours
per year (they need the PC's files), and books are typed, not looked up.

Not in this version: posters, Steam pictures, looking up years on Wikidata
(each needs the app allowed to call that outside site), Play my own
disc and liner notes.

**Also here:** internet radio, listening stats, a turntable wall and Spin tonight, playlists that can be
made, arranged, renamed and deleted, artist pages, and the queue of another device to carry on with.
Lyrics are looked up at LRCLIB only when that is turned on in Settings.

Not in this version: an equalizer and Sing and practice (both need the sound that plays), Play my own disc,
music videos, podcasts, lyrics timed by hand in Disctop (those are in a synced folder the server does
not serve), and Android-only things such as widgets. The volume slider and crossfade are left out
because iOS does not let a web page set the volume.

The pictures in `public/art` are painted by Disctop's own drawing code. To redraw them after it
changes: `.\tools\make-analog-art.ps1` (needs .NET and the DiscusDesktop repository beside this one).

## Offline songs

Off until turned on in Settings. Albums, playlists and favorites then have a **Save offline** button.
Saved songs, their covers and lyrics are kept in the app's own storage on the phone, the app opens
with no connection, and plays heard offline are sent when the server is back.

iPhone limits:

- Saving works only while Discus is open on screen. If it stops, tap **Finish saving**.
- Room is limited by what iOS allows the app (Settings shows the figure). FLAC is saved full size.
- Safari can delete a site's data after 7 days without a visit. Add Discus to the Home Screen and
  save songs from there: it counts its own days of use. The Home Screen app and the Safari tab keep
  separate copies. iOS may still delete data when the phone is very full, so the server stays the
  only real copy.
- The favorites or playlist list you saved does not update itself. Tap **Saved (remove)** and save
  again to take changes.
- Likes and hearts cannot be changed offline.

## Test on this PC

```powershell
.\tools\make-icons.ps1          # only after changing the logo
.\tools\test-server.ps1 start   # own throwaway Navidrome, login admin / discus-test
                                # port taken: add -Port 45360 and set $env:NAVI_PORT=45360
node tools\serve.mjs            # http://127.0.0.1:45341/discus/
node --test tests/*.test.js
node tools\e2e-offline.mjs      # needs the test server; stop serve.mjs first
node tools\e2e-player.mjs       # the same, for the modes and the newer features
.\tools\test-server.ps1 stop
```

## Put it on the server

1. Copy `deploy\compose.yaml`, `deploy\nginx.conf` and the `public` folder into
   `C:\homeserver\stacks\discus\`.
2. Start it:
   `docker compose -f C:\homeserver\stacks\discus\compose.yaml up -d`
3. Publish the path, next to Navidrome's (public, over Wi-Fi or cellular):
   `tailscale funnel --bg --https=8443 --set-path /discus http://127.0.0.1:14534`
   Use `funnel`, not `serve`: `serve` on a public port turns that port's public access off.
4. Check that `tailscale funnel status` still lists `/`, `/music`, `/jellyfin` and now `/discus`, all on 8443.

Private instead (phone needs Tailscale connected):
`tailscale serve --bg --https=4443 --set-path /discus http://127.0.0.1:14534`

Undo: the same `tailscale` command ending in `off` in place of the `http://` address, then
`docker compose -f C:\homeserver\stacks\discus\compose.yaml down`.

On the iPhone, open `https://<server name>:8443/discus/` in Safari, then Share, Add to Home Screen.

To update, copy `public` over again, including its `art` folder. No restart is needed. A phone with
offline songs on takes the new version the next time it opens with the server reachable, and keeps
its saved songs.
