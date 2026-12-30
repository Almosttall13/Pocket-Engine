#!/usr/bin/env node
import { existsSync } from 'node:fs';
import { readFile, readdir, rename, mkdir } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import sharp from 'sharp';
import { inventory, normalize, sourceSet } from '../localization/cards.mjs';
import { Source, atomicWrite, json } from '../localization/source.mjs';
import { HEIGHT, MAX_BYTES, WIDTH, chooseArt, cropBox, imageUrl, isSecret, manifestEntry, names, parseId, pictureName } from './art.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const HELP = `Download card art as ${WIDTH}x${HEIGHT} WebP files and list it in artwork.json.

  node tools/card-art/fetch-art.mjs                    released cards that have no art
  node tools/card-art/fetch-art.mjs --cards B3-101,B3-102
  node tools/card-art/fetch-art.mjs --cards-file ids.txt
  node tools/card-art/fetch-art.mjs --sets B3,B4a      every card of a set, encoded or not
  node tools/card-art/fetch-art.mjs --all              every card of every set

Released cards get their art in data/images. Other cards get it in data/images/unreleased, which no build
packages; once such a card is released, the next run moves its art to data/images.

  --out <folder>   write everything there instead (artwork.json and webp/)
  --force          replace art that is already there
  --dry-run        say what would be downloaded; write nothing
  --refresh        read the card lists again instead of the cached ones (after a new set)
  --interval <ms>  time between downloads (default 300)`;

/** Every numbered printing in the source's English card lists. (Three Mew are listed with negative numbers; they are not cards of a set.) */
export async function catalogs(source) {
  const root = await source.get('/cards/catalog.json');
  if (root.schemaVersion !== 2 || !Array.isArray(root.expansions)) throw new Error('Unsupported source catalog schema');
  const prints = [];
  for (const expansion of root.expansions) {
    const path = expansion.catalogs?.en_US;
    if (path) for (const card of (await source.get(path)).cards) if (card.number > 0) prints.push({ ...card, code: expansion.code });
  }
  return prints;
}

/** Downloads one picture, waiting between requests and trying a transient failure three times. */
export function downloader(interval, request = fetch) {
  let last = 0;
  return async path => {
    const url = imageUrl(path);
    for (let attempt = 0; ; attempt++) {
      await delay(Math.max(0, last + interval - Date.now()));
      last = Date.now();
      try {
        const response = await request(url, { signal: AbortSignal.timeout(30_000), redirect: 'error', headers: { 'User-Agent': 'PocketEngine-card-art/1.0', Accept: 'image/png' } });
        if (!response.ok) throw Object.assign(new Error(`HTTP ${response.status}: ${url}`), { final: response.status < 500 && response.status !== 429 });
        return Buffer.from(await response.arrayBuffer());
      } catch (error) {
        if (error.final || attempt >= 2) throw error;
        await delay(1000 * 2 ** attempt);
      }
    }
  };
}

/** The key a store lists a card's art under, when the file is there. Some older keys spell the set differently ("B3b:" and "B3B:"). */
export function findArt(store, key) {
  store.keys ??= new Map(Object.keys(store.entries).map(k => [k.toUpperCase(), k]));
  const found = store.keys.get(key.toUpperCase());
  return found && existsSync(join(store.root, store.entries[found].images.webp)) ? found : undefined;
}

/** Cuts the picture to size and saves it at the best quality that stays under the cap. */
export async function toWebp(bytes, options) {
  const box = cropBox(await sharp(bytes).metadata(), options);
  const picture = await sharp(bytes).flatten({ background: '#ffffff' }).extract(box).resize(WIDTH, HEIGHT, { fit: 'fill' }).png().toBuffer();
  for (const quality of [85, 80, 74, 66, 56, 45]) {
    const webp = await sharp(picture).webp({ quality, effort: 6 }).toBuffer();
    if (webp.length <= MAX_BYTES) return webp;
  }
  throw new Error('Too large even at the lowest quality');
}

async function run(argv) {
  const { values: o } = parseArgs({ args: argv, options: {
    cards: { type: 'string' }, 'cards-file': { type: 'string' }, sets: { type: 'string' }, all: { type: 'boolean' }, out: { type: 'string' },
    force: { type: 'boolean' }, 'dry-run': { type: 'boolean' }, refresh: { type: 'boolean' }, interval: { type: 'string', default: '300' }, help: { type: 'boolean' },
  } });
  if (o.help) return console.log(HELP);
  if (['cards', 'cards-file', 'sets', 'all'].filter(k => o[k]).length > 1) throw new Error('Use one of --cards, --cards-file, --sets and --all');
  const interval = Number(o.interval);
  if (!(interval >= 0)) throw new Error('--interval needs a number of milliseconds');

  const repo = resolve(here, '../..');
  const open = async root => {
    const path = join(root, 'artwork.json');
    return { root, path, entries: existsSync(path) ? JSON.parse(await readFile(path, 'utf8')) : {}, changed: false };
  };
  const main = await open(resolve(o.out ?? join(repo, 'data/images')));
  const waiting = o.out ? main : await open(join(repo, 'data/images/unreleased'));
  const crops = JSON.parse(await readFile(join(here, 'crops.json'), 'utf8'));
  // Some sets have a folder of their own under webp/; the rest share it. Another --out gets the same layout, so its files can be copied over.
  const setFolders = new Set((await readdir(join(repo, 'data/images/webp'), { withFileTypes: true })).filter(e => e.isDirectory()).map(e => e.name));

  const source = new Source(join(here, '.work/cache'), { offline: false, refresh: o.refresh, interval: Math.min(interval, 300) });
  const prints = await catalogs(source);
  const byId = new Map(prints.map(p => [`${sourceSet(p.code)}:${p.number}`, p]));
  const byName = Map.groupBy(prints, p => normalize(p.name));
  const encoded = new Map();
  for (const entry of await inventory(repo)) {
    const document = JSON.parse(await readFile(join(repo, entry.file), 'utf8'));
    encoded.set(`${entry.set}:${entry.number}`, { card: entry.card, setId: document.setId });
  }

  let wanted;
  if (o.cards || o['cards-file']) {
    const ids = (o.cards ?? await readFile(o['cards-file'], 'utf8')).split(/[\s,]+/).filter(Boolean).map(parseId);
    wanted = ids.map(({ set, number }) => `${set}:${number}`);
  } else if (o.sets) {
    const sets = o.sets.split(',').map(sourceSet);
    for (const set of sets) if (!prints.some(p => sourceSet(p.code) === set)) throw new Error(`The source has no set ${set}`);
    wanted = [...byId.keys()].filter(k => sets.includes(k.split(':')[0]));
  } else wanted = o.all ? [...byId.keys()] : [...encoded.keys()];

  const download = downloader(interval);
  const count = { saved: 0, moved: 0, present: 0, secret: 0 };
  const lowResolution = [], none = [], failed = [];
  const save = async () => {
    for (const store of new Set([main, waiting])) if (store.changed) { await atomicWrite(store.path, json(store.entries)); store.changed = false; }
  };
  for (const id of new Set(wanted)) {
    const print = byId.get(id);
    if (!print) { failed.push(`${id.replace(':', '-')}: the source has no such card`); continue; }
    const name = names({ code: print.code, number: print.number, name: print.name, ...encoded.get(id) }, setFolders);
    const target = encoded.has(id) ? main : waiting;
    const [inMain, inWaiting] = [main, waiting].map(store => findArt(store, name.key));
    if (!o.force && (inMain || (inWaiting && target === waiting))) { count.present++; continue; }
    if (!o.force && inWaiting) {
      count.moved++;
      if (o['dry-run']) { console.log(`${name.key}  from data/images/unreleased`); continue; }
      await mkdir(dirname(join(main.root, name.webp)), { recursive: true });
      await rename(join(waiting.root, waiting.entries[inWaiting].images.webp), join(main.root, name.webp));
      main.entries[name.key] = { ...waiting.entries[inWaiting], images: { png: name.png, webp: name.webp } };
      delete waiting.entries[inWaiting];
      main.changed = waiting.changed = true;
      await save();
      continue;
    }
    try {
      const detail = await source.get(print.details);
      // Asked for by set, the secret printings are other art of cards the set already has.
      if ((o.sets || o.all) && isSecret(detail)) { count.secret++; continue; }
      let art = chooseArt(detail, []);
      if (!art || art.lowResolution) {
        const others = [];
        for (const p of byName.get(normalize(print.name))) others.push(await source.get(p.details));
        art = chooseArt(detail, others);
      }
      if (!art) { none.push(`${name.key.split(':')[1]} ${print.name}`); continue; }
      if (o['dry-run']) console.log(`${name.key}  ${imageUrl(art.path)}`);
      else {
        const crop = crops[pictureName(art.path)];
        const store = inMain ? main : target; // --force replaces art where it is
        await atomicWrite(join(store.root, name.webp), await toWebp(await download(art.path), { printedCard: art.printedCard, top: crop }));
        store.entries[(store === main ? inMain : inWaiting) ?? name.key] = manifestEntry(name, art);
        store.changed = true;
        if (store === main && inWaiting && main !== waiting) { delete waiting.entries[inWaiting]; waiting.changed = true; }
        if ((count.saved + 1) % 25 === 0) { await save(); console.log(`${count.saved + 1} saved`); } // a stopped run continues from here
      }
      count.saved++;
      if (art.lowResolution) lowResolution.push(`${name.key.split(':')[1]} ${print.name}`);
    } catch (error) { failed.push(`${id.replace(':', '-')} ${print.name}: ${error.message}`); }
  }
  await save();

  console.log(`${o['dry-run'] ? 'Would save' : 'Saved'} ${count.saved}; ${count.present} already had art${count.moved ? `; ${count.moved} moved from data/images/unreleased` : ''}${count.secret ? `; ${count.secret} secret printings left out` : ''}.`);
  if (lowResolution.length) console.log(`Cut from a card image, so less sharp (${lowResolution.length}): ${lowResolution.join(', ')}`);
  if (none.length) console.log(`No usable picture at the source (${none.length}): ${none.join(', ')}`);
  if (failed.length) { console.error(`Failed (${failed.length}):\n  ${failed.join('\n  ')}`); process.exitCode = 1; }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url))
  run(process.argv.slice(2)).catch(error => { console.error(error.message); process.exitCode = 1; });
