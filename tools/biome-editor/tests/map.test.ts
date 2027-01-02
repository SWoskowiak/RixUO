import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { findAreas } from '../src/lib/areas';
import { parse, toText } from '../src/lib/file';
import { RIVER, WATERS, WAYS, waterOf, wayOf } from '../src/types';
import { brushRect, dropEmptyWaters, fillCells, fillRect, fillSquares, stroke, waterLayer, waterSquares } from '../src/lib/paint';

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

describe('waters', () => {
  it('are painted beside the biomes, and gone again when none are left', () => {
    const doc = parse(shipped);
    const biomes = [...doc.map.rows];
    expect(fillRect(waterLayer(doc.map), 2, 1, 3, 1, 'L')).toBe(true);
    expect(doc.map.waters![1].slice(0, 5)).toBe('..LL.');
    expect(doc.map.rows).toEqual(biomes);
    expect(parse(toText(doc))).toEqual(doc);

    dropEmptyWaters(doc.map);
    expect(doc.map.waters).toBeDefined();
    fillRect(waterLayer(doc.map), 2, 1, 3, 1, '.');
    dropEmptyWaters(doc.map);
    expect('waters' in doc.map).toBe('waters' in JSON.parse(shipped).map);
  });
});

describe('smaller squares of water', () => {
  it('cover the tiles they say, and are short in the file', () => {
    const doc = parse(shipped);
    delete doc.map.waters;
    delete doc.map.waterCell;
    const layer = waterLayer(doc.map);
    expect([layer.cell, layer.width, layer.height]).toEqual([8, 768, 512]);
    expect(waterSquares(doc.map)).toEqual([8, 16, 32, 64]);

    stroke(layer, [1, 0], [1, 0], 1, 'P', 2); // 16 by 16 tiles, from tile 16 on
    fillSquares(layer, 2, 1, 1, 1, 'L', 8);
    expect(doc.map.waters!.slice(0, 3).map((r) => r.replace(/\.+$/, ''))).toEqual(['..PP', '..PP', '']);
    expect(doc.map.waters![15].replace(/\.+$/, '')).toBe('.'.repeat(8) + 'L'.repeat(16));

    const text = toText(doc);
    expect(text).toContain('"..PP",');
    expect(parse(text)).toEqual(doc);
  });

  it('are made of the large ones that were painted before', () => {
    const doc = parse(shipped);
    delete doc.map.waterCell;
    doc.map.waters = doc.map.rows.map((r, y) => (y === 1 ? '.3' : '').padEnd(r.length, '.'));
    const old = parse(toText(doc));
    expect(toText(old)).toBe(toText(doc));

    const { rows } = waterLayer(old.map);
    expect([rows.length, rows[0].length, rows[7].trim().replace(/\./g, '')]).toEqual([512, 768, '']);
    expect([rows[8], rows[15]].map((r) => r.replace(/\.+$/, ''))).toEqual(Array(2).fill('.'.repeat(8) + '3'.repeat(8)));
    expect(rows[16]).not.toContain('3');
  });
});

describe('rivers', () => {
  it('flow the way their digit says, clockwise from north', () => {
    expect(WAYS.map((w) => w.name).join()).toBe('N,NE,E,SE,S,SW,W,NW');

    WAYS.forEach((w, i) => {
      const turn = (i * Math.PI) / 4;
      expect([w.key, w.x, w.y]).toEqual([String(i), Math.round(Math.sin(turn)), Math.round(-Math.cos(turn)) || 0]);
      expect(waterOf(w.key)).toBe(RIVER);
    });
  });

  it('are no other water', () => {
    expect(WATERS.some((w) => wayOf(w.key))).toBe(false);
    expect(waterOf('L')?.name).toBe('Lake');
    expect(waterOf('.')).toBeUndefined();
    expect(wayOf(undefined)).toBeUndefined();
  });

  it('are kept in the file', () => {
    const doc = parse(shipped);
    WAYS.forEach((w, i) => fillRect(waterLayer(doc.map), i, 0, i, 0, w.key));
    expect(doc.map.waters![0].slice(0, 8)).toBe('01234567');
    expect(parse(toText(doc))).toEqual(doc);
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
    ['squares of water that do not fit', (d) => Object.assign(d.map, { waterCell: 48, waters: [] }), /"waterCell"/],
    ['short waters', (d) => (d.map.waters = ['P']), /"waters" must have/],
    ['unknown waters', (d) => (d.map.waters = d.map.rows.map((r: string) => '~'.repeat(r.length))), /"~"/],
    ['a river that goes nowhere', (d) => (d.map.waters = d.map.rows.map((r: string) => '8'.repeat(r.length))), /"8"/],
    ['a bad date', (d) => (d.start = 'soon'), /start/]
  ];

  it.each(broken)('refuses %s', (_name, spoil, message) => {
    const doc = JSON.parse(shipped);
    spoil(doc);
    expect(() => parse(JSON.stringify(doc))).toThrow(message);
  });
});
