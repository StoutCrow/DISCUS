# Collection stats and Year in music: how each number is counted (version 1)

So that Disctop (PC) and Discus (phone) show the same numbers. Everything is counted from files both apps already share,
except hours played per year, which needs one new file (below).

## Words used here

- `norm(text)`: as for owned discs ([owned-discs.md](owned-discs.md)): letters and digits only, lowercased without a locale.
  For a title whose `norm` is empty, use the text itself, trimmed.
- **Order of names**: compare `norm` of the two, code unit by code unit (C# `string.CompareOrdinal`, Kotlin `compareTo`).
  Never a locale or culture order: the two apps must break ties the same way.
- **A title** is one movie, show or game, however many copies: the rules under "Which game or movie a fact belongs to"
  in [owned-discs.md](owned-discs.md). Only what is on the shelf now counts (owned titles that are not `removed`, and
  Steam games). Facts of a title taken off the shelf are left alone and count again if it is added back.
- **Shown name**: of the copy with the smallest `addedAt` (on a tie, the first by the owned-title key); for a title that
  is only on Steam, Steam's name for the smallest `appId`.
- **Play time** of a title: "Adding up play time" in owned-discs.md. Steam's part comes from the Steam list, so the phone
  has the same hours only while the PC shares its Steam games.

## Collection stats

Opened from Disc collection, on the Movies & TV, Games and Books shelves (books are only in the finished list). Three lists.

| List | What is in it | Order | Length |
|---|---|---|---|
| Most played games | titles of `kind` `game` with play time above 0, with that time | time, most first; then name; then year, unknown first | 10 |
| Best rated movies | titles of `kind` `movie` (shows too, marked "TV show" when any copy has `tv`) with a rating | rating, highest first; then name; then year, unknown first | 10 |
| Finished, by month | titles of `kind` `movie` (shows too), `game` or `book` whose status now is `finished` | below | all |

**Finished, by month.** The month is that of the status `date` (`yyyy-MM-dd`, the day on the person's calendar; no time
zone is applied). Newest month first; in a month the newest day first, then name, then year. A finished title with no
`date`, or one that is not a date, is listed last under "No date". Never use `changedAt` instead: correcting or restoring
a title changes it. A title has one status, so watching or playing it again moves it to the new day; it is not listed
twice.

**Test the kind by name.** Books and the other shelves add `book`, `boardgame`, `console`, `tech`, `card` and `item`. None of them
is a movie or a game. A `book` with `finished` (Read) is listed. A `boardgame` with `finished` is not: it means Played.

## Year in music

The page keeps its name and gains games. A year is offered when it has a play or a game (below). Newest first.

### Music

Plays are the lines of every `history-*.jsonl` and this device's own. One play in two files is counted once: same
`startedAt` and same `title`. A line is already a counted play (half the song or 4 minutes, whichever came first), so
nothing is filtered again. The year and day of a play are those of `startedAt` in the device's local time.

Take the year's plays **oldest first** (equal `startedAt`: by title). That order matters for grouping.

| Number | How |
|---|---|
| Plays | how many |
| Time | sum of `playedMs`, shown as hours and whole minutes, rounded down |
| Days with music | different local dates |
| Songs (count and top 10) | a play joins an earlier song by, in this order: same `trackId` and title; same `mbid`; same title, artist and album with lengths within 3 s. Text is compared trimmed and ignoring case. Most plays first, then the song played latest. Named as its latest play |
| Artists (count and top 10) | grouped by `norm(artist)`; blank artists left out. Most plays, then name. Named as the latest play wrote it |
| Albums (top 5) | grouped by `norm(album)`, blank albums left out. An album title containing `greatest hits`, `best of`, `the essential`, `collection` or `singles` (ignoring case) is also split by `norm(artist)`. Most plays, then album name, then artist. Named as the latest play; its artist line is that artist when all plays share one `norm(artist)`, else "Various artists" |
| Day or month bars | time per day when `From` to `To` is under 31 days apart, else per month, empty ones included |

`From` is January 1, or the first day of the whole history when that is January 8 of the year or later (then the page says
the history starts there). `To` is December 31, or today for the running year, and never before the year's last play.

### Games

A game is in year Y when either holds:

1. it was played in Y by the count below (more than 0 minutes), or
2. its status now is `started`, `finished` or `stopped` and the status `date` is in Y.

Order: minutes played **in Y**, most first; then rating; then name; then year of the game, unknown first. Top 10. Show the
minutes of Y when above 0 ("12 h 5 min"), and the status with its day when it is in Y. **Never show all-time hours as the
year's.**

## Hours played per year: `play-months` (new, version 1)

Play times in the files are totals with no dates, so a PC that reads them writes down how the total grows. Only a PC
writes it; the phone only reads. Sample: [play-months-sample.jsonl](play-months-sample.jsonl).

`DiscusEdits/discs/play-months-<device>.jsonl`, with the file rules of owned discs. First line, then one line a game:

```json
{"type":"discus-play-months","version":1,"device":"<uuid>","name":"PC"}
{"kind":"game","title":"Portal 2","since":"2026-12-26","start":754,"months":{"2027-01":800,"2027-03":910}}
```

| Field | Meaning |
|---|---|
| `kind` | `game`. Skip a line with another |
| `title`, `year` | As shown on the shelf; `year` left out when unknown. Required: `title` |
| `since` | The day this game's total was first written down, `yyyy-MM-dd` |
| `start` | The total then, in minutes. **Not counted as play**: nobody knows when it was played |
| `months` | `yyyy-MM` to the total last seen in that month. A month is left out when the total did not change |

- The total is the title's play time as above, all sources together.
- **A source's first total is not play.** When a source is added or taken away (Steam linked, a second place typed, the
  phone's times arriving), the PC moves `start` and every month by the jump, so no year gains or loses it.
- **Minutes in year Y** = `max(0, end - before)`, where `end` is the total of the latest month up to `Y-12`, and `before`
  that of the latest month before `Y-01`; either is `start` when there is no such month. A game whose `since` is after Y
  has none.
- A line belongs to the title on the shelf with the same `norm(title)` and year. When the shelf has one title of that
  name, any year of the line matches. With files from several PCs, take for each title the line with the earliest `since`
  (on a tie, the larger device id). Do not add them.
- Only games on the shelf are written. When Steam games are on the shelf and the person has turned sharing them off, the
  file is deleted, like the Steam list.
- The page says "Play time is counted from <earliest `since`>". So the first year is short: a game played before that
  day shows only what came after.

## What this cannot know

- Time is put in the month Disctop saw it. Play in the last days of December, first seen in January, counts for the new
  year.
- A typed time that is corrected upward counts as play on the day it is corrected.
- A game whose title is corrected starts again from that day.
