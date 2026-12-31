# Mixtapes: the shared format (in made version 1)

A mixtape is a list of songs on two sides, each no longer than half a real tape, with a cover. Disctop (PC) makes them.
Discus (phone) reads and plays them; it does not change them. Sample: [made-sample.json](made-sample.json).

## Files

- `DiscusEdits/made/made-<device>.json`, one per PC. This is the file that already carries transitions and smart playlists
  (`"type":"discus-made","version":1`). Mixtapes are one more array in it, `mixtapes`, and playlists made on the PC without a server one more, `playlists` (`{"id", "name", "changedAt", "songs": [song, ...]}`). The version stays 1: a reader that
  does not know the array ignores it.
- `DiscusEdits/tapes/tape-<id>-<8 hex digits>.jpg`, the covers. A changed cover gets a new name, so a name always means the
  same picture and can be cached by it. The PC deletes the old one.
- Both are written to a `~syncthing~*.tmp` name first and then renamed.
- **The phone writes to neither.**
- No file path, server address, user name or password goes in.

A file with no `mixtapes` array has no mixtapes. When the PC cannot read its own mixtapes, it leaves the file as it was.

## A mixtape

| Field | Type | Meaning |
|---|---|---|
| `id` | string | Stays the same when the tape is renamed or changed |
| `name` | string | Shown as typed. Never empty |
| `note` | string | One line for the cover. May be empty |
| `minutes` | number | The whole tape: 46, 60, 90 or 120. **Each side holds half**, so `minutes * 30` seconds |
| `color` | string | `#RRGGBB`, the shell of the cassette |
| `cover` | string | File name in `DiscusEdits/tapes`. Left out when there is none |
| `changedAt` | number | When it was last changed, ms since 1970 UTC |
| `sideA`, `sideB` | array | The songs in playing order. May be empty |

A song has the fields the other parts of the file use: `title`, `artist`, `album`, `durationSec`, `trackId`, `mbid`. Match it
to the library by the rule the transitions use. `trackId` is the server's song id and is left out for a file on the PC.

Ignore fields you do not know. Read any `minutes` above zero, not only the four above. Skip a mixtape without an `id` or a
`name`. If two files hold the same `id`, the one with the larger `changedAt` wins whole.

## The cover

A portrait JPEG, 640 by 1000, like the card in a cassette case. The name and the note are already drawn on it.

- Refuse a `cover` that has a `/`, a `\` or a `..` in it, or does not end in `.jpg`.
- The picture can arrive after the JSON, or not at all. Until it is there, show a plain card in `color` with the name.

## Playing

1. Find the songs. Leave out the ones that are not there, and say how many: "2 songs are not on this phone".
2. Queue side A, then side B, with shuffle and repeat off. Side B follows by itself, as on a deck with auto reverse.
   "Play side B" queues the same songs and starts at the first one of side B.
3. Do not add similar songs behind a tape. It ends when it ends.

On the cassette deck, while the queue still starts with the songs of the tape in their order:

| Part | Shows |
|---|---|
| Shell | `color` |
| Label, first line | `name` |
| Label, second line | `Side A` or `Side B` |
| Reels | how far through the **side** it is, not the song |
| Display, seek bar | the song, as always |

The place on the side is the length of the side's songs before this one, plus the position in this one. Divide it by the
larger of `minutes * 30` and the length of the side's songs, so a side that is not full does not wind to the end. Count only
the songs that were found. The seek bar still moves within the song.

A side can be longer than its half: that happens when a full tape is changed to a shorter one. It plays to its end.
