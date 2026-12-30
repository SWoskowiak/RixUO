import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { findAreas } from '../src/lib/areas';
import { parse } from '../src/lib/file';
import { AreaWeather, areaSeed, averages, hashText, roll, rollIndex } from '../src/lib/weather';
import { KINDS, type Biome } from '../src/types';

const biome: Biome = {
  id: 'test',
  name: 'Test',
  key: 'T',
  color: '#123456',
  minClear: 25,
  weatherChance: 3.2,
  minWeather: 20,
  clearChance: 9,
  weather: { rainLight: 20, rainHeavy: 8, storm: 7 }
};
const shipped = parse(readFileSync(new URL('../../../src/ClassicUO.Client/Data/Weather/biomes.json', import.meta.url), 'utf8'));

describe('weather rolls', () => {
  // The game has to come to the same numbers. If these change, everybody's weather changes.
  it('gives pinned values', () => {
    expect(hashText('')).toBe(2166136261);
    expect(hashText('a')).toBe(0xe40c292c);
    const area = areaSeed(1997, 'test', 3, 4);
    const line = new AreaWeather(biome, area, 1);
    expect({
      area,
      rolls: [roll(area, 0, 0), roll(area, 1, 0), roll(area, 1, 2), roll(area, 1000000, 1)],
      spells: line.between(0, 400)
    }).toMatchInlineSnapshot(`
      {
        "area": 2318582508,
        "rolls": [
          276219678,
          1890960674,
          788519874,
          2525024374,
        ],
        "spells": [
          {
            "from": 0,
            "kind": null,
            "to": 29,
          },
          {
            "from": 29,
            "kind": "rainLight",
            "to": 61,
          },
          {
            "from": 61,
            "kind": null,
            "to": 89,
          },
          {
            "from": 89,
            "kind": "rainHeavy",
            "to": 122,
          },
          {
            "from": 122,
            "kind": null,
            "to": 185,
          },
          {
            "from": 185,
            "kind": "rainLight",
            "to": 226,
          },
          {
            "from": 226,
            "kind": null,
            "to": 252,
          },
          {
            "from": 252,
            "kind": "rainHeavy",
            "to": 276,
          },
          {
            "from": 276,
            "kind": null,
            "to": 318,
          },
          {
            "from": 318,
            "kind": "rainLight",
            "to": 347,
          },
          {
            "from": 347,
            "kind": null,
            "to": 373,
          },
          {
            "from": 373,
            "kind": "rainLight",
            "to": 403,
          },
        ],
      }
    `);
  });

  it('is the same whichever moment is asked for first', () => {
    const forwards = new AreaWeather(biome, 7, 1);
    const jump = new AreaWeather(biome, 7, 1);
    const late = jump.at(50000);

    for (let i = 0; i < 50000; i += 13) {
      forwards.at(i);
    }

    expect(forwards.at(50000)).toEqual(late);
    expect(forwards.between(100, 3000)).toEqual(jump.between(100, 3000));
  });

  it('differs between areas and seeds', () => {
    const spells = [areaSeed(1, 'a', 0, 0), areaSeed(1, 'a', 1, 0), areaSeed(2, 'a', 0, 0), areaSeed(1, 'b', 0, 0)].map((s) =>
      JSON.stringify(new AreaWeather(biome, s, 1).between(0, 1000))
    );
    expect(new Set(spells).size).toBe(4);
  });

  it('keeps the minimum times, alternates, and joins up', () => {
    const spells = new AreaWeather(biome, 99, 1).between(0, 200000);
    spells.forEach((s, i) => {
      expect(s.to - s.from).toBeGreaterThanOrEqual(s.kind ? 20 : 25);
      expect(s.kind === null).toBe(i % 2 === 0);
      expect(s.from).toBe(i ? spells[i - 1].to : 0);
    });
  });

  it('spells differ in length, so it is no fixed schedule', () => {
    const lengths = new AreaWeather(biome, 5, 1).between(0, 20000).map((s) => s.to - s.from);
    expect(new Set(lengths).size).toBeGreaterThan(40);
  });

  it('counts minimum times in minutes when rolls are further apart', () => {
    for (const s of new AreaWeather(biome, 5, 5).between(0, 5000)) {
      expect((s.to - s.from) * 5).toBeGreaterThanOrEqual(s.kind ? 20 : 25);
    }
  });

  it('copes with never and always', () => {
    expect(new AreaWeather({ ...biome, weatherChance: 0 }, 1, 1).at(1e6).kind).toBeNull();
    expect(new AreaWeather({ ...biome, weather: {} }, 1, 1).at(1e6).kind).toBeNull();
    expect(new AreaWeather({ ...biome, clearChance: 0 }, 1, 1).at(1e6).kind).not.toBeNull();
    const each = new AreaWeather({ ...biome, minClear: 0, minWeather: 0, weatherChance: 100, clearChance: 100 }, 1, 1);
    expect(each.between(0, 10).map((s) => s.to - s.from)).toEqual(Array(10).fill(1));
  });

  it('is clear before the start date', () => {
    expect(new AreaWeather(biome, 1, 1).at(-5).kind).toBeNull();
    expect(rollIndex({ start: '2026-12-01T00:00:00Z', rollMinutes: 1 }, Date.parse('2026-12-01T01:00:59Z'))).toBe(60);
  });

  it('comes out at the shares the editor shows', () => {
    const count = Object.fromEntries(KINDS.map((k) => [k, 0]));
    let clear = 0;
    let total = 0;

    for (let area = 0; area < 20; area++) {
      for (const s of new AreaWeather(biome, hashText(`x${area}`), 1).between(0, 100000)) {
        total += s.to - s.from;

        if (s.kind) {
          count[s.kind] += s.to - s.from;
        } else {
          clear += s.to - s.from;
        }
      }
    }

    const expected = averages(biome, 1);
    expect(clear / total).toBeCloseTo(expected.clearShare, 1.7);

    for (const k of KINDS) {
      expect(count[k] / total).toBeCloseTo(expected.shares[k], 1.7);
    }
  });
});

describe('the shipped biomes', () => {
  it('have 64-tile squares and leave the dungeons out', () => {
    expect(shipped.map).toMatchObject({ cell: 64, width: 96, height: 64 });
    expect(shipped.map.rows.slice(0, 36).every((r) => r.slice(80) === '.'.repeat(16))).toBe(true);
    expect(shipped.map.rows.slice(36).every((r) => !r.includes('.'))).toBe(true);
  });

  it('are all on the map', () => {
    const keys = new Set(findAreas(shipped.map).areas.map((a) => a.key));
    expect(shipped.biomes.filter((b) => !keys.has(b.key)).map((b) => b.name)).toEqual([]);
  });

  it('snow where it is cold, and nowhere else', () => {
    const snowy = shipped.biomes.filter((b) => b.weather.snowLight || b.weather.snowHeavy).map((b) => b.id);
    expect(snowy).toEqual(['boreal-forest', 'arctic', 'mountains']);
  });
});
