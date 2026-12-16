import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtemp, readFile, mkdir, writeFile, rm } from 'node:fs/promises';
import path from 'node:path';
import test from 'node:test';
import sharp from 'sharp';
import { buildCardMap } from './build-card-map.mjs';
import { ROOT, decodePayload, readPayload, loadEngineCards, makeDeck, parseEnergyList } from './import-deck.mjs';

const tool = path.join(ROOT, 'tools/deck-codes');
const samples = path.join(ROOT, 'data/images/deck-codes');
const map = JSON.parse(await readFile(path.join(tool, 'card-map.json'), 'utf8'));
const cards = await loadEngineCards(path.join(ROOT, 'data/cards'));
const payloads = [
  'CpiWqJiWqJidTJidTJidVpidVpiWnpiWnpiWxpiWxgoAV6gAV6gAV7IAV7IAWAwAWAwAWBYAWBYAV+QAV+4BBg==',
  'DJiWqJiWqJidTJidTJidVpidVpiWnpiWnpiWxpidJJidJJiddAgAWCAAWCAAWCoAWCoAV+QAV+QAV+4AV+4BBg==',
  'CpiWqJiWqJidQpidQpidTJidTJiWnpiWnpiWlJiWxgoAWTgAWTgAWFIAWFIAWQYAWQYAWRAAWRAAWRoAWRoBBw==',
  'DJidTJidTJiWqJiWqJidVpidVpiWnpiWnpidBpidBpiWxpic/AgAWAwAWAwAWBYAWBYAV+QAV+QAV+4AV+4BBg==',
  'CpidTJidTJiWqJiWqJic/Jic/JiWnpiWnpiWxpiWxgoAWTgAWTgAWFIAWFIAV/gAV/gAWAIAWAIAWFwAWFwBBw==',
  'C5iWqJiWqJidQpidQpidTJidTJiWnpiWnpiWxpidJJidJAkAVZYAVZYAVaAAVaAAVUYAVUYAVRQAVR4AVSgBAQ==',
  'CpiWqJiWqJidTJidTJiWlJiWlJiWnpiWnpiWxpiddAoAWTgAWTgAWFIAWHAAWHAAWHoAWHoAWDQAWD4AWEgBBw==',
];
const energies = ['fighting', 'fighting', 'darkness', 'fighting', 'darkness', 'grass', 'darkness'];
const identity = { deckId: 'test', displayName: 'Test deck' };

for (let i = 0; i < payloads.length; i++) {
  test(`sample ${i + 1}: SVG → exact payload → expected engine deck`, async () => {
    const id = `deck-code-${i + 1}`;
    const text = await readPayload(path.join(samples, `${id}.svg`));
    assert.equal(text, payloads[i]);
    const parsed = decodePayload(text);
    assert.deepEqual(parsed.energyTypes, [energies[i]]);
    const deck = makeDeck(parsed, map, cards, { deckId: id, displayName: id.replaceAll('-', ' ') });
    const expected = JSON.parse(await readFile(path.join(tool, 'examples', `${id}.json`), 'utf8'));
    assert.deepEqual(deck, expected);
    assert.equal(deck.cards.reduce((sum, c) => sum + c.count, 0), 20);
    assert.equal(deck.cards.find(c => c.id === 'P-A-007').name, "Professor's Research");
  });
}

// An unedited deck-share screenshot from the game: dotted modules on a blue gradient,
// rounded finder marks drawn slightly off the module grid, and a deck-box icon.
const screenshot = path.join(samples, 'magnezone-darkrai-ex.png');
const screenshotPayload = 'DJiWnpiWnpiapJiapJiXrJiXrJiWqJiWqJiXwJiXwJiaSpiaSggADPgADPgAA9QAA9QADQwADQwAD0YAD0YCBAc=';

test('in-game screenshot → exact payload → the expected mixed-Energy deck', async () => {
  const text = await readPayload(screenshot);
  assert.equal(text, screenshotPayload);
  const parsed = decodePayload(text);
  assert.deepEqual(parsed.energyTypes, ['lightning', 'darkness']);
  const deck = makeDeck(parsed, map, cards, { deckId: 'magnezone-darkrai-ex', displayName: 'Magnezone & Darkrai ex' });
  const expected = JSON.parse(await readFile(path.join(tool, 'examples', 'magnezone-darkrai-ex.json'), 'utf8'));
  assert.deepEqual(deck, expected);
});

test('in-game screenshot survives common formats, scaling, rotation and a full-screen capture', async () => {
  const scratchRoot = path.resolve(ROOT, 'TestResults');
  await mkdir(scratchRoot, { recursive: true });
  const scratch = await mkdtemp(path.join(scratchRoot, 'deck-codes-raster-'));
  try {
    const { width } = await sharp(screenshot).metadata();
    const qr = await sharp(screenshot).resize(700).png().toBuffer();
    const phone = Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="1080" height="2400">' +
      '<rect width="1080" height="2400" fill="#1d2b44"/><rect x="90" y="500" width="900" height="1100" rx="40" fill="#eef3f8"/>' +
      '<rect x="300" y="1800" width="480" height="140" rx="70" fill="#2a7de1"/><rect x="140" y="1450" width="800" height="70" rx="10" fill="#c8d4e0"/></svg>');
    const variants = {
      'small.png': sharp(screenshot).resize(Math.round(width * 0.4)),
      'large.png': sharp(screenshot).resize(width * 3),
      'photo.jpg': sharp(screenshot).jpeg({ quality: 60 }),
      'shared.webp': sharp(screenshot).webp({ quality: 70 }),
      'grey.png': sharp(screenshot).greyscale(),
      'tilted.png': sharp(screenshot).rotate(3, { background: '#f2f6fa' }),
      'sideways.png': sharp(screenshot).rotate(90),
      'stretched.png': sharp(screenshot).resize(width, Math.round(width * 1.15), { fit: 'fill' }),
      'screen.jpg': sharp(phone).composite([{ input: qr, left: 190, top: 620 }]).jpeg({ quality: 80 }),
    };
    for (const [name, image] of Object.entries(variants)) {
      const file = path.join(scratch, name);
      await image.toFile(file);
      assert.equal(await readPayload(file), screenshotPayload, name);
    }
    const blank = path.join(scratch, 'blank.png');
    await sharp({ create: { width: 400, height: 400, channels: 3, background: '#eef3f8' } }).png().toFile(blank);
    await assert.rejects(readPayload(blank), /No readable QR code/);
  } finally {
    assert.ok(path.resolve(scratch).startsWith(scratchRoot + path.sep));
    await rm(scratch, { recursive: true, force: true });
  }
});

test('reject invalid Base64, truncated groups, incorrect size and trailing data', () => {
  for (const value of ['', 'not-a-deck', payloads[0] + '#', payloads[0].slice(0, -4)])
    assert.throws(() => decodePayload(value));
  const bytes = Buffer.from(payloads[0], 'base64');
  assert.throws(() => decodePayload(Buffer.concat([bytes, Buffer.from([0])]).toString('base64')), /trailing/);
  bytes[0] = 21;
  assert.throws(() => decodePayload(bytes.toString('base64')), /more than 20/);
  assert.throws(() => decodePayload(Buffer.from([0, 0, 1, 1]).toString('base64')), /exactly 20/);
});

test('validate selected Energy; preserve multiple energies in their original order', () => {
  const bytes = Buffer.from(payloads[0], 'base64');
  bytes[bytes.length - 1] = 9;
  assert.throws(() => decodePayload(bytes.toString('base64')), /Unknown Energy/);
  bytes[bytes.length - 2] = 2;
  bytes[bytes.length - 1] = 3;
  const two = Buffer.concat([bytes, Buffer.from([2])]);
  assert.deepEqual(decodePayload(two.toString('base64')).energyTypes, ['water', 'fire']);
  two[two.length - 1] = 3;
  assert.throws(() => decodePayload(two.toString('base64')), /Duplicate/);
  bytes[bytes.length - 2] = 4;
  assert.throws(() => decodePayload(bytes.toString('base64')), /0–3/);
});

test('a code that selects no Energy needs --energy, which is validated and kept in order', async () => {
  const bytes = Buffer.from(payloads[0], 'base64');
  bytes[bytes.length - 2] = 0;
  const none = decodePayload(bytes.subarray(0, bytes.length - 1).toString('base64'));
  assert.deepEqual(none.energyTypes, []);
  assert.throws(() => makeDeck(none, map, cards, identity), /--energy/);
  assert.deepEqual(makeDeck(none, map, cards, { ...identity, energyTypes: parseEnergyList('water, Fire') }).energyTypes, ['water', 'fire']);
  assert.throws(() => parseEnergyList('fairy'), /Unknown Energy type/);
  assert.throws(() => parseEnergyList('fire,fire'), /Duplicate/);
  assert.throws(() => parseEnergyList('grass,fire,water,metal'), /1–3/);
  const sample = path.join(samples, 'venusaur-ex-exeggutor-ex.jpg');
  const deck = makeDeck(decodePayload(await readPayload(sample)), map, cards, { deckId: 'venusaur-ex-exeggutor-ex', displayName: 'Venusaur ex & Exeggutor ex', energyTypes: ['grass'] });
  assert.deepEqual(deck, JSON.parse(await readFile(path.join(ROOT, 'data/decks/venusaur-ex-exeggutor-ex.json'), 'utf8')));
});

test('reject incorrect card categories in binary payload', () => {
  const bytes = Buffer.from(payloads[0], 'base64');
  bytes.writeUIntBE(10, 1, 3);
  assert.throws(() => decodePayload(bytes.toString('base64')), /Trainer entity/);
});

test('resolve known entities only, using an available printing and engine spelling', () => {
  const payload = decodePayload(payloads[0]);
  const unavailable = new Map(cards);
  unavailable.delete('C1:C1-067');
  assert.throws(() => makeDeck(payload, map, unavailable, identity), /released engine card pool/);
  const unknown = structuredClone(payload);
  unknown.pokemon[0] = 999999;
  assert.throws(() => makeDeck(unknown, map, cards, identity), /Unknown card entity 999999/);
  const fallbackMap = structuredClone(map);
  fallbackMap.entities[22440] = ['C1-999', 'C1-067'];
  assert.equal(makeDeck(payload, fallbackMap, cards, identity).cards.find(c => c.id === 'C1-067').count, 2);
});

test('enforce the copy limit by name across identities, and require a Basic Pokémon', () => {
  const payload = decodePayload(payloads[0]);
  const threeCopies = structuredClone(payload);
  threeCopies.pokemon[2] = threeCopies.pokemon[0];
  assert.throws(() => makeDeck(threeCopies, map, cards, identity), /more than two copies/);
  const noBasics = new Map([...cards].map(([key, value]) => [key, {
    ...value, pokemon: value.pokemon ? { ...value.pokemon, stage: 'stage1' } : undefined,
  }]));
  assert.throws(() => makeDeck(payload, map, noBasics, identity), /no Basic/);
});

test('card-map builder handles Trainer offsets, promo sets and alternate art', () => {
  const built = buildCardMap(Buffer.from(JSON.stringify([
    { image: 'cTR_90_000020_00_SPEEDER_C.webp', set: 'PROMO-A', number: 2 },
    { image: 'cPK_10_021780_00_FUSHIGIDANE_C.webp', set: 'C1', number: 132 },
    { image: 'cPK_10_021780_01_FUSHIGIDANE_C.webp', set: 'C1', number: 1 },
  ])));
  assert.deepEqual(built.entities[10000020], ['P-A-002']);
  assert.deepEqual(built.entities[21780], ['C1-001', 'C1-132']);
  assert.match(built.sourceSha256, /^[0-9a-f]{64}$/);
});

test('CLI works outside the repository, writes UTF-8 and refuses accidental overwrite', async () => {
  const scratchRoot = path.resolve(ROOT, 'TestResults');
  await mkdir(scratchRoot, { recursive: true });
  const scratch = await mkdtemp(path.join(scratchRoot, 'deck-codes-'));
  try {
    const cli = path.join(tool, 'import-deck.mjs');
    const output = path.join(scratch, 'deck.json');
    const args = [cli, '--payload', payloads[0], '--id', 'my-deck', '--name', 'My deck', '-o', output];
    const invoke = argv => spawnSync(process.execPath, argv, { cwd: scratch, encoding: 'utf8' });
    const first = invoke(args);
    assert.equal(first.status, 0, first.stderr);
    const deck = JSON.parse(await readFile(output, 'utf8'));
    assert.equal(deck.deckId, 'my-deck');
    assert.equal(deck.displayName, 'My deck');
    assert.equal(deck.cards.find(c => c.id === 'P-A-005').name, 'Poké Ball');
    assert.equal(invoke(args).status, 1);
    assert.equal(invoke([...args, '--force']).status, 0);
    assert.equal(invoke([cli, '--payload', payloads[0], 'extra.svg']).status, 1);
    const stdout = invoke([cli, '--payload', payloads[0]]);
    assert.equal(stdout.status, 0, stdout.stderr);
    assert.equal(JSON.parse(stdout.stdout).deckId, 'imported-deck');
    // Match CardDatabase.FromDirectory: unreleased top-level folders are excluded.
    const catalog = path.join(scratch, 'cards');
    await mkdir(path.join(catalog, 'review-needed'), { recursive: true });
    await mkdir(path.join(catalog, 'work-in-progress'));
    await writeFile(path.join(catalog, 'review-needed', 'bad.json'), 'not released JSON');
    await writeFile(path.join(catalog, 'work-in-progress', 'bad.json'), 'not released JSON');
    assert.equal((await loadEngineCards(catalog)).size, 0);
  } finally {
    assert.ok(path.resolve(scratch).startsWith(scratchRoot + path.sep));
    await rm(scratch, { recursive: true, force: true });
  }
});

test("a print spelled in the dataset's case resolves to an engine set spelled in upper case (B4a-069 to B4A-069)", () => {
  const engine = new Map([['B4A:B4A-069', { set: 'B4A', id: 'B4A-069', name: 'Probe Supporter', cardType: 'trainer' }]]);
  const payload = { trainers: [10_009_999], pokemon: [], energyTypes: ['fire'] };
  const probe = { entities: { 10009999: ['B4a-069'] } };
  // A one-card list fails later (no Basic Pokemon), which shows the print itself was found.
  assert.throws(() => makeDeck(payload, probe, engine, identity), (error) => !/not in the released engine card pool/.test(error.message));
});
