import { KINDS, NO_BIOME, NO_WATER, WATERS, WAYS, type BiomeDoc } from '../types';

/** JSON with short objects on one line, so the map stays readable as rows of text. */
export function format(value: unknown, indent = ''): string {
  if (value === null || typeof value !== 'object') {
    return JSON.stringify(value);
  }

  const list = Array.isArray(value);
  const parts = list
    ? value.map((v) => [null, v] as const)
    : Object.entries(value).filter(([, v]) => v !== undefined);

  if (!parts.length) {
    return list ? '[]' : '{}';
  }

  if (!list && indent && parts.every(([, v]) => v === null || typeof v !== 'object')) {
    const line = `{ ${parts.map(([k, v]) => `${JSON.stringify(k)}: ${JSON.stringify(v)}`).join(', ')} }`;

    if (line.length < 120) {
      return line;
    }
  }

  const inner = indent + '  ';
  const body = parts.map(([k, v]) => `${inner}${k === null ? '' : `${JSON.stringify(k)}: `}${format(v, inner)}`).join(',\n');

  return `${list ? '[' : '{'}\n${body}\n${indent}${list ? ']' : '}'}`;
}

/** The file's text. Small squares of water make long rows: what is not painted at their ends is left out. */
export function toText(doc: BiomeDoc): string {
  const { waters, waterCell } = doc.map;
  const short = waters && waterCell ? { ...doc, map: { ...doc.map, waters: waters.map((r) => r.replace(/\.+$/, '')) } } : doc;

  return format(short) + '\n';
}

/** Reads the file; throws an Error that says what is wrong with it. */
export function parse(text: string): BiomeDoc {
  const doc = JSON.parse(text) as BiomeDoc;
  const fail = (message: string): never => {
    throw new Error(message);
  };
  const number = (value: unknown, min: number, max: number, what: string) => {
    if (typeof value !== 'number' || !(value >= min && value <= max)) {
      fail(`${what} must be a number from ${min} to ${max}`);
    }
  };

  if (!doc || typeof doc !== 'object' || !doc.map || !Array.isArray(doc.biomes) || !Array.isArray(doc.map.rows)) {
    fail('it needs "map" with "rows", and "biomes"');
  }

  if (!Number.isInteger(doc.seed)) {
    fail('"seed" must be a whole number');
  }

  if (isNaN(Date.parse(doc.start))) {
    fail('"start" must be a date like 2026-12-01T00:00:00Z');
  }

  number(doc.rollMinutes, 0.25, 60, '"rollMinutes"');

  const { width, height, rows, waters } = doc.map;
  number(doc.map.cell, 1, 1024, '"cell"');

  if (rows.length !== height || rows.some((r) => typeof r !== 'string' || r.length !== width)) {
    fail(`the map must have ${height} rows of ${width} characters`);
  }

  if (waters !== undefined) {
    const letters = [NO_WATER, ...WATERS.map((w) => w.key), ...WAYS.map((w) => w.key)] as string[];

    const side = doc.map.waterCell ?? doc.map.cell;

    if (!Number.isInteger(side) || side < 1 || doc.map.cell % side) {
      fail(`"waterCell" must go into the map's "cell", ${doc.map.cell}, a whole number of times`);
    }

    const wide = (width * doc.map.cell) / side;
    const high = (height * doc.map.cell) / side;

    if (!Array.isArray(waters) || waters.length !== high || waters.some((r) => typeof r !== 'string' || r.length > wide)) {
      fail(`"waters" must have ${high} rows of up to ${wide} characters`);
    }

    const strange = waters.join('').split('').find((c) => !letters.includes(c));

    if (strange) {
      fail(`"waters" uses "${strange}", which is none of "${letters.join('')}"`);
    }

    doc.map.waters = waters.map((r) => r.padEnd(wide, NO_WATER));
  }

  const ids = new Set<string>();
  const keys = new Set<string>([NO_BIOME]);

  for (const b of doc.biomes) {
    if (!b || typeof b.id !== 'string' || !/^[a-z0-9-]+$/.test(b.id) || ids.has(b.id)) {
      fail(`every biome needs its own "id" of small letters, digits and dashes (${b?.id})`);
    }

    if (typeof b.key !== 'string' || !/^[!-~]$/.test(b.key) || keys.has(b.key)) {
      fail(`${b.id}: "key" must be one character that no other biome uses`);
    }

    if (typeof b.name !== 'string' || !/^#[0-9a-f]{6}$/i.test(b.color)) {
      fail(`${b.id}: needs a "name" and a "color" like #3f7d3a`);
    }

    number(b.minClear, 0, 10080, `${b.id}: "minClear"`);
    number(b.minWeather, 0, 10080, `${b.id}: "minWeather"`);
    number(b.weatherChance, 0, 100, `${b.id}: "weatherChance"`);
    number(b.clearChance, 0, 100, `${b.id}: "clearChance"`);

    // Smaller chances would take the rolls ages to work out.
    if ((b.weatherChance > 0 && b.weatherChance < 0.01) || (b.clearChance > 0 && b.clearChance < 0.01)) {
      fail(`${b.id}: a chance must be 0 or at least 0.01`);
    }

    if (!b.weather || typeof b.weather !== 'object') {
      fail(`${b.id}: needs "weather"`);
    }

    for (const [kind, weight] of Object.entries(b.weather)) {
      if (!(KINDS as readonly string[]).includes(kind)) {
        fail(`${b.id}: unknown weather "${kind}"`);
      }

      number(weight, 0, 1000, `${b.id}: "${kind}"`);
    }

    ids.add(b.id);
    keys.add(b.key);
  }

  const unknown = rows.join('').split('').find((c) => !keys.has(c));

  if (unknown) {
    fail(`the map uses "${unknown}", which is not a biome's key`);
  }

  return doc;
}
