# Owned discs: the shared format (version 1)

The records, CDs and tapes the user owns. Disctop (PC) and Discus (phone) both read and write it through the synced
folder. Sample: [owned-discs-sample.jsonl](owned-discs-sample.jsonl).

## Files

- `DiscusEdits/discs/discs-<device>.jsonl`, one per device. `<device>` is the same id the device uses for its listening
  history file.
- **A device writes only its own file.** It reads all the others.
- UTF-8 without BOM, one JSON object per line. The file is written whole: to `~syncthing~discs-<device>.tmp`, then renamed.
- Skip files with `sync-conflict` in the name, and files that do not end in `.jsonl`.
- The app's private copy of its own lines is the source. The shared file is published from it, so nothing is lost when no
  folder is chosen or the folder is away. If the private copy cannot be read, do not publish: an empty file would take
  this device's discs away from the other one.
- No server address, user name or password goes in the file.

## Lines

First line:

```json
{"type":"discus-discs","version":1,"device":"<uuid>","name":"PC"}
```

A file whose first line is not `discus-discs` version 1 is ignored.

Each later line is one disc:

| Field | Type | Meaning |
|---|---|---|
| `format` | string | `record`, `cd` or `tape`. Required |
| `artist` | string | Album artist as shown. May be empty |
| `album` | string | Album title as shown. Required |
| `year` | number | Year the album first came out, not this pressing. Left out when unknown |
| `barcode` | string | Digits only, kept as a string so leading zeros stay. Left out when unknown |
| `releaseId` | string | MusicBrainz release id of the pressing. Left out when unknown |
| `addedAt` | number | When the user added it, ms since 1970 UTC |
| `changedAt` | number | When this line was last changed, ms since 1970 UTC |
| `removed` | boolean | `true`: the user took it away. Left out otherwise |

Keep fields you do not know when you change a line, as for titles below. Apps made before December 27, 2026 drop them, so nothing that
matters goes in a new field here: what else is known about a disc has files of its own, "Details of discs". Skip a line that is not valid JSON, has another `format`, or has no `album`.

## Which lines are the same disc

`format` plus the album key: `norm(artist) + "|" + norm(album)`.

`norm` keeps letters and digits only (Kotlin `Char.isLetterOrDigit`, C# `char.IsLetterOrDigit`) and lowercases them
without a locale. Nothing else: no accent folding, "The" stays. When `norm(album)` is empty (an album called "+" or "÷"),
add the album title, trimmed, after the `|`.

It is the key the apps already use to match an album in the library, so a disc and its digital album are one item.
Two pressings of one album in one format count as one disc.

## Putting the files together

For each disc (above), take every line from every file, your own included. The line with the largest `changedAt` wins
whole. On a tie, a line without `removed` wins over one with it, then the larger `device` id. The disc is owned when the
winning line is not `removed`.

## Changing things

- **Add, change or remove**: write the line in your own file, whoever added the disc. `changedAt` is
  `max(now, changedAt of the winning line + 1)`, so a slow clock cannot undo your own edit.
- **Adding** a disc that is already owned keeps `addedAt`, and keeps `barcode`, `releaseId` and `year` when the new
  information does not have them.
- **Correcting** a disc writes exactly what the user entered: a field they cleared is left out. Keep `addedAt`. A changed
  barcode drops the old `releaseId`.
- **Correct the artist or album**: that makes it another disc. Write `removed` under the old names and a new line under
  the new names, with the same `addedAt`.
- **Never drop `removed` lines.** They are what stops the other device's line from coming back.
- A file that cannot be read keeps what was read from it before. A file that is gone takes its lines with it.

# Movies and games (version 1)

The movies and video games the user owns on a disc, tape or cartridge. They have **files of their own**, beside the
`discs-` files. Everything above this heading is unchanged, and an app that knows only that part keeps working: it never
opens these files, so it can neither lose nor overwrite what is in them. Do not put a movie or game in a `discs-` file.
An app drops formats it does not know when it saves its own file. Sample: [owned-titles-sample.jsonl](owned-titles-sample.jsonl).

## Files

`DiscusEdits/discs/titles-<device>.jsonl`, one per device. The rules are those of owned discs: the same device id; a
device writes only its own file and reads all the others; UTF-8 without BOM, one JSON object per line; written whole to
`~syncthing~titles-<device>.tmp`, then renamed; skip `sync-conflict` files and files not ending in `.jsonl`; keep a private
copy and publish from it; do not publish when the private copy cannot be read.

First line:

```json
{"type":"discus-titles","version":1,"device":"<uuid>","name":"PC"}
```

A file whose first line has another `type` or `version` is ignored.

## Lines

| Field | Type | Meaning |
|---|---|---|
| `kind` | string | `movie` or `game`; more in "Books and other shelves" below. Required |
| `format` | string | What it is on. Movie: `dvd`, `bluray`, `4k`, `vhs`, `laserdisc`, `digital` (a file, with no disc). Game: the name of the machine as shown, such as `PlayStation 2`. Required |
| `title` | string | Title as shown. Required |
| `year` | number | Year the movie or game first came out, not this edition. Left out when unknown |
| `barcode` | string | Digits only, as a string. Left out when unknown |
| `wikidata` | string | Wikidata id, such as `Q184843`. Left out when unknown |
| `tv` | boolean | `true` for a TV show or a season of one. Left out for a movie. Only with `kind` `movie` |
| `addedAt`, `changedAt`, `removed` | | As for owned discs |
| `edition` | string | Which edition this copy is, as the person wrote it, such as `Full Screen`, `Director's Cut` or `copied`. Left out when not given |
| `aka` | string | Another title it goes by, such as `Leon` for `The Professional`. Left out when none |
| `genre` | string | Its genres as the person wrote them, several joined with `, `, such as `Comedy, Drama`. Left out when not given |
| `synopsis` | string | A line or a few about it, as the person wrote it. Left out when not given |
| `note` | string | Anything else the person wrote about it, line breaks too. Left out when empty |
| `condition` | string | Its condition, as written, such as `Good` or `No case`. Any kind; it began with `tech`. Left out when empty |
| `players`, `length` | string | How many can play and how long a game takes, as written, such as `2 to 4` and `60 to 90 min`. `players` for a game or board game, `length` for a board game. Left out when empty |
| `photo` | string | The person's own photo of it: a file name, "Photos" below. Left out when none |
| `place` | string | Where the person keeps it, such as a box or shelf number: `5`. Several joined with `, ` when copies are in several places. Left out when not given |

- **From `edition` down these are details, added later without raising `version`**, and may be on a line of any `kind`. None of them is part of
  what makes two lines the same title, so the edition goes here and not in the title: `Love Actually` with `edition` `Full Screen`.
  Two editions of one title in one format are one line, with `count` and both editions in `edition`. An app that does not know them
  keeps them, as it keeps any field it does not know. Adding a title already owned keeps them when the new information lacks them.
  Filtering by `genre` takes each part between commas (or `/`) as one genre.
- **A TV show on disc is a `movie` with `tv`: `true`.** It is not a `kind` of its own, so an app that does not know `tv` still
  shows it. Movies and shows share one shelf, with a filter. `tv` is not part of what makes two lines the same title:
  marking an older line as a show changes that line. A season goes in the title, such as `Fargo, season 2`.
- **Show a `format` you do not know as it is written.** Do not skip the line.
- Names for games, so both apps offer the same ones: PlayStation, PlayStation 2, PlayStation 3, PlayStation 4,
  PlayStation 5, PSP, PS Vita, Xbox, Xbox 360, Xbox One, Xbox Series X, NES, SNES, Nintendo 64, GameCube, Wii, Wii U,
  Switch, Switch 2, Game Boy, Game Boy Color, Game Boy Advance, Nintendo DS, Nintendo 3DS, Mega Drive, Saturn, Dreamcast,
  PC. The user may type another.
- A line that is not valid JSON, has another `kind`, or has no `format` or `title` is not shown.
- **Keep what you do not understand.** When you save your own file, write back the lines you could not use exactly as
  they were. When you change a title, keep the fields you do not know from the winning line. A later version can then add
  a kind or a field without an older app taking it away.

## Which lines are the same title

`kind + "|" + norm(format) + "|" + norm(title) + "|" + year`, with `norm` as for owned discs, and nothing after the last `|`
when the year is unknown. When `norm` of the format or title is empty, use the text itself, trimmed.

The year is part of it because remakes share a title, sometimes on one machine. The same movie on DVD and on Blu-ray is
two lines.

## Putting together and changing

As for owned discs: the largest `changedAt` wins whole, on a tie a line without `removed` wins, then the larger device id;
`changedAt = max(now, changedAt of the winning line + 1)`; `removed` lines are never dropped. Adding a title that is
already owned keeps `addedAt`, and `barcode` and `wikidata` when the new information lacks them. Correcting the kind,
format, title or year makes it another title: write `removed` under the old one and a new line with the same `addedAt`.

## Not in these files

Games owned in a store account such as Steam: those are in the list below. No account id, key, user name or password goes
in the file either.

# Posters

Posters come from TMDB (The Movie Database). **Nothing TMDB says goes in a shared file, a backup or the listening history**: no
picture, address or TMDB number. Its terms do not say that it may be passed on. Each app asks TMDB itself, with a token
the person makes and types into that app. Without one it shows plain cases.

- Token: the API Read Access Token, only in the header `Authorization: Bearer`. Keep it in the protected storage of the device.
- Ask `https://api.themoviedb.org/3/search/movie?query=<title>&year=<year>`, and without the year if that finds none. For a show,
  `3/search/tv` with the title without its season. The picture is `https://image.tmdb.org/t/p/w342<poster_path>`.
- When the line has `wikidata`, first ask Wikidata for TMDB's number (`P4947` for a movie, `P4983` for a show) with
  `https://www.wikidata.org/w/api.php?action=wbgetclaims&format=json&entity=<id>&property=<P>`, then TMDB for `3/movie/<number>` or
  `3/tv/<number>` and take its `poster_path`. The number is TMDB's, so like the picture it stays on the device and never goes in a
  shared file. Without a number, or when TMDB does not know it, search as below, with the title and then with `aka`.
- Take a result only when `norm` of its title, or its original title, is the same. A movie may be one year off. For a show with
  a year, take the newest that had begun by then. Otherwise show the plain case: no poster is better than a wrong one.
- Its terms allow keeping what it says for 6 months at most. Disctop throws it away after 150 days and asks again. Turning
  posters off deletes it.
- Wherever posters show, show TMDB's approved logo, less prominent than the app's own, and this notice: "This product uses TMDB and
  the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB."

# Ratings, statuses and play times (version 1)

What the person says about a movie, a show or a game, and how long a game was played. It has **files of its own**, so an app
that knows only the parts above can neither lose nor overwrite it. Sample: [title-notes-sample.jsonl](title-notes-sample.jsonl).

`DiscusEdits/discs/title-notes-<device>.jsonl`, with the file rules of owned discs. First line:

```json
{"type":"discus-title-notes","version":1,"device":"<uuid>","name":"PC"}
```

**One line holds one fact**, so a rating given on the phone and a status set on the PC at the same time both stay.

| Field | Meaning |
|---|---|
| `kind` | `movie` (also for a show) or `game`. Required |
| `title`, `year` | The movie, show or game, as in its own line. `title` is required, `year` left out when unknown |
| `what` | `rating`, `status` or `time`; more in "Books and other shelves" below. Required |
| `value` | Rating: a whole number 1 to 10, shown as half stars, so 9 is four and a half. Status: a word below |
| `date` | Status only: the day it is about, `yyyy-MM-dd`, as on the person's calendar. Left out when not given |
| `source` | Time only: where it was played, such as `Switch`. Shown as written. Required |
| `minutes` | Time only: all the time played there, a whole number above 0, not the time since last time |
| `includes` | Time only: the sources whose time is already in `minutes`, such as `["Steam"]`. Left out when none |
| `changedAt`, `removed` | As for owned discs. A fact that is taken away gets `removed`, and its line stays |

| Status | Movie or show | Game |
|---|---|---|
| `planned` | Want to watch | Want to play |
| `started` | Watching | Playing |
| `finished` | Watched | Finished |
| `stopped` | Stopped | Stopped |

- Nothing about the format or machine is in it: a movie owned on DVD and on Blu-ray has one rating.
- The same fact is `kind + "|" + norm(title) + "|" + year + "|" + what`, and for a time also `"|" + norm(source)`. Put together
  as for owned discs, one fact at a time. When `norm` of a title or source is empty, use the text itself, trimmed.
- A fact about a Steam game puts that game's title in this file, also when the Steam list is not shared. No Steam number, key
  or account is in it.
- Show a status you do not know as it is written. Keep lines with a `what` you do not know, and fields you do not know.

## Which game or movie a fact belongs to

Steam gives no year, and a year is sometimes unknown, so go by what is on the shelf:

1. Take everything on the shelf of the same `kind` with the same `norm(title)`, Steam games too. Look at the years it has.
2. **No year, or one year:** it is all one title. The facts with that year and those without a year belong to it. When it has
   no year, facts of any year do. Of two that are the same but for the year, the later `changedAt` counts.
3. **Two or more years:** each year is a title of its own and takes only the facts with that year. What has no year is a title
   of its own too, and takes only the facts without one.
4. Save a fact with the year of its title, when it has one. Taking away a fact writes `removed` for each line that belongs.

When a title or year is corrected, save its facts under the new one too. Mark the old ones `removed` only when nothing else on
the shelf uses them. Taking a title off the shelf leaves its facts alone, so they are back if it is added again.

## Adding up play time

Each source stays separate, and the app shows the total with each source's part beside it.

- **Steam's time comes from the Steam list below**, never from a line here, while that list has a time for the game. Then
  leave out a line here whose `source` is `Steam`. With several lists, take the largest time for an `appId`, not the sum.
- Two Steam games that belong to one title are added together.
- **Time is counted once.** The part a source adds is
  `part(X) = max(0, minutes(X) - the sum of part(Y))`, over every source Y that X includes, directly or through another, each Y
  once. The total is the sum of all parts. Compare names in `includes` with `norm`. A name that is not present changes nothing.
  Sources that include each other are one source with the largest of their `minutes`.
- Show each source with its own `minutes`, and say which others it already includes.

| Sources | Parts | Total |
|---|---|---|
| Steam 754, Switch 100 | 754, 100 | 854 |
| Steam 754, Playnite 800 with Steam | 754, 46 | 800 |
| Steam 754, Playnite 700 with Steam | 754, 0 | 754 |
| Steam 754, Playnite 800 with Steam, Galaxy 900 with Steam | 754, 46, 146 | 946 |
| Steam 754, Galaxy 900 with Steam, Playnite 1000 with Galaxy and Steam | 754, 146, 100 | 1000 |
| A 50 with B, B 80 with A | 80 together | 80 |

- A program that is read by itself later gets a `source` of its own, written by the PC that reads it.

## What this does not solve

Titles are matched by name only. Editions with different names, such as `Portal 2` and `Portal 2 Collection`, stay apart. A
remake on Steam that shares its name with the one older disc on the shelf is taken for the same game. A fact that joins or
splits titles can be added later as a new `what`, which is why unknown ones are kept.

# Steam games (version 1)

A list for the other devices to show, made by a PC that is linked to a Steam account. **Read only**: only that PC writes
it, and nothing in it can be changed or removed elsewhere. An app that does not know it ignores it. Sample:
[steam-games-sample.jsonl](steam-games-sample.jsonl).

`DiscusEdits/discs/steam-<device>.jsonl`, with the file rules of owned discs. First line, then one line a game:

```json
{"type":"discus-steam","version":1,"device":"<uuid>","name":"PC","readAt":1798070400000}
{"appId":620,"title":"Portal 2","minutes":754}
```

| Field | Meaning |
|---|---|
| `readAt` | When the list was read from Steam, ms since 1970 UTC |
| `appId` | Steam's number for the game. Required |
| `title` | Name as Steam gives it. Required |
| `minutes` | All the time played on Steam, on every device. Left out when it was never played or Steam did not say |

- `minutes` was added later. An app that does not know it shows the game as before.
- Written whole each time; there are no `removed` lines. With lists from several PCs, show each `appId` once.
- The file is **deleted** when the account is unlinked or the person turns sharing off. Then show no Steam games: do not
  keep a copy of your own.
- Never in it: the Web API key, the Steam ID, the account name.
- Show these on the Games shelf, marked Steam, apart from the games owned on disc. The store page is
  `https://store.steampowered.com/app/<appId>/`. The upright picture, which some games lack, is
  `https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/<appId>/library_600x900.jpg`. Show the title when it fails.

# Books and other shelves (version 1)

Books, comics and audiobooks; board games; consoles; technology; trading cards; and collections the person names. They are **more `kind`s in
the `titles-` and `title-notes-` files above**, with the same first lines and `version` 1. An app that does not know a `kind` keeps
its lines and does not show them, so a phone or PC without this part loses nothing. Everything above holds here too, except
where this part says otherwise. Samples: [shelves-titles-sample.jsonl](shelves-titles-sample.jsonl), [shelves-notes-sample.jsonl](shelves-notes-sample.jsonl).

**Do not raise `version`.** An older app would then ignore the whole file, movies and games included.

## Kinds

| `kind` | Shelf | `format`, required and part of the key |
|---|---|---|
| `book` | Books | `paperback`, `hardcover`, `issue` (a single comic issue), `ebook`, `audiobook` (on CD, tape or as files) |
| `boardgame` | Board games | `game` or `expansion` |
| `console` | Devices | `console`, `handheld` or `accessory` |
| `tech` | Devices | `phone`, `computer`, `tablet`, `player`, `audio` or `other` |
| `card` | Trading cards | The name of the card game or sport as shown, such as `Pokémon` |
| `item` | One shelf for each collection | **The name of the collection** as the person wrote it, such as `Action figures` |

| Shown as | |
|---|---|
| `paperback`, `hardcover`, `issue`, `ebook`, `audiobook` | Paperback, Hardcover, Single issue, E-book, Audiobook |
| `game`, `expansion` | Game, Expansion |
| `console`, `handheld`, `accessory` | Console, Handheld, Accessory |
| `phone`, `computer`, `tablet`, `player`, `audio`, `other` | Phone, Computer, Tablet, Player, Audio, Other |

- **Consoles and technology are one shelf, Devices, and stay two kinds.** Show both together, with every `format` of the two to choose from.
  A new line gets the kind its `format` belongs to. **Never rewrite a line into the other kind** on your own: an older app would lose sight
  of it. Only when the person changes its type is it another line, as for any correction.
- Names offered for cards, so both apps offer the same ones: Pokémon, Magic: The Gathering, Yu-Gi-Oh!, One Piece, Lorcana,
  Digimon, Star Wars: Unlimited, Baseball, Basketball, Football, Hockey, Soccer. The person may type another.
- **What tells two apart goes in the title**, as a season does: `Saga, volume 3`, `Batman 404`, `Charizard, Base Set 4/102`.
- `title` of a `tech` line is the model, `year` the year it came out.
- **A collection is there while something is in it.** There is no list of collections. Collections are the same when `norm` of
  their names is the same; show the name of the line changed last. An app may keep a new, empty one to itself.
- Renaming a collection corrects the `format` of each thing in it, and of its facts.

## More fields in a title line

| Field | Type | Meaning |
|---|---|---|
| `by` | string | Book: the author, several joined with `, `. Any other kind but a movie or card: who made it. Shown under the title. Left out when unknown. **Not part of the key** |
| `comic` | boolean | `true` for a comic, graphic novel or manga. Left out otherwise. Only with `book`. Not part of the key, like `tv` |
| `pages` | number | Pages of this edition. Only with `book`. Left out when unknown |
| `cover` | number | Open Library's number for the cover. Only with `book`. Left out when unknown |
| `count` | number | How many the person has, when more than one, of any kind. Left out for one |
| `storage`, `battery` | string | As the person wrote them, such as `8 GB` and `83%`. With `tech` or `console`. Each left out when empty. Not part of the key |
| `model`, `color`, `platform` | string | Of a `tech` or `console`: its model number, such as `SCPH-70012`, its color, and what it works with or runs, such as `PlayStation 2`. Each left out when empty. Not part of the key |

- `year` of a book is the year the **work** first came out, not this edition: Open Library's `first_publish_year`.
- `barcode` of a book is its ISBN as 13 digits. Turn a 10-digit ISBN into the 13-digit one. Drop the 5-digit price code that some
  scanners add after a 978 or 979 code. A comic issue's 12 digits may be followed by its 2- or 5-digit code; keep those.
- `wikidata` is used for board games and consoles as for games.
- Adding something already owned keeps `barcode`, `wikidata`, `by`, `comic`, `pages`, `cover`, `count`, `storage`, `battery`,
  `condition` and the other details when the new information lacks them.

## Ratings and statuses

`rating` works for every kind but `console` and `tech`: a device is not rated. Show none, and keep the lines there are. `status` is for these two; the other kinds have none.

| Status | `book` | `boardgame` |
|---|---|---|
| `planned` | Want to read | Want to play |
| `started` | Reading | Playing |
| `finished` | Read | Played |
| `stopped` | Stopped | Stopped |

- A paperback and an audiobook of one book share its rating and status, as a movie on two discs does.
- **For an `item`, a fact also has `format`**, the name of the collection, and the fact's key starts with
  `item|norm(format)|norm(title)|` in place of `item|norm(title)|`. Otherwise `1990` among stamps and `1990` among coins would
  share a rating. When looking for what a fact belongs to, go by collection and title together. No other kind has `format` in a fact.

## How far a book is

Two more values of `what`, only with `kind` `book`. They are separate, so listening does not move the page.

| `what` | Fields |
|---|---|
| `progress` | `value`: the page reached, a whole number from 1. `of`: the last page, left out when unknown. Or `unit`: `"percent"` with `value` 1 to 100 and no `of` |
| `listened` | `value`: whole seconds from the start of the whole audiobook, all its files in order. `of`: its whole length in seconds. Required |

- Saving either one for a book with no status, or `planned`, also saves the status `started`, with today as `date`.
- Playing an audiobook to its end saves `finished` with that day, and takes `listened` away. Reaching the last page does not:
  the person says that they finished it.
- **Save `listened` on pause, on stop, on closing the app and at the end**, not while it plays. Every write is a file to sync. Keep
  the place on the device itself every 10 seconds or so.
- Take a `listened` of another device only when its `of` is within 60 seconds, or 1 percent when that is more, of the length of the
  audiobook here. Another reading of the book has its words elsewhere. When both places count, the one changed last is used.
- Show the one of the two that changed last. A percentage is `value / of`.

## Audiobooks that play

Audiobook files are not in these files, and no path is. Each device shows the audiobooks it finds in the folder its person chose, on
its own Books shelf, as Steam games are shown on the Games shelf. Only their facts are shared.

- One `.m4b` file is one book. A folder with other sound files in it is one book, its files in order of disc, track and then name.
  Folders named like `CD 1`, `Disc 2`, `Part 1` or `Side 1` belong to the folder they are in. A sound file that lies loose in the
  chosen folder itself is a book of its own.
- Title: the album tag of the first file, else the name of the folder or file. Author: the album artist tag, else the artist tag.
  There is no year, so by the rules above it belongs to the owned book with the same title.
- Audiobooks stay out of listening history, scrobbles, likes and shuffles.

## Looking up books

Open Library, free and without an account. Only the ISBN or the typed title is sent.

- `https://openlibrary.org/search.json?q=isbn:<isbn>` or `?q=<title>`, with `&limit=10&fields=key,title,author_name,first_publish_year,cover_i,number_of_pages_median`.
  Say who asks in `User-Agent`, never with the person's name or address. At most one request a second.
- For the pages of the very edition: `https://openlibrary.org/isbn/<isbn>.json`, `number_of_pages`.
- Picture: `https://covers.openlibrary.org/b/id/<cover>-M.jpg?default=false`. Ask by this number, not by ISBN: by ISBN it allows 100 in
  5 minutes. Keep the pictures on the device. Show the title when there is none.
- Name Open Library where its results show, with a link.

A single comic issue, a board game, a console, a device or a card is typed by the person: neither app asks a barcode service about it.
Checked in December 2026: BoardGameGeek wants the app registered, with a token, and no commercial use; Metron and Comic Vine
want an account. UPCitemdb answers 100 requests a day without one, but its terms have not been read yet.
The barcode is kept, and scanning it again finds the one on the shelf.

## What this part does not solve

Two different books with the same title and format and no year count as one. Give one its year.

# Details of discs (version 1)

What is known about a record, CD or tape beyond its line above. It has **files of its own**, since an older app drops fields it does not know
from a `discs-` line. Added December 27, 2026.

`DiscusEdits/discs/disc-details-<device>.jsonl`, with the file rules of owned discs. First line, then one line a disc:

```json
{"type":"discus-disc-details","version":1,"device":"<uuid>","name":"PC"}
{"format":"record","artist":"Pink Floyd","album":"The Dark Side of the Moon","label":"Harvest","catalog":"SHVL 804","tracks":["A1. Speak to Me (1:07)"],"changedAt":1798380000000}
```

| Field | Meaning |
|---|---|
| `format`, `artist`, `album` | The disc, as in its own line. `format` and `album` are required |
| `label`, `catalog` | Its record label and catalog number, several joined with `, ` |
| `tracks` | A list of strings, one a track, as shown: `A1. Speak to Me (1:07)` |
| `edition`, `genre`, `condition`, `place`, `note`, `count`, `photo` | As for titles. `edition` is the pressing |
| `runoutPhoto` | A close photo of the runout etching: a file name, "Photos" above. Left out when none |
| `changedAt`, `removed` | As for owned discs |

Every field but the first three is left out when empty. The same disc, and putting together, are as for owned discs: the key is
`format + "|" +` the album key. Keep fields you do not know. A disc that is renamed takes its details with it: a new line, and `removed` under the
old names. Taking a disc off the shelf leaves its details, so they are back when it is added again.

Looked up only when the person asks: MusicBrainz, by barcode or by artist and album, then `release/<id>?inc=recordings+labels`.

# Photos

The person's own photo of something on a shelf. `photo` in its line is a file name, 32 of `0-9a-f` and `.jpg`: the start of the SHA-256 of the
file. **Use no other name**, so a line cannot point anywhere else. The file is `DiscusEdits/discs/photos/<name>`, written to
`~syncthing~<name>.tmp` and renamed. It is a JPEG of 1200 pixels at most, upright, made again without any metadata, so it does not say where it
was taken. Show it before any other picture. While it has not arrived, show what you would show without it. Files are not deleted.

# Pictures of devices and board games

For a `console`, `tech` or `boardgame` line with `wikidata` and no `photo`: ask Wikidata for the item's image (`P18`), then Wikimedia Commons
(`prop=imageinfo`, `iiprop=url|extmetadata`) for a small copy, who made it and its license. Take it only with a license, keep it on the device, and
show the maker and license with a link to its page. For a disc with a `releaseId` whose album is not in the library: the front from the Cover
Art Archive. Nothing of this goes in a shared file. Without a picture, show a drawing of the kind of thing.

# Lending and prices (version 1)

Who has borrowed something from the shelf, and what was paid for it, for every kind: records, CDs, tapes, movies, shows,
games, books, board games, consoles, technology, trading cards and named collections. It has **files of its own**, so an app that does not
know this part can neither lose nor overwrite it. Nothing above this heading changes. Sample (every name and figure in it is
made up): [belongings-sample.jsonl](belongings-sample.jsonl).

**Borrowers' names and prices are private.** They go only in these files, in the app's private copy of them and in the person's
backups. Never in a log, an error report, the listening history, or anything sent to a lookup service.

## Files

`DiscusEdits/discs/belongings-<device>.jsonl`, one per device, with the file rules of owned discs: the same device id; a device
writes only its own file and reads all the others; UTF-8 without BOM, one JSON object per line; written whole to
`~syncthing~belongings-<device>.tmp`, then renamed; skip `sync-conflict` files and files not ending in `.jsonl`; keep a private
copy and publish from it; do not publish when the private copy cannot be read. First line:

```json
{"type":"discus-belongings","version":1,"device":"<uuid>","name":"PC"}
```

## Lines

**One line holds one fact**, so a loan noted on the phone and a price typed on the PC both stay.

| Field | Type | Meaning |
|---|---|---|
| `what` | string | `loan` or `paid`. Required |
| `kind` | string | `disc` for a record, CD or tape; else the `kind` of its title line (`movie`, `game`, `book`, `boardgame`, `console`, `tech`, `card`, `item`). Required |
| `format` | string | As in the thing's own line: `record`, `cd`, `tape`, `bluray`, a machine, a collection's name. Required |
| `artist` | string | Only with `disc`: its `artist`. May be empty |
| `title` | string | The `album` of a disc, else the `title`. Required |
| `year` | number | The `year` of its title line, when it has one. **Never with `disc`** |
| `who` | string | `loan`: who has it, as typed. Required unless `removed` |
| `date` | string | `loan`: the day it was lent. `paid`: the day it was bought. `yyyy-MM-dd`, left out when not given |
| `due` | string | `loan` only: the day it should be back, `yyyy-MM-dd`. Left out when not given |
| `amount` | string | `paid`: what was paid, digits with a `.` before the decimals, such as `"12.50"`. Not below 0. Required unless `removed` |
| `currency` | string | `paid`: ISO 4217 code, such as `USD`. Required unless `removed` |
| `changedAt`, `removed` | | As for owned discs |

- **`paid` is for the whole line**: with `count` 3, what was paid for all three.
- **One loan per line of the shelf.** A line with `count` 3 has one borrower at a time.
- **Returned** is the `loan` line written again with `removed`: `true`, without `who`, `date` or `due`. A price taken away is
  written the same way, without `amount` or `currency`. A `removed` line needs none of them.
- Loans and prices are about one copy, so unlike a rating **the format counts**: a DVD and a Blu-ray of one movie are two.
- Keep lines with a `what` you do not know, and fields you do not know, when you save your own file.

## Which lines are the same fact

`kind + "|" + norm(format) + "|" + norm(title) + "|" + year + "|" + what`, with `norm` as for owned discs, nothing for an unknown
year, and the text itself, trimmed, when `norm` of the format or title is empty. For `disc`, the `norm(title)` part is the album
key of owned discs, `norm(artist) + "|" + norm(album)`, and the year part is empty.

Put together and change as for owned discs, one fact at a time: the largest `changedAt` wins whole, on a tie a line without
`removed` wins, then the larger device id; `changedAt = max(now, changedAt of the winning line + 1)`; `removed` lines are never
dropped.

## Changing the thing itself

- **Correcting** the artist, album, title, year or format, or renaming a collection, makes it another line of the shelf. Write
  its facts again under the new names and `removed` under the old ones. A fact the new names already have stays as it is.
- **Taking a thing off the shelf** leaves its facts, so they are back when it is added again.
- **Show open loans from the loan lines themselves**, not from the shelf, so a loan of something taken off, or renamed by an
  app without this part, is still listed. The names to show are in the line.

## Insurance list

A file the app writes for the person, not shared by sync. It lists what is owned now, of every kind (not Steam games or
audiobook files), with `count`, what was paid, and a total for each currency, never adding two currencies together. Borrowers
are not in it.
