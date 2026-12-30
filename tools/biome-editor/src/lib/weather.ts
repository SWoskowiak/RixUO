import { KINDS, type Biome, type BiomeDoc, type Kind } from '../types';

// The weather of one area, worked out from the shared seed and the time alone.
//
// Time is cut into rolls (rollMinutes each), counted from the start date. An area is either
// clear or has weather. Nothing changes until the minimum time is over; from then on each roll
// has a chance to change it. A roll's value depends only on the seed, the area and the roll's
// number, so everybody who counts from the start date gets the same weather.
//
// All of it is 32-bit integer maths and plain doubles, so it can be repeated exactly in C#.
// README.md describes it; tests/weather.test.ts pins some results to compare with.

const RANGE = 4294967296;
const START_WEATHER = 0;
const PICK_KIND = 1;
const STOP_WEATHER = 2;

/** FNV-1a of an ASCII string. */
export function hashText(text: string): number {
  let h = 0x811c9dc5;

  for (let i = 0; i < text.length; i++) {
    h = Math.imul(h ^ text.charCodeAt(i), 0x01000193);
  }

  return h >>> 0;
}

/** The seed of one area: the shared seed, its biome and its first square (top row, then left). */
export function areaSeed(seed: number, biomeId: string, cellX: number, cellY: number): number {
  return hashText(`${seed}|${biomeId}|${cellX}|${cellY}`);
}

/** A value from 0 to 2^32 - 1 for one roll. */
export function roll(area: number, index: number, purpose: number): number {
  let h = area ^ Math.imul(index, 0x9e3779b1) ^ Math.imul(purpose + 1, 0x85ebca6b);
  h = Math.imul(h ^ (h >>> 16), 0x85ebca6b);
  h = Math.imul(h ^ (h >>> 13), 0xc2b2ae35);

  return (h ^ (h >>> 16)) >>> 0;
}

function pickKind(weights: Biome['weather'], value: number): Kind {
  const total = KINDS.reduce((sum, k) => sum + (weights[k] ?? 0), 0);
  let left = (value / RANGE) * total;
  let last: Kind = 'rainLight';

  for (const kind of KINDS) {
    const weight = weights[kind] ?? 0;

    if (weight <= 0) {
      continue;
    }

    last = kind;

    if (left < weight) {
      break;
    }

    left -= weight;
  }

  return last;
}

export function hasWeather(biome: Biome): boolean {
  return biome.weatherChance > 0 && KINDS.some((k) => (biome.weather[k] ?? 0) > 0);
}

const minRolls = (minutes: number, rollMinutes: number) => Math.max(1, Math.ceil(minutes / rollMinutes));

export interface Spell {
  /** null: clear. */
  kind: Kind | null;
  /** First roll of the spell, and the first one after it (Infinity: it never ends). */
  from: number;
  to: number;
}

/** The spells of one area, worked out as far as somebody asks. */
export class AreaWeather {
  private readonly spells: Spell[] = [];

  constructor(
    private readonly biome: Biome,
    private readonly area: number,
    private readonly rollMinutes: number
  ) {}

  private next(): void {
    const { biome, area, rollMinutes } = this;
    const last = this.spells[this.spells.length - 1];
    const from = last ? last.to : 0;
    const clear = !last || last.kind !== null;
    const chance = clear ? (hasWeather(biome) ? biome.weatherChance : 0) : biome.clearChance;
    const kind = clear ? null : pickKind(biome.weather, roll(area, from, PICK_KIND));

    if (chance <= 0) {
      this.spells.push({ kind, from, to: Infinity });

      return;
    }

    const limit = (chance / 100) * RANGE;
    const purpose = clear ? START_WEATHER : STOP_WEATHER;
    let to = from + minRolls(clear ? biome.minClear : biome.minWeather, rollMinutes);

    while (roll(area, to, purpose) >= limit) {
      to++;
    }

    this.spells.push({ kind, from, to });
  }

  at(index: number): Spell {
    if (index < 0) {
      return { kind: null, from: -Infinity, to: 0 };
    }

    while (!this.spells.length || this.spells[this.spells.length - 1].to <= index) {
      this.next();
    }

    let lo = 0;
    let hi = this.spells.length - 1;

    while (lo < hi) {
      const mid = (lo + hi) >> 1;

      if (this.spells[mid].to <= index) {
        lo = mid + 1;
      } else {
        hi = mid;
      }
    }

    return this.spells[lo];
  }

  /** Every spell that touches the rolls from..to. */
  between(from: number, to: number): Spell[] {
    const out: Spell[] = [];

    for (let i = from; i < to; ) {
      const spell = this.at(i);
      out.push(spell);
      i = spell.to;
    }

    return out;
  }
}

/** Which roll a moment falls in. */
export function rollIndex(doc: Pick<BiomeDoc, 'start' | 'rollMinutes'>, time: number): number {
  return Math.floor((time - Date.parse(doc.start)) / (doc.rollMinutes * 60000));
}

export interface Averages {
  /** Minutes; Infinity when it never ends. */
  clear: number;
  weather: number;
  /** Share of the time, 0..1. */
  clearShare: number;
  shares: Record<Kind, number>;
}

/** What the settings of a biome come down to in the long run. */
export function averages(biome: Biome, rollMinutes: number): Averages {
  const mean = (min: number, chance: number) => {
    const p = Math.min(1, chance / 100);

    return p <= 0 ? Infinity : (minRolls(min, rollMinutes) + (1 - p) / p) * rollMinutes;
  };
  const clear = hasWeather(biome) ? mean(biome.minClear, biome.weatherChance) : Infinity;
  const weather = mean(biome.minWeather, biome.clearChance);
  const clearShare = clear === Infinity ? 1 : weather === Infinity ? 0 : clear / (clear + weather);
  const total = KINDS.reduce((sum, k) => sum + (biome.weather[k] ?? 0), 0) || 1;
  const shares = Object.fromEntries(KINDS.map((k) => [k, ((biome.weather[k] ?? 0) / total) * (1 - clearShare)])) as Record<Kind, number>;

  return { clear, weather, clearShare, shares };
}
