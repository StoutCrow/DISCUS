# Visualizers

Full-screen visuals that move with the music. This page says what each one shows and how it behaves, so that the TV can have the same ones. The PC's own drawing code is in `src/DiscusDesktop.App/Effects/Visuals`: one short program for the graphics chip each, written in HLSL. The formulas carry over to GLSL or AGSL almost line by line.

## Opening and leaving

| | PC | TV |
|---|---|---|
| Open | View menu, Visualizer. V in the full player or full screen | a Visualizer button in the full player |
| Change the visual | the button at the top right, or [ and ] | left and right while the controls are hidden |
| Show the controls | move the mouse, or Tab | OK, or up or down |
| Hide the controls | on their own after 5 seconds | the same, or Back |
| Leave | "‹ Full player" at the top left, Esc or V | Back while the controls are hidden |

- It lies over whatever was open and fades in over 380 ms. Leaving fades it out and shows exactly what was there before, with the focus where it was.
- The controls are the normal playback bar and the row at the top. There is no second set of playback buttons.
- Play/Pause and the media keys work the whole time.
- It opens with the visual chosen last. The setting is `ScreenVisual`, saved by name. An unknown name gives Grooves.
- A new song shows the controls for a moment, because they say what is playing. Its colours wash in over about a second.
- With nothing left in the queue it closes.
- The screen stays on while music plays, and standby does not start.

## What a visual gets

| Input | What it is |
|---|---|
| Levels | 48 bands from 40 Hz to 16 kHz, each the same width in octaves, 0 to 1. The loudest band of the last 5 seconds counts as full, so a quiet song moves as much as a loud one |
| History | the levels of the last 4.3 seconds, 30 rows a second, newest first. Sound "travels" by reading an older row further away |
| Wave | how much stronger the low notes are than they were lately, smoothed over about a quarter of a second. Kept with each row of the history |
| Bass, mid, high | averages of the lower, middle and upper bands, 0 to 1 |
| Pulse | the beat with its edge taken off: up in about 0.1 s, down in about 0.3 s |
| Light | slow loudness. It changes by at most 0.4 a second |
| Flow | a clock that runs faster with louder music and stands still while paused |
| Colours | four, most common in the cover first. If the person chose an accent colour, four shades of that instead. Without either, copper. A colour whose strongest channel is under 170 is made lighter, keeping its hue |
| Cover | the cover, and a 32 pixel copy of it for blurs |

## The visuals

**Grooves.** The record from above. Sound leaves the label and travels outwards along the grooves as bright rings; low notes at the bottom, high ones at the top. Two broad sheens lie still, as light does on vinyl. The label is the cover, turning at the speed of the disc in the player, and it swells by 3.5% on a beat.

**Orbital Grooves.** Concentric broken-arc rings rotating at alternating speeds with 4-colour palette cycling, bass-reactive ring thickness and pulse, endpoint dots, and soft radial bloom.

**Landscape.** Hills made of the last four seconds. Each line is one moment of the song. New lines rise in front of the glow on the horizon and move towards you. Low notes are the hills at the sides, high notes the valley floor. A few stars.

**Ink.** Slow folds of the cover's colours in dark water, with bright threads where they turn over. Louder music stirs it faster, low notes open the folds, high notes brighten the threads.

**Aurora.** Three curtains of light over a still lake that reflects them. Each is lit along its length by the levels, low notes at the left. The bottom edge sways slowly and never jumps to the beat.

**Ripples.** The cover lying under water. The wave of the low notes runs outwards in rings and bends the picture; high notes make the surface shiver. Around it lies the cover again, wide and out of focus.

**LCD Pixels.** A wall of small lit squares, green to red up a column. Each column is one band of the sound.

**Particles.** Dust in the cover's colours, drifting on its own and pushed outwards by low notes.

**Bars.** The levels stand around a ring as short bars, low notes at the bottom and high ones at the top.

## In Complex, and the choices beside it

The same nine, in the same order, also lie softly behind the player in Complex on all four apps. After them comes Off. The PC keeps four older ones of its own after these: Ridges, Colour Field, Plasma and Warp. Simple has no visualizer.

- **Reactivity:** Calm, Balanced or Vivid. The levels are multiplied by 0.65, 1 or 1.35 and then kept under 1.
- **Change style by itself:** the next one every 20 seconds while music plays.
- **Cover:** Framed, Ambient glow or Spinning disc.
- A new install starts with Grooves, Balanced and Spinning disc.

## Rules that every visual keeps

1. **No flashing.** A beat may move or swell something. It may not change the brightness of the whole picture; only Light may, and it is too slow to flash. On the PC the mean brightness of the screen changed by less than 0.02 of full white within half a second, on a song with hard drums. 0.1 or more, more than three times a second, is the limit in the accessibility guidelines (WCAG 2.3.1).
2. **Dark first.** The background is close to black in both themes.
3. **Reduced effects, or system animations off:** 20 pictures a second at half resolution, no beat, even bass, mid and high (0.4, 0.3, 0.15) and a slow drift. The levels still show.
4. **Paused:** the last sound travels out of the picture, then nothing is drawn until something changes.
5. **Out of sight** (minimised, another app in front on the TV): nothing is drawn.
6. **Too slow:** when the average over 3 seconds is worse than 40 pictures a second, draw at 75% resolution, then at 50%, then at 50% and 30 pictures a second. Try the better step again later. Each visual keeps its own step, because they differ in weight. Landscape is the heaviest, Grooves the lightest.

## Notes for the TV

- Start at 50% resolution for 4K screens and 75% for 1080p. TV graphics chips are weaker than the PC's, and all of them are soft enough for it.
- The controls keep 48 at the sides and 27 at top and bottom, with the 3 px accent ring on the focused one.
- If the TV cannot read the sound of what it plays, do not make movement up. Offer Ink in its calm form and leave the others out.
- Random values for the noise come from a table on the PC. Reckoned in the program itself they differ slightly between neighbouring cells on some chips, which shows as straight cuts.

## Changing one on the PC

Edit the `.hlsl` file, then run `tools\visuals\compile.ps1`. It writes the `.ps` file that the app loads. A test fails if you forget.
