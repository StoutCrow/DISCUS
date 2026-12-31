# The phone as a remote

See what this PC is playing, and control play, skip, volume and the queue from a paired phone. This is the format, and what the phone app has to do. PC side: `Core/Flick/Remote.cs`, `MainWindow.Remote.cs`.

**The PC plays and decides.** The phone shows what the PC says and asks for changes. It never works out the result of a press by itself: the next `remote-state` is the truth.

## Connection

The flick-to-send connection, unchanged (see also `docs/rooms.md`): the phone calls the PC, WebSocket over TLS, pinned certificate, `hello` with its token. There is no second port, and the same networks are allowed. All messages are JSON texts with `type`, `v` (1) and `id`.

- The PC adds `"remote": 1` to `welcome`. Without it the PC is older: offer no remote. `paired` does not carry it: connect again with `hello` first.
- The phone adds nothing to `hello`. The PC sends no `remote-` message to a phone that has not sent one, so older apps are not disturbed. Unknown message types are ignored on both sides.
- The person has to turn it on, on the PC: Settings, Phone, "Let a paired phone control what plays here". While it is off, every request except `remote-close` is answered with `remote-off`.

## Following along

| Phone sends | PC answers |
|---|---|
| `{"type":"remote-open","v":1,"id":"<open>"}` | `remote-state` now, and again whenever something changes |
| `{"type":"remote-close","v":1,"id":"<open>"}` | nothing; the states stop |

`<open>` is made up by the phone, new each time. Send `remote-open` when the remote screen opens and again after every reconnect, and `remote-close` when it is left. One open per phone: a new one replaces the old. Ignore a state with another `id`.

`{"type":"remote-off","v":1,"id":"..."}`: the PC does not allow it, or has just stopped allowing it. Say where to turn it on. Nothing comes by itself when it is turned on later: ask again when the person opens the screen or presses Try again.

## The state

```json
{"type":"remote-state","v":1,"id":"<open>","seq":41,
 "kind":"song","song":{"title":"One","artist":"A","album":"B","durationSec":200,"trackId":"s1","mbid":"..."},
 "playing":true,"opening":false,"positionMs":61000,"durationMs":200120,"speed":1,
 "volume":65,"shuffle":false,"repeat":"off",
 "index":3,"queue":"5f2c-17","total":42,"cover":"5f2c-9"}
```

- Everything is in each state; nothing has to be remembered from the one before. It comes within about a quarter of a second of a change, and every 5 seconds.
- `seq` only rises within one `id`. Ignore a lower one than the last.
- `kind`: `song`, `radio`, `podcast` or `nothing` (then there is no `song`). An audiobook is a `podcast` too, with its author as the artist. On air, `title` is the station or episode, `artist` the song on air (it can be empty) or the show, and `album` is empty.
- `song` is as in a handoff. `trackId` and `mbid` can be missing.
- `positionMs` is the place when the state was sent. While `playing` is true and `opening` is false, count on from there at `speed`. The PC sends a new state when the place jumps.
- `durationMs` is 0 when it is not known, as on the radio: show no seek bar.
- `opening`: a song or station is being opened. `playing` can be false meanwhile.
- `problem`: true when the last try to play failed. Missing otherwise. The reason is only shown on the PC.
- `volume`: 0 to 100, Disctop's own volume, not Windows'.
- `repeat`: `off`, `all` or `one`.
- `index`: the place of the current song in the queue, from 0; -1 when there is none. On air the queue is still there, waiting.
- `queue`: names this exact content and order of the queue. Any change gives another name. Compare it only for being equal.
- `total`: how many songs the queue has.
- `cover`: names the picture. Missing when there is none, and on air. Just after a change of song it can still be the old one for a moment; a new state follows.

## The queue

```json
{"type":"remote-list","v":1,"id":"<ask>","from":0,"count":100}
{"type":"remote-queue","v":1,"id":"<ask>","queue":"5f2c-17","total":42,"from":0,"songs":[{"title":"One", "...":"..."}]}
```

`count` is at most 200; more gives 200. **A page can hold fewer songs than asked**, also in the middle of the queue: go on from `from` plus the number received. With `from` at or past the end, `songs` is empty, `total` is right and `from` is given back as `total`. A queue can have thousands of songs, so ask for the part on screen, starting around `index`. When a state brings another `queue`, the pages the phone has are out of date: ask again. A page whose `queue` is not that of the newest state is out of date too.

## The cover

```json
{"type":"remote-cover","v":1,"id":"<ask>","cover":"5f2c-9"}
{"type":"remote-picture","v":1,"id":"<ask>","cover":"5f2c-9","mime":"image/png","data":"<base64>"}
```

At most 300 pixels wide and high. `mime` can be another picture type later. No `data`: it is no longer the current cover (the next state names the new one), or it is too big to send. Keep the last few by name. For songs of its own server the phone can show its own, sharper cover through `trackId`, after checking that the title matches too.

## Doing something

```json
{"type":"remote-do","v":1,"id":"<ask>","action":"volume","level":40}
{"type":"remote-done","v":1,"id":"<ask>","ok":true}
```

| `action` | With | Does |
|---|---|---|
| `play`, `pause` | | Never a toggle, so pressing twice is harmless |
| `next`, `previous` | | As the PC's own buttons: `previous` starts the song again after 3 seconds. In a podcast 30 seconds on, 15 back |
| `seek` | `positionMs` | |
| `volume` | `level`, 0 to 100 | While a slider is dragged send at most 10 a second, and always the last one |
| `shuffle` | `on`: true or false | |
| `repeat` | `mode`: `off`, `all`, `one` | |
| `jump` | `queue`, `index` | Plays that song of the queue |
| `remove` | `queue`, `index` | Takes it out. The current song: the next one takes over |
| `move` | `queue`, `index`, `to` | `to` is its place afterwards |

`queue` is the name the phone's list was under. If the queue has changed since, nothing is done.

**Order:** every `remote-state` that arrives after a `remote-done` already has that request in it, so a slider does not jump back. While requests are still unanswered, keep showing what the person set. One exception: after a `seek` in a podcast the first state can still have the old place.

`ok` means the PC took it on; what came of it is in the next state, within about a quarter of a second. A song that then cannot be opened shows as `problem`. With `"ok":false` there is a `reason`:

- `queue-changed`: get the queue again and let the person press again. Do not repeat it by itself: the place can now be another song.
- `nothing`: there is nothing to do it with, such as play with an empty queue or seek on the radio.
- `error`: the request was not understood.

Do not repeat a request that got no answer because the connection dropped, except `volume`, `play` and `pause`: a `next` may have been done.

## With the other features

- `remote-do` works without `remote-open`, so a widget or a notification can connect, say `hello` and send a single one.
- A phone that plays along (`docs/rooms.md`) can be a remote too. `room-do` stays as it is. `volume` here is always the PC's; the phone's own volume stays its own.
- The PC keeps playing when the phone leaves, and nothing is counted as played on the phone.
- Show clearly which device is controlled, so the remote is not taken for the phone's own player.

## Limits

- Songs cannot be added to the PC's queue from here. Sending the phone's own queue is flick to send.
- No message is longer than 1,048,576 characters, and states go out at most four times a second. Characters outside ASCII are written as `\u` escapes.
- Up to 8 connections at a time, all kinds together.
