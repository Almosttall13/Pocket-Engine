import { createHash } from 'node:crypto';
import { mkdir, readFile, rename, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

export const ORIGIN = 'https://ptcgp-assets.centropkmn.com';
export const LANGUAGES = Object.freeze({ es: 'es_ES', fr: 'fr_FR', it: 'it_IT', de: 'de_DE', pt: 'pt_BR' });
export const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');
export const json = value => JSON.stringify(value, null, 2) + '\n';

export async function atomicWrite(path, bytes) {
  await mkdir(join(path, '..'), { recursive: true });
  const temp = `${path}.${process.pid}.tmp`;
  await writeFile(temp, bytes);
  await rename(temp, path);
}

// Only public JSON from this source is accepted; source-provided URLs cannot redirect the importer elsewhere.
export function sourceUrl(path) {
  const url = new URL(path, ORIGIN);
  if (url.origin !== ORIGIN || !url.pathname.startsWith('/cards/') || !url.pathname.endsWith('.json') || url.search || url.hash)
    throw new Error(`Unsupported source URL: ${url}`);
  return url.href;
}

export class Source {
  constructor(cache, { offline = true, refresh = false, interval = 300 } = {}) {
    this.cache = cache;
    this.offline = offline;
    this.refresh = refresh;
    this.interval = interval;
    this.records = new Map();
    this.memory = new Map();
    this.lastRequest = 0;
  }

  async get(path) {
    const url = sourceUrl(path);
    if (this.memory.has(url)) return this.memory.get(url);
    const file = join(this.cache, `${sha256(url)}.json`);
    let record;
    try { record = JSON.parse(await readFile(file, 'utf8')); }
    catch (error) { if (error.code !== 'ENOENT') throw new Error(`Invalid cache ${file}: ${error.message}`); }
    if (record && (record.url !== url || typeof record.body !== 'string' || sha256(record.body) !== record.sha256))
      throw new Error(`Cache integrity check failed: ${url}`);
    if (!record || this.refresh) {
      if (this.offline) throw new Error(`Not cached: ${url}. Run fetch first.`);
      for (let attempt = 0; ; attempt++) {
        await delay(Math.max(0, this.lastRequest + this.interval - Date.now()));
        this.lastRequest = Date.now();
        try {
          const response = await fetch(url, { signal: AbortSignal.timeout(30_000), redirect: 'error', headers: { 'User-Agent': 'PocketEngine-card-localization/1.0', Accept: 'application/json' } });
          if ((response.status === 429 || response.status >= 500) && attempt < 2) {
            const retry = Number(response.headers.get('retry-after'));
            await response.body?.cancel();
            await delay(Math.min(10_000, Math.max(1000 * 2 ** attempt, Number.isFinite(retry) ? retry * 1000 : 0)));
            continue;
          }
          if (!response.ok) throw new Error(`HTTP ${response.status}: ${url}`);
          const body = await response.text();
          if (Buffer.byteLength(body) > 10 * 1024 * 1024) throw new Error(`Source response too large: ${url}`);
          JSON.parse(body);
          record = { url, fetchedAt: new Date().toISOString(), sha256: sha256(body), body };
          await atomicWrite(file, json(record));
          break;
        } catch (error) {
          if (attempt >= 2 || /HTTP 4|too large|JSON/.test(error.message)) throw error;
          await delay(1000 * 2 ** attempt);
        }
      }
    }
    const value = JSON.parse(record.body);
    this.records.set(url, { url, fetchedAt: record.fetchedAt, sha256: record.sha256 });
    this.memory.set(url, value);
    return value;
  }

  provenance() { return [...this.records.values()].sort((a, b) => a.url.localeCompare(b.url)); }
}
