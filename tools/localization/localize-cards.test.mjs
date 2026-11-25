import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { Source, json, sha256, sourceUrl } from './source.mjs';
import { inventory, loadCard } from './cards.mjs';
import { applyPlan, buildPlan, options } from './localize-cards.mjs';

const clone = value => structuredClone(value);
async function removeTestDirectory(path) {
  assert.equal(dirname(resolve(path)), resolve(tmpdir()));
  assert.ok(basename(path).startsWith('pocket-'));
  await rm(path, { recursive: true, force: true });
}
function pokemon(id = 'C1-001') {
  return { id, name: 'Sprout', cardType: 'pokemon', pokemon: { stage: 'basic', hp: 70, types: ['grass'], weakness: 'fire', retreatCost: 1,
    attacks: [{ id: 'seed', name: { en: 'Seed', es: '' }, cost: ['grass'], damage: 20, text: { en: 'Heal 10 damage.', es: '' }, effects: [{ type: 'Heal', amount: 10, target: 'self' }] }], abilities: [] } };
}
function detail(number = 1) {
  return { id: `PK_${number}`, number, name: 'Sprout', category: 'pokemon', hp: 70, stage: { code: 'basic' }, types: [{ code: 'Grass' }], weakness: { type: { code: 'Fire' } }, retreat: 1,
    attacks: [{ name: 'Seed', cost: [{ code: 'Grass' }], damage: 20, text: 'Heal 10 damage.' }], abilities: [] };
}
class FixtureSource {
  constructor() { this.values = new Map(); this.values.set('/cards/catalog.json', { schemaVersion: 2, expansions: [] }); }
  add(set, docs) {
    const catalogs = {};
    for (const [locale, cards] of Object.entries(docs)) {
      const path = `/cards/${set}/${locale}/catalog.json`;
      catalogs[locale] = path;
      this.values.set(path, { language: { code: locale }, expansion: { code: set }, cards: cards.map(c => {
        const details = `/cards/${set}/${locale}/${c.number}.json`;
        this.values.set(details, clone(c));
        return { id: c.id, number: c.number, name: c.name, details };
      }) });
    }
    this.values.get('/cards/catalog.json').expansions.push({ code: set, catalogs });
  }
  async get(path) { if (!this.values.has(path)) throw new Error(`Missing fixture ${path}`); return this.values.get(path); }
  provenance() { return [{ url: 'https://example.invalid/fixture', sha256: 'fixture' }]; }
}
function source(baseline = detail()) {
  const s = new FixtureSource();
  const es = clone(baseline); es.name = 'Brote'; es.attacks = baseline.attacks?.map(a => ({ ...a, name: 'Semilla', text: a.text ? 'Cura 10 puntos.' : '' }));
  const fr = clone(baseline); fr.name = 'Pousse'; fr.attacks = baseline.attacks?.map(a => ({ ...a, name: 'Graine', text: a.text ? 'Soignez 10 dégâts.' : '' }));
  s.add('C1', { en_US: [baseline], es_ES: [es], fr_FR: [fr] });
  return s;
}
async function repo(t, card = pokemon(), set = 'C1', folder = 'released') {
  const root = await mkdtemp(join(tmpdir(), 'pocket-localization-'));
  t.after(() => removeTestDirectory(root));
  await addFile(root, card, set, folder);
  return root;
}
async function addFile(root, card, set = 'C1', folder = 'released') {
  const path = join(root, 'data/cards', folder, `${card.id}.json`);
  await mkdir(join(path, '..'), { recursive: true });
  await writeFile(path, json({ setId: set, setVersion: 1, cards: [card] }).replace(/\n/g, '\r\n'));
  return path;
}
async function preview(root, s = source(), extra = {}) { return buildPlan(await inventory(root), s, ['es', 'fr'], extra); }

test('preview/apply/verify lifecycle preserves canonical data and is idempotent', async t => {
  const root = await repo(t);
  const path = join(root, 'data/cards/released/C1-001.json');
  const before = await readFile(path, 'utf8');
  const plan = await preview(root);
  assert.equal(await readFile(path, 'utf8'), before, 'preview cannot write card data');
  assert.equal(plan.issues.length, 0);
  assert.equal(plan.coverage.es.translated, 3);
  assert.equal(plan.coverage.es.installed, 0);
  assert.equal(plan.patches.length, 3, 'languages merge into one patch per field');
  await applyPlan(root, plan);
  const bytes = await readFile(path, 'utf8');
  assert.ok(bytes.includes('\r\n'), 'preserve Windows newlines');
  const card = JSON.parse(bytes).cards[0];
  assert.equal(card.name, 'Sprout');
  assert.equal(card.displayName.fr, 'Pousse');
  assert.equal(card.pokemon.attacks[0].name.es, 'Semilla');
  assert.deepEqual(card.pokemon.attacks[0].effects, pokemon().pokemon.attacks[0].effects);
  assert.equal(card.pokemon.attacks[0].id, 'seed');
  const next = await preview(root);
  assert.equal(next.patches.length, 0);
  assert.equal(next.coverage.es.installed, 3);
  assert.deepEqual(await applyPlan(root, next), { files: 0, patches: 0, cards: [] });
});

test('inventory selects multiple sets and promo aliases, excluding drafts', async t => {
  const root = await repo(t);
  await addFile(root, pokemon('A1-001'), 'A1');
  await addFile(root, pokemon('P-A-001'), 'P-A');
  await addFile(root, pokemon('C1-099'), 'C1', 'review-needed');
  await addFile(root, pokemon('C1-098'), 'C1', 'work-in-progress');
  assert.equal((await inventory(root)).length, 3);
  const promo = await inventory(root, { sets: ['PROMO-A'] });
  assert.equal(promo[0].set, 'PROMO-A');
  await assert.rejects(inventory(root, { sets: ['missing'] }), /No released/);
  await assert.rejects(inventory(root, { cards: ['C1-099'] }), /No released/);
  const s = new FixtureSource(); s.add('PROMO-A', { en_US: [detail()] });
  assert.equal((await loadCard(s, promo[0], 'en')).detail.number, 1);
});

test('stale snapshot preflight prevents all writes, including unrelated file edits', async t => {
  const root = await repo(t);
  const second = await addFile(root, pokemon('C1-002'));
  const s = source();
  // Put both prints in each locale catalog.
  for (const locale of ['en_US', 'es_ES', 'fr_FR']) {
    const first = s.values.get(`/cards/C1/${locale}/1.json`);
    const d = { ...clone(first), number: 2, id: 'PK_2' };
    const details = `/cards/C1/${locale}/2.json`;
    s.values.set(details, d);
    s.values.get(`/cards/C1/${locale}/catalog.json`).cards.push({ id: d.id, number: 2, name: d.name, details });
  }
  const plan = await preview(root, s);
  const firstPath = join(root, plan.files[0].path);
  const before = await readFile(firstPath, 'utf8');
  await writeFile(second, (await readFile(second, 'utf8')) + ' ');
  await assert.rejects(applyPlan(root, plan), /Stale plan/);
  assert.equal(await readFile(firstPath, 'utf8'), before);
});

test('tampered plans cannot alter gameplay, English, or files outside released cards', async t => {
  const root = await repo(t);
  const plan = await preview(root);
  const before = await readFile(join(root, plan.files[0].path), 'utf8');
  const gameplay = clone(plan); gameplay.patches.at(-1).path = ['pokemon', 'hp'];
  await assert.rejects(applyPlan(root, gameplay), /approved display/);
  const en = clone(plan); en.patches[0].after.en = 'Renamed';
  await assert.rejects(applyPlan(root, en), /canonical English/);
  const escape = clone(plan); escape.files[0].path = '../outside.json';
  await assert.rejects(applyPlan(root, escape), /released card/);
  assert.equal(await readFile(join(root, plan.files[0].path), 'utf8'), before);
});

test('existing translations and other locales survive; replacements require explicit preview', async t => {
  const card = pokemon(); card.pokemon.attacks[0].name = { en: 'Seed', es: 'Revisada', ja: 'kept' };
  const root = await repo(t, card);
  const plan = await preview(root);
  assert.equal(plan.coverage.es.conflicts, 1);
  await assert.rejects(applyPlan(root, plan), /unresolved issues/);
  const replacement = await preview(root, source(), { replace: true });
  await applyPlan(root, replacement);
  const after = JSON.parse(await readFile(join(root, replacement.files[0].path), 'utf8')).cards[0];
  assert.equal(after.pokemon.attacks[0].name.ja, 'kept');
  assert.equal(after.pokemon.attacks[0].name.es, 'Semilla');
});

test('English drift, source identity mismatch and empty translations fail visibly', async t => {
  const root = await repo(t);
  const bad = source(); bad.values.get('/cards/C1/en_US/1.json').attacks[0].text = 'A different rule.';
  const drift = await preview(root, bad);
  assert.equal(drift.patches.length, 0);
  assert.equal(drift.coverage.es.unavailableCards, 1);
  const swapped = source(); swapped.values.get('/cards/C1/es_ES/1.json').id = 'another-print';
  assert.equal((await preview(root, swapped)).coverage.es.unavailableCards, 1);
  const empty = source(); empty.values.get('/cards/C1/es_ES/1.json').attacks[0].name = '';
  const missing = await preview(root, empty);
  assert.equal(missing.coverage.es.missing, 1);
  assert.equal(missing.coverage.es.translated, 2);
  await assert.rejects(applyPlan(root, missing), /unresolved/);
  assert.ok((await applyPlan(root, missing, { partial: true })).patches > 0);
});

test('plain damage attacks have no required rules translation, older string fields become locale maps', async t => {
  const card = pokemon(); card.pokemon.attacks[0].name = 'Seed'; delete card.pokemon.attacks[0].text;
  const baseline = detail(); baseline.attacks[0].text = '';
  const root = await repo(t, card);
  const plan = await preview(root, source(baseline));
  assert.equal(plan.issues.length, 0);
  assert.equal(plan.coverage.es.fields, 2);
  await applyPlan(root, plan);
  const after = JSON.parse(await readFile(join(root, plan.files[0].path), 'utf8')).cards[0];
  assert.equal(after.pokemon.attacks[0].name.en, 'Seed');
  assert.equal(after.pokemon.attacks[0].text, undefined);
});

test('Stadium text and activation name use the printed Trainer card', async t => {
  const card = { id: 'C1-001', name: 'Garden', cardType: 'trainer', trainer: { kind: 'stadium', text: { en: 'Draw a card.' }, ability: { id: 'garden', name: { en: 'Garden' }, effects: [{ type: 'Draw', amount: 1 }] } } };
  const s = source({ id: 'TR_1', number: 1, name: 'Garden', category: 'trainer', trainer: { type: { code: 'stadium' } }, text: 'Draw a card.' });
  s.values.get('/cards/C1/es_ES/1.json').text = 'Roba una carta.';
  s.values.get('/cards/C1/fr_FR/1.json').text = 'Piochez une carte.';
  const root = await repo(t, card);
  const plan = await preview(root, s);
  assert.equal(plan.issues.length, 0);
  await applyPlan(root, plan);
  const after = JSON.parse(await readFile(join(root, plan.files[0].path), 'utf8')).cards[0];
  assert.equal(after.trainer.ability.name.fr, 'Pousse');
  assert.equal(after.trainer.text.fr, 'Piochez une carte.');
  assert.deepEqual(after.trainer.ability.effects, card.trainer.ability.effects);
});

test('offline cache checks bytes and URL; source paths cannot redirect to another origin', async t => {
  const cache = await mkdtemp(join(tmpdir(), 'pocket-cache-')); t.after(() => removeTestDirectory(cache));
  const url = sourceUrl('/cards/catalog.json'); const body = json({ schemaVersion: 2 });
  const path = join(cache, `${sha256(url)}.json`);
  await writeFile(path, json({ url, fetchedAt: '2026-01-01T00:00:00Z', sha256: sha256(body), body }));
  assert.equal((await new Source(cache).get(url)).schemaVersion, 2);
  await writeFile(path, json({ url, sha256: 'wrong', body }));
  await assert.rejects(new Source(cache).get(url), /integrity/);
  await assert.rejects(new Source(cache).get('/cards/missing.json'), /Not cached/);
  assert.throws(() => sourceUrl('https://example.com/cards/x.json'), /Unsupported/);
});

test('command options select all published repository sets and validate languages', () => {
  assert.deepEqual(options(['plan', '--all', '--languages', 'it', 'de', 'pt']).sets, []);
  assert.deepEqual(options(['fetch', '--sets', 'A1', 'C1', '--cards', 'A1-001']).sets, ['A1', 'C1']);
  assert.throws(() => options(['plan', '--languages', 'xx']), /Unsupported/);
  assert.throws(() => options(['plan', '--refresh']), /only available/);
  assert.throws(() => options(['apply']), /requires/);
});

test('wording exceptions are exact and scoped; a changed source still requires review', async t => {
  const root = await repo(t);
  const s = source(); s.values.get('/cards/C1/en_US/1.json').attacks[0].text = 'Heal ten damage.';
  const equivalences = [{ card: 'C1-001', path: ['pokemon', 'attacks', 0, 'text'], local: 'Heal 10 damage.', source: 'Heal ten damage.', reason: 'Same numeric healing amount.' }];
  assert.equal((await preview(root, s)).coverage.es.unavailableCards, 1);
  const accepted = await preview(root, s, { equivalences });
  assert.equal(accepted.issues.length, 0);
  assert.equal(accepted.patches.find(p => p.path.at(-1) === 'text').after.en, 'Heal 10 damage.');
  s.values.get('/cards/C1/en_US/1.json').attacks[0].text = 'Heal twenty damage.';
  assert.equal((await preview(root, s, { equivalences })).coverage.es.unavailableCards, 1);
});

test('energy notation and computed multiplier attacks preserve local mechanics and English', async t => {
  const card = pokemon(); delete card.pokemon.attacks[0].damage;
  card.pokemon.attacks[0].text.en = 'This attack does 20 damage for each [ G ] Energy.';
  const baseline = detail(); baseline.attacks[0].damageSymbol = 'multiply'; baseline.attacks[0].text = 'This attack does 20 damage for each {Grass} Energy.';
  const s = source(baseline); s.values.get('/cards/C1/es_ES/1.json').attacks[0].text = 'Texto {Grass}.';
  const root = await repo(t, card);
  const plan = await preview(root, s);
  assert.equal(plan.issues.length, 0);
  const patch = plan.patches.find(p => p.path.at(-1) === 'text');
  assert.equal(patch.after.en, card.pokemon.attacks[0].text.en);
  assert.equal(patch.after.es, 'Texto [G].');
  assert.equal(plan.patches.some(p => p.path.at(-1) === 'damage'), false);
});

test('multiple cards in one file retain independent collector identities and unselected cards', async t => {
  const card = pokemon(); const other = pokemon('C1-002');
  const root = await repo(t, card);
  const path = join(root, 'data/cards/released/C1-001.json');
  await writeFile(path, json({ setId: 'C1', cards: [card, other] }));
  const entries = await inventory(root, { cards: ['C1-001'] });
  const plan = await buildPlan(entries, source(), ['es', 'fr']);
  await applyPlan(root, plan);
  const document = JSON.parse(await readFile(path, 'utf8'));
  assert.deepEqual(document.cards[1], other);
  assert.equal(document.cards[0].displayName.es, 'Brote');
});

test('display-name English keeps canonical punctuation even when the source uses typographic quotes', async t => {
  const card = pokemon(); card.name = "Sprout's Friend";
  const baseline = detail(); baseline.name = 'Sprout’s Friend';
  const root = await repo(t, card);
  const plan = await preview(root, source(baseline));
  assert.equal(plan.issues.length, 0);
  assert.equal(plan.patches[0].after.en, card.name);
  await applyPlan(root, plan);
});

test('Fossil Item/Pokemon mapping localizes the printed discard clause without changing its effect', async t => {
  const rule = 'At any time during your turn, you may discard this card from play.';
  const text = `Play this card as a Basic Pokemon. ${rule} This card cannot retreat.`;
  const card = { id: 'C1-001', name: 'Fossil', cardType: 'trainer', trainer: { kind: 'item', text,
    playAsPokemon: { stage: 'basic', hp: 40, canRetreat: false, attacks: [], abilities: [{ id: 'discard-from-play',
      name: { en: 'Discard from play', es: 'Descartar del juego' }, text: { en: rule }, effects: [{ type: 'Discard', target: { type: 'self' } }] }] } } };
  const baseline = { id: 'TR_1', number: 1, name: 'Fossil', category: 'trainer', trainer: { type: { code: 'fossil' }, hp: 40 }, text };
  const s = source(baseline);
  s.values.get('/cards/C1/es_ES/1.json').text = 'Juega esta carta como un Pokemon. Puedes descartar esta carta del juego. No puede retirarse.';
  s.values.get('/cards/C1/fr_FR/1.json').text = 'Jouez cette carte comme un Pokemon. Vous pouvez défausser cette carte du jeu. Cette carte ne peut pas battre en retraite.';
  const root = await repo(t, card);
  const plan = await preview(root, s);
  assert.equal(plan.issues.length, 0);
  assert.equal(plan.coverage.fr.fields, 4);
  assert.equal(plan.patches.filter(p => p.translationKind === 'authored-interface-label').length, 1);
  await applyPlan(root, plan);
  const after = JSON.parse(await readFile(join(root, plan.files[0].path), 'utf8')).cards[0];
  const ability = after.trainer.playAsPokemon.abilities[0];
  assert.equal(ability.name.fr, 'Défausser');
  assert.equal(ability.name.es, 'Descartar del juego');
  assert.equal(ability.text.fr, 'Vous pouvez défausser cette carte du jeu.');
  assert.deepEqual(ability.effects, card.trainer.playAsPokemon.abilities[0].effects);
  assert.equal(after.trainer.kind, 'item');
  s.values.get('/cards/C1/en_US/1.json').trainer.hp = 60;
  assert.equal((await preview(root, s)).coverage.fr.unavailableCards, 1);
  s.values.get('/cards/C1/en_US/1.json').trainer.hp = 40;
  s.values.get('/cards/C1/fr_FR/1.json').text = 'Missing separate rules.';
  assert.equal((await preview(root, s)).coverage.fr.unavailableCards, 1);
});

test('a Stadium internal action name needs an exact alias and keeps its canonical English', async t => {
  const card = { id: 'C1-001', name: 'Garden', cardType: 'trainer', trainer: { kind: 'stadium', text: { en: 'Draw a card.' },
    ability: { id: 'zero', name: { en: 'zero' }, effects: [{ type: 'Draw', amount: 1 }] } } };
  const baseline = { id: 'TR_1', number: 1, name: 'Garden', category: 'trainer', trainer: { type: { code: 'stadium' } }, text: 'Draw a card.' };
  const root = await repo(t, card);
  assert.equal((await preview(root, source(baseline))).coverage.fr.unavailableCards, 1);
  const equivalences = [{ card: 'C1-001', path: ['trainer', 'ability', 'name'], local: 'zero', source: 'Garden', reason: 'Use the printed card name as the localized activation label.' }];
  const plan = await preview(root, source(baseline), { equivalences });
  assert.equal(plan.issues.length, 0);
  const name = plan.patches.find(p => p.path.join('/') === 'trainer/ability/name');
  assert.equal(name.after.en, 'zero');
  assert.equal(name.after.fr, 'Pousse');
  await applyPlan(root, plan);
});
