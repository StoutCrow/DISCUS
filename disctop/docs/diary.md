# Concerts and events: the shared format (version 1)

The concerts and other events the person went to, or is going to: what and where, the tickets and photos, and the songs
played. Disctop (PC) and Discus (phone) both read and write it through the synced folder. The person types or picks
everything; nothing is looked up online. Sample: [diary-sample.jsonl](diary-sample.jsonl).

## Files

- `DiscusEdits/diary/diary-<device>.jsonl`, one per device, with the file rules of [owned-discs.md](owned-discs.md): the same
  device id; a device writes only its own file and reads all the others; UTF-8 without BOM, one JSON object per line;
  written whole to `~syncthing~diary-<device>.tmp`, then renamed; skip `sync-conflict` files and files not ending in
  `.jsonl`; keep a private copy and publish from it; do not publish when the private copy cannot be read.
- `DiscusEdits/diary/pictures/<uuid>.jpg`: the tickets and photos, one small copy each (below).

First line:

```json
{"type":"discus-diary","version":1,"device":"<uuid>","name":"PC"}
```

A file whose first line has another `type` or `version` is ignored.

## Lines

An event is up to three kinds of line, so that photos added on the phone and songs typed on the PC at the same time both
stay. Every line has `what`, `event`, `changedAt` (ms since 1970 UTC) and, when it is taken away, `removed: true`.
`event` is a UUID in lowercase, made once when the event is added. It never changes, also when the name or date is corrected.

### `what`: `event`

| Field | Meaning |
|---|---|
| `kind` | `concert`, `festival`, `show` (theatre, comedy), `sport` or `other`. Show a word you do not know as written |
| `title` | Name of the event or tour. Left out when the artist says it all |
| `artist` | Main artist. Left out when there is none. **`title` or `artist` is required.** Shown name: `title`, else `artist` |
| `date` | `yyyy-MM-dd`, or `yyyy-MM` or `yyyy` when only that is remembered. Left out when unknown. The day on the person's calendar, never a time stamp |
| `endDate` | Last day, same forms, for an event over several days |
| `venue`, `city` | As typed |
| `seat`, `price` | As on the ticket, as typed (`price` keeps its currency sign) |
| `with` | Who went along, as typed |
| `rating` | Whole number 1 to 10, shown as half stars |
| `notes` | Free text, may have line breaks (`\n`) |
| `addedAt` | ms since 1970 UTC |

List order: by `date` as text, newest first, events without a date last; on a tie the later `addedAt` first. A date after
today is an event still to come.

### `what`: `songs`

`songs`: the songs played, in the order played. The whole list is one line. Each song has the fields of "A song" in
[backup.md](backup.md): `title` (required), `artist`, `album`, `mbid`, `durationSec`, `trackId`, and no `file`. Also
`encore: true`. A song without `artist` is by the event's `artist`.

### `what`: `picture`

| Field | Meaning |
|---|---|
| `picture` | File name, `<uuid>.jpg`, lowercase. Required |
| `role` | `ticket` or `photo` |
| `caption` | As typed |
| `from` | Id of the device that made the file |
| `addedAt` | ms since 1970 UTC; pictures show in this order |

## Which lines are the same, and putting the files together

The same line: `what` + `event`, and for a picture also `picture`. As for owned discs: the largest `changedAt` wins whole, on a
tie a line without `removed` wins, then the larger device id. When changing a line,
`changedAt = max(now, changedAt of the winning line + 1)`. `removed` lines are never dropped.

An event shows when its winning `event` line is there and not `removed`. Its songs and pictures wait without showing until
it is. Lines with a `what` you do not know, and fields you do not know (also inside a song), are written back as they were.

**Taking an event away** writes `removed` on its `event` line and on each of its `picture` lines. The `songs` line stays.

## Pictures

The diary keeps a small copy, so large photos are never synced. The original is never moved, changed or named.

- JPEG, longest side at most 2048 px (never made larger), quality 85. Turn it upright by its EXIF orientation, then write
  **no metadata at all**, so no location or camera travels. Lay see-through parts on white.
- The name is a new random UUID. A file is never changed after it is written, so there are no conflicts. Write it to
  `~syncthing~<uuid>.tmp` in the same folder, then rename.
- Keep a private copy of the pictures you make, and publish from it those missing from the folder (when a folder is chosen
  later). Pictures of other devices are read from the folder; no copy is needed.
- Read a picture only when its name is exactly a lowercase UUID and `.jpg`. It comes from another device.
- A line may arrive before its file. Show a placeholder ("Not synced yet"); never treat it as taken away.
- Files are deleted **only by the device named in `from`**, its private and shared copy, once the picture's line or its
  event's line has won as `removed`.
- Tickets that are PDF files are not taken. A screenshot of one is.

## Matching songs to the library

Never stored: libraries differ, so each device matches when it shows the list. With `norm` as for owned discs:

1. The song with `trackId`, if its title is the same (trimmed, without case).
2. Otherwise songs whose `norm(title)` and `norm(artist)` are the same (the event's `artist` when the song has none). Prefer
   one with the same `norm(album)`. Length is not compared. With no artist at all there is no match.
3. No match: show the text as typed, with no Play.

When the person picks a song from their library, save its fields. A typed song has `title`, and `artist` if typed.

## Backups

`diary.jsonl` in a [backup](backup.md): this format, all devices put together, without `removed` lines. A line that is already
here stays as it is. The PC also puts the pictures in, as `diary-pictures/<uuid>.jpg`, up to 256 MB in all, and names those
that did not fit. A restore copies the ones the device does not have.
