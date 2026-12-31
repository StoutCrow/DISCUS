# Likes, dislikes and hearts, version 1

Discus (phone) and Disctop (PC) must save these the same way.

## States

Every song is in exactly one state: **none**, **liked**, **disliked** or **hearted**.

- **Heart is the favorite that already exists** (the Subsonic star). Nothing is migrated, and every
  song that is a favorite today is hearted.
- 1 to 5 star ratings are a separate thing. Liking, disliking and hearting never read or write them.

## Rules

- **Reading:** a starred song is hearted, whatever else is saved about it (another client can star a
  song without knowing about these rules). A song that is saved as both liked and disliked is
  disliked.
- **Like / dislike:** pressing the one that is on turns it off. Pressing the other one switches: take
  the old mark off first, then add the new one, so that a failure leaves the song with none.
- **While hearted, like and dislike are not offered** (hidden or disabled). A mis-tap on dislike must
  not remove a favorite. Take the heart off first.
- **Adding a heart:** star the song, then take off its like or dislike.
- **Removing a heart:** the song has **none**. An old like or dislike does not come back. So take the
  marks off here too, in case another client set the star and left a mark behind.
- If the star worked but taking off the mark failed, the heart stands; no error is needed.

## Server songs

Hearts: `star` / `unstar`, listed by `getStarred2`.

Likes and dislikes: two playlists of the signed-in user on that server, named exactly

- `Discus likes`
- `Discus dislikes`

Rules:

- Make a list only when the first song is put in it (`createPlaylist`), never at start-up. Leave it
  private (the Subsonic default).
- Find a list by exact name among the playlists whose `owner` is the signed-in user (compare without
  case; if the server sends no `owner`, take the list). If there is more than one with that name
  (two devices made one at the same moment), **read all of them as one**, add to the one whose id
  sorts first (ordinal), and remove from all.
- Add with `updatePlaylist` `songIdToAdd`, and only if the song is not there yet.
- Remove by reading the list again just before, then `updatePlaylist` `songIndexToRemove` for every
  index that holds the song's id. Never write a whole list back (`createPlaylist` with a
  `playlistId`): that would undo what another device added meanwhile.
- A list that cannot be read keeps what was last read from it. It never counts as empty.
- Read both lists when connecting and before making a mix or a "Shuffle all".
- **Hide both lists** wherever the app shows or picks playlists, and leave them out of playlist sync
  and offline copies.
- With the server unreachable, a change either fails with a message (Disctop) or is queued and sent
  later (the phone may). A queued change is a single add or remove, never a whole list.

## Local songs

Songs that are only on the device have no server id. Their marks stay **on that device** in
version 1, the same as local favorites do today; they are not synced. Keep them beside the app's own
data, never in the music file or its tags. Disctop: `taste.json` in its settings folder, a map from
file path to `"like"` or `"dislike"`. A damaged file is copied aside (`taste.json.bad`) before it is written again; one that cannot be opened is left alone.

A server song and a local copy of it (same artist and title) count as the same song when a mix or a
shuffle leaves disliked songs out.

## Mixes and shuffle

| State | Mixes and "Shuffle all" | Shuffling a list the listener chose |
| --- | --- | --- |
| hearted | picked more often | tends to come early |
| liked | picked a little more often | tends to come a little early |
| none | as before | as before |
| disliked | never picked | stays in the list, goes to the end |

- "Automatic" lists made from history (most played, not played yet) also leave disliked songs out.
- Playing an album or playlist, or a song directly, is not changed: what the listener chose plays.
- When nothing in a list is liked, disliked or hearted, shuffle behaves exactly as before.
- **More like this / Less like this** steer only the mix that is playing. They do not like or dislike
  the song, and nothing about them is saved.

Disctop's numbers, for the phone's `SongMix` to match: a heart adds 0.5 to a song's score and a like
0.25. In a shuffle, a hearted song has weight 3, a liked one 2, any other 1: the order is drawn by
sorting on `random() ^ (1 / weight)`, highest first, with disliked songs after all others.
