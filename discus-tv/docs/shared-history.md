# Shared listening history, version 1

Discus and Discus Desktop show one listening history for all devices of a person. They meet in a
folder that something else (Syncthing) keeps the same on every device, in both directions.

- The user picks a folder. If it is named `DiscusEdits` the files are in its `history/`, otherwise in
  `DiscusEdits/history/` inside it. In Syncthing it must be Send & Receive on every device.
- Each device has one file:
  `history-<device>.jsonl`. `<device>` is a random UUID, made once per install.
- Only that device writes its file. The others only read it, so there are no conflicts. Files with
  `sync-conflict` in their name are ignored.
- UTF-8, one JSON object per line. The first line says whose it is:
  `{"type":"discus-history","version":1,"device":"<device>","name":"Phone"}`
- Every other line is one play:
  `{"startedAt":1766500000000,"playedMs":183000,"title":"…","artist":"…","album":"…","durationSec":235,"trackId":"…","mbid":"…"}`
  Only `startedAt` and `title` are required.
- A play counts after half the song or 4 minutes, whichever is first. `playedMs` is the real time.
- `startedAt` (Unix time in ms, UTC) and the device identify a play, so reading twice never adds it
  twice. If the same `startedAt` comes again in a file, the last line counts: the song went on.
- `trackId` is the server's id; it only means the same song if the title agrees. `mbid` comes first
  when both sides have it, then `trackId`, then title, artist, album and a length within 3 s.
- Unknown fields and lines that can't be read are skipped, as the last line may still be on its
  way. A file with a higher version is not read.
- A file is the whole truth about its device. Plays that are gone from it are gone for the others;
  clearing the history works that way. If the first line can't be read, the known plays are kept.
- Each device reports only its own plays to the server. Nobody reports the plays of others.
- No server address, user name or password is in these files.

The phone doesn't write `mbid`, and doesn't use it yet. Android's folder access can't replace a
file in one step: the phone adds lines at the end, and writes the whole file only the first time
and after the history was cleared.
