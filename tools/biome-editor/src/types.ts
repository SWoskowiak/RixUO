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
  };
  biomes: Biome[];
}

export const NO_BIOME = '.';
