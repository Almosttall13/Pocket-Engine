#!/usr/bin/env node
import { readFile, realpath } from 'node:fs/promises';
import { dirname, isAbsolute, relative, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { isDeepStrictEqual } from 'node:util';
import { Source, LANGUAGES, atomicWrite, json, sha256 } from './source.mjs';
import { allowedPath, at, fields, inventory, loadCard, mergeTranslation, normalize, put, translatedFields } from './cards.mjs';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const HELP = `Card localization importer (Node.js 22+, no dependencies)
  node tools/localization/localize-cards.mjs fetch  [--sets C1 A1] [--languages es fr]
  node tools/localization/localize-cards.mjs plan   [--sets C1 A1] [--languages es fr]
  node tools/localization/localize-cards.mjs apply  --plan FILE [--allow-partial]
  node tools/localization/localize-cards.mjs verify [--sets C1 A1] [--languages es fr]

Default selection: released C1 cards, Spanish and French. --all selects every
released set in data/cards; --cards C1-001 C1-131 narrows the selection.
Languages: es, fr, it, de, pt (Brazilian Portuguese). English is always preserved.
fetch is the only network command. It reuses cached responses; --refresh replaces
them. plan and verify read the cache offline. --replace-existing allows reviewed
replacement of conflicting translations in a preview. apply requires that preview.
--repo DIR, --cache DIR, --out FILE override the repository, cache and report paths.
--equivalences FILE loads exact, documented English wording equivalences for plan/verify.
See tools/localization/README.md for review, generated data and save compatibility.
`;

export function options(args) {
  const [command, ...rest] = args;
  if (!command || ['-h', '--help', 'help'].includes(command)) return { help: true };
  if (!['fetch', 'plan', 'apply', 'verify'].includes(command)) throw new Error(`Unknown command: ${command}`);
  const result = { command, repo: ROOT, languages: ['es', 'fr'], sets: ['C1'], cards: [] };
  const lists = { '--sets': 'sets', '--set': 'sets', '--languages': 'languages', '--cards': 'cards' };
  const scalars = { '--repo': 'repo', '--cache': 'cache', '--out': 'out', '--plan': 'plan', '--equivalences': 'equivalences' };
  const flags = { '--all': 'all', '--refresh': 'refresh', '--replace-existing': 'replace', '--allow-partial': 'partial' };
  let explicitSets = false;
  for (let i = 0; i < rest.length; i++) {
    const flag = rest[i];
    if (lists[flag]) {
      const values = [];
      while (i + 1 < rest.length && !rest[i + 1].startsWith('--')) values.push(...rest[++i].split(','));
      if (!values.length || values.some(v => !v)) throw new Error(`Missing values: ${flag}`);
      result[lists[flag]] = [...new Set(values)];
      if (lists[flag] === 'sets') explicitSets = true;
    } else if (scalars[flag]) {
      if (!rest[i + 1] || rest[i + 1].startsWith('--')) throw new Error(`Missing value: ${flag}`);
      result[scalars[flag]] = rest[++i];
    } else if (flags[flag]) result[flags[flag]] = true;
    else throw new Error(`Unknown option: ${flag}`);
  }
  if (result.all && explicitSets) throw new Error('Use --all or --sets, not both');
  if (result.all) result.sets = [];
  for (const lang of result.languages) if (!Object.hasOwn(LANGUAGES, lang)) throw new Error(`Unsupported language: ${lang}`);
  if (result.refresh && command !== 'fetch') throw new Error('--refresh is only available for fetch');
  if (result.replace && command !== 'plan') throw new Error('--replace-existing is only available for plan');
  if (result.partial && command !== 'apply') throw new Error('--allow-partial is only available for apply');
  if (command === 'apply' && !result.plan) throw new Error('apply requires --plan FILE');
  result.repo = resolve(result.repo);
  result.cache = resolve(result.cache ?? resolve(result.repo, 'tools/localization/.cache'));
  result.out = resolve(result.out ?? resolve(result.repo, `tools/localization/.work/${command}.json`));
  return result;
}

export async function buildPlan(entries, source, languages, { replace = false, equivalences = [] } = {}) {
  const plan = {
    version: 1, provider: 'Centro Pokemon public card JSON',
    sets: [...new Set(entries.map(e => e.set))].sort(), languages,
    files: [...new Map(entries.map(e => [e.file, { path: e.file, sha256: e.sha256 }])).values()],
    coverage: Object.fromEntries(languages.map(lang => [lang, { cards: entries.length, fields: 0, installed: 0, translated: 0, missing: 0, conflicts: 0, unavailableCards: 0 }])),
    patches: [], issues: [], sources: [], equivalences,
  };
  const issue = (entry, language, error, path) => plan.issues.push({ card: entry.card.id, file: entry.file, language, ...(path ? { path } : {}), ...error.details, message: error.message });
  for (const entry of entries) {
    let baseline;
    try {
      baseline = await loadCard(source, entry, 'en');
      fields(entry.card, baseline.detail, equivalences); // Reject English drift before accepting any language for this card.
    } catch (error) {
      for (const lang of languages) { plan.coverage[lang].unavailableCards++; issue(entry, lang, error); }
      continue;
    }
    const pending = new Map();
    for (const language of languages) {
      const coverage = plan.coverage[language];
      let translated;
      try {
        translated = await loadCard(source, entry, language);
        translated = { ...translated, fields: translatedFields(entry, baseline.detail, translated.detail, equivalences, language) };
      } catch (error) { coverage.unavailableCards++; issue(entry, language, error); continue; }
      for (const field of translated.fields) {
        coverage.fields++;
        const key = JSON.stringify(field.path);
        const before = at(entry.card, field.path);
        if (normalize(typeof before === 'object' ? before?.[language] : '')) coverage.installed++;
        if (!normalize(field.translation)) {
          coverage.missing++;
          issue(entry, language, new Error('Source translation is empty'), field.path);
          continue;
        }
        try {
          const after = mergeTranslation(pending.get(key)?.after ?? before, field, language, replace);
          coverage.translated++;
          const patch = pending.get(key) ?? { file: entry.file, index: entry.index, card: entry.card.id, path: field.path, before: before ?? null, after: null, sources: [baseline.path], ...(field.translationKind ? { translationKind: field.translationKind } : {}) };
          patch.after = after;
          patch.sources.push(translated.path);
          pending.set(key, patch);
        } catch (error) { coverage.conflicts++; issue(entry, language, error, field.path); }
      }
    }
    for (const patch of pending.values()) if (!isDeepStrictEqual(patch.before, patch.after)) plan.patches.push(patch);
  }
  plan.sources = source.provenance();
  return plan;
}

export async function fetchCards(entries, source, languages, log = () => {}) {
  const failures = [];
  for (const [i, entry] of entries.entries()) {
    for (const language of ['en', ...languages]) {
      try { await loadCard(source, entry, language); }
      catch (error) { failures.push({ card: entry.card.id, language, message: error.message }); }
    }
    if ((i + 1) % 10 === 0 || i + 1 === entries.length) log(`Fetched ${i + 1}/${entries.length} cards; ${failures.length} failures`);
  }
  return { version: 1, cards: entries.length, languages, failures, sources: source.provenance() };
}

async function cardPath(repo, file) {
  if (typeof file !== 'string' || isAbsolute(file) || file.includes('\\')) throw new Error('Invalid plan file path');
  const root = resolve(repo, 'data/cards');
  const path = resolve(repo, file);
  const inside = relative(root, path);
  if (!inside || inside.startsWith(`..${sep}`) || inside === '..' || isAbsolute(inside) || !path.endsWith('.json')
    || ['review-needed', 'work-in-progress'].includes(inside.split(sep)[0])) throw new Error(`Plan path is not a released card file: ${file}`);
  const actualRoot = await realpath(root);
  const actual = relative(actualRoot, await realpath(path));
  if (actual === '..' || actual.startsWith(`..${sep}`) || isAbsolute(actual)) throw new Error('Plan path escapes data/cards through a symbolic link');
  return path;
}

export async function applyPlan(repo, plan, { partial = false } = {}) {
  if (plan.version !== 1 || !Array.isArray(plan.files) || !Array.isArray(plan.patches) || !Array.isArray(plan.issues)
    || !Array.isArray(plan.languages) || !plan.languages.length || plan.languages.some(l => !Object.hasOwn(LANGUAGES, l))) throw new Error('Unsupported or malformed plan');
  if (plan.issues.length && !partial) throw new Error(`Plan has ${plan.issues.length} unresolved issues. Review the report; --allow-partial applies only its valid patches.`);
  const files = new Map();
  // Preflight the entire input snapshot before writing any file.
  for (const file of plan.files) {
    if (files.has(file.path)) throw new Error('Duplicate plan file');
    const path = await cardPath(repo, file.path);
    const bytes = await readFile(path);
    if (sha256(bytes) !== file.sha256) throw new Error(`Stale plan: ${file.path}. Generate a new preview.`);
    files.set(file.path, { path, bytes, document: JSON.parse(bytes.toString('utf8')), changed: false });
  }
  const seen = new Set();
  for (const patch of plan.patches) {
    const file = files.get(patch.file);
    const card = file?.document.cards?.[patch.index];
    if (!card || card.id !== patch.card || !Array.isArray(patch.path) || !allowedPath(card, patch.path)) throw new Error('Plan patch is outside approved display fields');
    const key = JSON.stringify([patch.file, patch.index, patch.path]);
    if (seen.has(key)) throw new Error('Duplicate plan patch');
    seen.add(key);
    const current = at(card, patch.path);
    if (!isDeepStrictEqual(current ?? null, patch.before)) throw new Error(`Patch before-value differs: ${patch.card}`);
    const after = patch.after;
    if (!after || typeof after !== 'object' || Array.isArray(after) || Object.values(after).some(v => typeof v !== 'string') || !normalize(after.en)) throw new Error('Patch must contain nonblank English and string translations');
    const old = typeof current === 'string' ? { en: current } : current ?? {};
    if ((typeof old.en === 'string' && after.en !== old.en) || (patch.path[0] === 'displayName' && after.en !== card.name)) throw new Error('Plan changes canonical English');
    for (const lang of new Set([...Object.keys(old), ...Object.keys(after)])) {
      if (!['en', ...plan.languages].includes(lang) && after[lang] !== old[lang]) throw new Error(`Patch changes unrequested locale: ${lang}`);
      if (lang !== 'en' && after[lang] !== old[lang] && !normalize(after[lang])) throw new Error('Patch removes or blanks a translation');
    }
    put(card, patch.path, after);
    file.changed = true;
  }
  const changed = [...files.values()].filter(f => f.changed);
  const written = [];
  try {
    for (const file of changed) {
      // Retain the repository file's newline style and indent, including existing CRLF files.
      const original = file.bytes.toString('utf8');
      const indent = /^([ \t]+)"/m.exec(original)?.[1] ?? '  ';
      const rendered = (JSON.stringify(file.document, null, indent) + '\n').replace(/\n/g, original.includes('\r\n') ? '\r\n' : '\n');
      await atomicWrite(file.path, rendered);
      written.push(file);
    }
  } catch (error) {
    for (const file of written.reverse()) await atomicWrite(file.path, file.bytes);
    throw error;
  }
  return { files: changed.length, patches: plan.patches.length, cards: [...new Set(plan.patches.map(p => p.card))].sort() };
}

export async function main(args) {
  const opts = options(args);
  if (opts.help) { console.log(HELP); return 0; }
  if (opts.command === 'apply') {
    const result = await applyPlan(opts.repo, JSON.parse(await readFile(resolve(opts.plan), 'utf8')), opts);
    await atomicWrite(opts.out, json(result));
    console.log(`Applied ${result.patches} display-field patches to ${result.files} files. Report: ${opts.out}`);
    if (result.files) console.log('Next: review translations, refresh reviewed-card ledger entries with ReviewCards accept, and regenerate data/cards-desugared. See README.');
    return 0;
  }
  const entries = await inventory(opts.repo, opts);
  const source = new Source(opts.cache, { offline: opts.command !== 'fetch', refresh: opts.refresh });
  if (opts.command === 'fetch') {
    const report = await fetchCards(entries, source, opts.languages, console.log);
    await atomicWrite(opts.out, json(report));
    console.log(`Source report: ${opts.out}`);
    return report.failures.length ? 1 : 0;
  }
  const equivalences = opts.equivalences ? JSON.parse(await readFile(resolve(opts.equivalences), 'utf8')) : [];
  if (!Array.isArray(equivalences) || equivalences.some(e => typeof e.card !== 'string' || !Array.isArray(e.path) || typeof e.local !== 'string' || typeof e.source !== 'string' || !normalize(e.reason)))
    throw new Error('Equivalences must be an array of card, path, local, source, and nonblank reason');
  const plan = await buildPlan(entries, source, opts.languages, { ...opts, equivalences });
  await atomicWrite(opts.out, json(plan));
  for (const [lang, c] of Object.entries(plan.coverage)) console.log(`${lang}: ${c.installed}/${c.fields} installed; ${c.translated} source translations, ${c.missing} missing, ${c.conflicts} conflicts, ${c.unavailableCards} unavailable cards`);
  console.log(`${plan.patches.length} proposed display-field patches; ${plan.issues.length} issues. Report: ${opts.out}`);
  return plan.issues.length || (opts.command === 'verify' && plan.patches.length) ? 1 : 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  try { process.exitCode = await main(process.argv.slice(2)); }
  catch (error) { console.error(`Localization: ${error.message}`); process.exitCode = 1; }
}
