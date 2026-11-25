import { readFile, readdir } from 'node:fs/promises';
import { relative, resolve, sep } from 'node:path';
import { LANGUAGES, sha256 } from './source.mjs';

export const sourceSet = id => id.toUpperCase().replace(/^P-/, 'PROMO-');
const ENERGY = { Grass: 'G', Fire: 'R', Water: 'W', Lightning: 'L', Psychic: 'P', Fighting: 'F', Darkness: 'D', Metal: 'M', Dragon: 'N', Colorless: 'C' };
export const contentText = text => typeof text === 'string' ? text.replace(/\{(Grass|Fire|Water|Lightning|Psychic|Fighting|Darkness|Metal|Dragon|Colorless)\}/g, (_, type) => `[${ENERGY[type]}]`) : text;
export const normalize = text => String(contentText(text) ?? '').normalize('NFC').replace(/\[\s*([GRWLPFDMNC])\s*\]/g, '[$1]').replace(/[’‘]/g, "'").replace(/[“”]/g, '"').replace(/[‐‑–−]/g, '-').replace(/\s+/g, ' ').trim();
const english = value => typeof value === 'string' ? value : value?.en ?? '';
const equal = (a, b) => normalize(a) === normalize(b);
const sorted = a => [...a].map(x => String(x).toLowerCase()).sort().join(',');
// These are interface action labels, not printed card text. Discard rules below
// still come from the matching language's actual Fossil card.
const FOSSIL_DISCARD_LABELS = Object.freeze({ es: 'Descartar del juego', fr: 'Défausser', de: 'Ablegen', it: 'Scarta', pt: 'Descartar' });
function fossilDiscardClause(detail) {
  const clauses = detail.text?.match(/[^.!?]+[.!?]/g)?.map(s => s.trim()) ?? [];
  if (detail.trainer?.type?.code !== 'fossil' || clauses.length !== 3) throw new Error('Fossil rules need exactly three printed sentences');
  return clauses[1];
}
export const at = (object, path) => path.reduce((v, key) => v?.[key], object);
export function put(object, path, value) {
  const parent = at(object, path.slice(0, -1));
  if (!parent || typeof parent !== 'object') throw new Error(`Missing parent: ${path.join('/')}`);
  parent[path.at(-1)] = value;
}

export async function inventory(repo, { sets = [], cards = [] } = {}) {
  const root = resolve(repo, 'data/cards');
  const found = [];
  const seen = new Set();
  async function walk(dir) {
    for (const entry of (await readdir(dir, { withFileTypes: true })).sort((a, b) => a.name.localeCompare(b.name))) {
      if (entry.isSymbolicLink()) continue;
      const path = resolve(dir, entry.name);
      if (entry.isDirectory()) { if (!['review-needed', 'work-in-progress'].includes(entry.name)) await walk(path); }
      else if (entry.name.endsWith('.json')) {
        const bytes = await readFile(path);
        const document = JSON.parse(bytes.toString('utf8'));
        if (!Array.isArray(document.cards) || typeof document.setId !== 'string') throw new Error(`Invalid card file: ${path}`);
        for (let index = 0; index < document.cards.length; index++) {
          const card = document.cards[index];
          const set = sourceSet(document.setId);
          if (sets.length && !sets.map(sourceSet).includes(set)) continue;
          if (cards.length && !cards.some(id => id.toUpperCase() === card.id.toUpperCase())) continue;
          const match = /^(.*)-(\d+)$/.exec(card.id);
          if (!match || sourceSet(match[1]) !== set) throw new Error(`Card/set identity mismatch: ${card.id} in ${document.setId}`);
          const key = `${set}:${Number(match[2])}`;
          if (seen.has(key)) throw new Error(`Duplicate card identity: ${key}`);
          seen.add(key);
          found.push({ file: relative(repo, path).split(sep).join('/'), sha256: sha256(bytes), index, set, number: Number(match[2]), card });
        }
      }
    }
  }
  await walk(root);
  for (const set of sets) if (!found.some(c => c.set === sourceSet(set))) throw new Error(`No released cards selected for set ${set}`);
  for (const id of cards) if (!found.some(c => c.card.id.toUpperCase() === id.toUpperCase())) throw new Error(`No released card selected: ${id}`);
  if (!found.length) throw new Error('No released cards selected');
  return found;
}

export async function loadCard(source, entry, language) {
  const locale = language === 'en' ? 'en_US' : LANGUAGES[language];
  const root = await source.get('/cards/catalog.json');
  if (root.schemaVersion !== 2 || !Array.isArray(root.expansions)) throw new Error('Unsupported source catalog schema');
  const expansion = root.expansions.find(s => s.code.toUpperCase() === entry.set);
  if (!expansion) throw new Error(`Source has no published set ${entry.set}`);
  const catalogPath = expansion.catalogs?.[locale];
  if (!catalogPath) throw new Error(`Source has no ${locale} catalog for ${entry.set}`);
  const catalog = await source.get(catalogPath);
  if (catalog.language?.code !== locale || catalog.expansion?.code.toUpperCase() !== entry.set || !Array.isArray(catalog.cards))
    throw new Error(`Source catalog identity mismatch: ${catalogPath}`);
  const matches = catalog.cards.filter(c => c.number === entry.number);
  if (matches.length !== 1) throw new Error(`Expected one ${entry.set}-${entry.number} in ${locale}; found ${matches.length}`);
  const print = matches[0];
  const detail = await source.get(print.details);
  // Detail files carry no locale property. Require their language-qualified path, catalog identity, number and name.
  if (!print.details.includes(`/${locale}/`) || detail.id !== print.id || detail.number !== entry.number || !equal(detail.name, print.name))
    throw new Error(`Source detail identity mismatch: ${print.details}`);
  return { detail, path: print.details };
}

function checkMechanics(card, source) {
  if (!equal(card.name, source.name)) throw new Error(`English card name differs: ${card.name} / ${source.name}`);
  if (card.cardType !== source.category) throw new Error('Card category differs');
  if (card.pokemon) {
    const mon = card.pokemon;
    if (mon.hp !== source.hp || mon.stage !== source.stage?.code || !equal(mon.evolvesFrom, source.evolvesFrom)
      || sorted(mon.types ?? []) !== sorted((source.types ?? []).map(t => t.code))
      || (mon.retreatCost ?? 0) !== source.retreat || !equal(mon.weakness?.toLowerCase(), source.weakness?.type?.code?.toLowerCase()))
      throw new Error('English Pokémon stats or evolution differ');
    if ((mon.attacks ?? []).length !== (source.attacks ?? []).length || (mon.abilities ?? []).length !== (source.abilities ?? []).length)
      throw new Error('Attack/ability count differs');
    for (const [i, attack] of (mon.attacks ?? []).entries()) {
      const printed = source.attacks[i];
      const computedMultiplier = attack.damage == null && printed.damageSymbol === 'multiply' && attack.effects?.length > 0;
      if (!equal(english(attack.name), printed.name) || sorted(attack.cost ?? []) !== sorted((printed.cost ?? []).map(c => c.code))
        || (!computedMultiplier && (attack.damage ?? 0) !== (printed.damage ?? 0))) throw new Error(`Attack ${i + 1} name, cost or damage differs`);
    }
    for (const [i, ability] of (mon.abilities ?? []).entries())
      if (!equal(english(ability.name), source.abilities[i].name)) throw new Error(`Ability ${i + 1} name differs`);
  } else if (source.trainer?.type?.code === 'fossil') {
    const mon = card.trainer?.playAsPokemon;
    if (card.trainer?.kind !== 'item' || !mon || mon.hp !== source.trainer.hp || mon.stage !== 'basic' || mon.canRetreat !== false)
      throw new Error('Fossil Item/Pokemon representation differs from the printed Fossil');
  } else if (card.trainer?.kind !== source.trainer?.type?.code) throw new Error('Trainer kind differs');
}

// Explicit paths: never walk into effects, filters, prompts, IDs or canonical card names.
export function fields(card, source, equivalences = []) {
  checkMechanics(card, source);
  if (english(card.displayName) && english(card.displayName) !== card.name) throw new Error('Existing displayName English differs from canonical name');
  const result = [{ path: ['displayName'], text: card.name, read: d => d.name }];
  function add(path, text, read, fallback) {
    const current = at(card, path);
    const localEnglish = english(current) || fallback || '';
    if (localEnglish && !equal(localEnglish, text)) {
      const accepted = equivalences.some(e => e.card === card.id && JSON.stringify(e.path) === JSON.stringify(path) && e.local === localEnglish && e.source === text && normalize(e.reason));
      if (!accepted) {
        const error = new Error(`English text differs at /${path.join('/')}`);
        error.details = { path, local: localEnglish, source: text };
        throw error;
      }
    }
    if (!normalize(text)) {
      if (localEnglish) throw new Error(`Source text missing at /${path.join('/')}`);
      return; // Plain damage attacks legitimately have no printed rules text.
    }
    result.push({ path, text: localEnglish || text, read });
  }
  for (const [i, attack] of (card.pokemon?.attacks ?? []).entries()) {
    add(['pokemon', 'attacks', i, 'name'], source.attacks[i].name, d => d.attacks?.[i]?.name);
    add(['pokemon', 'attacks', i, 'text'], source.attacks[i].text, d => d.attacks?.[i]?.text);
  }
  for (const [i, ability] of (card.pokemon?.abilities ?? []).entries()) {
    add(['pokemon', 'abilities', i, 'name'], source.abilities[i].name, d => d.abilities?.[i]?.name);
    add(['pokemon', 'abilities', i, 'text'], source.abilities[i].text, d => d.abilities?.[i]?.text, ability.description);
  }
  if (card.trainer) {
    add(['trainer', 'text'], source.text, d => d.text);
    // Stadium activation names are engine-authored and use the printed card name.
    if (card.trainer.ability) {
      // A differing internal action label needs an exact, reviewed wording alias.
      add(['trainer', 'ability', 'name'], source.name, d => d.name);
      if (card.trainer.ability.text) add(['trainer', 'ability', 'text'], source.text, d => d.text);
    }
    const mon = card.trainer.playAsPokemon;
    if (mon) {
      if (mon.attacks?.length) throw new Error('Trainer playAsPokemon attacks need a manual translation mapping');
      for (const [i, ability] of (mon.abilities ?? []).entries()) {
        const effect = ability.effects?.[0];
        if (source.trainer?.type?.code !== 'fossil' || ability.id !== 'discard-from-play' || english(ability.name) !== 'Discard from play'
          || ability.effects?.length !== 1 || effect.type !== 'Discard' || !(effect.target === 'self' || effect.target?.type === 'self'))
          throw new Error('Trainer playAsPokemon ability needs a manual translation mapping');
        add(['trainer', 'playAsPokemon', 'abilities', i, 'name'], 'Discard from play', (_d, language) => FOSSIL_DISCARD_LABELS[language]);
        result.at(-1).translationKind = 'authored-interface-label';
        add(['trainer', 'playAsPokemon', 'abilities', i, 'text'], fossilDiscardClause(source), d => fossilDiscardClause(d));
      }
    }
  }
  return result;
}

export function translatedFields(entry, baseline, localized, equivalences = [], language) {
  const specs = fields(entry.card, baseline, equivalences);
  const detail = localized;
  if (detail.id !== baseline.id || detail.number !== baseline.number || detail.category !== baseline.category)
    throw new Error('Translated source identity differs from English');
  if (entry.card.pokemon) {
    if (detail.hp !== baseline.hp || (detail.attacks ?? []).length !== (baseline.attacks ?? []).length
      || (detail.abilities ?? []).length !== (baseline.abilities ?? []).length) throw new Error('Translated source structure differs from English');
    for (const [i, attack] of baseline.attacks.entries())
      if (detail.attacks[i].damage !== attack.damage || sorted(detail.attacks[i].cost.map(c => c.code)) !== sorted(attack.cost.map(c => c.code)))
        throw new Error('Translated attack order/stats differ from English');
  }
  return specs.map(spec => ({ ...spec, translation: contentText(spec.read(detail, language)) }));
}

export function allowedPath(card, path) {
  if (path.length === 1 && path[0] === 'displayName') return true;
  if (path.length === 4 && path[0] === 'pokemon' && ['attacks', 'abilities'].includes(path[1])
    && Number.isInteger(path[2]) && path[2] >= 0 && card.pokemon?.[path[1]]?.[path[2]] && ['name', 'text'].includes(path[3])) return true;
  if (path.length === 5 && path[0] === 'trainer' && path[1] === 'playAsPokemon' && path[2] === 'abilities'
    && Number.isInteger(path[3]) && path[3] >= 0 && card.trainer?.playAsPokemon?.abilities?.[path[3]] && ['name', 'text'].includes(path[4])) return true;
  return !!card.trainer && ((path.length === 2 && path[0] === 'trainer' && path[1] === 'text')
    || (path.length === 3 && path[0] === 'trainer' && path[1] === 'ability' && card.trainer.ability && ['name', 'text'].includes(path[2])));
}

export function mergeTranslation(current, field, language, replace = false) {
  const value = typeof current === 'string' ? { en: current } : { ...(current ?? {}) };
  if (!normalize(value.en)) value.en = field.text;
  if (!normalize(field.translation)) throw new Error('Source translation is empty');
  if (normalize(value[language]) && !equal(value[language], field.translation) && !replace)
    throw new Error('Existing translation differs; review it or use --replace-existing');
  // Keep established spelling/formatting when the source differs only in typography.
  if (!normalize(value[language]) || !equal(value[language], field.translation)) value[language] = field.translation;
  return value;
}
