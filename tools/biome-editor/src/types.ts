/** Kinds of weather, in the order a roll picks them. The game must use the same order. */
export const KINDS = ['rainLight', 'rainHeavy', 'storm', 'snowLight', 'snowHeavy'] as const;
export type Kind = (typeof KINDS)[number];

export const KIND_INFO: Record<Kind, { name: string; icon: string; color: string }> = {
  rainLight: { name: 'Light rain', icon: '🌦️', color: '#6fb1e8' },
  rainHeavy: { name: 'Heavy rain', icon: '🌧️', color: '#2f6fd0' },
  storm: { name: 'Storm', icon: '⛈️', color: '#8a4fd8' },
  snowLight: { name: 'Light snow', icon: '🌨️', color: '#c3d8e8' },
  snowHeavy: { name: 'Heavy snow', icon: '❄️', color: '#ffffff' }
};

export interface Biome {
  id: string;
  name: string;
  /** The character that stands for this biome in the map rows. */
  key: string;
  color: string;
  /** Minutes it stays clear before weather can start. */
  minClear: number;
  /** Once that has passed: chance in % on every roll that weather starts. */
  weatherChance: number;
  /** Minutes weather lasts before it can clear up. */
  minWeather: number;
  /** Once that has passed: chance in % on every roll that it clears up. */
  clearChance: number;
  /** How likely each kind is when weather starts, relative to each other. */
  weather: Partial<Record<Kind, number>>;
}

export interface BiomeDoc {
  seed: number;
  /** When the rolls begin (UTC). Everybody counts from here. */
  start: string;
  /** Minutes between rolls. */
  rollMinutes: number;
  map: {
    /** Tiles along one side of a square. */
    cell: number;
    width: number;
    height: number;
    /** One character per square: a biome's key, or "." for no weather. */
    rows: string[];
    /** Tiles along one side of a square of the waters, which can be smaller than the biomes'. Missing: as large. */
    waterCell?: number;
    /** One character per square of those: what its water is painted as (see WATERS and WAYS), or "." to leave that to its size. Missing when none is. */
    waters?: string[];
  };
  biomes: Biome[];
}

export const NO_BIOME = '.';

/** What water can be painted as, by the letter that stands for it. The game knows the same ones. */
export const WATERS = [
  { key: 'P', name: 'Pond', color: '#5fae7a', about: 'Mostly still' },
  { key: 'L', name: 'Lake', color: '#4fb3d9', about: 'A little movement' },
  { key: 'C', name: 'Coast', color: '#f0d060', about: 'Waves that break on the shore' },
  { key: 'O', name: 'Ocean', color: '#c05adf', about: 'High, choppy waves' }
] as const;

/** Water that flows. Its letter is the way it goes. */
export const RIVER = { name: 'River', color: '#6f86ff', about: 'Calm, and drifts the way you pick' } as const;

/** The ways a river can flow, clockwise from north, which is up on the map here. */
export const WAYS = [
  { key: '0', name: 'N', x: 0, y: -1 },
  { key: '1', name: 'NE', x: 1, y: -1 },
  { key: '2', name: 'E', x: 1, y: 0 },
  { key: '3', name: 'SE', x: 1, y: 1 },
  { key: '4', name: 'S', x: 0, y: 1 },
  { key: '5', name: 'SW', x: -1, y: 1 },
  { key: '6', name: 'W', x: -1, y: 0 },
  { key: '7', name: 'NW', x: -1, y: -1 }
] as const;

export const wayOf = (key?: string) => WAYS.find((w) => w.key === key);

/** What a letter in the waters stands for; nothing for water left to its size. */
export const waterOf = (key?: string): { name: string; color: string } | undefined => (wayOf(key) ? RIVER : WATERS.find((w) => w.key === key));

/** Sides of the squares that water can be painted in, in tiles. It is kept in the smallest. */
export const WATER_SQUARES = [8, 16, 32, 64];

/** Leaves water to be sorted by its size. */
export const NO_WATER = '.';
