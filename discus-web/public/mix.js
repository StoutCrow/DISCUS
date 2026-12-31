// Disctop's mixes (DiscusDesktop SongMix.cs): songs like the ones picked. Pure, so it is tested without a server.
// A song qualifies by its genre, by being the seeds' artist, or because the server calls it similar; never by year or luck.
// Disctop also weighs how songs sound and what was played together; the phone has neither.
export const SIZE = 50;
const ARTIST_CAP = 4, SEED_ARTIST_CAP = 6, ENOUGH = 20; // under this many, the artist and genre limits loosen
const CLOSE_ENOUGH = 0.3;

export const normalize = text => (text || "").replace(/[^\p{L}\p{Nd}]/gu, "").toLowerCase();

/** The same song whichever copy or album it is filed under. */
export const songKey = song => (normalize(song.title) ? `${normalize(song.artist)}|${normalize(song.title)}` : String(song.id));

/** The words of a genre, so "Indie Rock" and "Alt. Rock" are half alike and "Hip-Hop" is one word. */
export const genreWords = genre => new Set((genre || "").split(/[ /;,|]+/).map(normalize).filter(w => w && w !== "music"));

const profile = song => ({ artist: normalize(song.artist), genre: genreWords(song.genre), year: song.year || 0 });

function likeness(a, b) {
  if (!a.genre.size || !b.genre.size) return null; // nothing matches nothing
  let shared = 0;
  for (const w of a.genre) if (b.genre.has(w)) shared++;
  return shared / (a.genre.size + b.genre.size - shared);
}

// a seed with no genre tag borrows the words of the same album's songs, or else the same artist's
function withGenre(seed, all) {
  const p = profile(seed);
  if (p.genre.size || !p.artist) return p;
  const theirs = all.filter(s => s.genre?.trim() && normalize(s.artist) === p.artist);
  const album = normalize(seed.album);
  const same = theirs.filter(s => album && normalize(s.album) === album);
  const counts = new Map();
  for (const s of same.length ? same : theirs) counts.set(s.genre, (counts.get(s.genre) || 0) + 1);
  const from = [...counts].sort((a, b) => b[1] - a[1])[0];
  return from ? { ...p, genre: genreWords(from[0]) } : p;
}

/**
 * `seeds`: the songs to be like. `candidates`: where to pick from, the first copy of a song winning.
 * `exclude`: song keys not to pick. `similar`: keys the server called similar.
 * `taste(song)`: 0 never, 1 plain, 2 liked, 3 favorite. `heard(song)`: hours since it was last played.
 */
export function buildMix({ seeds, candidates, exclude = new Set(), similar = new Set(), taste = () => 1, heard = () => Infinity, count = SIZE, random = Math.random }) {
  const all = [...candidates];
  const near = seeds.map(s => withGenre(s, all));
  if (!near.length) return [];
  const seedArtists = new Set(near.map(s => s.artist).filter(Boolean));
  const seen = new Set(exclude);
  const scored = [];
  for (const song of all) {
    const key = songKey(song);
    if (seen.has(key)) continue;
    seen.add(key);
    const liking = taste(song);
    if (!liking) continue;
    const p = profile(song);
    // the nearest few seeds, not their average: an averaged playlist of two kinds of music resembles neither
    const alike = near.map(s => likeness(p, s) ?? 0).sort((a, b) => b - a).slice(0, 3);
    const sameArtist = seedArtists.has(p.artist), told = similar.has(key);
    if (alike[0] < CLOSE_ENOUGH && !sameArtist && !told) continue;
    const gaps = p.year ? near.filter(s => s.year).map(s => Math.abs(s.year - p.year)) : [];
    const gap = gaps.length ? Math.min(...gaps) : null;
    let score = (2 * alike.reduce((a, b) => a + b, 0)) / alike.length + (gap == null ? 0 : 0.4 * (1 - Math.min(gap, 20) / 20))
      + (sameArtist ? 0.5 : 0) + (told ? 0.8 : 0) + (liking === 3 ? 0.5 : liking === 2 ? 0.25 : 0);
    const hours = heard(song);
    score -= hours < 12 ? 1 : hours < 168 ? 0.3 : 0;
    scored.push({ song, artist: p.artist, score: score + random() * 0.25 });
  }
  const left = scored.sort((a, b) => b.score - a.score);
  const picks = [], recent = [], taken = new Map();
  // no artist twice in three songs where there is a choice, and (when capped) no artist taking over
  const order = (want, capped) => {
    const room = s => !capped || !s.artist || (taken.get(s.artist) || 0) < (seedArtists.has(s.artist) ? SEED_ARTIST_CAP : ARTIST_CAP);
    while (picks.length < want) {
      let i = left.findIndex(s => room(s) && (!s.artist || !recent.includes(s.artist)));
      if (i < 0) i = left.findIndex(s => room(s) && recent.at(-1) !== s.artist);
      if (i < 0) i = left.findIndex(room);
      if (i < 0) break;
      const [next] = left.splice(i, 1);
      picks.push(next);
      taken.set(next.artist, (taken.get(next.artist) || 0) + 1);
      recent.push(next.artist);
      if (recent.length > 2) recent.shift();
    }
  };
  order(count, true);
  order(Math.min(ENOUGH, count), false); // more by the same artists beats a stub
  return spaced(picks);
}

// the same songs, with an artist's songs moved apart where the list has others to put between them
function spaced(left) {
  const out = [];
  let last = "";
  while (left.length) {
    // the artist with the most songs still to place goes first, so they do not pile up at the end
    const counts = new Map();
    for (const x of left) if (x.artist) counts.set(x.artist, (counts.get(x.artist) || 0) + 1);
    const crowded = [...counts].find(([, n]) => n * 2 > left.length)?.[0];
    let i = crowded && crowded !== last ? left.findIndex(x => x.artist === crowded) : left.findIndex(x => !x.artist || x.artist !== last);
    const [next] = left.splice(Math.max(i, 0), 1);
    out.push(next.song);
    last = next.artist;
  }
  return out;
}
