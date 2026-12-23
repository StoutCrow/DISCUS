# Song info edits: from the phone to Discus Desktop

Status: design note, nothing built. Written 2026-12-22.

## What exists today

The phone can look up a song on MusicBrainz after an explicit tap (exact release date, first
release date, contributors, alternate covers from the Cover Art Archive). It only shows the
answer. It saves nothing, and it never changes a music file or the server.

The goal here is the next step: let the user accept some of that information on the phone and
have Discus Desktop, which owns the local files, apply it safely.

## Principles

1. **The phone never writes music files or the Subsonic server.** Navidrome does not take
   tag edits over the Subsonic API, and the phone usually holds only a cache.
2. **Edits are suggestions until the desktop applies them.** The desktop is the only writer
   of local files, and only after the user has seen a preview.
3. **Everything is undoable.** The desktop keeps what it replaced.
4. **Nothing is sent anywhere without a tap.** No background lookups on either device.

## The phone side: a private overlay

The phone keeps accepted edits in its own small store (a Room table or one JSON file in the
app's private storage), never in the music library:

| field        | meaning                                                       |
|--------------|---------------------------------------------------------------|
| key          | MusicBrainz recording id when known, else artist+title+album  |
| path, hash   | server path and, when known, a content hash of the file       |
| fields       | only the accepted ones: date, first release date, credits, cover url, lyrics id |
| source       | MusicBrainz release or recording id the values came from      |
| createdAt    | when it was accepted                                          |

The overlay also lets the phone show the accepted values in its own UI straight away, without
touching the server copy.

## Hand-over options

**A. Edit pack file, moved by Syncthing (recommended).**
The phone writes one small JSON file per batch, for example `DiscusEdits/2026-12-22T1930.edits.json`,
into a folder that Syncthing already syncs to the PC. The desktop watches that folder.
- Pros: no server changes, works offline, no new accounts, easy to inspect and delete, the PC
  does not need the phone online at the same moment. Fits the existing music-folder sync.
- Cons: needs Syncthing set up for that one folder; two copies of the file exist until the
  desktop archives the old one.

**What Oliver would have to add for A (nothing has been changed):** today's `music` folder is
one-way, PROXIMA to ERIDANI, so it cannot carry edits back. A second, separate Syncthing folder
is needed that syncs phone to Proxima:
- a new folder on the phone, for example the app's `DiscusEdits` folder, set to **Send & Receive**;
- the same folder on Proxima, also **Send & Receive**, which the desktop watches. The listening
  history of the PC goes back to the phone through it (see `shared-history.md`);
- the phone folder must be reachable by the Syncthing Android app. The app's own external files
  directory (`Android/data/<app id>/files/DiscusEdits`) is often blocked on newer Android, so
  either pick a folder Syncthing can read, or use the app's Share action and move the pack by hand.
Until then, the manual Share/export route works with no Syncthing change at all.

**B. Through the Subsonic server.**
Store the pack as a playlist comment, a bookmark or a custom field.
- Pros: nothing extra to install.
- Cons: Navidrome has no place for arbitrary data; any workaround is fragile, size limited and
  may be wiped by a server update. Not recommended.

**C. Direct push over the local network.**
The phone sends the pack to a small listener in Discus Desktop.
- Pros: instant.
- Cons: both devices must be online and reachable, needs pairing and an open port. More to go
  wrong, more to secure. Possible later as a convenience on top of A.

**Recommendation: A.** One pack file format, documented below, so C can reuse it later.

## Edit pack format (version 1)

```json
{
  "version": 1,
  "createdAt": "2026-12-22T19:30:00Z",
  "device": "phone",
  "edits": [
    {
      "match": { "musicBrainzRecordingId": "â€¦", "path": "Artist/Album/01 Song.flac", "sha256": "â€¦" },
      "set": {
        "releaseDate": "1999-05-17",
        "firstReleaseDate": "1999-05-17",
        "credits": [ { "name": "â€¦", "role": "producer", "musicBrainzId": "â€¦" } ],
        "coverUrl": "https://coverartarchive.org/release/â€¦/â€¦.jpg"
      },
      "source": { "release": "â€¦", "recording": "â€¦" }
    }
  ]
}
```

Unknown fields are ignored, so the format can grow. The pack holds suggested values and
source ids, never audio and never credentials.

## The desktop side: preview, apply, undo

1. **Find the file.** Match by MusicBrainz recording id if the file has one in its tags, else
   by `sha256`, else by relative path plus artist and title. If more than one local file
   matches, or none, the edit is listed as "needs a decision" and nothing is applied.
2. **Preview.** A list shows each song with old and new values side by side (date, credits,
   cover), each row with a checkbox. Nothing is pre-checked for destructive changes such as
   replacing an embedded cover.
3. **Apply, sidecars by default.** Lyrics, covers and credits are written as sidecar files beside
   the songs (for example `Song.lrc`, `cover.jpg`, `Song.credits.json`). That never touches the
   audio files. Changing a file's own tags or its embedded cover is a **separate opt-in** per
   batch, off by default. Only rows the user ticked are applied. Before writing tags or an embedded
   cover, the desktop copies the original tags (and the old embedded cover, if it is replaced)
   to an undo store, for example
   `%APPDATA%\DiscusDesktop\undo\<date>\<hash>.json` plus the old image. Then it writes tags
   with the tag library it already uses, atomically (write a temp copy, verify it reads back,
   swap).
4. **Undo.** One button per batch restores the saved tags and cover. The undo store is kept
   until the user clears it.
5. **Archive.** An applied pack moves to `applied/`; a declined or failed one stays visible
   with the reason.

## Conflicts

- **File changed since the edit** (hash differs): treated as a new file, goes to "needs a
  decision".
- **Same field edited on both devices**: the desktop shows both values and the user picks;
  newest wins is never assumed.
- **Local file already has a more exact value** (for example a full date vs. a bare year): the
  row is flagged, not applied by default.
- **Read-only or open file**: skipped with a message; the pack stays pending.

## What is never written

- No audio data is changed. By default only sidecar files are written; tags and the embedded
  cover change only when the user opts in for that batch.
- No server, Navidrome database or library path is written to.
- No MusicBrainz account, password, token or contact address is stored in a pack.
- No file outside the configured music folder.
- Nothing is applied without the preview step, including for packs that look identical to ones
  applied before.

## Open points

- Which tag fields hold exact dates in each format (ID3 `TDRC`/`TDOR`, Vorbis `DATE` /
  `ORIGINALDATE`, MP4 `Â©day`) needs checking against the desktop's tag library before building.
- Credits stay in a sidecar JSON per song in the first version; tag support for
  producer/composer/instrument credits differs by format.
- The real MusicBrainz contact must be chosen before any live lookup works, on both devices.
