# Local SD-card library: design note

> A design record. Three things turned out differently from the plan below:
>
> - The card is scanned each time the Library home opens. The `ContentObserver` was not built.
> - Card songs can be starred and rated. That data lives in `discus-overlay`, not in the scan's table.
> - Playlist files on the card are found too, and other files can be imported.
>
> For how it works now, see [Developing](DEVELOPING.md).

Status: implemented (scan, SD catalog, search and artist/album/track browse via `UnifiedLibraryRepository`; app renamed Discus). Also done: SD tracks merged into a server album's track list, genre (first page), starred (device-local stars) and random lists; source badge; cover art from embedded tags or cover.jpg; Simple/Complex mode (util/UiMode.kt). Known limit: Android 11+ scoped storage hides image files from `File.listFiles()`, so folder/cover images are looked for there first and then through MediaStore (`SdCoverArt`, by file name and parent folder; needs the images permission READ_MEDIA_IMAGES). Without that permission, or for images MediaStore has not indexed (e.g. folders with a .nomedia file), only embedded tag art shows. Scope: tasks 1, 3, 4 from the brief (local scan, SD-card downloads, unified view). Task 2 (streaming) is unchanged.

## What the codebase already has

- **Offline download index** (`data/LocalMediaCatalog.kt`): Room table `local_media_catalog`, keyed by `(sourceServerId, remoteTrackId)` -> `localPath`. Populated by `DownloadManager` whenever a track finishes downloading or gets pinned/unpinned. This is an index of *app-downloaded* files, not of arbitrary files on the device. `OfflineMusicService` reads it for search/genres/random when the server is Offline.
- **SAF-based storage root** (`util/Storage.kt`, `util/FileUtil.kt`): `Storage.mediaRoot` resolves to either the app's private `getExternalFilesDir()` (default) or, if `Settings.customCacheLocation` is true, a SAF tree URI (`Settings.cacheLocationUri`) picked by the user in Settings. **This means downloading to the SD card is already supported generically** — the user picks any folder via SAF, SD card included. Task item 3 is therefore mostly a verification + UX task (confirm it still works, maybe surface the SD volume as a suggested target), not new plumbing.
- **Online/offline switch** (`data/ActiveServerProvider.kt`, `service/MusicServiceFactory.kt`): one `MusicService` implementation is active at a time — `RESTMusicService` (wrapped in `CachedMusicService`) when online, `OfflineMusicService` when offline (explicit or automatic, e.g. on transport failure). This is a *mode switch*, not a merge. It is the wrong extension point for "unified view": we don't want a mode, we want both sources visible together while online.
- **Per-server metadata DB** (`MetaDatabaseRegistry`, `MetaDatabase`): one Room DB per server id (id `0` = offline/local). `ArtistDao`/`AlbumDao`/`TrackDao` cache server metadata; `LocalMediaCatalogDao` lives in the same DB.

## What's new: scanning the SD card's own music

The brief wants files already on the SD card — not downloaded by this app — browsable alongside the server library. That's a different data source from everything above.

- **Scanner**: use `MediaStore.Audio.Media`, not `java.io.File`/SAF tree walking. On API 31+ this needs `READ_EXTERNAL_STORAGE` (33+: `READ_MEDIA_AUDIO`), already grantable without SAF folder picking. Query `MediaStore.VOLUME_EXTERNAL` and use `MediaStore.getExternalVolumeNames(context)` to find the SD card's own volume name (distinct from the internal `external_primary`) — this is how we isolate "music on the SD card" from internal storage or app-downloaded files, per the brief's "separate from anything downloaded by the app".
- **New Room table**: `sd_card_catalog` (new DAO `SdCardLibraryDao`), separate from `local_media_catalog`. Columns mirror what MediaStore gives for free: `mediaStoreId`, `volumeName`, `_data` path, title/artist/album/genre/track/disc/duration, plus `artistSort`/`albumSort`/`titleSort` like the existing catalog (reuse the same `normalized()` helper). Scanning paginates the `Cursor` (don't materialize the whole table in memory — relevant given the A11's 1.8 GB RAM) and upserts in batches; a full rescan is triggered manually (Settings action) and opportunistically via a `ContentObserver` on the SD volume's audio URI, not on every app launch.
- **ID namespace**: SD tracks get a synthetic id `local-sd:<volumeName>:<mediaStoreId>`, so it can never collide with a `(sourceServerId, remoteTrackId)` pair or a server's own track id.

## Unified view

Build a small `UnifiedLibraryRepository` that queries both sources and merges by normalized sort keys (artist/album/title), not by exact string match (handles casing/whitespace differences between tags and server metadata). Each resulting `Track`/`Album` gets a `source` marker — `SERVER`, `LOCAL_SD`, `DOWNLOADED`, or a combination — so the UI can badge "on this device" without hiding anything. This plugs in below `GenericListModel`/`ArtistListModel`/`TrackCollectionModel` (the `fragment/*ListFragment.kt` + `model/*.kt` pair pattern Ultrasonic already uses): the models call the repository instead of `MusicServiceFactory.getMusicService()` directly for the views the brief wants unified (artist/album/track browse, search). Playback, playlists, jukebox etc. are untouched.

This is additive to, not a replacement for, the existing online/offline switch: when the server is reachable, the unified view shows server + local-SD (+ downloaded) together; when offline, it's local-SD + downloaded only (today's `OfflineMusicService` behavior, now also including SD-card-native files it currently can't see).

## Playback path

`Track.path` already overrides the stream URL when a local file exists (see `OfflineMusicService.catalogTrack`: catalog rows get `path = entry.localPath`, and the player picks a local file over a stream URL when `path` is set — need to confirm the exact check in `PlaybackService`/`QueueAwarePlayer` before wiring this up, but the pattern is established). SD-card tracks follow the same rule: their `path` is the MediaStore `_data` path (or a `content://` URI if scoped storage ever requires it on a future API level), so the existing "local file wins" logic in the player needs no new branch — it only needs SD tracks to arrive with `path` already populated, same as catalog tracks do today.

## What this does *not* change

- `RESTMusicService`, `SubsonicAPIClient`, streaming — untouched (task 2).
- `DownloadManager`/`local_media_catalog` — untouched; SD-card scanning is a separate table and a separate scanner, never writes into it.
- The existing online/offline mode switch in `ActiveServerProvider`/`MusicServiceFactory` — untouched; the unified view is a new layer on top, not a replacement.

## Questions asked at the time (all settled)

The Koin module, the Settings switch and the name Discus with its own app ID were all adopted.

1. OK to add a new Koin module (`LocalLibraryModule`) registering the scanner + `SdCardLibraryDao` + `UnifiedLibraryRepository`, following the existing `applicationModule` pattern?
2. OK to gate the SD scan behind a Settings toggle (default on, since the brief wants it as a core feature) plus the runtime audio permission prompt?
3. Confirm app name stays placeholder (`applicationId` distinct from `org.moire.ultrasonic`, label "Discus" for now) given the naming collision with the existing desktop Supersonic client — final name TBD separately.
