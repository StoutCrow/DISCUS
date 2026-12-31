# Lyrics: one design for the phone app and Disctop

The phone app's lyrics are the base. Sizes are for the phone (dp and sp). Disctop scales distances with the text size (28 in the side panel, 38 in the full player).

Code: `Effects/LyricStage.cs`, `Effects/SungLine.cs`, `MainWindow.SimpleLyrics.cs` (Disctop); `SyllableTextView.kt`, `LyricsFragment.kt`, `Syllable.kt` (phone).

## Where words and times come from

1. Server `getLyricsBySongId` with `enhanced=true`: main lyrics only (`kind` empty or `main`), the main singer's word times (`cueLine`).
2. Server `getLyrics`, a `.lrc` file, or tags. Word tags `<mm:ss.xx>` count.
3. Without word times, a line is shared out by characters over 95% of the time to the next line, at most 130 ms a character. Such words are never long notes.
4. Disctop copies each lyrics file with word times that it found online and is sure of to `lyrics` in the shared folder (`DiscusEdits`). The phone only reads them.

## Timed by hand

Disctop's "Time the lyrics" saves to `lyrics-timed` in its own folder, marked `[source:you]`, and copies the file to `DiscusEdits\lyrics` under the usual name, always with word tags. It wins over the server, the file and the lyric sites on the PC.

**Phone app, still needed:** read the shared file first when its first line is `[source:you]`. Today `LyricsLoader` only reads it when the phone has no word times of its own.

## The word being sung

| What | Value |
|---|---|
| Sweep | left to right, soft edge 0.7 text sizes |
| Not yet sung, in the current line | text colour at 40% (Complex) |
| Lift | 2 dp at 28 sp, `p(2-p)`; stays up until the line ends |
| Glow | radius 4 dp, alpha 0x60 times `sin(pi p)`; only as far as the sweep has come |
| Long note | 700 ms or more: swells 9%, glow 10 dp, alpha 0xD0 |
| Held letters (14 at most) | rise 5 dp and grow 10% one after another, 1.5 letters on the way at once, settle over the last 18% |
| A note held past the line | the line stays lit until the note ends |

## The list (Complex)

| What | Value |
|---|---|
| Type | bold, from the left, 10 dp above and below each line |
| Current line | held 30% down; 1.08 times the others, growing over 300 ms |
| Scroll | 350 ms, decelerate `1-(1-t)^2`; a jump when the line is off screen |
| Other lines | text colour at 60%, times `1 - 0.14 x lines away` (4 at most) |
| Blur | more with every line away, 4 levels |
| Edges | fade over 48 dp |
| Reading around | all lines sharp for 3 s; choosing a line seeks and follows at once |
| Intro | three dots as a sung line when the first words are 4 s or more away |

## Simple mode

Centred, current line bold and 1.08 times, others at 60% and fading up to 35% towards the edges, no blur. The sweep and glow use the cover's colour; a near-grey cover uses the text colour (the phone uses the theme colour).

## Where Disctop differs on purpose

- It holds the words back by 60% of the audio delay it measures on the PC.
- "Reduced effects" keeps the lyric glow and blur. Only drawing that is too slow takes them away.
- The turning disc stays beside the lyrics.

## Changes the phone app should consider

- **Audio delay:** with Bluetooth, the phone could hold the words back the same way. Not measured on the phone.
- **Simple mode's near-grey cover:** use the text colour, so both fall back alike.
- **A comment in `Syllable.kt`** says estimated words are never long notes. A piece of 8 or more characters can be, in both apps.
