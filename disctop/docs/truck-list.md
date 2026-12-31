# Truck list: the shared format (version 1)

Pick playlists and albums in Disctop (PC). Discus (phone) downloads them from the music server on Wi-Fi, for listening
without a network, and reports what is ready, what failed and how much space it takes. The two only meet through the synced
folder. Samples: [truck-picks-sample.jsonl](truck-picks-sample.jsonl), [truck-status-sample.json](truck-status-sample.json).

## Files

In `DiscusEdits/truck/`:

| File | Written by | Holds |
|---|---|---|
| `picks-<device>.jsonl` | each PC | what was picked there, and what was taken off |
| `status-<device>.json` | each phone | what that phone has, and how it is doing |

- **A device writes only its own file** and reads the others. `<device>` is the id it already uses in `DiscusEdits/history`.
- UTF-8 without BOM. Write the whole file to `~syncthing~<name>.tmp` in the same folder, then rename it.
- Skip files with `sync-conflict` in the name, and files whose `type` or `version` is not the one below.
- Ignore fields you do not know. All times are ms since 1970 UTC, all sizes are bytes.
- **No server address, user name, password, file path or error text goes in.** An error text can hold the server address, so
  failures have fixed words (below).

Every phone that reads the folder downloads every pick. Choosing picks per phone is not part of version 1.

**Which server:** the ids are those of the music server the PC is signed in to. The files do not say which one that is. The phone
looks them up on the server the person chose for the truck list there. If that is another server, every pick comes back
`notFound`, and Disctop says so.

## Picks

The first line:

```json
{"type":"discus-truck","version":1,"device":"<uuid>","name":"PC","count":3}
```

`count` is the number of lines after it. A file with fewer whole lines (lines that are complete JSON) is cut off: treat it as one
that cannot be read.

Each line after it is one pick:

| Field | Type | Meaning |
|---|---|---|
| `kind` | string | `playlist` or `album`. Skip others |
| `id` | string | The server's id for it, as in `getPlaylist` and `getAlbum`. Exact, case matters |
| `name` | string | Its name when it was picked, to show |
| `artist` | string | Albums only. May be left out |
| `addedAt` | number | When it was picked. Download in this order, oldest first |
| `changedAt` | number | When it was last picked or taken off |
| `removed` | true | Taken off the list. Left out otherwise |

One pick is `kind` plus `id`. When several files have it, the line with the largest `changedAt` counts; on a tie the one
without `removed`, then the larger device id. Lines with `removed` stay in the file. A device that changes a pick writes
`changedAt = max(now, the line that counts + 1)`, so a clock that is wrong does not block it.

### Only a `removed` line takes music off the phone

- A picks file that is missing, cut off or unreadable: use what was last read from it.
- A pick that no file mentions any more, with no `removed` line: keep its songs, stop updating it, and keep it in the status.
  Disctop then offers to take it off, which writes the `removed` line.

## What the phone does

At each check, in this order:

1. **Read the picks.**
2. **Take off** what is `removed`. Delete a song only when the truck list downloaded it and no other pick needs it. Never
   delete the phone's own copies (below). Leave a song that is playing for the next check.
3. **Ask the server** for the songs of every pick, every time: a playlist can change. Fetch the new songs, delete the ones
   that left it by the rule above. **A request that fails is not an empty playlist**: keep everything as it is. Only a good
   answer with no songs means empty.
4. **Download** what is missing, only on an unmetered network, in the order of `addedAt`.
5. **Write the status.**

**The phone's own copies** are songs the person downloaded there, songs that smart downloads or "keep downloaded" fetched, and
songs that are on the phone as files of their own. They count as ready, they do not count in the bytes, and the truck list
never deletes them.

**A song the person deletes on the phone** is not fetched again for that pick, and counts in `skippedCount`. Picking it again in
Disctop gives the pick a newer `changedAt`, and then the phone fetches all of it.

When the server answers that a pick does not exist (Subsonic error 70), keep its songs, report `notFound`, and keep them
until the pick is `removed`. A sign-in error or no answer is not that.

**A full phone:** stop before less than 1 GB is free. Delete nothing to make room. Report `full` and go on by itself when
there is room again.

**Check** when the app opens, when an unmetered network comes, and about once a day. The phone cannot watch the folder while
Discus is closed, so a new pick can wait until then; Disctop says to open Discus. Write the status after each check, even
when nothing changed, because `checkedAt` tells the PC that the phone is alive. While it downloads, write at most once a
minute.

## Status

One JSON object:

| Field | Type | Meaning |
|---|---|---|
| `type`, `version` | | `discus-truck-status`, `1` |
| `device`, `name` | string | The phone's id, and a name to show such as its model |
| `checkedAt` | number | When the phone last read the picks |
| `state` | string | The phone as a whole, below |
| `totalBytes` | number | What the truck list takes on the phone. **A song in two picks counts once**, so this can be less than the items together. The phone's own copies do not count |
| `freeBytes` | number | Free on the phone. Left out when not known |
| `needBytes` | number | With `full`: about how much more room the rest needs. Left out when not known |
| `items` | array | One for each pick the phone knows and has not finished taking off |

| `state` | Meaning |
|---|---|
| `idle` | Nothing to do |
| `downloading` | Busy now |
| `waitingForWifi` | There is more to download, and no unmetered network |
| `full` | There is more to download, and no room |
| `noServer` | The server does not answer |
| `signedOut` | The phone is not signed in, or the login is refused |
| `off` | Truck list is turned off on the phone |

Each item:

| Field | Type | Meaning |
|---|---|---|
| `kind`, `id` | string | As in the pick |
| `name`, `artist` | string | As the server names it now |
| `changedAt` | number | The `changedAt` of the pick line the phone acted on. An older one than in the picks means it has not seen the change |
| `songs` | number | How many songs it has on the server |
| `ready` | number | How many of them play without a network. The phone's own copies count |
| `skippedCount` | number | How many the person deleted on the phone. They are in `songs` and not in `ready`. Left out for none |
| `bytes` | number | What its songs from the truck list take, also when another pick shares them |
| `readAt` | number | When the server last gave its songs. Left out when it never did |
| `notFound` | true | The server says it does not exist |
| `failedCount` | number | How many songs failed. Left out for none |
| `failed` | array | At most 20 of them: `title`, `artist`, `reason` |

`reason` is `notFound` (the server does not have the song any more), `server` (the server gave an error), `file` (what
came could not be used or saved) or `other`. A song that failed is tried again at the next check. A song that only waits
for Wi-Fi or room has not failed.

Show a `state` or `reason` you do not know as a general one, and a number below zero as none.

## What Disctop shows

| When | It says |
|---|---|
| No status file | No phone has reported yet |
| `checkedAt` more than 3 days ago | Has not checked in for N days, and that what it shows is from then |
| A pick with no item, or an item with an older `changedAt` | The phone has not seen this yet. Open Discus on the phone |
| `ready` + `skippedCount` = `songs` | Ready, and how many were left out |
| Every pick the phone has seen is `notFound`, and the PC does find them | The phone may be using another music server |
| A `removed` pick that is still an item | Comes off the phone at its next check |
| An item no picks file mentions | Still on the phone, with a button to take it off |

A `checkedAt` in the future counts as now.

**What can be picked:** playlists and albums on the music server. A smart playlist, a playlist kept on the PC and music that
is only in a folder of the PC cannot: Disctop says so where it would be picked. An album that is partly on the server can be
picked, and Disctop says how many songs stay behind.
