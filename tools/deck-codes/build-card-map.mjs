#!/usr/bin/env node
// Rebuild the offline identity map from flibustier's dist/cards.json snapshot.
import { createHash } from 'node:crypto';
import { readFile, writeFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';

export function buildCardMap(bytes) {
  const entities = {};
  for (const card of JSON.parse(bytes.toString('utf8'))) {
    const match = /^c(PK|TR)_\d+_(\d+)_/.exec(card.image ?? '');
    if (!match) throw new Error(`Unrecognized image identity: ${card.image}`);
    const entity = Number(match[2]) + (match[1] === 'TR' ? 10_000_000 : 0);
    const set = card.set.replace(/^PROMO-/, 'P-');
    const id = `${set}-${String(card.number).padStart(3, '0')}`;
    const prints = entities[entity] ??= [];
    if (!prints.includes(id)) prints.push(id);
  }
  // Prefer the lowest numbered printing in each set; never guess an identity by name.
  for (const prints of Object.values(entities)) prints.sort();
  return {
    source: 'https://raw.githubusercontent.com/flibustier/pokemon-tcg-pocket-database/main/dist/cards.json',
    sourceSha256: createHash('sha256').update(bytes).digest('hex'),
    entities,
  };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    const [input, output = new URL('./card-map.json', import.meta.url)] = process.argv.slice(2);
    if (!input || process.argv.length > 4) throw new Error('Usage: node build-card-map.mjs cards.json [output.json]');
    const map = buildCardMap(await readFile(input));
    // One line per identity keeps this generated file compact and reviewable.
    const rows = Object.entries(map.entities).map(([id, prints]) => `    "${id}": ${JSON.stringify(prints)}`);
    await writeFile(output, `{"source":${JSON.stringify(map.source)},\n "sourceSha256":"${map.sourceSha256}",\n "entities": {\n${rows.join(',\n')}\n }\n}\n`);
    console.error(`Mapped ${rows.length} card identities.`);
  } catch (error) {
    console.error(`Card map: ${error.message}`);
    process.exitCode = 1;
  }
}
