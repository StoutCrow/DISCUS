# Using Discus

- [Set up](#set-up)
- [The library](#the-library)
- [Music on the SD card](#music-on-the-sd-card)
- [Play music](#play-music)
- [Lyrics](#lyrics)
- [Playlists](#playlists)
- [Ratings and stars across servers](#ratings-and-stars-across-servers)
- [Listen offline](#listen-offline)
- [Looks and battery](#looks-and-battery)
- [Settings worth knowing](#settings-worth-knowing)
- [Backups](#backups)
- [Problems](#problems)

## Set up

On first start you can add a demo server to look around, or go straight to your own.

1. Open **Settings > Configured servers** and add a server.
2. Enter its name, address, user name and password. If the server lives under a path, include it, such as `https://host/music`.
3. Save it. Discus checks which features the server supports and turns off the ones it doesn't.

You can add several servers and switch between them. One is active at a time.

If you have an SD card with music, Discus asks once for access to it. See [Music on the SD card](#music-on-the-sd-card).

## The library

The bottom bar has **Library**, **Search**, **Playlists** and **Settings**. You can also swipe between them.

The Library home shows Recently Added and Recently Played albums, then Artists, Albums, Songs, Genres and Starred, with the rest under **More**: Random, Podcasts, Downloads, Bookmarks, Shares, Chat and Videos. Rows that your server doesn't support stay hidden.

Press **Edit** to reorder or hide rows. The five main rows always stay above the others.

## Music on the SD card

With **Include music on the SD card** on, Discus adds the card's music to your library each time you open the Library.

- It reads removable cards only, not the phone's internal storage.
- It needs Android 10 or later.
- Each song says **Server** or **Local**. When artist, album and title match, only the server's copy is shown.
- Covers come from the song's tags, or from `folder` or `cover` images beside it. Images need the picture permission on Android 13 and later.

If you refused access earlier, use **Settings > Allow access to music files**.

## Play music

The menu on each song, album or artist has Play Now, Play Next, Play Last, Pin and Download. Depending on what you opened, it can also have Start radio, Shuffle and Share.

**Swipes,** which you can change in Settings:

| Swipe | Does this unless you change it |
|---|---|
| A song to the right | Play Next |
| A song to the left | Add to queue |
| The mini player or the cover | Change song |

**In the player's menu:** lyrics, sleep timer, start radio, go to album or artist, add to playlist, and jukebox, which plays through the server's own speakers.

- **Sleep timer:** 15, 30, 45 or 60 minutes, or the end of the song. It fades out over the last 10 seconds.
- **Fade between albums:** up to 12 seconds. One song fades out, then the next fades in. Songs of the same album never fade.
- **Radio:** about 50 songs built from similar songs, the artist's top songs, matching songs on your card and random ones. Without a server it uses the card alone.

Discus also works with Android Auto, headset and Bluetooth buttons, and a home screen widget.

## Lyrics

Open the player's menu and choose **Lyrics**. Discus looks in this order:

1. Synced lyrics from the server
2. The server's older artist-and-title lookup
3. An `.lrc` file with the same name beside the song
4. Lyrics inside the song's tags

The current line stays centred, and tapping a line jumps to it. When the lyrics have word times, words light up as they're sung. Turn that off with **Highlight words as they're sung**.

## Playlists

| Kind | What you can do |
|---|---|
| On the server | Play, edit, rename, delete, export |
| Imported to this device | Play, export, link to a server playlist, delete |
| `.m3u` and `.m3u8` files on the SD card | Play. Discus never changes these files |

The last two kinds have **Local** after their name.

**Import a file:** on Playlists, open the menu and choose **Import playlist file**. It reads M3U, M3U8 and PLS, including files made on Windows. You see how many songs were found before anything is saved. If folders moved, **Try folder match** looks for a pattern that fits. Web streams are skipped.

**Export:** choose **Export as M3U8** in a playlist's menu.

**Link to a server playlist:** Discus shows what would be added and removed on each side, then keeps the two matched when it syncs. **Undo last server change** puts the server's list back.

With **Keep the library on this device** on (see [Listen offline](#listen-offline)), edits to a server playlist can wait and are sent when the server is back. If the server's list changed meanwhile, the two sets of changes are combined.

## Ratings and stars across servers

A star or rating is saved on the phone at once. Whether it also goes to a server is up to you, and **every server starts at Off**.

1. Open **Settings > Sync**.
2. Pick a mode for each server: **Both ways**, **Only read from the server** or **Only send to the server**.
3. Press **Preview changes** to see what would happen.
4. Press **Sync now**.

Good to know:

- The first time a song meets a server, nothing is sent. The server's rating is taken only if you have none.
- When both sides changed, this device wins. You can let one server win instead.
- **Waiting changes** lists what hasn't been sent yet. You can retry or clear it.
- **Undo last sync** puts back what the last sync changed.
- **Sync in the background** runs at most every 6 hours, on Wi-Fi unless you allow otherwise. It is off until you turn it on.
- **Read ratings from music files** reads tags on the SD card. It never writes to your files.

Some ratings on a server can't be read at all. [Here is why](sync-remote-snapshot.md).

## Listen offline

| To keep | Do this |
|---|---|
| One song, album or playlist | **Download** it. It can be removed later to make room |
| Something for good | **Pin** it. It stays until you unpin it |
| An album or playlist, including songs added later | Open it and choose **Keep downloaded** |
| Every starred song | Settings > Sync > **Keep starred songs downloaded** |
| Browsing and search without a connection | Settings > Sync > **Keep the library on this device**. This copies names and lists, not music |

Automatic downloads run on Wi-Fi while the phone charges. **Sync now** starts them at once on any connection.

Downloads live in the music cache, 5 GB unless you change **Cache Size**. You can move it, for example to the SD card, with **Use Custom Cache Location**.

## Looks and battery

**Mode** changes how Discus looks, not what it can do:

| | Simple | Complex |
|---|---|---|
| Covers, cover colours, large lyrics | Yes | Yes |
| Moving colours and animated cover and lyrics | No | Yes |
| Largest cover size | 512 px | 1024 px |

Complex's heavy animations switch off by themselves when Discus is saving power, on phones with less than about 2.5 GB of memory, and when animations are off in Android. **Heavy animations** can force them on for a slower phone.

**Power profile** sets how much work Discus does:

- **Performance:** fetches more ahead of time.
- **Balanced:** the normal choice.
- **Battery saver:** no animation, smaller covers, one download at a time, and most background work only while charging.

**Automatic battery saver** lowers the profile below 20% battery, when Android's own saver is on, or when the phone is hot. Below 10% all background work stops, whatever you chose. **In use now** shows the current profile and why.

## Settings worth knowing

| Setting | Starts as | Note |
|---|---|---|
| Max Bitrate - Mobile / Wi-Fi | 256 / 320 kbps | The server converts higher ones down |
| Songs To Preload | 5 | Songs fetched ahead of the current one |
| Download on Wi-Fi only | Off | Turn on to protect mobile data |
| Scrobble my plays | Off | The server passes plays on to Last.fm or ListenBrainz, if you set that up there |
| ReplayGain Mode | Disabled | [Six modes](replayGain.md) |
| Use hardware playback | On | Turn off if playback glitches |
| Browse Using ID3 Tags | On | Turn off to browse by folder |
| Resume or pause on Bluetooth | Not set | Choose the devices |
| Write debug log to file | Off | For tracking down a problem |

## Backups

Android's own backup includes your settings, ratings, stars, waiting changes and playlists made on the device. It leaves out your servers, because their passwords are locked to the phone. After moving to a new phone, add your servers again.

## Problems

| You see | Try |
|---|---|
| Can't connect | Check the address, including `http` or `https` and any path. For a self-signed certificate, turn on **Allow self-signed HTTPS certificate** in the server's settings |
| "Please sign in again" | The saved password can't be read on this phone. Open the server and enter it again |
| No songs from the SD card | Check Android 10 or later, a removable card, the setting and the permission. Then open the Library again |
| A folder's cover is missing | Allow pictures access. Folders with a `.nomedia` file only show covers from tags |
| A rating doesn't reach the server | The server is at **Off** in Sync, or the change is under **Waiting changes** |
| No heavy animations in Complex | The line under **Heavy animations** says why |
| Local songs aren't scrobbled | That is on purpose. The server doesn't know them |

**About > Report a bug** still opens Ultrasonic's issue tracker. Don't report Discus problems there.
