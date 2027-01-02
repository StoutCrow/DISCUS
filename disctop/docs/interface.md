# Disc UI

One interface for Disctop (PC), Discus (phone), Discus on TV and the iPhone web player. Devices may place things differently. They use the same names, the same pages and the same order.

## 1. One library

An album is one item, however it is shown (cover, disc, list row) and wherever it is (this device, your server, not yet yours). The same goes for songs and artists.

- One **album page** and one **artist page**. Every cover, disc and search result opens them.
- One **search**. Results come in this order: In your library, then To get.
- What you don't have looks like what you have, marked **Not in library**, with **Get** where Play would be. After Get it becomes yours in place; the page does not change.
- Disc collection is a view of your albums, not a second library.

## 2. Places

| Name | What is there | PC | Phone, iPhone | TV |
|---|---|---|---|---|
| Home | Recently played, recently added, mixes, links to Listening | sidebar, first; the app opens here | tab | rail, first |
| Library | Songs, Albums, Artists, Genres, Favorites, Random | sidebar, tabs across the top | tab, same tabs | rail, same tabs |
| Search | Your music and music to get | box at the top (Ctrl+F) | tab | rail |
| Playlists | Playlists and smart playlists. With no server, or for songs of this device, a new playlist is made on the device | sidebar | inside Library | rail |
| Disc collection | Opens Library, Albums, Discs view | sidebar | inside Library | inside Library |
| Settings | Set once. "Customize" is inside | sidebar, bottom | gear on Home | rail, bottom |

Tool groups (folding sidebar groups on PC; rows on Home or in Settings elsewhere; a device with nothing for a group leaves it out):

| Group | Entries |
|---|---|
| Mixing | Mixes, Auto DJ, Mixtapes, Remix studio, Transitions |
| Listening | History, Year in music, Concerts and events, Truck list |
| Add music | Get music (only with its add-on), Add music folder, Scan a barcode, From other apps |
| Tidy up | Edit song info, Missing lyrics, Clean up library |

### Where new things go

Do not add a top-level place. Use these homes.

| Feature | Home |
|---|---|
| Get music (queue, progress, history) | An add-on (`AddOns.cs`); without it nothing of it shows. Add music, Get music. Finding happens in Search |
| Editing a song's info, one or many | One page, "Edit song info": Tidy up, and "Edit info..." in the menu of a song, album, artist or genre. Every menu opens it with `ShowMetadata(songs)` |
| Barcode scan | Add music |
| Digitize a record or tape | Add music |
| Check for damaged files | the Health tab of Tidy up, Clean up library |
| Import a Discogs collection (CSV) | "Import Discogs CSV..." on the Music shelf, beside Export |
| Year in music as a picture | "Save as picture..." on the Year in music page |
| Year as a tour poster; the last 30 days as a receipt | "Tour poster..." and "Receipt..." on the Year in music page |
| Shelf by color, stickers, worn sleeves, only on disc, wall poster | "Display" and "Actions" above the Music discs shelf |
| Runout photo | "Details..." of a disc, below Matrix / runout |
| Album description | "About" on the album page |
| Stereo scope | "Stereo scope" in the full-screen visualizer |
| Movies, TV shows and games you own | Disc collection: Music, Movies & TV, Games, Books at its top; Movies & TV has a filter for movies or shows. "Add a movie or show..." and "Add a game..." are there too (`docs/owned-discs.md`) |
| My rating, status and play time of a movie, show or game | the page that opens from its case. The shelf shows stars and hours under the title and can sort by them |
| Books and comics you own | the Books shelf, with a filter for books, comics or audiobooks. "Add a book..." is there; Scan a barcode knows an ISBN and opens the same page. How far you are is at the top of a book's page and under its title on the shelf |
| Devices: consoles, phones, computers and the rest | the Devices shelf, with a filter for consoles or other devices. They have no star rating |
| Board games, trading cards | shelves under "More" at the top of the Disc collection, and in the sidebar |
| Everything known about one thing, your own photo, what you paid, who has it | the page that opens from its case. For a record, CD or tape: right-click, "Details..." |
| Hours played on Xbox, Epic Games or anywhere else | "Add a play time" on the page of the game. Added up with Steam |
| A collection you name (stamps, figures) | under "More" too, each one a shelf by its name. "New collection..." is at the end of that menu, "Rename collection..." on its shelf |
| Audiobooks | on the Books shelf, from a folder chosen there with "Audiobook folder...". "Listen" is on the page of the book. One that plays takes the place of the music bar, as a podcast does, with its chapters |
| Collection stats (most played games, best rated movies, finished by month) | Disc collection, on the Movies & TV, Games and Books shelves. Games of the year are in Year in music (`docs/stats.md`) |
| Playing a movie or show you have as a file | the page that opens from its case: Play or Resume, and the episodes of a show. "Resume" is also in the menu of its case. It plays on a page of its own, with full screen (`docs/own-video.md`) |
| Steam games | on the Games shelf, marked Steam. Linked in Add music, From other apps. A click opens its page, with "Open in the Steam store" |
| Movie and TV posters | on the cases of the Movies & TV shelf. Turned on in Add music, From other apps |
| Lending and price paid, of anything on a shelf | "What you paid" and "Lent to" on the page that opens from its case, and for a disc in "Details..." in its menu. Everything lent out: "Actions", "Lent and value" on any shelf |
| Lent out; insurance list | "Actions", "Lent and value" in Disc collection: what is lent, and a page to save and print with what was paid |
| Wish list (record shop helper) | a view in Disc collection; added to from Scan a barcode or a disc's menu |
| Radio, podcasts | Library tabs, after Random: Radio, Podcasts. What is on takes the place of the music bar until it is stopped or a song is played |
| Concerts and events (diary with tickets, photos and songs played) | Listening (`docs/diary.md`) |
| Auto DJ | Mixing |
| Mixtapes | Mixing; "Add to mixtape" in the menu of a song, album or playlist; played on the cassette deck |
| Truck list | Listening; "Add to truck list" in the menu of an album or playlist. The PC picks, the phone downloads (`docs/truck-list.md`). "Keep offline" stays the word for the device you are on |
| Lyric timing editor | on the song: menu, "Time the lyrics"; also from Missing lyrics |
| Liner notes | a section on the album page, below the songs |
| Playing a real disc | "Play my own record" (CD, tape) in the menu of an owned disc or album; a page of its own while it plays (`docs/real-discs.md`) |
| Visualizers | the player: Full player, Full screen and TV |
| Playing in several rooms | the player: the speaker button, "Also on ...", then "Line up the rooms..." (`docs/rooms.md`) |
| Sing and practice (vocals down, key, speed, repeat a part) | the player: a bar above the music bar, opened from View or the playing song's menu, More. Nothing is saved |
| Pairing a TV | PC: Settings, Phone, "Pair a TV". TV: Settings, "Pair with a PC" |
| Phone as a remote | PC: a switch in Settings, Phone. Phone: the player's menu, "Control (PC name)" (`docs/remote.md`) |
| Even volume | Settings, Sound |
| Scroll speed (wheel and touchpad) | PC: Settings, Graphics |
| Backup: back up now, restore, undo last restore | Settings, Backup (`docs/backup.md`) |

Search everything: Ctrl+F, Ctrl+K or the box at the top.

## 3. Views and modes

| Choice | Values |
|---|---|
| Albums view | Covers (default), Discs, List. Remembered |
| Shelf (in Discs view) | Music (default), Movies & TV, Games, Devices, Books; under More: Board games, Trading cards and each collection of your own |
| Disc kind (Music) | Records, CDs, Tapes; shown as Fronts or Spines |
| Look | Simple, Complex (adds live visuals) |
| Analog | On, Off (On shows a machine instead of the cover) |
| Machine | Vinyl, CD, Cassette |
| Player size | Now playing panel (PC), Mini player, Full player, Full screen, Standby |

These are separate choices; do not fold one into another. On PC the player and look choices are in the **View** menu. On the phone, in the player's menu.

## 4. Page layouts

Every page: title top left, page actions top right, at most one way back (top left, naming where it goes: "‹ Albums"). "Close" only where work could be lost. The current place is highlighted.

- **Grid** (albums, artists, Home rows): square art, name, one quiet second line.
- **List** (songs, queue): art, title, "artist · album", length; actions at the end of the row.
- **Album page**: art, title, "artist · year", quality line; one filled button (Play, or Get), then Shuffle, Add, More; songs; liner notes; more by this artist.
- **Player**: art or machine, title and artist, seek, transport, then queue and lyrics.
- **Empty**: what goes here and how to fill it, with the button that does it.
- **Loading**: the page's shape with placeholders. A placeholder cover is a note ♪ on a flat square.

## 5. Look

Warm black and copper by default. The person's Customize choices win.

| Role | Dark | Light |
|---|---|---|
| Background | #141311 | #F6F4F0 |
| Panel | #1B1A18 | #F0EDE7 |
| Button, placeholder | #2A2926 | #E7E3DC |
| Hover | #262522 | #E8E4DD |
| Selected | #34322E | #E1DDD4 |
| Divider | #34322E | #DAD6CE |
| Text | #EDEBE6 | #1B1A18 |
| Quiet text | #A9A59C | #5E5A53 |
| Accent (copper) | #E3A06B | #8A4A1F |
| Text on accent | #141311 | #FFFFFF |

- Accent marks the one main action, the seek position and the focus ring. Not decoration.
- Font: the system UI font (Segoe UI Variable, Roboto, San Francisco).
- Type (PC px / phone sp / TV sp): page title 24/24/40, section 15/16/28, body 13/15/22, quiet 12/13/18. Regular and semibold only.
- Spacing: 4, 8, 12, 16, 24, 32. Page edge 24 (PC), 16 (phone), 48 sides and 27 top and bottom (TV).
- Corners: 6 for buttons and art, 8 for panels.
- Art tiles: 132 (PC), two or three across (phone), 220 (TV).

## 6. Buttons

- **Filled** (accent): one per page, the main thing (Play, Get).
- **Quiet** (button colour): everything else.
- **Text rows**: navigation and menus.
- Words say what happens ("Add music folder..."). Icons only for transport, like, add and more, each with a spoken name. "..." only when more input follows. "▾" when it opens a menu.

## 7. Motion

Things move from where they are, so you can follow them.

| Move | How | Time |
|---|---|---|
| Hover, press, focus | colour or scale | 100 ms |
| Cover or disc to its page | the same art grows into the page's art; back reverses it | 280 ms |
| Page to page | fade with a 16 px rise | 180 ms |
| Mini or now playing to Full player | the art grows, the page slides up | 380 ms |
| Play from a disc | the disc slides out of its sleeve onto the machine | 500 ms |

Ease in and out. Never block input while moving. With system animations off, everything changes at once.

## 8. Mouse, touch, remote

| | Mouse and keys | Touch | TV remote |
|---|---|---|---|
| Open an album | click, Enter | tap | OK |
| Play a song | double-click, Enter | tap | OK |
| Item menu | right-click, "..." | long press | hold OK, or Menu |
| Back | back button, Esc | back gesture | Back |
| Browse | hover shows row actions | swipe | arrows move focus |

- Touch targets at least 48 dp. Nothing is reachable by hover only.
- TV: the focused item grows to 108% with a 3 px accent ring. Focus is never lost: returning to a page puts it where it was. Left from the first column opens the rail. Play/Pause works everywhere.
- PC: every action works from the keyboard; focus is visible.

## Converting files

"Convert files" under "Media" turns audio and video into FLAC, MP3, AAC, Opus, WAV, MP4 or MKV with the FFmpeg installed on the computer. The originals are never changed, and an existing file is never overwritten.

## MilkDrop

"MilkDrop" is one of the full-screen visuals and one of the visuals behind the player. It is drawn by [Butterchurn](https://github.com/jberg/butterchurn) (MIT) in a WebView2 view. Disctop ships no presets: drop a Butterchurn preset pack (.js) or a converted preset (.json) on the window to install it. The preset changes about every 20 seconds; in full screen, N or the visual's menu moves on at once. It is left out while effects are reduced.

## Media

Under "Media" in the sidebar:

- "Reader": PDF, EPUB and CBZ files; a file can also be dropped on the window. The place in an EPUB or CBZ is kept.
- "Photos": from a folder, or from your own Immich server, 3.2 or newer (address and an API key with asset.read, asset.view and album.read; the key is kept in Windows' credential store). It only reads. A photo or video can be linked to the song playing or to a concert. A song's menu and a concert's page have "Photos and videos", which also shows what Immich has from the concert's days. Links are kept on this PC only.
- "Screen record": the screen to MP4, with the computer's sound if ticked, never the microphone. Needs FFmpeg.
- "Play on a TV": a video, song or photo to a DLNA TV on the same network.

Shelves are picked in the sidebar, with empty ones and your own collections under "More shelves". In Simple mode the shelves show flat covers; planks, discs and walls are Complex mode's.

## Shortcuts between shelves, media and the player

- A book's right-click menu has Read: it asks for the PDF, EPUB or CBZ the first time and remembers it.
- A thing with a photo has Crop photo. When several share one photo, "Cut out all" asks for a box around each in turn.
- A song, a movie and an open photo or video have Play on a TV.
- The full player shows up to five photos and videos linked to the song, or to a concert it was played at, along the top.
- Links to photos, videos and books are part of a backup. They are file paths of this PC, so they name its folders.
- Motion (shelf arrival, unfolding sidebar groups, turning labels and reels) stops when Windows animations or effects are turned down.- Actions, "Add from one photo": box and name each thing in a photo of several (devices, books, board games, a collection).
- Straighten photo (four clicked corners) and Remove background (plain backgrounds only) are in a thing's right-click menu.
- "Write a note" on a song; the note, the linked photos and the concert (date, venue, place in the setlist) show top right in the full player.
- The "Memories" visual shows the linked photos of the song, or all linked photos, drifting slowly.
- Things move as what they stand for (Moments.cs): a record flies from its sleeve to the player, a book opens, new items unwrap, a concert ticket has its stub torn off, photos develop, cut pieces are snipped out, devices wake, and unplayed records blow off their dust. Songs from a setlist get stage lights and a crowd that follow the loudness. All of it stays still when motion is turned down.
- Records, CDs, cassettes, films and games open as 3D cases (ObjectView.cs): drag to turn, scroll to zoom, double-click or Inside to open; the faces are printed with the cover, notes, track list and what is known about the copy. Text view keeps the flat page.
- Removing a disc, record or tape from the collection breaks it on screen. Simple mode has no 3D cases and none of these animations.
- In a 3D case: "Booklet" turns pages, "Flip the record" shows side B, "Rewind with a pencil" winds a tape and plays it, "Wipe the disc" cleans it, and dragging a disc or record to the bottom of the window plays it. Not in Simple mode.
- History (was Listening stats): a listening calendar and clock, shelf growth and what was paid over time, and a day-by-day list with "On this day".
- Music discs, Actions: "Flip through the crate". "Lent and value": "Save a catalogue with pictures..." writes one web page and its pictures.
- VHS films start with tracking static, "Back up now" packs a moving box, and the shelves dim in the evening. Sounds, static and dimming have switches in Settings, Graphics.
