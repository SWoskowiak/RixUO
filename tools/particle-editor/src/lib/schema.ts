// Defaults (shown as placeholders) and templates. Keep the defaults in step with
// ParticleFiles.cs: a field left out of the JSON takes the C# property initialiser.

import type { BindingFile, EffectFile, EmitterFile } from '../types';

export const BUILTIN_TEXTURES = ['px1', 'px2', 'px3', 'px4', 'plus3', 'plus5', 'diamond5', 'streak6', 'streak10', 'ripple', 'leaf', 'chunk', 'gust', 'soft8', 'soft16', 'light'] as const;

export const LIGHT_DEFAULTS = {
  radius: 3,
  color: '#ffffff',
  intensity: 1,
  life: 0,
  flicker: 0,
  flickerSpeed: 10,
  fadeOut: 0.15,
  fadeIn: 0,
  z: 0,
  texture: 'light'
};

export const EMITTER_DEFAULTS = {
  texture: 'px2',
  frames: 1,
  frameMode: 'life',
  fps: 10,
  blend: 'additive',
  fade: 'smooth',
  delay: 0,
  duration: -1,
  rate: 0,
  ratePerTile: 0,
  burst: [0],
  burstEvery: [0],
  life: [0.5],
  spawnRadius: [0],
  spawnZ: [0],
  spawnAcross: 0,
  spawnBehind: 0,
  speed: [0],
  angle: [0, 360],
  up: [0],
  inherit: 0,
  orbit: [0],
  gravity: 0,
  drag: 0,
  turbulence: 0,
  flutter: 0,
  size: [1],
  rotation: [0],
  along: false,
  spin: [0],
  colorSteps: 0,
  brightness: 1,
  depthBias: 0,
  shape: 'point',
  onHitChance: 1
};

/** Effect ids the game shows for weather (see ParticleWeather.cs). */
export const WEATHER_EFFECTS = ['weather_rain_light', 'weather_rain_heavy', 'weather_snow_light', 'weather_snow_heavy'] as const;

export const COLLISION_DEFAULTS = { bounce: 0.3, friction: 0.4, onGround: 'bounce', restSpeed: 6, walls: true, stirs: 0 };
/** What a light's "flame" leaves out. */
export const FLAME_DEFAULTS = { softness: 1, sway: 0.05, rim: 0.1, speed: 3 };

/** A light's pool indoors when it sets no "interior" of its own (config.json's defaults). */
export const INTERIOR_DEFAULTS = { scale: 2, intensity: 0.35 };

export const PARTICLE_LIGHT_DEFAULTS = { chance: 0.1, radius: 0.75, intensity: 0.5 };

export const EFFECT_DEFAULTS = { duration: 0.1 };

export const BINDING_DEFAULTS = { type: 'any', height: 0, impactHeight: 6 };

export const CONFIG_FIELDS = [
  { key: 'enabled', kind: 'bool', default: true, help: 'Turns the particle system on or off.' },
  { key: 'maxParticles', kind: 'int', default: 65536, help: 'Pool size. Spawns beyond it are dropped.' },
  { key: 'maxLights', kind: 'int', default: 2048, help: 'Most dynamic lights drawn per frame.' },
  { key: 'daylightIntensity', kind: 'num', default: 0.35, help: 'How strongly particle lights brighten the world in daylight. 0 turns daytime lighting off.' },
  { key: 'interiorScale', kind: 'num', default: 2, help: "Indoors (under a floor or roof) a light also fills its room with a second, wider and dimmer pool that walls keep in. Its radius as a multiple of the light's, for lights without their own interior illumination and for the client's lamps and candles. 0 turns it off." },
  { key: 'interiorIntensity', kind: 'num', default: 0.35, help: "The interior pool's intensity as a share of the light's, for lights without their own interior illumination and for the client's lamps and candles." },
  { key: 'pixelSnap', kind: 'bool', default: true, help: 'Keep unrotated particles on whole art pixels.' },
  { key: 'lightBands', kind: 'int', default: 0, help: 'Quantise the built-in light falloff into this many bands. 0 is smooth.' },
  { key: 'logStats', kind: 'bool', default: false, help: 'Log particle and light counts every 5 seconds.' },
  { key: 'weatherHeavyAt', kind: 'int', default: 40, help: 'Server rain or snow at or above this density (0-70) uses the heavy weather effect.' }
] as const;

export function newEmitter(name: string): EmitterFile {
  return {
    name,
    texture: 'px2',
    blend: 'additive',
    fade: 'dither',
    burst: [20, 30],
    life: [0.4, 0.8],
    velocity: { speed: [0.5, 1.5], up: [10, 30] },
    gravity: 60,
    color: [
      { t: 0, c: '#ffffff' },
      { t: 1, c: '#ff802000' }
    ]
  };
}

export const EFFECT_TEMPLATES: { id: string; label: string; make: () => EffectFile }[] = [
  {
    id: 'burst',
    label: 'Burst (impact)',
    make: () => ({
      description: 'A one-shot burst.',
      duration: 0.1,
      light: { radius: 3, color: '#ffc080', intensity: 1.2, life: 0.5, intensityOverLife: [[0, 1], [1, 0]] },
      emitters: [newEmitter('sparks')]
    })
  },
  {
    id: 'trail',
    label: 'Trail (attach to a moving effect)',
    make: () => ({
      description: 'Follows a sprite while it moves.',
      light: { radius: 3, color: '#80c0ff', flicker: 0.1, fadeOut: 0.2 },
      emitters: [
        {
          name: 'trail',
          texture: 'px2',
          blend: 'additive',
          fade: 'dither',
          rate: 15,
          ratePerTile: 10,
          life: [0.2, 0.5],
          spawn: { radius: [0, 0.1] },
          velocity: { speed: [0, 0.3], up: [0, 8] },
          drag: 2,
          color: [
            { t: 0, c: '#ffffff' },
            { t: 1, c: '#2060ff00' }
          ],
          colorSteps: 5
        }
      ]
    })
  },
  {
    id: 'loop',
    label: 'Looping ambient (runs until stopped)',
    make: () => ({
      description: 'Runs until stopped, e.g. a brazier.',
      duration: -1,
      light: { radius: 4, color: '#ff9a40', flicker: 0.25, flickerSpeed: 12 },
      emitters: [
        {
          name: 'flames',
          texture: 'soft8',
          blend: 'additive',
          fade: 'dither',
          rate: 30,
          life: [0.3, 0.6],
          spawn: { radius: [0, 0.2] },
          velocity: { up: [10, 20] },
          gravity: -10,
          size: [0.5, 0.8],
          sizeOverLife: [[0, 1], [1, 0.3]],
          color: [
            { t: 0, c: '#fff0c0' },
            { t: 0.5, c: '#ff8020' },
            { t: 1, c: '#60100000' }
          ],
          colorSteps: 6
        }
      ]
    })
  },
  {
    id: 'weather',
    label: 'Weather (covers the view, e.g. rain)',
    make: () => ({
      description: 'Falls across the whole view. ▶ Play as weather shows it in game until stopped.',
      duration: -1,
      emitters: [
        {
          name: 'drops',
          texture: 'streak6',
          blend: 'alpha',
          rate: 300,
          life: [1.2],
          spawn: { shape: 'view', z: [45, 75] },
          velocity: { speed: [3.5, 4.5], angle: [175, 185], up: [-175, -150] },
          color: [
            { t: 0, c: '#aac4e699' },
            { t: 1, c: '#aac4e699' }
          ],
          collision: { onGround: 'die', walls: false },
          onHit: { emitter: 'ripple', chance: 0.5 }
        },
        {
          name: 'ripple',
          texture: 'ripple',
          frames: 3,
          blend: 'alpha',
          burst: [1],
          life: [0.22, 0.32],
          color: [
            { t: 0, c: '#c4d6f0b0' },
            { t: 1, c: '#c4d6f0b0' }
          ],
          alphaOverLife: [[0, 1], [0.7, 1], [1, 0]]
        }
      ]
    })
  },
  { id: 'empty', label: 'Empty', make: () => ({ emitters: [] }) }
];

export function newBinding(): BindingFile {
  return { name: 'new binding', type: 'any' };
}
