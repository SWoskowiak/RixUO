// Mirrors the C# DTOs in src/ClassicUO.Client/Game/Particles/Data/ParticleFiles.cs.
// Every field is optional on disk; defaults live in schema.ts.

export type Range = number[];
export type Curve = number[][];

export interface GradientKey {
  t: number;
  c: string;
}

export interface LightFile {
  radius?: number;
  color?: string;
  intensity?: number;
  life?: number;
  intensityOverLife?: Curve;
  flicker?: number;
  flickerSpeed?: number;
  fadeOut?: number;
  fadeIn?: number;
  z?: number;
  texture?: string;
  flame?: FlameFile;
  interior?: InteriorLightFile;
}

/** The light of an open flame: soft shadows, a slight sway and a wavering rim round a steady middle. */
export interface FlameFile {
  softness?: number;
  sway?: number;
  rim?: number;
  speed?: number;
}

/** Indoors, a second wider and dimmer pool filling the room; unset uses config.json's interiorScale and interiorIntensity. */
export interface InteriorLightFile {
  radius?: number;
  intensity?: number;
}

export interface EmitterFile {
  name?: string;
  texture?: string;
  frames?: number;
  frameMode?: 'life' | 'fps' | 'random';
  fps?: number;
  blend?: 'additive' | 'alpha';
  fade?: 'smooth' | 'dither';
  delay?: number;
  duration?: number;
  rate?: number;
  ratePerTile?: number;
  burst?: Range;
  /** Repeat the burst every this many seconds while the emitter runs; [min, max] waits a random time before each repeat. 0 bursts once. */
  burstEvery?: number | Range;
  life?: Range;
  /** shape "view" spawns across the visible world (weather); rate/burst are then per 1280x720. */
  spawn?: { shape?: 'point' | 'view' | 'area' | 'edge' | 'tiles'; radius?: Range; z?: Range; across?: number; behind?: number };
  velocity?: { speed?: Range; angle?: Range; up?: Range; inherit?: number; radial?: boolean; orbit?: Range };
  gravity?: number;
  drag?: number;
  turbulence?: number;
  flutter?: number;
  size?: Range;
  sizeOverLife?: Curve;
  /** Share of the texture out of the ground, its bottom edge fixed. */
  riseOverLife?: Curve;
  rotation?: Range;
  /** The rotation counts from the way the particle flies on screen as it starts. */
  along?: boolean;
  /** Multiplies the colour; where the game has one of its own (hits.json) that takes its place. */
  tint?: string;
  spin?: Range;
  color?: GradientKey[];
  colorSteps?: number;
  alphaOverLife?: Curve;
  brightness?: number;
  collision?: {
    enabled?: boolean;
    bounce?: number;
    friction?: number;
    onGround?: 'bounce' | 'die' | 'stick';
    restSpeed?: number;
    stirs?: number;
    walls?: boolean;
  };
  light?: { chance?: number; radius?: number; intensity?: number; color?: string };
  depthBias?: number;
  /** Spawns a sibling emitter where particles touch the ground; that emitter then only spawns on hits. */
  onHit?: { emitter?: string; chance?: number };
}

export interface EffectFile {
  id?: string;
  description?: string;
  duration?: number;
  light?: LightFile;
  emitters?: EmitterFile[];
}

export interface BindingFile {
  name?: string;
  particle?: number;
  graphic?: string;
  type?: 'moving' | 'fixed' | 'drag' | 'lightning' | 'any';
  attach?: string;
  impact?: string;
  height?: number;
  impactHeight?: number;
  offset?: number[];
  hideSprite?: boolean;
  /** Buff icon name (e.g. "Bless") or number: the attach effect stays on the character while the buff is up. */
  buff?: string;
  /** Sound number: with a graphic the binding needs this sound at the effect; alone it fires on the sound. */
  sound?: string;
  /** For a sound-only binding: who cast it. */
  caster?: 'any' | 'self' | 'others';
  /** For a sound-only binding you cast: a square sized from your Magery. */
  area?: { base?: number; perMagery?: number };
  /** Item graphics whose ground items carry the attach effect. */
  items?: string[];
  /** Item binding on the item's chimney top: only while the chimney shows, and not hidden by a roof over the item. */
  chimney?: boolean;
  /** Item binding on the item while a character holds it (a lit lantern in hand); follows the character. */
  held?: boolean;
}

export interface BindingsFile {
  bindings?: BindingFile[];
}

export interface ConfigFile {
  enabled?: boolean;
  maxParticles?: number;
  maxLights?: number;
  daylightIntensity?: number;
  interiorScale?: number;
  interiorIntensity?: number;
  pixelSnap?: boolean;
  lightBands?: number;
  logStats?: boolean;
  weatherHeavyAt?: number;
}

export type DocKind = 'config' | 'bindings' | 'effect';
export type DocStatus = 'saved' | 'dirty' | 'saving' | 'conflict' | 'error';

/** One JSON file in the data folder, as the editor holds it. */
export interface Doc {
  path: string;
  kind: DocKind;
  id: string;
  /** Text as it will be written (or was read). */
  text: string;
  /** Parsed text; forms edit this object. */
  data: any;
  /** Hash of the file on disk this doc is based on; null for a file that does not exist yet. */
  hash: string | null;
  status: DocStatus;
  /** Set while the raw text does not parse; the file is not saved until it does. */
  parseError: string | null;
  /** Message from the last failed save. */
  error: string | null;
  /** The disk version that collided with local edits. */
  conflict: { text: string | null; hash: string | null } | null;
}

export interface TextureInfo {
  path: string;
  name: string;
  width: number;
  height: number;
  bytes: number;
  hash: string;
  builtin?: boolean;
}

export interface Issue {
  /** Document path, e.g. "effects/spell_fireball_trail.json". */
  doc: string;
  /** Where in the document, e.g. "emitters[1].life". */
  at: string;
  message: string;
}
