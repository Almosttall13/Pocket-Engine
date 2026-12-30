// What to download for a card, and where to put it. No network and no image work here: see fetch-art.mjs.
import { normalize, sourceSet } from '../localization/cards.mjs';
import { ORIGIN } from '../localization/source.mjs';

export const WIDTH = 616;
export const HEIGHT = 384;
export const MAX_BYTES = 128 * 1024; // the cap clients/tools/Test-Artwork.ps1 enforces
// How far down a full-art picture the crop starts, as a part of its height. The Pokemon's head is usually in this band.
export const FULL_ART_TOP = 0.12;
// The part of a printed two-star ex card between its name bar and its attack text (its picture reaches the frame).
const PRINTED_CARD = { left: 14 / 367, top: 60 / 512, width: 340 / 367 };

export const isSecret = detail => detail.secret === true;
const rarity = detail => detail.rarity?.code ?? '';
const level = detail => detail.rarity?.level ?? 0;
const illustration = detail => detail.illustrations?.[0];

/** Two printings of one card: everything that plays is the same; only the art, the rarity or the set differs. */
export function sameCard(a, b) {
  const moves = list => (list ?? []).map(m => [normalize(m.name), normalize(m.text), m.damage ?? null]);
  const key = d => JSON.stringify([d.category, normalize(d.name), d.hp ?? null, normalize(d.evolvesFrom), moves(d.abilities), moves(d.attacks), normalize(d.text)]);
  return key(a) === key(b);
}

/**
 * Which picture a card gets: its own illustration; else the illustration of another printing of the same card; else,
 * for an ex card, its two-star printing's picture cut out of the card image (`lowResolution`). Null when there is none.
 */
export function chooseArt(detail, printings) {
  if (illustration(detail)) return { print: detail, path: illustration(detail) };
  const others = printings.filter(p => p.id !== detail.id && sameCard(p, detail)).sort((a, b) => level(a) - level(b) || a.id.localeCompare(b.id));
  const illustrated = others.find(illustration);
  if (illustrated) return { print: illustrated, path: illustration(illustrated) };
  const fullArt = [detail, ...others].find(p => p.ex && rarity(p) === 'SAR_SR' && p.image);
  return fullArt ? { print: fullArt, path: fullArt.image, printedCard: true, lowResolution: true } : null;
}

/** The rectangle to cut from a picture, in its own pixels. `top` (0 to 1) overrides where a tall picture's crop starts. */
export function cropBox({ width, height }, { printedCard = false, top } = {}) {
  const left = printedCard ? Math.round(PRINTED_CARD.left * width) : 0;
  let w = printedCard ? Math.round(PRINTED_CARD.width * width) : width;
  let h = Math.round(w * HEIGHT / WIDTH);
  if (h > height) { h = height; w = Math.round(h * WIDTH / HEIGHT); return { left: Math.round((width - w) / 2), top: 0, width: w, height: h }; }
  const wanted = top ?? (printedCard ? PRINTED_CARD.top : height > width ? FULL_ART_TOP : (height - h) / 2 / height);
  return { left, top: Math.min(height - h, Math.max(0, Math.round(wanted * height))), width: w, height: h };
}

/** "B3-101", "PROMO-A-14" or "P-A-014" as { set, number }; the set is in the source's spelling, upper case. */
export function parseId(text) {
  const match = /^(.+)-(\d+)$/.exec(text.trim());
  if (!match) throw new Error(`Not a card id: ${text}`);
  return { set: sourceSet(match[1]), number: Number(match[2]) };
}

const slug = name => normalize(name).normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase()
  .replace(/♀/g, '-f').replace(/♂/g, '-m').replace(/'/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');

/** The artwork.json key and file names of a card. A card in data/cards keeps its own ids, which can differ in case from the source's. */
export function names({ code, number, name, card, setId }, setFolders = new Set()) {
  const set = setId ?? code.replace(/^PROMO-/, 'P-');
  const id = card?.id ?? `${set}-${String(number).padStart(3, '0')}`;
  const folder = set.toLowerCase();
  const file = `${setFolders.has(folder) ? `${folder}/` : ''}${id.toLowerCase()}-${slug(name)}`;
  return { key: `${set}:${id}`, png: `png/${file}.png`, webp: `webp/${file}.webp` };
}

export function manifestEntry(name, art) {
  const artist = art.print.illustrator;
  return {
    images: { png: name.png, webp: name.webp },
    ...(artist ? { artist } : {}),
    sourceUrl: imageUrl(art.path),
    ...(artist ? { credit: `Illustration by ${artist}` } : {}),
  };
}

/** What crops.json calls a picture. Every printing that borrows the picture shares its crop. */
export const pictureName = path => path.split('/').pop().replace(/(_Illustration)?\.png$/, '');

/** Pictures come from this source's /cards/ only, whatever its JSON says. */
export function imageUrl(path) {
  const url = new URL(path, ORIGIN);
  if (url.origin !== ORIGIN || !url.pathname.startsWith('/cards/') || !url.pathname.endsWith('.png') || url.search || url.hash)
    throw new Error(`Unsupported picture URL: ${url}`);
  return url.href;
}
