import assert from 'node:assert/strict';
import { test } from 'node:test';
import { chooseArt, cropBox, imageUrl, manifestEntry, names, parseId, pictureName, sameCard } from './art.mjs';

const eevee = (id, code, level, extra = {}) => ({ id, category: 'pokemon', name: 'Eevee ex', hp: 90, evolvesFrom: null, ex: true, rarity: { code, level },
  abilities: [], attacks: [{ name: 'Bite', text: '', damage: 30 }], image: `/cards/X/en_US/${id}.png`, illustrations: [], illustrator: `Artist ${id}`, ...extra });

test('a card with its own illustration uses it', () => {
  const card = eevee('1', 'C', 100, { illustrations: ['/cards/X/Illustrations/1.png'] });
  assert.deepEqual(chooseArt(card, []), { print: card, path: '/cards/X/Illustrations/1.png' });
});

test('an ex card uses the lowest-rarity illustrated printing of the same card, and credits its artist', () => {
  const card = eevee('1', 'RR', 400);
  const rainbow = eevee('2', 'SAR_SR', 600, { illustrations: ['/cards/X/Illustrations/2.png'] });
  const immersive = eevee('3', 'IM', 800, { illustrations: ['/cards/X/Illustrations/3.png'] });
  const otherCard = eevee('4', 'SAR_SR', 500, { hp: 100, illustrations: ['/cards/X/Illustrations/4.png'] });
  const art = chooseArt(card, [immersive, otherCard, card, rainbow]);
  assert.equal(art.print, rainbow);
  assert.equal(art.lowResolution, undefined);
  assert.equal(manifestEntry({ png: 'p', webp: 'w' }, art).credit, 'Illustration by Artist 2');
});

test('without any illustration, an ex card uses its two-star card image, marked as less sharp; without that, nothing', () => {
  const card = eevee('1', 'RR', 400);
  const art = chooseArt(card, [card, eevee('2', 'SAR_SR', 700)]);
  assert.equal(art.path, '/cards/X/en_US/2.png');
  assert.ok(art.printedCard && art.lowResolution);
  assert.equal(chooseArt(card, [card, eevee('3', 'SSR', 860)]), null);
});

test('printings are the same card only when they play the same', () => {
  const a = eevee('1', 'RR', 400);
  assert.ok(sameCard(a, eevee('2', 'SSR', 860)));
  assert.ok(!sameCard(a, eevee('2', 'SSR', 860, { attacks: [{ name: 'Bite', text: '', damage: 40 }] })));
});

test('crops keep the shape and stay inside the picture', () => {
  assert.deepEqual(cropBox({ width: 616, height: 384 }), { left: 0, top: 0, width: 616, height: 384 });
  assert.deepEqual(cropBox({ width: 734, height: 1024 }), { left: 0, top: 123, width: 734, height: 458 });
  assert.equal(cropBox({ width: 734, height: 1024 }, { top: 0.9 }).top, 1024 - 458);
  assert.equal(cropBox({ width: 734, height: 1024 }, { top: 0 }).top, 0);
  assert.deepEqual(cropBox({ width: 367, height: 512 }, { printedCard: true }), { left: 14, top: 60, width: 340, height: 212 });
  assert.deepEqual(cropBox({ width: 1000, height: 384 }), { left: 192, top: 0, width: 616, height: 384 });
});

test('ids and file names follow data/images', () => {
  assert.deepEqual(parseId('P-A-014'), { set: 'PROMO-A', number: 14 });
  assert.deepEqual(parseId('B4a-43'), { set: 'B4A', number: 43 });
  assert.throws(() => parseId('Koffing'), /Not a card id/);
  assert.deepEqual(names({ code: 'PROMO-B', number: 91, name: 'Team Rocket’s Wobbuffet' }),
    { key: 'P-B:P-B-091', png: 'png/p-b-091-team-rockets-wobbuffet.png', webp: 'webp/p-b-091-team-rockets-wobbuffet.webp' });
  assert.equal(names({ code: 'C2', number: 5, name: 'Flabébé' }, new Set(['c2'])).webp, 'webp/c2/c2-005-flabebe.webp');
  assert.equal(names({ code: 'A1', number: 2, name: 'Nidoran♀' }).webp, 'webp/a1-002-nidoran-f.webp');
  assert.equal(names({ code: 'B4a', number: 51, name: 'Gholdengo', card: { id: 'B4A-051' }, setId: 'B4A' }).key, 'B4A:B4A-051');
});

test('a crop is looked up by the picture, so reprints share it', () => {
  assert.equal(pictureName('/cards/X/Illustrations/B2_202_Mega_Kangaskhan_ex_Illustration.png'), 'B2_202_Mega_Kangaskhan_ex');
  assert.equal(pictureName('/cards/X/en_US/A1a_076_Gyarados_ex.png'), 'A1a_076_Gyarados_ex');
});

test('pictures come only from the source', () => {
  assert.throws(() => imageUrl('https://example.com/cards/a.png'), /Unsupported/);
  assert.throws(() => imageUrl('/other/a.png'), /Unsupported/);
  assert.throws(() => imageUrl('/cards/a.json'), /Unsupported/);
});
