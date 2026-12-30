import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { findAreas } from '../src/lib/areas';
import { parse, toText } from '../src/lib/file';
import { brushRect, fillCells, fillRect, stroke } from '../src/lib/paint';

const map = (...rows: string[]) => ({ cell: 64, width: rows[0].length, height: rows.length, rows });
const shipped = readFileSync(new URL('../../../src/ClassicUO.Client/Data/Weather/biomes.json', import.meta.url), 'utf8').replace(/\r\n/g, '\n');

describe('areas', () => {
  it('join along sides, not corners, and start at their first square', () => {
    const { areas, of } = findAreas(map('.A.B', 'AA.B', '..A.'));
    expect(areas.map((a) => [a.key, a.x, a.y, a.cells.length])).toEqual([
      ['A', 1, 0, 3],
      ['B', 3, 0, 2],
      ['A', 2, 2, 1]
    ]);
    expect(of[0]).toBe(-1);
    expect(of[4]).toBe(0);
  });
});

describe('painting', () => {
  it('clips to the map', () => {
    const m = map('...', '...', '...');
    expect(fillRect(m, 5, 5, 1, 1, 'A')).toBe(true);
    expect(m.rows).toEqual(['...', '.AA', '.AA']);
    expect(fillRect(m, 7, 0, 9, 9, 'B')).toBe(false);
    expect(fillRect(m, -4, -4, -1, 9, 'B')).toBe(false);
    expect(fillRect(m, 1, 1, 2, 2, 'A')).toBe(false);
  });

  it('has a brush of the size asked for', () => {
    expect(brushRect(5, 5, 1)).toEqual([5, 5, 5, 5]);
    expect(brushRect(5, 5, 2)).toEqual([5, 5, 6, 6]);
    expect(brushRect(5, 5, 3)).toEqual([4, 4, 6, 6]);
  });

  it('leaves no gaps in a fast stroke', () => {
    const m = map('.....', '.....');
    stroke(m, [0, 0], [4, 1], 1, 'A');
    expect(m.rows.join('').replace(/\./g, '')).toHaveLength(5);
  });

  it('fills listed squares', () => {
    const m = map('AA', '.A');
    expect(fillCells(m, [0, 1, 3], 'B')).toBe(true);
    expect(m.rows).toEqual(['BB', '.B']);
  });
});

describe('the file', () => {
  it('stays as it is when nothing changed', () => {
    expect(toText(parse(shipped))).toBe(shipped);
  });

  it('keeps fields it does not know', () => {
    const doc = JSON.parse(shipped);
    doc.later = { a: 1 };
    doc.biomes[0].fog = 3;
    expect(JSON.parse(toText(parse(JSON.stringify(doc))))).toEqual(doc);
  });

  const broken: [string, (d: any) => void, RegExp][] = [
    ['a short row', (d) => (d.map.rows[3] = 'OOO'), /rows of 96/],
    ['an unknown letter', (d) => (d.map.rows[0] = '?' + d.map.rows[0].slice(1)), /"\?"/],
    ['two biomes with one key', (d) => (d.biomes[1].key = d.biomes[0].key), /no other biome/],
    ['a chance over 100', (d) => (d.biomes[0].clearChance = 101), /clearChance/],
    ['a tiny chance', (d) => (d.biomes[0].weatherChance = 0.0001), /at least 0.01/],
    ['unknown weather', (d) => (d.biomes[0].weather.frogs = 1), /frogs/],
    ['a bad date', (d) => (d.start = 'soon'), /start/]
  ];

  it.each(broken)('refuses %s', (_name, spoil, message) => {
    const doc = JSON.parse(shipped);
    spoil(doc);
    expect(() => parse(JSON.stringify(doc))).toThrow(message);
  });
});
