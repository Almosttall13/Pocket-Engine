#!/usr/bin/env node
import { readFile, readdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';
import jsQR from 'jsqr';
import sharp from 'sharp';

export const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const DEFAULT_MAP = fileURLToPath(new URL('./card-map.json', import.meta.url));
const ENERGY = new Map([
  [1, 'grass'], [2, 'fire'], [3, 'water'], [4, 'lightning'], [5, 'psychic'],
  [6, 'fighting'], [7, 'darkness'], [8, 'metal'], [10, 'dragon'], [11, 'colorless'],
]);

export function decodePayload(text) {
  const encoded = text.trim();
  // Buffer.from(base64) silently ignores garbage; reject it before decoding.
  if (!/^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/.test(encoded))
    throw new Error('The QR text is not a valid Base64 deck payload.');
  const bytes = Buffer.from(encoded, 'base64');
  if (bytes.toString('base64') !== encoded) throw new Error('Noncanonical Base64 deck payload.');
  let offset = 0;
  const take = (count) => {
    if (offset + count > bytes.length) throw new Error('Truncated deck payload.');
    const result = bytes.subarray(offset, offset + count);
    offset += count;
    return result;
  };
  const group = (trainer) => {
    const count = take(1)[0];
    if (count > 20) throw new Error('A deck card group cannot contain more than 20 cards.');
    return Array.from({ length: count }, () => {
      const id = take(3).readUIntBE(0, 3);
      if (trainer ? id <= 10_000_000 : id === 0 || id >= 10_000_000)
        throw new Error(`Invalid ${trainer ? 'Trainer' : 'Pokémon'} entity ID: ${id}.`);
      return id;
    });
  };
  const trainers = group(true);
  const pokemon = group(false);
  if (trainers.length + pokemon.length !== 20) throw new Error('A Pocket Engine deck must contain exactly 20 cards.');
  const energyCount = take(1)[0];
  // A code shared from the game's deck builder can select no Energy (count 0); the importer then needs --energy.
  if (energyCount > 3) throw new Error('Expected 0–3 selected Energy types.');
  const energyTypes = Array.from(take(energyCount), (value) => {
    if (!ENERGY.has(value)) throw new Error(`Unknown Energy value: ${value}.`);
    return ENERGY.get(value);
  });
  if (new Set(energyTypes).size !== energyCount) throw new Error('Duplicate selected Energy types.');
  if (offset !== bytes.length) throw new Error('Unexpected trailing bytes in deck payload.');
  return { trainers, pokemon, energyTypes };
}

// Draws a module grid (true = dark) as a clean black-on-white QR with a four-module
// quiet zone and lets jsQR decode it. The three finder patterns and the timing
// patterns are fixed QR structure, not deck data, so they are redrawn: decorated
// codes render them as rounded marks that do not sample cleanly. Data modules
// lost under a centre icon stay light; jsQR's error correction recovers them.
export function decodeModules(modules) {
  const n = modules.length;
  const grid = modules.map(row => [...row]);
  for (const [x, y] of [[0, 0], [n - 7, 0], [0, n - 7]]) {
    for (let dy = -1; dy <= 7; dy++) for (let dx = -1; dx <= 7; dx++) {
      const gx = x + dx, gy = y + dy;
      if (gx < 0 || gy < 0 || gx >= n || gy >= n) continue;
      grid[gy][gx] = dx >= 0 && dy >= 0 && dx <= 6 && dy <= 6 &&
        (dx === 0 || dy === 0 || dx === 6 || dy === 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4));
    }
  }
  for (let i = 8; i < n - 8; i++) grid[6][i] = grid[i][6] = i % 2 === 0;
  const scale = 8;
  const side = (n + 8) * scale;
  const pixels = new Uint8ClampedArray(side * side * 4).fill(255);
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    if (!grid[y][x]) continue;
    for (let dy = 0; dy < scale; dy++) for (let dx = 0; dx < scale; dx++) {
      const i = (((y + 4) * scale + dy) * side + (x + 4) * scale + dx) * 4;
      pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
    }
  }
  return jsQR(pixels, side, side, { inversionAttempts: 'dontInvert' })?.data ?? null;
}

// The supplied SVGs have a 53×53 version-9 QR grid, four modules of quiet
// space, dotted data, and separately drawn finder marks. Read the vector
// modules directly: rasterizing the tiny dots makes many scanners miss them.
export function decodeDottedSvg(svg) {
  const attribute = (tag, name) => new RegExp(`\\b${name}\\s*=\\s*["']([^"']*)["']`).exec(tag)?.[1];
  const root = /<svg\b[^>]*>/i.exec(svg)?.[0];
  if (!root || attribute(root, 'viewBox')?.trim().split(/[\s,]+/).map(Number).join(' ') !== '0 0 61 61') return null;
  const modules = Array.from({ length: 53 }, () => Array(53).fill(false));
  let dots = 0;
  for (const [tag] of svg.matchAll(/<circle\b[^>]*>/gi)) {
    if (Number(attribute(tag, 'r')) !== 0.35) continue;
    const x = Number(attribute(tag, 'cx')) - 4.5;
    const y = Number(attribute(tag, 'cy')) - 4.5;
    if (!Number.isInteger(x) || !Number.isInteger(y) || x < 0 || x >= 53 || y < 0 || y >= 53) return null;
    modules[y][x] = true;
    dots++;
  }
  if (dots < 500) return null;
  return decodeModules(modules);
}

// ---- Raster dotted codes (in-game deck QR screenshots) ----------------------
// The game draws each dark module as a separate dot, the finder marks as rounded
// rings around a rounded square, and a deck-box icon in the centre. Ordinary
// scanners look for solid runs and miss it. Instead: binarize, find connected
// components, locate the three finder marks (a hollow ring with a solid block at
// its centre), sample the module grid in the affine frame the finders give, then
// fit that frame to the dots themselves (so scale, aspect and rotation do not matter).

function luminance(data, channels) {
  const out = new Float32Array(data.length / channels);
  for (let i = 0, p = 0; p < out.length; i += channels, p++)
    out[p] = 0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2];
  return out;
}

function otsu(gray) {
  const hist = new Float64Array(256);
  for (const v of gray) hist[Math.max(0, Math.min(255, Math.round(v)))]++;
  let sum = 0;
  for (let i = 0; i < 256; i++) sum += i * hist[i];
  let weightB = 0, sumB = 0, best = 0, threshold = 128;
  for (let t = 0; t < 256; t++) {
    weightB += hist[t];
    if (!weightB) continue;
    const weightF = gray.length - weightB;
    if (!weightF) break;
    sumB += t * hist[t];
    const between = weightB * weightF * (sumB / weightB - (sum - sumB) / weightF) ** 2;
    if (between > best) { best = between; threshold = t; }
  }
  return threshold;
}

// Dark where the pixel is below the mean of its neighbourhood by a margin: copes
// with the game's blue gradient and with dark UI around a full-screen capture.
function adaptiveDark(gray, width, height, radius) {
  const integral = new Float64Array((width + 1) * (height + 1));
  for (let y = 0; y < height; y++) {
    let row = 0;
    for (let x = 0; x < width; x++) {
      row += gray[y * width + x];
      integral[(y + 1) * (width + 1) + x + 1] = integral[y * (width + 1) + x + 1] + row;
    }
  }
  const dark = new Uint8Array(width * height);
  for (let y = 0; y < height; y++) {
    const y0 = Math.max(0, y - radius), y1 = Math.min(height, y + radius + 1);
    for (let x = 0; x < width; x++) {
      const x0 = Math.max(0, x - radius), x1 = Math.min(width, x + radius + 1);
      const total = integral[y1 * (width + 1) + x1] - integral[y0 * (width + 1) + x1]
        - integral[y1 * (width + 1) + x0] + integral[y0 * (width + 1) + x0];
      dark[y * width + x] = gray[y * width + x] < total / ((x1 - x0) * (y1 - y0)) - 12 ? 1 : 0;
    }
  }
  return dark;
}

function components(dark, width, height) {
  const labels = new Int32Array(width * height).fill(-1);
  const found = [];
  const stack = [];
  for (let start = 0; start < dark.length; start++) {
    if (!dark[start] || labels[start] >= 0) continue;
    const c = { area: 0, sx: 0, sy: 0, minX: width, minY: height, maxX: 0, maxY: 0 };
    labels[start] = found.length;
    stack.push(start);
    while (stack.length) {
      const p = stack.pop();
      const x = p % width, y = (p - x) / width;
      c.area++; c.sx += x; c.sy += y;
      if (x < c.minX) c.minX = x; if (x > c.maxX) c.maxX = x;
      if (y < c.minY) c.minY = y; if (y > c.maxY) c.maxY = y;
      for (const q of [x > 0 ? p - 1 : -1, x < width - 1 ? p + 1 : -1, y > 0 ? p - width : -1, y < height - 1 ? p + width : -1])
        if (q >= 0 && dark[q] && labels[q] < 0) { labels[q] = found.length; stack.push(q); }
    }
    c.cx = c.sx / c.area; c.cy = c.sy / c.area;
    c.w = c.maxX - c.minX + 1; c.h = c.maxY - c.minY + 1;
    found.push(c);
  }
  return found;
}

function findFinders(parts) {
  // A finder: a square-ish hollow ring whose centre holds a solid block about 3/7 of its width.
  const blocks = parts.filter(c => c.area >= 9 && c.w / c.h > 0.7 && c.w / c.h < 1.4 && c.area > 0.6 * c.w * c.h);
  const candidates = [];
  for (const ring of parts) {
    if (ring.w < 14 || ring.h < 14 || ring.w / ring.h < 0.75 || ring.w / ring.h > 1.33) continue;
    if (ring.area > 0.75 * ring.w * ring.h) continue;
    const mx = ring.minX + ring.w / 2, my = ring.minY + ring.h / 2;
    const block = blocks.find(b => b !== ring && Math.abs(b.cx - mx) < ring.w * 0.12 && Math.abs(b.cy - my) < ring.h * 0.12 &&
      b.w / ring.w > 0.25 && b.w / ring.w < 0.6);
    if (block) candidates.push({ x: block.cx, y: block.cy, size: (ring.w + ring.h) / 2, inner: block });
  }
  // Pick the three that best form an isosceles right triangle of similar marks.
  let best = null;
  for (let a = 0; a < candidates.length; a++) for (let b = a + 1; b < candidates.length; b++) for (let c = b + 1; c < candidates.length; c++) {
    const trio = [candidates[a], candidates[b], candidates[c]];
    const sizes = trio.map(t => t.size);
    if (Math.max(...sizes) / Math.min(...sizes) > 1.4) continue;
    for (let k = 0; k < 3; k++) {
      const corner = trio[k], p = trio[(k + 1) % 3], q = trio[(k + 2) % 3];
      const u = [p.x - corner.x, p.y - corner.y], v = [q.x - corner.x, q.y - corner.y];
      const lu = Math.hypot(...u), lv = Math.hypot(...v);
      if (lu < corner.size * 2 || lv < corner.size * 2) continue;
      const score = Math.abs(lu - lv) / Math.max(lu, lv) + Math.abs(u[0] * v[0] + u[1] * v[1]) / (lu * lv);
      if (score > 0.15 || (best && score >= best.score)) continue;
      // Image y points down: TR × BL is positive when walking clockwise from TL.
      const [tr, bl] = u[0] * v[1] - u[1] * v[0] > 0 ? [p, q] : [q, p];
      best = { score, tl: corner, tr, bl };
    }
  }
  return best;
}

// Candidate data dots: small, roughly round components, no larger than a finder's centre block.
function dotsOf(parts, finders) {
  const limit = finders.tl.inner.area / 3;
  const dots = parts.filter(c => c.area >= 2 && c.area <= limit && c.w / c.h > 0.6 && c.w / c.h < 1.67);
  if (dots.length < 30) return [];
  const areas = dots.map(d => d.area).sort((a, b) => a - b);
  const median = areas[areas.length >> 1];
  return dots.filter(d => d.area > median * 0.5 && d.area < median * 1.8);
}

// The frame from finder centres to module centres: (i, j) → origin + i·u + j·v.
function finderFrame(finders, n) {
  const span = n - 7;
  const u = [(finders.tr.x - finders.tl.x) / span, (finders.tr.y - finders.tl.y) / span];
  const v = [(finders.bl.x - finders.tl.x) / span, (finders.bl.y - finders.tl.y) / span];
  return { origin: [finders.tl.x - 3 * (u[0] + v[0]), finders.tl.y - 3 * (u[1] + v[1])], u, v };
}

// Decorated finder marks need not sit exactly on the module grid, so refit the
// frame to the data dots themselves: snap each dot to its nearest module and
// solve the least-squares affine map from module indices to dot centres.
function refineFrame(frame, dots, n) {
  // First remove any constant sub-module offset (decorated finders are often drawn
  // a little outside their 7×7 block): the circular mean of each dot's fractional
  // module position gives it, even when the offset is close to half a module.
  {
    const { origin, u, v } = frame;
    const det = u[0] * v[1] - u[1] * v[0];
    if (!det) return frame;
    let si = 0, ci = 0, sj = 0, cj = 0;
    for (const d of dots) {
      const px = d.cx - origin[0], py = d.cy - origin[1];
      const fi = (px * v[1] - py * v[0]) / det, fj = (py * u[0] - px * u[1]) / det;
      si += Math.sin(2 * Math.PI * fi); ci += Math.cos(2 * Math.PI * fi);
      sj += Math.sin(2 * Math.PI * fj); cj += Math.cos(2 * Math.PI * fj);
    }
    const di = Math.atan2(si, ci) / (2 * Math.PI), dj = Math.atan2(sj, cj) / (2 * Math.PI);
    frame = { origin: [origin[0] + di * u[0] + dj * v[0], origin[1] + di * u[1] + dj * v[1]], u, v };
  }
  for (let round = 0; round < 3; round++) {
    const { origin, u, v } = frame;
    const det = u[0] * v[1] - u[1] * v[0];
    if (!det) return frame;
    // Normal equations for x = a + b·i + c·j (and the same for y).
    const m = Array.from({ length: 3 }, () => [0, 0, 0]);
    const rx = [0, 0, 0], ry = [0, 0, 0];
    let used = 0;
    for (const d of dots) {
      const px = d.cx - origin[0], py = d.cy - origin[1];
      const fi = (px * v[1] - py * v[0]) / det, fj = (py * u[0] - px * u[1]) / det;
      const i = Math.round(fi), j = Math.round(fj);
      if (i < 0 || j < 0 || i >= n || j >= n || Math.hypot(fi - i, fj - j) > 0.3) continue;
      const row = [1, i, j];
      for (let a = 0; a < 3; a++) {
        for (let b = 0; b < 3; b++) m[a][b] += row[a] * row[b];
        rx[a] += row[a] * d.cx; ry[a] += row[a] * d.cy;
      }
      used++;
    }
    if (used < 30) return frame;
    const solve = (rhs) => {
      const a = m.map((row, k) => [...row, rhs[k]]);
      for (let c = 0; c < 3; c++) {
        let p = c;
        for (let r = c + 1; r < 3; r++) if (Math.abs(a[r][c]) > Math.abs(a[p][c])) p = r;
        [a[c], a[p]] = [a[p], a[c]];
        if (Math.abs(a[c][c]) < 1e-9) return null;
        for (let r = 0; r < 3; r++) if (r !== c) {
          const f = a[r][c] / a[c][c];
          for (let k = c; k < 4; k++) a[r][k] -= f * a[c][k];
        }
      }
      return a.map((row, k) => row[3] / row[k]);
    };
    const x = solve(rx), y = solve(ry);
    if (!x || !y) return frame;
    frame = { origin: [x[0], y[0]], u: [x[1], y[1]], v: [x[2], y[2]] };
  }
  return frame;
}

function sampleGrid(dark, width, height, frame, n) {
  const { origin, u, v } = frame;
  const radius = Math.max(0, Math.floor(Math.min(Math.hypot(...u), Math.hypot(...v)) * 0.18));
  const modules = Array.from({ length: n }, () => Array(n).fill(false));
  for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) {
    const x = Math.round(origin[0] + i * u[0] + j * v[0]);
    const y = Math.round(origin[1] + i * u[1] + j * v[1]);
    let on = 0, all = 0;
    for (let dy = -radius; dy <= radius; dy++) for (let dx = -radius; dx <= radius; dx++) {
      const px = x + dx, py = y + dy;
      if (px < 0 || py < 0 || px >= width || py >= height) continue;
      all++; on += dark[py * width + px];
    }
    modules[j][i] = all > 0 && on * 2 > all;
  }
  return modules;
}

export function decodeDottedRaster(rgba, width, height, channels = 4) {
  const gray = luminance(rgba, channels);
  const threshold = otsu(gray);
  const global = Uint8Array.from(gray, v => (v <= threshold ? 1 : 0));
  for (const dark of [global, adaptiveDark(gray, width, height, Math.max(8, Math.round(Math.min(width, height) / 16)))]) {
    const parts = components(dark, width, height);
    const finders = findFinders(parts);
    if (!finders) continue;
    const distance = (Math.hypot(finders.tr.x - finders.tl.x, finders.tr.y - finders.tl.y) +
      Math.hypot(finders.bl.x - finders.tl.x, finders.bl.y - finders.tl.y)) / 2;
    const dots = dotsOf(parts, finders);
    // A finder mark spans about seven modules, which puts the QR size within a few
    // versions; try sizes (17 + 4·version) nearest that first. A wrong size never decodes.
    const size = (finders.tl.size + finders.tr.size + finders.bl.size) / 3;
    const estimate = distance / (size / 7) + 7;
    const sizes = Array.from({ length: 40 }, (_, v) => 21 + 4 * v)
      .filter(n => Math.abs(n - estimate) <= Math.max(4, estimate * 0.2))
      .sort((a, b) => Math.abs(a - estimate) - Math.abs(b - estimate));
    for (const n of sizes) {
      const grid = sampleGrid(dark, width, height, refineFrame(finderFrame(finders, n), dots, n), n);
      const text = decodeModules(grid);
      if (text) return text;
    }
  }
  return null;
}

export async function readPayload(input) {
  const bytes = await readFile(input);
  const extension = path.extname(input).toLowerCase();
  if (extension === '.txt') return bytes.toString('utf8').trim();
  if (extension === '.svg') {
    const decoded = decodeDottedSvg(bytes.toString('utf8'));
    if (decoded) return decoded;
  }
  // Any format sharp reads (PNG, JPEG, WebP, GIF, AVIF, TIFF, SVG). Conventional
  // codes go through jsQR directly; in-game dotted codes through the reader above.
  const image = sharp(bytes, { density: 300, limitInputPixels: 50_000_000 }).rotate()
    .flatten({ background: '#ffffff' }).toColourspace('srgb').ensureAlpha();
  const { width = 0, height = 0 } = await image.clone().metadata();
  const attempts = [];
  // Work near the original resolution (dots need pixels) but cap very large photos.
  const longest = Math.max(width, height);
  if (longest > 2400) attempts.push(image.clone().resize(2400, 2400, { fit: 'inside' }));
  else if (longest < 600) attempts.push(image.clone().resize(1200, 1200, { fit: 'inside', kernel: 'lanczos3' }));
  else attempts.push(image.clone());
  for (const attempt of attempts) {
    const { data, info } = await attempt.raw().toBuffer({ resolveWithObject: true });
    const pixels = new Uint8ClampedArray(data.buffer, data.byteOffset, data.length);
    const plain = jsQR(pixels, info.width, info.height);
    if (plain?.data) return plain.data;
    const dotted = decodeDottedRaster(pixels, info.width, info.height, info.channels);
    if (dotted) return dotted;
  }
  throw new Error(`No readable QR code in ${input}. Crop the screenshot closer to the code, or pass the decoded Base64 with --payload.`);
}

export async function loadEngineCards(directory) {
  const cards = new Map();
  async function visit(folder, top = false) {
    const entries = (await readdir(folder, { withFileTypes: true })).sort((a, b) => a.name.localeCompare(b.name, 'en'));
    for (const entry of entries) {
      if (top && ['review-needed', 'work-in-progress'].includes(entry.name)) continue;
      const filename = path.join(folder, entry.name);
      if (entry.isDirectory()) await visit(filename);
      else if (entry.isFile() && entry.name.endsWith('.json')) {
        const set = JSON.parse(await readFile(filename, 'utf8'));
        if (!set.setId || !Array.isArray(set.cards)) throw new Error(`Invalid engine card set: ${filename}`);
        for (const card of set.cards) {
          const key = `${set.setId}:${card.id}`;
          if (cards.has(key)) throw new Error(`Duplicate engine card: ${key}`);
          cards.set(key, { set: set.setId, ...card });
        }
      }
    }
  }
  await visit(directory, true);
  return cards;
}

/** Parses an --energy list ("fire" or "water,fire") into engine Energy names, in the order given. */
export function parseEnergyList(text) {
  const names = new Set(ENERGY.values());
  const types = String(text).split(',').map(t => t.trim().toLowerCase()).filter(Boolean);
  if (types.length < 1 || types.length > 3) throw new Error('--energy takes 1–3 Energy types, separated by commas.');
  for (const type of types) if (!names.has(type)) throw new Error(`Unknown Energy type: ${type}. Use one of ${[...names].join(', ')}.`);
  if (new Set(types).size !== types.length) throw new Error('Duplicate Energy types in --energy.');
  return types;
}

export function makeDeck(payload, cardMap, engineCards, { deckId, displayName, energyTypes }) {
  if (!deckId?.trim() || !displayName?.trim()) throw new Error('Deck ID and display name cannot be empty.');
  const energy = energyTypes ?? payload.energyTypes;
  if (!energy?.length) throw new Error('The deck code selects no Energy; pass the deck\'s Energy with --energy (for example --energy fire).');
  // The map spells prints as the dataset does (B4a-058); some engine sets are upper case (B4A, A2B, A3B), so fall back to a case-blind match.
  const folded = new Map([...engineCards].map(([key, card]) => [key.toLowerCase(), card]));
  const counts = new Map();
  const names = new Map();
  let hasBasic = false;
  for (const [ids, type] of [[payload.trainers, 'trainer'], [payload.pokemon, 'pokemon']]) {
    for (const entity of ids) {
      const prints = cardMap.entities?.[entity];
      if (!Array.isArray(prints) || prints.length === 0) throw new Error(`Unknown card entity ${entity}; rebuild card-map.json with a newer card dataset.`);
      const candidates = prints.map(id => {
        const set = id.slice(0, id.lastIndexOf('-'));
        return engineCards.get(`${set}:${id}`) ?? folded.get(`${set}:${id}`.toLowerCase());
      }).filter(Boolean);
      const card = candidates[0];
      if (!card) throw new Error(`Card entity ${entity} (${prints.join(', ')}) is not in the released engine card pool.`);
      if (card.cardType !== type) throw new Error(`Card entity ${entity} resolves to ${card.cardType}, expected ${type}.`);
      const key = `${card.set}:${card.id}`;
      const entry = counts.get(key) ?? { set: card.set, id: card.id, name: card.name, count: 0 };
      entry.count++;
      counts.set(key, entry);
      names.set(card.name, (names.get(card.name) ?? 0) + 1);
      if (names.get(card.name) > 2) throw new Error(`Deck contains more than two copies of ${card.name}.`);
      if (card.pokemon?.stage === 'basic') hasBasic = true;
    }
  }
  if (!hasBasic) throw new Error('Deck has no Basic Pokémon.');
  return { deckId, displayName, energyTypes: energy, cards: [...counts.values()] };
}

const HELP = `Import a Pokémon TCG Pocket QR code into Pocket Engine (Node.js 20+).

Usage: node tools/deck-codes/import-deck.mjs <QR image|payload.txt> [options]
       (PNG, JPEG, WebP, GIF, AVIF, TIFF or SVG; in-game deck QR screenshots work as-is)
       node tools/deck-codes/import-deck.mjs --payload <Base64> [options]

  -o, --output <file>     Write JSON to this file (default: stdout)
      --id <id>           Deck ID (default: input filename, or imported-deck)
      --name <name>       Display name (default: deck ID with spaces)
      --energy <types>    Energy types, comma separated (e.g. water,fire); required when the
                          code selects none, and replaces the code's selection otherwise
      --cards-dir <dir>   Engine card directory (default: repository data/cards)
      --card-map <file>   Offline entity-to-card map (default: bundled card-map.json)
      --force             Allow replacing an existing output file
  -h, --help              Show this help
`;

export async function main(args) {
  const { values, positionals } = parseArgs({ args, allowPositionals: true, options: {
    output: { type: 'string', short: 'o' }, payload: { type: 'string' },
    id: { type: 'string' }, name: { type: 'string' }, energy: { type: 'string' }, 'cards-dir': { type: 'string' },
    'card-map': { type: 'string' }, force: { type: 'boolean' }, help: { type: 'boolean', short: 'h' },
  } });
  if (values.help) { process.stdout.write(HELP); return; }
  if ((values.payload !== undefined && positionals.length !== 0) || (values.payload === undefined && positionals.length !== 1))
    throw new Error(`Supply one QR file or --payload <Base64>.\n${HELP}`);
  const input = positionals[0];
  const deckId = values.id ?? (input ? path.basename(input, path.extname(input)).replace(/[^a-zA-Z0-9-]+/g, '-').toLowerCase() : 'imported-deck');
  const payload = decodePayload(values.payload ?? await readPayload(input));
  const [map, cards] = await Promise.all([
    readFile(values['card-map'] ?? DEFAULT_MAP, 'utf8').then(JSON.parse),
    loadEngineCards(values['cards-dir'] ?? path.join(ROOT, 'data/cards')),
  ]);
  const energyTypes = values.energy !== undefined ? parseEnergyList(values.energy) : undefined;
  const deck = makeDeck(payload, map, cards, { deckId, displayName: values.name ?? deckId.replaceAll('-', ' '), energyTypes });
  const json = JSON.stringify(deck, null, 2) + '\n';
  if (values.output) {
    await writeFile(values.output, json, { flag: values.force ? 'w' : 'wx' });
    console.error(`Wrote ${values.output}: 20 cards, ${deck.energyTypes.join('/')} Energy.`);
  } else process.stdout.write(json);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main(process.argv.slice(2)).catch(error => {
    console.error(`Deck import: ${error.message}`);
    process.exitCode = 1;
  });
}
