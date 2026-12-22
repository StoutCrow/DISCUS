# What the sync can see of a server's ratings

> **With "Keep the library on this device" on**, and once the first full copy is done, the limits below
> mostly go away: the copy lists every song, so un-starring done elsewhere arrives, and every copied
> song's rating is read. Ratings changed in another client can still take up to a week to show, because
> that is how often every album is fetched again (`LibrarySync.kt`, `LibraryMirror.kt`). The rest of this
> page describes the sync without that copy.

The rating sync compares three values per song: the last value both sides agreed on, the value on
this device, and the value the server reports now. The server side comes from
`StarredSnapshotSource`, so this is what it can and cannot see.

## What it sees

- Every song the user has **starred** on that server, with its `userRating` (`getStarred2`). A
  change made in another client to a starred song arrives as a pull.
- Songs the app has **already shown** on this device with a rating (from that server's cached
  song table, at most 5000 rows, no network). They are reported with the rating only
  (`starred = null`), so their star state is never pushed or pulled from this source. Cached
  songs without a rating are left out.

## What it does not see

- Songs that are **rated but not starred and never opened on this device**. Subsonic and
  OpenSubsonic have no call that lists a user's rated songs:
  - `getAlbumList2 type=highest` ranks *albums* by average rating, not by this user's rating of
    songs, and returns albums, not songs.
  - Reading `userRating` of every song needs `getAlbum` per album: a crawl of the whole library.
    It is not done (thousands of requests and a lot of battery on a big library).
- **Un-starring** done in another client: a song that is no longer starred is simply missing from
  `getStarred2`, and a missing song is never read as "unstarred" (it could be a paging gap or a
  deleted song). The device keeps its star until the user changes it.

## Known risk of the cached part

A cached rating has no time stamp. If a song was cached with rating 3, then rated 5 on this
device and synced (base = 5), and the cache still says 3, the three-way merge sees "the server
changed 5 to 3" and would pull the old value. The cache is refreshed whenever the user opens the
album or a playlist with that song, which narrows the window but does not close it. The Preview
screen lists every planned import before anything is written, and each run can be undone.

## If a cheaper call appears

A server that offers a list of the user's rated songs (an OpenSubsonic extension, or a smart
playlist such as "rated 1 or more") can be read through the same `RemoteSnapshotSource`
interface: return its songs with `ratingReported = true` and `starred = null`.
