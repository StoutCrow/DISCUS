# Wish list and shop helper: the shared format (version 1)

Scan a disc in a shop and the phone says whether you own it or want it. Disctop (PC) and Discus (phone) share one wish
list through the synced folder. What you own is in [owned-discs.md](owned-discs.md); that format has not changed, and a
phone that only follows it keeps working. Samples: [wishes-sample.jsonl](wishes-sample.jsonl),
[barcodes-sample.jsonl](barcodes-sample.jsonl).

Everything here works offline on the phone: it only reads local copies of these files.

## Files

In `DiscusEdits/wishes/`:

| File | Holds | Header `type` |
|---|---|---|
| `wishes-<device>.jsonl` | discs that device wished for or stopped wishing for | `discus-wishes` |
| `barcodes-<device>.jsonl` | barcodes that device looked up for albums, so a scan can be recognised offline | `discus-barcodes` |

The file rules are those of owned discs: `<device>` is the same id; **a device writes only its own files** and reads all
the others; UTF-8 without BOM, one JSON object per line; written whole to `~syncthing~<name>.tmp`, then renamed; skip
`sync-conflict` files and files not ending in `.jsonl`; keep a private copy and publish from it, and do not publish when
the private copy cannot be read; no server address, user name or password.

First line, like owned discs:

```json
{"type":"discus-wishes","version":1,"device":"<uuid>","name":"PC"}
```

A file whose first line has another `type` or `version` is ignored. Ignore fields you do not know.

## Wishes

Each line is one disc, with the **same fields** as an owned disc: `format` (`record`, `cd`, `tape`), `artist`, `album`,
`year`, `barcode`, `releaseId`, `addedAt`, `changedAt`, `removed`.

- A wish is for one format. Wanting the record and the CD is two lines.
- Same disc: `format` plus the album key `norm(artist) + "|" + norm(album)`, as in owned discs.
- Putting files together: the same rule. The largest `changedAt` wins whole; on a tie a line without `removed` wins, then
  the larger device id. `removed` lines are never dropped.
- Adding or removing: write the line in your own file, with
  `changedAt = max(now, winning wish + 1, winning owned line + 1)`.

### When is a disc wanted?

A reader rule, so nobody has to tidy up another file when a disc is bought:

```
wanted = winning wish exists and is not removed
         and (there is no owned line for this format and key,
              or that line is removed and is older than the wish)
```

So adding an owned disc, on any device, ends the wish. Selling it later does not bring the wish back.

## Barcodes

Each line is one album:

```json
{"artist":"Fleetwood Mac","album":"Rumours","codes":[{"barcode":"075992731324","format":"cd"},{"barcode":"081227964672"}],"at":1798070400000}
```

| Field | Meaning |
|---|---|
| `artist`, `album` | The names of the owned or wished disc, as shown |
| `codes` | Barcodes of releases of this album. `format` is left out when not known. May be empty: looked up, none found |
| `at` | When it was looked up, ms since 1970 UTC |

No removals and no winner: a reader takes **every code from every file**. It is a list of facts about albums, not about
what the user has.

## Answering a scan

1. **Compare barcodes with leading zeros stripped.** A 12-digit UPC and the same number as a 13-digit EAN with a zero in
   front are one barcode. Store what was scanned.
2. Look for the barcode in: owned lines (`barcode`), winning wish lines (`barcode`, **also ended and removed ones**: a
   disc bought after wishing may carry the number only there), every `codes` list. Each hit gives an album key, and the
   format of the line or code is **the format in the user's hand**. Say what is owned and wanted for the key, but offer to
   add that format, not the one already owned, and do not carry the owned line's `releaseId` over to it. With a network, MusicBrainz may also turn the barcode into artist and album, and so into a key.
3. **One barcode can lead to more than one album** (a box set, a reissue under another name, a wrong entry). Show each
   album with its answer and let the user pick; do not choose for them.
4. For each key, say in this order:
   - **You own it**, with the formats (any format of the album counts: "You own it on record").
   - **On your wish list**, with the formats. Both can be true: owned on one, wanted on another.
   - Neither, when the album is known: **You don't have it**, with a button to add it to the wish list.
5. **A barcode found nowhere, with no network, is "Can't tell offline"**, never "You don't have it". Offer a search by
   artist or album over the owned and wished discs.
