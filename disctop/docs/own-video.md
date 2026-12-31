# Playing movies and shows you own: the shared format (version 1)

A movie or show on the Movies & TV shelf can be tied to a video file the person already has. This says what the PC and the
phone share about it: how far each movie or episode was watched. It adds one new file. Nothing in
[owned-discs.md](owned-discs.md) changes, and an app that does not know this part loses nothing.

Discs are not copied and nothing is downloaded.

## What is shared and what is not

| | Where |
|---|---|
| That a movie or show was watched, and on which day | the `status` fact in `title-notes-` ([owned-discs.md](owned-discs.md)), as before |
| The place in a movie or episode, and which episodes were watched | the new `watch-` file below |
| **Which file belongs to a title** | on each device only. A path means nothing elsewhere, and it is private: never write it in a shared file or a backup |

## The file

`DiscusEdits/discs/watch-<device>.jsonl`, one per device, with the file rules of owned discs: a device writes only its own
file and reads all the others; UTF-8 without BOM; written whole to `~syncthing~watch-<device>.tmp`, then renamed; skip
`sync-conflict` files; keep a private copy and publish from it. Sample: [watch-sample.jsonl](watch-sample.jsonl).

```json
{"type":"discus-watch","version":1,"device":"<uuid>","name":"PC"}
{"kind":"movie","title":"Blade Runner","year":1982,"seconds":2710,"of":7020,"changedAt":1798070400000}
{"kind":"movie","title":"Fargo, season 1","year":2014,"episode":"s1e3","of":3180,"watched":true,"changedAt":1798070401000}
```

| Field | Meaning |
|---|---|
| `kind` | `movie`, also for a show. Required |
| `title`, `year` | The movie or show, as in its own line. `title` is required, `year` left out when unknown |
| `episode` | Which episode (below). Left out for a movie |
| `seconds` | The place, in whole seconds from the start. Left out when there is none to go back to |
| `of` | Length of the video in whole seconds. Required with `seconds`; left out when it is not known, as for an episode only marked by hand |
| `watched` | `true` when it was watched to the end, or the person marked it so. Left out otherwise |
| `changedAt`, `removed` | As for owned discs |

- The same line is `kind + "|" + norm(title) + "|" + year + "|" + episode`, with `norm` as for owned discs. The largest
  `changedAt` wins whole.
- A line belongs to a title by the rules under "Which game or movie a fact belongs to" in owned-discs.md. Save with the
  year of the title, when it has one.
- Both `seconds` and `watched` can be there: an episode watched before and now being watched again.
- Keep lines and fields you do not know.

### Episodes

`episode` comes from the name of the file, so two devices with the same show agree without sharing a path. Take the file
name without its extension. The first of these that is found counts, ignoring case:

1. `s`, 1 or 2 digits, an optional space, dot, `_` or `-`, `e`, 1 to 3 digits, with no letter or digit before it and no digit
   after it: `Fargo.S01E03.mkv` is `s1e3`.
2. 1 or 2 digits, `x`, 2 or 3 digits, not touching other letters or digits: `Fargo 1x03.mp4` is `s1e3`. `x264` and `x265` name a
   kind of file, not an episode.
3. Otherwise `norm` of the whole name: `Pilot.mkv` is `pilot`. When that is empty, the name itself, trimmed. When two files of the
   show get the same one, `norm` of the name of the folder each is in goes in front: `Season 2/Episode 1.mkv` is `season2episode1`.

Digits here are 0 to 9. When two files still are the same episode, only the first is shown.

Numbers are written without leading zeros. A file that holds two episodes (`S01E03E04`) is known by the first.
Order: season and episode by number first, then the others by path, with numbers inside names compared as numbers.

### A place counts only in the same cut

Use a line's `seconds` only when its `of` is within 60 seconds, or 1 percent when that is more, of the length of the video
here. Otherwise start at the beginning: another cut has its scenes elsewhere. `watched` counts whatever the length.

## What playing changes

Playing saves by itself. Nobody has to press anything.

| When | `watch-` line | `status` fact of the title |
|---|---|---|
| Playing passes 60 seconds | | `started` with today, when there was no status, or `planned` or `stopped` |
| Pause, stop, leaving the page, closing the app | `seconds`, when over 60 | |
| The end is reached | `watched`, and no `seconds` | below |

- **The end** is the last 5 percent of the video, but at most its last 5 minutes. Credits are often not watched.
- A movie that reaches the end gets `finished` with today, unless it is `finished` already. Watching it again keeps the first day.
- A show gets `finished` when every episode in its folder on that device is watched. Otherwise it stays `started`.
- Before the first 60 seconds nothing is saved, so a wrong click leaves no trace. An older place stays.
- **Save at those moments, not while it plays.** Every write is a file to sync. Keep the place on the device itself every
  10 seconds or so, in case the app is cut off.
- Marking one episode as watched writes `watched`; taking the mark off writes `removed`.
- When a title or year is corrected, save its lines under the new one too, as with its other facts.
- Watching stays out of the listening history, scrobbles and likes.

## Where it shows

- **On the title's own page**, which opens from its case: Play, or "Resume at 45:10" with "Start over" beside it. A show lists its
  episodes, with a tick on the watched ones. Play goes on with the episode whose line changed last when it has a place, else with
  the next one after it that is not watched.
- On the shelf, a title that was begun says how far.
- One thing plays at a time: a video stops the music, radio or podcast, and those stop the video.

## Videos on the server

Not decided, and nothing is built for it. From the PC, the server answers only for Windows file sharing. The music server
(Navidrome) serves music, not video.

- **PC:** a file on a shared folder (`\\server\share\...`) can be picked like any other. Nothing more is needed.
- **Phone and iPhone:** they need a server program that checks who asks, can jump to any place in a file and can convert what
  the phone cannot play. That is the person's choice, as it means a new program on the server and a folder for it.
- **Until then the phone plays files that are on the phone**, picked by the person, and shares places and statuses as above. When
  a server is chosen, how to reach it gets its own part here. The lines above stay as they are: they name no file and no server.
