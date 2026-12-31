# Backups: the shared format (version 1)

One file that holds what a person made and chose, so it can be put back on a new PC or phone. Disctop (PC) and Discus
(phone) write and read the same format. No music is in it. Sample: the files in [backup-sample](backup-sample), zipped.

## The file

- A zip named `<App> <yyyy-MM-dd HHmm>.discusbackup`, such as `Disctop 2026-12-26 0115.discusbackup`.
- Where: `DiscusEdits/backups` when the synced folder is set up, so each device holds the other one's backups too.
  Otherwise the person picks a folder. Write to `~syncthing~backup.tmp` in that folder first, then rename.
- Entry names use `/`. All text is UTF-8 without BOM.

| Entry | Holds | Written by |
|---|---|---|
| `backup.json` | what this file is. Required | both |
| `likes.json` | hearts, likes, dislikes, ratings | both |
| `playlists.json` | the server's playlists | both |
| `made.json` | transitions, smart playlists, mixtapes, playlists made without a server | PC |
| `disc-songs.json` | which side of a record each song is on, as marked by hand | PC |
| `tapes/<name>` | the pictures of the mixtapes | PC |
| `remixes.json` | remixes as they lie in the studio, no sound | PC |
| `lyrics/<name>.lrc` | lyrics timed by hand | PC |
| `discs.jsonl`, `wishes.jsonl`, `barcodes.jsonl` | owned discs, wish list, looked-up barcodes | both |
| `titles.jsonl` | owned movies, games, books and what is on the other shelves | both |
| `disc-details.jsonl` | label, tracks, condition, place and more of owned discs | PC |
| `shelf-photos/<name>` | the person's own photos of what is on the shelves | PC |
| `title-notes.jsonl` | ratings, statuses, play times and places in books, for all of those | both |
| `belongings.jsonl` | who has borrowed what, and what was paid | both |
| `truck.jsonl` | truck list: what the phones download | PC |
| `diary.jsonl` | concerts and events | both |
| `diary-pictures/<name>` | the tickets and photos of those events, up to 256 MB | PC |
| `watch.jsonl` | how far movies and episodes were watched ([own-video.md](own-video.md)). Which file belongs to a title is not in it | both |
| `history.jsonl` | this device's own plays | both |
| `air.json` | radio stations, podcasts and how far each episode got | both |
| `followed.json` | followed YouTube playlists | PC |
| `disctop.json` | Disctop's look, sound and settings | PC |
| `discus.json`, `discus/<name>` | the phone's own: look, equalizer, widgets, settings | phone |

**An entry that is missing was not saved. An entry that is there but empty was empty.** So when something could not be
read (the server is away, a file is damaged), leave its entry out and name it in `notSaved`. Never write an empty one.

Read the entries you know and ignore the rest. `disctop.json` is only for Disctop and `discus.json` only for the phone; the
phone decides what is in its own. Everything else can be put back on either.

## backup.json

```json
{"type":"discus-backup","version":1,"app":"disctop","device":"<uuid>","name":"PC","createdAt":1798243200000,
 "notSaved":["Playlists and favorites on the server: not connected"],"leftOut":["Podcast: Members only"]}
```

| Field | Meaning |
|---|---|
| `app` | `disctop` or `discus` |
| `device`, `name` | as in the listening history |
| `createdAt` | ms since 1970 UTC |
| `notSaved` | what could not be read, in words for the person |
| `leftOut` | what was left out because it holds a private link (see below) |

Refuse a file whose `type` is not `discus-backup` or whose `version` is above 1: "This backup was made by a newer version."

## What must never be in it

Passwords, server addresses and user names, tokens, pairing keys, certificates, API and client ids, control keys, and the
names of networks. **Settings are written from a list of the ones to save**, never by copying the settings file, so a new
setting stays out until someone decides about it. A play has no server address. The app says before and after a restore
that these have to be set up again: the server login, phone pairing, Spotify.

A podcast or radio address can be private. Leave the whole item out, and name it in `leftOut`, when its address has

- a user name or password (`https://name:pass@...`), or
- a query field named `auth`, `token`, `key`, `apikey`, `api_key`, `access_token`, `sig`, `signature`, `secret`, `password`, `pass` or `uuid`, or
- a path part or query value of 20 or more characters that mixes letters and digits and is not a UUID in the path.

Its picture address gets the same check; a private one is dropped and the item stays.

Also left out: caches, downloads, the queue, plays waiting to be sent, and this device's id. Two devices with one id
would write the same synced files.

## A song

The fields `made.json` and the listening history already use, plus `file`:

| Field | Meaning |
|---|---|
| `title` | Required |
| `artist`, `album`, `mbid` | left out when unknown |
| `durationSec` | seconds, 0 when unknown |
| `trackId` | the server's song id, for a song of the server |
| `file` | for a song that is only on the device: its path under the music folder, with `/`. Left out when it is outside that folder |

A song has `trackId` or it is a song on the device. Finding it again:

1. **Server song:** the song with that id, if its title is the same (trimmed, without case). Otherwise, on another server,
   by the matching used for playlist sync. A match that is not certain is not used.
2. **Song on the device:** the file at `file` under the music folder there. Otherwise by the listening history's rule: `mbid`,
   then title, artist and album with a length within 3 seconds.
   A device with several music folders writes the path under the one the song was found in, and tries each of them on a restore.
3. **Not found:** say so, with a number. Do not guess.

## likes.json

```json
{"device":{"hearted":[],"liked":[],"disliked":[],"ratings":[{"song":{},"rating":4}]},
 "server":{"hearted":[],"liked":[],"disliked":[],"albums":[{"artist":"","album":""}],"artists":["Name"]}}
```

`device` is for songs only on the device, `server` for songs of the server (`docs/likes.md`). Either is missing when it could
not be read. `albums` and `artists` are the hearted ones. Ratings of server songs stay on the server and are not saved.

## playlists.json

`{"playlists":[{"name":"Road trip","songs":[]}]}`, songs in order. Leave out `Discus likes` and `Discus dislikes` (they are in
`likes.json`) and playlists that are read-only. Playlist files (`.m3u`) lie with the music and are not saved.

## made.json, tapes, remixes.json

`playlists` in `made.json` (also in the PC's `DiscusEdits/made` file) lists the playlists made without a server:
`{"id", "name", "changedAt", "songs": [song, ...]}`. `id` stays the same when a playlist is renamed or changed.

`made.json` is the file of [mixtapes.md](mixtapes.md) (`"type":"discus-made","version":1`), with `file` in its songs and two
more fields in a mixtape: `look` (`stripes`, `songs` or `picture`) and `picture`, the person's own picture. `cover` and
`picture` are names in `tapes/`.

`remixes.json`: `{"remixes":[{"name":"My remix","clips":[{"song":{},"lane":0,"start":0,"in":0,"length":0,"volume":1,"fadeIn":0,"fadeOut":0}]}]}`,
times in seconds.

## The other entries

- `lyrics/`: the files of `lyrics-timed` as they are, each starting with `[source:you]`.
- `discs.jsonl`, `wishes.jsonl`, `barcodes.jsonl`: the formats of [owned-discs.md](owned-discs.md) and [wish-list.md](wish-list.md), but with
  what is owned and wanted **after** putting all devices' files together, and no `removed` lines.
- `titles.jsonl`: the format of [owned-discs.md](owned-discs.md), "Movies and games", put together the same way, with no `removed` lines.
- `title-notes.jsonl`: the format of the same file, "Ratings, statuses and play times", put together the same way, with no
  `removed` lines. When put back, a fact that is already here stays as it is.
  Steam games are not saved: linking the account again reads them.
- `truck.jsonl`: the picks file of [truck-list.md](truck-list.md) after putting all PCs' files together, with no `removed` lines and no `count`.
- `diary.jsonl`: the format of [diary.md](diary.md) after putting all devices' files together, with no `removed` lines.
- `watch.jsonl`: the format of the same file, [own-video.md](own-video.md), put together the same way, with no `removed` lines.
  When put back, a line that is already here stays as it is.
- `history.jsonl`: the format of the listening history, this device's own plays only.
- `belongings.jsonl`: the format of the same file, "Lending and prices", put together the same way, with no `removed` lines.
  Restoring adds what is not here, like the owned titles, but never a
  line whose fact was taken away here later than the backup's `changedAt`, so a returned loan stays returned. It holds names and prices, as private as the rest of the backup.
- `air.json`: `{"stations":[{"name","url","art","about"}],"shows":[{"feed","title","author","art","speed"}],"progress":[{"feed","episode","seconds","played"}]}`.
  No episode lists: they are read from the feed again.

## Restoring

**A restore only adds and replaces. It never takes anything away**, so it can be run twice, for example once before the
music or the server is there and once after.

1. Read the whole file and work out what would change. Change nothing yet.
2. Show it, for each kind: how many are new here, how many are here but different, how many songs were not found. The
   person can untick a kind.
3. Something that is here but different stays as it is, unless the person ticks "use the backup's version". App settings are
   the exception: they are replaced when their kind is ticked.
4. Keep a copy of everything that is about to change. Then apply. Offer **Undo last restore** afterwards.

| Kind | Same item when | Here but different |
|---|---|---|
| hearts, likes, dislikes | same song | another mark here. A hearted song stays hearted |
| ratings | same song | another rating |
| server playlist | same name, without case | missing songs are added at the end. Nothing is removed or moved |
| transition | same two songs | other times |
| smart playlist, mixtape | same `id` | anything else differs |
| playlist made on the PC | same `id` | other name or songs |
| record sides | same disc | marked differently |
| remix | same name | other clips |
| timed lyrics | same file name | other text |
| owned disc, wish | same format and album key | not counted: the one here stays |
| owned movie or game | same kind, format, title and year | not counted: the one here stays |
| truck list pick | same `kind` and `id` | not counted: the one here stays |
| play | same `startedAt` and title | never |
| station, podcast | same `url` or `feed` | never |

A disc removed since the backup counts as new, and so does anything else deleted since. It is written with a new `changedAt`, or
the newer `removed` line would win.

### Server changes

- Read the server's state fresh first. **Only add a heart that is missing.** Never send a toggle.
- Note each change in a file **before** sending it. Undo takes back only what is noted, on the same server: a heart that was
  added, a mark that was added, songs that were added to a playlist, and a playlist that was made, if its songs are
  still exactly those.
- Two playlists there with the same name, or a read-only one: skip it and say so. The same for one that changed since the preview.
- A song with another mark there keeps it, also when "use the backup's version" is ticked.
- Playlists of other people are not saved or changed.

### Plays and the shared history

The old device's file is often still in `DiscusEdits/history`, so a restored play can be there twice.

- Mark a restored play as restored in the app's own store. Do not write it to this device's shared file while another device's file
  has a play with the same `startedAt` and title.
- **When counting, a play with the same `startedAt` and title counts once, whichever files it is in.** Both apps need this
  rule.

## Reading safely

A backup can come from anywhere.

- Take only the entry names in the table. For `tapes/`, `lyrics/` and `discus/`, take a plain file name: no second `/`, no `\`, no `..`,
  no `:`; `tapes/` only `.jpg` and `.png`, `lyrics/` only `.lrc`, `diary-pictures/` and `shelf-photos/` only `.jpg`.
- Limits, counted while unpacking: 64 MB for one entry, 512 MB and 20,000 entries for all.
- `file` must be a relative path that stays inside the music folder.
- Skip an item that lacks what it needs. Do not fail the whole restore for one item.
