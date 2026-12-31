# Pick up where you left off: what the Android app has to do

The desktop side is built (branch `shared-queue`). The queue travels through Navidrome's play queue. There is one queue per server user, so both apps must sign in as the same user. Any other Subsonic client on that account shares the same queue.

## Calls
- Send a fixed client name as `c`, not `DiscusDesktop`. The desktop shows it to the user: "Continue from {c}". Tests used `Discus`.
- If `getOpenSubsonicExtensions` lists `indexBasedQueue` (Navidrome 0.65.0 does), use `savePlayQueueByIndex` and `getPlayQueueByIndex`. Otherwise use `savePlayQueue` and `getPlayQueue`. Both pairs read and write the same queue.
- Save with a form POST: `id` repeated in play order, `currentIndex` (0-based; or `current` = song id in the plain call), `position` in milliseconds.
- Never save with no `id`: that empties the queue.
- Read: `entry` (songs), `currentIndex` or `current`, `position`, `changed`, `changedBy`. The element is `playQueueByIndex` or `playQueue`. With nothing saved it has no `entry`. A missing `position` or `currentIndex` means 0.
- Ids the server does not have are dropped without an error.

## When to save
- Only while playing or paused. Restoring a saved queue at start-up must not save, or it overwrites what the other device left.
- Read the server's queue before the first save after playback starts.
- About 1 s after a change (song, queue edit, pause), every 20 s while playing, and when closing while playing (or within that 1 s of a pause).
- One save at a time, so an older one never lands after a newer one.
- Songs that are not on the server are left out. If the current song is one of them, send the next server song at position 0. If none are on the server, do not save.

## When to offer
- Read on connect, and when the app comes to the foreground while not playing.
- Offer only when `changedBy` is another client, `changed` is not one the user already answered (compare it as plain text), and it is not the song already loaded within 5 s of that position.
- Never replace the queue without a tap. On Continue, keep the received order (do not reshuffle) and start at the index and position.

## Limits
- Shuffle and repeat do not travel.
- If both devices play at once, the last save wins.
