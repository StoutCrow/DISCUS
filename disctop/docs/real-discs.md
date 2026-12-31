# Play a real disc: the shared rules (version 1)

The user puts a record, CD or tape they own on their own player and picks it in the app. The app makes no sound. It
follows the disc on a clock, shows the lyrics and liner notes, and counts what was heard. Disctop (PC) does this now;
Discus (phone) can follow the same rules.

**There is no new file and no new field.** A song heard from a real disc is an ordinary line in the device's own
listening history file (`DiscusEdits/history/history-<device>.jsonl`, version 1), so every device already reads it.
Which discs are owned comes from [owned-discs.md](owned-discs.md).

## The songs and the sides

1. The pressing on MusicBrainz: the disc's `releaseId` when it is known. Otherwise the release with exactly this artist
   and album whose media are all of the disc's format, official ones first, then the number of songs closest to the
   library's, then the oldest.
2. Sides of a record or tape are the letters in its track numbers (`A1`, `B2`). A CD has one side for each disc.
3. A song that is in the library is **the library's song**: its title, artist, album, length, `trackId` and `mbid` go in
   the history, so the play joins the plays of the digital one. Match by title without its edition, each library song
   once. When both lists are equally long, an unmatched title takes the library song in the same place.
4. A song that is not in the library is written with the title, artist, album, length and recording `mbid` from
   MusicBrainz, and **no `trackId`**.
5. When the pressing cannot be found, use the library's album in its own order as one side. Do not guess where the side
   ends: the user says "The side ends here".

Looking a pressing up sends the artist and album, or the release id. It follows the same on/off setting as liner notes.

## The clock

- The user starts a side, or any song on it, when they hear its first note.
- Time that passes while the disc runs moves the place in the song **and** the time played. Moving the place (earlier,
  later, "I hear this line now", "The next song starts now") never adds or takes away time played.
- At the end of a side the clock stops and asks for the next side. It never runs on by itself, so a disc left alone
  counts one side at most. When the sides are not known the whole album is one side until the user says where it ends,
  so the app asks for that while the disc runs.
- A song of unknown length runs until the user says the next one starts.
- When more than 10 seconds pass without the app running (the device slept), the disc is paused where it was and the gap
  counts for nothing.
- The app's own music pauses when a disc starts. When music, radio or a podcast starts in the app, the disc is paused.
- The timing offset in the lyrics settings is not used: it corrects the device's own sound output.

## What counts

- The usual rule: half the song or 4 minutes of time played, whichever is first; 4 minutes when the length is unknown.
- `startedAt` is when the song began on this disc. `playedMs` is the time really played, written again when the disc is
  paused, moves on or stops.
- **One play for each time a song is heard.** These go on with the same play: pausing, moving the place, moving over the
  edge of a song and back, starting the song that is already running again, and picking another song by mistake and going
  back within 15 seconds.
- These start a new play: picking another song, and starting a side.
- A song the server knows is scrobbled once, by the device that followed the disc, at the moment it counts and only when
  scrobbling is on. Other devices count the line and send nothing, as for every line of the history.

Known limits:

- Following the same disc on two devices at once counts it twice. Follow it on one.
- A record whose sides are not known, left alone after its first side, goes on counting songs of the other side.
