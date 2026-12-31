# One song, two copies

A song that is on the server and in the music folder is listed once. `SongCopies` decides which songs those are; every list in
`LibraryService` goes through it, so a new view gets it for free as long as it asks the service and compares with
`UnifiedLibrary.DedupeKey`. Nothing is moved, changed or deleted on either side.

## When two copies are one song

- Title, artist and album are the same: letters and digits only, any case, accents however they are written. `[Unknown Artist]`
  and `[Unknown Album]`, which Navidrome puts where a file has nothing, count as nothing.
- The lengths are within 1.5 seconds (a server gives whole seconds).
- One is not marked explicit while the other is marked clean.
- Without an artist, the files must have the same number of bytes.

A pair with the same title and length whose other tags differ is joined only when the bytes are the same number, or when album and
first artist agree ("Eminem" and "Eminem • Dido"), and only when there is one such song on each side.

So a live version, a remix, a remaster, another album or another length stays a song of its own, and so does anything doubtful.

## What the joined song shows

- The row is the server's while the server answers, and the file's without it. Its source reads "Both".
- A heart, rating or like on either copy counts for the song. A change goes to the server, and what this PC had is then taken off,
  so that a change made on the phone is not undone here.
- Plays of both copies are plays of one song. A smart playlist takes the higher of this PC's and the server's count, never the sum.
- Lyrics, also those timed by hand, are found under either copy.
- The copy that plays is the one chosen in Settings or in the song's menu; if it cannot be opened, the other one plays.
- When one copy goes away, its heart, rating, like and play count stay with the other until it is back.

`song-copies.json` in the settings folder holds the server's song list (no addresses) and what was kept. It is made anew from the
server at each connection. Pairs the user split are in `settings.json` as `SplitSongs`, "server id|path".

The phone app groups its history by its own rule and does not read any of this.
