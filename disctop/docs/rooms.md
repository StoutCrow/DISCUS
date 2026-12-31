# Playing in several rooms

The same song, in step, on this PC and on paired devices (phone, TV). This is the format, and what a device that plays along has to do. The PC side is built: `Core/Flick/Rooms.cs`, `MainWindow.Rooms.cs`.

**The PC leads.** It plays as usual and never adjusts itself. Each device works out from the PC's messages where in the song it should be, and gets itself there. A device that fails or leaves changes nothing for the others.

## Connection

The flick-to-send connection, unchanged: the device calls the PC, WebSocket over TLS, pinned certificate, `hello` with its token. There is no second port. All messages are JSON texts with `type`, `v` (1) and `id`.

- A device that can play along adds `"rooms": 1` to `hello`. Only such devices are offered under the PC's speaker button. The PC adds `"rooms": 1` to `welcome`.
- Unknown message types are ignored on both sides, so older apps are not disturbed.
- While in a room the device must keep the connection open with the screen off or the app in the background. (The phone app now lets go after 20 seconds.) On Android that means it belongs to the playback service, with a Wi-Fi lock.

## Pairing a TV

A TV cannot scan the code, and the link's secret must not become a short typed one. So the TV and the PC compare a number instead. On the PC the person presses **Pair a TV** (Settings, Phone). That opens a window of two minutes for one request. The TV finds the PC on the network as the phone does, and connects over TLS. It cannot check the certificate yet; it remembers the one it saw.

```json
{"type":"pair-ask","v":1,"id":"a","device":"<tv id>","name":"Living room","commit":"<base64url SHA-256 of nonceTv>"}
{"type":"pair-nonce","v":1,"nonce":"<16 random bytes of the PC, base64url>"}
{"type":"pair-reveal","v":1,"id":"a","nonce":"<nonceTv, 16 random bytes, base64url>"}
```

The PC checks that `nonceTv` is what was promised. Both then work out the same six digits: SHA-256 over these parts, each with its length in two bytes (high first) in front:

1. the text `discus-tv-pair-1`
2. the SHA-256 of the certificate (the TV: the one it saw)
3. the PC's nonce
4. the TV's nonce
5. `device`, as UTF-8
6. `name`, as UTF-8

The number is the first 4 bytes of the hash, high first, modulo 1,000,000, written with leading zeros. The PC asks "Pair with <name>?" showing it, with No as the answer Enter gives. On yes it sends the usual `paired` with the token; otherwise `pair-refused` (`expired` or `declined`). The TV shows its number all the while, and keeps the token and pins the certificate only after OK on "Same number on the PC". After that it connects like a phone.

The order matters: the TV is bound to its nonce before it sees the PC's. So a machine in the middle cannot try nonces until the two screens agree; it has one chance in a million, once, and only while the window is open. A wrong reveal, a refusal or time running out ends the window. The rules of pairing a phone hold here too: private addresses or the own-subnet rule, and nothing while the connection is switched off in Settings.

## Clock

The device asks; the PC answers at once. Times are milliseconds with decimals. `t0` is on the device's own steady clock (Android: `SystemClock.elapsedRealtimeNanos()`), `t1` and `t2` on the PC's. Neither is the time of day.

```json
{"type":"clock","v":1,"id":"c","t0":5123.4}
{"type":"clock","v":1,"id":"c","t0":5123.4,"t1":88200.120,"t2":88200.310}
```

With `t3` = the device's clock when the answer arrives:

- trip = (t3 - t0) - (t2 - t1)
- ahead = ((t1 - t0) + (t2 - t3)) / 2, so PC time = own time + ahead

Ask 8 times about 50 ms apart when joining, then every 5 seconds. Use the answer with the shortest trip among those of the last minute: on Wi-Fi most of the error is one slow direction, and the shortest trip has the least of it. Begin again after every reconnect.

## From the PC

`room-play` says everything there is to know. One for a room the device is not in is the invitation, also when it was in that same room before: pause what is playing and follow. It comes at once when something changes (song, seek, pause), when the PC's sound has moved more than 8 ms, and every 5 seconds.

```json
{"type":"room-play","v":1,"id":"<room>","seq":12,"playing":true,
 "song":{"title":"One","artist":"A","album":"B","durationSec":200,"trackId":"s1","mbid":"..."},
 "zeroAtMs":88140.25,
 "next":{"title":"Two","artist":"A","album":"B","durationSec":180},"nextZeroAtMs":288140.25}
```

- `zeroAtMs`: when, on the PC's clock, the very start of the song is heard. It is usually in the past; it can be up to about 0.2 s ahead when a song is about to begin. **Position to be heard now = PC time now - zeroAtMs.**
- Right after the PC starts or resumes, the first `zeroAtMs` can be off by up to about 30 ms; a corrected one follows within half a second.
- After a reconnect a `room-play` can arrive before the first clock answers. Wait for those before using `zeroAtMs`.
- `playing: false`: no `zeroAtMs`; be silent. `positionMs` is where the song is paused.
- `song` is missing when nothing is queued: be silent and stay in the room.
- `song` and `next` are as in a handoff: find them on the device or its server by the same rule (`HandoffTracks`). `trackId` and `mbid` can be missing.
- `next`, `nextZeroAtMs`: get that song ready and start it then. It is an estimate from the song's length; the exact time comes in a new `room-play` about 0.1 to 0.2 s before the song is heard. Missing at the end of the queue.
- `seq` only rises within one `id`. Ignore a message with a lower one than the last since the invitation; a new invitation starts over.
- Songs always play at normal speed, with no crossfade or transitions, while a room is open.

`{"type":"room-end","v":1,"id":"<room>"}`: stop, and go back to being an ordinary player. Its own queue comes back paused. The device forgets the `id` then.

A `room-end` can be missed (connection down, PC switched off). So a device that is connected and has heard no `room-play` for 15 seconds treats the room as ended. Should the PC only have been slow to open a song, its next `room-play` is an invitation again.

## From the device

`room-state`, on every change and every 5 seconds:

```json
{"type":"room-state","v":1,"id":"<room>","seq":12,"state":"playing","offMs":-6}
```

`state` is `waiting` (opening or buffering), `playing`, `paused`, `no-song` (not on the device or its server), `error`, or `left` (someone took it out of the room there). The PC always answers `left` with `room-end`. Until that comes, ignore every `room-play` with that `id`: it was sent before the PC knew. If the connection drops first, send `left` again after reconnecting. `offMs` is where it is minus where it should be.

`room-do`, when someone presses something on the device. Do not act on it there; the PC does, and `room-play` follows:

```json
{"type":"room-do","v":1,"id":"<room>","action":"seek","positionMs":61000}
```

`action` is `play`, `pause`, `next`, `previous` or `seek`. The device's own volume stays its own.

## Getting in step

1. Open the song silent, at the place it should be a little from now, and start it at that moment.
2. Compare where the sound is with where it should be, once a second. "Where the sound is" means what is coming out, not what is decoded: on Android `AudioTrack.getTimestamp` (Media3's `currentPosition` already uses it).
3. Off by less than 15 ms: leave it. 15 to 100 ms: play 1 to 2% faster or slower until it is right, with no change of pitch noticeable. More than 100 ms: go silent, seek, come back.
4. A seek can land beside its mark. Measure again after it; do not seek twice in two seconds.
5. Stay silent until within 40 ms. A room that joins late is better than one that stumbles in.

If the connection drops, carry on for 10 seconds and try to reconnect, then pause.

## What a device in a room must not do

- Count plays: no scrobble, no listening history. The PC counts them; otherwise one play counts once per room.
- Save its queue to the server (`docs/queue-handoff.md`): that would overwrite the PC's.
- Skip silence, crossfade, or play at another speed.

A handoff (flick) to or from a device in a room takes it out of the room first.

## How late each room sounds

Bluetooth speakers and TVs sound late by up to a few tenths of a second, and mostly do not say so. The person sets that by ear on the PC, under the speaker button, Line up the rooms. The PC keeps it per device and per speaker and has already worked it into the times it sends each device. The device has nothing to do and needs no setting of its own.

## Limits

- In a room the PC finds a place in a song by reading up to it, so a jump late in a long song takes about a second, longer from a slow server. Until it is there the old place plays on, everywhere.

- Only what the device can find itself plays there. A file that is only on this PC is `no-song`.
- Radio and podcasts do not go to the rooms; the music in them pauses.
- MP3 and AAC files start with a few hundredths of a second of padding that some decoders remove and some do not. The PC (Media Foundation) and Android may differ there by up to about 50 ms, and a server that converts songs for the device adds its own. Not measured yet. FLAC has none.
- The PC's sleep timer fades only the PC; the rooms stop when it does.
